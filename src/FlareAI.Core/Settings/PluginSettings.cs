using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace FlareAI.Core.Settings
{
    /// <summary>Which backend the plugin talks to.</summary>
    public enum LlmProvider
    {
        AnthropicDirect = 0,
        Bifrost = 1,
        /// <summary>Another provider from providers.json, named by <see cref="PluginSettings.ProviderId"/>.</summary>
        Compatible = 2
    }

    /// <summary>What a provider had while another one is chosen: its address, models and protected key.</summary>
    public sealed class SavedProvider
    {
        public string BaseUrl { get; set; }
        public string Model { get; set; }
        public string FastModel { get; set; }
        public string DeepModel { get; set; }
        public string ProtectedApiKey { get; set; }
    }

    /// <summary>
    /// Persisted at %APPDATA%\FlareAI\settings.json. The API key is DPAPI-protected (CurrentUser scope),
    /// so the file is useless on another machine or account. The key is set in Settings only: no variable or
    /// file outside Settings supplies it.
    /// </summary>
    public sealed class PluginSettings
    {
        public const string DefaultAnthropicBaseUrl = "https://api.anthropic.com";
        /// <summary>What versions up to 0.3.24 wrote for a standard model nobody chose.</summary>
        private const string OldDefaultModel = "claude-sonnet-5-5";
        /// <summary>Names of variables a key might sit in. Never used to get a key: reports only use them to scrub a key from their text.</summary>
        public const string EnvKeyName = "ANTHROPIC_API_KEY";
        public const string GatewayEnvKeyName = "HOUSESTYLE_GATEWAY_KEY";

        public LlmProvider Provider { get; set; }
        /// <summary>The providers.json id, when <see cref="Provider"/> is <see cref="LlmProvider.Compatible"/>.</summary>
        public string ProviderId { get; set; }
        /// <summary>
        /// Each other provider's address, models and key, by id. A key only ever goes to the provider it was entered for.
        /// The properties here hold the chosen provider's.
        /// </summary>
        public System.Collections.Generic.Dictionary<string, SavedProvider> Saved { get; set; }
        /// <summary>
        /// The writer chose "No AI (style rules only)": no AI client is built, even when a key is in the environment.
        /// Style checks work as always. Older settings files don't have it and read as false (AI on), as before.
        /// </summary>
        public bool AiOff { get; set; }
        public string BaseUrl { get; set; }
        public string Model { get; set; }
        public int MaxTokens { get; set; }
        public int TimeoutSeconds { get; set; }
        /// <summary>DPAPI-protected, base64. Never the plaintext key.</summary>
        public string ProtectedApiKey { get; set; }
        public bool WriteDiagnostics { get; set; }
        /// <summary>Log at Debug level for support. Off, the log is at Info in a release build.</summary>
        public bool DebugLogging { get; set; }
        /// <summary>
        /// The team's style guide project: a Flare project with Content\Resources\StyleGuide\Google and \Company. One per
        /// line if there are several (later wins). Empty = the starter guide bundled with the plugin.
        /// </summary>
        public string StyleLayers { get; set; }
        /// <summary>Add the open Flare project's variables, glossary and Resources/StyleGuide folder as the last layer.</summary>
        public bool UseProjectLayer { get; set; }
        /// <summary>After each build of an HTML target, add Markdown per topic + llms.txt to the output.</summary>
        public bool LlmExportAfterBuild { get; set; }
        /// <summary>Mark paragraphs with open proposals in the editor (a margin bar; view only, never saved).</summary>
        public bool ShowMarkers { get; set; }
        /// <summary>Re-lint the topic a moment after typing stops (free: no AI).</summary>
        public bool LiveCheck { get; set; }
        /// <summary>
        /// The checks Lint Topic last ran, "rules" or "rules-ai" (the default). Stored as given: how an unknown value reads
        /// is decided where it is used.
        /// </summary>
        public string LintChecks { get; set; }
        /// <summary>What Change All changes in Fix Grammar: "all", "high", or Medium and High (empty).</summary>
        public string FixChangeAll { get; set; }
        /// <summary>Which fixes Fix Grammar lists: "medium" and up, "high" only, or all (empty).</summary>
        public string FixShow { get; set; }
        /// <summary>Where Fix Grammar learns from Change and Ignore: "off", "team", or this computer (empty).</summary>
        public string FixLearning { get; set; }
        /// <summary>Fix Grammar doesn't say when the writer's choices take a kind of fix off the list.</summary>
        public bool FixQuietWhenHidden { get; set; }
        /// <summary>After saving a topic, show how many style issues it has (never blocks the save).</summary>
        public bool CheckOnSave { get; set; }
        /// <summary>When a build starts, lint the project and show a report (never blocks the build).</summary>
        public bool ReportBeforeBuild { get; set; }
        /// <summary>Fast-tier model (refine, topic assists); empty = the default model. <see cref="Model"/> is the standard tier.</summary>
        public string FastModel { get; set; }
        /// <summary>Deep-tier model (owner edits to the style guide); empty = the default model.</summary>
        public string DeepModel { get; set; }
        /// <summary>Model calls run at once for per-block work.</summary>
        public int Parallelism { get; set; }
        /// <summary>The project check lists suggestions by file instead of by rule (the default).</summary>
        public bool ProjectViewByFile { get; set; }
        /// <summary>The writer hid the "drag this pane's edge to make it wider" tip in the review pane.</summary>
        public bool PaneWidthTipDismissed { get; set; }
        /// <summary>
        /// Check GitHub once a day for a newer release and offer to install it (issue #101).
        /// Settings UI: a "Keep House Style up to date" check box.
        /// </summary>
        public bool AutoUpdate { get; set; }
        // ---- feedback (issue #124) ------------------------------------------------------------------------------

        /// <summary>The House Style feedback service that receives reports.</summary>
        public const string DefaultFeedbackUrl = "https://house-style-feedback.house-style-feedback-worker.workers.dev";
        /// <summary>Points reports at another service (a local test server). Developers and testers only.</summary>
        public const string FeedbackUrlEnvVar = "HOUSESTYLE_FEEDBACK_URL";

        /// <summary>
        /// A random id for this install, sent with reports so the service can rate limit and count repeats. It says nothing
        /// about the writer. Created on first use (<see cref="EnsureClientId"/>).
        /// </summary>
        public string ClientId { get; set; }
        /// <summary>The feedback service's base URL; empty means <see cref="DefaultFeedbackUrl"/>.</summary>
        public string FeedbackUrl { get; set; }
        /// <summary>When House Style hits an error, send the report in the background instead of asking. Off by default.</summary>
        public bool SendErrorReportsAutomatically { get; set; }
        /// <summary>Where a saved report is emailed when the service can't be reached; empty opens the folder instead.</summary>
        public string ReportEmail { get; set; }

        /// <summary>The service in effect: the environment variable, then <see cref="FeedbackUrl"/>, then the default.</summary>
        public string EffectiveFeedbackUrl
        {
            get
            {
                // Only an address on this computer is honoured; a remote one from the environment is ignored.
                var env = FlareAI.Core.Update.UpdateCheck.EnvironmentOverride(Environment.GetEnvironmentVariable(FeedbackUrlEnvVar));
                if (!string.IsNullOrEmpty(env)) return env.TrimEnd('/');
                return (string.IsNullOrEmpty(FeedbackUrl) ? DefaultFeedbackUrl : FeedbackUrl).TrimEnd('/');
            }
        }

        private static string _sessionClientId;

        /// <summary>
        /// This install's id, created when missing. It is saved only when a settings file exists already (saving one would
        /// count as finishing first-run setup); until then the same id is used for the rest of the session.
        /// </summary>
        public static string EnsureClientId()
        {
            var s = Load();
            Guid g;
            if (!string.IsNullOrEmpty(s.ClientId) && Guid.TryParse(s.ClientId, out g)) return g.ToString("D");
            if (_sessionClientId == null) _sessionClientId = Guid.NewGuid().ToString("D");
            if (File.Exists(SettingsPath))
            {
                s.ClientId = _sessionClientId;
                try { s.Save(); } catch (Exception ex) { Diagnostics.Log("client id", ex); }
            }
            return _sessionClientId;
        }

        // ---- providers ----------------------------------------------------------------

        /// <summary>"gateway", or the providers.json id of the chosen provider.</summary>
        [JsonIgnore]
        public string CurrentProvider
        {
            get
            {
                if (Provider == LlmProvider.Bifrost) return FlareAI.Core.Llm.Providers.Gateway;
                if (Provider == LlmProvider.Compatible && !string.IsNullOrEmpty(ProviderId)) return ProviderId;
                return FlareAI.Core.Llm.Providers.Anthropic;
            }
        }

        /// <summary>Changes provider, putting the current one's address, models and key aside and taking up the other's.</summary>
        public void SelectProvider(string id)
        {
            var was = CurrentProvider;
            if (string.IsNullOrEmpty(id) || id == was) return;
            if (Saved == null) Saved = new System.Collections.Generic.Dictionary<string, SavedProvider>();
            Saved[was] = new SavedProvider { BaseUrl = BaseUrl, Model = Model, FastModel = FastModel, DeepModel = DeepModel, ProtectedApiKey = ProtectedApiKey };
            SavedProvider kept;
            if (!Saved.TryGetValue(id, out kept) || kept == null)
            {
                var def = FlareAI.Core.Llm.Providers.Find(id);
                kept = new SavedProvider { BaseUrl = id == FlareAI.Core.Llm.Providers.Gateway ? "" : def == null ? DefaultAnthropicBaseUrl : def.BaseUrl };
            }
            Saved.Remove(id);
            BaseUrl = kept.BaseUrl;
            Model = kept.Model;
            FastModel = kept.FastModel;
            DeepModel = kept.DeepModel;
            ProtectedApiKey = kept.ProtectedApiKey;
            Provider = id == FlareAI.Core.Llm.Providers.Gateway ? LlmProvider.Bifrost
                     : id == FlareAI.Core.Llm.Providers.Anthropic ? LlmProvider.AnthropicDirect : LlmProvider.Compatible;
            ProviderId = Provider == LlmProvider.Compatible ? id : null;
        }

        /// <summary>
        /// A stored key belongs to the server it was entered for. The key, when this address still names that server;
        /// null otherwise, so it is never sent to another one.
        /// </summary>
        public string KeyFor(string address) { return SameServer(address) ? ResolveApiKey() : null; }

        /// <summary>Sets the address, dropping the stored key when it names another server.</summary>
        public void SetAddress(string address)
        {
            if (!SameServer(address)) ProtectedApiKey = null;
            BaseUrl = address;
        }

        /// <summary>Whether this address names the server the stored key was entered for.</summary>
        public bool SameServer(string address)
        {
            var stored = Server(BaseUrl);
            return stored == null || stored == Server(address);
        }

        /// <summary>The host and port an address names (a blank one is the provider's own); null when there is none.</summary>
        private string Server(string address)
        {
            var def = FlareAI.Core.Llm.Providers.Find(CurrentProvider);
            var text = !string.IsNullOrWhiteSpace(address) ? address : def == null ? null : def.BaseUrl;
            return FlareAI.Core.Llm.Providers.Server(text);
        }

        /// <summary>Removes every provider's stored key.</summary>
        public void ClearKeys()
        {
            ProtectedApiKey = null;
            if (Saved != null) foreach (var kept in Saved.Values) if (kept != null) kept.ProtectedApiKey = null;
        }

        /// <summary>Every stored key, so reports can blank them from their text.</summary>
        public System.Collections.Generic.List<string> StoredKeys()
        {
            var keys = new System.Collections.Generic.List<string> { ResolveApiKey() };
            if (Saved != null) foreach (var kept in Saved.Values) if (kept != null) keys.Add(Unprotect(kept.ProtectedApiKey));
            keys.RemoveAll(string.IsNullOrEmpty);
            return keys;
        }

        /// <summary>
        /// The model asked for in a tier at a provider: the writer's, then the provider's default, then (fast and deep) the
        /// standard one. Null when there is none. The gateway's default is <see cref="FlareAI.Core.Llm.GatewayDefault"/>.
        /// </summary>
        public string ModelFor(string tier)
        {
            var def = FlareAI.Core.Llm.Providers.Find(CurrentProvider);
            var typed = tier == FlareAI.Core.Llm.Routing.Fast ? FastModel : tier == FlareAI.Core.Llm.Routing.Deep ? DeepModel : Model;
            if (!string.IsNullOrEmpty(typed)) return typed.Trim();
            var preset = def == null ? null : def.DefaultModel(tier);
            if (!string.IsNullOrEmpty(preset)) return preset;
            return tier == FlareAI.Core.Llm.Routing.Standard ? null : ModelFor(FlareAI.Core.Llm.Routing.Standard);
        }

        /// <summary>The routing in effect: these settings, then the team's FlareAI\models.json in the style guide.</summary>
        public FlareAI.Core.Llm.Routing Routing(string guideRoot)
        {
            if (Provider != LlmProvider.Bifrost)
                return new FlareAI.Core.Llm.Routing(ModelFor(FlareAI.Core.Llm.Routing.Fast), ModelFor(FlareAI.Core.Llm.Routing.Standard),
                                                    ModelFor(FlareAI.Core.Llm.Routing.Deep)).WithTeamFile(guideRoot, Provider == LlmProvider.AnthropicDirect);
            return new FlareAI.Core.Llm.Routing(string.IsNullOrEmpty(FastModel) ? null : FastModel, string.IsNullOrEmpty(Model) ? null : Model,
                                                string.IsNullOrEmpty(DeepModel) ? null : DeepModel,
                                                FlareAI.Core.Llm.GatewayDefault.Current(BaseUrl, ResolveApiKey())).WithTeamFile(guideRoot, true, true);
        }
        /// <summary>
        /// Shared team feedback folder (a synced OneDrive/SharePoint folder, network share, or repo writers can push to);
        /// each writer appends to their own file there. Empty = decisions stay in the personal log only.
        /// </summary>
        public string FeedbackFolder { get; set; }

        /// <summary>The style guide shipped with the plugin: the starter project, and the Google rules for guides without them.</summary>
        public static string BundledGuide(string pluginDir) { return System.IO.Path.Combine(pluginDir, "StyleGuide"); }

        /// <summary>
        /// The writer's own style guide (%APPDATA%\FlareAI\StyleGuide): where rule changes go when no team guide is
        /// configured, because the plugin folder (Program Files) is read-only for standard users. It holds only the
        /// writer's changes, as a layer after the bundled guide.
        /// </summary>
        public static string UserGuidePath { get { return Path.Combine(SettingsDirectory, "StyleGuide"); } }

        /// <summary>
        /// The style guide projects in effect, in order: the configured team guides, or the bundled guide; then the writer's
        /// own guide (their changes only) once it exists. With a team guide the bundled guide's starter rules don't apply:
        /// the team's guide is its whole rulebook. Plugin updates still reach the writer through Google's rules. A writer's guide in the old layout (a full copy of the bundled one)
        /// is upgraded here first (<see cref="FlareAI.Core.Style.GuideSeed.Upgrade"/>); if that fails it stands in for the
        /// read-only guide as before, so the writer's changes still apply.
        /// </summary>
        /// <param name="userGuide">The writer's own guide (default <see cref="UserGuidePath"/>; tests pass another).</param>
        public System.Collections.Generic.List<string> GuideRoots(string pluginDir, string userGuide = null)
        {
            var list = Configured(pluginDir);
            var readOnly = ReadOnlyGuide(pluginDir);
            if (list.Count == 0) list.Add(readOnly);
            var mine = userGuide ?? UserGuidePath;
            if (!FlareAI.Core.Style.GuideSeed.IsSeeded(mine) || list.Exists(g => string.Equals(g, mine.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) return list;
            // The writer's own changes apply after a team guide too, not only after the bundled guide.
            if (FlareAI.Core.Style.GuideSeed.Upgrade(readOnly ?? BundledGuide(pluginDir), mine)) list.Add(mine);
            else if (readOnly != null) list[list.Count - 1] = mine;
            return list;
        }

        /// <summary>
        /// Where rule changes are written: the last configured team guide, or the writer's own guide when none is configured
        /// (or the configured one is inside the plugin folder). Never the plugin folder.
        /// </summary>
        public string GuideRoot(string pluginDir, string userGuide = null)
        {
            var list = Configured(pluginDir);
            return ReadOnlyGuide(pluginDir) == null ? list[list.Count - 1] : userGuide ?? UserGuidePath;
        }

        /// <summary>
        /// The read-only guide the writer's own guide is layered after (and takes its layer name from): the bundled guide,
        /// or a configured guide inside the plugin folder. Null when rule changes go to a team guide.
        /// </summary>
        public string ReadOnlyGuide(string pluginDir)
        {
            var list = Configured(pluginDir);
            if (list.Count == 0) return BundledGuide(pluginDir);
            return IsUnder(list[list.Count - 1], pluginDir) ? list[list.Count - 1] : null;
        }

        /// <summary>True when a team style guide (outside the plugin folder) is configured.</summary>
        public bool HasTeamGuide(string pluginDir) { return ReadOnlyGuide(pluginDir) == null; }

        private System.Collections.Generic.List<string> Configured(string pluginDir)
        {
            var list = new System.Collections.Generic.List<string>();
            foreach (var line in (StyleLayers ?? "").Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.Trim().Length > 0) list.Add(line.Trim().Replace("{PluginDir}", pluginDir).TrimEnd('\\'));
            return list;
        }

        /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
        public static bool IsUnder(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder)) return false;
            try
            {
                var p = Path.GetFullPath(path).TrimEnd('\\', '/') + "\\";
                var f = Path.GetFullPath(folder).TrimEnd('\\', '/') + "\\";
                return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        public PluginSettings()
        {
            StartOnPreferred();
            MaxTokens = 4096;
            TimeoutSeconds = 90;
            WriteDiagnostics = true;
            StyleLayers = "";
            UseProjectLayer = true;
            ShowMarkers = LiveCheck = CheckOnSave = ReportBeforeBuild = true;
            LintChecks = "rules-ai";
            AutoUpdate = true;
        }

        private void StartOnPreferred()
        {
            var def = FlareAI.Core.Llm.Providers.Find(FlareAI.Core.Llm.Providers.Preferred);
            Provider = def == null ? LlmProvider.AnthropicDirect : LlmProvider.Compatible;
            ProviderId = def == null ? null : def.Id;
            BaseUrl = def == null ? DefaultAnthropicBaseUrl : def.BaseUrl;
            Model = null;
        }

        /// <summary>
        /// A file that doesn't say which provider or address its key is for (written by hand or by a script) means what it did
        /// when Anthropic was the default. Otherwise the key would go to the provider a new install starts on.
        /// </summary>
        private void KeepKeyWithItsProvider(Newtonsoft.Json.Linq.JObject file)
        {
            Func<string, bool> says = name => file.GetValue(name, StringComparison.OrdinalIgnoreCase) != null;
            if (!says("Provider") && HasStoredKey) Provider = LlmProvider.AnthropicDirect;
            if (says("BaseUrl") || CurrentProvider == FlareAI.Core.Llm.Providers.Preferred) return;
            var def = FlareAI.Core.Llm.Providers.Find(CurrentProvider);
            BaseUrl = def == null ? "" : def.BaseUrl;
        }

        /// <summary>
        /// Settings saved by an older version. It wrote its default model's name where nobody had chosen one: at a gateway, whose
        /// model box showed it as Default, that means Default again. With an Anthropic key the box showed the name, so it stays
        /// as the writer's model. Settings that never had a key start where a new install does.
        /// </summary>
        private void FromOlderVersion()
        {
            if (Provider != LlmProvider.Compatible) ProviderId = null;
            if (Provider == LlmProvider.Bifrost && Model == OldDefaultModel) Model = null;
            SavedProvider kept;
            if (Saved != null && Saved.TryGetValue(FlareAI.Core.Llm.Providers.Gateway, out kept) && kept != null && kept.Model == OldDefaultModel) kept.Model = null;
            var usual = string.IsNullOrEmpty(BaseUrl) || BaseUrl.TrimEnd('/') == DefaultAnthropicBaseUrl;
            if (Provider == LlmProvider.AnthropicDirect && usual && Model == OldDefaultModel && !HasStoredKey && (Saved == null || Saved.Count == 0)
                && string.IsNullOrEmpty(FastModel) && string.IsNullOrEmpty(DeepModel)) StartOnPreferred();
        }

        // ---- key handling -------------------------------------------------------------

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("FlareAI.v1");

        public void SetApiKey(string plaintext)
        {
            if (string.IsNullOrEmpty(plaintext)) { ProtectedApiKey = null; return; }
            var bytes = Encoding.UTF8.GetBytes(plaintext);
            var enc = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
            ProtectedApiKey = Convert.ToBase64String(enc);
        }

        /// <summary>The key saved in Settings, or null. Never taken from anywhere else.</summary>
        public string ResolveApiKey() { return Unprotect(ProtectedApiKey); }

        private static string Unprotect(string protectedKey)
        {
            if (!string.IsNullOrEmpty(protectedKey))
            {
                try
                {
                    var dec = ProtectedData.Unprotect(Convert.FromBase64String(protectedKey), Entropy, DataProtectionScope.CurrentUser);
                    return Encoding.UTF8.GetString(dec);
                }
                catch (CryptographicException) { /* different user or machine: no usable key */ }
                catch (FormatException) { /* damaged file */ }
            }
            return null;
        }

        public bool HasStoredKey { get { return !string.IsNullOrEmpty(ProtectedApiKey); } }

        // ---- persistence --------------------------------------------------------------

        public static string SettingsDirectory
        {
            get { return FlareAI.Core.Paths.Root; }   // %APPDATA%\FlareAI unless redirected
        }

        public static string SettingsPath { get { return FlareAI.Core.Paths.Settings; } }

        /// <summary>What <see cref="Load"/> couldn't use, so that <see cref="Save"/> doesn't put the defaults in its place.</summary>
        private KeptFile _unread;

        /// <summary>Another program held the settings file when these were loaded, so these are the defaults and can't be saved.</summary>
        [JsonIgnore] public bool CouldNotRead { get { return _unread == KeptFile.NotRead; } }

        public static PluginSettings Load()
        {
            var unread = KeptFile.None;
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                    var s = JsonConvert.DeserializeObject<PluginSettings>(json);
                    if (s != null)
                    {
                        s.KeepKeyWithItsProvider(Newtonsoft.Json.Linq.JObject.Parse(json));
                        s.FromOlderVersion();
                        try { FlareAI.Core.Logging.Log.Current.Debug("settings_read", "count", SettingCount()); } catch (Exception) { }
                        return s;
                    }
                }
            }
            catch (Exception ex) { unread = KeptFiles.Why(ex); }   // damaged or held by another program: defaults for now
            return new PluginSettings { _unread = unread };
        }

        /// <summary>A separate copy, for previews that must not change these settings.</summary>
        public PluginSettings Clone()
        {
            return JsonConvert.DeserializeObject<PluginSettings>(JsonConvert.SerializeObject(this));
        }

        public void Save()
        {
            // FromOlderVersion reads this bare name at a gateway as nobody's choice, so a writer's own is saved in the gateway's form.
            if (Provider == LlmProvider.Bifrost && Model == OldDefaultModel) Model = FlareAI.Core.Llm.BifrostClient.ModelName(Model);
            Directory.CreateDirectory(SettingsDirectory);
            if (_unread == KeptFile.NotRead)
                throw new IOException("House Style couldn't read your settings, so it didn't save over them. Close any other program that is using " + SettingsPath + ", then try again.");
            if (_unread == KeptFile.Damaged) KeptFiles.SetAside(SettingsPath);
            _unread = KeptFile.None;
            File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(this, Formatting.Indented), Encoding.UTF8);
            try { FlareAI.Core.Logging.Log.Current.Info("settings_write", "setting", "names", "count", SettingCount()); } catch (Exception) { }
        }

        private static int SettingCount()
        {
            return typeof(PluginSettings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Length;
        }
    }
}
