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
        [InlineData("bedrock/us.anthropic.claude-haiku-5-5-v1:0", "bedrock/amazon.titan-embed-text-v2:0", "bedrock/us.anthropic.claude-haiku-5-5-v1:0")]
        [InlineData("azure/gpt-6-luna-2026-07-09", "azure/gpt-6-luna-2026-07-09", Haiku)]
        [InlineData(Haiku, "custom/gpt-6-luna-mini", "custom/my-gpt-6-luna", Haiku)]                               // another model whose name holds Luna's
        [InlineData(Haiku, "openai/gpt-6-luna-2026-07-09-audio", "openai/gpt-6-luna-v2-embed", Haiku)]
        [InlineData("ollama/llama3.1", "ollama/nomic-embed-text", "ollama/llama3.1")]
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
        }

        [Fact]
        public void ARefusedDefault_IsNotPickedAgain_UntilEveryOtherWasRefusedToo()
        {
            const string gw = "https://gw.example.com";
            var key = NewKey();
            GatewayDefault.Fetcher fetch = (url, k, t) => Page(null, Luna, Haiku);
            Assert.Equal(Luna, GatewayDefault.Resolve(gw, key, fetch));
            Assert.Equal(Haiku, GatewayDefault.Refused(gw, key, Luna, fetch));
            GatewayDefault.List(gw, key, 30, fetch);                                  // Refresh in Settings
            Assert.Equal(Haiku, GatewayDefault.Resolve(gw, key, fetch));
            Assert.Null(GatewayDefault.Refused(gw, key, Haiku, fetch));
            Assert.Equal(Luna, GatewayDefault.Resolve(gw, key, fetch));
        }

        [Fact]
        public void WhenTheOnlyModelIsRefusedOnce_TheNextRequestAsksForItAgain_NotForOneTheGatewayDoesNotHave()
        {
            const string opus = "anthropic/claude-opus-5-5";
            using (var server = new MockLlmServer { Models = new[] { opus }, Default = MockReply.Ok("OK") })
            {
                server.Enqueue(MockReply.ModelDenied());
                var client = new BifrostClient(server.BaseUrl, NewKey(), null, 30);
                Assert.Equal(LlmFailure.ModelDenied, Assert.Throws<LlmException>(() => client.Complete(new LlmRequest { User = "x", DefaultModel = true })).Failure);
                client.Complete(new LlmRequest { User = "x", DefaultModel = true });
                Assert.Equal(new[] { opus, opus }, server.Received.Select(r => (string)JObject.Parse(r.Body)["model"]).ToArray());
            }
        }

        [Fact]
        public void AListThatNeverEnds_IsReadTwentyTimes()
        {
            var asked = 0;
            GatewayDefault.List("https://gw.example.com", NewKey(), 30, (url, k, t) => { asked++; return Page("more", Haiku); });
            Assert.Equal(20, asked);
        }

        [Fact]
        public void AListThatArrivesSlowly_IsGivenUpOn_AfterTheWholeTimeout()
        {
            using (var server = new MockLlmServer { ListNeverEnds = true })
            {
                LlmException failed = null;
                var list = new System.Threading.Thread(() => { try { GatewayDefault.List(server.BaseUrl, NewKey(), 1); } catch (LlmException ex) { failed = ex; } }) { IsBackground = true };
                list.Start();
                Assert.True(list.Join(10000), "The list was still being read after 10 seconds.");
                Assert.Equal(LlmFailure.Network, failed.Failure);
            }
        }

        [Fact]
        public void TheTimeout_IsForAllThePagesTogether()
        {
            var asked = 0;
            Assert.Throws<LlmException>(() => GatewayDefault.List("https://gw.example.com", NewKey(), 1, (url, k, t) => { asked++; System.Threading.Thread.Sleep(400); return Page("more", Haiku); }));
            Assert.InRange(asked, 1, 4);
        }

        [Fact]
        public void WithoutAList_ARefusedLunaDoesNotWaitForTheListAgain_ButWithNothingLeftToGuessItIsTried()
        {
            const string gw = "https://gw.example.com";
            var key = NewKey();
            var asked = 0;
            GatewayDefault.Fetcher fetch = (url, k, t) => { if (++asked == 1) throw new LlmException("slow"); return Page(null, "xai/grok-4.7"); };
            Assert.Equal(Luna, GatewayDefault.Resolve(gw, key, fetch));
            Assert.Equal(Haiku, GatewayDefault.Refused(gw, key, Luna, fetch));
            Assert.Equal(1, asked);
            Assert.Equal("xai/grok-4.7", GatewayDefault.Refused(gw, key, Haiku, fetch));
            Assert.Equal(2, asked);
        }

        [Fact]
        public void AListThatIsCutOff_DoesNotStopTheRequest_AndIsNotAskedForAgain()
        {
            using (var server = new MockLlmServer { ListNeverEnds = false, Default = MockReply.Ok("OK") })
            {
                var client = new BifrostClient(server.BaseUrl, NewKey(), null, 30);
                for (var i = 0; i < 2; i++) client.Complete(new LlmRequest { User = "x", DefaultModel = true });
                Assert.Equal(new[] { Luna, Luna }, server.Received.Select(r => (string)JObject.Parse(r.Body)["model"]).ToArray());
                Assert.Equal(1, server.ListRequests);
            }
        }

        [Fact]
        public void Stop_AlsoStopsTheWaitForTheList()
        {
            using (var server = new MockLlmServer { ListNeverEnds = true })
            using (var stop = new System.Threading.CancellationTokenSource())
            using (new System.Threading.Timer(_ => stop.Cancel(), null, 300, -1))
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Assert.Throws<OperationCanceledException>(() => new BifrostClient(server.BaseUrl, NewKey(), null, 30).Complete(new LlmRequest { User = "x", DefaultModel = true, Cancel = stop.Token }));
                Assert.InRange(clock.Elapsed.TotalSeconds, 0.2, 8);
                Assert.Empty(server.Received);
            }
        }

        [Theory]
        [InlineData(true)]    // listed, but the key may not use it
        [InlineData(false)]   // no list to go by
        public void WhenLunaIsRefused_TheSameRequestGoesToHaiku(bool lists)
        {
            using (var server = new MockLlmServer { Models = lists ? new[] { Luna, Haiku } : null, Default = MockReply.Ok("OK") })
            {
                server.Enqueue(MockReply.ModelDenied());
                var client = new BifrostClient(server.BaseUrl, NewKey(), null, 30);
                for (var i = 0; i < 2; i++) client.Complete(new LlmRequest { User = "x", DefaultModel = true });
                Assert.Equal(new[] { Luna, Haiku, Haiku }, server.Received.Select(r => (string)JObject.Parse(r.Body)["model"]).ToArray());
            }
        }

        [Fact]
        public void AChosenModelThatIsRefused_IsNotReplaced()
        {
            using (var server = new MockLlmServer { Models = new[] { Luna, Haiku }, Default = MockReply.ModelDenied() })
            {
                var client = new BifrostClient(server.BaseUrl, NewKey(), null, 30);
                Assert.Equal(LlmFailure.ModelDenied, Assert.Throws<LlmException>(() => client.Complete(new LlmRequest { User = "x", Model = Luna })).Failure);
                Assert.Single(server.Received);
                Assert.Equal(0, server.ListRequests);
            }
        }

        [Fact]
        public void TestConnection_TriesTheDefaultTheKeyAllows()
        {
            using (var server = new MockLlmServer { Models = new[] { Luna, Haiku }, Default = MockReply.Ok("OK") })
            {
                server.Enqueue(MockReply.ModelDenied());
                Assert.True(ConnectionTest.Run(new PluginSettings { Provider = LlmProvider.Bifrost, BaseUrl = server.BaseUrl }, NewKey()).Ok);
                Assert.Equal(new[] { Luna, Haiku }, server.Received.Select(r => (string)JObject.Parse(r.Body)["model"]).ToArray());
            }
        }

        [Theory]
        [InlineData(false, null, 1)]
        [InlineData(true, null, 0)]                             // No AI
        [InlineData(false, "anthropic/claude-sonnet-5-5", 0)]   // every model chosen
        public void AtStart_TheListIsRead_OnlyIfADefaultWillBeAskedFor(bool off, string chosen, int asks)
        {
            using (var server = new MockLlmServer { Models = new[] { Haiku } })
            {
                var s = new PluginSettings { Provider = LlmProvider.Bifrost, BaseUrl = server.BaseUrl, AiOff = off, Model = chosen, FastModel = chosen, DeepModel = chosen };
                s.SetApiKey(NewKey());
                GatewayDefault.Warm(s);
                System.Threading.SpinWait.SpinUntil(() => server.ListRequests > 0, asks > 0 ? 10000 : 700);
                Assert.Equal(asks, server.ListRequests);
            }
        }

        [Theory]
        [InlineData(404)]
        [InlineData(0)]
        [InlineData(429)]
        public void WithoutAList_LunaIsAskedFor_AndTheListIsNotTriedForEveryRequest(int status)
        {
            var key = NewKey();
            var asked = 0;
            GatewayDefault.Fetcher fetch = (url, k, t) => { asked++; throw new LlmException("no " + k, status); };
            Assert.Equal(Luna, GatewayDefault.Resolve("https://gw.example.com", key, fetch));
            Assert.Equal(Luna, GatewayDefault.Resolve("https://gw.example.com", key, fetch));
            Assert.Equal(1, asked);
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
        public void ARefusedDefault_IsForgotten_SoTheGatewayIsAskedWhatIsAllowedNow()
        {
            using (var server = new MockLlmServer { Models = new[] { Luna } })
            {
                var client = new BifrostClient(server.BaseUrl, NewKey(), null, 30);
                server.Default = MockReply.Ok("OK");
                client.Complete(new LlmRequest { User = "x", DefaultModel = true });
                server.Enqueue(MockReply.ModelDenied());
                server.Models = new[] { Haiku };
                client.Complete(new LlmRequest { User = "x", DefaultModel = true });
                Assert.Equal(new[] { Luna, Luna, Haiku }, server.Received.Select(r => (string)JObject.Parse(r.Body)["model"]).ToArray());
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
