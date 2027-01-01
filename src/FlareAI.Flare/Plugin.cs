using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using B3.PluginAPIKit;
using FlareAI.Core;
using FlareAI.Core.Editing;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Logging;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using FlareAI.Flare.Logging;
using FlareAI.Flare.UI;

namespace FlareAI.Flare
{
    /// <summary>
    /// Entry point Flare discovers in Flare.app\Plugins\FlareAI. Adds a "House Style" ribbon tab.
    /// Everything interesting lives in FlareAI.Core; this class only wires Flare to it.
    /// </summary>
    public class Plugin : IPlugin
    {
        private IHost _host;
        private INavContext _nav;
        private bool _activated;
        private UpdateFlow _updates;

        public bool IsActivated { get { return _activated; } }
        public string GetVersion() { return Version; }

        /// <summary>The release version stamped at build time (package.ps1 -Version), without the "+commit" suffix.</summary>
        internal static string Version
        {
            get
            {
                var a = (System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    typeof(Plugin).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
                var v = a != null ? a.InformationalVersion : typeof(Plugin).Assembly.GetName().Version.ToString();
                var plus = v.IndexOf('+');
                return plus > 0 ? v.Substring(0, plus) : v;
            }
        }
        public string GetAuthor() { return "Arthur Morrill"; }
        public string GetDescription() { return "Lint topics against your style guide and rewrite text with AI. Changes arrive as tracked changes."; }
        public string GetName() { return "House Style"; }

        public void Initialize(IHost host)
        {
            FlareAI.Core.Style.RegexLimit.Apply();
            _host = host; // docs: do nothing else here
        }

        public void Execute()
        {
            try
            {
                E2EHook.IsolateIfRequested();
                var startSettings = PluginSettings.Load();
                Diagnostics.Enabled = startSettings.WriteDiagnostics;
                OpenLog(startSettings.DebugLogging);
                try
                {
                    CrashTrail.Start(FileLog.DefaultFolder);
                    CrashTrail.Hook();
                    Log.Current.Info("plugin_start", "ok", true);
                }
                catch (Exception) { }
                Diagnostics.Log("House Style starting in " + _host.GetName() + " (" + _host.GetCompany() + "), plugin dir " + PluginDirectory);
                _nav = _host.GetNavContext();
                RefreshTeam();
                _canChangeGuide = CanChangeGuide();
                GettingStarted.Owner = () => _nav.GetParentForm();
                GettingStarted.WatchTour();
                CreateRibbon();
                CreateToolStrip();
                _stopped = false;
                FlareDocumentAdapter.MainWindow = () => OwnerForm;
                try { Editors.DocumentSwitched += OnDocumentSwitched; } catch (Exception ex) { Diagnostics.Log("subscribe", ex); }
                try { _host.GetCompilerContext().CompileComplete += OnCompileComplete; } catch (Exception ex) { Diagnostics.Log("subscribe compile", ex); }
                _editor = new EditorIntegration(() => Editors, ActiveAdapter, LintRunner, () => _nav.GetParentForm(), WithSetup(OnLintTopic), WithSetup(OnRewrite), WithSetup(OnAsk), WithSetup(OnLintProject), RawPreset, WithSetup(OnAddRuleFromSelection));
                // The Add Rule window's way to the guide and the open topic, for every place that opens it.
                AddRuleFlow.Style = () => StyleService(PluginSettings.Load());
                AddRuleFlow.OpenTopic = () => { var a = ProjectAdapter.Current(ActiveAdapter(), OpenProject); return a == null ? null : a.SourcePath; };
                AddRuleFlow.Variables = () => { var a = ActiveAdapter(); return a == null ? null : (Func<string, string>)a.VariableValue; };
                AddRuleFlow.ProjectLayer = () => PluginSettings.Load().UseProjectLayer;
                try { _host.GetCompilerContext().CompileStart += OnCompileStart; } catch (Exception ex) { Diagnostics.Log("subscribe compile start", ex); }
                _editor.AttachAll();
                _activated = true;
                _topicWatch = new System.Windows.Forms.Timer { Interval = 500 };
                _topicWatch.Tick += WatchActiveTopic;
                _topicWatch.Start();
                // Last update's result / What's new, then the daily update check (background; per-user install only).
                _updates = new UpdateFlow(() => _nav.GetParentForm(), PluginDirectory, Version);
                try { _updates.Start(); } catch (Exception ex) { Diagnostics.Log("updates", ex); }
                HookDispatcher();
                E2EHook.Reset = ResetForE2E;
                // compileStart: as Flare starting a build
                E2EHook.StartIfRequested(id => id == "compileStart" ? (Action)(() => OnCompileStart(null, EventArgs.Empty)) : HandlerFor(CommandById(id)), path => OpenAdapter(path) != null, () => _nav.GetParentForm(), ActiveAdapter);
                Welcome();
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Execute", ex);
                Notify.Error(Owner, "House Style didn't start.", "Restart Flare. If it happens again, choose Copy details and send them to support.", ex);
            }
        }

        public void Stop()
        {
            _stopped = true;
            try { if (_topicWatch != null) _topicWatch.Dispose(); } catch (Exception) { }   // before the context it reads
            try { if (_editors != null) _editors.DocumentSwitched -= OnDocumentSwitched; } catch (Exception) { }
            try { _host.GetCompilerContext().CompileComplete -= OnCompileComplete; } catch (Exception) { }
            try { _host.GetCompilerContext().CompileStart -= OnCompileStart; } catch (Exception) { }
            try { if (_dispatcher != null) _dispatcher.UnhandledException -= OnDispatcherException; } catch (Exception) { }
            try { if (_editor != null) _editor.Stop(); } catch (Exception) { }
            try { var context = _editors as IDisposable; if (context != null) context.Dispose(); } catch (Exception) { }
            _editors = null;
            _style = null;
            try { _host.Dispose(); } catch (Exception ex) { Diagnostics.Log("Stop", ex); }
            _activated = false;
            try { CrashTrail.Unhook(); } catch (Exception) { }
            try { CrashTrail.CleanExit(); } catch (Exception) { }
            try { CloseLog(); } catch (Exception) { }
        }

        // ---- the debug log ---------------------------------------------------------------------------------------

        private FileLog _fileLog;
        private bool _logDebug;

        /// <summary>Flare's version number alone (the log holds no product name).</summary>
        private static string FlareVersionNumber()
        {
            try
            {
                var v = FeedbackService.FlareVersion ?? "";
                var space = v.LastIndexOf(' ');
                return space >= 0 ? v.Substring(space + 1) : v;
            }
            catch (Exception) { return "unknown"; }
        }

        /// <summary>Opens the log file at the level the build and the setting call for. Never throws.</summary>
        private void OpenLog(bool debugSetting)
        {
            try
            {
                CloseLog();
                _logDebug = debugSetting;
                _fileLog = FileLog.Create(FileLog.DefaultFolder, FileLog.DefaultLevel(debugSetting), Version, FlareVersionNumber());
                Log.Current = _fileLog;
            }
            catch (Exception ex)
            {
                Log.Current = NullLog.Instance;
                try { Diagnostics.Log("debug log unavailable", ex); } catch (Exception) { }
            }
        }

        private void CloseLog()
        {
            var old = _fileLog;
            _fileLog = null;
            Log.Current = NullLog.Instance;
            if (old != null) old.Dispose();
        }

        /// <summary>After Settings or setup saved: opens the log again when the detail setting changed.</summary>
        private void ReapplyLogLevel()
        {
            try
            {
                var wanted = PluginSettings.Load().DebugLogging;
                if (wanted != _logDebug) OpenLog(wanted);
            }
            catch (Exception) { }
        }

        // ---- unhandled errors on the UI thread (issue #124) -------------------------------------------------------

        private System.Windows.Threading.Dispatcher _dispatcher;

        /// <summary>
        /// The one process-wide hook House Style adds: WPF's dispatcher (Flare's ribbon runs on it). Its event lets a
        /// handler leave an exception unhandled, so House Style takes only exceptions thrown by its own code and leaves
        /// Flare's (and other plugins') to Flare. WinForms' Application.ThreadException is not hooked: a handler there
        /// handles every exception in the process, so it can't let Flare's pass. Our WinForms entry points are wrapped
        /// by <see cref="Safe"/> instead.
        /// </summary>
        private void HookDispatcher()
        {
            try
            {
                _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                _dispatcher.UnhandledException += OnDispatcherException;
            }
            catch (Exception ex) { Diagnostics.Log("dispatcher hook", ex); }
        }

        private void OnDispatcherException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                if (e.Handled || !FlareAI.Core.Feedback.ErrorKinds.ThrownByUs(e.Exception)) return;   // Flare's own: not ours to handle
                e.Handled = true;
                Log.Caught("dispatcher", e.Exception);
                Diagnostics.Log("Unhandled (dispatcher)", e.Exception);
                if (FlareAI.Core.Feedback.ErrorKinds.IsBug(e.Exception))
                    ErrorReporter.Show(Owner, "House Style couldn't finish what it was doing.", e.Exception, null);
                else
                    Notify.PlainError(Owner, "House Style couldn't finish what it was doing.", e.Exception.Message, e.Exception);
            }
            catch (Exception ex) { Diagnostics.Log("dispatcher exception", ex); }
        }

        /// <summary>Flare's main window as a control, for reports from background work (null if it isn't available).</summary>
        private Form OwnerForm
        {
            get { try { return _nav == null ? null : _nav.GetParentForm(); } catch (Exception) { return null; } }
        }

        /// <summary>Help &gt; Report a Problem, and the same button in Settings.</summary>
        private void OnReportProblem(IWin32Window owner)
        {
            using (var f = new ReportProblemForm(FeedbackService.Context())) f.ShowDialog(owner);
        }

        // ---- ribbon ------------------------------------------------------------------

        private bool _canChangeGuide;

        /// <summary>A team style guide is configured (read at Flare start).</summary>
        private static bool TeamGuide
        {
            get { try { return PluginSettings.Load().HasTeamGuide(PluginDirectory); } catch (Exception) { return false; } }
        }

        /// <summary>
        /// The guide is the writer's own, or the team guide's owners.txt lists no one or lists this writer. Whether the
        /// guide folder can be written is checked later, when something is changed.
        /// </summary>
        private static bool CanChangeGuide()
        {
            if (!TeamGuide) return true;
            var team = Team.Current;
            // A guide folder that can't be reached now (share or VPN offline) can't say who its owners are.
            try { return team != null && team.GuideRoot != null && Directory.Exists(team.GuideRoot) && team.IsOwner; }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The ribbon, built once at Flare start. Flare's plugin API can add tabs, groups and buttons but has no call to
        /// remove or hide them, so a change of guide or of its owners shows when Flare restarts.
        /// </summary>
        private void CreateRibbon()
        {
            // Per the Ribbon Example: ribbon.AddNewRibbonTab(label, keyTip), then tab.AddNewRibbonGroup(label), then group.AddRibbonButton(RibbonControlData)
            IRibbon ribbon = _nav.GetRibbon();
            IRibbonTab tab = ribbon.AddNewRibbonTab(Notify.Product, "Q");
            var groups = new Dictionary<string, IRibbonGroup>();
            Diagnostics.Log("Ribbon " + (_canChangeGuide ? "with" : "without") + " the guide owner tools" + (TeamGuide ? ", team guide set" : ""));
            _ribbonBuilt = RibbonIds(_canChangeGuide, TeamGuide);
            foreach (var c in Commands.Ribbon(_canChangeGuide, TeamGuide))
            {
                IRibbonGroup group;
                if (!groups.TryGetValue(c.Group, out group)) groups[c.Group] = group = tab.AddNewRibbonGroup(c.Group);
                IList<CommandInfo> items;
                object split = null;
                if (Commands.SplitMenus.TryGetValue(c, out items)) split = AddSplitMenu(group, c, items);
                object control = split;
                if (control == null)
                {
                    var button = group.AddRibbonButton(Button(c));
                    try { if (button != null) button.ToolTip = c.Tooltip; } catch (Exception ex) { Diagnostics.Log("ribbon tooltip " + c.Id, ex); }
                    control = button;
                    if (c == Commands.AiToggle) _aiButton = button as System.Windows.Controls.Button;
                    else if (c == Commands.Ask) _askButton = button as System.Windows.Controls.Button;
                    else if (c == Commands.Rewrite) _rewriteButton = button as System.Windows.Controls.Button;
                    // No split button: these menus' items become buttons of their own, so they stay on the ribbon.
                    if ((c == Commands.LintTopic || c == Commands.LintProject || c == Commands.GuideSettings) && items != null)
                        foreach (var m in items)
                        {
                            var b = group.AddRibbonButton(Button(m));
                            try { if (b != null) b.ToolTip = m.Tooltip; } catch (Exception ex) { Diagnostics.Log("ribbon tooltip " + m.Id, ex); }
                        }
                }
                if (c == Commands.LintTopic) _lintTopicControl = control;
            }
            ShowAiState();
            try { ShowLintChoice(LintChecksChoice.IsRulesOnly(PluginSettings.Load().LintChecks)); }
            catch (Exception ex) { Diagnostics.Log("lint choice tooltip", ex); }
        }

        private object _lintTopicControl;
        private string _ribbonBuilt;

        private static string RibbonIds(bool canChangeGuide, bool teamGuide)
        {
            return string.Join(" ", Commands.Ribbon(canChangeGuide, teamGuide).Select(c => c.Id).ToArray());
        }

        /// <summary>
        /// The end-to-end runner keeping this Flare for its next test (E2EHook "reset"): it has written the next test's
        /// settings, and puts the project's files back after this returns. Open topics are saved and closed, so Flare asks
        /// nothing, and what the plugin remembers is forgotten. "restart" says why Flare has to start again instead.
        /// </summary>
        private object ResetForE2E()
        {
            foreach (var d in Editors.GetDocuments().OfType<IDocument>().ToList())
            {
                FlareAI.Core.Editing.SelfSaves.Mark(d.GetSourceUrl());   // not a save check-on-save answers
                d.Save();
                d.Close();
            }
            PanelHost.Reset();
            Reviews.Clear();
            ActionRunner.ForgetSnippetUses();
            _seenTopic = _followedTopic = null;
            _style = null;
            _setupOffered = false;
            var settings = PluginSettings.Load();
            Diagnostics.Enabled = settings.WriteDiagnostics;
            ReapplyLogLevel();
            RefreshTeam();
            _canChangeGuide = CanChangeGuide();
            var restart = RibbonIds(_canChangeGuide, TeamGuide) == _ribbonBuilt ? null
                : "these settings need another ribbon, which is built when Flare starts";
            ShowAiState();
            ShowLintChoice(LintChecksChoice.IsRulesOnly(settings.LintChecks));
            FlareAI.Core.Feedback.SessionReports.Current.Clear();
            E2EHook.ForgetPluginMemory();   // last: the saves and the reload above leave their own traces
            var left = E2EHook.Leftovers();
            // A file in an editor that is not a topic (a TOC, a glossary, the Internal Text Editor) is not in GetDocuments().
            var main = OwnerForm as B3.AppKit.Editor;
            if (main != null)
                foreach (var editor in main.MainRootEditor.ContainedEditors.ToList())
                    if (editor.CurrentUrl != null && editor.CurrentUrl.ToSystemUri().IsFile) left.Add("editor tab " + Path.GetFileName(editor.CurrentUrl.ToSystemUri().LocalPath));
            return new { restart, documents = Editors.GetDocuments().OfType<IDocument>().Count(), left };
        }

        /// <summary>
        /// A command as a split button: the button runs the command; its menu has the items. Called by reflection
        /// (IRibbonGroup.AddRibbonSplitMenuButton and IRibbonMenu.AddMenuItem are in Flare's API but not in the compile-only
        /// stubs). Returns the split button, or null when Flare can't make one; nothing has been added then, so the caller
        /// adds a plain button. Covers Lint Topic's checks and Help's menu.
        /// </summary>
        private object AddSplitMenu(IRibbonGroup group, CommandInfo command, IList<CommandInfo> items)
        {
            try
            {
                var add = typeof(IRibbonGroup).GetMethod("AddRibbonSplitMenuButton", new[] { typeof(string), typeof(System.Windows.Input.ICommand), typeof(object), typeof(string), typeof(RibbonIconSize), typeof(string), typeof(string), typeof(string) });
                System.Reflection.MethodInfo item = null;
                if (add != null)
                    item = add.ReturnType.GetMethod("AddMenuItem", new[] { typeof(string), typeof(System.Windows.Input.ICommand), typeof(object), typeof(string) });
                if (add == null || item == null) { Diagnostics.Log("split button " + command.Id + ": not available"); return null; }
                var menu = add.Invoke(group, new object[] { command.Label, new DelegateCommand(HandlerFor(command)), null, IconPath(command.Icon + ".png"), RibbonIconSize.Large, command.Label, command.Tooltip, command.KeyTip });
                if (menu == null) return null;
                // The split button is on the ribbon now: a failed item is logged, never answered with null, or the caller
                // would add a second, plain button beside it.
                foreach (var m in items)
                    try { item.Invoke(menu, new object[] { m.Label, new DelegateCommand(HandlerFor(m)), null, IconPath(m.Icon + "-16.png") }); }
                    catch (Exception ex) { Diagnostics.Log("split button item " + m.Id, ex); }
                return menu;
            }
            catch (Exception ex) { Diagnostics.Log("split button " + command.Id, ex); return null; }
        }

        /// <summary>
        /// Same actions for Flare's Tool Strip UI mode, where the ribbon tab is invisible: a "House Style" menu and toolbar.
        /// Failures are logged only — the ribbon is the primary surface.
        /// </summary>
        private void CreateToolStrip()
        {
            try
            {
                var menu = _nav.CreateToolStripMenu(Notify.Product, "Q");
                foreach (var c in Commands.Menu(_canChangeGuide, TeamGuide))
                {
                    if (c == null) { menu.AddSeparator(); continue; }
                    menu.AddMenuItem(c.Label, new DelegateCommand(HandlerFor(c)), null, IconPath(c.Icon + "-16.png"), c.Label, c.Tooltip, c.KeyTip);
                }

                var bar = _nav.CreateCustomToolBar(Notify.Product);
                foreach (var c in Commands.Toolbar)
                    bar.AddButton(c.Label, new DelegateCommand(HandlerFor(c)), null, IconPath(c.Icon + "-16.png"), RibbonIconSize.Small, c.Label, c.Tooltip);
            }
            catch (Exception ex) { Diagnostics.Log("Tool Strip entries", ex); }
        }

        private RibbonControlData Button(CommandInfo c)
        {
            return new RibbonControlData
            {
                Label = c.Label, KeyTip = c.KeyTip, Command = new DelegateCommand(HandlerFor(c)),
                LargeImage = Image(c.Icon + ".png"), SmallImage = Image(c.Icon + "-16.png")
            };
        }

        /// <summary>The handler for a command in the table (ribbon, Tool Strip and right-click all call the same one).</summary>
        private Action HandlerFor(CommandInfo c)
        {
            var raw = RawHandlerFor(c);
            // Settings, Help and the like open as they are; every other command offers first-run setup once.
            var plain = c == Commands.Settings || c == Commands.Diagnostics || c == Commands.Help || c == Commands.WhatsNew || c == Commands.Tour || c == Commands.ReportProblem;
            var inner = plain ? raw : WithSetup(raw);
            return Safe.Wrap(c.Label, () =>
            {
                using (var scope = Log.Command(c.Id))
                {
                    try { inner(); }
                    catch (Exception ex) { ((CommandScope)scope).Fail(ex); throw; }
                }
            });
        }

        private Action RawHandlerFor(CommandInfo c)
        {
            if (c == Commands.LintTopic) return OnLintTopic;
            if (c == Commands.LintRulesOnly) return () => OnChooseChecks(true);
            if (c == Commands.LintRulesAndAi) return () => OnChooseChecks(false);
            if (c == Commands.ReviewAgain) return OnReviewAgain;
            if (c == Commands.Rewrite) return OnRewrite;
            if (c == Commands.Simplify) return () => OnPreset(Commands.Simplify, RewritePresets.Simplify);
            if (c == Commands.Shorten) return () => OnPreset(Commands.Shorten, RewritePresets.Shorten);
            if (c == Commands.FixGrammar) return () => OnPreset(Commands.FixGrammar, RewritePresets.FixGrammar);
            if (c == Commands.Ask) return OnAsk;
            if (c == Commands.AiToggle) return OnToggleAi;
            if (c == Commands.LintProject) return OnLintProject;
            if (c == Commands.LintFolders) return OnLintFolders;
            if (c == Commands.ShowIssues) return () => { if (!PanelHost.Reopen(_nav.GetParentForm())) OnLintTopic(); };
            if (c == Commands.NewTopic) return OnNewTopic;
            if (c == Commands.TopicMetadata) return OnAssist;
            if (c == Commands.Introduction) return OnIntroduction;
            if (c == Commands.TestRules) return OnValidateGuide;
            if (c == Commands.Rules) return OnStyleRules;
            if (c == Commands.AddRule) return () => AddRuleFlow.Add(Owner);
            if (c == Commands.RuleDecisions) return () => OnTuneGuide(null);
            if (c == Commands.MyRequests) return () => OnTuneGuide(Commands.MyRequests);
            if (c == Commands.ImportRules) return OnBuildGuide;
            if (c == Commands.ExportLlm) return () => OnExportLlm(Owner);
            if (c == Commands.Settings) return OnSettings;
            if (c == Commands.Diagnostics) return () => OnDiagnostics(Owner);
            if (c == Commands.WhatsNew) return () => UpdateFlow.ShowAll(Owner, PluginDirectory, Version);
            if (c == Commands.Help) return OpenUserGuide;
            if (c == Commands.Tour) return StartTour;
            if (c == Commands.ReportProblem) return () => OnReportProblem(Owner);
            if (c == Commands.GuideSettings) return OnGuideSettings;
            if (c == Commands.NewGuide) return () => OnNewGuide(false);
            if (c == Commands.ShareGuide) return () => OnNewGuide(true);
            throw new ArgumentException("No handler for command " + c.Id);
        }

        private static CommandInfo CommandById(string id)
        {
            foreach (var c in Commands.All) if (c.Id == id) return c;
            throw new ArgumentException("No command " + id);
        }

        private void OpenUserGuide()
        {
            try { System.Diagnostics.Process.Start(Commands.UserGuideUrl); }
            catch (Exception ex) { Diagnostics.Log("open user guide", ex); Notify.Info(Owner, "Open " + Commands.UserGuideUrl + " in your browser.", Commands.Help.Label); }
        }

        /// <summary>Owner for dialogs: Flare's main window (null if it isn't available).</summary>
        private IWin32Window Owner
        {
            get { try { return _nav == null ? null : _nav.GetParentForm(); } catch (Exception) { return null; } }
        }

        /// <summary>Full path of a bundled icon (Icons\*.png, made by scripts\make-icons.ps1), or null if missing.</summary>
        private string IconPath(string file)
        {
            var path = Path.Combine(PluginDirectory, Path.Combine("Icons", file));
            return File.Exists(path) ? path : null;
        }

        private System.Windows.Media.ImageSource Image(string file)
        {
            var path = IconPath(file);
            if (path == null) return null;
            try { return new System.Windows.Media.Imaging.BitmapImage(new Uri(path)); }
            catch (Exception ex) { Diagnostics.Log("icon " + file, ex); return null; }
        }

        // ---- actions -----------------------------------------------------------------

        /// <summary>Lint Topic with the remembered checks (the ribbon button, right-click, Reopen Issues with no pane).</summary>
        private void OnLintTopic() { LintTopicWith(LintChecksChoice.IsRulesOnly(PluginSettings.Load().LintChecks)); }

        /// <summary>Rules Only or Rules and AI Review from Lint Topic's menu: remembered, then linted that way. The choice
        /// goes straight into the lint, so a failed save can't change which checks run.</summary>
        private void OnChooseChecks(bool rulesOnly)
        {
            LintChecksChoice.TrySave(rulesOnly ? LintChecksChoice.Rules : LintChecksChoice.RulesAndAi, v =>
            {
                var s = PluginSettings.Load(); s.LintChecks = v; s.Save();
            });
            ShowLintChoice(rulesOnly);   // order 6 fills this in; add it now as an empty private method
            LintTopicWith(rulesOnly);
        }

        /// <summary>Lint Topic's menu: the AI looks at every section again. It doesn't change the remembered checks.</summary>
        private void OnReviewAgain()
        {
            if (!AiReady(Commands.ReviewAgain.Label)) return;
            RunAction(Commands.LintTopic.Label, ActionKind.CheckStyle, null, fresh: true);
        }

        private void LintTopicWith(bool rulesOnly) { RunAction(Commands.LintTopic.Label, ActionKind.CheckStyle, null, rulesOnly); }
        /// <summary>Lint Topic's tooltip: the approved one, plus a sentence while Rules Only is the remembered choice.</summary>
        private void ShowLintChoice(bool rulesOnly)
        {
            // Only a tooltip: nothing here may stop the lint the writer chose.
            try
            {
                var text = rulesOnly ? Commands.LintTopic.Tooltip + " " + Commands.RulesOnlyNote : Commands.LintTopic.Tooltip;
                var element = _lintTopicControl as System.Windows.FrameworkElement;
                // The split button comes back as Flare's own wrapper (PluginRibbonMenu), not the WPF control. Its private
                // mMenuButton field holds the control (a RibbonMenuButton): by name first, then by type if it's renamed.
                if (element == null && _lintTopicControl != null)
                {
                    const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                    var named = _lintTopicControl.GetType().GetField("mMenuButton", all);
                    element = named?.GetValue(_lintTopicControl) as System.Windows.FrameworkElement;
                    if (element == null)
                        foreach (var field in _lintTopicControl.GetType().GetFields(all))
                            if (typeof(System.Windows.Controls.Primitives.ButtonBase).IsAssignableFrom(field.FieldType) || field.FieldType.Name.EndsWith("MenuButton"))
                            { element = field.GetValue(_lintTopicControl) as System.Windows.FrameworkElement; if (element != null) break; }
                }
                if (element == null) { Diagnostics.Log("lint choice tooltip: no control"); return; }
                element.ToolTip = text;
                Diagnostics.Log("lint choice tooltip set on " + element.GetType().Name + ": " + (rulesOnly ? "Rules Only" : "default"));
            }
            catch (Exception ex) { Diagnostics.Log("lint choice tooltip", ex); }
        }

        private void OnRewrite()
        {
            if (!AiReady(Commands.Rewrite.Label)) return;
            RunAction(Commands.Rewrite.Label, ActionKind.Rewrite, null);
        }

        /// <summary>True when AI is on. When it is off, asks the writer whether to turn it on and returns false.</summary>
        private bool AiReady(string title)
        {
            if (!PluginSettings.Load().AiOff) return true;
            OfferAiOn(title);
            return false;
        }

        private void OfferAiOn(string title)
        {
            if (Notify.AskYesNo(Owner, AiSwitch.OffQuestion, title)) OnToggleAi();
        }

        /// <summary>
        /// The AI toggle. Turning AI off keeps the key. Turning it on with no key or gateway set opens the AI tab, and
        /// nothing is sent in any case.
        /// </summary>
        private void OnToggleAi()
        {
            var s = PluginSettings.Load();
            if (!s.AiOff) { AiSwitch.TurnOff(s); s.Save(); }
            else if (AiSwitch.TryTurnOn(s)) s.Save();
            else
            {
                Notify.Info(Owner, AiSwitch.NeedKeyNote, Commands.AiToggle.Label);
                OnSettings();
                return;
            }
            AiChanged();
        }

        /// <summary>Brings the ribbon and any running review in step with the saved AI setting.</summary>
        private void AiChanged()
        {
            try { ShowAiState(); } catch (Exception ex) { Diagnostics.Log("AI state", ex); }
            try
            {
                var p = PanelHost.TopicPanel;
                if (p != null) p.AiSwitched(PluginSettings.Load().AiOff);
            }
            catch (Exception ex) { Diagnostics.Log("AI switched", ex); }
        }

        private System.Windows.Controls.Button _aiButton, _askButton, _rewriteButton;

        /// <summary>
        /// Shows the saved AI state on the ribbon: the toggle's label and tooltips. Ask AI and Rewrite are not disabled:
        /// DelegateCommand.CanExecute is always true, and whether real Flare honors a command's enabled state has not
        /// been checked. They keep the "AI is off" message and get a tooltip instead.
        /// </summary>
        private void ShowAiState()
        {
            try
            {
                var off = PluginSettings.Load().AiOff;
                if (_aiButton != null)
                {
                    SetRibbonLabel(_aiButton, AiSwitch.Label(off));
                    _aiButton.ToolTip = AiSwitch.Tooltip;
                }
                var note = off ? " " + AiSwitch.OffTip : "";
                if (_askButton != null) _askButton.ToolTip = Commands.Ask.Tooltip + note;
                if (_rewriteButton != null) _rewriteButton.ToolTip = Commands.Rewrite.Tooltip + note;
            }
            catch (Exception ex) { Diagnostics.Log("show AI state", ex); }
        }

        /// <summary>Sets a ribbon button's text. Flare's ribbon types differ, so each way is tried in turn and logged.</summary>
        private static void SetRibbonLabel(System.Windows.Controls.Button button, string text)
        {
            try
            {
                var prop = button.GetType().GetProperty("Label");
                if (prop != null && prop.CanWrite && prop.PropertyType == typeof(string))
                {
                    prop.SetValue(button, text, null);
                    Diagnostics.Log("AI label set through Label property: " + text);
                    return;
                }
            }
            catch (Exception ex) { Diagnostics.Log("AI label property", ex); }
            try
            {
                var data = button.DataContext as RibbonControlData;
                if (data != null)
                {
                    data.Label = text;
                    Diagnostics.Log("AI label set through DataContext: " + text);
                    return;
                }
            }
            catch (Exception ex) { Diagnostics.Log("AI label data context", ex); }
            try
            {
                if (button.Content is string)
                {
                    button.Content = text;
                    Diagnostics.Log("AI label set through Content: " + text);
                    return;
                }
            }
            catch (Exception ex) { Diagnostics.Log("AI label content", ex); }
            Diagnostics.Log("AI label: no way to set it");
        }

        /// <summary>A one-click rewrite (Simplify, Shorten, Fix Grammar): Rewrite's path with the preset's instruction.</summary>
        private void OnPreset(CommandInfo c, RewritePreset p) { RunAction(c.Label, ActionKind.Rewrite, null, false, p); }

        /// <summary>The right-click preset items: the same handler as the ribbon's, with first-run setup offered once.</summary>
        private void RawPreset(CommandInfo c) { WithSetup(RawHandlerFor(c))(); }

        private void OnAsk()
        {
            if (!AiReady(Commands.Ask.Label)) return;
            var active = ActiveAdapter();
            var canInsert = active != null && active.IsEditableTopic && string.IsNullOrEmpty(active.SelectionText);
            using (var f = new AskForm(canInsert))
            {
                if (f.ShowDialog() != DialogResult.OK || string.IsNullOrEmpty(f.Instruction)) return;
                if (f.IsInsert) { RunInsert(Commands.Ask.Label, f.Instruction); return; }
                if (f.IsConversation) { RunConversation(Commands.Ask.Label, f.Instruction); return; }
                RunAction(Commands.Ask.Label, f.IsQuestion ? ActionKind.Question : ActionKind.Ask, f.Instruction);   // title of the result window
            }
        }

        /// <summary>Ask AI as a conversation: the instruction becomes the first message, and any proposed change can be applied as a tracked change.</summary>
        private void RunConversation(string title, string firstMessage)
        {
            try
            {
                var adapter = TopicToChange(title);
                if (adapter == null) return;
                var runner = NewRunner(adapter, true, false);
                if (runner == null) return;
                if (Refused(runner.TextRefusal(adapter), title)) return;
                runner.LogChecks = "rules+ai";
                var blocks = runner.PickBlocks(adapter);
                using (var f = new ConversationForm(title, runner, adapter, blocks, firstMessage)) f.ShowDialog();
                GettingStarted.Mark(ChecklistItem.AiRewrite);
            }
            catch (Exception ex)
            {
                Diagnostics.Log(title, ex);
                Notify.Failed(Owner, "finish \"" + title + "\"", ex, title);
            }
        }

        /// <summary>Write an Introduction: the same draft-and-insert path, under the heading above the caret, with a fixed instruction.</summary>
        private void OnIntroduction()
        {
            if (!AiReady(Commands.Introduction.Label)) return;
            var adapter = TopicToChange(Commands.Introduction.Label);
            if (adapter == null) return;
            string refusal;
            var anchor = DraftAnchor.ForIntroduction(adapter, out refusal);
            if (anchor == null) { Notify.Info(Owner, refusal, Commands.Introduction.Label); return; }
            RunInsert(Commands.Introduction.Label, null, anchor);
        }

        /// <summary>Insert at the cursor: drafts new text after the paragraph or heading the caret is in and, once the writer agrees, inserts it as one tracked change.</summary>
        private void RunInsert(string title, string instruction, System.Xml.XmlNode anchor = null)
        {
            try
            {
                var adapter = TopicToChange(title);
                if (adapter == null) return;
                string refusal;
                if (anchor == null) anchor = DraftAnchor.For(adapter, out refusal);
                else refusal = null;
                if (anchor == null) { Notify.Info(Owner, refusal, title); return; }
                var runner = NewRunner(adapter, true, false);
                if (runner == null) return;
                if (instruction == null) instruction = runner.IntroductionInstruction();
                runner.LogChecks = "rules+ai";
                using (var f = new InsertForm(title, runner, adapter, anchor, instruction))
                {
                    if (f.ShowDialog() != DialogResult.OK) return;
                }
                GettingStarted.Mark(ChecklistItem.AiRewrite);
            }
            catch (Exception ex)
            {
                Diagnostics.Log(title, ex);
                Notify.Failed(Owner, "finish \"" + title + "\"", ex, title);
            }
        }

        /// <summary>Lints every topic and snippet in the active topic's project (no AI cost) into the issues pane.</summary>
        private void OnLintProject() { LintProjectFiles(Commands.LintProject, false); }

        /// <summary>Lints the topics and snippets in the folders the writer picks (no AI cost), the same report as Lint Project.</summary>
        private void OnLintFolders() { LintProjectFiles(Commands.LintFolders, true); }

        private void LintProjectFiles(CommandInfo command, bool pickFolders)
        {
            try
            {
                // The open topic's project, else the project Flare has open (#526).
                var adapter = ProjectAdapter.Current(ActiveAdapter(), OpenProject);
                if (adapter == null)
                {
                    Notify.Info(Owner, pickFolders ? "Open a project first. Lint Folders lints the folders you pick in it."
                                                   : "Open a project first. Lint Project lints every topic and snippet in it.", command.Label);
                    return;
                }
                var files = ActionRunner.ProjectFiles(adapter.SourcePath);
                if (files.Count == 0)
                {
                    Notify.Info(Owner, "This project has no topics or snippets to lint.", command.Label);
                    return;
                }
                var root = Path.GetDirectoryName(files[0]);
                while (root != null && Directory.GetFiles(root, "*.flprj").Length == 0) root = Path.GetDirectoryName(root);
                var name = root == null ? "" : Path.GetFileName(root);
                var runner = NewRunner(adapter, true, true);   // before the picker, so a missing key or guide error shows first
                if (runner == null) return;
                if (pickFolders)
                {
                    var content = Path.Combine(root ?? "", "Content");
                    var folders = FolderScope.Folders(files, content);
                    if (folders.Count == 0)
                    {
                        Notify.Info(Owner, "This project has no folders with topics or snippets in them. Use Lint Project instead.", command.Label);
                        return;
                    }
                    List<string> picked;
                    using (var f = new FolderPickerForm(folders))
                    {
                        if (f.ShowDialog(Owner) != DialogResult.OK || f.Picked.Count == 0) return;
                        picked = f.Picked;
                    }
                    files = FolderScope.Filter(files, content, picked);
                    name = name + " - " + FolderScope.Describe(picked);
                }
                var panel = FindingsPanel.ForProject(runner, adapter, () => NewRunner(adapter, true, true), OpenForPane, files, name);
                panel.FindOpen = FindOpenAdapter;
                PanelHost.Show(panel, _nav.GetParentForm());
            }
            catch (Exception ex)
            {
                Diagnostics.Log(pickFolders ? "Lint folders" : "Lint project", ex);
                Notify.Failed(Owner, pickFolders ? "lint the folders" : "lint the project", ex, command.Label);
            }
        }

        /// <summary>
        /// The project Flare has open, read from its main window, or null. What Flare reported goes to diag.log (folder
        /// and file names only).
        /// </summary>
        private ProjectAdapter OpenProject()
        {
            var main = OwnerForm as B3.AppKit.Editor;
            if (main == null) { Diagnostics.Log("open project: Flare's main window wasn't found"); return null; }
            return ProjectAdapter.FromFlare(() => LocalPath(main.ProjectSourceUrl), () => LocalPath(main.ProjectRootUrl));
        }

        private static string LocalPath(B3.CoreKit.IUrl url) { return url == null ? null : url.ToSystemUri().LocalPath; }

        /// <summary>
        /// New Topic: the window drafts and writes the file; then the topic is opened, its issues listed, and a notice
        /// offers Undo (no topic was open, so Ctrl+Z has nothing to take back).
        /// </summary>
        private void OnNewTopic()
        {
            var title = Commands.NewTopic.Label;
            if (!AiReady(title)) return;
            var open = ProjectAdapter.Current(ActiveAdapter(), OpenProject);
            var project = open == null ? null : ProjectAdapter.For(open.SourcePath);
            var content = project == null ? null : TopicFile.ContentFolder(project.SourcePath);
            if (content == null)
            {
                Notify.Info(Owner, "Open a project first. New Topic adds a topic to it.", title);
                return;
            }
            var runner = NewRunner(project, true);
            if (runner == null) return;
            // A new topic goes beside the one the writer is in.
            var previous = ActiveEditorPath();
            var folder = previous == null ? "" : Path.GetDirectoryName(previous);
            folder = folder.StartsWith(content + "\\", StringComparison.OrdinalIgnoreCase) ? folder.Substring(content.Length + 1) : "";
            NewFile file;
            using (var f = new NewTopicForm(runner, content, folder, PluginSettings.Load().CurrentProvider, project.VariableValue, FlareTemplates.Folders()))
            {
                if (f.ShowDialog(Owner) != DialogResult.OK) return;
                file = f.CreatedFile;
            }
            var opened = OpenAdapter(file.Path) as FlareDocumentAdapter;
            if (opened == null)
            {
                Notify.Info(Owner, "House Style created " + file.Path + ". Open it from Content Explorer.", title);
                return;
            }
            var rulesOnly = LintChecksChoice.IsRulesOnly(PluginSettings.Load().LintChecks);
            var linter = NewRunner(opened, true, true);
            if (linter != null) ShowFindings(opened, linter, false, rulesOnly);
            UI.Toast.Show(OwnerForm, "Created " + Path.GetFileName(file.Path) + ".", "Undo", () => UndoNewTopic(file, previous));
        }

        private void UndoNewTopic(NewFile file, string previous)
        {
            var title = Commands.NewTopic.Label;
            try
            {
                string message;
                var removed = UI.NewTopicUndo.Run(file, OpenTopics().IsUnsaved(file.Path), () =>
                {
                    var doc = FindDocument(file.Path);
                    if (doc != null) new FlareDocumentAdapter(doc).Close();
                }, out message);
                if (!removed)
                {
                    Notify.Info(Owner, message, title);
                    return;
                }
                // Closing a topic from a plugin leaves the keyboard focus nowhere.
                if (previous != null && File.Exists(previous)) OpenAdapter(previous);
                else if (OwnerForm != null) OwnerForm.Activate();
                UI.Toast.Show(OwnerForm, message);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("New topic: undo", ex);
                Notify.Failed(Owner, "remove the new topic", ex, title);
            }
        }

        private void OnSettings()
        {
            bool runSetup, tour;
            using (var f = new SettingsForm(PluginDirectory, _updates == null ? null : (Func<string>)_updates.WhyOff,
                                            owner => OnExportLlm(owner), owner => OnDiagnostics(owner), owner => OnReportProblem(owner)))
            {
                if (f.ShowDialog(Owner) == DialogResult.OK) { RefreshTeam(); ReapplyLogLevel(); }
                runSetup = f.RunSetupRequested;
                tour = f.TourRequested;
            }
            AiChanged();
            if (runSetup) RunSetup();
            if (tour) StartTour();
        }

        /// <summary>New Style Guide, or Share with My Team: makes the guide and uses it as the team guide.</summary>
        private void OnNewGuide(bool share)
        {
            var settings = PluginSettings.Load();
            var team = settings.HasTeamGuide(PluginDirectory) ? GuideSettings.DisplayName(settings.GuideRoot(PluginDirectory)) : null;
            var command = share ? Commands.ShareGuide : Commands.NewGuide;
            if (share && team != null)
            {
                Notify.Info(Owner, "You already use the team style guide " + team + ". To share your own style guide, first remove the team folder in Settings.", command.Label);
                return;
            }
            string folder, name;
            using (var f = new NewGuideForm(PluginDirectory, share, team))
            {
                if (f.ShowDialog(Owner) != DialogResult.OK) return;
                folder = f.Folder; name = f.GuideName;
            }
            settings = PluginSettings.Load();
            settings.StyleLayers = folder;
            settings.Save();
            RefreshTeam();
            Notify.Info(Owner, share ? "Your team can now use " + name + ". Ask them to choose " + folder + " in House Style Settings."
                                     : "House Style now uses " + name + ". It applies the next time you lint.", command.Label);
        }

        private void OnGuideSettings()
        {
            if (Team.Current == null) RefreshTeam();
            if (Team.Current == null || Team.Current.GuideRoot == null) return;
            using (var f = new GuideSettingsForm(Team.Current))
                if (f.ShowDialog(Owner) == DialogResult.OK) RefreshTeam();
        }

        private bool _setupOffered;

        /// <summary>
        /// Welcome on first start: with no settings file yet, setup opens by itself once Flare's window is up, before any
        /// click. Also remembers when House Style first started (the checklist shows for the first week).
        /// </summary>
        private void Welcome()
        {
            try { var o = Onboarding.Load(); if (o.Started(DateTime.UtcNow)) o.Save(); }
            catch (Exception ex) { Diagnostics.Log("onboarding start", ex); }
            if (!FirstRun.IsNeeded()) return;
            var form = _nav.GetParentForm();
            if (form == null) return;
            Action show = () =>
            {
                if (_setupOffered || !FirstRun.IsNeeded()) return;
                _setupOffered = true;
                Safe.Run("Welcome", RunSetup);
            };
            if (form.IsHandleCreated && form.Visible) form.BeginInvoke(show);
            else form.Shown += (s, e) => form.BeginInvoke(show);
        }

        /// <summary>
        /// The command, preceded once by first-run setup when there is no settings file yet (setup didn't open at start, or
        /// the writer closed Flare's window before it did). Never twice in a session even if the settings couldn't be saved.
        /// </summary>
        private Action WithSetup(Action command)
        {
            return () =>
            {
                if (!_setupOffered && FirstRun.IsNeeded())
                {
                    _setupOffered = true;
                    try { RunSetup(); }
                    catch (Exception ex) { Diagnostics.Log("first-run setup", ex); }
                }
                command();
            };
        }

        /// <summary>
        /// The three setup steps; finishing or closing saves the settings, then the team and guide are reloaded. The first
        /// time setup is finished, the guided first lint follows.
        /// </summary>
        private void RunSetup()
        {
            bool completed;
            using (var f = new SetupForm(PluginDirectory)) { f.ShowDialog(Owner); completed = f.Completed; }
            Diagnostics.Enabled = PluginSettings.Load().WriteDiagnostics;
            ReapplyLogLevel();
            AiChanged();
            RefreshTeam();
            if (!completed) return;
            var o = Onboarding.Load();
            if (o.TourOffered) return;
            StartTour();
        }

        /// <summary>
        /// The guided first lint: the writer picks the sample project or the open topic (or Skip); then five steps in the
        /// issues pane's hint strip. Started after the first setup, and from Help or Settings.
        /// </summary>
        private void StartTour()
        {
            var active = ActiveAdapter();
            var topicOpen = active != null && active.IsEditableTopic;
            TourChoice choice;
            using (var f = new TourStartForm(topicOpen)) choice = f.ShowDialog(Owner) == DialogResult.OK ? f.Choice : TourChoice.Skip;
            var o = Onboarding.Load();
            o.TourOffered = true;
            o.Save();
            if (choice == TourChoice.Skip) return;
            if (choice == TourChoice.Sample)
            {
                string topic;
                try { topic = PracticeProject.Prepare(PluginDirectory, PracticeProject.DefaultFolder); }
                catch (Exception ex)
                {
                    Diagnostics.Log("practice project", ex);
                    Notify.Error(Owner, "House Style couldn't copy the practice project.", "Try again from Help, or practice on a topic of your own.", ex, Commands.Tour.Label);
                    return;
                }
                // Flare's plugin API opens files, not projects: the practice topic opens on its own, and Lint Project
                // still finds its project (the .flprj next to it).
                if (OpenAdapter(topic) == null)
                {
                    Notify.Warn(Owner, "House Style couldn't open the practice topic. Open " + topic + " in Flare, then click Lint Topic.", Commands.Tour.Label);
                }
            }
            var tour = GuidedTour.Start(choice == TourChoice.Sample);
            var form = _nav.GetParentForm();
            if (form != null) Toast.Show(form, tour.Hint, "Skip Tour", GettingStarted.EndTour);
        }

        /// <summary>
        /// Who is writing, who owns the guide, where shared feedback goes; then (in the background) whether the guide
        /// has changed on its git server.
        /// </summary>
        private void RefreshTeam()
        {
            try
            {
                var settings = PluginSettings.Load();
                FeedbackLog.PersonalPath = Path.Combine(PluginSettings.SettingsDirectory, "feedback.jsonl");
                // With no team guide, rule changes go to the writer's own guide in %APPDATA% (created from the bundled one on
                // first need), never to the plugin folder: standard users can't write under Program Files.
                var team = Team.Load(settings.GuideRoot(PluginDirectory), settings.FeedbackFolder);
                team.SeedFrom = settings.ReadOnlyGuide(PluginDirectory);
                settings.GuideRoots(PluginDirectory);   // upgrades a writer's guide in the old layout (a full copy) before first use
                Team.Current = team;
                GatewayDefault.Warm(settings);
                PromptBuilder.DefaultOverrideFolder = team.GuideRoot == null ? null : Path.Combine(team.GuideRoot, Path.Combine("FlareAI", "prompts"));
                Diagnostics.Log("Team: writer " + (string.IsNullOrEmpty(team.Writer) ? "not set" : "set") + " guide=" + team.GuideRoot + " strict=" + team.IsStrict + " owner=" + team.IsOwner + " feedback=" + (team.FeedbackFolder ?? "(personal)"));
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    // Read-only detection on load: a create-and-delete probe (shares report attributes unreliably).
                    try { if (team.IsStrict && !team.IsPersonal) Diagnostics.Log("Guide access: " + (team.ProbeGuide() ?? "writable") + (team.AccessNotice == null ? "" : " — " + team.AccessNotice)); }
                    catch (Exception ex) { Diagnostics.Log("guide access", ex); }
                    GuideUpdates.Refresh(team);
                });
            }
            catch (Exception ex) { Diagnostics.Log("Team", ex); }
        }

        /// <summary>Meta description, index keywords, synonyms, micro content and glossary candidates for the open topic.</summary>
        private void OnAssist()
        {
            try
            {
                var adapter = TopicToChange(Commands.TopicMetadata.Label);
                if (adapter == null) return;
                var runner = NewRunner(adapter);
                if (runner == null || Refused(runner.AssistRefusal(adapter), Commands.TopicMetadata.Label)) return;
                using (var f = new AssistForm(runner, adapter)) f.ShowDialog(_nav.GetParentForm());
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Topic metadata", ex);
                Notify.Failed(Owner, "suggest topic metadata", ex, Commands.TopicMetadata.Label);
            }
        }

        // ---- LLM-ready output ------------------------------------------------------------------

        /// <summary>After a build: when enabled, add Markdown + llms.txt to the output that was just built (in the background).</summary>
        private void OnCompileComplete(object sender, EventArgs e)
        {
            try
            {
                if (PostedToUi(() => OnCompileComplete(sender, e))) return;
                var settings = PluginSettings.Load();
                if (!settings.LlmExportAfterBuild) return;
                var adapter = ActiveAdapter();
                var topic = adapter == null ? null : adapter.SourcePath;
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        var output = NewestOutput(topic, TimeSpan.FromMinutes(10));   // searches the Output folder: not on the UI thread
                        if (output == null) { Diagnostics.Log("LLM export: no fresh HTML output found after the build"); return; }
                        Diagnostics.Log("LLM export after build: " + RunLlmExport(settings, output));
                    }
                    catch (Exception ex) { ReportExportFailure(ex); }
                });
            }
            catch (Exception ex) { ReportExportFailure(ex); }
        }

        private void ReportExportFailure(Exception ex)
        {
            Diagnostics.Log("CompileComplete", ex);
            ErrorReporter.Background(OwnerForm, "House Style couldn't add the LLM-ready Markdown after the build.", ex);
        }

        /// <summary>Exports the newest HTML output of the open project (or a folder the author picks) as Markdown + llms.txt.</summary>
        private void OnExportLlm(IWin32Window owner)
        {
            try
            {
                var settings = PluginSettings.Load();
                var adapter = ActiveAdapter();
                var output = NewestOutput(adapter == null ? null : adapter.SourcePath, TimeSpan.MaxValue);
                using (var dlg = new FolderBrowserDialog { Description = "Choose a built HTML5 or Clean HTML output. House Style adds Markdown for each topic and llms.txt to it.", SelectedPath = output ?? "" })
                {
                    if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                    output = dlg.SelectedPath;
                }
                var summary = RunLlmExport(settings, output);
                Diagnostics.Log("LLM export: " + summary);
                if (Notify.AskYesNo(owner, summary + "\n\nOpen the folder?", Commands.ExportLlm.Label))
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + output + "\"");
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Export for LLMs", ex);
                Notify.Failed(owner, "export for LLMs", ex, Commands.ExportLlm.Label);
            }
        }

        /// <summary>Turns the built output into Markdown per topic + llms.txt; returns a one-line summary.</summary>
        private static string RunLlmExport(PluginSettings settings, string output)
        {
            var r = FlareAI.Core.Output.LlmExport.Export(output.TrimEnd('\\'));
            return Plural.Of(r.Topics, "topic") + " exported as Markdown to " + r.Markdown + ", with llms.txt and llms-full.txt in " + output + ".";
        }

        /// <summary>The most recently built output folder of the project (Output\user\Target or Output\Target), or null.</summary>
        private static string NewestOutput(string anyProjectPath, TimeSpan maxAge)
        {
            if (string.IsNullOrEmpty(anyProjectPath)) return null;
            var dir = Path.GetDirectoryName(anyProjectPath);
            while (dir != null && Directory.GetFiles(dir, "*.flprj").Length == 0) dir = Path.GetDirectoryName(dir);
            if (dir == null || !Directory.Exists(Path.Combine(dir, "Output"))) return null;
            DirectoryInfo best = null;
            foreach (var d in new DirectoryInfo(Path.Combine(dir, "Output")).GetDirectories("*", SearchOption.AllDirectories))
            {
                if (d.Name.Equals("Temporary", StringComparison.OrdinalIgnoreCase) || d.FullName.IndexOf("\\Temporary\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (d.GetFiles("*.htm").Length == 0 && d.GetFiles("*.html").Length == 0) continue;     // a target root holds Default.htm / index files
                if (d.Parent != null && best != null && d.FullName.StartsWith(best.FullName + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                if (best == null || d.LastWriteTimeUtc > best.LastWriteTimeUtc) best = d;
            }
            if (best == null || DateTime.UtcNow - best.LastWriteTimeUtc > maxAge) return null;
            // Walk up to the target folder (the one directly under Output or Output\user).
            var root = new DirectoryInfo(Path.Combine(dir, "Output")).FullName;
            var t = best;
            while (t.Parent != null && t.Parent.Parent != null && !t.Parent.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)
                   && !t.Parent.Parent.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)) t = t.Parent;
            return t.FullName;
        }

        /// <summary>Right-click Add Rule from Selection: the Add Rule window, started from the selected text.</summary>
        private void OnAddRuleFromSelection()
        {
            var adapter = ActiveAdapter();
            AddRuleFlow.Add(Owner, RuleDraft.FromSelection(adapter == null ? null : adapter.SelectionText));
        }

        /// <summary>Proposes style-guide rules from the open project's content and from notes.</summary>
        private void OnBuildGuide()
        {
            try
            {
                var settings = PluginSettings.Load();
                var style = StyleService(settings);
                var adapter = ActiveAdapter();
                var project = adapter == null ? null : adapter.SourcePath;
                using (var f = new BuildGuideForm(Team.Current, style, project,
                           () => adapter == null ? NewRunnerWithoutTopic(settings, style, null) : NewRunner(adapter, false), OpenAdapter))
                    f.ShowDialog(_nav.GetParentForm());
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Import rules", ex);
                Notify.Failed(Owner, "import rules", ex, Commands.ImportRules.Label);
            }
        }

        /// <summary>The owner's report: what the team's review decisions say about each rule.</summary>
        private void OnTuneGuide(CommandInfo asCommand)
        {
            try
            {
                var settings = PluginSettings.Load();
                var style = StyleService(settings);
                var adapter = ActiveAdapter();
                var project = settings.UseProjectLayer && adapter != null ? adapter.SourcePath : null;
                // Turned-off rules: the guides in effect (the read-only one in the plugin folder lists its defaults, which the
                // writer turns back on with a row in their own guide) and the open project.
                var pluginDir = PluginDirectory;
                // A team guide gets the bundled defaults too (StyleEngine layers them before it), so they are listed first.
                Func<IList<string>> roots = () =>
                {
                    var list = settings.GuideRoots(pluginDir);
                    var hasBundled = false;
                    foreach (var r in list) hasBundled |= PluginSettings.IsUnder(r, pluginDir);
                    if (!hasBundled) list.Insert(0, PluginSettings.BundledGuide(pluginDir));
                    return list;
                };
                Func<string, bool> isDefault = r => PluginSettings.IsUnder(r, pluginDir);
                var openProject = adapter != null ? adapter.SourcePath : null;
                // My Requests is the same window in its writer view; it also offers Import Rules, which sends add-rule requests.
                var mine = asCommand == Commands.MyRequests;
                using (var f = new TuneGuideForm(Team.Current, style, project, OpenAdapter, doc => NewRunner(doc as FlareDocumentAdapter, false), roots, openProject, isDefault,
                                                 owner => ShowStyleRules(owner, style, project, openProject),
                                                 mine ? Commands.MyRequests.Label : null, mine ? (Action)OnBuildGuide : null))
                    f.ShowDialog(_nav.GetParentForm());
            }
            catch (Exception ex)
            {
                var label = (asCommand ?? Commands.RuleDecisions).Label;
                Diagnostics.Log(label, ex);
                Notify.Failed(Owner, "open " + label, ex, label);
            }
        }

        /// <summary>Every rule of the style guide, with search and filters, to turn rules off or back on.</summary>
        private void OnStyleRules()
        {
            try
            {
                var settings = PluginSettings.Load();
                var style = StyleService(settings);
                var adapter = ActiveAdapter();
                var project = settings.UseProjectLayer && adapter != null ? adapter.SourcePath : null;   // the guide the checks use
                ShowStyleRules(_nav.GetParentForm(), style, project, adapter != null ? adapter.SourcePath : null);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Rules", ex);
                Notify.Failed(Owner, "show the rules", ex, Commands.Rules.Label);
            }
        }

        private void ShowStyleRules(IWin32Window owner, StyleEngine style, string project, string openProject)
        {
            var pluginDir = PluginDirectory;
            using (var f = new StyleRulesForm(Team.Current, style, project, openProject, r => PluginSettings.IsUnder(r, pluginDir)))
                f.ShowDialog(owner);
        }

        /// <summary>Tests the layered style guide (tables against examples; optionally prose rules against the AI).</summary>
        private void OnValidateGuide()
        {
            try
            {
                var settings = PluginSettings.Load();
                var style = StyleService(settings);
                var adapter = ActiveAdapter();
                var project = settings.UseProjectLayer && adapter != null ? adapter.SourcePath : null;
                using (var f = new GuideReportForm(style, () => adapter == null ? NewRunnerWithoutTopic(settings, style, project) : NewRunner(adapter), project))
                    f.ShowDialog(_nav.GetParentForm());
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Test rules", ex);
                Notify.Failed(Owner, "test the rules", ex, Commands.TestRules.Label);
            }
        }

        private ActionRunner NewRunnerWithoutTopic(PluginSettings settings, StyleEngine style, string project)
        {
            ILlmClient llm;
            try { llm = LlmClientFactory.Create(settings); }
            catch (LlmException lex) { Notify.Warn(Owner, lex.Message); return null; }
            return new ActionRunner(llm, PromptBuilder.For(style, project), settings.MaxTokens, style, project, RoutingFor(settings))
            { Parallelism = settings.Parallelism > 0 ? settings.Parallelism : 6 };
        }

        private void OnDiagnostics(IWin32Window owner)
        {
            try
            {
                var adapter = ActiveAdapter();
                var sb = new System.Text.StringBuilder();
                // About: version, automatic updates, last check (issue #101).
                sb.AppendLine(_updates != null ? _updates.Describe() : "House Style " + Version);
                sb.AppendLine("Doc: " + (adapter == null ? "(none)" : adapter.SourcePath));
                if (adapter != null)
                {
                    sb.AppendLine("Editable topic: " + adapter.IsEditableTopic);
                    sb.AppendLine("Selection text: \"" + adapter.SelectionText + "\"");
                    sb.AppendLine("Selection nodes:");
                    foreach (var n in adapter.SelectionNodes) sb.AppendLine("  " + n.NodeType + " " + n.Name + " parent=" + (n.ParentNode == null ? "-" : n.ParentNode.Name));
                    if (adapter.IsEditableTopic)
                    {
                        sb.AppendLine("Blocks BlockSelector would pick:");
                        var picked = Core.Editing.BlockSelector.SelectBlocks(adapter.Document, adapter.SelectionNodes);
                        foreach (var b in picked)
                            sb.AppendLine("  <" + b.Name + "> " + Shorten(b.InnerText, 60));
                        // How Flare holds pending tracked changes in memory (for the tracked-change readers).
                        var ns = new System.Xml.XmlNamespaceManager(adapter.Document.NameTable);
                        ns.AddNamespace("MadCap", Core.Editing.BlockSelector.MadCapNs);
                        var data = adapter.Document.SelectSingleNode("//MadCap:changeData", ns);
                        Diagnostics.LogContent("DIAG changeData: " + (data == null ? "(none)" : Shorten(data.OuterXml, 1500)));
                        if (picked.Count > 0) Diagnostics.LogContent("DIAG first block XML: " + Shorten(picked[0].OuterXml, 3000));
                    }
                }
                var settingsNow = PluginSettings.Load();
                sb.AppendLine().Append(RoutingFor(settingsNow).Describe());
                var usage = Usage.Snapshot();
                if (usage.Count > 0)
                {
                    sb.AppendLine("AI use this session:");
                    foreach (var u in usage)
                        sb.AppendLine("  " + u.Task + " · " + u.Model + ": " + Plural.Of(u.Calls, "call") + ", " + u.Input + " in (" + u.CacheRead + " cached) / " + u.Output + " out" + (u.Priced ? ", ~$" + u.Usd.ToString("0.000") : "") + ", " + u.Seconds.ToString("0") + " s");
                }
                // The selection and blocks quote the topic: the content log only, never diag.log (which can go with a report).
                Notify.Report(owner, Commands.Diagnostics.Label, sb + "\n(The same text is in the log at " + Diagnostics.ContentLogPath + ".)");
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Diagnostics", ex);
                Notify.Failed(owner, "collect diagnostics", ex, Commands.Diagnostics.Label);
            }
        }

        /// <summary>
        /// The open topic a command is about to change, or null after saying why not. Every command that changes the topic
        /// starts here, so it is refused for a file open as text before any AI call.
        /// </summary>
        private FlareDocumentAdapter TopicToChange(string title)
        {
            var path = ActiveEditorPath();
            var adapter = ActiveAdapter();
            // A file in the Internal Text Editor has no adapter of Flare's, only the stand-in that says so.
            var open = (IDocumentAdapter)adapter ?? (path == null ? null : TextEditorOnly(path));
            if (open != null && open.TextView != TextView.None)
            {
                Notify.Info(Owner, TextViews.Refusal(open.TextView), title);
                return null;
            }
            if (adapter != null && adapter.IsEditableTopic) return adapter;
            Notify.Info(Owner, "Open a topic in the XML Editor first.", title);
            return null;
        }

        /// <summary>Says why a command that needs text can't start, and returns true.</summary>
        private bool Refused(string refusal, string title)
        {
            if (refusal != null) Notify.Info(Owner, refusal, title);
            return refusal != null;
        }

        private void RunAction(string title, ActionKind kind, string instruction, bool rulesOnly = false, RewritePreset preset = null, bool fresh = false)
        {
            try
            {
                // Lint and questions only read, so they run on a file open as text. Everything else changes the topic.
                var reads = kind == ActionKind.CheckStyle || kind == ActionKind.Question;
                var adapter = reads ? ActiveAdapter() : TopicToChange(title);
                if (reads && (adapter == null || !adapter.IsEditableTopic))
                {
                    Notify.Info(Owner, "Open a topic in the XML Editor first.", title);
                    return;
                }
                if (adapter == null) return;
                var runner = NewRunner(adapter, true, kind == ActionKind.CheckStyle);
                if (runner == null) return;
                if (kind != ActionKind.CheckStyle && Refused(kind == ActionKind.Question ? runner.QuestionRefusal(adapter) : runner.TextRefusal(adapter), title)) return;
                if (preset != null) instruction = runner.PresetInstruction(preset);
                runner.LogChecks = rulesOnly ? "rules" : "rules+ai";
                if (kind == ActionKind.CheckStyle)
                {
                    // Docked (or floating) and modeless: the author works through the list while editing.
                    ShowFindings(adapter, runner, true, rulesOnly, fresh: fresh);
                    return;
                }
                using (var f = new ResultForm(title, runner, adapter, kind, instruction) { CorrectsOnly = preset != null && preset.CorrectsOnly })
                {
                    var result = f.ShowDialog();
                    if (kind == ActionKind.Question) return;   // an answer changes nothing, so there is nothing to mark or note
                    if (result != DialogResult.OK) return;
                    if (f.Shortfall != null)
                    {
                        Notify.Info(Owner, f.Shortfall, title);
                        return;
                    }
                }
                GettingStarted.Mark(ChecklistItem.AiRewrite);
                GettingStarted.Note(_nav.GetParentForm(), FirstTimeNote.FirstAiRewrite);
            }
            catch (Exception ex)
            {
                Diagnostics.Log(title, ex);
                Notify.Failed(Owner, "finish \"" + title + "\"", ex, title);
            }
        }

        /// <summary>Fresh settings + LLM client per action; the docstyle server process is shared. Null if not configured.</summary>
        private ActionRunner NewRunner(FlareDocumentAdapter adapter)
        {
            return NewRunner(adapter, true);
        }

        /// <param name="projectLayer">False for style-guide topics: the guide project is already a layer.</param>
        /// <param name="lintOnly">True for work that needs no AI (Lint Project): runs without a key; AI buttons then report why.</param>
        private ActionRunner NewRunner(IDocumentAdapter adapter, bool projectLayer, bool lintOnly = false)
        {
            if (adapter == null) return null;
            var topicPath = adapter.SourcePath;
            var settings = PluginSettings.Load();
            ILlmClient llm;
            try { llm = LlmClientFactory.Create(settings); }
            catch (LlmException lex)
            {
                if (lintOnly) llm = new UnavailableClient(lex.Message, settings);
                else if (settings.AiOff)
                {
                    OfferAiOn(null);
                    return null;
                }
                else
                {
                    Notify.Warn(Owner, lex.Message);
                    OnSettings();
                    return null;
                }
            }
            var style = StyleService(settings);
            var project = settings.UseProjectLayer && projectLayer ? topicPath : null;
            return new ActionRunner(llm, PromptBuilder.For(style, project), settings.MaxTokens, style, project, RoutingFor(settings))
            {
                Parallelism = settings.Parallelism > 0 ? settings.Parallelism : 6,
                VariableValue = adapter.VariableValue,
                Answers = Reviews,
                OpenTopics = OpenTopics()
            };
        }

        private FlareOpenTopics OpenTopics() { return new FlareOpenTopics(() => OwnerForm); }

        private static Routing RoutingFor(PluginSettings settings)
        {
            return settings.Routing(Team.Current == null ? null : Team.Current.GuideRoot);
        }

        private StyleEngine _style;
        private string _styleKey;

        /// <summary>
        /// The in-process style guide and linter; rebuilt when the configured guide projects change. It asks for the guide
        /// roots before each use (the writer's own guide joins once created) and reloads when any guide file changes.
        /// </summary>
        private StyleEngine StyleService(PluginSettings settings)
        {
            var key = settings.StyleLayers ?? "";
            if (_style == null || _styleKey != key)
            {
                var pluginDir = PluginDirectory;
                // A team guide that can't be reached: check with its last saved copy (#246); with no copy, with the bundled
                // guide plus the writer's own changes. Either way, say so. Copies refresh in the background after a lint.
                var copies = GuideCopy.ForWriter;
                _style = new StyleEngine(() => settings.GuideRoots(pluginDir), PluginSettings.BundledGuide(pluginDir))
                {
                    Fallback = () => new PluginSettings { StyleLayers = "" }.GuideRoots(pluginDir),
                    PersonalGuide = PluginSettings.UserGuidePath,
                    CopyOf = copies.Find,
                    GuideRead = copies.RefreshInBackground
                };
                var configured = settings.GuideRoots(pluginDir);
                System.Threading.ThreadPool.QueueUserWorkItem(_ => copies.Prune(configured));
                _styleKey = key;
                // Stamp the log with the rule set in force; read off the UI thread, once per rebuild.
                var engine = _style;
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { FileLog.RuleSetVersion = engine.RuleSetVersion(null); } catch (Exception) { }
                });
            }
            return _style;
        }

        private static readonly ReviewCache Reviews = new ReviewCache(ReviewCache.DefaultCapacity, FlareAI.Core.Paths.Reviews);

        private void ShowFindings(FlareDocumentAdapter adapter, ActionRunner runner, bool aiOnStart, bool rulesOnly, bool front = true, bool fresh = false)
        {
            PanelHost.Show(new FindingsPanel(runner, adapter, () => NewRunner(adapter, true, true), OpenForPane, Reviews, aiOnStart) { FindOpen = FindOpenAdapter, OpenSettings = OnSettings, RulesOnly = rulesOnly, FreshReview = fresh }, _nav.GetParentForm(), front);
        }

        /// <summary>
        /// While the findings view is open it follows the active topic: instant lint for the new topic, plus the AI
        /// review only if this exact content was reviewed before (cache). Snippet tabs opened by our own fixes don't count.
        /// </summary>
        private EditorIntegration _editor;

        /// <summary>
        /// Flare raises the compile events from its build, which may not be the UI thread. The editor and its document list
        /// are read and changed on the UI thread only, so <paramref name="handler"/> is posted there. True when it was.
        /// </summary>
        private bool PostedToUi(Action handler)
        {
            var form = OwnerForm;
            if (form == null || !form.IsHandleCreated || !form.InvokeRequired) return false;
            form.BeginInvoke(handler);
            return true;
        }

        private void OnCompileStart(object sender, EventArgs e)
        {
            try
            {
                if (PostedToUi(() => OnCompileStart(sender, e))) return;
                _editor.OnCompileStart(() => ProjectAdapter.Current(ActiveAdapter(), OpenProject));
            }
            catch (Exception ex) { Diagnostics.Log("CompileStart", ex); ErrorReporter.Background(OwnerForm, "House Style couldn't lint the project before the build.", ex); }
        }

        /// <summary>A runner for the linter only (live check, check on save, report before build): no API key needed.</summary>
        private ActionRunner LintRunner(IDocumentAdapter adapter)
        {
            var settings = PluginSettings.Load();
            var style = StyleService(settings);
            if (style == null) return null;
            var project = settings.UseProjectLayer ? adapter.SourcePath : null;
            return new ActionRunner(null, PromptBuilder.For(style, project), 0, style, project, RoutingFor(settings)) { VariableValue = adapter.VariableValue, OpenTopics = OpenTopics() };
        }

        private void OnDocumentSwitched(object sender, EventArgs e)
        {
            NoteOpenDocuments();
            FollowActiveTopic();
        }

        private void NoteOpenDocuments()
        {
            try { if (_editor != null) _editor.AttachAll(); } catch (Exception ex) { Diagnostics.Log("editor", ex); }
        }

        private System.Windows.Forms.Timer _topicWatch;
        private string _seenTopic;     // the active file at the last tick
        private string _followedTopic; // see PaneFollow

        /// <summary>
        /// DocumentSwitched isn't enough to follow the writer: on a tab click, and when a topic opens while the editor has
        /// the focus, Flare raises it while the document being left is still active, and not again. So the active
        /// editor's file is watched too.
        /// </summary>
        private void WatchActiveTopic(object sender, EventArgs e)
        {
            try
            {
                var path = ActiveEditorPath();
                if (!string.Equals(path, _seenTopic, StringComparison.OrdinalIgnoreCase)) { _seenTopic = path; NoteOpenDocuments(); }
                FollowActiveTopic();
            }
            catch (Exception ex) { Diagnostics.Log("topic watch", ex); }
            E2EHook.TopicWatched();
        }

        /// <summary>Moves the open Issues pane to the active topic. Safe to call at any time: a second call for one switch does nothing.</summary>
        private void FollowActiveTopic()
        {
            string path = null;
            try
            {
                var current = PanelHost.TopicPanel;
                if (current == null || !PanelHost.IsOpen) return;
                if (PanelHost.Showing) { Diagnostics.Log("topic watch: the pane is still being shown"); return; }
                path = ActiveEditorPath();
                var modal = false;
                foreach (Form f in Application.OpenForms) if (f.Modal && f.Visible) modal = true;   // follow once it closes
                var step = PaneFollow.Decide(true, PanelHost.TopicShown, current.IsBusy, modal, _followedTopic, current.TopicPath, path);
                if (step == PaneStep.InStep) _followedTopic = path;
                if (step != PaneStep.Follow) return;
                var adapter = ActiveAdapter();
                if (adapter == null || !adapter.IsEditableTopic) return;
                _followedTopic = path;
                var runner = NewRunner(adapter, true, true);
                if (runner != null) ShowFindings(adapter, runner, false, LintChecksChoice.IsRulesOnly(PluginSettings.Load().LintChecks), front: false);
            }
            catch (Exception ex)
            {
                _followedTopic = path;   // one message for a topic that can't be linted, not one every tick
                Diagnostics.Log("follow topic", ex);
                ErrorReporter.Background(OwnerForm, "House Style couldn't lint the topic you opened.", ex);
            }
        }

        private IEditorContext _editors;
        private bool _stopped;

        /// <summary>
        /// Flare's editor, one context for the plugin's lifetime. IHost.GetEditorContext() builds a new one on every call,
        /// and each stays subscribed to Flare's editor and to every open document until it is disposed (on Stop). Null after
        /// Stop: a late call must not build a context that nothing would dispose.
        /// </summary>
        private IEditorContext Editors { get { return _stopped ? null : _editors ?? (_editors = _host.GetEditorContext()); } }

        /// <summary>The file in Flare's active editor, read from Flare's window. The context's own active document can lag a switch.</summary>
        private string ActiveEditorPath()
        {
            var main = OwnerForm as B3.AppKit.Editor;
            var active = main == null ? null : main.MainRootEditor.FindActiveEditor();
            var url = active == null ? null : active.CurrentUrl;
            return url == null ? null : url.ToSystemUri().LocalPath;
        }

        /// <summary>The context's wrapper for an open document, else null.</summary>
        private IDocument FindDocument(string path)
        {
            var editors = Editors;
            if (editors == null) return null;
            foreach (var o in editors.GetDocuments())
            {
                var d = o as IDocument;
                if (d != null && string.Equals(d.GetSourceUrl(), path, StringComparison.OrdinalIgnoreCase)) return d;
            }
            return null;
        }

        /// <summary>Opens (or activates) a file in Flare's editor and wraps it; null if Flare can't open it.</summary>
        private IDocumentAdapter OpenAdapter(string path)
        {
            try
            {
                var full = Path.GetFullPath(path);
                var wasOpen = FindDocument(full) != null;
                // Not IEditorContext.OpenDocument: it returns a new wrapper each time that stays subscribed to the editor.
                var main = OwnerForm as B3.AppKit.Editor;
                if (main == null) return null;
                main.MainRootEditor.Open(new B3.CoreKit.Url(full));
                var doc = FindDocument(full);
                return doc == null ? null : new FlareDocumentAdapter(doc) { OpenedByPlugin = !wasOpen };
            }
            catch (Exception ex)
            {
                Diagnostics.Log("open " + path, ex);
                return null;
            }
        }

        /// <summary><see cref="OpenAdapter"/> for the issues pane, which also needs to know a file is open only as text.</summary>
        private IDocumentAdapter OpenForPane(string path) { return OpenAdapter(path) ?? TextEditorOnly(path); }

        /// <summary>A stand-in for a file with no document because it is in the Internal Text Editor, else null.</summary>
        private IDocumentAdapter TextEditorOnly(string path)
        {
            try
            {
                var view = FlareOpenTopics.ViewOf(OwnerForm, Path.GetFullPath(path));
                return view == TextView.None ? null : new TextEditorDocument(path, view);
            }
            catch (Exception ex) { Diagnostics.Log("editor view of " + path, ex); return null; }
        }

        /// <summary>The document at <paramref name="path"/> if it is open in Flare (a fresh adapter: its current DOM), else null. Never opens or activates it.</summary>
        private IDocumentAdapter FindOpenAdapter(string path)
        {
            try
            {
                var open = FindDocument(path);
                if (open != null) return new FlareDocumentAdapter(open);
            }
            catch (Exception ex) { Diagnostics.Log("find open " + path, ex); }
            return TextEditorOnly(path);
        }

        private FlareDocumentAdapter ActiveAdapter()
        {
            var path = ActiveEditorPath();
            var doc = path == null ? null : FindDocument(path);
            return doc == null ? null : new FlareDocumentAdapter(doc);
        }

        private static string PluginDirectory
        {
            get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
        }

        private static string Shorten(string s, int n) { s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); return s.Length <= n ? s : s.Substring(0, n) + "…"; }
    }
}
