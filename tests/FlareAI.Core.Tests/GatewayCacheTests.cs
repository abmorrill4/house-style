using System.Collections.Generic;
using System.Linq;
using FlareAI.Core.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>A gateway request caches what a direct request caches, and its usage is read and priced the same way.</summary>
    public class GatewayCacheTests
    {
        private const string Hour = "{'type':'ephemeral','ttl':'1h'}", Five = "{'type':'ephemeral'}";

        private static LlmRequest Request(string ttl, bool packs, bool terms, bool history)
        {
            return new LlmRequest
            {
                System = "S", SystemPacks = packs ? "P" : null, SystemTerms = terms ? "T" : "", User = "U", CacheTtl = ttl,
                History = history ? new List<LlmTurn> { new LlmTurn("user", "Q"), new LlmTurn("assistant", "A") } : null
            };
        }

        private static JObject Block(string text, string control = null)
        {
            var o = new JObject { ["type"] = "text", ["text"] = text };
            if (control != null) o["cache_control"] = JObject.Parse(control);
            return o;
        }

        private static JObject Message(string role, JToken content) { return new JObject { ["role"] = role, ["content"] = content }; }

        [Theory]
        [InlineData("1h", Hour, Five)]
        [InlineData(null, Hour, Five)]
        [InlineData("5m", Five, Five)]
        [InlineData("none", null, null)]
        public void TheGatewayBody_MarksTheSystemBlocksAndTheLastEarlierMessage(string ttl, string first, string rest)
        {
            foreach (var packs in new[] { false, true })
                foreach (var terms in new[] { false, true })
                    foreach (var history in new[] { false, true })
                    {
                        var system = new JArray(Block("S", first));
                        if (packs) system.Add(Block("P", rest));
                        if (terms) system.Add(Block("T"));
                        var expected = new JArray(Message("system", system));
                        if (history)
                        {
                            expected.Add(Message("user", "Q"));
                            expected.Add(Message("assistant", rest == null ? (JToken)"A" : new JArray(Block("A", rest))));
                        }
                        expected.Add(Message("user", "U"));

                        var actual = JObject.Parse(BifrostClient.BuildBody("claude-sonnet-5-5", Request(ttl, packs, terms, history)))["messages"];
                        Assert.True(JToken.DeepEquals(expected, actual), "packs " + packs + ", terms " + terms + ", history " + history + ": " + actual);
                    }
        }

        [Fact]
        public void WithoutASystemPrompt_TheGatewaySendsNoSystemMessage()
        {
            var body = JObject.Parse(BifrostClient.BuildBody("claude-sonnet-5-5", new LlmRequest { User = "U" }));
            Assert.True(JToken.DeepEquals(new JArray(Message("user", "U")), body["messages"]), body.ToString());
        }

        [Theory]
        [InlineData("1h")]
        [InlineData("5m")]
        [InlineData("none")]
        public void BothClients_MarkTheSameParts(string ttl)
        {
            var request = Request(ttl, true, true, true);
            var direct = JObject.Parse(AnthropicClient.BuildBody("claude-sonnet-5-5", request));
            var gateway = (JArray)JObject.Parse(BifrostClient.BuildBody("claude-sonnet-5-5", request))["messages"];
            Assert.True(JToken.DeepEquals(direct["system"], gateway[0]["content"]));
            Assert.True(JToken.DeepEquals(direct["messages"], new JArray(gateway.Skip(1))));
        }

        private static LlmResponse Parse(string usage)
        {
            return BifrostClient.Parse("{'model':'anthropic/claude-sonnet-5-5','choices':[{'message':{'content':'ok'},'finish_reason':'stop'}],'usage':" + usage + "}");
        }

        [Theory]
        [InlineData("cached_read_tokens", "cached_write_tokens")]
        [InlineData("cached_tokens", "cache_write_tokens")]
        public void CacheReadsAndWrites_AreReadInEitherSpelling_AndLeftOutOfTheInput(string read, string write)
        {
            var r = Parse("{'prompt_tokens':40000,'completion_tokens':200,'prompt_tokens_details':{'" + read + "':30000,'" + write + "':8000," +
                          "'cached_write_token_details':{'cached_write_tokens_5m':2000,'cached_write_tokens_1h':6000}}}");
            Assert.Equal(2000, r.InputTokens);
            Assert.Equal(30000, r.CacheReadTokens);
            Assert.Equal(8000, r.CacheWriteTokens);
            Assert.Equal(6000, r.CacheWrite1hTokens);
            Assert.Equal(200, r.OutputTokens);
        }

        [Fact]
        public void BothSpellingsTogether_AsTheGatewaySendsThem_AreCountedOnce()
        {
            var r = Parse("{'prompt_tokens':40000,'completion_tokens':200,'prompt_tokens_details':{'cached_read_tokens':30000,'cached_tokens':30000," +
                          "'cached_write_tokens':8000,'cache_write_tokens':8000,'cached_write_token_details':{'cached_write_tokens_5m':2000,'cached_write_tokens_1h':6000}}}");
            Assert.Equal(2000, r.InputTokens);
            Assert.Equal(30000, r.CacheReadTokens);
            Assert.Equal(8000, r.CacheWriteTokens);
        }

        [Fact]
        public void APromptCountSmallerThanItsCachedPart_GivesNoNegativeInput()
        {
            var r = Parse("{'prompt_tokens':1000,'completion_tokens':5,'prompt_tokens_details':{'cached_read_tokens':30000}}");
            Assert.Equal(0, r.InputTokens);
            Assert.Equal(30000, r.CacheReadTokens);
        }

        [Fact]
        public void UsageWithoutCacheDetails_IsAllInput()
        {
            var r = Parse("{'prompt_tokens':120,'completion_tokens':30}");
            Assert.Equal(120, r.InputTokens);
            Assert.Equal(0, r.CacheReadTokens + r.CacheWriteTokens + r.CacheWrite1hTokens);
        }

        [Fact]
        public void AGatewayCall_IsPricedWithItsCacheReadsAndWrites()
        {
            var r = Parse("{'prompt_tokens':1000000,'completion_tokens':0,'prompt_tokens_details':{'cached_read_tokens':500000,'cached_write_tokens':300000," +
                          "'cached_write_token_details':{'cached_write_tokens_5m':100000,'cached_write_tokens_1h':200000}}}");
            var task = "gateway-cost-test";
            Usage.Record(task, "claude-sonnet-5-5", r, 1);
            var line = Usage.Snapshot().Single(l => l.Task == task);
            // Sonnet, per million: 0.2M input at $2, 0.1M written for 5 minutes at $2.50, 0.2M for an hour at $4, 0.5M read at $0.20.
            Assert.Equal(0.4 + 0.25 + 0.8 + 0.1, line.Usd, 6);
            Assert.Equal(500000, line.CacheRead);
        }
    }
}
