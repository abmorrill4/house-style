using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// Settings in four tabs: AI, Style guide (with the team feedback folder), Linting, Advanced. The key is DPAPI-protected on save and never shown back.
    /// Which AI fields show for each choice comes from <see cref="AiChoices"/> (Core), shared with first-run setup.
    /// </summary>
    public sealed class SettingsForm : Form
    {
        private readonly ListBox _layers;
        private readonly TextBox _feedback;
        private readonly Button _addGuide, _removeGuide, _browseFeedback, _refreshModels, _test, _runSetup;
        private readonly Label _lintGuideStatus, _guideStatus, _feedbackStatus, _modelStatus, _testResult, _keyLabel, _keyStatus;
        private readonly Label _providerNote, _urlHint, _modelNote;
        private readonly ComboBox _provider;
        private readonly StackLayout.Block _providerBlock, _modelBlock;
        /// <summary>The settings as the AI tab shows them: the chosen provider's address, models and key. Not saved as is.</summary>
        private readonly PluginSettings _draft;
        /// <summary>Providers whose stored key is removed on Save.</summary>
        private readonly HashSet<string> _removedKeys = new HashSet<string>();
        private readonly CheckBox _projectLayer, _llmExport, _markers, _live, _onSave, _beforeBuild, _diag, _debugLog, _autoUpdate, _autoReports, _tellHidden;
        private readonly ComboBox _show, _changeAll, _learn;
        private readonly Label _updateStatus;
        private readonly StackLayout _guide, _adv;
        private readonly string _pluginDir;
        private readonly Func<string> _whyUpdatesOff;
        private readonly RadioButton[] _choices;
        private readonly ComboBox _model, _fastModel, _deepModel;
        private readonly TextBox _baseUrl, _key, _timeout;
        private readonly TabControl _tabs;
        private readonly StackLayout _ai;
        private readonly StackLayout.Block _urlBlock, _keyBlock, _testBlock, _aiNoteBlock, _noAiBlock;
        private readonly LinkLabel _clearKey;
        private readonly PluginSettings _settings;

        /// <summary>True when the writer chose "Run setup again": Settings closed without saving and setup should start.</summary>
        public bool RunSetupRequested { get; private set; }
        /// <summary>True when the writer chose "Start the Tour Again": Settings closed without saving and the tour should start.</summary>
        public bool TourRequested { get; private set; }

        private const string GatewayHint = "The address your admin gave you, e.g. https://gateway.example.com";

        private static ComboBox Picker(int chosen, params string[] choices)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
            box.Items.AddRange(choices);
            box.SelectedIndex = chosen;
            return box;
        }

        /// <param name="pluginDir">The plugin folder (the folder House Style runs from), or null.</param>
        /// <param name="whyUpdatesOff">Why automatic updates are off now (<c>UpdateFlow.WhyOff</c>), null when they are on.</param>
        /// <param name="exportLlm">Export for LLMs, from the Advanced tab (null hides the button).</param>
        /// <param name="diagnostics">Diagnostics, from the Advanced tab (null hides the button).</param>
        /// <param name="reportProblem">Report a Problem, from the Advanced tab (null hides the button).</param>
        public SettingsForm(string pluginDir = null, Func<string> whyUpdatesOff = null,
                            Action<IWin32Window> exportLlm = null, Action<IWin32Window> diagnostics = null, Action<IWin32Window> reportProblem = null)
        {
            _settings = PluginSettings.Load();
            _draft = _settings.Clone();
            _pluginDir = pluginDir;
            _whyUpdatesOff = whyUpdatesOff;

            Text = "House Style — Settings";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.None;   // sizes below are measured at the real DPI and font
            var scale = DeviceDpi / 96f;

            // The tab control is in the form before the pages are filled, so the pages measure text with the dialog font.
            _tabs = new TabControl { Left = (int)(8 * scale), Top = (int)(8 * scale) };
            Controls.Add(_tabs);
            var aiPage = Page("AI"); var guidePage = Page("Style guide"); var checkPage = Page("Linting"); var advPage = Page("Advanced");

            // ---- AI ----------------------------------------------------------------------------------------------
            var ai = _ai = new StackLayout(aiPage, scale);
            ai.Heading("How should House Style use AI?");
            _choices = ai.Choices("How House Style uses AI", AiChoices.All.Select(AiChoices.Label).ToArray(), ai.S(8));
            foreach (var r in _choices) r.CheckedChanged += (s, e) => { if (((RadioButton)s).Checked) OnChoiceChanged(); };

            _providerBlock = ai.Begin();
            _provider = ai.Row("Provider", ModelCombo.NewProvider());
            ModelCombo.SelectProvider(_provider, AiChoices.ProviderFor(_settings, AiChoice.OwnKey, null));
            _provider.SelectedIndexChanged += (s, e) => OnChoiceChanged();
            _providerNote = ai.Status(2);

            _urlBlock = ai.Begin();
            _baseUrl = ai.Row("Base URL", new TextBox { Text = _settings.BaseUrl });
            _urlHint = ai.Status(1);
            _baseUrl.Leave += (s, e) =>   // show what will be used, and whether it needs its own key
            {
                string url, err;
                if (_baseUrl.Text.Trim().Length > 0 && CleanUrl(_shownProvider, _baseUrl.Text.Trim(), out url, out err)) _baseUrl.Text = url;
                RefreshKeyStatus();
            };

            _keyBlock = ai.Begin();
            _key = ai.Row("API key", new TextBox { UseSystemPasswordChar = true });
            _keyLabel = (Label)_key.Tag;
            _key.Leave += (s, e) => { if (_key.Text.Trim().Length > 0 && _key.Text.Trim() != _loadedKey) LoadModels(); };
            // The link sits beside the key status, so it takes no line of its own.
            var clearKey = _clearKey = ai.Add(new LinkLabel { Text = "Remove the stored key", AutoSize = true, Top = ai.Y });
            clearKey.Left = ai.FieldLeft + ai.FieldWidth - clearKey.PreferredWidth;
            clearKey.LinkClicked += (s, e) => { _removedKeys.Add(_draft.CurrentProvider); _draft.SetApiKey(null); _key.Text = ""; RefreshKeyStatus(); _keyStatus.Text += " Save to apply."; };
            _keyStatus = ai.Status(2);
            _keyStatus.Width = ai.FieldWidth - clearKey.PreferredWidth - ai.S(8);

            _testBlock = ai.Begin();
            _test = ai.Add(new Button { Text = "Test connection", AutoSize = true, Left = ai.FieldLeft, Top = ai.Y });
            _test.Click += (s, e) => TestConnection();
            var testW = _test.PreferredSize.Width + ai.S(10);
            _testResult = ai.Add(new LiveLabel { AutoSize = false, Text = "", Left = ai.FieldLeft + testW, Top = ai.Y + ai.S(4), Width = ai.FieldWidth - testW, Height = (Font.Height + 1) * 6, ForeColor = SystemColors.GrayText });
            ai.Y += Math.Max(_test.PreferredSize.Height + ai.S(4), _testResult.Height + ai.S(4)) + ai.S(4);

            _modelBlock = ai.Begin();
            _model = ai.Row("Model (standard)", ModelCombo.New());
            _fastModel = ai.Row("Fast model", ModelCombo.New());
            _deepModel = ai.Row("Deep model", ModelCombo.New());
            _modelNote = ai.Status(2);
            _refreshModels = ai.Add(new Button { Text = "Refresh", AutoSize = true, Left = ai.FieldLeft, Top = ai.Y });
            _refreshModels.Click += (s, e) => LoadModels();
            var refreshW = _refreshModels.PreferredSize.Width + ai.S(10);
            _modelStatus = ai.Add(new LiveLabel { Text = "", AutoSize = false, Left = ai.FieldLeft + refreshW, Top = ai.Y + ai.S(4), Width = ai.FieldWidth - refreshW, Height = (Font.Height + 1) * 2, ForeColor = SystemColors.GrayText });
            ai.Y += Math.Max(_refreshModels.PreferredSize.Height + ai.S(4), _modelStatus.Height + ai.S(4));
            _models = new ModelInfo[0];

            _aiNoteBlock = ai.Begin();
            ai.Note("AI runs only when you ask for it, in Lint Topic's wording review, Rewrite, Ask AI, Topic Metadata and Test Rules. " +
                    "Linting as you type, on save, before a build and Lint Project never use AI and cost nothing.", true);

            _noAiBlock = ai.Begin();
            ai.Note("Without AI, House Style still lints your writing as you type, when you save, before a build, and with Lint Topic and Lint Project. " +
                    "Rewrite, Ask AI, Topic Metadata and the AI wording review need AI.", true);

            // ---- Style guide --------------------------------------------------------------------------------------
            var g = _guide = new StackLayout(guidePage, scale);
            _layers = g.Row("Team style guide", new ListBox { Height = g.S(64), IntegralHeight = false, HorizontalScrollbar = true }, g.FieldWidth - g.S(92));
            foreach (var line in (_settings.StyleLayers ?? "").Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                if (line.Trim().Length > 0) _layers.Items.Add(line.Trim());
            _addGuide = g.Add(new Button { Text = "Add…", Left = g.FieldLeft + g.FieldWidth - g.S(86), Top = _layers.Top - 1, Width = g.S(86), Height = g.S(26) });
            _removeGuide = g.Add(new Button { Text = "Remove", Left = _addGuide.Left, Top = _addGuide.Bottom + g.S(4), Width = g.S(86), Height = g.S(26) });
            _addGuide.Click += (s, e) =>
            {
                var f = PickFolder("Choose your team's style guide (a Flare project folder)");
                if (f == null || _layers.Items.Contains(f)) return;
                if (GuideFolderCheck.HasGoogleLayer(f))
                {
                    MessageBox.Show(this, GuideFolderCheck.GoogleLayerMessage, "House Style", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                _layers.Items.Add(f);
                CheckGuides(); CheckFeedback();
            };
            _removeGuide.Click += (s, e) => { if (_layers.SelectedIndex >= 0) { _layers.Items.RemoveAt(_layers.SelectedIndex); CheckGuides(); CheckFeedback(); } };
            g.Y = Math.Max(g.Y, _removeGuide.Bottom + g.S(6));
            var newGuide = g.Add(new Button { Text = Commands.NewGuide.Label + "…", AutoSize = true, MinimumSize = new Size(0, g.S(26)), Left = g.FieldLeft, Top = g.Y });
            newGuide.Click += (s, e) =>
            {
                var dir = _pluginDir ?? System.IO.Path.GetDirectoryName(typeof(SettingsForm).Assembly.Location);
                using (var f = new NewGuideForm(dir, false))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return;
                    _layers.Items.Clear();   // the new guide is the team's guide from now on
                    _layers.Items.Add(f.Folder);
                }
                CheckGuides(); CheckFeedback();
            };
            g.Y += Math.Max(g.S(26), newGuide.PreferredSize.Height) + g.S(6);
            _guideStatus = g.Status(1);   // grows with its text (FitHeight): no gap under a one-line status
            g.Note("Leave the list empty to use Google's developer documentation style guide plus your own changes. " +
                   "A team guide is a Flare project folder your style guide owner shares (on OneDrive, SharePoint, Google Drive or a network drive). If you add more than one, the later one wins.");
            g.Note("A change to the ribbon applies the next time you start Flare.");
            _projectLayer = g.Check("Also use this project's variables, glossary and StyleGuide folder", _settings.UseProjectLayer);
            g.Note("House Style also lints with the open project's variables, glossary terms and any rules in its Resources\\StyleGuide folder.");
            // The team feedback folder sits with the team's guide: where decisions and requests to its owners go.
            _feedback = g.Row("Team feedback folder", new TextBox { Text = _settings.FeedbackFolder ?? "" }, g.FieldWidth - g.S(92));
            _browseFeedback = g.Add(new Button { Text = "Browse…", Left = g.FieldLeft + g.FieldWidth - g.S(86), Top = _feedback.Top - 1, Width = g.S(86), Height = Math.Max(g.S(26), _feedback.Height + 2) });
            _browseFeedback.Click += (s, e) => { var f = PickFolder("Choose the shared team feedback folder"); if (f != null) { _feedback.Text = f; CheckFeedback(); } };
            _feedback.Leave += (s, e) => CheckFeedback();
            g.Y = Math.Max(g.Y, _browseFeedback.Bottom + g.S(4));
            _feedbackStatus = g.Status(2);   // room for the requests sentence; FitHeight sizes it to its text
            g.Note("A shared folder where your team's decisions are collected. Leave it empty to keep them on this computer. Owners see each decision, its rule and the text, and names only if the style guide is set to show them.");
            g.Reflow();
            _guideStatus.TextChanged += (s, e) => _guide.FitHeight(_guideStatus);
            _feedbackStatus.TextChanged += (s, e) => _guide.FitHeight(_feedbackStatus);

            // ---- Checking -----------------------------------------------------------------------------------------
            var c = new StackLayout(checkPage, scale);
            _lintGuideStatus = c.Status(1);   // grows with its text (FitHeight)
            c.Note("Linting uses only the rules, with no AI and no cost. It never stops you from saving or building.", true);
            _live = c.Check("Lint my writing as I type", _settings.LiveCheck, true);
            _onSave = c.Check("Check the topic when saving", _settings.CheckOnSave, true);
            _beforeBuild = c.Check("Check the project before building", _settings.ReportBeforeBuild, true);
            _markers = c.Check("Mark paragraphs that have issues with a bar in the margin", _settings.ShowMarkers, true);
            c.Heading("Fix Grammar");
            _show = c.Row(FixCopy.ShowSetting, Picker(Math.Max(0, Array.IndexOf(FixCopy.ShowValues, _settings.FixShow ?? "")), FixCopy.ShowChoices));
            _changeAll = c.Row(FixCopy.ChangeAllSetting, Picker(Math.Max(0, Array.IndexOf(FixCopy.ChangeAllValues, _settings.FixChangeAll ?? "")), FixCopy.ChangeAllChoices));
            _learn = c.Row("Learn from my choices", Picker(_settings.FixLearning == "off" ? 0 : _settings.FixLearning == "team" ? 2 : 1, "Off", "On this computer", "With my team"));
            _tellHidden = c.Check("Tell me when a kind of fix is no longer shown", !_settings.FixQuietWhenHidden, true);
            c.Reflow();
            _lintGuideStatus.TextChanged += (s, e) => c.FitHeight(_lintGuideStatus);

            // ---- Advanced -----------------------------------------------------------------------------------------
            var a = _adv = new StackLayout(advPage, scale);
            _timeout = a.Row("Timeout (s)", new TextBox { Text = _settings.TimeoutSeconds.ToString() }, a.S(60));
            _diag = a.Check("Write a diagnostics log (for support)", _settings.WriteDiagnostics);
            _debugLog = a.Check("Log in more detail (for support)", _settings.DebugLogging);
            _autoReports = a.Check("Send error reports automatically", _settings.SendErrorReportsAutomatically);
            a.Note("House Style sends a report only when you choose Send, or by itself when this box is checked. Reports never include your topic text unless you type it in.");
            _llmExport = a.Check("After each HTML build, add LLM-ready Markdown and llms.txt to the output", _settings.LlmExportAfterBuild);
            _autoUpdate = a.Check("Keep House Style up to date (checks GitHub once a day)", _settings.AutoUpdate);
            _updateStatus = a.Status(1);
            _updateStatus.Left = a.LabelLeft + a.S(18); _updateStatus.Width = a.FullWidth - a.S(18);
            _autoUpdate.CheckedChanged += (s, e) => ShowUpdateStatus();
            a.Reflow();
            _updateStatus.TextChanged += (s, e) => _adv.FitHeight(_updateStatus);
            // Tools that left the ribbon: Export for LLMs and Diagnostics, plus the tour.
            var tools = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Left = a.LabelLeft, Top = a.Y, MaximumSize = new Size(a.FullWidth, 0) };
            a.Add(tools);
            if (exportLlm != null) ToolButton(tools, Commands.ExportLlm.Label + "…", Commands.ExportLlm.Tooltip, () => exportLlm(this));
            if (diagnostics != null) ToolButton(tools, Commands.Diagnostics.Label + "…", Commands.Diagnostics.Tooltip, () => diagnostics(this));
            ToolButton(tools, "Send Diagnostics…", "Choose what to send to support. Nothing is sent until you confirm.", () => { using (var f = new SendDiagnosticsForm()) f.ShowDialog(this); });
            if (reportProblem != null) ToolButton(tools, Commands.ReportProblem.Label, Commands.ReportProblem.Tooltip, () => reportProblem(this));
            ToolButton(tools, "Clear Saved AI Reviews", "Delete the AI reviews saved on this computer.", () =>
            {
                var all = new FlareAI.Core.Actions.ReviewCache(folder: FlareAI.Core.Paths.Reviews).Clear();
                MessageBox.Show(this, FlareAI.Core.Actions.ReviewCache.ClearedNote(all), "House Style", MessageBoxButtons.OK, all ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            });
            ToolButton(tools, Commands.Tour.Label, Commands.Tour.Tooltip, () => { TourRequested = true; DialogResult = DialogResult.Cancel; Close(); });
            a.Y += tools.PreferredSize.Height + a.S(8);

            // ---- size: the tallest page, every AI block shown ----------------------------------------------------
            // The Style guide page leaves a line of room for statuses that grow (FitHeight).
            var pageH = new[] { ai.FullHeight(), g.Y + Font.Height + 1, c.Y, a.Y }.Max() + ai.S(8);
            var pageW = ai.Width;
            _tabs.Size = new Size(pageW + ai.S(20), pageH + ai.S(40));
            var h = _tabs.Handle;   // the real tab header size needs the window
            var extraW = _tabs.Width - _tabs.DisplayRectangle.Width; var extraH = _tabs.Height - _tabs.DisplayRectangle.Height;
            _tabs.Size = new Size(pageW + extraW, pageH + extraH);

            _runSetup = new Button { Text = "Run setup again…", AutoSize = true, MinimumSize = new Size(ai.S(80), ai.S(26)) };
            _runSetup.Click += (s, e) => { RunSetupRequested = true; DialogResult = DialogResult.Cancel; Close(); };
            var save = new Button { Text = "Save", AutoSize = true, MinimumSize = new Size(ai.S(80), ai.S(26)) };
            var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(ai.S(80), ai.S(26)), DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { _runSetup, save, cancel });
            var by = _tabs.Bottom + ai.S(10);
            ClientSize = new Size(_tabs.Right + _tabs.Left, by + Math.Max(cancel.PreferredSize.Height, ai.S(26)) + ai.S(12));
            cancel.Location = new Point(ClientSize.Width - _tabs.Left - Math.Max(ai.S(80), cancel.PreferredSize.Width), by);
            save.Location = new Point(cancel.Left - ai.S(8) - Math.Max(ai.S(80), save.PreferredSize.Width), by);
            _runSetup.Location = new Point(_tabs.Left, by);
            save.Click += (s, e) => OnSave();
            AcceptButton = save; CancelButton = cancel;
            var room = Screen.FromPoint(Cursor.Position).WorkingArea.Height - ai.S(40);
            if (ClientSize.Height > room)
            {
                // Very small screens: the pages scroll instead of the dialog growing off screen.
                var cut = ClientSize.Height - room;
                _tabs.Height -= cut; _tabs.Width += SystemInformation.VerticalScrollBarWidth;   // no sideways scrolling
                ClientSize = new Size(ClientSize.Width + SystemInformation.VerticalScrollBarWidth, room);
                foreach (var b in new[] { save, cancel }) b.Left += SystemInformation.VerticalScrollBarWidth;
                foreach (var b in new[] { _runSetup, save, cancel }) b.Top -= cut;
                foreach (TabPage p in _tabs.TabPages) p.AutoScroll = true;
            }

            A11y.Name(_choices[0].Parent, "How House Style uses AI");
            A11y.Name(_provider, "Provider", "The company or server your API key belongs to.");
            A11y.Name(_baseUrl, "Base URL", "The address AI requests go to.");
            A11y.Name(_model, "Standard model", "The model for most AI work.");
            A11y.Name(_deepModel, "Deep model");
            A11y.Name(_fastModel, "Fast model");
            A11y.Name(_refreshModels, "Refresh models", "Reload the model lists from your key.");
            A11y.Name(_modelStatus, "Model list status");
            A11y.Name(_addGuide, "Add a team style guide folder");
            A11y.Name(_removeGuide, "Remove the selected style guide folder");
            A11y.Name(_guideStatus, "Style guide status");
            A11y.Name(_lintGuideStatus, "Team style guide status");
            A11y.Name(_browseFeedback, "Browse for the team feedback folder");
            A11y.Name(_feedback, "Team feedback folder", "Shared folder where review decisions are pooled. Empty keeps them personal.");
            A11y.Name(_feedbackStatus, "Team feedback folder status");
            A11y.Name(_keyStatus, "Key status");
            A11y.Name(clearKey, "Remove the stored key", "Takes effect when you save.");
            A11y.Name(_test, "Test connection", "Makes one small request with the address and key as shown, and reports whether it worked.");
            A11y.Name(_testResult, "Connection test result");
            A11y.Name(_layers, "Team style guide folders", "Folders of your team's style guide. None uses Google's guide plus your own changes.");
            A11y.Name(_timeout, "Timeout in seconds");
            A11y.Name(_runSetup, "Run setup again", "Closes Settings without saving and starts setup.");

            var choice = AiChoices.Of(_settings);
            _choices[Array.IndexOf(AiChoices.All, choice)].Checked = true;   // runs OnChoiceChanged
            if (_shownProvider == null) OnChoiceChanged();
            RefreshKeyStatus();
            A11y.Apply(this);
            CheckGuides(); CheckFeedback(); ShowUpdateStatus();
            A11y.Name(_autoUpdate, "Keep House Style up to date", "Checks GitHub once a day for a newer release and offers to install it.");
            A11y.Name(_updateStatus, "Automatic update status");
            A11y.Name(_autoReports, "Send error reports automatically", "When House Style hits an error, it sends the report in the background and shows a short notice.");
            Shown += (s, e) => LoadModels();
            FormClosed += (s, e) => _closed = true;
        }

        private readonly ToolTip _tips = new ToolTip();

        private void ToolButton(FlowLayoutPanel bar, string text, string tip, Action click)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(0, (int)(26 * DeviceDpi / 96f)), Margin = new Padding(0, 0, 8, 4) };
            b.Click += (s, e) => Safe.Run(text, click);
            _tips.SetToolTip(b, tip);
            A11y.Name(b, text.TrimEnd('…'), tip);
            bar.Controls.Add(b);
        }

        /// <summary>Under the update check box: who decides, and whether updates are on (from <c>UpdateFlow.WhyOff</c>).</summary>
        private void ShowUpdateStatus()
        {
            string why = null;
            try { why = _whyUpdatesOff == null ? null : _whyUpdatesOff(); } catch (Exception ex) { FlareAI.Core.Diagnostics.Log("update status", ex); }
            if (why != null && why.StartsWith("not available", StringComparison.OrdinalIgnoreCase))
                _updateStatus.Text = "Automatic updates are " + why + ".";
            else
                _updateStatus.Text = _autoUpdate.Checked == _settings.AutoUpdate
                    ? "Automatic updates are " + (_autoUpdate.Checked ? "on." : "off.")
                    : "Automatic updates turn " + (_autoUpdate.Checked ? "on" : "off") + " when you save.";
        }

        private TabPage Page(string text)
        {
            var p = new TabPage(text) { UseVisualStyleBackColor = true };
            _tabs.TabPages.Add(p);
            return p;
        }

        // ---- AI choice ---------------------------------------------------------------------------------------------

        private AiChoice Choice
        {
            get
            {
                for (var i = 0; i < _choices.Length; i++) if (_choices[i].Checked) return AiChoices.All[i];
                return AiChoice.OwnKey;
            }
        }

        private bool Gateway { get { return Choice == AiChoice.Gateway; } }

        private string _shownProvider;   // the provider whose address, models and key status the tab shows

        /// <summary>Shows only the fields the choice needs (<see cref="AiChoices"/>), with the chosen provider's own values.</summary>
        private void OnChoiceChanged()
        {
            var choice = Choice;
            if (choice != AiChoice.None) Show(AiChoices.ProviderFor(_draft, choice, ModelCombo.ProviderId(_provider)));
            var def = Providers.Find(_shownProvider);
            var own = AiChoices.UsesProvider(choice);
            _providerBlock.Visible = own;
            // The Base URL row stays for every provider, so nothing moves when the provider changes. A fixed address can't be edited.
            _urlBlock.Visible = AiChoices.UsesKey(choice);
            _baseUrl.Enabled = AiChoices.UsesBaseUrl(choice, _shownProvider);
            _keyBlock.Visible = _testBlock.Visible = _aiNoteBlock.Visible = AiChoices.UsesKey(choice);
            _modelBlock.Visible = AiChoices.UsesModelPickers(choice);
            _noAiBlock.Visible = choice == AiChoice.None;
            _keyLabel.Text = AiChoices.KeyLabel(choice);
            _urlHint.Text = choice == AiChoice.Gateway ? GatewayHint : ModelCombo.UrlHint(def);
            _providerNote.Text = own && def != null ? ModelCombo.ProviderNote(def) : "";
            var models = AiChoices.UsesModelPickers(choice) ? ModelCombo.Models(_shownProvider) : null;
            _modelNote.Text = models != null ? ModelCombo.ModelNote(models) : "";
            A11y.Name(_key, AiChoices.KeyLabel(choice), "Write only: a stored key is never shown back. Leave blank to keep the stored key.");
            _testResult.Text = "";
            _ai.Reflow();
            RefreshKeyStatus();
            _refreshModels.Visible = Lists;
        }

        /// <summary>Puts what was typed for the shown provider aside and fills the tab with another's.</summary>
        private void Show(string id)
        {
            if (id == _shownProvider) return;
            if (_shownProvider != null)
            {
                _draft.BaseUrl = _baseUrl.Text.Trim();
                KeepModels(_draft);
                _key.Text = "";   // a typed key belongs to the provider it was typed for
            }
            _draft.SelectProvider(id);
            _shownProvider = id;
            _baseUrl.Text = _draft.BaseUrl ?? "";
            _loadSeq++;   // a list still loading is another provider's
            _models = new ModelInfo[0];
            _modelStatus.Text = "";
            var def = ModelCombo.Models(id, GatewayDefault.Current(_draft.BaseUrl, _draft.ResolveApiKey()));
            if (def == null) return;
            ShowModels(def, _draft.Model, _draft.FastModel, _draft.DeepModel);
            if (IsHandleCreated) LoadModels();
        }

        private void ShowModels(ProviderDef def, string standard, string fast, string deep)
        {
            var listed = _models.Count > 0 ? _models : null;
            ModelCombo.Fill(_model, def, Routing.Standard, standard, listed);
            ModelCombo.Fill(_fastModel, def, Routing.Fast, fast, listed);
            ModelCombo.Fill(_deepModel, def, Routing.Deep, deep, listed);
        }

        private void KeepModels(PluginSettings s)
        {
            string standard = ModelCombo.Value(_model), fast = ModelCombo.Value(_fastModel), deep = ModelCombo.Value(_deepModel);
            s.Model = standard.Length > 0 ? standard : null;
            s.FastModel = fast.Length > 0 ? fast : null;
            s.DeepModel = deep.Length > 0 ? deep : null;
        }

        /// <summary>The address as it will be used, or false with what is wrong with it.</summary>
        private bool CleanUrl(string providerId, string typed, out string url, out string error)
        {
            url = (typed ?? "").Trim(); error = null;
            if (providerId == Providers.Gateway) return url.Length == 0 || LlmErrors.TryNormalizeBaseUrl(url, out url, out error);
            if (providerId == Providers.Anthropic)
                return LlmErrors.TryNormalizeBaseUrl(url.Length == 0 ? PluginSettings.DefaultAnthropicBaseUrl : url, out url, out error);
            var def = Providers.Find(providerId);
            if (def == null || !def.EditableUrl) return true;
            return LlmErrors.TryNormalizeApiUrl(url.Length == 0 ? def.BaseUrl : url, def.DefaultPath, out url, out error);
        }

        private int _testSeq;

        private void TestConnection()
        {
            string url, err;
            var typed = _baseUrl.Text.Trim();
            if (Gateway && typed.Length == 0) { LlmErrors.TryNormalizeBaseUrl(typed, out url, out err); ShowTestResult(false, err); return; }
            if (!CleanUrl(_shownProvider, typed, out url, out err)) { ShowTestResult(false, err); return; }
            _baseUrl.Text = url;   // show what will be used
            var key = KeyForLoading();
            var def = Providers.Find(_shownProvider);
            if (string.IsNullOrEmpty(key) && NeedsNewKey(url) && (def == null || !def.KeyOptional)) { ShowTestResult(false, NewAddressMessage()); return; }
            var probe = _draft.Clone();
            probe.BaseUrl = url;
            KeepModels(probe);
            int timeout;
            if (!int.TryParse(_timeout.Text, out timeout)) timeout = 30;
            probe.TimeoutSeconds = timeout;
            var seq = ++_testSeq;
            _test.Enabled = false;
            _testResult.ForeColor = SystemColors.GrayText;
            _testResult.Text = "Testing…";
            var w = new BackgroundWorker();
            w.DoWork += (s, e) => e.Result = ConnectionTest.Run(probe, key, FlareAI.Core.Actions.Team.Current == null ? null : FlareAI.Core.Actions.Team.Current.GuideRoot);
            w.RunWorkerCompleted += (s, e) =>
            {
                if (_closed) return;
                _test.Enabled = true;
                if (seq != _testSeq) return;
                if (e.Error != null) { ShowTestResult(false, "The test couldn't run."); return; }
                var r = (ConnectionResult)e.Result;
                ShowTestResult(r.Ok, r.Message);
            };
            w.RunWorkerAsync();
        }

        private void ShowTestResult(bool ok, string message)
        {
            _testResult.ForeColor = ok ? SystemColors.ControlText : Color.FromArgb(160, 0, 0);
            _testResult.Text = (ok ? "✓ " : "") + message;
        }

        // ---- models --------------------------------------------------------------------------------------------

        private IList<ModelInfo> _models;
        private string _loadedKey = "";
        private int _loadSeq;
        private bool _closed;

        /// <summary>The typed key, else the shown provider's stored one. Never another provider's.</summary>
        private string KeyForLoading()
        {
            var typed = _key.Text.Trim();
            if (typed.Length > 0) return typed;
            string url, err;
            return CleanUrl(_shownProvider, _baseUrl.Text.Trim(), out url, out err) ? Stored().KeyFor(url) : null;
        }

        /// <summary>The shown provider as it was saved, without a key the writer has removed here.</summary>
        private PluginSettings Stored()
        {
            var s = _settings.Clone();
            s.SelectProvider(_shownProvider);
            if (_removedKeys.Contains(s.CurrentProvider)) s.SetApiKey(null);
            return s;
        }

        /// <summary>A key is stored, but for another server than the one at this address.</summary>
        private bool NeedsNewKey(string address)
        {
            var stored = Stored();
            return stored.HasStoredKey && !stored.SameServer(address);
        }

        private string NewAddressMessage() { return "Enter your " + (Gateway ? "gateway key" : "API key") + " for the new address."; }

        /// <summary>Anthropic and a gateway say which models the key can use.</summary>
        private bool Lists { get { return AiChoices.UsesModelPickers(Choice) && (_shownProvider == Providers.Anthropic || _shownProvider == Providers.Gateway); } }

        private void LoadModels()
        {
            if (!Lists || _closed) return;
            var key = KeyForLoading();
            if (string.IsNullOrEmpty(key)) { _modelStatus.Text = "Add a key to load the models it can use."; return; }
            var baseUrl = _baseUrl.Text.Trim(); var timeout = 30;
            var seq = ++_loadSeq;
            _loadedKey = _key.Text.Trim();
            _modelStatus.Text = "Loading models…";
            _refreshModels.Enabled = false;
            var w = new BackgroundWorker();
            var provider = _shownProvider;
            w.DoWork += (s, e) => e.Result = provider == Providers.Gateway ? GatewayDefault.List(baseUrl, key, timeout) : AnthropicModels.List(baseUrl, key, timeout);
            w.RunWorkerCompleted += (s, e) =>
            {
                if (_closed || seq != _loadSeq) return;
                var pickers = Lists;
                _refreshModels.Enabled = true;
                if (e.Error != null)
                {
                    if (pickers) _modelStatus.Text = e.Error is LlmException ? e.Error.Message : "Couldn't load models.";
                    return;
                }
                if (!pickers) return;
                var list = (IList<ModelInfo>)e.Result;
                string standard = ModelCombo.Value(_model), fast = ModelCombo.Value(_fastModel), deep = ModelCombo.Value(_deepModel);
                _models = list;
                ShowModels(ModelCombo.Models(provider, GatewayDefault.Current(baseUrl, key)), standard, fast, deep);
                _modelStatus.Text = list.Count + (list.Count == 1 ? " model" : " models") + " available to this key";
            };
            w.RunWorkerAsync();
        }

        // ---- folders -------------------------------------------------------------------------------------------

        private string PickFolder(string description)
        {
            using (var d = new FolderBrowserDialog { Description = description })
                return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
        }

        private int _guideSeq, _feedbackSeq;

        private void CheckGuides()
        {
            var paths = _layers.Items.Cast<string>().ToList();
            if (paths.Count == 0)
            {
                _guideSeq++;
                _guideStatus.Text = "Using Google's guide plus your own changes.";
                _lintGuideStatus.Text = "Using Google's guide plus your own changes.";
                return;
            }
            var seq = ++_guideSeq;
            _guideStatus.Text = "Checking…";
            _lintGuideStatus.Text = "Checking…";
            var w = new BackgroundWorker();
            w.DoWork += (s, e) =>
            {
                var details = new List<string>();
                var infos = new List<GuideInUseInfo>();
                foreach (var p in paths)
                {
                    var check = GuideFolderCheck.Check(p);
                    var info = GuideInUse.Describe(p, check);
                    if (info != null) infos.Add(info);
                    // The details keep the check's text for a folder that can be reached. A saved copy in use says so instead.
                    details.Add(info != null && info.State == GuideState.Offline ? info.Line : check.Message);
                }
                e.Result = new[] { string.Join("\n", details.ToArray()), GuideInUse.Lines(infos) ?? "Using Google's guide plus your own changes." };
            };
            w.RunWorkerCompleted += (s, e) =>
            {
                if (_closed || seq != _guideSeq) return;
                if (e.Error != null)
                {
                    _guideStatus.Text = "Couldn't check these folders.";
                    _lintGuideStatus.Text = "Couldn't check these folders.";
                    return;
                }
                var result = (string[])e.Result;
                _guideStatus.Text = result[0];
                _lintGuideStatus.Text = result[1];
            };
            w.RunWorkerAsync();
        }

        /// <summary>A team guide is in the list, by the same rule as setup's last step (<see cref="FirstRun.HasTeamGuide"/>).</summary>
        private bool HasTeamGuide
        {
            get { return FirstRun.HasTeamGuide(string.Join("\n", _layers.Items.Cast<string>().ToArray())); }
        }

        /// <summary>Whether the feedback folder can be written, and with a team guide, where requests to its owners go.</summary>
        private void CheckFeedback()
        {
            var path = _feedback.Text.Trim();
            if (path.Length == 0)
            {
                _feedbackSeq++;
                _feedbackStatus.Text = HasTeamGuide ? "Personal only. Requests to your style guide owners stay on this computer until you choose a folder." : "Personal only";
                return;
            }
            var seq = ++_feedbackSeq;
            _feedbackStatus.Text = "Checking…";
            var w = new BackgroundWorker();
            w.DoWork += (s, e) => e.Result = FolderAccess.CanWrite(path);
            w.RunWorkerCompleted += (s, e) =>
            {
                if (_closed || seq != _feedbackSeq) return;
                var ok = e.Error == null && (bool)e.Result;
                var team = HasTeamGuide;
                if (ok) _feedbackStatus.Text = team ? "✓ Shared with your team. Your requests to your style guide owners go here too." : "✓ Shared with your team";
                else _feedbackStatus.Text = team ? "Can't write to this folder. Requests to your style guide owners wait on this computer until it can be reached." : "Can't write to this folder";
            };
            w.RunWorkerAsync();
        }

        private void RefreshKeyStatus()
        {
            var def = Providers.Find(_shownProvider);
            string url, err;
            if (CleanUrl(_shownProvider, _baseUrl.Text.Trim(), out url, out err) && NeedsNewKey(url))
                _keyStatus.Text = def != null && def.KeyOptional ? "Enter a key for the new address, or leave the box blank if your server doesn't need one." : NewAddressMessage();
            else if (_draft.HasStoredKey) _keyStatus.Text = "A key is stored (protected). Leave the box blank to keep it.";
            else if (def != null && def.KeyOptional) _keyStatus.Text = "No key yet. Leave the box blank if your server doesn't need one.";
            else _keyStatus.Text = "No key yet.";
            _clearKey.Visible = _draft.HasStoredKey && _keyBlock.Visible;
        }

        private void OnSave()
        {
            if (_settings.CouldNotBeRead())   // another program held the file when the window opened, so it shows the defaults
            {
                Notify.Warn(this, "House Style couldn't read your settings, so this window doesn't show them and can't save. Close it and open Settings again.", "Settings");
                return;
            }
            int timeout;
            if (!int.TryParse(_timeout.Text, out timeout) || timeout < 10)
            {
                Notify.Warn(this, "Timeout must be a number of seconds, 10 or more.", "Settings");
                _tabs.SelectedIndex = 3; _timeout.Focus(); return;
            }
            var choice = Choice;
            string cleanUrl = _baseUrl.Text.Trim(), urlError;
            if (choice != AiChoice.None)
            {
                if (!CleanUrl(_shownProvider, cleanUrl, out cleanUrl, out urlError))
                {
                    Notify.Warn(this, urlError, "Settings");
                    _tabs.SelectedIndex = 0; _baseUrl.Focus(); return;
                }
                _baseUrl.Text = cleanUrl;
                var def = Providers.Find(_shownProvider);
                if (choice == AiChoice.OwnKey && def != null && def.DefaultModel(Routing.Standard) == null && ModelCombo.Value(_model).Length == 0)
                {
                    Notify.Warn(this, "Enter a standard model name.", "Settings");
                    _tabs.SelectedIndex = 0; _model.Focus(); return;
                }
                if (_key.Text.Trim().Length == 0 && NeedsNewKey(cleanUrl) && (def == null || !def.KeyOptional))
                {
                    Notify.Warn(this, NewAddressMessage(), "Settings");
                    _tabs.SelectedIndex = 0; _key.Focus(); return;
                }
            }
            foreach (var id in _removedKeys) { _settings.SelectProvider(id); _settings.SetApiKey(null); }
            AiChoices.Apply(_settings, choice, _shownProvider);   // No AI also removes the stored keys
            if (choice != AiChoice.None)
            {
                _settings.SetAddress(cleanUrl);
                KeepModels(_settings);
            }
            _settings.TimeoutSeconds = timeout;
            _settings.WriteDiagnostics = _diag.Checked;
            _settings.DebugLogging = _debugLog.Checked;
            _settings.SendErrorReportsAutomatically = _autoReports.Checked;
            // A report sent while Settings was open may have created this install's id: keep it.
            if (string.IsNullOrEmpty(_settings.ClientId)) _settings.ClientId = PluginSettings.Load().ClientId;
            _settings.StyleLayers = string.Join("\n", _layers.Items.Cast<string>().ToArray());
            _settings.UseProjectLayer = _projectLayer.Checked;
            _settings.FeedbackFolder = _feedback.Text.Trim();
            _settings.LlmExportAfterBuild = _llmExport.Checked;
            _settings.ShowMarkers = _markers.Checked;
            _settings.LiveCheck = _live.Checked;
            _settings.CheckOnSave = _onSave.Checked;
            _settings.FixShow = FixCopy.ShowValues[_show.SelectedIndex];
            _settings.FixChangeAll = FixCopy.ChangeAllValues[_changeAll.SelectedIndex];
            _settings.FixLearning = _learn.SelectedIndex == 0 ? "off" : _learn.SelectedIndex == 2 ? "team" : "";
            _settings.FixQuietWhenHidden = !_tellHidden.Checked;
            _settings.ReportBeforeBuild = _beforeBuild.Checked;
            _settings.AutoUpdate = _autoUpdate.Checked;
            if (choice != AiChoice.None && _key.Text.Trim().Length > 0) _settings.SetApiKey(_key.Text.Trim());
            try
            {
                _settings.Save();
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Notify.Error(this, "House Style couldn't save your settings.", "Check that the settings folder isn't read-only, then try again.", ex, "Settings");
            }
        }
    }
}
