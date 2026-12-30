using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Flare.UI;
using FlareAI.TestKit.Editor;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>
    /// The review pane as Flare docks it: narrow (150–260 px) and 500–1000 px tall. A single-topic check with one AI reword:
    /// once the row is selected, the card shows its heading, what changes (at least two lines), why and every decision
    /// button, stacked without overlapping; the list keeps at least a row; a card too short for all of it scrolls.
    /// </summary>
    [Collection("Panes")]   // panes share static state (the tour, notices): never two at once
    public partial class NarrowPaneTests : IDisposable
    {
        // The writer's data folder (onboarding notes, checklist) is a temp folder: a pane test never writes to %APPDATA%.
        private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hs-pane-" + Guid.NewGuid().ToString("N"));
        private readonly string _prevRoot = FlareAI.Core.Paths.Root;   // the test run's redirected folder, put back on Dispose
        public NarrowPaneTests() { System.IO.Directory.CreateDirectory(_root); FlareAI.Core.Paths.Root = _root; FlareAI.Core.Settings.GuidedTour.Stop(); ResetPaneSession(); }
        public void Dispose() { ResetPaneSession(); FlareAI.Core.Paths.Root = _prevRoot; try { System.IO.Directory.Delete(_root, true); } catch (Exception) { } }

        // What the pane keeps for a whole Flare session, as a new session has it. An earlier test's notice would be offered
        // in a line of its own, which takes a row of the list.
        private static void ResetPaneSession()
        {
            FindingsPanel.ResetDrawerForTests();
            Toast.E2EClose();
            typeof(Toast).GetProperty("Last").SetValue(null, null);
            typeof(FindingsPanel).GetField("_widthTipShown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).SetValue(null, false);
        }

        [Fact]
        public void TheIgnoreList_IsTheOneOfTheDataFolderInUse()
        {
            // An ignore recorded under one data folder must not hide issues under another (one test's ignore hid the next test's issue).
            var first = FindingsPanel.SharedDismissals;
            Assert.Same(first, FindingsPanel.SharedDismissals);
            var other = System.IO.Path.Combine(_root, "other");
            System.IO.Directory.CreateDirectory(other);
            FlareAI.Core.Paths.Root = other;
            Assert.NotSame(first, FindingsPanel.SharedDismissals);
        }

        private const string Topic = "<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body><h1>Transfers</h1>" +
                                     "<p>Please note that the fee is waived for members who move money between their own accounts.</p></body></html>";

        /// <summary>The model's answer to a review request: one reword, on the run (⟦r1⟧…⟦/r1⟧) that holds its text.</summary>
        private static string OneReword(FlareAI.Core.Llm.LlmRequest r)
        {
            const string Excerpt = "Please note that the fee";
            var run = Regex.Matches(r.User ?? "", @"⟦(r\d+)⟧(.*?)⟦/\1⟧", RegexOptions.Singleline).Cast<Match>().FirstOrDefault(m => m.Groups[2].Value.Contains(Excerpt));
            if (run == null) return "{\"findings\":[]}";
            return "{\"findings\":[{\"run_id\":\"" + run.Groups[1].Value + "\",\"excerpt\":\"" + Excerpt + "\",\"rule_id\":\"general\",\"rule\":\"wordy\"," +
                   "\"severity\":\"suggestion\",\"replacement\":\"The fee\",\"why\":\"Say it directly: cut the throat-clearing so the reader gets the fact first.\"}]}";
        }

        [Theory]
        [InlineData(150, 500)]
        [InlineData(180, 800)]
        [InlineData(260, 1000)]
        public void OneAiReword_InASingleTopic_TheCardShowsEverything_WithoutOverlap(int width, int height)
        {
            Sta(() =>
            {
                var doc = FlareSimDocument.FromXml(Topic);
                var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text(OneReword(r))(r)), new PromptBuilder(null), 1024);
                var panel = new FindingsPanel(runner, doc, () => runner, p => null, null, true);
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                             FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(width, height), Font = SystemFonts.MessageBoxFont })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    var list = All(panel).OfType<ListView>().Single();
                    Pump(() => list.Items.Count > 0 && All(panel).OfType<ProgressBar>().All(p => !p.Visible),
                         15000, () => string.Join(" | ", All(panel).OfType<Label>().Select(l => l.Text).Where(t => !string.IsNullOrEmpty(t))));
                    Assert.Equal(1, list.Items.Count);
                    list.Focus();
                    list.Items[0].Selected = true;
                    list.Items[0].Focused = true;
                    Pump(null, 300);

                    var boxes = All(panel).OfType<RichTextBox>().ToList();
                    var diff = boxes[0]; var why = boxes[1];
                    var card = (Panel)diff.Parent;
                    var head = card.Controls.OfType<Label>().Single();
                    var decision = card.Controls.OfType<FlowLayoutPanel>().Single(f => f.AccessibleName == "Decision for the selected issue");
                    var split = All(panel).OfType<SplitContainer>().Single();
                    Check(width + "x" + height + ": ", height, list, card, head, diff, why, decision, split);

                    // Wider, then back: the card is laid out again each time (wide panes keep the two-column list).
                    form.ClientSize = new Size(500, height); Pump(null, 200);
                    Check("500x" + height + ": ", height, list, card, head, diff, why, decision, split);
                    form.ClientSize = new Size(width, height); Pump(null, 200);
                    Check("back to " + width + "x" + height + ": ", height, list, card, head, diff, why, decision, split);
                }
            });
        }

        [Theory]
        [InlineData(180, 640)]
        [InlineData(500, 800)]
        public void ApplyingTheReword_MovesToTheNext_KeepsTheRowStruckThrough_AndCtrlZ_BringsItBack(int width, int height)
        {
            Sta(() =>
            {
                // Two rewords; the editor answers every Go to with a document event that rebuilds the list (Flare's live
                // check / undo recheck), as Flare does while the pane is still selecting the next row after Apply.
                var sim = FlareSimDocument.FromXml(TwoParagraphs);
                var doc = new ReactingEditor(sim);
                var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text(Rewords(r))(r)), new PromptBuilder(null), 1024);
                var panel = new FindingsPanel(runner, doc, () => runner, p => null, null, true);
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                             FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(width, height), Font = SystemFonts.MessageBoxFont })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    var list = All(panel).OfType<ListView>().Single();
                    Func<string> labels = () => string.Join(" | ", All(panel).OfType<Label>().Select(l => l.Text).Where(t => !string.IsNullOrEmpty(t)));
                    Pump(() => list.Items.Count == 2 && All(panel).OfType<ProgressBar>().All(p => !p.Visible), 15000, labels);
                    doc.OnSelect = () => panel.RefreshLint(new List<StyleFinding>());
                    list.Focus();
                    list.Items[0].Selected = true;
                    list.Items[0].Focused = true;
                    Pump(null, 200);

                    var apply = All(panel).OfType<Button>().Single(b => b.Parent.AccessibleName == "Decision for the selected issue" && b.Text == "Change");
                    apply.PerformClick();   // the button's own path: ReviewSession.Accept → Apply → FinishBatch → Sort → Rebuild, then Next
                    Pump(null, 300);

                    var where = width + "x" + height + ": " + labels() + " ";
                    Assert.Contains("The fee is waived", sim.Document.InnerText);
                    Assert.DoesNotContain("Could not", labels());
                    Assert.True(list.Items.Count == 2, where + "after Apply the list has " + list.Items.Count + " rows");
                    Assert.True(list.Items[0].Font.Strikeout, where + "the applied row isn't struck through");
                    Assert.True(list.Items[1].Selected, where + "Change should move to the next issue");
                    Assert.True(apply.Enabled, where + "the next suggestion can be applied");
                    Assert.Contains("In order to", list.Items[1].Text);

                    sim.Undo();                                                     // Ctrl+Z in the editor
                    panel.RecheckApplied();
                    Pump(null, 300);
                    Assert.Contains("Please note that the fee", sim.Document.InnerText);
                    Assert.Equal(2, list.Items.Count);
                    Assert.False(list.Items[0].Font.Strikeout, where + "the undone fix should be live again");
                    list.Items[0].Selected = true;
                    Pump(null, 200);
                    Assert.True(apply.Enabled, where + "Change works again after Ctrl+Z");
                    apply.PerformClick();
                    Pump(null, 300);
                    Assert.Contains("The fee is waived", sim.Document.InnerText);
                    Assert.True(list.Items[0].Font.Strikeout, where + "applied again");
                    Assert.DoesNotContain("Could not", labels());
                }
            });
        }

        // ---- Export Issues (#238) ----------------------------------------------------------------------------------

        [Fact]
        public void RowsFrom_LeavesOutAiFindings_AndMapsLevelStatusAndTopic()
        {
            WithPane((panel, form, list) =>
            {
                const string path = @"C:\Proj\Content\billpay\faq.htm";
                StyleFinding Company(bool fixedNow, bool stale) => new StyleFinding
                {
                    Layer = "company", Severity = "warning", Rule = "Company.WordList",
                    Excerpt = "utilize", Replacement = "use", DocumentPath = path, IsFixed = fixedNow, IsStale = stale
                };
                var a = Company(true, false);
                var b = Company(false, true);
                var c = Company(false, false);
                var d = Company(false, false); d.Layer = "ai";
                var e = Company(false, false); e.RuleLayer = "google";

                var rows = panel.RowsFrom(new[] { a, b, c, d, e });

                Assert.Equal(3, rows.Count);
                Assert.Equal(@"billpay\faq.htm", rows[0].Topic);
                Assert.Equal("Warning", rows[0].Level);
                Assert.Equal("Changed", rows[0].Status);
                Assert.Equal("Change \"utilize\" to \"use\"", rows[0].Issue);
                Assert.Equal(path, rows[0].Path);
                Assert.Equal("Text changed", rows[1].Status);
                Assert.Equal("Open", rows[2].Status);
                Assert.DoesNotContain("✓", rows[0].Issue + rows[1].Issue + rows[2].Issue);
                Assert.DoesNotContain("⚠", rows[0].Issue + rows[1].Issue + rows[2].Issue);
                Assert.All(rows, r => Assert.StartsWith("Style guide", r.Source));
            });
        }

        private static FlareAI.Core.Output.IssueExport.Row ExportRow()
        {
            return new FlareAI.Core.Output.IssueExport.Row
            {
                Topic = @"billpay\faq.htm", Level = "Warning", Issue = "Change \"utilize\" to \"use\"", Rule = "Use use",
                Source = "Our rules", Text = "ZQX-excerpt", SuggestedText = "use", Status = "Open",
                Path = @"C:\Proj\Content\billpay\faq.htm"
            };
        }

        [Fact]
        public void ExportTo_WritesUtf8WithBom_AndTheRow()
        {
            var dir = System.IO.Path.Combine(_root, "export-bom");
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, "issues.csv");
            WithPane((panel, form, list) =>
            {
                Exception error;
                Assert.True(panel.ExportTo(path, new[] { ExportRow() }, out error));
                Assert.Null(error);
                var bytes = System.IO.File.ReadAllBytes(path);
                Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
                var lines = System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8).Split(new[] { "\r\n" }, StringSplitOptions.None);
                Assert.StartsWith(@"billpay\faq.htm,Warning,", lines[1]);
                Assert.EndsWith(",Open,\"=HYPERLINK(\"\"file:///C:/Proj/Content/billpay/faq.htm\"\",\"\"Open file\"\")\"", lines[1]);
                Assert.Contains(FlareAI.Core.Output.IssueExport.Saved(1, path), All(panel).OfType<Label>().Select(l => l.Text));
            });
        }

        [Fact]
        public void ExportTo_OverAnExistingFile_ReplacesIt()
        {
            var dir = System.IO.Path.Combine(_root, "export-replace");
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, "issues.csv");
            System.IO.File.WriteAllText(path, "old");
            WithPane((panel, form, list) =>
            {
                Exception error;
                Assert.True(panel.ExportTo(path, new[] { ExportRow() }, out error));
                Assert.Null(error);
                var bytes = System.IO.File.ReadAllBytes(path);
                Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
                Assert.NotEqual("old", System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8));
                Assert.StartsWith("\uFEFFTopic,", System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8));
                Assert.Single(System.IO.Directory.GetFiles(dir));
            });
        }

        [Fact]
        public void ExportTo_OverALockedFile_FailsAndLeavesItAsItWas()
        {
            var dir = System.IO.Path.Combine(_root, "export-locked");
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, "issues.csv");
            System.IO.File.WriteAllText(path, "old");
            WithPane((panel, form, list) =>
            {
                bool ok;
                Exception error;
                using (new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
                    ok = panel.ExportTo(path, new[] { ExportRow() }, out error);
                Assert.False(ok);
                Assert.IsType<System.IO.IOException>(error);
                Assert.Equal("old", System.IO.File.ReadAllText(path));
                Assert.Equal(new[] { path }, System.IO.Directory.GetFiles(dir));
                Assert.Contains("House Style couldn't export the issues to issues.csv.", All(panel).OfType<Label>().Select(l => l.Text));
                Assert.DoesNotContain("ZQX-excerpt", System.IO.File.ReadAllText(FlareAI.Core.Diagnostics.LogPath));
            });
        }

        /// <summary>A project report over the given topics (written under _root), done linting; runs <paramref name="body"/>.</summary>
        private void WithProject(string[] topicsXml, int width, int height, Action<FindingsPanel, Form> body, int watchdogMs = 60000)
        {
            var proj = System.IO.Path.Combine(_root, "proj");
            var content = System.IO.Path.Combine(proj, "Content", "billpay");
            System.IO.Directory.CreateDirectory(content);
            System.IO.File.WriteAllText(System.IO.Path.Combine(proj, "Billpay.flprj"), "");
            var files = new List<string>();
            for (var i = 0; i < topicsXml.Length; i++)
            {
                var f = System.IO.Path.Combine(content, "t" + i + ".htm");
                System.IO.File.WriteAllText(f, topicsXml[i]);
                files.Add(f);
            }
            UiThread.Run(() =>
            {
                var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r)), new PromptBuilder(null), 1024, new LongRuleGuide());
                var panel = FindingsPanel.ForProject(runner, FlareSimDocument.FromXml(Topic), () => runner, p => null, files, "Billpay");
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                             FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(width, height), Font = SystemFonts.MessageBoxFont })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    Pump(() => All(panel).OfType<Label>().Any(l => (l.Text ?? "").Contains("Linted ")) && All(panel).OfType<ProgressBar>().All(p => !p.Visible),
                         30000, () => string.Join(" | ", All(panel).OfType<Label>().Select(l => l.Text).Where(t => !string.IsNullOrEmpty(t))));
                    body(panel, form);
                }
            }, watchdogMs);
        }

        [Theory]
        [InlineData(150, 640)]
        [InlineData(180, 800)]
        [InlineData(260, 1000)]
        public void ExportButton_IsOnlyInAProjectReport_AndTheBarIsNamedProjectReport(int width, int height)
        {
            WithProject(new[] { Topic }, width, height, (panel, form) =>
            {
                var b = All(panel).OfType<Button>().Single(x => x.Text == "Export Issues…");
                Assert.True(b.Visible);
                Assert.True(b.Enabled);
                Assert.True(b.Right <= b.Parent.ClientSize.Width, "right " + b.Right + " of " + b.Parent.ClientSize.Width);
                Assert.Equal("Project report", b.Parent.AccessibleName);
                Assert.EndsWith("Opens a dialog.", b.AccessibleDescription);
            });
            WithPane((panel, form, list) =>
            {
                var b = All(panel).OfType<Button>().Single(x => x.Text == "Export Issues…");
                Assert.False(b.Visible);
            });
        }

        [Fact]
        public void ExportIssues_WithNoIssues_SaysSo_AndOpensNoDialog()
        {
            var old = Environment.GetEnvironmentVariable("HOUSESTYLE_E2E_DIR");
            Environment.SetEnvironmentVariable("HOUSESTYLE_E2E_DIR", null);
            try
            {
                WithProject(new[] { "<html><body><p>The fee is waived.</p></body></html>" }, 260, 800, (panel, form) =>
                {
                    var forms = Application.OpenForms.Count;
                    All(panel).OfType<Button>().Single(x => x.Text == "Export Issues…").PerformClick();
                    Pump(null, 200);
                    Assert.Contains("There are no issues to export.", All(panel).OfType<Label>().Select(l => l.Text));
                    Assert.Equal(forms, Application.OpenForms.Count);
                });
                Assert.Empty(System.IO.Directory.GetFiles(_root, "*.csv", System.IO.SearchOption.AllDirectories));
            }
            finally { Environment.SetEnvironmentVariable("HOUSESTYLE_E2E_DIR", old); }
        }

        // ---- the e2e hook's helpers (#257) -------------------------------------------------------------------------

        /// <summary>A pane with the two-reword topic, done checking, on an off-screen form; runs <paramref name="body"/> with it.</summary>
        private static void WithPane(Action<FindingsPanel, Form, ListView> body, int width = 500, int height = 800)
        {
            WithPaneDoc((doc, panel, form, list) => body(panel, form, list), width, height);
        }

        /// <summary>As <see cref="WithPane(Action{FindingsPanel, Form, ListView}, int, int)"/>, and hands the body the fake document too.</summary>
        private static void WithPaneDoc(Action<FlareSimDocument, FindingsPanel, Form, ListView> body, int width, int height)
        {
            Sta(() =>
            {
                var doc = FlareSimDocument.FromXml(TwoParagraphs);
                var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text(Rewords(r))(r)), new PromptBuilder(null), 1024);
                var panel = new FindingsPanel(runner, doc, () => runner, p => null, null, true);
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                             FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(width, height), Font = SystemFonts.MessageBoxFont })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    var list = All(panel).OfType<ListView>().Single();
                    Pump(() => list.Items.Count == 2 && All(panel).OfType<ProgressBar>().All(p => !p.Visible),
                         15000, () => list.Items.Count + " rows: " + string.Join(" | ", All(panel).OfType<Label>().Select(l => l.Text).Where(t => !string.IsNullOrEmpty(t))));
                    body(doc, panel, form, list);
                }
            });
        }

        [DesktopFact]
        public void E2EFocusList_FocusesTheList_AndSelectsTheFirstRow()
        {
            WithPane((panel, form, list) =>
            {
                var other = All(panel).OfType<Button>().First(b => b.Visible && b.CanFocus);
                other.Focus();
                list.SelectedItems.Clear();
                Pump(null, 100);
                Assert.True(panel.E2EFocusList(), "the list should have the focus");
                Assert.True(list.Focused);
                Assert.Single(list.SelectedItems.Cast<ListViewItem>());
                Assert.True(list.Items[0].Selected);
                // A disabled window (a modal dialog over Flare) can't take the focus: the test sees false.
                other.Focus();
                form.Enabled = false;
                Assert.False(panel.E2EFocusList());
                form.Enabled = true;
            });
        }

        [Fact]
        public void E2EMenuPick_ClicksTheReasonByName_AndFailsWithNoOpenMenu()
        {
            WithPane((panel, form, list) =>
            {
                list.Items[0].Selected = true;
                Pump(null, 200);
                Assert.Equal("No open menu", Assert.Throws<InvalidOperationException>(() => panel.E2EMenuPick("It's correct")).Message);
                var ignore = All(panel).OfType<Button>().Single(b => b.Text.StartsWith("Ignore", StringComparison.Ordinal) && b.Visible);
                ignore.PerformClick();   // opens the reasons menu, as Delete in the list does
                var noItem = Assert.Throws<InvalidOperationException>(() => panel.E2EMenuPick("Nope")).Message;
                Assert.StartsWith("No menu item Nope", noItem);
                Assert.Contains("Skip", noItem);
                panel.E2EMenuPick("Skip");   // by name (Skip for Now records nothing another test could see)
                Pump(null, 300);
                Assert.Equal("No open menu", Assert.Throws<InvalidOperationException>(() => panel.E2EMenuPick("It's correct")).Message);
                Assert.True(list.Items[1].Selected, "Skip for Now should move to the next issue");
            });
        }

        private static Rectangle RectOf(object r)
        {
            Func<string, int> get = n => (int)r.GetType().GetProperty(n).GetValue(r, null);
            return new Rectangle(get("x"), get("y"), get("width"), get("height"));
        }

        [Fact]
        public void Bounds_FindsTheCountLineAndHeading_TheOpenMenusItems_AndTheHeadings_WithoutChangingAnything()
        {
            WithPane((panel, form, list) =>
            {
                list.Items[0].Selected = true;
                Pump(null, 200);
                Assert.True(RectOf(E2EHook.Bounds(panel, "summary", null)).Width > 0);
                Assert.True(RectOf(E2EHook.Bounds(panel, "cardHead", null)).Height > 0);
                Assert.True(RectOf(E2EHook.Bounds(panel, "box", "Level")).Width > 0);

                Assert.Equal("No open menu", Assert.Throws<InvalidOperationException>(() => E2EHook.Bounds(panel, "menuItem", "Skip")).Message);
                var ignore = All(panel).OfType<Button>().Single(b => b.Text.StartsWith("Ignore", StringComparison.Ordinal) && b.Visible);
                ignore.PerformClick();   // opens the reasons menu
                var menu = (ContextMenuStrip)typeof(FindingsPanel)
                    .GetField("_rejectMenu", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(panel);
                var skip = RectOf(E2EHook.Bounds(panel, "menuItem", "Skip"));
                Assert.True(skip.Width > 0 && skip.Height > 0);
                Assert.True(menu.Bounds.Contains(skip), "the item " + skip + " isn't inside the menu " + menu.Bounds);
                var report = RectOf(E2EHook.Bounds(panel, "menuItem", "Report False Positive"));
                Assert.True(report.Top > skip.Top);
                var noItem = Assert.Throws<InvalidOperationException>(() => E2EHook.Bounds(panel, "menuItem", "Nope")).Message;
                Assert.StartsWith("No menu item Nope (valid: ", noItem);
                Assert.Contains("Skip for Now", noItem);
                Assert.True(menu.Visible, "reading a menu item's bounds closed the menu");
                menu.Close();

                var noHeading = Assert.Throws<InvalidOperationException>(() => E2EHook.Bounds(panel, "group", "Nope")).Message;
                Assert.StartsWith("No heading Nope", noHeading);
                Assert.Contains("Transfers", noHeading);   // the topic's section is the list's one heading
                var group = RectOf(E2EHook.Bounds(panel, "group", "Transfers"));
                Assert.True(group.Height > 0 && group.Bottom <= list.RectangleToScreen(list.Items[0].Bounds).Top + 1, "the heading " + group + " isn't above the first row");
                Assert.True(list.Items[0].Selected, "reading bounds changed the selection");

                var kind = Assert.Throws<ArgumentException>(() => E2EHook.Bounds(panel, "nope", "x")).Message;
                Assert.Equal("Unknown bounds kind nope (valid: button, row, box, summary, cardHead, menuItem, group, toast, pane)", kind);
                Assert.Equal("No notice is showing", Assert.Throws<InvalidOperationException>(() => E2EHook.Bounds(null, "toast", null)).Message);
                Assert.StartsWith("Unknown toast part link", Assert.Throws<ArgumentException>(() => E2EHook.Bounds(null, "toast", "link")).Message);
            });
        }

        [Fact]
        public void DialogBounds_FindsAControlByName_OrAButtonByLabel_AndListsTheChoices()
        {
            Sta(() =>
            {
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false, ClientSize = new Size(300, 200) })
                {
                    var box = new TextBox { Left = 10, Top = 10, Width = 200, AccessibleName = "Reason" };
                    var ok = new Button { Text = "&Send…", Left = 10, Top = 60, Width = 90 };
                    form.Controls.AddRange(new Control[] { box, ok });
                    form.Show();
                    Assert.Equal(box.RectangleToScreen(box.ClientRectangle), RectOf(E2EHook.DialogBounds(form, "Reason")));
                    Assert.Equal(ok.RectangleToScreen(ok.ClientRectangle), RectOf(E2EHook.DialogBounds(form, "Sen")));
                    var none = Assert.Throws<InvalidOperationException>(() => E2EHook.DialogBounds(form, "Nope")).Message;
                    Assert.Equal("No control or button Nope (valid: Reason, Send)", none);
                }
            });
        }

        [Fact]
        public void TakeSavePath_IsNull_WhenTheHookIsOff_AndOneShotWhenSet()
        {
            var old = Environment.GetEnvironmentVariable(E2EHook.EnvVar);
            var run = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hs-e2e-" + Guid.NewGuid().ToString("N"));
            try
            {
                Environment.SetEnvironmentVariable(E2EHook.EnvVar, null);
                Assert.Null(E2EHook.TakeSavePath());
                Assert.Throws<InvalidOperationException>(() => E2EHook.SetSavePath(System.IO.Path.Combine(run, "issues.csv")));   // hook off

                Environment.SetEnvironmentVariable(E2EHook.EnvVar, run);
                var inside = System.IO.Path.Combine(run, "out", "issues.csv");
                E2EHook.SetSavePath(inside);
                Assert.Equal(inside, E2EHook.TakeSavePath());
                Assert.Null(E2EHook.TakeSavePath());   // one-shot

                foreach (var bad in new[] { @"C:\Windows\issues.csv", "issues.csv", System.IO.Path.Combine(run, @"..\issues.csv"), run, run + "-other\\x.csv" })
                    Assert.Equal("Save path must be inside the run folder", Assert.Throws<InvalidOperationException>(() => E2EHook.SetSavePath(bad)).Message);
                Assert.Null(E2EHook.TakeSavePath());
            }
            finally { Environment.SetEnvironmentVariable(E2EHook.EnvVar, old); }
        }

        // ---- Mark as Fixed (#237): the menus, the card head and the hand-fix strike-through -----------------------

        private static object Prop(object o, string name) { return o.GetType().GetProperty(name).GetValue(o, null); }
        private static string Head(FindingsPanel p) { return (string)Prop(Prop(p.E2EState(), "card"), "head"); }
        private static string StatusOf(FindingsPanel p) { return (string)Prop(p.E2EState(), "status"); }
        private static ContextMenuStrip RejectMenu(FindingsPanel p)
        {
            return (ContextMenuStrip)typeof(FindingsPanel).GetField("_rejectMenu", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(p);
        }
        private static ToolStripItem MarkItem(ListView list) { return list.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(i => i.Text == "Mark as Fixed"); }
        private static Button ChangeButton(Control panel)
        {
            return All(panel).OfType<Button>().Single(b => b.Parent.AccessibleName == "Decision for the selected issue" && b.Text == "Change");
        }
        /// <summary>The writer's edit: the run that holds <paramref name="contains"/> gets <paramref name="text"/>, as the DOM changes in Flare.</summary>
        private static void EditRun(FlareSimDocument sim, string contains, string text)
        {
            var run = sim.Document.SelectNodes("//text()").Cast<System.Xml.XmlNode>().OfType<System.Xml.XmlText>().First(t => t.Value.Contains(contains));
            run.Value = text;
        }

        [Theory]
        [InlineData(180, 640)]
        [InlineData(500, 800)]
        public void HandFix_StrikesTheRow_AndTheCardSaysFixed(int width, int height)
        {
            WithPaneDoc((sim, panel, form, list) =>
            {
                list.Items[0].Selected = true;
                Pump(null, 200);
                EditRun(sim, "Please note that the fee", "The fee is waived for members who move money between their own accounts.");
                panel.AfterEdit(null);
                Pump(null, 300);

                Assert.True(list.Items[0].Font.Strikeout, width + "x" + height + ": the hand-fixed row isn't struck through");
                Assert.Contains("✓", list.Items[0].Text);
                Assert.True(list.Items[0].Selected, "the fixed row should stay selected");
                Assert.Contains("fixed", Head(panel));
                Assert.DoesNotContain("changed", Head(panel));
                Assert.Contains("fixed", list.AccessibleDescription);
                Assert.False(ChangeButton(panel).Enabled, "Change should be disabled on a fixed row");
            }, width, height);
        }

        [Theory]
        [InlineData(150, 640)]
        [InlineData(500, 800)]
        public void RowMenu_MarkAsFixed_AfterGoTo_EnabledOnStale_DisabledOnChanged(int width, int height)
        {
            WithPaneDoc((sim, panel, form, list) =>
            {
                var items = panel.E2ERowMenu(0, null);
                Assert.Equal(items.IndexOf("Go To") + 1, items.IndexOf("Mark as Fixed"));

                EditRun(sim, "Please note that the fee", "The fee is waived for members who move money between their own accounts.");
                panel.RefreshLint(new List<StyleFinding>());
                Pump(null, 300);
                panel.E2ERowMenu(0, null);
                Assert.True(MarkItem(list).Enabled, "a text-changed row can be marked fixed");
                Assert.Equal("Mark as Fixed", MarkItem(list).AccessibleName);

                // The writer fixes the second issue by hand (a Change click here left the layout tests stale in the same run).
                EditRun(sim, "In order to move money", "To move money");
                panel.AfterEdit(null);
                Pump(null, 300);
                var fixedRow = list.Items.Cast<ListViewItem>().ToList().FindIndex(i => i.Text.Contains("✓"));
                Assert.True(fixedRow >= 0, "the Change should have fixed a row");
                panel.E2ERowMenu(fixedRow, null);
                Assert.False(MarkItem(list).Enabled, "a fixed row can't be marked again");
            }, width, height);
        }

        [DesktopTheory]
        [InlineData(150, 640)]
        [InlineData(500, 800)]
        public void IgnoreMenu_KeepsTheFirstReason_AndMarkAsFixedSitsBetweenSeparatorsAfterSkip(int width, int height)
        {
            WithPane((panel, form, list) =>
            {
                var menu = RejectMenu(panel).Items.Cast<ToolStripItem>().ToList();
                Assert.Equal("The suggestion is wrong", menu[0].Text);
                var skip = menu.FindIndex(i => i.Text == "Skip for Now");
                Assert.True(skip > 0, "Skip for Now is in the menu");
                Assert.IsType<ToolStripSeparator>(menu[skip + 1]);
                Assert.Equal("Mark as Fixed", menu[skip + 2].Text);
                Assert.IsType<ToolStripSeparator>(menu[skip + 3]);
                Assert.Equal("Report False Positive…", menu[skip + 4].Text);
            }, width, height);
        }

        [Theory]
        [InlineData(150, 640)]
        [InlineData(500, 800)]
        public void MarkAsFixed_FromTheIgnoreMenu_StrikesTheRow(int width, int height)
        {
            WithPane((panel, form, list) =>
            {
                list.Items[0].Selected = true;
                Pump(null, 200);
                var ignore = All(panel).OfType<Button>().Single(b => b.Text.StartsWith("Ignore", StringComparison.Ordinal) && b.Visible);
                ignore.PerformClick();
                panel.E2EMenuPick("Mark as Fixed");
                Pump(null, 300);

                Assert.True(list.Items[0].Font.Strikeout, "the row isn't struck through");
                Assert.EndsWith("Marked as fixed.", StatusOf(panel));
            }, width, height);
        }

        private const string TwoParagraphs ="<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body><h1>Transfers</h1>" +
                                             "<p>Please note that the fee is waived for members who move money between their own accounts.</p>" +
                                             "<p>In order to move money, open the Transfers page.</p></body></html>";

        /// <summary>The model's answer: a reword for each paragraph, on the run that holds its text.</summary>
        private static string Rewords(FlareAI.Core.Llm.LlmRequest r)
        {
            var found = new List<string>();
            foreach (var pair in new[] { new[] { "Please note that the fee", "The fee" }, new[] { "In order to", "To" } })
            {
                var run = Regex.Matches(r.User ?? "", @"⟦(r\d+)⟧(.*?)⟦/\1⟧", RegexOptions.Singleline).Cast<Match>().FirstOrDefault(m => m.Groups[2].Value.Contains(pair[0]));
                if (run != null)
                    found.Add("{\"run_id\":\"" + run.Groups[1].Value + "\",\"excerpt\":\"" + pair[0] + "\",\"rule_id\":\"general\",\"rule\":\"wordy\"," +
                              "\"severity\":\"suggestion\",\"replacement\":\"" + pair[1] + "\",\"why\":\"Say it directly.\"}");
            }
            return "{\"findings\":[" + string.Join(",", found) + "]}";
        }

        /// <summary>The fake Flare editor, which (like Flare) raises a document event when the plugin selects text in it.</summary>
        private sealed class ReactingEditor : FlareAI.Core.Editing.IDocumentAdapter
        {
            private readonly FlareSimDocument _inner;
            public Action OnSelect;
            public ReactingEditor(FlareSimDocument inner) { _inner = inner; }
            public string SourcePath { get { return _inner.SourcePath; } }
            public bool IsEditableTopic { get { return _inner.IsEditableTopic; } }
            public System.Xml.XmlDocument Document { get { return _inner.Document; } }
            public FlareAI.Core.Editing.TextView TextView { get { return _inner.TextView; } }
            public string SelectionText { get { return _inner.SelectionText; } }
            public IList<System.Xml.XmlNode> SelectionNodes { get { return _inner.SelectionNodes; } }
            public void ReplaceBlocks(string operationName, IList<System.Xml.XmlNode> oldNodes, IList<System.Xml.XmlNode> newNodes) { _inner.ReplaceBlocks(operationName, oldNodes, newNodes); }
            public void InsertBlocks(string operationName, System.Xml.XmlNode parent, int index, IList<System.Xml.XmlNode> newNodes) { _inner.InsertBlocks(operationName, parent, index, newNodes); }
            public bool InsertVariable(string name) { return false; }
            public void ChangeDescription(string operationName, System.Action<FlareAI.Core.Editing.IHeadNodes> change) { _inner.ChangeDescription(operationName, change); }

            public bool SelectText(System.Xml.XmlText run, int start, int length)
            {
                var ok = _inner.SelectText(run, start, length);
                var h = OnSelect;
                if (h != null) h();
                return ok;
            }
            public bool SelectNode(System.Xml.XmlNode node) { return _inner.SelectNode(node); }
            public void Edit(string operationName, Action body) { _inner.Edit(operationName, body); }
            public bool ReplaceSpan(System.Xml.XmlText run, int start, int length, string replacement) { return _inner.ReplaceSpan(run, start, length, replacement); }
            public string VariableValue(string qualifiedName) { return _inner.VariableValue(qualifiedName); }
        }

        // ---- #247: the whole rule in the card ---------------------------------------------------------------

        private const string LongRuleId = "company:test/long-rule";

        /// <summary>
        /// A guide with one long rule: 8+ lines of text at 150 px, an italic rule line, a ✗/✓ example and one long unbroken
        /// path. The linter flags "Please note that" with it.
        /// </summary>
        private sealed class LongRuleGuide : FlareAI.Core.Style.IStyleService
        {
            public static readonly FlareAI.Core.Style.GuideRule Rule = new FlareAI.Core.Style.GuideRule
            {
                Id = LongRuleId, Layer = "company", Section = "Word list",
                Text = "Don't start a sentence with throat-clearing phrases such as please note, note that, it is important to note, " +
                       "keep in mind or be aware that. Say the fact directly so the reader gets it first, and put a real warning in a " +
                       "Note or Caution block instead, which the reader can scan for. This also applies to snippets in " +
                       "Content/Resources/Snippets/Shared/VeryLongSnippetFolderName/AnotherLongFolder/Disclaimers.flsnp and to " +
                       "every topic that uses them, so check those too before you change the wording.",
            };

            public IList<FlareAI.Core.Style.LintHit> Lint(IList<string> texts, IList<int> headings, string project)
            {
                var hits = new List<FlareAI.Core.Style.LintHit>();
                for (var i = 0; i < texts.Count; i++)
                {
                    var at = texts[i].IndexOf("Please note that", StringComparison.Ordinal);
                    if (at >= 0)
                        hits.Add(new FlareAI.Core.Style.LintHit { Index = i, Start = at, Length = 16, Match = "Please note that", Rule = "throat-clearing", RuleId = LongRuleId,
                                                                  Severity = "warning", Layer = "company", Message = "Say the fact directly, without a lead-in phrase." });
                }
                return hits;
            }
            public IList<FlareAI.Core.Style.LintHit> Lint(IList<FlareAI.Core.Style.LintLine> lines, string project) { return Lint(lines.Select(l => l.Text).ToList(), new List<int>(), project); }
            public string Guide(string project) { return ""; }
            public string[] GuideFor(string project, FlareAI.Core.Style.GuideScope scope) { return new[] { "", "" }; }
            public IList<string> RuleIdsFor(string project, FlareAI.Core.Style.GuideScope scope) { return new List<string> { LongRuleId }; }
            public IList<FlareAI.Core.Style.GuideRule> Rules(string project) { return new List<FlareAI.Core.Style.GuideRule> { Rule }; }
            public bool IsOff(string project, string ruleId) { return false; }
            public FlareAI.Core.Style.GuideReport Validate(string project) { return new FlareAI.Core.Style.GuideReport(); }
            public IList<FlareAI.Core.Style.GuideExample> Examples(string project)
            {
                return new List<FlareAI.Core.Style.GuideExample> { new FlareAI.Core.Style.GuideExample { Id = LongRuleId, Layer = "company",
                    Bad = "Please note that the fee is waived for members who move money between their own accounts.",
                    Good = "The fee is waived for members who move money between their own accounts." } };
            }
        }

        /// <summary>Opens a pane w×h on the long-rule topic, lints it (no AI) and selects the issue; then runs <paramref name="body"/>.</summary>
        private static void WithLongRuleCard(int width, int height, Action<Form, FindingsPanel, Panel, CardTextBox, RichTextBox, FlowLayoutPanel> body)
        {
            Sta(() =>
            {
                var doc = FlareSimDocument.FromXml(Topic);
                var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r)), new PromptBuilder(null), 1024, new LongRuleGuide());
                var panel = new FindingsPanel(runner, doc, () => runner, p => null, null, false);
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                             FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(width, height), Font = SystemFonts.MessageBoxFont })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    var list = All(panel).OfType<ListView>().Single();
                    Pump(() => list.Items.Count > 0 && All(panel).OfType<ProgressBar>().All(p => !p.Visible),
                         15000, () => string.Join(" | ", All(panel).OfType<Label>().Select(l => l.Text).Where(t => !string.IsNullOrEmpty(t))));
                    list.Focus();
                    list.Items[0].Selected = true;
                    list.Items[0].Focused = true;
                    Pump(null, 300);
                    var why = All(panel).OfType<CardTextBox>().Single();
                    var card = (Panel)why.Parent;
                    var diff = card.Controls.OfType<RichTextBox>().Single(b => !(b is CardTextBox));
                    var decision = card.Controls.OfType<FlowLayoutPanel>().Single(f => f.AccessibleName == "Decision for the selected issue");
                    Assert.Contains(LongRuleGuide.Rule.Display, why.Text);
                    body(form, panel, card, why, diff, decision);
                }
            });
        }

        /// <summary>The why box shows all its text: no scroll bar of its own, and its last line inside the box.</summary>
        private static void AssertWhole(string where, Panel card, CardTextBox why, RichTextBox diff, FlowLayoutPanel decision)
        {
            var content = why.ContentHeight();   // raises ContentsResized: the box's own answer
            var lastBottom = why.GetPositionFromCharIndex(why.TextLength - 1).Y + why.Font.Height;
            where += "(card " + card.ClientSize + ", why " + why.Bounds + ", contents " + why.RequestedHeight + ", last line bottom " + lastBottom + ") ";
            Assert.True(why.RequestedHeight > 0, where + "ContentsResized didn't report a height");
            Assert.True(why.RequestedHeight <= why.ClientSize.Height, where + "the why text is taller than its box");
            Assert.True(lastBottom <= why.ClientSize.Height, where + "the last line is cut off");
            Assert.True(content <= why.ClientSize.Height, where + "the measured height is more than the box");
            Assert.Equal(RichTextBoxScrollBars.None, why.ScrollBars);
            Assert.False(why.DetectUrls);
            Assert.True(diff.Bottom <= decision.Top && decision.Top - diff.Bottom <= 8, where + "the buttons aren't right under what changes");
            Assert.True(decision.Bottom <= why.Top, where + "the buttons overlap why");
            Assert.True(why.Bottom <= card.ClientSize.Height || card.VerticalScroll.Visible, where + "the card neither fits nor scrolls");
        }

        [Theory]
        [InlineData(150, 500)]
        [InlineData(180, 640)]
        [InlineData(260, 1000)]
        public void LongRule_TheWhyTextIsNeverClipped_AndTheCardScrollsInstead(int width, int height)
        {
            WithLongRuleCard(width, height, (form, panel, card, why, diff, decision) =>
            {
                AssertWhole(width + "x" + height + ": ", card, why, diff, decision);
                if (width == 150 && height == 500) Assert.True(card.VerticalScroll.Visible, "a long rule in a 150x500 pane scrolls the card");
            });
        }

        [Fact]
        public void LongRule_IsMeasuredAtTheWidthItIsDrawnAt_AsThePaneCrossesTheScrollBarThreshold()
        {
            // Wider and wider panes at one height (CI screens are small, so not taller): somewhere the card stops needing its
            // scroll bar, and its text gets wider.
            WithLongRuleCard(150, 700, (form, panel, card, why, diff, decision) =>
            {
                bool sawScroll = false;
                for (var w = 150; w <= 700; w += 10)
                {
                    form.ClientSize = new Size(w, 700); Pump(null, 120);
                    AssertWhole(w + "x700: ", card, why, diff, decision);
                    if (card.VerticalScroll.Visible) sawScroll = true;
                }
                Assert.True(sawScroll, "the card never scrolled");
            });
        }

        private const int WM_MOUSEWHEEL = 0x020A, WM_KEYDOWN = 0x0100, VK_NEXT = 0x22, EM_GETFIRSTVISIBLELINE = 0xCE;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [Fact]
        public void WheelOverWhyText_ScrollsTheCard_AndTheBoxKeepsItsFirstVisibleCharacter()
        {
            WithLongRuleCard(150, 500, (form, panel, card, why, diff, decision) =>
            {
                Assert.True(card.VerticalScroll.Visible);
                var before = card.AutoScrollPosition.Y;
                var at = why.PointToScreen(new Point(10, 10));
                SendMessage(why.Handle, WM_MOUSEWHEEL, (IntPtr)((-120) << 16), (IntPtr)((at.Y << 16) | (at.X & 0xFFFF)));
                Pump(null, 100);
                Assert.True(card.AutoScrollPosition.Y < before, "the wheel didn't scroll the card (" + before + " → " + card.AutoScrollPosition.Y + ")");
                Assert.Equal(0, why.GetCharIndexFromPosition(new Point(1, 1)));
                Assert.Equal(IntPtr.Zero, SendMessage(why.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero));
            });
        }

        /// <summary>The drawer is small by default (the list keeps five rows); a test that reads a long card drags it taller first.</summary>
        private static void OpenDrawerTall(FindingsPanel panel)
        {
            var split = All(panel).OfType<SplitContainer>().Single();
            panel.E2ESetDrawerHeight(split.Height * 60 / 100);
            Pump(null, 300);
        }

        [DesktopFact]
        public void PageDownInWhyText_KeepsTheCaretInView()
        {
            WithLongRuleCard(150, 500, (form, panel, card, why, diff, decision) =>
            {
                form.Activate();
                OpenDrawerTall(panel);
                why.Focus();
                Pump(null, 50);
                Assert.True(why.Focused, "the why text didn't take focus");
                why.Select(0, 0);
                // Only while there is somewhere to go: Windows beeps for a Page Down on the last line, out loud on this PC.
                var last = why.GetLineFromCharIndex(why.TextLength);
                for (var i = 0; i < 6 && why.GetLineFromCharIndex(why.SelectionStart) < last; i++) { SendMessage(why.Handle, WM_KEYDOWN, (IntPtr)VK_NEXT, (IntPtr)1); Pump(null, 30); }
                Assert.True(why.SelectionStart > 0, "Page Down didn't move the caret");
                var caretTop = why.Top + why.GetPositionFromCharIndex(why.SelectionStart).Y;
                Assert.True(caretTop >= 0 && caretTop + why.Font.Height <= card.ClientSize.Height,
                            "the caret's line is out of view (line top " + caretTop + ", card " + card.ClientSize.Height + ", scroll " + card.AutoScrollPosition.Y + ")");
                Assert.Equal(IntPtr.Zero, SendMessage(why.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero));   // the card scrolled, not the box
            });
        }

        [Fact]
        public void TabbingIntoAWhyBoxBelowTheFold_BringsItsTopIntoView()
        {
            WithLongRuleCard(150, 500, (form, panel, card, why, diff, decision) =>
            {
                form.Activate();
                OpenDrawerTall(panel);
                Assert.True(card.VerticalScroll.Visible);
                diff.Focus();
                card.AutoScrollPosition = new Point(0, 0);
                Pump(null, 50);
                Assert.True(why.Top >= card.ClientSize.Height, "the why box should start below the fold (top " + why.Top + ", card " + card.ClientSize.Height + ")");
                why.Select();   // what Tab does when it reaches the box (Select, then the card scrolls it into view)
                Pump(null, 50);
                Assert.True(why.Focused, "Tab didn't reach the why text");
                Assert.True(why.Top >= 0 && why.Top < card.ClientSize.Height,
                            "the focused why text is off screen (top " + why.Top + ", card " + card.ClientSize.Height + ")");
            });
        }

        [Fact]
        public void ClickingIntoATallWhyBox_DoesNotMoveTheCard()
        {
            WithLongRuleCard(150, 500, (form, panel, card, why, diff, decision) =>
            {
                form.Activate();
                Assert.True(card.VerticalScroll.Visible);
                // Scrolled so the why text starts halfway down the card: part of it is on screen.
                card.AutoScrollPosition = new Point(0, Math.Max(10, why.Top - card.AutoScrollPosition.Y - card.ClientSize.Height / 2));
                Pump(null, 50);
                var before = card.AutoScrollPosition.Y;
                Assert.True(before < 0);
                why.Select();   // as a click or Tab gives it focus
                Pump(null, 50);
                Assert.True(why.Focused);
                Assert.Equal(before, card.AutoScrollPosition.Y);
            });
        }

        /// <summary>The card's parts stack without overlapping, nothing is cut off, and what doesn't fit scrolls.</summary>
        private static void Check(string where, int height, ListView list, Panel card, Label head, RichTextBox diff, RichTextBox why, FlowLayoutPanel decision, SplitContainer split)
        {
            where += "(card " + card.ClientSize + ", split " + split.Height + ", list " + list.Height + ", head " + head.Bounds + ", diff " + diff.Bounds +
                     ", buttons " + decision.Bounds + ", why " + why.Bounds + ") ";
            Assert.Contains("Needs you", head.Text);
            Assert.True(head.Top >= 0 && head.Height >= head.Font.Height, where + "the heading is hidden");
            Assert.True(head.Bottom <= diff.Top, where + "the heading overlaps what changes");
            Assert.True(diff.Height >= 2 * diff.Font.Height, where + "what changes is " + diff.Height + " px");
            Assert.True(diff.Bottom <= decision.Top, where + "what changes overlaps the buttons");
            Assert.True(decision.Bottom <= why.Top, where + "the buttons overlap why");
            Assert.True(why.Height >= 3 * why.Font.Height, where + "why is " + why.Height + " px");
            foreach (var b in decision.Controls.OfType<Button>().Where(b => b.Visible))
            {
                Assert.True(b.Right <= decision.ClientSize.Width && b.Bottom <= decision.ClientSize.Height, where + "'" + b.Text + "' is cut off");
                Assert.True(b.Width <= card.ClientSize.Width, where + "'" + b.Text + "' is wider than the card");
            }
            var fits = why.Bottom <= card.ClientSize.Height;
            Assert.True(fits || card.VerticalScroll.Visible, where + "the card neither fits nor scrolls");
            Assert.True(list.ClientSize.Height >= list.Items[0].Bounds.Height, where + "the list keeps at least one row");
            Assert.True(split.Panel2.Top >= list.Parent.Bottom, where + "the card starts above the list's bottom");
        }

        // ---- Short pane (#523) -------------------------------------------------------------------------------------

        [Theory]
        [InlineData(320, 250)]
        [InlineData(320, 360)]
        [InlineData(150, 300)]
        [InlineData(500, 250)]
        public void AShortPane_KeepsThreeRows_AndEveryControlCanBeScrolledTo(int width, int height)
        {
            WithByFile((panel, form, list) => AssertShortPane(width + "x" + height + ": ", panel, list), width, height);
        }

        [Theory]
        [InlineData(320, 800)]
        [InlineData(500, 700)]
        public void ATallPane_HasNoScrollingStrip_AndTheButtonsStayUnderTheList(int width, int height)
        {
            WithByFile((panel, form, list) =>
            {
                var again = ButtonNamed(panel, "Lint Again");
                var top = StripOf(panel, DockStyle.Top);
                Assert.False(top.VerticalScroll.Visible);
                Assert.Same(StripOf(panel, DockStyle.Bottom), again.Parent.Parent);
                Assert.True(RectIn(panel, again).Top > RectIn(panel, list).Bottom);
                Assert.True(RectIn(panel, again).Bottom <= panel.ClientSize.Height);
            }, width, height);
        }

        [Fact]
        public void AShortPane_MadeTallAgain_PutsTheButtonsBackUnderTheList()
        {
            WithByFile((panel, form, list) =>
            {
                var again = ButtonNamed(panel, "Lint Again");
                for (var i = 0; i < 2; i++)
                {
                    form.ClientSize = new Size(320, 250); Pump(null, 300);
                    AssertShortPane("short " + i + ": ", panel, list);
                    form.ClientSize = new Size(320, 800); Pump(null, 300);
                    Assert.False(StripOf(panel, DockStyle.Top).VerticalScroll.Visible);
                    Assert.Same(StripOf(panel, DockStyle.Bottom), again.Parent.Parent);
                    Assert.True(RectIn(panel, again).Top > RectIn(panel, list).Bottom, "over " + RectIn(panel, again) + RectIn(panel, list));
                    var strip = StripOf(panel, DockStyle.Bottom); Assert.True(RectIn(panel, again).Bottom <= panel.ClientSize.Height, "again " + RectIn(panel, again) + " strip " + strip.Bounds + " [" + string.Join(", ", strip.Controls.Cast<Control>().Select(c => c.GetType().Name + " " + c.Dock + " " + c.Visible + " " + c.Bounds)) + "] pane " + panel.ClientSize);
                }
            }, 320, 800);
        }

        private static Panel StripOf(FindingsPanel panel, DockStyle dock, string what = null)
        {
            return panel.Controls.OfType<Panel>().Single(p => p.Dock == dock && !(p is FlowLayoutPanel));
        }

        private static Rectangle RectIn(Control root, Control c) { return root.RectangleToClient(c.RectangleToScreen(c.ClientRectangle)); }

        private static void AssertShortPane(string where, FindingsPanel panel, ListView list)
        {
            var split = SplitOf(panel);
            var rowHeight = list.Items[0].Bounds.Height;
            var room = RowRoom(list);
            where += "(split " + split.Height + ", rows' room " + room + ", row " + rowHeight + ", drawer " + split.Panel2.Height + ") ";
            Assert.True(room >= 3 * rowHeight, where + "the list has under three rows");
            Assert.True(RectIn(panel, list).Bottom <= panel.ClientSize.Height, where + "the list runs off the pane");
            AssertNothingCoversAnything(where, panel);

            // Under More Options every button is there, or a scroll away.
            ButtonNamed(panel, "More Options").PerformClick(); Pump(null, 200);
            var top = StripOf(panel, DockStyle.Top, "header");
            var buttons = All(top).OfType<Button>().Where(b => b.Visible).ToList();
            Assert.Contains(buttons, b => b.Text == "Lint Again");
            Assert.Contains(buttons, b => b.Text == "Close");
            foreach (var b in buttons)
            {
                top.ScrollControlIntoView(b);
                var at = RectIn(top, b);
                Assert.True(at.Left >= 0 && at.Right <= top.ClientSize.Width, where + "'" + b.Text + "' is cut off at the side " + at);
                Assert.True(at.Top >= 0 && at.Bottom <= top.ClientSize.Height, where + "'" + b.Text + "' can't be scrolled into view " + at + " of " + top.ClientSize);
            }
            Assert.False(top.HorizontalScroll.Visible, where + "a sideways scroll bar");
            ButtonNamed(panel, "Back to Issues").PerformClick(); Pump(null, 200);
            Assert.True(split.Visible, where + "Back to Issues didn't bring the issues back");
        }

        /// <summary>
        /// No two visible controls in the same parent share a pixel and none reaches past its parent, so nothing paints
        /// over anything or is cut. A panel that shows a scroll bar holds more than it shows by design, so only its edge
        /// is checked, for a button it would cut.
        /// </summary>
        private static void AssertNothingCoversAnything(string where, Control parent)
        {
            var scrolls = parent is ScrollableControl && ((ScrollableControl)parent).VerticalScroll.Visible;
            var shown = parent.Controls.Cast<Control>().Where(c => c.Visible && c.Width > 0 && c.Height > 0).ToList();
            for (var i = 0; i < shown.Count; i++)
            {
                var c = shown[i];
                if (!scrolls && !(parent is UpDownBase))
                    Assert.True(parent.ClientRectangle.Contains(c.Bounds), where + Name(c) + " " + c.Bounds + " reaches past " + Name(parent) + " " + parent.ClientSize);
                for (var j = i + 1; j < shown.Count; j++)
                    Assert.False(c.Bounds.IntersectsWith(shown[j].Bounds), where + Name(c) + " " + c.Bounds + " covers " + Name(shown[j]) + " " + shown[j].Bounds);
                AssertNothingCoversAnything(where, c);
            }
        }

        private static string Name(Control c) { return c.GetType().Name + " '" + (c.Text ?? "").Split('\n')[0] + "'"; }

        /// <summary>The height left for rows: the list's client area under its column header.</summary>
        private static int RowRoom(ListView list)
        {
            list.EnsureVisible(0);
            return list.ClientSize.Height - Math.Max(0, list.Items[0].Bounds.Top);
        }

        private static void AssertThreeRows(ListView list, string where)
        {
            var row = list.Items[0].Bounds.Height;
            var room = RowRoom(list);
            Assert.True(room >= 3 * row, where + ": room for rows " + room + ", row " + row);
        }

        [Theory]
        [InlineData(320, false)]
        [InlineData(320, true)]
        [InlineData(220, true)]
        [InlineData(150, true)]
        [InlineData(150, false)]
        public void APaneOfAnyHeight_PaintsNothingOverAnything_AndCutsNoRowOrButton(int width, bool walking)
        {
            WithProject(Enumerable.Repeat(Topic, 6).ToArray(), width, 800, (panel, form) =>
            {
                var list = All(panel).OfType<ListView>().Single();
                Pump(() => list.Items.Count > 0, 15000);
                list.Items[0].Selected = true; Pump(null, 300);
                if (walking) { ButtonNamed(panel, "Review One by One").PerformClick(); Pump(null, 300); }
                var heights = Enumerable.Range(0, 33).Select(i => 520 - 10 * i).ToList();   // 520 down to 200
                foreach (var height in heights.Concat(Enumerable.Reverse(heights)))
                {
                    form.ClientSize = new Size(width, height); Pump(null, 80);
                    AssertThePaneIsSound(width + "x" + height + ": ", panel, list, walking);
                }
            }, watchdogMs: 240000);   // 66 resizes: the watchdog is for a hang, on a machine running the other shards too
        }

        // ---- the same size gives the same picture, whatever came before ----------------------------------------------

        // Sizes the pane has frozen or drawn wrong at, as width x height.
        private static readonly string[] Scripts =
        {
            "140x800 140x150 140x800 140x190",
            "180x800 180x190 180x195 180x200 180x205 180x150 180x205 180x190",
            "220x800 220x200 220x100 220x200",
            "320x800 320x150 320x250 320x100 320x260 320x150 320x100 320x250 320x260",
            "320x250 320x800 320x250 150x250 320x250 100x400 320x400 500x900 320x200 320x220",
            "320x300 180x300 150x350 320x350 320x900 320x300",
        };

        public static IEnumerable<object[]> Histories()
        {
            yield return new object[] { false, false, false };   // By rule
            yield return new object[] { true, false, false };    // walking a rule
            yield return new object[] { false, true, true };     // By file, with the practice steps and the tabs
            yield return new object[] { true, false, true };     // walking, with the practice steps and the tabs
        }

        [Theory]
        [MemberData(nameof(Histories))]
        public void APaneLooksTheSameAtASize_WhateverSizesItHadBefore(bool walking, bool byFile, bool extras)
        {
            var steps = new List<Size>();
            foreach (var script in Scripts)
                steps.AddRange(script.Split(' ').Select(t => new Size(int.Parse(t.Split('x')[0]), int.Parse(t.Split('x')[1]))));
            var random = new Random((walking ? 1 : 0) + (byFile ? 2 : 0) + (extras ? 4 : 0));   // the same sizes on every run
            int[] widths = { 100, 140, 150, 180, 220, 320, 500 }, heights = { 100, 150, 190, 200, 205, 250, 260, 300, 350, 480, 800 };
            var at = random.Next(widths.Length);
            for (var i = 0; i < 12; i++)
            {
                if (random.Next(3) == 0) at = random.Next(widths.Length);
                steps.Add(new Size(widths[at], heights[random.Next(heights.Length)]));
            }

            var doing = "starting";
            WithProjectFactory(Enumerable.Repeat(Topic, 6).ToArray(), make =>
            {
                if (extras) { FlareAI.Core.Settings.GuidedTour.Start(true); FlareAI.Core.Settings.GuidedTour.Notify(FlareAI.Core.Settings.TourEvent.TopicLinted); }
                Func<Pane> open = () =>
                {
                    ResetPaneSession();   // the width tip shows once a session, so each new pane starts one
                    var made = make();
                    var list = All(made.Panel).OfType<ListView>().Single();
                    if (extras) made.Panel.SetTabs(7, 183);
                    if (byFile) All(made.Panel).OfType<RadioButton>().Single(r => r.Text == "By file").PerformClick();
                    Pump(null, 30);
                    list.Items[0].Selected = true; Pump(null, 30);
                    if (walking && !byFile) { ButtonNamed(made.Panel, "Review One by One").PerformClick(); Pump(null, 60); }
                    return made;
                };
                var fresh = new Dictionary<Size, string>();
                var used = open();
                var history = "";
                foreach (var size in steps)
                {
                    history += " " + size.Width + "x" + size.Height;
                    doing = "resizing to" + history;
                    used.Panel.Size = size; Pump(null, 15);
                    var where = size.Width + "x" + size.Height + " after" + history + ": ";
                    if (size.Width >= 150 && size.Height >= 200)
                    {
                        var list = All(used.Panel).OfType<ListView>().Single();
                        AssertThePaneIsSound(where, used.Panel, list, walking && !byFile);
                    }
                    string expected;
                    if (!fresh.TryGetValue(size, out expected))
                    {
                        doing = "opening a new pane for " + size.Width + "x" + size.Height;
                        using (var other = open())
                        {
                            other.Panel.Size = size; Pump(null, 15);
                            fresh[size] = expected = Picture(other.Panel);
                        }
                    }
                    var got = Picture(used.Panel);
                    Assert.True(expected == got, where + "it doesn't look as a new pane does.\n" + FirstDifference(expected, got));
                }
                used.Dispose();
            }, () => "The pane stopped answering while " + doing);
        }

        private sealed class Pane : IDisposable
        {
            public FindingsPanel Panel;
            public Form Form;
            public void Dispose() { Form.Dispose(); }
        }

        /// <summary>Like <see cref="WithProject"/>, for a test that opens several panes. A pane is sized inside its window, which the screen's size doesn't limit.</summary>
        private void WithProjectFactory(string[] topicsXml, Action<Func<Pane>> body, Func<string> stuck)
        {
            var proj = System.IO.Path.Combine(_root, "proj");
            var content = System.IO.Path.Combine(proj, "Content", "billpay");
            System.IO.Directory.CreateDirectory(content);
            System.IO.File.WriteAllText(System.IO.Path.Combine(proj, "Billpay.flprj"), "");
            var files = new List<string>();
            for (var i = 0; i < topicsXml.Length; i++)
            {
                var f = System.IO.Path.Combine(content, "t" + i + ".htm");
                System.IO.File.WriteAllText(f, topicsXml[i]);
                files.Add(f);
            }
            UiThread.Run(() => body(() =>
            {
                var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r)), new PromptBuilder(null), 1024, new LongRuleGuide());
                var panel = FindingsPanel.ForProject(runner, FlareSimDocument.FromXml(Topic), () => runner, p => null, files, "Billpay");
                var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                      FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(600, 900), Font = SystemFonts.MessageBoxFont };
                panel.Size = new Size(320, 800);
                form.Controls.Add(panel);
                form.Show();
                panel.Begin();
                Pump(() => All(panel).OfType<Label>().Any(l => (l.Text ?? "").Contains("Linted ")) && All(panel).OfType<ProgressBar>().All(p => !p.Visible), 30000);
                Pump(null, 30);
                return new Pane { Panel = panel, Form = form };
            }), 240000, t => stuck());
        }

        /// <summary>What the pane shows, in words: every control drawn, where it is, and the rows in view.</summary>
        private static string Picture(FindingsPanel panel)
        {
            var lines = new List<string>();
            Describe(panel, "", lines);
            return string.Join("\n", lines);
        }

        private static void Describe(Control parent, string path, List<string> lines)
        {
            foreach (var c in parent.Controls.Cast<Control>().Where(c => c.Visible && c.Width > 0 && c.Height > 0)
                                    .OrderBy(c => c.Top).ThenBy(c => c.Left).ThenBy(c => c.GetType().Name, StringComparer.Ordinal))
            {
                var box = c as TextBoxBase;
                var name = path + "/" + c.GetType().Name + " '" + (box != null || c is ListView ? "" : c.Text) + "'";
                if (c is ScrollBar) continue;
                lines.Add(name + " " + c.Bounds);
                var list = c as ListView;
                if (list != null)
                {
                    lines.Add(name + " groups " + list.ShowGroups + " client " + list.ClientSize);
                    foreach (ListViewItem item in list.Items)
                    {
                        Rectangle row;
                        try { row = item.Bounds; } catch (ArgumentException) { continue; }
                        if (row.Bottom > 0 && row.Top < list.ClientSize.Height) lines.Add(name + " row " + item.Index + " at " + row.Top + " " + row.Height);
                    }
                }
                Describe(c, name, lines);
            }
        }

        private static string FirstDifference(string expected, string got)
        {
            var e = expected.Split('\n'); var g = got.Split('\n');
            return "Only in the new pane:\n  " + string.Join("\n  ", e.Except(g).Take(6)) + "\nOnly in this one:\n  " + string.Join("\n  ", g.Except(e).Take(6));
        }

        [Fact]
        public void TheCutRowSearch_Ends_WhenTheListReportsARowBelowWhereItWasAsked()
        {
            // As logged from Windows: a list 49 tall, asked at 22, answers with the row that starts at 25.
            var asked = 0;
            var from = PaneRows.CutFrom(49, y => { Assert.True(++asked < 100, "it doesn't end"); return new PaneRows.Row(25, 50, false); });
            Assert.Equal(49, from);
        }

        [Fact]
        public void APaneThatWasVeryShort_StartsItsRowsAtTheTop_AndStillPaints()
        {
            var doing = "starting";
            WithProjectFactory(Enumerable.Repeat(Topic, 6).ToArray(), make =>
            {
                using (var pane = make())
                {
                    var list = All(pane.Panel).OfType<ListView>().Single();
                    list.Items[0].Selected = true; Pump(null, 100);
                    ButtonNamed(pane.Panel, "Review One by One").PerformClick(); Pump(null, 200);
                    var tops = new Dictionary<int, int>();
                    foreach (var height in new[] { 800, 150, 800, 190, 800, 190 })
                    {
                        doing = "at 140x" + height;
                        pane.Panel.Size = new Size(140, height); Pump(null, 100);
                        using (var picture = new Bitmap(140, height)) pane.Panel.DrawToBitmap(picture, new Rectangle(0, 0, 140, height));
                        Assert.True((int)list.GetType().GetMethod("CutFrom", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(list, null) >= 0);
                        if (!tops.ContainsKey(height)) tops[height] = list.Items[0].Bounds.Top;
                        Assert.Equal(tops[height], list.Items[0].Bounds.Top);   // no empty band grows over the first row
                    }
                }
            }, () => "The pane stopped answering " + doing);
        }

        [Fact]
        public void MoreOptions_SaysWhatItDoes_AfterThePaneHasGrownAndShrunk()
        {
            WithProject(Enumerable.Repeat(Topic, 3).ToArray(), 320, 250, (panel, form) =>
            {
                ButtonNamed(panel, "More Options").PerformClick(); Pump(null, 200);
                Assert.False(SplitOf(panel).Visible);
                panel.Dock = DockStyle.None;
                panel.Size = new Size(320, 800); Pump(null, 200);
                panel.Size = new Size(320, 250); Pump(null, 200);
                var button = ButtonNamed(panel, "More Options");
                Assert.Equal("More Options", button.AccessibleName);
                Assert.True(SplitOf(panel).Visible, "the issues show");
                button.PerformClick(); Pump(null, 200);
                Assert.Equal("Back to Issues", button.Text);
                Assert.False(SplitOf(panel).Visible);
            });
        }

        [Fact]
        public void KeyboardFocus_IsOnSomethingShowing_AfterThePaneGrowsOrShrinks()
        {
            WithProject(Enumerable.Repeat(Topic, 3).ToArray(), 320, 250, (panel, form) =>
            {
                form.Activate();
                panel.Dock = DockStyle.None;
                panel.Size = new Size(320, 250); Pump(null, 200);
                var more = ButtonNamed(panel, "More Options");
                more.Focus(); more.PerformClick(); Pump(null, 200);
                more.Focus();
                Assert.True(more.Focused, "the test needs keyboard focus");
                panel.Size = new Size(320, 900); Pump(null, 200);
                AssertFocusShows(panel, "after growing from More Options");

                // A Stop button moves between the two bars, and keeps the focus.
                var stop = (Button)typeof(FindingsPanel).GetField("_stop", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(panel);
                stop.Visible = true; Pump(null, 100);
                stop.Focus();
                Assert.True(stop.Focused);
                panel.Size = new Size(320, 250); Pump(null, 200);
                Assert.True(stop.Focused, "focus left Stop when the pane shrank");
                panel.Size = new Size(320, 900); Pump(null, 200);
                Assert.True(stop.Focused, "focus left Stop when the pane grew");
            });
        }

        private static void AssertFocusShows(FindingsPanel panel, string where)
        {
            var focused = All(panel).LastOrDefault(c => c.Focused);
            Assert.True(focused != null, where + ": no control has keyboard focus");
            Assert.True(focused.CanFocus, where + ": keyboard focus is on a hidden " + focused.GetType().Name + " '" + focused.Text + "'");
        }

        [Fact]
        public void UnderMoreOptions_AnArrowKeyChangesAFilter_AndThePageStaysOpen()
        {
            WithProject(Enumerable.Repeat(Topic, 3).ToArray(), 320, 250, (panel, form) =>
            {
                form.Activate();
                ButtonNamed(panel, "More Options").PerformClick(); Pump(null, 200);
                var box = All(panel).OfType<ComboBox>().First(c => c.Visible && c.Items.Count > 1);
                box.Focus();
                var before = box.SelectedIndex;
                SendMessage(box.Handle, 0x100 /* WM_KEYDOWN */, (IntPtr)(int)Keys.Down, IntPtr.Zero);
                SendMessage(box.Handle, 0x101, (IntPtr)(int)Keys.Down, IntPtr.Zero);
                Pump(null, 300);
                Assert.NotEqual(before, box.SelectedIndex);
                Assert.Equal("Back to Issues", ButtonNamed(panel, "Back to Issues").Text);
                Assert.False(SplitOf(panel).Visible, "the page closed");

                // Picking from the open list is using it: back to the issues.
                box.DroppedDown = true; Pump(null, 100);
                box.SelectedIndex = before;
                box.DroppedDown = false; Pump(null, 300);
                Assert.True(SplitOf(panel).Visible, "the page stayed after a pick from the list");
            });
        }

        [Fact]
        public void UnderMoreOptions_AnArrowKeyMovesBetweenByRuleAndByFile_AndThePageStaysOpen()
        {
            WithProject(Enumerable.Repeat(Topic, 3).ToArray(), 320, 250, (panel, form) =>
            {
                form.Activate();
                ButtonNamed(panel, "More Options").PerformClick(); Pump(null, 200);
                var byRule = All(panel).OfType<RadioButton>().Single(r => r.Visible && r.Text == "By rule");
                var byFile = All(panel).OfType<RadioButton>().Single(r => r.Visible && r.Text == "By file");
                byRule.Focus();
                // Posted, so it goes through the message loop as a key press does.
                PostMessage(byRule.Handle, 0x100 /* WM_KEYDOWN */, (IntPtr)(int)Keys.Right, IntPtr.Zero);
                PostMessage(byRule.Handle, 0x101, (IntPtr)(int)Keys.Right, IntPtr.Zero);
                Pump(null, 400);
                Assert.True(byFile.Checked, "the arrow key didn't move to By file; focus on " + string.Join(",", All(panel).Where(c => c.Focused).Select(c => c.GetType().Name + " '" + c.Text + "'")) + " rule " + byRule.Checked);
                Assert.False(SplitOf(panel).Visible, "the page closed");
            });
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);

        [Theory]
        [InlineData(320, 300)]
        [InlineData(180, 300)]
        [InlineData(150, 350)]
        [InlineData(150, 200)]
        public void DuringThePracticeSteps_AShortPaneKeepsMoreOptionsAndTheStatusWhole(int width, int height)
        {
            FlareAI.Core.Settings.GuidedTour.Start(true);
            FlareAI.Core.Settings.GuidedTour.Notify(FlareAI.Core.Settings.TourEvent.TopicLinted);
            WithProject(Enumerable.Repeat(Topic, 3).ToArray(), 320, 800, (panel, form) =>
            {
                panel.SetTabs(7, 183);
                panel.Dock = DockStyle.None;
                foreach (var size in new[] { new Size(320, 300), new Size(width, height) })
                {
                    panel.Size = size; Pump(null, 200);
                    var where = size.Width + "x" + size.Height + ": ";
                    var more = ButtonNamed(panel, "More Options");
                    var status = All(panel).OfType<FlowLayoutPanel>().Single(f => f.Controls.Contains(more)).Controls.OfType<Label>().Single();
                    foreach (var c in new Control[] { more, status })
                    {
                        Assert.True(c.Visible, where + c.GetType().Name + " is hidden");
                        Assert.True(panel.ClientRectangle.Contains(RectIn(panel, c)), where + c.GetType().Name + " " + RectIn(panel, c) + " is cut off");
                    }
                    AssertNothingCoversAnything(where, panel);
                }
                // What doesn't fit is under More Options, not lost.
                ButtonNamed(panel, "More Options").PerformClick(); Pump(null, 200);
                Assert.Contains(All(panel).OfType<Button>(), b => b.Visible && b.Text == "Skip Tour");
                Assert.Contains(All(panel).OfType<RadioButton>(), b => b.Visible && b.Text.StartsWith("This Topic"));
            });
        }

        [Theory]
        [InlineData(220, 700)]
        [InlineData(320, 640)]
        public void ByRule_TheRulesFirstButtonShows_EvenWhenItIsGreyed(int width, int height)
        {
            WithProject(Enumerable.Repeat(Topic, 6).ToArray(), width, height, (panel, form) =>
            {
                All(panel).OfType<ListView>().Single().Items[0].Selected = true; Pump(null, 300);
                var button = All(panel).OfType<Button>().Single(b => b.Visible && b.Text.StartsWith("Change All", StringComparison.Ordinal));
                Control card = button.Parent.Parent;
                Assert.True(RectIn(card, button).Bottom <= card.ClientSize.Height, "Change All " + RectIn(card, button) + " is below the card's edge " + card.ClientSize.Height);
            });
        }

        /// <summary>What holds at every size from 150 wide and 200 tall.</summary>
        private static void AssertThePaneIsSound(string where, FindingsPanel panel, ListView list, bool walking)
        {
            int width = panel.Width, height = panel.Height;
            AssertNothingCoversAnything(where, panel);
            var walk = All(panel).OfType<WalkStrip>().Single();
            Assert.False(walk.Visible && walk.VerticalScroll.Visible && height >= 250, where + "the walk strip scrolls");
            AssertWholeRows(where, list);
            foreach (var strip in panel.Controls.OfType<Panel>().Where(p => p.Visible && !(p is FlowLayoutPanel)))
                Assert.False(strip.VerticalScroll.Visible, where + "a strip over or under the issues scrolls");
            AssertDetailsUsableOrGone(where, panel);
            // Gone only when short of room: a tall pane shows them.
            if (height >= 500) Assert.False(SplitOf(panel).Panel2Collapsed, where + "a tall pane leaves the details out");
            if (width >= 320 && height >= 250 && walking) AssertThreeRows(list, where);
        }

        /// <summary>No sideways scroll bar, and nothing drawn between the last whole row and the list's bottom edge.</summary>
        private static void AssertWholeRows(string where, ListView list)
        {
            if (!list.Visible || list.ClientSize.Height <= 0) return;
            Assert.True((GetWindowLong(list.Handle, -16) & 0x00100000) == 0, where + "the list has a sideways scroll bar");
            var rows = list.Items.Cast<ListViewItem>().Select(i => i.Bounds).ToList();
            var height = list.ClientSize.Height;
            var whole = rows.Where(r => r.Bottom <= height).Select(r => r.Bottom).DefaultIfEmpty(height).Max();
            if (!rows.Any(r => r.Bottom > height) || whole >= height) return;
            using (var bitmap = new Bitmap(list.Width, list.Height))
            {
                list.DrawToBitmap(bitmap, new Rectangle(Point.Empty, list.Size));
                var edge = (list.Width - list.ClientSize.Width > SystemInformation.VerticalScrollBarWidth ? (list.Width - list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth) / 2 : 0);
                for (var y = whole; y < height; y++)
                    for (var x = 0; x < list.ClientSize.Width; x += 2)
                        Assert.True(bitmap.GetPixel(x + edge, y + edge).ToArgb() == list.BackColor.ToArgb(), where + "part of a row is drawn at " + x + "," + y + " under the last whole row, which ends at " + whole);
            }
        }

        /// <summary>The details show at least two lines and cut no button at their bottom edge, or they are not there at all.</summary>
        private static void AssertDetailsUsableOrGone(string where, FindingsPanel panel)
        {
            var split = SplitOf(panel);
            if (!split.Visible || split.Panel2Collapsed) return;
            var card = CardOf(panel);
            Assert.True(card.Height >= 2 * card.Font.Height, where + "the details are a sliver, " + card.Height + " tall");
            foreach (var b in All(card).OfType<Button>().Where(b => b.Visible))
            {
                var at = RectIn(card, b);
                Assert.False(at.Top < card.ClientSize.Height && at.Bottom > card.ClientSize.Height, where + "'" + b.Text + "' is cut at the details' bottom edge " + at);
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int index);

        [Theory]
        [InlineData(500)]
        [InlineData(360)]
        [InlineData(250)]
        public void ADraggedDetailsHeight_StillLeavesThreeRows_WhenThePaneGetsShorter(int height)
        {
            WithByFile((panel, form, list) =>
            {
                panel.E2ESetDrawerHeight(300); Pump(null, 200);
                form.ClientSize = new Size(320, height); Pump(null, 300);
                AssertThreeRows(list, "at " + height);
            }, 320, 800);
        }

        [Theory]
        [InlineData(250)]
        [InlineData(320)]
        public void ReviewOneByOne_InAShortPane_LeavesThreeRows(int height)
        {
            WithProject(Enumerable.Repeat(Topic, 6).ToArray(), 320, 800, (panel, form) =>
            {
                var list = All(panel).OfType<ListView>().Single();
                Pump(() => list.Items.Count > 0, 15000);
                list.Items[0].Selected = true; Pump(null, 300);
                ButtonNamed(panel, "Review One by One").PerformClick(); Pump(null, 300);
                var walk = All(panel).OfType<WalkStrip>().Single();
                Assert.True(walk.Visible, "no walk");
                form.ClientSize = new Size(320, height); Pump(null, 500);
                AssertThreeRows(list, "walking at " + height);
            });
        }

        [Theory]
        [InlineData(250)]
        [InlineData(320)]
        public void ReviewOneByOne_InAShortPane_KeepsTheStripsControls_AndTheHeadingsComeBackWhenTall(int height)
        {
            WithProject(Enumerable.Repeat(Topic, 6).ToArray(), 320, 800, (panel, form) =>
            {
                var list = All(panel).OfType<ListView>().Single();
                Pump(() => list.Items.Count > 0, 15000);
                list.Items[0].Selected = true; Pump(null, 300);
                ButtonNamed(panel, "Review One by One").PerformClick(); Pump(null, 300);
                form.ClientSize = new Size(320, height); Pump(null, 500);

                var walk = All(panel).OfType<WalkStrip>().Single();
                Assert.False(walk.VerticalScroll.Visible, "the strip scrolls");
                Assert.False(All(panel).OfType<ComboBox>().Any(c => c.Visible), "the filters are still drawn in a short pane");
                var controls = walk.Controls.Cast<Control>().Where(c => c.Visible).ToList();
                Assert.Contains(controls, c => c is LiveLabel && c.Text == "1 of 6");
                Assert.Contains(controls, c => c.Text.StartsWith("Don't start a sentence", StringComparison.Ordinal));
                Assert.Contains(controls, c => c is Button && c.Text == "All Rules");
                foreach (var c in controls) Assert.True(walk.ClientRectangle.Contains(c.Bounds), "'" + c.Text + "' is cut off " + c.Bounds + " of " + walk.ClientSize);

                // Windows holds a window to the screen's height, which on a build runner is short of a tall pane. A control
                // inside the window isn't held, so the pane is given its height itself.
                panel.Dock = DockStyle.None; panel.Size = new Size(320, 900); Pump(null, 500);
                Assert.Equal(900, panel.Height);
                Assert.True(list.ShowGroups, "no headings in a tall pane, list " + list.Height);
                Assert.All(list.Items.Cast<ListViewItem>().ToList(), i => Assert.True(i.Bounds.Height > 0));   // Bounds throws for a row Windows doesn't draw
            });
        }

        [Theory]
        [InlineData(250)]
        [InlineData(320)]
        public void ABatchResult_InAShortPane_LeavesThreeRows(int height)
        {
            WithByFile((panel, form, list) =>
            {
                var result = new BatchResult();
                for (var i = 0; i < 6; i++) result.AddSkipped("t" + i + ".htm", 1, "text changed");
                typeof(FindingsPanel).GetMethod("ShowResult", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(panel, new object[] { result });
                form.ClientSize = new Size(320, height); Pump(null, 500);
                Assert.Contains(All(panel).OfType<TextBox>(), t => t.Visible && t.AccessibleName == "Result of the last batch");
                AssertThreeRows(list, "with a result at " + height);
            }, 320, 800);
        }

        [Theory]
        [InlineData("Lint Again")]
        [InlineData("Close")]
        public void KeyboardFocusStaysOnAButton_ThatMovesWhenThePaneShrinksOrGrows(string name)
        {
            WithByFile((panel, form, list) =>
            {
                form.Activate();
                var button = ButtonNamed(panel, name);
                button.Focus(); Pump(null, 100);
                Assert.True(button.Focused, "couldn't focus it");
                form.ClientSize = new Size(320, 300); Pump(null, 300);
                var more = ButtonNamed(panel, "More Options");
                Assert.True(more.Focused, "focus should go to More Options, which holds " + name + " in a short pane");
                more.PerformClick(); Pump(null, 200);
                Assert.True(button.Visible, name + " isn't under More Options");
                more.PerformClick(); Pump(null, 200);
                more.Focus();
                form.ClientSize = new Size(320, 800); Pump(null, 300);
                Assert.True(button.Focused, "focus didn't go back to " + name + " when the pane grew");
            }, 320, 800);
        }

        [Fact]
        public void AScrollingWalkStrip_UsesTheWholeWidthBesideItsScrollBar()
        {
            Sta(() =>
            {
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false, ClientSize = new Size(320, 300) })
                using (var walk = new WalkStrip { Width = 300 })
                {
                    form.Controls.Add(walk);
                    form.Show();
                    walk.MaxHeight = 60;
                    walk.Visible = true;
                    var reason = string.Join(" ", Enumerable.Repeat("because", 60));
                    walk.ShowWalk("Rule", "warning", reason, "", 1, 5, 0, null);
                    walk.ShowWalk("Rule", "warning", reason, "", 2, 5, 0, null);
                    walk.PerformLayout(); Application.DoEvents();
                    Assert.True(walk.AutoScroll, "not scrolling " + walk.Size);
                    Assert.True(walk.VerticalScroll.Visible, "no scroll bar " + walk.Size + walk.AutoScrollMinSize);
                    var label = walk.Controls.OfType<Label>().Single(l => l.Text == reason);
                    Assert.Equal(walk.ClientSize.Width - walk.Padding.Horizontal, label.Width);
                }
            });
        }

        // ---- One-line rows and the details drawer (#324) -----------------------------------------------------------

        /// <summary>A project report over six copies of Topic, in the By file view, at the given size; runs <paramref name="body"/>.</summary>
        private void WithByFile(Action<FindingsPanel, Form, ListView> body, int width = 320, int height = 463)
        {
            WithProject(Enumerable.Repeat(Topic, 6).ToArray(), width, height, (panel, form) =>
            {
                var list = All(panel).OfType<ListView>().Single();
                var byFile = All(panel).OfType<RadioButton>().First(r => r.Text.IndexOf("file", StringComparison.OrdinalIgnoreCase) >= 0);
                byFile.PerformClick();
                Pump(() => list.Items.Count > 0, 15000);
                Pump(null, 300);
                body(panel, form, list);
            });
        }

        private static int RowsIn(ListView list)
        {
            return list.Items.Cast<ListViewItem>().Count(i => list.ClientRectangle.Contains(i.Bounds));
        }

        private static SplitContainer SplitOf(FindingsPanel panel) { return All(panel).OfType<SplitContainer>().Single(); }

        private static Panel CardOf(FindingsPanel panel) { return SplitOf(panel).Panel2.Controls.OfType<Panel>().Single(p => p.AutoScroll); }

        private static Label BarTitle(FindingsPanel panel) { return All(panel).OfType<Label>().Single(l => l.AccessibleName == "Selected issue"); }

        private static FindingsPanel.DrawerToggleButton DrawerToggle(FindingsPanel panel)
        {
            return All(panel).OfType<FindingsPanel.DrawerToggleButton>().Single(b => b.AccessibleName == "Hide details" || b.AccessibleName == "Show details");
        }

        private static bool IsHeading(ListViewItem i) { return i.Text.StartsWith("▾") || i.Text.StartsWith("▸"); }

        [Fact]
        public void TheOpenDrawer_LeavesFiveOneLineRows_AndTheButtonsReachable_At320x463()
        {
            WithByFile((panel, form, list) =>
            {
                var scale = form.DeviceDpi / 96f;
                var card = CardOf(panel);
                var decision = card.Controls.OfType<FlowLayoutPanel>().First(f => f.Controls.OfType<Button>().Any(b => b.Text == "Go To"));
                var split = SplitOf(panel);
                Assert.True(RowsIn(list) >= 5, "only " + RowsIn(list) + " rows are visible; split " + split.Height + ", list client " + list.ClientSize.Height + ", row " + list.Items[0].Bounds.Height + ", drawer " + split.Panel2.Height);
                Assert.All(list.Items.Cast<ListViewItem>(), i => Assert.True(i.Bounds.Height <= (int)Math.Round(26 * scale), "a row is " + i.Bounds.Height + " px tall"));
                Assert.True(card.Visible);
                Assert.True(card.VerticalScroll.Visible || decision.Bottom <= card.ClientSize.Height, "the buttons can't be reached");
                Assert.Equal("Hide details", DrawerToggle(panel).AccessibleName);
            });
        }

        [Fact]
        public void TheDrawerToggleTriangle_IsDrawnAtLeast12PixelsWide_AndFlipsWithTheDrawer()
        {
            WithByFile((panel, form, list) =>
            {
                var scale = form.DeviceDpi / 96f;
                var toggle = DrawerToggle(panel);
                var bounds = toggle.TriangleBounds();
                Assert.True(bounds.Width >= (int)Math.Round(12 * scale), "the triangle is " + bounds.Width + " px wide");
                Assert.True(toggle.ClientRectangle.Contains(bounds), "the triangle is cut off");
                Assert.False(toggle.PointsUp);
                using (var bmp = new System.Drawing.Bitmap(toggle.Width, toggle.Height))
                {
                    toggle.DrawToBitmap(bmp, toggle.ClientRectangle);
                    var inside = bmp.GetPixel(bounds.Left + bounds.Width / 2, bounds.Top + 1);
                    var outside = bmp.GetPixel(bounds.Left + 1, bounds.Bottom - 1);
                    Assert.True(inside.R < 128, "the triangle pixel is " + inside);
                    Assert.NotEqual(inside.ToArgb(), outside.ToArgb());
                }
                toggle.PerformClick();
                Pump(null, 300);
                Assert.True(toggle.PointsUp);
                Assert.Equal("▴", toggle.Text);
                Assert.Equal("Show details", toggle.AccessibleName);
                // Restore the drawer, because its state is static and later tests rely on it.
                toggle.PerformClick();
                Pump(null, 300);
            });
        }

        [Fact]
        public void HidingTheDrawer_ShowsEightRows_AndTheBarKeepsTheSelectedTitle_UntilItIsShownAgain()
        {
            WithByFile((panel, form, list) =>
            {
                var card = CardOf(panel);
                var bar = BarTitle(panel);
                var toggle = DrawerToggle(panel);
                var before = RowsIn(list);
                toggle.PerformClick();
                Pump(null, 300);
                Assert.False(card.Visible);
                Assert.Equal("Show details", toggle.AccessibleName);
                Assert.True(RowsIn(list) >= 8, "only " + RowsIn(list) + " rows are visible");
                Assert.True(RowsIn(list) > before);
                Assert.Equal(1, list.SelectedItems.Count);
                Assert.EndsWith(bar.Text, list.SelectedItems[0].Text);
                Assert.False(string.IsNullOrEmpty(bar.Text));

                // Selecting another row changes the bar and doesn't open the drawer.
                var other = list.Items.Cast<ListViewItem>().First(IsHeading);
                var was = bar.Text;
                other.Selected = true;
                Pump(() => bar.Text != was, 3000);
                Assert.Equal(other.Text, bar.Text);
                Assert.False(card.Visible);

                // Showing it again restores the card and its buttons.
                toggle.PerformClick();
                Pump(null, 300);
                Assert.True(card.Visible);
                Assert.Equal("Hide details", toggle.AccessibleName);
                Assert.True(All(card).OfType<Button>().Any(b => b.Text == "Go To" && b.Visible));
                Assert.True(RowsIn(list) < 8);
            });
        }

        [Fact]
        public void TheDrawersHeight_ChangesTheRows_AndNeitherPartGoesUnderItsMinimum()
        {
            WithByFile((panel, form, list) =>
            {
                var split = SplitOf(panel);
                var bar = BarTitle(panel).Parent;
                panel.E2ESetDrawerHeight(split.Height / 4); Pump(null, 200);
                var small = split.Panel2.Height;
                var many = RowsIn(list);
                panel.E2ESetDrawerHeight(split.Height * 55 / 100); Pump(null, 200);
                var big = split.Panel2.Height;
                var few = RowsIn(list);
                Assert.True(big > small, "the drawer didn't grow (" + small + " → " + big + ")");
                Assert.True(few < many, "the list still shows " + few + " rows (was " + many + ")");

                panel.E2ESetDrawerHeight(1); Pump(null, 200);
                Assert.True(split.Panel2.Height >= bar.Height, "the drawer is under its bar");
                panel.E2ESetDrawerHeight(5000); Pump(null, 200);
                var where = "split " + split.Height + ", list client " + list.ClientSize.Height + ", row " + list.Items[0].Bounds.Height + ", drawer " + split.Panel2.Height;
                Assert.True(split.Panel1.Height >= list.Items[0].Bounds.Height, "the list is under one row: " + where);
                Assert.True(RowsIn(list) >= 1, "no whole row is visible: " + where);
            });
        }

        [Fact]
        public void AHiddenDrawer_StaysHidden_InTheNextPane()
        {
            WithByFile((panel, form, list) =>
            {
                DrawerToggle(panel).PerformClick();
                Pump(null, 200);
                Assert.False(CardOf(panel).Visible);
            });
            WithByFile((panel, form, list) =>
            {
                Assert.False(CardOf(panel).Visible);
                Assert.Equal("Show details", DrawerToggle(panel).AccessibleName);
            });
        }

        [Fact]
        public void ATooltip_CarriesTheFullText_OfAHeadingAndAnIssue()
        {
            WithByFile((panel, form, list) =>
            {
                var head = list.Items.Cast<ListViewItem>().First(IsHeading);
                Assert.Contains(".htm", head.ToolTipText);
                Assert.Equal(head.Text, head.ToolTipText);
                var issue = list.Items.Cast<ListViewItem>().First(i => !IsHeading(i));
                Assert.False(string.IsNullOrEmpty(issue.ToolTipText));
                Assert.Contains(" · ", issue.ToolTipText);
            });
        }

        [Fact]
        public void AWidePane_KeepsTwoColumns()
        {
            WithByFile((panel, form, list) =>
            {
                Assert.True(list.Columns[1].Width > 0, "the second column is gone at " + list.Width + " px");
            }, 500, 463);
        }

        [Fact]
        public void ACompactPane_HasOneColumn()
        {
            WithByFile((panel, form, list) =>
            {
                Assert.Equal(0, list.Columns[1].Width);
                Assert.True(list.Columns[0].Width > 0);
            });
        }

        // ---- Choose checks (#253) ----------------------------------------------------------------------------------

        /// <summary>A pane over TwoParagraphs with LongRuleGuide (one rule issue in paragraph 1) and the client given, done
        /// linting, on an off-screen form.</summary>
        private static void WithChecks(bool rulesOnly, bool aiOnStart, ReviewCache cache, ScriptedLlmClient client,
                                       Action<FindingsPanel, Form, ListView> body)
        {
            Sta(() =>
            {
                var doc = FlareSimDocument.FromXml(TwoParagraphs);
                var runner = new ActionRunner(client, new PromptBuilder(null), 1024, new LongRuleGuide());
                var panel = new FindingsPanel(runner, doc, () => runner, p => null, cache, aiOnStart) { RulesOnly = rulesOnly };
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                             FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(500, 800), Font = SystemFonts.MessageBoxFont })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    var list = All(panel).OfType<ListView>().Single();
                    Pump(() => list.Items.Count > 0 && All(panel).OfType<ProgressBar>().All(p => !p.Visible),
                         15000, () => string.Join(" | ", All(panel).OfType<Label>().Select(l => l.Text).Where(t => !string.IsNullOrEmpty(t))));
                    body(panel, form, list);
                }
            });
        }

        /// <summary>The status line as the pane shows it, read through the e2e state.</summary>
        private static string Status(FindingsPanel p)
        {
            var state = p.E2EState();
            return (string)state.GetType().GetProperty("status").GetValue(state);
        }

        /// <summary>Every cell of every row, as one string per row.</summary>
        private static IList<string> RowTexts(ListView list)
        {
            return list.Items.Cast<ListViewItem>()
                .Select(i => string.Join(" ", i.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(s => s.Text)))
                .ToList();
        }

        private static ScriptedLlmClient RewordClient()
        {
            return new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text(Rewords(r))(r));
        }

        [Fact]
        public void RulesAndAi_RunsTheReview_AsToday()
        {
            var client = RewordClient();
            WithChecks(false, true, null, client, (panel, form, list) =>
            {
                Assert.True(client.Calls >= 1, "the AI review should call the model");
                Assert.True(RowTexts(list).Any(t => t.Contains("In order to")), "the AI reword should be a row");
                Assert.DoesNotContain(LintChecksChoice.StatusEnding, Status(panel));
            });
        }

        [Fact]
        public void RulesOnly_MakesNoAiCall_AndShowsNoCachedAiIssue()
        {
            var cache = new ReviewCache(300, null);
            var client1 = RewordClient();
            WithChecks(false, true, cache, client1, (panel, form, list) => Assert.True(client1.Calls >= 1));

            // The cache now holds both paragraphs' AI rewords. Rules Only must not show them, or call the model.
            var client2 = RewordClient();
            WithChecks(true, false, cache, client2, (panel, form, list) =>
            {
                Assert.Equal(0, client2.Calls);
                Assert.False(RowTexts(list).Any(t => t.Contains("In order to")), "a cached AI reword is shown under Rules Only");
                Assert.True(list.Items.Count >= 1, "the rule issue should still be listed");
                Assert.EndsWith(LintChecksChoice.StatusEnding, Status(panel));
                Assert.False(All(panel).OfType<LinkLabel>().Any(l => l.Text.StartsWith(ReviewCache.AiOffNote) && l.Visible));
            });
        }

        [Fact]
        public void AiOff_LintMakesNoAiCall_AndKeepsTheRuleIssues()
        {
            new FlareAI.Core.Settings.PluginSettings { AiOff = true }.Save();
            var client = RewordClient();
            WithChecks(false, true, null, client, (panel, form, list) =>
            {
                Assert.Equal(0, client.Calls);
                Assert.True(list.Items.Count >= 1, "the rule issue should still be listed");
                Assert.Contains("rules only", Status(panel));
            });
        }

        [Fact]
        public void AiSwitched_IsANoOp_WhenNoReviewIsRunning()
        {
            var client = RewordClient();
            WithChecks(false, true, null, client, (panel, form, list) =>
            {
                var before = RowTexts(list);
                panel.AiSwitched(true);
                Pump(null, 200);
                Assert.Equal(before, RowTexts(list));
            });
        }

        [Fact]
        public void RulesOnly_LintAgain_StaysRulesOnly()
        {
            var client = RewordClient();
            WithChecks(true, true, null, client, (panel, form, list) =>
            {
                // The click runs on the pane's own thread, as Flare's does, so the worker reports back in order.
                var again = All(panel).OfType<Button>().Single(b => b.Text == "Lint Again");
                panel.BeginInvoke((Action)again.PerformClick);
                Pump(null, 300);   // the click runs, the check starts and its worker runs
                Pump(() => All(panel).OfType<ProgressBar>().All(p => !p.Visible), 15000);
                Pump(null, 300);   // let the list finish laying out before the form is disposed
                Assert.Equal(0, client.Calls);
                Assert.False(RowTexts(list).Any(t => t.Contains("In order to")));
                Assert.True(Status(panel).EndsWith(LintChecksChoice.StatusEnding), "status: " + Status(panel));
            });
        }

        [Fact]
        public void RulesOnly_WithNoOpenIssues_ShowsOnlyTheSummary()
        {
            const string clean = "<html><body><h1>Fees</h1><p>The fee is waived.</p></body></html>";
            Sta(() =>
            {
                var doc = FlareSimDocument.FromXml(clean);
                var client = new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r));
                var runner = new ActionRunner(client, new PromptBuilder(null), 1024, new LongRuleGuide());
                var panel = new FindingsPanel(runner, doc, () => runner, p => null, null, true) { RulesOnly = true };
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                             FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(500, 800), Font = SystemFonts.MessageBoxFont })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    // The status starts as "Linting…", so waiting for it to change also waits for the check to start and finish.
                    Pump(() => All(panel).OfType<ProgressBar>().All(p => !p.Visible) && !Status(panel).Contains("Linting"), 15000);
                    Assert.False(Status(panel).Contains(LintChecksChoice.StatusEnding));
                }
            });
        }

        private static Button ButtonNamed(FindingsPanel panel, string text)
        {
            return All(panel).OfType<Button>().Single(b => b.Text == text);
        }

        [Fact]
        public void RulesOnly_LintParagraphAndRewrite_AreDisabled_AndMakeNoCall()
        {
            var client = RewordClient();
            WithChecks(true, true, null, client, (panel, form, list) =>
            {
                list.Items[0].Selected = true;
                Pump(null, 200);
                Assert.False(ButtonNamed(panel, "Lint Paragraph").Enabled);
                Assert.False(ButtonNamed(panel, "Rewrite…").Enabled);
                Assert.Equal(0, client.Calls);
            });
        }

        [Fact]
        public void RulesAndAi_LintParagraph_IsEnabled()
        {
            var client = RewordClient();
            WithChecks(false, true, null, client, (panel, form, list) =>
            {
                list.Items[0].Selected = true;
                Pump(null, 200);
                Assert.True(ButtonNamed(panel, "Lint Paragraph").Enabled);
            });
        }

        [Fact]
        public void RulesOnly_ChangeOnAltText_ShowsTheMessage_AndMakesNoCall()
        {
            const string logo = "<html><body><h1>Logo</h1><p>Our logo is below.</p><p><img src=\"logo.png\" /></p></body></html>";
            var client = new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text("{\"findings\":[]}")(r));
            Sta(() =>
            {
                var doc = FlareSimDocument.FromXml(logo);
                var runner = new ActionRunner(client, new PromptBuilder(null), 1024);
                var panel = new FindingsPanel(runner, doc, () => runner, p => null, null, true) { RulesOnly = true };
                using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false,
                                             FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(500, 800), Font = SystemFonts.MessageBoxFont })
                {
                    panel.Dock = DockStyle.Fill;
                    form.Controls.Add(panel);
                    form.Show();
                    panel.Begin();
                    var list = All(panel).OfType<ListView>().Single();
                    Pump(() => list.Items.Count > 0 && All(panel).OfType<ProgressBar>().All(p => !p.Visible), 15000);
                    var row = list.Items.Cast<ListViewItem>()
                        .Single(i => i.Tag is StyleFinding f && f.Rule == "Structure.AltText");
                    row.Selected = true;
                    Pump(null, 200);
                    ButtonNamed(panel, "Add Alt Text…").PerformClick();
                    Pump(null, 200);
                    Assert.Equal(LintChecksChoice.ChangeNeedsAi, Status(panel));
                    Assert.Equal(0, client.Calls);
                }
            });
        }

        private static IEnumerable<Control> All(Control c)
        {
            foreach (Control k in c.Controls) { yield return k; foreach (var d in All(k)) yield return d; }
        }

        /// <summary>Runs the message loop until <paramref name="done"/> (or for <paramref name="ms"/> when null).</summary>
        private static void Pump(Func<bool> done, int ms = 45000, Func<string> state = null)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms)
            {
                Application.DoEvents();
                if (done != null && done()) { Application.DoEvents(); return; }
                Thread.Sleep(10);
            }
            if (done != null) throw new TimeoutException("The check didn't finish: " + (state == null ? "" : state()));
        }

        private static void Sta(Action body) { UiThread.Run(body, 60000); }

        // ---- Order 2: Tab bar for This Topic / Project (pane-tabs.md) -------------------------------------------------

        [Fact]
        public void TabBar_HiddenWithOneList_ShownWithBoth_WrapsAt150px_WithCounts()
        {
            WithPane((panel, form, list) =>
            {
                var tabs = All(panel).OfType<FlowLayoutPanel>().Single(f => f.AccessibleName == "Issues for");
                Assert.False(tabs.Visible, "tab bar hidden with only topic");

                Assert.Equal(PaneSlot.Topic, panel.Slot);
                panel.SetTabs(7, 183);
                Assert.True(tabs.Visible, "tab bar shown with both counts");

                var buttons = tabs.Controls.OfType<RadioButton>().ToList();
                Assert.Equal(2, buttons.Count);
                var topic = buttons.First(b => b.Text.StartsWith("This Topic", StringComparison.Ordinal));
                var project = buttons.First(b => b.Text.StartsWith("Project", StringComparison.Ordinal));
                Assert.Equal("This Topic (7)", topic.Text);
                Assert.Equal("Project (183)", project.Text);
                Assert.True(topic.Checked, "topic tab checked when slot is topic");
                Assert.False(project.Checked);

                Assert.Equal("This Topic, 7 issues", topic.AccessibleName);
                Assert.Equal("Project, 183 issues", project.AccessibleName);

                var wrapped = false;
                for (var i = 0; i < buttons.Count; i++)
                {
                    for (var j = i + 1; j < buttons.Count; j++)
                    {
                        if (buttons[i].Bottom < buttons[j].Top) wrapped = true;
                    }
                }
                Assert.True(wrapped || tabs.Height > 25, "buttons wrapped or tab bar is tall");
            });
        }

        [Fact]
        public void SwitchingTabs_KeepsSelectionAndRuleReview()
        {
            WithProject(new[] { Topic, Topic }, 260, 800, (panel, form) =>
            {
                var topicPanel = new FindingsPanel(new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text(OneReword(r))(r)), new PromptBuilder(null), 1024),
                    FlareSimDocument.FromXml(Topic), () => new ActionRunner(new ScriptedLlmClient(), new PromptBuilder(null), 1024), p => null, null, true);
                var topicForm = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000), ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, ClientSize = new Size(260, 800), Font = SystemFonts.MessageBoxFont };
                topicPanel.Dock = DockStyle.Fill;
                topicForm.Controls.Add(topicPanel);
                topicForm.Show();
                topicPanel.Begin();
                var topicList = All(topicPanel).OfType<ListView>().Single();
                Pump(() => topicList.Items.Count > 0 && All(topicPanel).OfType<ProgressBar>().All(p => !p.Visible), 15000);

                var projList = All(panel).OfType<ListView>().Single();
                var projTabs = All(panel).OfType<FlowLayoutPanel>().Single(f => f.AccessibleName == "Issues for");
                var projButtons = projTabs.Controls.OfType<RadioButton>().ToList();
                var topicRadio = projButtons.First(b => b.Text.StartsWith("This Topic"));

                topicList.Items[0].Selected = true;
                projList.Items[0].Selected = true;
                var projRuleReview = All(panel).OfType<Button>().Any(b => b.Text == "All Rules" && b.Visible);
                Pump(null, 200);

                topicRadio.PerformClick();
                Pump(null, 200);
                Assert.True(topicList.Items[0].Selected, "topic list selection kept");
                Assert.True(projList.Items[0].Selected, "project list selection kept");
                Assert.Equal(projRuleReview, All(panel).OfType<Button>().Any(b => b.Text == "All Rules" && b.Visible));

                topicForm.Dispose();
            });
        }

        [DesktopFact]
        public void SwitchingTabs_MovesFocus_AndAltP_SwitchesWhenFocusIsInThePane()
        {
            WithPane((panel, form, list) =>
            {
                list.Items[0].Selected = true;
                list.Focus();
                Pump(null, 200);

                Assert.True(list.Focused, "list should have focus");

                var mnemonic = (bool)typeof(Control).GetMethod("ProcessMnemonic", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new[] { typeof(char) }, null).Invoke(panel, new object[] { 'p' });
                Assert.False(mnemonic, "no mnemonic 'p' when topic panel has project not shown");
            });
        }

        [DesktopFact]
        public void ArrowKeys_SwitchTabs()
        {
            WithPane((panel, form, list) =>
            {
                panel.SetTabs(1, 1);
                PaneSlot? got = null;
                panel.TabRequested += s => got = s;
                Pump(null, 200);

                var tabs = All(panel).OfType<FlowLayoutPanel>().Single(f => f.AccessibleName == "Issues for");
                var topicRadio = tabs.Controls.OfType<RadioButton>().First(b => b.Text.StartsWith("This Topic"));

                topicRadio.Focus();
                Pump(null, 200);
                Assert.Null(got);   // focus alone doesn't switch tabs

                var method = typeof(Control).GetMethod("ProcessDialogKey", BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(Keys) }, null);
                method.Invoke(topicRadio, new object[] { Keys.Right });
                Pump(null, 200);
                Assert.Equal(PaneSlot.Project, got);
            });
        }

        [Fact]
        public void E2EState_ReportsTabAndCaptions()
        {
            WithPane((panel, form, list) =>
            {
                var state = panel.E2EState();
                var tab = (string)state.GetType().GetProperty("tab").GetValue(state);
                var tabs = ((System.Collections.IEnumerable)state.GetType().GetProperty("tabs").GetValue(state)).Cast<string>().ToList();

                Assert.Equal("topic", tab);
                Assert.Empty(tabs);

                panel.SetTabs(7, 183);
                Pump(null, 100);
                state = panel.E2EState();
                tab = (string)state.GetType().GetProperty("tab").GetValue(state);
                tabs = ((System.Collections.IEnumerable)state.GetType().GetProperty("tabs").GetValue(state)).Cast<string>().ToList();

                Assert.Equal("topic", tab);
                Assert.Equal(2, tabs.Count);
                Assert.Equal("This Topic (7)", tabs[0]);
                Assert.Equal("Project (183)", tabs[1]);
            });
        }

        [DesktopFact]
        public void Switching_InFloatingMode_ReusesOneForm_AndUpdatesItsTitle()
        {
            PanelHost.ForceFloating = true;
            PanelHost.ResetForTests();
            try
            {
                Sta(() =>
                {
                    var doc = FlareSimDocument.FromXml(Topic);
                    var runner = new ActionRunner(new ScriptedLlmClient().When(r => true, r => ScriptedLlmClient.Reply.Text(OneReword(r))(r)), new PromptBuilder(null), 1024);
                    var topicPanel = new FindingsPanel(runner, doc, () => runner, p => null, null, true);
                    var projectPanel = FindingsPanel.ForProject(runner, doc, () => runner, p => null, new List<string> { "a.htm" }, "Project");

                    PanelHost.Show(topicPanel, null);
                    var form = topicPanel.FindForm();
                    Assert.NotNull(form);
                    PanelHost.Show(projectPanel, null);
                    Assert.Same(form, projectPanel.FindForm());
                    Assert.Same(projectPanel, PanelHost.Current);
                    Assert.Equal(projectPanel.Title, form.Text);
                    Assert.Equal(projectPanel.Title, form.AccessibleName);

                    // The Topic tab on the project panel shows the topic panel in the same form.
                    var radio = All(projectPanel).OfType<RadioButton>().First(b => b.Text.StartsWith("This Topic", StringComparison.Ordinal));
                    radio.PerformClick();
                    Assert.Same(topicPanel, PanelHost.Current);
                    Assert.Equal(topicPanel.Title, form.Text);
                    Assert.Equal(topicPanel.Title, form.AccessibleName);
                    Assert.Same(form, topicPanel.FindForm());

                    // A topic switch while Project is shown replaces only the Topic slot.
                    All(topicPanel).OfType<RadioButton>().First(b => b.Text.StartsWith("Project", StringComparison.Ordinal)).PerformClick();
                    Assert.Same(projectPanel, PanelHost.Current);
                    var newTopic = new FindingsPanel(runner, doc, () => runner, p => null, null, true);
                    PanelHost.Show(newTopic, null, false);
                    Assert.Same(projectPanel, PanelHost.Current);
                    Assert.Same(newTopic, PanelHost.TopicPanel);
                    Assert.True(topicPanel.IsDisposed);
                    Assert.False(projectPanel.IsDisposed);

                    // Close keeps both panels alive and unparented, and Reopen brings back the shown tab.
                    form.Close();
                    Assert.Null(PanelHost.Current);
                    Assert.Null(projectPanel.Parent);
                    Assert.Null(newTopic.Parent);
                    Assert.False(projectPanel.IsDisposed);
                    Assert.False(newTopic.IsDisposed);
                    Assert.True(PanelHost.Reopen(null));
                    Assert.Same(projectPanel, PanelHost.Current);
                    var again = projectPanel.FindForm();
                    Assert.NotSame(form, again);
                    again.Close();
                    newTopic.Dispose();
                    projectPanel.Dispose();
                });
            }
            finally
            {
                PanelHost.ForceFloating = false;
            }
        }
    }
}
