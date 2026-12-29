using System;
using System.Collections.Generic;
using System.Linq;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using FlareAI.TestKit.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Where nobody named a model, a gateway is asked for one it allows: Luna, else Haiku, else another it lists.</summary>
    public class GatewayDefaultTests
    {
        private const string Luna = "openai/gpt-6-luna", Haiku = "anthropic/claude-haiku-5-5";

        /// <summary>A key no other test uses, because the default is remembered for the whole process.</summary>
        private static string NewKey() { return "vk-" + Guid.NewGuid().ToString("N"); }

        private static string Page(string next, params string[] ids)
        {
            return new JObject { ["data"] = new JArray(ids.Select(id => (object)new JObject { ["id"] = id }).ToArray()), ["next_page_token"] = next }.ToString();
        }

        [Theory]
        [InlineData(Luna, "anthropic/claude-opus-5-5", Haiku, Luna)]
        [InlineData(Haiku, "anthropic/claude-opus-5-5", "openai/gpt-6.2-sol", Haiku)]                           // no Luna: Haiku, not OpenAI's other models
        [InlineData("azure/gpt-6-luna", Haiku, "azure/gpt-6-luna")]                                            // Luna through another provider
        [InlineData("bedrock/anthropic.claude-haiku-5-5", "xai/grok-4.7", "bedrock/anthropic.claude-haiku-5-5")]
        [InlineData("claude-haiku-5-5", "claude-opus-5-5", "claude-haiku-5-5")]                                // listed without a provider
        [InlineData("anthropic/claude-sonnet-5-5", "anthropic/claude-opus-5-5", "ollama/embed", "anthropic/claude-sonnet-5-5")]   // the lower list price
        [InlineData("ollama/llama3.1", "ollama/llama3.1")]
        [InlineData(null)]
        public void Pick_IsLuna_ThenHaiku_ThenAnotherAllowedModel(string expected, params string[] allowed)
        {
            Assert.Equal(expected, GatewayDefault.Pick(allowed.Select(id => new ModelInfo { Id = id })));
        }

        [Fact]
        public void TheList_IsReadToItsLastPage_AndANameThatIsNoModelNameIsLeftOut()
        {
            var key = NewKey();
            var urls = new List<string>();
            var list = GatewayDefault.List("https://gw.example.com/v1/", key, 30, (url, k, t) =>
            {
                urls.Add(url);
                Assert.Equal(key, k);
                return urls.Count == 1 ? Page("a b", "xai/grok-4.7", "x y; drop") : Page("", Haiku);
            });
            Assert.Equal(new[] { "https://gw.example.com/v1/models", "https://gw.example.com/v1/models?page_token=a%20b" }, urls);
            Assert.Equal(new[] { "xai/grok-4.7", Haiku }, list.Select(m => m.Id).ToArray());
            Assert.Equal(Haiku, GatewayDefault.Current("https://gw.example.com", key));
        }

        [Fact]
        public void TheGatewayIsAskedOnce_PerAddressAndKey()
        {
            string one = NewKey(), two = NewKey();
            var asked = 0;
            GatewayDefault.Fetcher fetch = (url, k, t) => { asked++; return Page(null, k == one ? Haiku : Luna); };
            Assert.Equal(Luna, GatewayDefault.Current("https://gw.example.com", one));   // before the gateway has answered
            Assert.Equal(Haiku, GatewayDefault.Resolve("https://gw.example.com", one, fetch));
            Assert.Equal(Haiku, GatewayDefault.Resolve("https://gw.example.com", one, fetch));
            Assert.Equal(1, asked);
            Assert.Equal(Luna, GatewayDefault.Resolve("https://gw.example.com", two, fetch));
            Assert.Equal(2, asked);

            GatewayDefault.Forget("https://gw.example.com", one);
            GatewayDefault.Resolve("https://gw.example.com", one, fetch);
            Assert.Equal(3, asked);
        }

        [Theory]
        [InlineData(404, 1)]   // a gateway without a list: Luna from then on
        [InlineData(0, 2)]     // unreachable or busy: ask again next time
        [InlineData(429, 2)]
        public void WithoutAList_LunaIsAskedFor(int status, int asks)
        {
            var key = NewKey();
            var asked = 0;
            GatewayDefault.Fetcher fetch = (url, k, t) => { asked++; throw new LlmException("no " + k, status); };
            Assert.Equal(Luna, GatewayDefault.Resolve("https://gw.example.com", key, fetch));
            Assert.Equal(Luna, GatewayDefault.Resolve("https://gw.example.com", key, fetch));
            Assert.Equal(asks, asked);
        }

        [Fact]
        public void ARequestOnDefault_GetsTheAllowedModel_AndAChosenOneIsSentAsItIs()
        {
            using (var server = new MockLlmServer { Models = new[] { "anthropic/claude-opus-5-5", Haiku } })
            {
                server.Default = MockReply.Ok("OK");
                var s = new PluginSettings { Provider = LlmProvider.Bifrost, BaseUrl = server.BaseUrl };
                s.SetApiKey(NewKey());
                var client = LlmClientFactory.Create(s);
                var route = s.Routing(null).For("review");
                Assert.True(route.IsDefault);
                var request = new LlmRequest { User = "x", Model = route.Model, DefaultModel = route.IsDefault };
                client.Complete(request);
                Assert.Equal(Haiku, request.Model);                                    // what the usage history records
                client.Complete(new LlmRequest { User = "x", Model = "openai/gpt-6.2-sol" });

                Assert.Equal(new[] { Haiku, "openai/gpt-6.2-sol" }, server.Received.Select(r => (string)JObject.Parse(r.Body)["model"]).ToArray());
                Assert.Equal(1, server.ListRequests);
                Assert.Equal(Haiku, s.Routing(null).For("review").Model);              // what Settings shows from now on
            }
        }

        [Fact]
        public void ARefusedDefault_IsForgotten_SoTheNextRequestAsksWhatIsAllowedNow()
        {
            using (var server = new MockLlmServer { Models = new[] { Luna } })
            {
                var client = new BifrostClient(server.BaseUrl, NewKey(), null, 30);
                server.Enqueue(MockReply.ModelDenied());
                server.Default = MockReply.Ok("OK");
                Assert.Equal(LlmFailure.ModelDenied, Assert.Throws<LlmException>(() => client.Complete(new LlmRequest { User = "x", DefaultModel = true })).Failure);
                server.Models = new[] { Haiku };
                client.Complete(new LlmRequest { User = "x", DefaultModel = true });
                Assert.Equal(new[] { Luna, Haiku }, server.Received.Select(r => (string)JObject.Parse(r.Body)["model"]).ToArray());
            }
        }

        [Fact]
        public void TheKey_IsSentOnlyAsAHeader()
        {
            using (var server = new MockLlmServer())
            {
                var key = NewKey();
                Assert.Equal(404, Assert.Throws<LlmException>(() => GatewayDefault.List(server.BaseUrl, key, 30)).StatusCode);
                var ex = Assert.Throws<LlmException>(() => GatewayDefault.List(server.BaseUrl, key, 30));
                Assert.DoesNotContain(key, ex.Message);
                Assert.DoesNotContain("Anthropic", ex.Message);
            }
        }
    }
}
