using System.Collections.Generic;
using System.Linq;
using FlareAI.Core.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>GPT models cache what Claude models cache, marked in OpenAI's form, and no other server gets those fields (#617).</summary>
    public class OpenAiCacheTests
    {
        private static LlmRequest Request(string ttl = null)
        {
            return new LlmRequest
            {
                Task = "review-section", System = "S", SystemPacks = "P", SystemTerms = "T", User = "U", CacheTtl = ttl, Effort = "medium",
                History = new List<LlmTurn> { new LlmTurn("user", "Q0"), new LlmTurn("assistant", "A0"), new LlmTurn("user", "Q1"), new LlmTurn("assistant", "A1"), new LlmTurn("user", "Q2"), new LlmTurn("assistant", "A2") },
                Schema = JObject.Parse("{'type':'object'}")
            };
        }

        private static JObject Direct(string provider, string model, LlmRequest r) { return JObject.Parse(OpenAiClient.BuildBody(Providers.Get(provider), model, r)); }
        private static JObject Gateway(string model, LlmRequest r) { return JObject.Parse(BifrostClient.BuildBody(model, r)); }

        private static bool Marked(JToken part) { return part["prompt_cache_breakpoint"] != null; }

        private static void AssertMarked(JObject body)
        {
            var system = (JArray)body["messages"][0]["content"];
            Assert.Equal(new[] { "S", "P", "T" }, system.Select(p => (string)p["text"]).ToArray());
            Assert.Equal(new[] { true, true, false }, system.Select(Marked).ToArray());   // the topic's own terms come after the last breakpoint
            Assert.Equal("{\"mode\":\"explicit\"}", body["prompt_cache_options"].ToString(Newtonsoft.Json.Formatting.None));
            Assert.Equal("{\"mode\":\"explicit\"}", system[0]["prompt_cache_breakpoint"].ToString(Newtonsoft.Json.Formatting.None));

            // The writer's last two messages are marked. Earlier ones, the answers and the new message are not.
            var turns = body["messages"].Skip(1).ToArray();
            Assert.Equal(new[] { false, false, true, false, true, false, false }, turns.Select(t => t["content"] is JArray && Marked(t["content"][0])).ToArray());
            Assert.Equal(new[] { "Q1", "Q2" }, new[] { turns[2], turns[4] }.Select(t => (string)t["content"][0]["text"]).ToArray());
            Assert.Equal("A1", (string)turns[3]["content"]);
            // OpenAI takes at most four breakpoints that write.
            Assert.Equal(4, body.Descendants().OfType<JProperty>().Count(p => p.Name == "prompt_cache_breakpoint"));
        }

        [Fact]
        public void AGptModel_IsMarked_WithAnOpenAiKeyAndThroughAGateway()
        {
            AssertMarked(Direct("openai", "gpt-6-luna", Request()));
            AssertMarked(Gateway("openai/gpt-6-luna", Request()));
            AssertMarked(Gateway("azure/gpt-6-luna", Request()));
        }

        [Fact]
        public void NoCaching_SendsPlainText_AndKeepsOpenAiFromWritingAnEntryOnItsOwn()
        {
            var body = Direct("openai", "gpt-6-luna", Request("none"));
            Assert.DoesNotContain("prompt_cache_breakpoint", body.ToString());
            Assert.Equal("explicit", (string)body["prompt_cache_options"]["mode"]);
            Assert.Null(body["prompt_cache_key"]);
        }

        [Theory]
        [InlineData("custom", "llama3.1")]
        [InlineData("custom", "gpt-6-luna")]
        [InlineData("mistral", "mistral-large-4-0")]
        [InlineData("xai", "grok-4.7")]
        [InlineData("azure", "my-deployment")]
        [InlineData("openai", "gpt-4.1")]
        public void AServerOrModelThatMayRefuseTheFields_GetsNeither(string provider, string model)
        {
            var body = Direct(provider, model, Request());
            Assert.DoesNotContain("prompt_cache_breakpoint", body.ToString());
            Assert.Null(body["prompt_cache_options"]);
            Assert.Equal("S\n\nP\n\nT", (string)body["messages"][0]["content"]);
        }

        [Theory]
        [InlineData("mistral/mistral-large-4-0")]
        [InlineData("ollama/llama3.1")]
        [InlineData("anthropic/claude-haiku-5-5")]
        public void OnAGateway_OnlyAGptModelGetsTheFields(string model)
        {
            Assert.DoesNotContain("prompt_cache_breakpoint", Gateway(model, Request()).ToString());
            Assert.Null(Gateway(model, Request())["prompt_cache_options"]);
        }

        [Fact]
        public void TasksThatShareASchema_StartWithTheSameText()
        {
            // OpenAI reads the schema's name before the system prompt, so a name per task would be an entry per task.
            var names = new[] { "review-section", "rewrite", "restructure" }.Select(task =>
            {
                var r = Request();
                r.Task = task;
                return (string)Direct("openai", "gpt-6-luna", r)["response_format"]["json_schema"]["name"];
            });
            Assert.Single(names.Distinct());
        }

        [Fact]
        public void ASavedReview_IsFoundWhateverIsCached()
        {
            Assert.Equal(RequestKey.Of(BifrostClient.BuildBody("anthropic/claude-haiku-5-5", Request("1h"))), RequestKey.Of(BifrostClient.BuildBody("anthropic/claude-haiku-5-5", Request("5m"))));
            // OpenAI has one lifetime, so the marks themselves are what could change.
            var marked = Direct("openai", "gpt-6-luna", Request());
            var bare = (JObject)marked.DeepClone();
            foreach (var p in bare.Descendants().OfType<JProperty>().Where(p => p.Name.StartsWith("prompt_cache_b") || p.Name == "prompt_cache_options").ToList()) p.Remove();
            Assert.NotEqual(marked.ToString(), bare.ToString());
            Assert.Equal(RequestKey.Of("openai\n" + bare), RequestKey.Of("openai\n" + marked));
        }

        [Theory]
        [InlineData("gpt-6-luna", 0.10 * 0.2 + 0.125 * 0.3 + 0.01 * 0.5)]
        [InlineData("openai/gpt-6-luna", 0.10 * 0.2 + 0.125 * 0.3 + 0.01 * 0.5)]
        public void ACachedCall_IsPricedWithOpenAisReadAndWritePrices(string model, double usd)
        {
            var r = BifrostClient.Parse("{'model':'" + model + "','choices':[{'message':{'content':'ok'},'finish_reason':'stop'}],'usage':{'prompt_tokens':1000000,'completion_tokens':0," +
                                        "'prompt_tokens_details':{'cached_tokens':500000,'cache_write_tokens':300000}}}");
            var task = "luna-cost-" + model;
            Usage.Record(task, model, r, 1);
            Assert.Equal(usd, Usage.Snapshot().Single(l => l.Task == task).Usd, 6);
        }
    }
}
