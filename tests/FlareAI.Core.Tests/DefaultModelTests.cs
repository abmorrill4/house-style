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

        // ---- findings that are not findings ---------------------------------------------------------------------

        private static int Kept(string why, string replacement = null)
        {
            var doc = new System.Xml.XmlDocument();
            doc.LoadXml("<p>Skip this step if your role does not change.</p>");
            var map = RunMap.Of(new List<System.Xml.XmlNode> { doc.DocumentElement });
            var f = new JObject { ["run_id"] = "r1", ["excerpt"] = "Skip this step", ["replacement"] = replacement, ["rule_id"] = "general", ["rule"] = "x", ["severity"] = "suggestion", ["why"] = why };
            int dropped;
            var list = Contracts.ReadReview(new JObject { ["findings"] = new JArray(f) }, map, out dropped);
            Assert.Equal(1, list.Count + dropped);
            return list.Count;
        }

        [Theory]
        [InlineData("Each is fine here; no change needed.")]
        [InlineData("Consistent with the rule, so no finding needed here.")]
        [InlineData("Weak; skip.")]
        [InlineData("Unverified; skip")]
        public void AFindingThatSaysNothingIsWrong_IsDropped(string why) { Assert.Equal(0, Kept(why)); }

        [Theory]
        [InlineData("Say which steps to skip.")]
        [InlineData("Tell the reader when no change is saved.")]
        [InlineData("The link text doesn't say what the reader can skip to.")]
        public void AFindingThatOnlyMentionsSkippingOrChange_Stays(string why) { Assert.Equal(1, Kept(why)); }

        [Fact]
        public void AFindingWithAFix_StaysWhateverItsReasonSays() { Assert.Equal(1, Kept("No change needed.", "Skip the step")); }
    }
}
