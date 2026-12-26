using System;
using System.IO;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class ProviderReviewTests
    {
        private static PluginSettings With(string provider, string address)
        {
            var s = new PluginSettings();
            s.SelectProvider(provider);
            s.BaseUrl = address;
            s.SetApiKey("fake-fake-fake-fake");
            return s;
        }

        [Theory]
        [InlineData("custom", "https://openrouter.example/api/v1", "https://other.example/api/v1")]
        [InlineData("azure", "https://one.openai.azure.com/openai/v1", "https://two.openai.azure.com/openai/v1")]
        [InlineData("bedrock", "https://bedrock-mantle.us-east-1.api.aws/anthropic", "https://bedrock-mantle.eu-west-1.api.aws/anthropic")]
        [InlineData("gateway", "https://gateway.example.com", "https://other.example.com")]
        [InlineData("custom", "http://localhost:1234/v1", "http://localhost:9999/v1")]
        public void AStoredKey_IsNotKeptForAnotherServer(string provider, string before, string after)
        {
            var s = With(provider, before);
            Assert.Null(s.KeyFor(after));
            s.SetAddress(after);
            Assert.False(s.HasStoredKey);
            Assert.Equal(after, s.BaseUrl);
        }

        [Fact]
        public void AStoredKey_StaysWhenTheServerIsTheSame()
        {
            var s = With("custom", "https://openrouter.example/api/v1");
            Assert.Equal("fake-fake-fake-fake", s.KeyFor("OpenRouter.example/v2"));
            s.SetAddress("https://openrouter.example/v2");
            Assert.True(s.HasStoredKey);
        }

        [Theory]
        [InlineData(AiChoice.OwnKey, "custom", "API key")]
        [InlineData(AiChoice.Gateway, "gateway", "gateway key")]
        public void Setup_AsksForAKeyForTheNewAddress(AiChoice ai, string provider, string keyName)
        {
            var s = With(provider, "https://one.example.com/v1");
            s.Model = "m";
            var answers = new SetupAnswers { Ai = ai, ProviderId = provider, BaseUrl = "https://two.example.com/v1", Model = "m", GuideSkipped = true };

            string error;
            if (provider == "gateway")
            {
                Assert.False(answers.ApplyTo(s, out error));
                Assert.Equal("Enter your " + keyName + " for the new address.", error);
                Assert.True(s.HasStoredKey);   // nothing changed
            }
            else
            {
                Assert.True(answers.ApplyTo(s, out error), error);   // a custom server may need no key
                Assert.False(s.HasStoredKey);
            }
        }

        [Fact]
        public void TeamModelsFile_DoesNotReplaceAnotherProvidersModels()
        {
            var guide = Path.Combine(Path.GetTempPath(), "hs-models-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(guide, "FlareAI"));
            try
            {
                File.WriteAllText(Path.Combine(guide, "FlareAI", "models.json"), "{\"review\":{\"model\":\"claude-team\"},\"standard\":\"claude-team\"}");
                var s = With("openai", "https://api.openai.com/v1");
                Assert.Equal(s.ModelFor(Routing.Standard), s.Routing(guide).For("review-section").Model);
            }
            finally { Directory.Delete(guide, true); }
        }

        [Theory]
        [InlineData("localhost:11434", "http://localhost:11434/v1")]
        [InlineData("127.0.0.1:1234/v1", "http://127.0.0.1:1234/v1")]
        [InlineData("[::1]:8080", "http://[::1]:8080/v1")]
        [InlineData("server.example.com", "https://server.example.com/v1")]
        [InlineData("https://server.example.com/v1/chat/completions", "https://server.example.com/v1")]
        [InlineData("https://server.example.com/v1/chat/completions?api-version=1", "https://server.example.com/v1")]
        [InlineData("https://server.example.com/v1/messages", "https://server.example.com/v1")]
        public void CustomAddress_IsCleaned(string typed, string expected)
        {
            string url, error;
            Assert.True(LlmErrors.TryNormalizeApiUrl(typed, "/v1", out url, out error), error);
            Assert.Equal(expected, url);
        }

        [Theory]
        [InlineData("azure", "https://r.openai.azure.com/openai/deployments/gpt/chat/completions?api-version=2025-01-01", "https://r.openai.azure.com/openai/v1")]
        [InlineData("azure", "https://r.openai.azure.com/openai/responses?api-version=2025-04-01", "https://r.openai.azure.com/openai/v1")]
        [InlineData("azure", "https://r.openai.azure.com/openai", "https://r.openai.azure.com/openai/v1")]
        [InlineData("bedrock", "https://b.example.com/anthropic/v1/messages", "https://b.example.com/anthropic")]
        public void PastedEndpoints_AreAccepted(string provider, string typed, string expected)
        {
            Assert.Equal(expected, LlmClientFactory.ResolveBaseUrl(Providers.Get(provider), typed));
        }

        [Fact]
        public void GatewayAddress_DropsAPastedEndpoint()
        {
            string url, error;
            Assert.True(LlmErrors.TryNormalizeBaseUrl("https://g.example.com/v1/chat/completions", out url, out error));
            Assert.Equal("https://g.example.com", url);
        }

        [Fact]
        public void OnlyA403_MeansTheKeyMayNotUseTheModel()
        {
            var bedrock = LlmErrors.FromHttp(400, "ttl: Extra inputs are not permitted", false, "k", "Amazon Bedrock");
            Assert.Equal(LlmFailure.Http, bedrock.Failure);
            Assert.Contains("not permitted", bedrock.Message);
            Assert.Equal(LlmFailure.Http, LlmErrors.FromHttp(400, "ttl: Extra inputs are not permitted", true, "k").Failure);
            Assert.Equal(LlmFailure.ModelDenied, LlmErrors.FromHttp(403, "no", false, "k", "OpenAI").Failure);
        }

        [Fact]
        public void Errors_NameTheRightThing()
        {
            string url, error;
            Assert.False(LlmErrors.TryNormalizeApiUrl("a b", "/v1", out url, out error));
            Assert.DoesNotContain("gateway", error);
            Assert.False(LlmErrors.TryNormalizeApiUrl("ftp://x", "/v1", out url, out error));
            Assert.DoesNotContain("gateway", error);
            var tls = LlmErrors.FromNetwork(new System.Net.WebException("x", System.Net.WebExceptionStatus.TrustFailure), false, "https://s", "Custom");
            Assert.DoesNotContain("gateway", tls.Message);
            Assert.DoesNotContain("Base URL", LlmErrors.FromHttp(404, "x", false, "k", "OpenAI").Message);
            Assert.Contains("Base URL", LlmErrors.FromHttp(404, "x", false, "k", Providers.Get("azure").Name).Message);
        }

        [Fact]
        public void TheProviderNote_SaysWhereTheTextGoes()
        {
            Assert.Equal("When you use AI, House Style sends your text to OpenAI.", Providers.Get("openai").SendsNote);
            Assert.Equal("When you use AI, House Style sends your text to the server at this address.", Providers.Get("custom").SendsNote);
        }
    }
}
