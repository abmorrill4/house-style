using FlareAI.Core.Feedback;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using Newtonsoft.Json;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class ProviderSettingsTests
    {
        [Fact]
        public void EachProvider_KeepsItsOwnKeyAndModels_AndTheyRoundTrip()
        {
            var s = new PluginSettings();
            s.SelectProvider("anthropic");
            s.SetApiKey("sk-ant-one-1234567890");
            AiChoices.Apply(s, AiChoice.OwnKey, "openai");
            Assert.False(s.HasStoredKey);                       // another provider's key is never carried over
            Assert.Equal("https://api.openai.com/v1", s.BaseUrl);
            s.SetApiKey("sk-openai-two-1234567890");
            s.Model = "gpt-6.1-terra";

            var saved = JsonConvert.SerializeObject(s);
            Assert.DoesNotContain("sk-ant-one", saved);
            Assert.DoesNotContain("sk-openai-two", saved);

            var back = JsonConvert.DeserializeObject<PluginSettings>(saved);
            Assert.Equal("openai", back.CurrentProvider);
            Assert.Equal("sk-openai-two-1234567890", back.ResolveApiKey());
            AiChoices.Apply(back, AiChoice.OwnKey, "anthropic");
            Assert.Equal("sk-ant-one-1234567890", back.ResolveApiKey());
            Assert.Equal(LlmProvider.AnthropicDirect, back.Provider);
            Assert.Null(back.Model);
            Assert.Equal("claude-haiku-5-5", back.Routing(null).For("review").Model);
            AiChoices.Apply(back, AiChoice.OwnKey, "openai");
            Assert.Equal("gpt-6.1-terra", back.Model);

            AiChoices.Apply(back, AiChoice.None);
            Assert.Empty(back.StoredKeys());                    // No AI removes every key
        }

        [Fact]
        public void SettingsFromBeforeProviders_ReadAsTheyWere()
        {
            var s = JsonConvert.DeserializeObject<PluginSettings>("{\"Provider\":0,\"BaseUrl\":\"https://api.anthropic.com\",\"Model\":\"claude-opus-5-5\"}");
            Assert.Equal("anthropic", s.CurrentProvider);
            Assert.Equal("claude-opus-5-5", s.Routing(null).For("review").Model);
            var gateway = JsonConvert.DeserializeObject<PluginSettings>("{\"Provider\":1,\"BaseUrl\":\"https://gw.example.com\"}");
            Assert.Equal("gateway", gateway.CurrentProvider);
        }

        [Fact]
        public void AnotherProvider_RoutesItsOwnModels()
        {
            var s = new PluginSettings();
            s.SelectProvider("gemini");
            var routing = s.Routing(null);
            Assert.Equal("gemini-helium", routing.For("review").Model);
            Assert.Equal("gemini-3.5-flash-lite", routing.For("refine").Model);

            s.SelectProvider("custom");
            s.Model = "llama";
            Assert.Equal("llama", s.Routing(null).For("refine").Model);   // one name is enough
        }

        [Fact]
        public void Setup_AsksForWhatAProviderNeeds()
        {
            var s = new PluginSettings();
            string error;
            Assert.False(new SetupAnswers { Ai = AiChoice.OwnKey, ProviderId = "azure", Key = "k", Model = "" }.ApplyTo(s, out error));
            Assert.Contains("address", error);
            Assert.False(new SetupAnswers { Ai = AiChoice.OwnKey, ProviderId = "custom", BaseUrl = "http://localhost:11434/v1", Model = "" }.ApplyTo(s, out error));
            Assert.Equal("Enter a standard model name.", error);
            Assert.True(new SetupAnswers { Ai = AiChoice.OwnKey, ProviderId = "custom", BaseUrl = "http://localhost:11434/v1", Model = "llama" }.ApplyTo(s, out error), error);
            Assert.True(AiSwitch.CanTurnOn(s));                  // a local server needs no key
            Assert.NotNull(LlmClientFactory.Create(s));
            Assert.Equal("AI: My own API key (Custom (OpenAI-compatible)).", FirstRun.Summary(s).Split('\n')[0]);
        }

        [Fact]
        public void Reports_NeverCarryAnyStoredKey_AndNameTheProvider()
        {
            var s = new PluginSettings();
            s.SetApiKey("plain-first-key-0001");
            s.SelectProvider("mistral");
            s.SetApiKey("plain-second-key-0002");
            Assert.Equal(new[] { "plain-second-key-0002", "plain-first-key-0001" }, s.StoredKeys().ToArray());
            var safe = ReportBuilder.SafeSettings(s);
            Assert.Equal("mistral", safe["provider"]);
            Assert.False((bool)safe["custom_address"]);
            Assert.DoesNotContain("plain-", JsonConvert.SerializeObject(safe));
        }
    }
}
