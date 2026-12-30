using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Two quick checks of the linter. After any run of changes, an engine that has been running all along gives what a
    /// new one gives (rules that kept firing or vanished after a change: #34, #112, #234, #294). And odd input, an empty
    /// topic included (#314, #600), never throws and never hangs.
    /// </summary>
    [Collection("Core statics")]
    public class LinterFastCheck
    {
        private static string Repo
        {
            get
            {
                var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                while (d != null && !File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
                return d.FullName;
            }
        }

        private static string Guide { get { return Path.Combine(Repo, "styleguide"); } }

        private static void CopyFolder(string from, string to)
        {
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = to + f.Substring(from.Length);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(f, target);
                File.SetAttributes(target, FileAttributes.Normal);
            }
        }

        /// <summary>The Google topics the texts below need. The rest are left out, so each new engine loads quickly.</summary>
        private static readonly string[] GoogleTopics = { "Quotation-Marks.htm", "Tone.htm" };

        private static void CopyGuide(string to)
        {
            CopyFolder(Guide, to);
            foreach (var f in Directory.GetFiles(Path.Combine(to, @"Content\Resources\StyleGuide\Google"), "*.htm"))
                if (!GoogleTopics.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)) File.Delete(f);
        }

        private static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static string TempFolder() { return Path.Combine(Path.GetTempPath(), "flareai-fastcheck-" + Guid.NewGuid().ToString("N")); }

        // ---- after any run of changes -----------------------------------------------------------------------

        private const string Writer = "pat@example.com";

        private static readonly string[] Texts =
        {
            "Configure Single Sign-On",
            "The section’s title is “Care and feeding of the emu.”",
            "Enable Single Sign-On first.",
            "Ask your Identity Provider for the metadata.",
            "Each tenant has its own settings.",
            "Open the admin panel.",
            "In order to utilize SSO, simply ask.",
            "Please note that we whitelist it!",
            "The user can sign in here.",
            "Select the frobnicator, then the doohickey.",
            "Plug in the gadget.",
            "Open the widget hub.",
            "Thank you for choosing ExampleApp today."
        };
        private static readonly int[] Headings = { 0 };

        /// <summary>A topic with a skipped heading level and a link that says nothing, for the structure checks.</summary>
        private static readonly IList<XmlNode> Blocks = Body("<h1>Title</h1><h3>Skipped a level</h3><p><a href=\"a.htm\">click here</a></p>");

        private static IList<XmlNode> Body(string inner)
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.LoadXml("<html><body>" + inner + "</body></html>");
            return doc.DocumentElement.FirstChild.ChildNodes.Cast<XmlNode>().ToList();
        }

        private static readonly string[] AddedWords = { "frobnicator", "doohickey" };

        private enum Step { LintSome, TurnOff, ChangeLevel, ProjectException, TurnBackOn, AddRule, EditRule, DeleteRule, HandEditGuide, HandEditProject, GlossaryTerm, Variable, SwitchProject }

        /// <summary>The plugin's wiring over temp folders, and what the changes made so far should have led to.</summary>
        private sealed class World : IDisposable
        {
            private readonly string _temp = TempFolder();
            private readonly string _pluginDir, _userGuide, _teamGuide;
            private readonly PluginSettings _settings;
            private readonly Team _team;
            public readonly StyleEngine Long;
            public readonly Random Random;
            public readonly List<string> Log = new List<string>();
            public readonly Dictionary<Step, int> Done = new Dictionary<Step, int>();

            // What should be true now.
            private readonly string[] _projects;          // topic paths inside two docs projects
            private int _project;                         // 0 or 1, or 2 for no project
            private readonly Dictionary<string, string> _guideSettings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string>[] _projectSettings = { new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
            private readonly Dictionary<string, string> _added = new Dictionary<string, string>();   // added word → its replacement
            private readonly string[] _gadget = new string[2];                                       // per project: what "gadget" becomes
            private readonly bool[] _term = new bool[2], _variable = new bool[2];
            private string _tenant = "organization";
            private int _version;
            private List<string> _pool;                   // rule ids that fire on the texts before any change

            public World(int seed, bool teamGuide)
            {
                Random = new Random(seed);
                _pluginDir = Path.Combine(_temp, @"Program Files\Flare\Plugins\FlareAI");
                _userGuide = Path.Combine(_temp, @"AppData\FlareAI\StyleGuide");
                CopyGuide(PluginSettings.BundledGuide(_pluginDir));
                if (teamGuide)
                {
                    _teamGuide = Path.Combine(_temp, "TeamGuide");
                    CopyGuide(_teamGuide);
                }
                _settings = new PluginSettings { StyleLayers = _teamGuide ?? "" };
                _team = Team.Load(_settings.GuideRoot(_pluginDir, _userGuide), null, Writer);
                _team.SeedFrom = _settings.ReadOnlyGuide(_pluginDir);
                _team.PersonalGuide = _userGuide;
                _projects = new[] { "DocsA", "DocsB" }.Select(name =>
                {
                    var root = Path.Combine(_temp, name);
                    Write(Path.Combine(root, name + ".flprj"), "<CatapultProject />");
                    var topic = Path.Combine(root, @"Content\a.htm");
                    Write(topic, "<html><body><p>Text.</p></body></html>");
                    return topic;
                }).ToArray();
                Long = NewEngine();
            }

            private StyleEngine NewEngine()
            {
                return new StyleEngine(() => _settings.GuideRoots(_pluginDir, _userGuide), PluginSettings.BundledGuide(_pluginDir)) { PersonalGuide = _userGuide };
            }

            public void Dispose()
            {
                if (Directory.Exists(_temp)) Directory.Delete(_temp, true);
            }

            private string Project { get { return _project == 2 ? null : _projects[_project]; } }
            private string ProjectRoot(int p) { return Path.GetDirectoryName(Path.GetDirectoryName(_projects[p])); }

            private string Snapshot(StyleEngine engine)
            {
                var s = new StringBuilder();
                foreach (var h in engine.Lint(Texts, Headings, Project))
                    s.AppendLine(string.Join(" | ", new[] { "finding " + h.Index, h.Start + "+" + h.Length, h.Match, h.Replacement ?? "(no fix)", h.RuleId ?? h.Rule, h.Severity, h.Layer, h.Variable, h.Link, h.Message,
                                                            string.Join(",", h.AlsoRules.Select(r => r.Id).ToArray()) }));
                foreach (var f in engine.StructureFindings(Project, Blocks))
                    s.AppendLine(string.Join(" | ", new[] { "structure", f.RuleId ?? f.Rule, f.Severity, f.Excerpt, f.Suggestion }));
                var guide = engine.Compose(Project);   // once: Rules and IsOff each compose again on every call
                foreach (var r in guide.Items) s.AppendLine("rule | " + r.Id + " | " + r.Text + (guide.IsOff(r.Id) ? " | off" : ""));
                s.AppendLine("notice | " + engine.Notice(Project));
                return s.ToString();
            }

            public void Start()
            {
                var hits = Long.Lint(Texts, Headings, null);
                var structure = Long.StructureFindings(null, Blocks);
                _pool = hits.Where(h => h.RuleId != null).Select(h => h.RuleId)
                    .Concat(structure.Select(f => StructureCheck.IdOf(f.RuleId ?? f.Rule))).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                Assert.True(_pool.Count >= 8, "Only " + _pool.Count + " rules fire on the fixed texts: " + string.Join(", ", _pool.ToArray()));
                Assert.Contains("company:terminology/3", _pool);
                Assert.Contains(_pool, id => id.StartsWith("google:", StringComparison.Ordinal));
                Assert.Contains(structure, f => _pool.Contains(StructureCheck.IdOf(f.RuleId ?? f.Rule)));
            }

            private string Effective(string id)
            {
                string v;
                if (_project < 2 && _projectSettings[_project].TryGetValue(id, out v)) return v;
                return _guideSettings.TryGetValue(id, out v) ? v : null;
            }

            private T Pick<T>(IList<T> items) { return items[Random.Next(items.Count)]; }
            private string Level() { return Pick(new[] { "error", "warning", "suggestion" }); }

            private void Note(Step step, string what)
            {
                int n;
                Done.TryGetValue(step, out n);
                Done[step] = n + 1;
                Log.Add(step + ": " + what);
            }

            /// <summary>One change, made the way the product makes it. A step with nothing to act on does the step that gives it something.</summary>
            public void Do(Step step)
            {
                switch (step)
                {
                    case Step.LintSome:
                    {
                        var some = Enumerable.Range(0, Random.Next(1, 4)).Select(_ => Pick(Texts)).ToList();
                        Long.Lint(some, null, Project);
                        Note(step, string.Join(" / ", some.ToArray()));
                        break;
                    }
                    case Step.TurnOff:
                    case Step.ChangeLevel:
                    {
                        var id = Pick(_pool);
                        var setting = step == Step.TurnOff ? "off" : Level();
                        GuideOverrides.Set(_team, id, setting, "Fast check.");   // the Issues pane and Rules: no Invalidate
                        _guideSettings[id] = setting;
                        Note(step, id + " = " + setting);
                        break;
                    }
                    case Step.ProjectException:
                    {
                        if (_project == 2) { Do(Step.SwitchProject); if (_project == 2) _project = 0; }
                        var id = Pick(_pool);
                        var setting = Random.Next(3) == 0 ? Level() : "off";
                        // As Rules does it: the project's earlier exception for the rule goes first, then the new line.
                        foreach (var o in RuleOverrides.Read(ProjectRoot(_project), "project").Where(o => o.RuleId == id)) RuleOverrides.TurnBackOn(o, null);
                        ProjectRules.Ignore(Project, new StyleFinding { RuleId = id, Rule = id, Layer = "company", Source = "lint" }, setting, "Fast check.", Writer);
                        _projectSettings[_project][id] = setting;
                        Note(step, id + " = " + setting + " in project " + _project);
                        break;
                    }
                    case Step.TurnBackOn:
                    {
                        var places = _guideSettings.Keys.Select(id => new { id, project = -1 })
                            .Concat(Enumerable.Range(0, 2).SelectMany(p => _projectSettings[p].Keys.Select(id => new { id, project = p })))
                            .OrderBy(x => x.project).ThenBy(x => x.id, StringComparer.Ordinal).ToList();
                        if (places.Count == 0) { Do(Step.TurnOff); Do(Step.TurnBackOn); return; }
                        var at = Pick(places);
                        var rows = RuleOverrides.Read(at.project < 0 ? _team.GuideRoot : ProjectRoot(at.project), "fast check")
                            .Where(o => string.Equals(o.RuleId, at.id, StringComparison.OrdinalIgnoreCase)).ToList();
                        Assert.True(rows.Count > 0, "No row to turn back on for " + at.id);
                        foreach (var o in rows) RuleOverrides.TurnBackOn(o, at.project < 0 ? _team : null);
                        if (at.project < 0) _guideSettings.Remove(at.id);
                        else _projectSettings[at.project].Remove(at.id);
                        Note(step, at.id + (at.project < 0 ? " in the guide" : " in project " + at.project));
                        break;
                    }
                    case Step.AddRule:
                    {
                        var free = AddedWords.Where(w => !_added.ContainsKey(w)).ToList();
                        if (free.Count == 0) { Do(Step.DeleteRule); Do(Step.AddRule); return; }
                        var word = Pick(free);
                        var use = "part" + ++_version;
                        RuleSaver.Add(_team, new RuleDraft { Words = word, Use = use, Why = "Fast check." });
                        Long.Invalidate();   // the Add Rule window does
                        _added[word] = use;
                        Note(step, word + " → " + use);
                        break;
                    }
                    case Step.EditRule:
                    case Step.DeleteRule:
                    {
                        if (_added.Count == 0) { Do(Step.AddRule); Do(step); return; }
                        var word = Pick(_added.Keys.OrderBy(w => w, StringComparer.Ordinal).ToList());
                        var root = _team.GuideRoot.TrimEnd('\\') + "\\";
                        var rule = Long.Rules(null).Single(r => r.Source != null && r.Source.StartsWith(root, StringComparison.OrdinalIgnoreCase) && r.Text.Contains(word));
                        Func<GuideLayer> load = () => Long.EditableGuide(_team.GuideRoot);
                        if (step == Step.EditRule)
                        {
                            var opened = load().ReadRule(rule.Id, rule.Source, rule.Text);
                            var changed = opened.Copy();
                            changed.Use = "part" + ++_version;
                            Assert.NotNull(RuleSaver.Update(_team, load, rule.Id, rule.Source, rule.Text, opened, changed, opened.Level, false));
                            _added[word] = changed.Use;
                            Note(step, word + " → " + changed.Use);
                        }
                        else
                        {
                            Assert.NotNull(RuleSaver.Delete(load, rule.Id, rule.Source, rule.Text));
                            _added.Remove(word);
                            Note(step, word);
                        }
                        Long.Invalidate();   // the Rules window does
                        break;
                    }
                    case Step.HandEditGuide:
                    {
                        // A change that arrives from outside (a git pull, an owner on a shared folder). No Invalidate.
                        if (_teamGuide == null) { Do(Step.HandEditProject); return; }
                        var file = Path.Combine(_teamGuide, @"Content\Resources\StyleGuide\Company\Terminology.htm");
                        var next = _tenant == "organization" ? "workspace" : "organization";
                        var before = File.ReadAllText(file);
                        var after = before.Replace("<td>" + _tenant + ", " + _tenant + "s</td>", "<td>" + next + ", " + next + "s</td>");
                        Assert.NotEqual(before, after);
                        File.WriteAllText(file, after);
                        _tenant = next;
                        Note(step, "tenant → " + next);
                        break;
                    }
                    case Step.HandEditProject:
                    {
                        var p = Random.Next(2);
                        var file = Path.Combine(ProjectRoot(p), @"Content\Resources\StyleGuide\hand.htm");
                        if (_gadget[p] != null && Random.Next(3) == 0)
                        {
                            File.Delete(file);
                            _gadget[p] = null;
                        }
                        else
                        {
                            _gadget[p] = "tool" + ++_version % 10;   // often the same length as before: only the file's time differs
                            Write(file, "<html><body><h1>Ours</h1><table><tr><th>Avoid</th><th>Use</th><th>Severity</th></tr><tr><td>gadget</td><td>" + _gadget[p] + "</td><td>warning</td></tr></table></body></html>");
                        }
                        Note(step, "project " + p + ": gadget → " + (_gadget[p] ?? "(topic deleted)"));
                        break;
                    }
                    case Step.GlossaryTerm:
                    {
                        var p = Random.Next(2);
                        var file = Path.Combine(ProjectRoot(p), @"Project\Glossaries\Terms.flglo");
                        _term[p] = !_term[p];
                        if (_term[p]) Write(file, "<CatapultGlossary><GlossaryEntry><Terms><Term>Widget Hub</Term></Terms><Definition>Home.</Definition></GlossaryEntry></CatapultGlossary>");
                        else File.Delete(file);
                        Note(step, "project " + p + (_term[p] ? " adds" : " removes") + " the term Widget Hub");
                        break;
                    }
                    case Step.Variable:
                    {
                        var p = Random.Next(2);
                        var file = Path.Combine(ProjectRoot(p), @"Project\VariableSets\General.flvar");
                        _variable[p] = !_variable[p];
                        if (_variable[p]) Write(file, "<CatapultVariableSet><Variable Name=\"ProductName\">ExampleApp</Variable></CatapultVariableSet>");
                        else File.Delete(file);
                        Note(step, "project " + p + (_variable[p] ? " adds" : " removes") + " the variable ProductName");
                        break;
                    }
                    case Step.SwitchProject:
                    {
                        _project = (_project + 1 + Random.Next(2)) % 3;
                        Note(step, _project == 2 ? "no project" : "project " + _project);
                        break;
                    }
                    default: throw new InvalidOperationException(step.ToString());
                }
            }

            /// <summary>Null when the long-running engine agrees with a new one and with the changes made; else what differs.</summary>
            public string Check(out string now)
            {
                now = Snapshot(Long);
                var fresh = Snapshot(NewEngine());
                if (now != fresh)
                {
                    var a = now.Split('\n');
                    var b = fresh.Split('\n');
                    return "The long-running engine differs from a new one.\nOnly long-running:\n  " + string.Join("\n  ", a.Except(b).Take(8).ToArray()) +
                           "\nOnly new:\n  " + string.Join("\n  ", b.Except(a).Take(8).ToArray());
                }
                // A new engine can be wrong too: each change must also show (or hide) what it should.
                var hits = Long.Lint(Texts, Headings, Project);
                var structure = Long.StructureFindings(Project, Blocks);
                foreach (var id in _pool)
                {
                    var on = hits.Any(h => h.RuleIds.Contains(id)) || structure.Any(f => StructureCheck.IdOf(f.RuleId ?? f.Rule) == id);
                    var setting = Effective(id);
                    if (setting == "off" && on) return id + " is off and still fires.";
                    if (setting != "off" && !on) return id + " is " + (setting ?? "at its own level") + " and doesn't fire.";
                    var first = hits.FirstOrDefault(h => h.RuleId == id);
                    if (setting != null && setting != "off" && first != null && first.Severity != setting) return id + " should be " + setting + " and is " + first.Severity + ".";
                }
                foreach (var word in AddedWords)
                {
                    string want;
                    _added.TryGetValue(word, out want);
                    var got = hits.Where(h => h.Match == word).Select(h => h.Replacement).FirstOrDefault();
                    if (got != want) return "The added rule for " + word + " should give " + (want ?? "nothing") + " and gives " + (got ?? "nothing") + ".";
                }
                var gadget = hits.Where(h => h.Match == "gadget").Select(h => h.Replacement).FirstOrDefault();
                var wantGadget = _project == 2 ? null : _gadget[_project];
                if (gadget != wantGadget) return "gadget should give " + (wantGadget ?? "nothing") + " and gives " + (gadget ?? "nothing") + ".";
                if (hits.Any(h => h.Match == "widget hub") != (_project < 2 && _term[_project])) return "The glossary term's finding doesn't match the project's glossary.";
                if (hits.Any(h => h.Variable == "General.ProductName") != (_project < 2 && _variable[_project])) return "The variable's finding doesn't match the project's variables.";
                if (Effective("company:terminology/3") != "off" && !hits.Any(h => h.Match == "tenant" && h.Replacement == _tenant)) return "tenant should give " + _tenant + ".";
                return null;
            }
        }

        [Theory]
        [InlineData(11, true)]
        [InlineData(23, false)]
        [InlineData(37, true)]
        public void AfterAnyRunOfChanges_LintingGivesWhatANewEngineGives(int seed, bool teamGuide)
        {
            using (var world = new World(seed, teamGuide))
            {
                world.Start();
                // Each kind of step three times, in an order the seed decides.
                var kinds = (Step[])Enum.GetValues(typeof(Step));
                var steps = kinds.Concat(kinds).Concat(kinds).OrderBy(_ => world.Random.Next()).ToList();
                Assert.InRange(steps.Count, 30, 60);
                string last;
                var problem = world.Check(out last);
                Assert.True(problem == null, "Seed " + seed + ", before any step. " + problem);
                var changed = 0;
                for (var i = 0; i < steps.Count; i++)
                {
                    string now = null;
                    try
                    {
                        world.Do(steps[i]);
                        problem = world.Check(out now);
                    }
                    catch (Exception ex) { problem = ex.ToString(); }
                    Assert.True(problem == null, "Seed " + seed + ", step " + (i + 1) + ". " + problem + "\nSteps so far:\n  " +
                                                 string.Join("\n  ", world.Log.Select((s, n) => (n + 1) + ". " + s).ToArray()));
                    if (now != last) changed++;
                    last = now;
                }
                // The run must have done something: every kind of step, and many of them visible in the findings.
                foreach (var kind in kinds)
                    if (teamGuide || kind != Step.HandEditGuide) Assert.True(world.Done.ContainsKey(kind), "Seed " + seed + " never did " + kind);
                Assert.True(changed >= 15, "Seed " + seed + ": only " + changed + " steps changed what the engine gives");
            }
        }

        /// <summary>
        /// A known fault on main: the engine's stamp of the guide files leaves out Project\ConditionTagSets\Product.flcts,
        /// so a product tag added there is not seen until Flare restarts. When this test fails, the fault is fixed: delete
        /// this test and add a product tag step to the run above. Issue 639.
        /// </summary>
        [Fact]
        public void KnownFault_AProductTagAddedToAProjectIsNotSeenByARunningEngine()
        {
            var root = TempFolder();
            try
            {
                Write(Path.Combine(root, "Docs.flprj"), "<CatapultProject />");
                Write(Path.Combine(root, @"Content\Resources\StyleGuide\ours.htm"),
                      "<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body><h1>Ours</h1><table><tr><th>Avoid</th><th>Use</th><th>Severity</th></tr>" +
                      "<tr MadCap:conditions=\"Product.Payments\"><td>gizmo</td><td>device</td><td>warning</td></tr></table></body></html>");
                var texts = new[] { "Plug in the gizmo." };
                var running = new StyleEngine(new[] { Guide }, Guide);
                Assert.DoesNotContain(running.Lint(texts, null, root), h => h.Match == "gizmo");   // no Product tag set yet

                Write(Path.Combine(root, @"Project\ConditionTagSets\Product.flcts"), "<CatapultConditionTagSet><ConditionTag Name=\"Payments\" /></CatapultConditionTagSet>");

                Assert.Contains(new StyleEngine(new[] { Guide }, Guide).Lint(texts, null, root), h => h.Match == "gizmo");
                Assert.DoesNotContain(running.Lint(texts, null, root), h => h.Match == "gizmo");   // the fault
            }
            finally { Directory.Delete(root, true); }
        }

        // ---- odd input ----------------------------------------------------------------------------------------

        private sealed class Odd
        {
            public IList<string> Texts;
            public IList<int> Headings;
            public string Project;
        }

        private static Odd Of(params string[] texts) { return new Odd { Texts = texts }; }

        private static readonly Dictionary<string, Func<Odd>> OddInputs = new Dictionary<string, Func<Odd>>
        {
            { "no lines", () => Of() },
            { "one empty line", () => Of("") },
            { "a null line", () => Of(new string[] { null }) },
            { "whitespace only", () => Of("   ", "\t\t", "\r\n", "  ", "\u2028\u2029") },
            { "punctuation only", () => Of(".", "...", "!?!?", "—–-", "“”‘’", ",,,,;;;;::::") },
            { "a very long word", () => Of(new string('a', 200000)) },
            { "a very long run of spaces", () => Of("Select" + new string(' ', 100000) + "Save.") },
            { "a very long run of dots and capitals", () => Of(string.Concat(Enumerable.Repeat("A.", 20000))) },
            { "control characters", () => Of(new string(Enumerable.Range(0, 32).Select(i => (char)i).ToArray()) + "\u007f\u0085\ufeff\ufffd") },
            { "lone surrogates", () => Of("\ud800", "\udc00 and \ud800", "please\udfff note that", "a\ud83d") },
            { "right-to-left text", () => Of("\u0645\u0631\u062d\u0628\u0627 \u0628\u0627\u0644\u0639\u0627\u0644\u0645", "\u200f\u202eIn order to\u202c \u05e9\u05dc\u05d5\u05dd") },
            // A line costs about half a millisecond of lint whatever it holds, so a thousand show an empty topic of any length.
            { "a thousand empty lines", () => new Odd { Texts = Enumerable.Repeat("", 1000).ToList() } },
            { "heading numbers out of range and repeated", () => new Odd { Texts = new List<string> { "A Title", "Text." }, Headings = new[] { -1, 0, 0, 2, 99, int.MaxValue, int.MinValue } } },
            { "headings but no lines", () => new Odd { Texts = new List<string>(), Headings = new[] { 0, 1 } } },
            { "no project", () => new Odd { Texts = new List<string> { "In order to sign in." } } },
            { "an empty project path", () => new Odd { Texts = new List<string> { "In order to sign in." }, Project = "" } },
            { "a project that does not exist", () => new Odd { Texts = new List<string> { "In order to sign in." }, Project = @"Q:\no such folder\Content\topic.htm" } },
            { "a project path that is not a path", () => new Odd { Texts = new List<string> { "In order to sign in." }, Project = "<>|\"*?\0" } },
            { "regex metacharacters", () => Of(@"\ ^ $ . | ? * + ( ) [ ] { }", @"(?<name>[a-z]+){2,}\1$0$$", "((((((((((", "[[[[[[", @"C:\a\b \\server\share %TEMP% ${x} --force http://[::1]/?a=b&c=(d)") }
        };

        public static IEnumerable<object[]> OddNames() { return OddInputs.Keys.Select(k => new object[] { k }); }

        /// <summary>One engine for the whole sweep, so each input also follows the ones before it.</summary>
        private static readonly Lazy<StyleEngine> Sweep = new Lazy<StyleEngine>(() => new StyleEngine(new[] { Guide }, Guide));

        /// <summary>Runs <paramref name="work"/> on its own thread: it must finish, and without an exception.</summary>
        private static void Finishes(string name, Action work)
        {
            Exception error = null;
            var thread = new Thread(() => { try { work(); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "Odd input '" + name + "' had not finished after 20 seconds");
            Assert.True(error == null, "Odd input '" + name + "' threw: " + error);
        }

        /// <summary>Correct sentences still give nothing, and a wrong one still gives its finding.</summary>
        private static void StillLintsRight(StyleEngine engine, string after)
        {
            var correct = new[] { "Select Save.", "Open the file, and then close it.", "You can change your password on the Account page." };
            var clean = engine.Lint(correct, null, null);
            Assert.True(clean.Count == 0, "After '" + after + "', correct text gives: " + string.Join("; ", clean.Select(h => h.Match + " (" + h.RuleId + ")").ToArray()));
            var wrong = engine.Lint(new[] { "In order to sign in, select Save." }, null, null);
            Assert.True(wrong.Count == 1 && wrong[0].Match == "In order to" && wrong[0].Replacement == "To" && wrong[0].Layer == "company",
                        "After '" + after + "', the known wrong sentence gives: " + string.Join("; ", wrong.Select(h => h.Match + " → " + h.Replacement).ToArray()));
        }

        [Theory]
        [MemberData(nameof(OddNames))]
        public void OddText_NeverThrowsOrHangs_AndLintingStillWorksAfter(string name)
        {
            var input = OddInputs[name]();
            Finishes(name, () =>
            {
                var engine = Sweep.Value;
                Assert.NotNull(engine.Lint(input.Texts, input.Headings, input.Project));
                // The same text as lines that carry their context, all headings this time (short inputs: it doubles the time).
                if (input.Texts.Count <= 100) Assert.NotNull(engine.Lint(input.Texts.Select(t => LintLine.Plain(t, true)).ToList(), input.Project));
            });
            StillLintsRight(Sweep.Value, name);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   \r\n\t ")]
        [InlineData("<p></p>")]
        [InlineData("<p> </p><h1></h1><ul><li></li></ul><table><tr><td></td></tr></table>")]
        [InlineData("<h6></h6><h1></h1><h1></h1><img /><a></a>")]
        public void AnEmptyTopic_IsCheckedWithoutAnError(string body)
        {
            var path = Path.Combine(Path.GetTempPath(), "flareai-fastcheck-" + Guid.NewGuid().ToString("N") + ".htm");
            try
            {
                File.WriteAllText(path, "<html><head /><body>" + body + "</body></html>");
                Finishes("topic " + body, () =>
                {
                    var runner = new ActionRunner(null, new PromptBuilder(null), 0, Sweep.Value, null);
                    var topic = new FakeDocumentAdapter(path, true);
                    var blocks = runner.PickCheckBlocks(topic);
                    Assert.NotNull(runner.Lint(blocks));
                    Assert.NotNull(Sweep.Value.StructureFindings(null, blocks));
                });
                StillLintsRight(Sweep.Value, "topic " + body);
            }
            finally { File.Delete(path); }
        }
    }
}
