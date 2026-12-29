using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Which model someone gets who never chose one, on a new install and with settings an older version saved.</summary>
    [Collection("Core statics")]
    public class DefaultModelTests : IDisposable
    {
        private static readonly string[] Tasks = { "refine", "assist", "review", "rewrite", "draft" };
        private readonly string _oldRoot, _dir;

        public DefaultModelTests()
        {
            _oldRoot = FlareAI.Core.Paths.Root;
            _dir = Path.Combine(Path.GetTempPath(), "flareai-default-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            FlareAI.Core.Paths.Root = _dir;
        }

        public void Dispose()
        {
            FlareAI.Core.Paths.Root = _oldRoot;
            try { Directory.Delete(_dir, true); } catch (Exception) { }
        }

        /// <summary>Settings as version 0.3.24 wrote them: a model name even where nobody chose one.</summary>
        private static PluginSettings Old(int provider, string model, bool key, string more = "")
        {
            var protectedKey = new PluginSettings();
            protectedKey.SetApiKey("fake-key-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(Paths.Settings, "{\"Provider\":" + provider + ",\"BaseUrl\":\"" + (provider == 1 ? "https://gw.example.com" : "https://api.anthropic.com") + "\",\"Model\":\"" + model + "\""
                                              + (key ? ",\"ProtectedApiKey\":" + JsonConvert.ToString(protectedKey.ProtectedApiKey) : "") + more + "}");
            return PluginSettings.Load();
        }

        private static string[] ModelsOf(PluginSettings s) { return Tasks.Select(t => s.Routing(null).For(t).Model).Distinct().ToArray(); }

        [Theory]
        [InlineData("openai", "gpt-6-luna")]
        [InlineData("anthropic", "claude-haiku-5-5")]
        [InlineData("bedrock", "anthropic.claude-haiku-5-5")]
        [InlineData("gateway", "openai/gpt-6-luna")]
        public void EveryTask_HasTheProvidersOneDefault(string provider, string model)
        {
            var s = new PluginSettings();
            s.SelectProvider(provider);
            Assert.Equal(new[] { model }, ModelsOf(s));
        }

        [Fact]
        public void AGatewayInstall_ThatNeverChose_FollowsTheDefault_AndOneThatChoseKeepsItsModel()
        {
            Assert.Equal(new[] { "openai/gpt-6-luna" }, ModelsOf(Old(1, "claude-sonnet-5-5", true)));
            Assert.Equal("anthropic/claude-sonnet-5-5", Old(1, "anthropic/claude-sonnet-5-5", true).Routing(null).For("review").Model);
            Assert.Equal("claude-opus-5-5", Old(1, "claude-opus-5-5", true).Routing(null).For("review").Model);
        }

        [Fact]
        public void AnAnthropicInstall_KeepsItsKeyProviderAndTheModelItsSettingsShowed()
        {
            var s = Old(0, "claude-sonnet-5-5", true);
            Assert.Equal("anthropic", s.CurrentProvider);
            Assert.True(s.HasStoredKey);
            Assert.Equal("claude-sonnet-5-5", s.Routing(null).For("review").Model);
            Assert.Equal("claude-haiku-5-5", s.Routing(null).For("draft").Model);
        }

        [Fact]
        public void SettingsThatNeverHadAKey_StartWhereANewInstallDoes_AndNoAiStaysOff()
        {
            var s = Old(0, "claude-sonnet-5-5", false, ",\"AiOff\":true");
            Assert.Equal("openai", s.CurrentProvider);
            Assert.Equal(new PluginSettings().BaseUrl, s.BaseUrl);
            Assert.True(s.AiOff);
        }

        [Theory]
        [InlineData("\"Provider\":0,", "anthropic", "https://api.anthropic.com")]
        [InlineData("", "anthropic", "https://api.anthropic.com")]
        [InlineData("\"Provider\":1,", "gateway", "")]
        [InlineData("\"Provider\":2,\"ProviderId\":\"mistral\",", "mistral", "https://api.mistral.ai/v1")]
        [InlineData("\"Provider\":2,\"ProviderId\":\"openai\",", "openai", "https://api.openai.com/v1")]
        public void AKeyWithoutAnAddress_IsNotSentToAnotherProvider(string provider, string current, string address)
        {
            var protectedKey = new PluginSettings();
            protectedKey.SetApiKey("fake-key-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(Paths.Settings, "{" + provider + "\"ProtectedApiKey\":" + JsonConvert.ToString(protectedKey.ProtectedApiKey) + "}");
            var s = PluginSettings.Load();
            Assert.True(s.HasStoredKey);
            Assert.Equal(current, s.CurrentProvider);
            Assert.Equal(address, s.BaseUrl);
        }

        [Fact]
        public void AnAddressOfTheWritersOwn_IsKept_WithoutAKey()
        {
            File.WriteAllText(Paths.Settings, "{\"Provider\":0,\"BaseUrl\":\"https://proxy.example.com\",\"Model\":\"claude-sonnet-5-5\"}");
            var s = PluginSettings.Load();
            Assert.Equal("anthropic", s.CurrentProvider);
            Assert.Equal("https://proxy.example.com", s.BaseUrl);
        }

        [Fact]
        public void AGatewaySetAside_FollowsTheDefaultToo_WhenTheWriterGoesBackToIt()
        {
            var s = Old(0, "claude-opus-5-5", true, ",\"Saved\":{\"gateway\":{\"BaseUrl\":\"https://gw.example.com\",\"Model\":\"claude-sonnet-5-5\"}}");
            s.SelectProvider("gateway");
            Assert.Equal("https://gw.example.com", s.BaseUrl);
            Assert.Equal(new[] { "openai/gpt-6-luna" }, ModelsOf(s));
        }

        [Fact]
        public void AnotherProvidersInstall_IsUntouched()
        {
            var s = new PluginSettings();
            s.SelectProvider("mistral");
            s.SetApiKey("fake-key-0123456789");
            var before = ModelsOf(s);
            s.Save();
            Assert.Equal("mistral", PluginSettings.Load().CurrentProvider);
            Assert.Equal(before, ModelsOf(PluginSettings.Load()));
        }

        [Fact]
        public void ASonnetNameTypedForAGateway_IsStillThereAfterFlareCloses()
        {
            var s = new PluginSettings { Provider = LlmProvider.Bifrost, BaseUrl = "https://gw.example.com", Model = "claude-sonnet-5-5" };
            s.Save();
            Assert.Equal("anthropic/claude-sonnet-5-5", PluginSettings.Load().Routing(null).For("review").Model);
        }
    }
}
