using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using FlareAI.TestKit.Llm;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.Llm
{
    /// <summary>
    /// Each provider's request and answer shapes, against a localhost mock: the clients run for real, with no network and
    /// no real key. The answers are written from the providers' API documentation (docs/dev/ai-providers.md).
    /// </summary>
    public class ProviderTests
    {
        private const string Key = "fake-fake-fake-fake-fake-fake";

        private const string OpenAiOk = "{\"model\":\"m-1\",\"choices\":[{\"message\":{\"content\":\"{\\\"a\\\":1}\"},\"finish_reason\":\"stop\"}],"
            + "\"usage\":{\"prompt_tokens\":1000,\"completion_tokens\":50,\"prompt_tokens_details\":{\"cached_tokens\":600,\"cache_write_tokens\":100}}}";

        private const string GeminiOk = "{\"modelVersion\":\"g-1\",\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"thinking\",\"thought\":true},{\"text\":\"{\\\"a\\\":1}\"}]},\"finishReason\":\"STOP\"}],"
            + "\"usageMetadata\":{\"promptTokenCount\":1000,\"candidatesTokenCount\":40,\"thoughtsTokenCount\":10,\"cachedContentTokenCount\":600}}";

        /// <summary>A shipped provider with its address made typeable, so it can point at the mock.</summary>
        private static ProviderDef Local(string id)
        {
            var copy = JsonConvert.DeserializeObject<ProviderDef>(JsonConvert.SerializeObject(Providers.Get(id)));
            copy.EditableUrl = true;
            copy.DefaultPath = null;
            return copy;
        }

        private static ILlmClient Client(string id, MockLlmServer server, string key = Key)
        {
            var def = Local(id);
            var model = def.DefaultModel(Routing.Standard) ?? "my-model";
            if (def.Api == "gemini") return new GeminiClient(def, server.BaseUrl, key, model, 30);
            if (def.Api == "anthropic") return new AnthropicClient(server.BaseUrl, key, model, 30, def);
            return new OpenAiClient(def, server.BaseUrl, key, model, 30);
        }

        private static LlmRequest Request()
        {
            return new LlmRequest
            {
                Task = "review-section", System = "Rules.", SystemPacks = "Packs.", SystemTerms = "Terms.", User = "Check this.", Effort = "max", MaxTokens = 800,
                History = new List<LlmTurn> { new LlmTurn("user", "Q"), new LlmTurn("assistant", "A") },
                Schema = JObject.Parse("{\"type\":\"object\",\"properties\":{\"a\":{\"type\":\"integer\"}},\"required\":[\"a\"],\"additionalProperties\":false}")
            };
        }

        [Theory]
        [InlineData("openai")]
        [InlineData("gemini")]
        [InlineData("bedrock")]
        public void ARedirect_IsNotFollowed(string id)
        {
            using (var target = new MockLlmServer())
            using (var server = new MockLlmServer())
            {
                server.Enqueue(MockReply.Redirect(target.BaseUrl + "/elsewhere", 307));
                var ex = Assert.Throws<LlmException>(() => Client(id, server).Complete(Request()));
                Assert.Contains("redirects", ex.Message);
                Assert.Empty(target.Received);
            }
        }

        [Theory]
        [InlineData("{\"error\":{\"message\":\"No endpoints found for m\"}}", "No endpoints found for m", LlmFailure.Contract)]
        [InlineData("{\"error\":{\"message\":\"slow down fake-fake-fake-fake-fake-fake\",\"code\":429}}", "rate limit", LlmFailure.Budget)]
        public void AnErrorInASuccessfulReply_IsShown(string body, string says, LlmFailure failure)
        {
            using (var server = new MockLlmServer())
            {
                server.Enqueue(MockReply.Json(body));
                var ex = Assert.Throws<LlmException>(() => Client("custom", server).Complete(Request()));
                Assert.Contains(says, ex.Message);
                Assert.Equal(failure, ex.Failure);
                Assert.DoesNotContain(Key, ex.Message);
            }
        }

        [Fact]
        public void RetryAfter_IsPassedOn()
        {
            using (var server = new MockLlmServer())
            {
                var reply = MockReply.Json("{\"error\":{\"message\":\"slow down\"}}", 429);
                reply.RetryAfter = "30";
                server.Enqueue(reply);
                var ex = Assert.Throws<LlmException>(() => Client("openai", server).Complete(Request()));
                Assert.Contains("Try again in 30 seconds", ex.Message);
            }
        }

        [Theory]
        [InlineData("{\"findings\":[\"x\"]}", "findings[0]")]
        [InlineData("{\"findings\":\"x\"}", "findings")]
        [InlineData("{\"findings\":[{\"id\":{}}]}", "findings[0].id")]
        public void AnswerOfTheWrongShape_IsFound(string json, string where)
        {
            var schema = JObject.Parse("{\"type\":\"object\",\"properties\":{\"findings\":{\"type\":\"array\",\"items\":{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}}}}}}");
            Assert.Equal(where, Contracts.WrongShape(JObject.Parse(json), schema));
            Assert.Null(Contracts.WrongShape(JObject.Parse("{\"findings\":[{\"id\":\"a\"}]}"), schema));
        }

        [Fact]
        public void SavedReviews_AreKeptPerServer()
        {
            var def = Providers.Get("custom");
            var a = new OpenAiClient(def, "https://one.example.com/v1", Key, "m", 30).Wire(Request());
            var b = new OpenAiClient(def, "https://two.example.com/v1", Key, "m", 30).Wire(Request());
            Assert.NotEqual(RequestKey.Of(a), RequestKey.Of(b));
            var s = new PluginSettings();
            s.SelectProvider("custom");
            s.BaseUrl = "https://one.example.com/v1";
            s.Model = "m";
            Assert.Equal(RequestKey.Of(a), RequestKey.Of(LlmClientFactory.Wire(s, Request())));
        }

        [Fact]
        public void EveryShippedProvider_HasWhatItsClientNeeds()
        {
            Assert.Equal(new[] { "anthropic", "openai", "gemini", "azure", "bedrock", "mistral", "xai", "custom" }, Providers.All.Select(p => p.Id).ToArray());
            foreach (var p in Providers.All)
            {
                Assert.Contains(p.Api, new[] { "anthropic", "openai", "gemini" });
                Assert.True(p.EditableUrl || p.BaseUrl.StartsWith("https://"), p.Id);
                if (p.Models != null)
                    foreach (var tier in new[] { Routing.Fast, Routing.Standard, Routing.Deep })
                    {
                        Assert.False(string.IsNullOrEmpty(p.DefaultModel(tier)), p.Id + " " + tier);
                        if (p.Id != "bedrock") Assert.NotNull(Providers.Price(p.Id, p.DefaultModel(tier)));
                    }
            }
        }

        [Theory]
        [InlineData("openai", "Authorization", "max_completion_tokens", "xhigh")]
        [InlineData("azure", "api-key", "max_completion_tokens", null)]
        [InlineData("mistral", "Authorization", "max_tokens", "high")]
        [InlineData("xai", "Authorization", "max_completion_tokens", "xhigh")]
        [InlineData("custom", "Authorization", "max_tokens", null)]
        public void OpenAiShaped_SendsItsOwnShape_AndReadsCachedTokens(string id, string header, string ceiling, string effort)
        {
            using (var server = new MockLlmServer())
            {
                server.Default = MockReply.Json(OpenAiOk);
                var request = Request();
                if (effort == "xhigh" && id == "openai") request.Effort = "xhigh";

                var response = Client(id, server).Complete(request);

                var sent = server.Received.Single();
                Assert.Equal("/chat/completions", sent.Path);
                Assert.Equal(header == "api-key" ? Key : "Bearer " + Key, sent.Headers[header]);
                var body = JObject.Parse(sent.Body);
                Assert.Equal("system", (string)body["messages"][0]["role"]);
                var system = body["messages"][0]["content"];
                Assert.Equal("Rules.\n\nPacks.\n\nTerms.", system is JArray ? string.Join("\n\n", system.Select(p => (string)p["text"])) : (string)system);
                // Only GPT models take cache breakpoints. The Azure deployment here has a name of its own.
                Assert.Equal(id == "openai", body["prompt_cache_options"] != null);
                Assert.Equal(id == "openai", sent.Body.Contains("prompt_cache_breakpoint"));
                Assert.Equal(new[] { "system", "user", "assistant", "user" }, body["messages"].Select(m => (string)m["role"]).ToArray());
                Assert.Equal(800, (int)body[ceiling]);
                Assert.Equal(effort, (string)body["reasoning_effort"]);
                Assert.True((bool)body["response_format"]["json_schema"]["strict"]);
                Assert.Equal(1, (int)response.Json["a"]);
                Assert.Equal(id, response.Provider);
                Assert.Equal(300, response.InputTokens);
                Assert.Equal(600, response.CacheReadTokens);
                Assert.Equal(100, response.CacheWriteTokens);
                Assert.DoesNotContain(Key, sent.Body);
            }
        }

        [Fact]
        public void Gemini_SendsItsOwnShape_AndCountsThinkingAsOutput()
        {
            using (var server = new MockLlmServer())
            {
                server.Default = MockReply.Json(GeminiOk);
                var request = Request();
                request.Images = new List<LlmImage> { new LlmImage { MediaType = "image/png", Base64 = "AAAA" } };

                var response = Client("gemini", server).Complete(request);

                var sent = server.Received.Single();
                Assert.Equal("/models/gemini-helium:generateContent", sent.Path);
                Assert.Equal(Key, sent.Headers["x-goog-api-key"]);
                var body = JObject.Parse(sent.Body);
                Assert.Equal(new[] { "user", "model", "user" }, body["contents"].Select(c => (string)c["role"]).ToArray());
                Assert.Equal("image/png", (string)body["contents"][2]["parts"][0]["inlineData"]["mimeType"]);
                Assert.Equal(3, ((JArray)body["systemInstruction"]["parts"]).Count);
                Assert.Equal("XHIGH", (string)body["generationConfig"]["thinkingConfig"]["thinkingLevel"]);
                Assert.Equal(800, (int)body["generationConfig"]["maxOutputTokens"]);
                Assert.NotNull(body["generationConfig"]["responseFormat"]["text"]["schema"]);
                Assert.Equal(1, (int)response.Json["a"]);
                Assert.Equal(400, response.InputTokens);
                Assert.Equal(600, response.CacheReadTokens);
                Assert.Equal(50, response.OutputTokens);
            }
        }

        [Fact]
        public void Bedrock_UsesTheMessagesShape_WithoutTheAnthropicOnlyFallback()
        {
            using (var server = new MockLlmServer())
            {
                server.Default = MockReply.Ok("OK");
                var response = Client("bedrock", server).Complete(new LlmRequest { User = "Hi" });
                var sent = server.Received.Single();
                Assert.Equal("/v1/messages", sent.Path);
                Assert.Equal(Key, sent.Headers["x-api-key"]);
                var body = JObject.Parse(sent.Body);
                Assert.Equal("anthropic.claude-haiku-5-5", (string)body["model"]);
                Assert.Null(body["fallbacks"]);
                Assert.Equal("bedrock", response.Provider);
            }
        }

        [Fact]
        public void Pdf_IsSentInTheProvidersShape_OrRefusedBeforeAnythingLeaves()
        {
            using (var server = new MockLlmServer())
            {
                server.Default = MockReply.Json(OpenAiOk);
                var request = new LlmRequest { User = "Read", Documents = new List<LlmImage> { new LlmImage { MediaType = "application/pdf", Base64 = "JVBE" } } };

                Client("openai", server).Complete(request);
                Client("mistral", server).Complete(request);
                var openai = JObject.Parse(server.Received[0].Body)["messages"][0]["content"][0];
                var mistral = JObject.Parse(server.Received[1].Body)["messages"][0]["content"][0];
                Assert.Equal("data:application/pdf;base64,JVBE", (string)openai["file"]["file_data"]);
                Assert.Equal("data:application/pdf;base64,JVBE", (string)mistral["document_url"]);

                foreach (var id in new[] { "azure", "xai", "custom" })
                {
                    var ex = Assert.Throws<LlmException>(() => Client(id, server).Complete(request));
                    Assert.Contains("can't read PDF files", ex.Message);
                }
                Assert.Equal(2, server.Received.Count);
            }
        }

        [Theory]
        [InlineData("openai", "{\"choices\":[{\"message\":{\"content\":\"x\"},\"finish_reason\":\"length\"}]}", LlmFailure.Truncated)]
        [InlineData("openai", "{\"choices\":[{\"message\":{\"content\":null,\"refusal\":\"no\"},\"finish_reason\":\"stop\"}]}", LlmFailure.Refusal)]
        [InlineData("openai", "{\"choices\":[{\"message\":{},\"finish_reason\":\"content_filter\"}]}", LlmFailure.Refusal)]
        [InlineData("mistral", "{\"choices\":[{\"message\":{\"content\":\"x\"},\"finish_reason\":\"model_length\"}]}", LlmFailure.Truncated)]
        [InlineData("gemini", "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"x\"}]},\"finishReason\":\"MAX_TOKENS\"}]}", LlmFailure.Truncated)]
        [InlineData("gemini", "{\"candidates\":[{\"finishReason\":\"SAFETY\"}]}", LlmFailure.Refusal)]
        [InlineData("gemini", "{\"promptFeedback\":{\"blockReason\":\"PROHIBITED_CONTENT\"}}", LlmFailure.Refusal)]
        [InlineData("openai", "{\"error\":\"nothing\"}", LlmFailure.Contract)]
        public void CutOffRefusedAndUnreadableAnswers_NeverReachTheCaller(string id, string body, LlmFailure failure)
        {
            using (var server = new MockLlmServer())
            {
                server.Default = MockReply.Json(body);
                var ex = Assert.Throws<LlmException>(() => Client(id, server).Complete(new LlmRequest { User = "Hi" }));
                Assert.Equal(failure, ex.Failure);
            }
        }

        [Theory]
        [InlineData("openai", 401, "{\"error\":{\"message\":\"Incorrect API key provided: " + Key + "\",\"code\":\"invalid_api_key\"}}", LlmFailure.Auth, "OpenAI rejected the key")]
        [InlineData("openai", 429, "{\"error\":{\"message\":\"You exceeded your current quota\",\"type\":\"insufficient_quota\"}}", LlmFailure.Budget, "OpenAI says")]
        [InlineData("openai", 404, "{\"error\":{\"message\":\"The model does not exist\",\"code\":\"model_not_found\"}}", LlmFailure.ModelDenied, "OpenAI can't find")]
        [InlineData("gemini", 400, "{\"error\":{\"code\":400,\"message\":\"API key not valid. Please pass a valid API key.\",\"status\":\"INVALID_ARGUMENT\",\"details\":[{\"reason\":\"API_KEY_INVALID\"}]}}", LlmFailure.Auth, "Google Gemini rejected the key")]
        [InlineData("gemini", 429, "{\"error\":{\"code\":429,\"message\":\"Resource has been exhausted\",\"status\":\"RESOURCE_EXHAUSTED\"}}", LlmFailure.Budget, "Google Gemini says")]
        [InlineData("mistral", 401, "{\"message\":\"Unauthorized\"}", LlmFailure.Auth, "Mistral rejected the key")]
        [InlineData("xai", 429, "{\"error\":\"Too many requests, rate limit reached\"}", LlmFailure.Budget, "xAI says")]
        [InlineData("custom", 500, "<html>oops " + Key + "</html>", LlmFailure.Http, "HTTP 500")]
        [InlineData("bedrock", 403, "{\"message\":\"Access denied\"}", LlmFailure.ModelDenied, "Amazon Bedrock key")]
        public void Errors_NameTheProvider_AndNeverShowTheKey(string id, int status, string body, LlmFailure failure, string says)
        {
            using (var server = new MockLlmServer())
            {
                server.Default = MockReply.Json(body, status);
                var ex = Assert.Throws<LlmException>(() => Client(id, server).Complete(new LlmRequest { User = "Hi" }));
                Assert.Equal(failure, ex.Failure);
                Assert.Contains(says, ex.Message);
                Assert.DoesNotContain(Key, ex.ToString());
            }
        }

        [Fact]
        public void CustomServer_NeedsNoKey_AndTestConnectionReportsIt()
        {
            using (var server = new MockLlmServer())
            {
                server.Default = MockReply.Json("{\"model\":\"llama\",\"choices\":[{\"message\":{\"content\":\"OK\"},\"finish_reason\":\"stop\"}]}");
                var s = new PluginSettings();
                s.SelectProvider("custom");
                s.BaseUrl = server.BaseUrl + "/v1";
                s.Model = "llama";

                var result = ConnectionTest.Run(s, null);

                Assert.True(result.Ok, result.Message);
                var sent = server.Received.Single();
                Assert.Equal("/v1/chat/completions", sent.Path);
                Assert.False(sent.Headers.ContainsKey("Authorization"));
            }
        }

        [Theory]
        [InlineData("http://example.com/v1", "https://example.com/v1")]
        [InlineData("example.com", "https://example.com/v1")]
        [InlineData("http://localhost:11434/v1", "http://localhost:11434/v1")]
        [InlineData("http://127.0.0.1:1234", "http://127.0.0.1:1234/v1")]
        [InlineData("http://[::1]:8080/v1/chat/completions", "http://[::1]:8080/v1")]
        [InlineData("https://openrouter.ai/api/v1/", "https://openrouter.ai/api/v1")]
        public void CustomAddresses_AreHttps_UnlessTheyAreOnThisComputer(string typed, string used)
        {
            Assert.Equal(used, LlmClientFactory.ResolveBaseUrl(Providers.Get("custom"), typed));
        }

        [Fact]
        public void SavedReviews_AreKeyedByProviderAndModel_AndFoundWithoutAKey()
        {
            var keys = new List<string>();
            foreach (var p in Providers.All)
            {
                var s = new PluginSettings();
                s.SelectProvider(p.Id);
                if (string.IsNullOrEmpty(p.DefaultModel(Routing.Standard))) s.Model = "my-model";
                var request = Request();
                request.Model = s.ModelFor(Routing.Standard);
                keys.Add(RequestKey.Of(new UnavailableClient("no key", s).Wire(request)));

                var bigger = Request();
                bigger.Model = request.Model;
                bigger.MaxTokens = 9999;
                Assert.Equal(keys.Last(), RequestKey.Of(LlmClientFactory.Wire(s, bigger)));

                var other = Request();
                other.Model = request.Model + "-x";
                Assert.NotEqual(keys.Last(), RequestKey.Of(LlmClientFactory.Wire(s, other)));
            }
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }

        [Fact]
        public void UnknownModelPrices_ShowTokens_NotADollarFigure()
        {
            Assert.Null(Providers.Price("custom", "llama"));
            Assert.Null(Providers.Price("azure", "gpt-6.2-sol"));
            Assert.NotNull(Providers.Price(null, "claude-sonnet-5-5"));
            Assert.Equal("AI this session: 2 calls (1,500 tokens)", AiCost.Session(2, 0, 0, 1500));
        }

        /// <summary>
        /// The real check, run by hand: set HOUSESTYLE_PROVIDER_TEST_SETTINGS to the path of a settings.json saved by House
        /// Style's Settings (the key in it is protected for this Windows account), then run this test. Each provider that has a
        /// key stored there (or needs none and has an address) answers one structured request and one Test connection. Without
        /// the variable it does nothing. See docs/dev/ai-providers.md.
        /// </summary>
        [Fact]
        public void Live_EachProviderWithAStoredKey_AnswersAStructuredRequest()
        {
            var path = Environment.GetEnvironmentVariable("HOUSESTYLE_PROVIDER_TEST_SETTINGS");
            if (string.IsNullOrEmpty(path)) return;
            var stored = JsonConvert.DeserializeObject<PluginSettings>(File.ReadAllText(path));
            var checkedAny = false;
            foreach (var p in Providers.All)
            {
                var s = stored.Clone();
                s.SelectProvider(p.Id);
                var key = s.ResolveApiKey();
                if (string.IsNullOrEmpty(key) && !(p.KeyOptional && !string.IsNullOrEmpty(s.BaseUrl))) continue;
                checkedAny = true;
                s.AiOff = false;
                var connection = ConnectionTest.Run(s, key);
                Assert.True(connection.Ok, p.Id + ": " + connection.Message);
                var request = Request();
                request.History.Clear();
                request.System = "Answer in the requested format.";
                request.User = "Set a to 1.";
                request.Effort = "medium";
                request.MaxTokens = 4000;
                request.Model = s.Provider == LlmProvider.Compatible ? s.ModelFor(Routing.Standard) : s.Model;
                var response = LlmClientFactory.Create(s).Complete(request);
                Assert.Equal(1, (int)response.Json["a"]);
            }
            Assert.True(checkedAny, "No provider in that settings file has a key.");
        }
    }
}
