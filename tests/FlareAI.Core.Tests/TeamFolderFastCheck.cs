using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using Newtonsoft.Json;
using Xunit;

namespace FlareAI.Core.Tests
{
    [CollectionDefinition("Team folder fast check", DisableParallelization = true)]
    public class TeamFolderFastCheckCollection { }

    /// <summary>
    /// A sweep of every operation on a shared folder (the team guide, the requests and feedback folder, the guide copy)
    /// against every state such a folder can be in: missing, half there, or holding files nobody expected. Everything is
    /// local temp folders: no share, no network, no git and no model. To add an operation, add one line to
    /// <see cref="Operations"/>; a new public method that is in neither the sweep nor <see cref="NotSwept"/> fails.
    ///
    /// Each cell checks that the call returns within 20 seconds (a healthy cell takes well under one, and 20 seconds is what
    /// the product allows its one slow call, the git update check), throws only what its callers are told to expect, that a
    /// read changes nothing, that a write to a folder that isn't there or can't be written creates nothing there, that a
    /// file it couldn't understand is not written over, and that a writer who isn't an owner gets no owner rights.
    /// A change that reports success must have left what it says it wrote, and may add, change or remove only the files it
    /// declares (<see cref="Op.May"/>). Every change the product keeps for owners is run again by a writer who isn't one.
    /// </summary>
    [Collection("Team folder fast check")]
    public class TeamFolderFastCheck : IClassFixture<TeamFolderFastCheck.Cleanup>
    {
        private const int WatchdogMs = 20000;
        // The product puts no size limit on these files. 1 MB is well past any read buffer, and every cell behaves as it did at 30 MB.
        private const int HugeBytes = 1024 * 1024;
        private const string Owner = "lead@example.com", Writer = "pat@example.com";

        public enum State
        {
            Healthy, Missing, GuideMissing, FeedbackMissing, ParentMissing, FileInPlace, EmptyFolder, ExpectedFilesMissing,
            EmptyFiles, Binary, Malformed, OldVersion, Huge, OddNames, Locked, ReadOnly
        }

        private enum Kind { Read, Probe, Write }

        // What the product does when a writer who isn't an owner tries a change that is the owners' to make.
        private enum ForOthers { Anyone, Refused, Requested }

        private sealed class Op
        {
            public string Name;
            public Kind Kind;
            public string[] Covers;
            public Func<World, object> Run;
            public Action<World, object> Right;         // what a healthy folder must give
            public Type[] Throws = new Type[0];         // what callers are told to expect
            public bool MakesANewGuide;                 // Create and Share: making the folder is the point
            public bool NeedsOwner;                     // run by a writer who isn't an owner: must be refused and write nothing
            public bool OnlyHealthy;                    // takes no shared folder that the states change
            public string[] May = new string[0];        // the files a change may add, change or remove
            public Action<World, object> Wrote;         // what must be there whenever it reports success
            public Func<object, bool> Succeeded = r => true;
            public ForOthers Others;

            public Op Writes(string may, Action<World, object> wrote, Func<object, bool> succeeded = null)
            {
                May = may.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                Wrote = wrote;
                if (succeeded != null) Succeeded = succeeded;
                return this;
            }

            public Op Owners(ForOthers others) { Others = others; return this; }

            public Op ByANonOwner()
            {
                var o = (Op)MemberwiseClone();
                o.Name += " by a non-owner";
                o.NeedsOwner = true;
                if (Others == ForOthers.Refused) { o.May = new string[0]; o.Wrote = null; }
                else o.May = new[] { NewRequest };
                return o;
            }
        }

        private static readonly Type[] WriteErrors = { typeof(GuideWriteException), typeof(UnauthorizedAccessException), typeof(InvalidOperationException), typeof(ArgumentException) };

        public sealed class Cleanup : IDisposable
        {
            public void Dispose() { World.DeleteAll(); }
        }

        // ---- the sweep ----------------------------------------------------------------------------------------------

        private static Op Read(string name, string covers, Func<World, object> run, Action<World, object> right) { return New(Kind.Read, name, covers, run, right); }
        private static Op Probe(string name, string covers, Func<World, object> run, Action<World, object> right) { return New(Kind.Probe, name, covers, run, right); }
        private static Op Change(string name, string covers, Func<World, object> run, Action<World, object> right) { var o = New(Kind.Write, name, covers, run, right); o.Throws = WriteErrors; return o; }

        private static Op New(Kind kind, string name, string covers, Func<World, object> run, Action<World, object> right)
        {
            return new Op { Kind = kind, Name = name, Covers = covers.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), Run = run, Right = right };
        }

        private const string Style = @"{guide}\Content\Resources\StyleGuide\";
        // A guide with no project file keeps its topics at the top of the folder.
        private const string Changes = Style + @"Company\Google-overrides.htm {guide}\Company\Google-overrides.htm";
        private const string Voice = Style + @"Company\Voice.htm";
        private const string Added = Style + @"From-our-content.htm {guide}\From-our-content.htm";
        private const string NewRequest = @"{feedback}\requests\r-????????-??????-??????.json";
        private const string Decision = @"{feedback}\requests\r-1.decision.json";

        private static readonly List<Op> Operations = Build();

        private static List<Op> Build()
        {
            var ops = new List<Op>
            {
                // ---- reading the team guide
                Read("Team.Load", "Team.Load Team.ReadAttribution", w => w.Team(Writer),
                     (w, r) => { var t = (Team)r; Assert.True(t.IsStrict); Assert.False(t.IsOwner); Assert.True(t.ShareNames); Assert.Equal(new[] { Owner }, t.Owners.ToArray()); }),
                Probe("Team permissions", "Team.Recheck Team.IsOwnFile Team.EnsureOwner", w => { var t = w.Team(Writer); t.Recheck(); var n = t.AccessNotice + t.OwnerNames; t.IsOwnFile(w.TopicFile); return new object[] { t.ChangesNeedRequest, t.IsOwner }; },
                      (w, r) => { Assert.True((bool)((object[])r)[0]); Assert.False((bool)((object[])r)[1]); }),
                Probe("Team.ProbeGuide", "Team.ProbeGuide GuideAccess.CanWrite FolderAccess.CanWrite", w => { string why; var t = w.Team(Owner); t.ProbeGuide(); GuideAccess.CanWrite(w.Guide, out why); return new object[] { t.CanWriteGuide, FolderAccess.CanWrite(w.Guide) }; },
                      (w, r) => { Assert.True((bool)((object[])r)[0]); Assert.True((bool)((object[])r)[1]); }),
                Read("Team.WritableGuide", "Team.WritableGuide", w => w.Team(Owner).WritableGuide(), (w, r) => Assert.Equal(w.Guide, (string)r)),
                Read("Team.CommitHint", "Team.IsUnderSourceControl Team.CommitHint", w => Team.CommitHint(w.Guide), (w, r) => Assert.NotEqual("", (string)r)),
                Probe("GuideFolderCheck.Check", "GuideFolderCheck.Check GuideFolderCheck.HasGoogleLayer", w => { GuideFolderCheck.HasGoogleLayer(w.Guide); return GuideFolderCheck.Check(w.Guide, Writer); },
                      (w, r) => { var s = (GuideFolderStatus)r; Assert.True(s.Ok, s.Message); Assert.True(s.Rules > 0); Assert.False(s.CanChangeRules); }),
                Probe("GuideInUse.Describe", "GuideInUse.Describe", w => GuideInUse.Describe(w.Guide, Writer, w.Copies),
                      (w, r) => { var i = (GuideInUseInfo)r; Assert.Equal(GuideState.InUse, i.State); Assert.Equal("Acme guide", i.Name); Assert.NotNull(i.Line); }),
                Read("GuideSettings.Read", "GuideSettings.Read GuideSettings.DisplayName", w => new object[] { GuideSettings.Read(w.Guide), GuideSettings.DisplayName(w.Guide) },
                     (w, r) => Assert.Equal("Acme guide", (string)((object[])r)[1])),
                Read("GuideLayer.Load", "GuideLayer.Load GuideLayer.LoadOverrides", w => { GuideLayer.LoadOverrides(w.Guide, "x"); return GuideLayer.Load(w.Guide); },
                     (w, r) => { var l = (GuideLayer)r; Assert.True(l.Items.Count >= 2); Assert.Empty(l.Problems); }),
                Read("StyleEngine.Compose", "StyleEngine.Compose StyleEngine.EditableGuide", w => { var e = w.Engine(); e.EditableGuide(w.Guide); return e.Lint(new[] { "We frobnicate it." }, null, null); },
                     (w, r) => Assert.Single((IList<LintHit>)r)),
                Change("StyleEngine.AssignKeys", "StyleEngine.AssignKeys", w => w.Engine().AssignKeys(), (w, r) => Assert.Equal(0, (int)r))   // every rule here has its key already
                    .Writes(Voice, null),                                                                            // an older guide's don't
                Read("GuideOverrides.Read", "GuideOverrides.Read", w => Directory.Exists(w.Guide) ? GuideOverrides.Read(w.Guide) : new List<RuleOverride>(),
                     (w, r) => Assert.Single((List<RuleOverride>)r)),
                Read("RuleOverrides.Read", "RuleOverrides.Read RuleOverrides.ReadIni RuleOverrides.InEffect", w => { RuleOverrides.InEffect(new[] { w.Guide }, g => false, g => "Team"); return RuleOverrides.Read(w.Guide, "Team"); },
                     (w, r) => Assert.Equal(2, ((List<RuleOverride>)r).Count)),

                Read("Routing.WithTeamFile", "Routing.WithTeamFile", w => new Routing().WithTeamFile(w.Guide), (w, r) => Assert.Equal("block", ((Routing)r).ReviewUnit)),
                Read("GuideSeed checks", "GuideSeed.IsSeeded GuideSeed.IsPersonal", w => new[] { GuideSeed.IsSeeded(w.Guide), GuideSeed.IsPersonal(w.Guide) },
                     (w, r) => Assert.Equal(new[] { true, false }, (bool[])r)),

                // ---- changing the team guide
                Change("GuideOverrides.Set", "GuideOverrides.Set", w => GuideOverrides.Set(w.Acting(), "company:voice/k1", "off", "why"),
                       (w, r) => Assert.Contains("company:voice/k1", File.ReadAllText((string)r)))
                    .Writes(Changes, (w, r) => Assert.Contains("company:voice/k1", File.ReadAllText((string)r))).Owners(ForOthers.Refused),
                Change("RuleOverrides.TurnBackOn row", "RuleOverrides.TurnBackOn", w => RuleOverrides.TurnBackOn(w.HeldRow, w.Acting()),
                       (w, r) => Assert.DoesNotContain("google:quotation-marks/2", File.ReadAllText((string)r)))
                    .Writes(Changes, (w, r) => Assert.DoesNotContain("google:quotation-marks/2", File.ReadAllText((string)r))).Owners(ForOthers.Refused),
                Change("RuleOverrides.TurnBackOn line", "RuleOverrides.TurnBackOn", w => RuleOverrides.TurnBackOn(w.HeldLine, w.Acting()),
                       (w, r) => Assert.DoesNotContain("google:lists/1", File.ReadAllText((string)r)))
                    .Writes(Style + "overrides.ini", (w, r) => Assert.DoesNotContain("google:lists/1", File.ReadAllText((string)r))).Owners(ForOthers.Refused),
                Change("RuleSaver.Add", "RuleSaver.Add RuleSaver.TopicOf", w => RuleSaver.Add(w.Acting(), Draft()),
                       (w, r) => Assert.Contains("zorp", File.ReadAllText(((RuleSaveResult)r).Topic)))
                    .Writes(Added + " " + NewRequest, (w, r) =>
                    {
                        var saved = (RuleSaveResult)r;
                        if (saved.Request == null) Assert.Contains("zorp", File.ReadAllText(saved.Topic));
                        else Assert.True(File.Exists(Path.Combine(w.Requests, saved.Request.Id + ".json")));
                    }, r => ((RuleSaveResult)r).Problem == null).Owners(ForOthers.Requested),
                Change("RuleSaver.Update", "RuleSaver.Update GuideLayer.ReadRule GuideLayer.UpdateRule", w =>
                       {
                           var changed = w.HeldDraft.Copy(); changed.Text = "Say admins.";
                           return RuleSaver.Update(w.Acting(), () => w.Engine().EditableGuide(w.Guide), w.HeldRule.Id, w.ProseFile, w.HeldRule.Text, w.HeldDraft, changed, w.HeldDraft.Level, false);
                       }, (w, r) => Assert.Contains("Say admins.", File.ReadAllText(w.ProseFile)))
                    .Writes(Voice, (w, r) => Assert.Contains("Say admins.", File.ReadAllText((string)r)), r => r != null),
                Change("RuleSaver.Delete", "RuleSaver.Delete GuideLayer.DeleteRule", w => RuleSaver.Delete(() => w.Engine().EditableGuide(w.Guide), w.HeldRule.Id, w.ProseFile, w.HeldRule.Text),
                       (w, r) => Assert.DoesNotContain("administrators", File.ReadAllText(w.ProseFile)))
                    .Writes(Voice, (w, r) => Assert.DoesNotContain("administrators", File.ReadAllText((string)r)), r => r != null),
                Change("GuideBuilder.AddToGuide", "GuideBuilder.AddToGuide", w => { int n; var topic = GuideBuilder.AddToGuide(w.Acting(), new[] { Draft().ToCandidate() }, out n); return new object[] { topic, n }; },
                       (w, r) => Assert.Equal(1, (int)((object[])r)[1]))
                    .Writes(Added, (w, r) => Assert.Contains("zorp", File.ReadAllText((string)((object[])r)[0])), r => (int)((object[])r)[1] > 0),
                Change("RuleChanges.Change", "RuleChanges.Change RuleChanges.NeedsRequest RuleChanges.WillRequest", w =>
                       {
                           var t = w.Acting();
                           RuleChanges.WillRequest(t, w.HeldCatalogRule, false);
                           return RuleChanges.Change(t, w.HeldCatalogRule, new RuleSettingChoice { ForTeam = true, Setting = "off", Reason = "why" }, null, w.ProjectTopic);
                       }, (w, r) => { var c = (RuleChangeResult)r; Assert.False(c.Requested); Assert.True(File.Exists(c.File)); })
                    .Writes(Changes + " " + NewRequest, ChangeIsThere, r => ((RuleChangeResult)r).Problem == null).Owners(ForOthers.Requested),
                Change("RuleChanges.Restore", "RuleChanges.Restore", w => RuleChanges.Restore(w.Acting(), w.HeldChangedRule, "why"),
                       (w, r) => Assert.Single(((RuleChangeResult)r).Changed))
                    .Writes(Changes + " " + NewRequest, ChangeIsThere, r => ((RuleChangeResult)r).Problem == null).Owners(ForOthers.Requested),
                Probe("GuideProject.Locked", "GuideProject.Locked GuideProject.OwnersText", w => { var t = w.Team(Owner); GuideProject.OwnersText(t); return GuideProject.Locked(t); },
                      (w, r) => Assert.Null(r)),
                Change("GuideProject.SaveSettings", "GuideProject.SaveSettings", w => { GuideProject.SaveSettings(w.Acting(), "New name", true, new List<string> { Owner }, w.HeldOwnersText); return null; },
                       (w, r) => Assert.Equal("New name", GuideSettings.Read(w.Guide).Name))
                    .Writes(@"{guide}\FlareAI\guide.txt {guide}\FlareAI\owners.txt", (w, r) => Assert.Equal("New name", GuideSettings.Read(w.Guide).Name)).Owners(ForOthers.Refused),
                Read("GuideProject.Problem", "GuideProject.Problem", w => GuideProject.Problem("Team", w.Guide), (w, r) => Assert.Equal("Choose an empty folder.", (string)r)),
                Change("GuideProject.Create", "GuideProject.Create", w => { GuideProject.Create(w.Template, w.Guide, "Team"); return null; }, null),
                Change("GuideProject.Share", "GuideProject.Share", w => GuideProject.Share(w.Template, w.Bundled, w.Personal, w.Guide, "Team"), null),

                // ---- requests
                Read("GuideRequests.Load", "GuideRequests.Load GuideRequests.IsMine", w => { var t = w.Team(Writer); var all = GuideRequests.Load(t); foreach (var r in all) GuideRequests.IsMine(t, r); return all; },
                     (w, r) => Assert.Equal(new[] { "r-1", "r-2", "r-3" }, ((List<GuideRequest>)r).Select(x => x.Id).OrderBy(x => x).ToArray())),
                Change("GuideRequests.Check", "GuideRequests.Check", w => GuideRequests.Check(w.Team(Writer)),
                       (w, r) => { Assert.NotEmpty(((RequestCheck)r).Notices); Assert.True(File.Exists(Path.Combine(w.Requests, "r-3.json"))); })
                    .Writes(@"{feedback}\requests\r-3.json {project}\Content\Resources\StyleGuide\overrides.ini", (w, r) =>
                    {
                        // The waiting request leaves the outbox only once it is in the shared folder.
                        if (!File.Exists(Path.Combine(w.Local, @"requests-outbox\r-3.json"))) Assert.True(File.Exists(Path.Combine(w.Requests, "r-3.json")));
                    }),
                Change("GuideRequests.Send", "GuideRequests.Send", w => { string why; var sent = GuideRequests.Send(w.Team(Writer), Request("r-9", RequestKinds.TurnOff), out why); return sent; },
                       (w, r) => { Assert.True((bool)r); Assert.True(File.Exists(Path.Combine(w.Requests, "r-9.json"))); })
                    .Writes(@"{feedback}\requests\r-9.json", (w, r) => Assert.True(File.Exists(Path.Combine(w.Requests, "r-9.json"))), r => (bool)r),
                Change("GuideRequests.Approve level", "GuideRequests.Approve GuideRequests.ApplyToGuide", w => Approve(w, Request("r-1", RequestKinds.TurnOff)), Decided)
                    .Writes(Decision + " " + Changes, Applied("Google-overrides.htm", (w, t) => Assert.Contains("company:voice/k1", t)), r => r == null).Owners(ForOthers.Refused),
                Change("GuideRequests.Approve turn on", "GuideRequests.ApplyToGuide", w => { var q = Request("r-1", RequestKinds.TurnOn); q.RuleId = "google:quotation-marks/2"; return Approve(w, q); }, Decided)
                    .Writes(Decision + " " + Changes, Applied("Google-overrides.htm", (w, t) => Assert.DoesNotContain(GuideOverrides.Read(w.Guide), o => o.RuleId == "google:quotation-marks/2" && o.Setting == "off")), r => r == null).Owners(ForOthers.Refused),
                Change("GuideRequests.Approve wording", "GuideRequests.ApplyToGuide GuideRequests.Reword", w => { var q = Request("r-1", RequestKinds.Wording); q.RuleId = w.HeldRule.Id; q.Wording = "Say admins."; return Approve(w, q); }, Decided)
                    .Writes(Decision + " " + Voice, Applied("Voice.htm", (w, t) => Assert.Contains("Say admins.", t)), r => r == null).Owners(ForOthers.Refused),
                Change("GuideRequests.Approve new rule", "GuideRequests.ApplyToGuide", w => { var q = Request("r-1", RequestKinds.AddRule); q.Candidate = Draft().ToCandidate(); return Approve(w, q); }, Decided)
                    .Writes(Decision + " " + Added, Applied("From-our-content.htm", (w, t) => Assert.Contains("zorp", t)), r => r == null).Owners(ForOthers.Refused),
                Change("GuideRequests.Decline", "GuideRequests.Decline", w => GuideRequests.Decline(w.Acting(), Request("r-1", RequestKinds.TurnOff), "no"), Decided)
                    .Writes(Decision, Decided, r => r == null).Owners(ForOthers.Refused),
                Change("GuideRequests.Withdraw", "GuideRequests.Withdraw", w => GuideRequests.Withdraw(w.Team(Writer), Request("r-1", RequestKinds.TurnOff)), Decided)
                    .Writes(Decision, Decided, r => r == null),
                Change("FeedbackLog.Record", "FeedbackLog.Record", w => { Core.Actions.Team.Current = w.Team(Writer); return FeedbackLog.Record(new StyleFinding { Source = "lint", Rule = "terms", Excerpt = "x" }, "a.htm", "rejected"); },
                       (w, r) => { Assert.Null(r); Assert.True(File.Exists(Path.Combine(w.Feedback, "pat_example.com.jsonl"))); })
                    // The writer's own file only: named for them, or by this machine's id when the guide asks for no names.
                    .Writes(@"{feedback}\pat_example.com.jsonl {feedback}\writer-????????????.jsonl",
                            (w, r) => Assert.Contains(Directory.GetFiles(w.Feedback, "*.jsonl").Where(f => Path.GetFileName(f) != "writer-aaa.jsonl"),
                                                       f => File.ReadAllText(f).Contains("\"terms\"")), r => r == null),   // not the other writer's
                Read("FeedbackStats.Load", "FeedbackStats.Load FeedbackStats.FilesIn", w => FeedbackStats.Load(FeedbackStats.FilesIn(w.Feedback)), (w, r) => Assert.Equal(2, ((List<Decision>)r).Count)),

                // ---- the saved copy and the update check
                Read("GuideCopy.Refresh", "GuideCopy.Refresh GuideCopy.Find", w => { w.Copies.Refresh(w.Guide); return w.Copies.Find(w.Guide); },
                     (w, r) => Assert.True(File.Exists(Path.Combine(((GuideCopyInfo)r).Path, "Guide.flprj")))),
                Read("GuideCopy.Stamp", "GuideCopy.Stamp", w => GuideCopy.Stamp(w.Guide), (w, r) => Assert.NotNull(r)),
                Read("GuideCopy.Prune", "GuideCopy.Prune", w => { w.Copies.Prune(new[] { w.Guide }); return w.Copies.Find(w.Guide); }, (w, r) => Assert.NotNull(r)),
                Read("GuideClone.Read", "GuideClone.Read", w => GuideClone.Read(w.Guide), (w, r) => Assert.Equal(GuideCheckProblem.None, ((GuideClone)r).Problem)),
                Read("GuideUpdateCheck.Run", "GuideUpdateCheck.Run", w => GuideUpdateCheck.Run(w.Guide, FakeGit), (w, r) => Assert.True(((GuideStatus)r).Changed)),
                Read("GuideUpdates.Refresh", "GuideUpdates.Refresh", w => { var t = w.Team(Writer); GuideUpdates.Refresh(t, FakeGit, a => a()); return t.Status; }, (w, r) => Assert.True(((GuideStatus)r).Changed)),
            };

            // Copy.Stamp says it throws when the guide can't be listed.
            ops.Single(o => o.Name == "GuideCopy.Stamp").Throws = new[] { typeof(IOException), typeof(DirectoryNotFoundException), typeof(UnauthorizedAccessException) };
            foreach (var name in new[] { "GuideProject.Create", "GuideProject.Share" })
            {
                var o = ops.Single(x => x.Name == name);
                o.MakesANewGuide = true;
                o.Writes(@"{guide}\StyleGuide.flprj {guide}\FlareAI\guide.txt " + Style + "About.htm", (w, r) => Assert.True(File.Exists(Path.Combine(w.Guide, "StyleGuide.flprj"))));
            }
            var created = Change("Create in a new folder", "GuideProject.Create", w => { GuideProject.Create(w.Template, w.NewGuide, "Team"); return null; },
                                 (w, r) => Assert.True(File.Exists(Path.Combine(w.NewGuide, "StyleGuide.flprj"))));
            var sharedNew = Change("Share into a new folder", "GuideProject.Share", w => GuideProject.Share(w.Template, w.Bundled, w.Personal, w.NewGuide, "Team"),
                                   (w, r) => Assert.True(File.Exists(Path.Combine(w.NewGuide, "StyleGuide.flprj"))));
            created.OnlyHealthy = sharedNew.OnlyHealthy = true;
            foreach (var o in new[] { created, sharedNew }) o.Writes(@"{new}\**", (w, r) => Assert.True(File.Exists(Path.Combine(w.NewGuide, "StyleGuide.flprj"))));
            ops.Add(created);
            ops.Add(sharedNew);

            // A writer who isn't an owner: refused, or the change goes to the owners as a request and the guide is left alone.
            ops.AddRange(ops.Where(o => o.Others != ForOthers.Anyone).Select(o => o.ByANonOwner()).ToList());

            // Ids that are not safe file names must be refused and write nothing.
            const string bad = @"..\..\outside";
            ops.Add(Change("Send with a bad id", "GuideRequests.Send GuideRequests.IsValidId", w => { string why; return GuideRequests.Send(w.Team(Writer), Request(bad, RequestKinds.TurnOff), out why); }, null));
            ops.Add(Change("Approve with a bad id", "GuideRequests.Approve", w => Approve(w, Request(bad, RequestKinds.TurnOff)), null));
            ops.Add(Change("Decline with a bad id", "GuideRequests.Decline", w => GuideRequests.Decline(w.Acting(), Request(bad, RequestKinds.TurnOff), "no"), null));
            ops.Add(Change("Withdraw with a bad id", "GuideRequests.Withdraw", w => GuideRequests.Withdraw(w.Team(Writer), Request(bad, RequestKinds.TurnOff)), null));
            return ops;
        }

        /// <summary>The classes whose public methods must each be swept or named here.</summary>
        private static readonly Type[] Swept =
        {
            typeof(Team), typeof(GuideAccess), typeof(FolderAccess), typeof(GuideFolderCheck), typeof(GuideInUse), typeof(GuideSettings),
            typeof(GuideProject), typeof(GuideOverrides), typeof(RuleOverrides), typeof(GuideRequests), typeof(FeedbackStats), typeof(FeedbackLog),
            typeof(RuleSaver), typeof(RuleChanges), typeof(GuideCopy), typeof(GuideClone), typeof(GuideUpdateCheck), typeof(GuideUpdates),
            typeof(GuideSeed), typeof(Routing)
        };

        private static readonly Dictionary<string, string> NotSwept = new Dictionary<string, string>
        {
            { "Team.AnonymousId", "the writer's own data folder" },
            { "GuideInUse.Line", "words only" }, { "GuideInUse.Lines", "words only" },
            { "GuideSettings.IsReserved", "words only" }, { "GuideSettings.CleanName", "words only" },
            { "GuideSettings.Save", "swept through SaveSettings, Create and Share, which guard the folder" },
            { "GuideProject.Template", "a path in the plugin folder" }, { "GuideProject.FullFolder", "a path only" },
            { "GuideProject.NameProblem", "words only" }, { "GuideProject.ParseOwners", "words only" }, { "GuideProject.OwnersProblem", "a list only" },
            { "GuideProject.SetAside", "the writer's own guide; swept through Share" },
            { "GuideOverrides.Remove", "swept through TurnBackOn" },
            { "RuleOverrides.WithRequest", "words only" }, { "RuleOverrides.MetaLine", "words only" },
            { "GuideRequests.Folder", "a path only" }, { "GuideRequests.New", "no folder" }, { "GuideRequests.RuleDetails", "no folder" },
            { "GuideRequests.HoldRule", "no folder" }, { "GuideRequests.NeedsCheck", "no folder" },
            { "GuideRequests.ApplyProjectException", "writes the writer's project; swept through Check" },
            { "FeedbackStats.Anonymize", "a list only" }, { "FeedbackStats.Analyze", "a list only" }, { "FeedbackStats.WriterCount", "words only" },
            { "FeedbackLog.WordingHash", "words only" },
            { "RuleChanges.IsFromCopy", "a path only" }, { "RuleChanges.KindFor", "words only" }, { "RuleChanges.RuleRequest", "no folder" },
            { "RuleChanges.TurnOnRequest", "no folder" }, { "RuleChanges.Send", "swept as GuideRequests.Send" }, { "RuleChanges.ProjectName", "a path only" },
            { "RuleChanges.CompanionsOf", "a list only" }, { "RuleChanges.TwinsOf", "a list only" },
            { "GuideCopy.PathFor", "a path only" }, { "GuideCopy.IsCopy", "a path only" }, { "GuideCopy.IsLinkTag", "a number only" },
            { "GuideCopy.RefreshInBackground", "Refresh on the thread pool; Refresh is swept" },
            { "GuideClone.IsBranchRef", "words only" }, { "GuideClone.ParseConfig", "words only" }, { "GuideClone.IsBehind", "swept through GuideUpdateCheck.Run" },
            { "GuideUpdateCheck.Arguments", "words only" },
            { "GuideSeed.Ensure", "makes the writer's own guide from the bundled one; no shared folder" },
            { "GuideSeed.Upgrade", "rewrites the writer's own guide; no shared folder" },
            { "Routing.CacheFor", "no folder" }, { "Routing.For", "no folder" }, { "Routing.Tier", "no folder" }, { "Routing.TeamSets", "no folder" },
            { "Routing.Describe", "words only" }, { "Routing.IsModelName", "words only" }, { "Routing.IsGatewayModelName", "words only" },
        };

        // Who may change the guide is checked where there is a guide folder to read.
        private static readonly State[] NoGuideFolder = { State.Missing, State.GuideMissing, State.ParentMissing, State.FileInPlace };

        // With no owners list anyone may change the guide, so a non-owner's cell there is the owner's cell again.
        private static readonly State[] NoOwnersList = { State.EmptyFolder, State.ExpectedFilesMissing, State.EmptyFiles };

        // ---- cells that are known to misbehave ------------------------------------------------------------------------

        // The faults below are tracked in issue 640.
        private static readonly Dictionary<string, string> Known = KnownCases();

        private static Dictionary<string, string> KnownCases()
        {
            var known = new Dictionary<string, string>();

            // A glossary.json that is empty or not JSON stops every check, instead of being reported as a guide problem.
            Add(known, "threw JsonReaderException", "GuideLayer.Load", State.EmptyFiles, State.Binary, State.Malformed);
            Add(known, "threw JsonReaderException", "RuleSaver.Delete", State.EmptyFiles, State.Binary, State.Malformed);
            Add(known, "threw JsonReaderException", "RuleSaver.Update", State.EmptyFiles, State.Binary, State.Malformed);
            Add(known, "threw JsonReaderException", "StyleEngine.AssignKeys", State.EmptyFiles, State.Binary, State.Malformed);
            Add(known, "threw JsonReaderException", "StyleEngine.Compose", State.EmptyFiles, State.Binary, State.Malformed);

            // A settings file another program holds open (layer.txt, overrides.ini) stops the read with a raw IOException.
            Add(known, "threw IOException", "GuideLayer.Load", State.Locked);
            Add(known, "threw IOException", "RuleOverrides.Read", State.Locked);
            Add(known, "threw IOException", "RuleSaver.Delete", State.Locked);
            Add(known, "threw IOException", "RuleSaver.Update", State.Locked);
            Add(known, "threw IOException", "StyleEngine.AssignKeys", State.Locked);
            Add(known, "threw IOException", "StyleEngine.Compose", State.Locked);

            // Saving or deleting a rule makes the topic's lock file before looking for the topic, so a guide folder that has gone
            // missing is made again (the fault of commit 2af19a2d, on another path).
            Add(known, "made files where the folder is missing", "RuleSaver.Delete", State.Missing, State.ParentMissing);
            Add(known, "made files where the guide is missing", "RuleSaver.Delete", State.GuideMissing);
            Add(known, "threw IOException", "RuleSaver.Delete", State.FileInPlace);
            Add(known, "made files where the folder is missing", "RuleSaver.Update", State.Missing, State.ParentMissing);
            Add(known, "made files where the guide is missing", "RuleSaver.Update", State.GuideMissing);
            Add(known, "threw IOException", "RuleSaver.Update", State.FileInPlace);

            // A changes topic that isn't well-formed (a sync conflict) is replaced by a new one, losing its rows.
            Add(known, "wrote over a file it could not read", "GuideOverrides.Set", State.Malformed);
            Add(known, "wrote over a file it could not read", "GuideRequests.Approve level", State.Malformed);
            Add(known, "wrote over a file it could not read", "GuideRequests.Approve turn on", State.Malformed);
            Add(known, "wrote over a file it could not read", "RuleChanges.Change", State.Malformed);

            // A requests or feedback folder that has gone missing is made again, and the writer is told it was sent.
            Add(known, "made files where the feedback folder is missing", "FeedbackLog.Record", State.FeedbackMissing);
            Add(known, "made files where the folder is missing", "FeedbackLog.Record", State.Missing, State.ParentMissing);
            Add(known, "made files where the feedback folder is missing", "GuideRequests.Approve level", State.FeedbackMissing);
            Add(known, "made files where the folder is missing", "GuideRequests.Approve level", State.Missing, State.ParentMissing);
            Add(known, "made files where the feedback folder is missing", "GuideRequests.Approve new rule", State.FeedbackMissing);
            Add(known, "made files where the folder is missing", "GuideRequests.Approve new rule", State.Missing, State.ParentMissing);
            Add(known, "made files where the feedback folder is missing", "GuideRequests.Approve turn on", State.FeedbackMissing);
            Add(known, "made files where the folder is missing", "GuideRequests.Approve turn on", State.Missing, State.ParentMissing);
            Add(known, "made files where the feedback folder is missing", "GuideRequests.Approve wording", State.FeedbackMissing);
            Add(known, "made files where the folder is missing", "GuideRequests.Approve wording", State.Missing, State.ParentMissing);
            Add(known, "made files where the feedback folder is missing", "GuideRequests.Check", State.FeedbackMissing);
            Add(known, "made files where the feedback folder is missing", "GuideRequests.Decline", State.FeedbackMissing);
            Add(known, "made files where the folder is missing", "GuideRequests.Decline", State.Missing, State.ParentMissing);
            Add(known, "made files where the feedback folder is missing", "GuideRequests.Send", State.FeedbackMissing);
            Add(known, "made files where the folder is missing", "GuideRequests.Send", State.Missing, State.ParentMissing);
            Add(known, "made files where the feedback folder is missing", "GuideRequests.Withdraw", State.FeedbackMissing);
            Add(known, "made files where the folder is missing", "GuideRequests.Withdraw", State.Missing, State.ParentMissing);

            Add(known, "made files where the feedback folder is missing", "RuleSaver.Add by a non-owner", State.FeedbackMissing);
            Add(known, "made files where the feedback folder is missing", "RuleChanges.Change by a non-owner", State.FeedbackMissing);
            Add(known, "made files where the feedback folder is missing", "RuleChanges.Restore by a non-owner", State.FeedbackMissing);

            // Turning a rule back on when its file is gone or broken gives a raw file or XML error, not GuideWriteException.
            Add(known, "threw DirectoryNotFoundException", "RuleChanges.Restore", State.Missing, State.GuideMissing, State.ParentMissing, State.FileInPlace, State.EmptyFolder);
            Add(known, "threw FileNotFoundException", "RuleChanges.Restore", State.ExpectedFilesMissing);
            Add(known, "threw XmlException", "RuleChanges.Restore", State.EmptyFiles, State.Malformed);
            Add(known, "threw DirectoryNotFoundException", "RuleOverrides.TurnBackOn line", State.Missing, State.GuideMissing, State.ParentMissing, State.FileInPlace, State.EmptyFolder);
            Add(known, "threw FileNotFoundException", "RuleOverrides.TurnBackOn line", State.ExpectedFilesMissing);
            Add(known, "threw DirectoryNotFoundException", "RuleOverrides.TurnBackOn row", State.Missing, State.GuideMissing, State.ParentMissing, State.FileInPlace, State.EmptyFolder);
            Add(known, "threw FileNotFoundException", "RuleOverrides.TurnBackOn row", State.ExpectedFilesMissing);
            Add(known, "threw XmlException", "RuleOverrides.TurnBackOn row", State.EmptyFiles, State.Malformed);

            // A request decision gives a raw IOException or XmlException when a file is where the folder was or the topic is broken.
            Add(known, "threw IOException", "GuideRequests.Approve level", State.FileInPlace);
            Add(known, "threw IOException", "GuideRequests.Approve new rule", State.FileInPlace);
            Add(known, "threw IOException", "GuideRequests.Approve turn on", State.FileInPlace);
            Add(known, "threw IOException", "GuideRequests.Approve wording", State.FileInPlace);
            Add(known, "threw XmlException", "GuideRequests.Approve wording", State.EmptyFiles, State.Malformed);
            Add(known, "threw IOException", "GuideRequests.Decline", State.FileInPlace);
            Add(known, "threw IOException", "GuideRequests.Withdraw", State.FileInPlace);
            return known;
        }

        private static void Add(Dictionary<string, string> known, string fault, string operation, params State[] states)
        {
            foreach (var state in states) known.Add(operation + " | " + state, fault);
        }

        // Also not swept, because a read-only topic makes each wait five seconds or more for its lock before refusing.
        private static readonly string[] LockWaits = { "RuleSaver.Update", "RuleSaver.Delete", "GuideBuilder.AddToGuide" };

        public static IEnumerable<object[]> Cells()
        {
            return Operations.SelectMany(o => Enum.GetValues(typeof(State)).Cast<State>().Where(s => !o.OnlyHealthy || s == State.Healthy)
                                              .Where(s => !(s == State.ReadOnly && LockWaits.Contains(o.Name)))
                                              .Where(s => !(o.NeedsOwner && (NoGuideFolder.Contains(s) || NoOwnersList.Contains(s))))
                                              .Select(s => new object[] { o.Name, s }));
        }

        [Fact]
        public void TheSweepListsEveryPublicOperation()
        {
            Assert.NotEmpty(Operations);
            Assert.Equal(Operations.Count, Operations.Select(o => o.Name).Distinct().Count());
            var covered = new HashSet<string>(Operations.SelectMany(o => o.Covers));
            var methods = new HashSet<string>(Swept.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName).Select(m => t.Name + "." + m.Name)));
            Assert.NotEmpty(methods);
            Assert.Equal(new string[0], methods.Where(m => !covered.Contains(m) && !NotSwept.ContainsKey(m)).OrderBy(m => m).ToArray());
            Assert.Equal(new string[0], NotSwept.Keys.Where(m => !methods.Contains(m) || covered.Contains(m)).OrderBy(m => m).ToArray());
            Assert.Equal(new string[0], Known.Keys.Where(k => !Cells().Any(c => c[0] + " | " + c[1] == k)).ToArray());
        }

        [Theory]
        [MemberData(nameof(Cells))]
        public void Cell(string operation, State state)
        {
            var op = Operations.Single(o => o.Name == operation);
            var oldRoot = Paths.Root;
            var oldId = Core.Actions.Team.AnonymousIdPath;
            var oldPersonal = FeedbackLog.PersonalPath;
            var oldCurrent = Core.Actions.Team.Current;
            string fault, detail;
            var w = World.For(state);
            try
            {
                Paths.Root = w.Local;
                Core.Actions.Team.AnonymousIdPath = Path.Combine(w.Local, "writer-id.txt");
                FeedbackLog.PersonalPath = Path.Combine(w.Local, "feedback.jsonl");
                w.Ready();
                w.As = op.NeedsOwner ? Writer : Owner;
                fault = Evaluate(op, w, state, out detail);
                w.Restore();
            }
            finally
            {
                Paths.Root = oldRoot;
                Core.Actions.Team.AnonymousIdPath = oldId;
                FeedbackLog.PersonalPath = oldPersonal;
                Core.Actions.Team.Current = oldCurrent;
            }
            string known;
            if (Known.TryGetValue(operation + " | " + state, out known))
                Assert.True(fault == known, "Known case \"" + operation + " | " + state + "\" (tracked in issue 640) no longer misbehaves the same way. Expected \"" + known + "\", got \"" +
                                            (fault ?? "nothing wrong") + "\". If it is fixed, remove its entry from Known.\n" + detail);
            else
                Assert.True(fault == null, operation + " with the folder " + state + ": " + fault + "\n" + detail);
        }

        /// <summary>What went wrong in this cell, as a short fixed phrase, or null.</summary>
        private static string Evaluate(Op op, World w, State state, out string detail)
        {
            var before = w.Before();
            var contents = state == State.Binary || state == State.Malformed ? w.SharedContents() : new Dictionary<string, byte[]>();
            object result = null;
            Exception error = null;
            var thread = new Thread(() => { try { result = op.Run(w); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
            thread.Start();
            if (!thread.Join(WatchdogMs)) { thread.Abort(); detail = "Still running after " + WatchdogMs / 1000 + " seconds."; return "hung"; }

            var faults = new List<string>();
            var notes = new StringBuilder(error == null ? "" : error.ToString());
            var after = w.Snapshot();
            var changed = before.Keys.Union(after.Keys).Where(k => Differs(before, after, k, op.Kind)).OrderBy(k => k).ToList();
            if (changed.Count > 0) notes.Append("\nChanged: " + string.Join(", ", changed.ToArray()));

            if (error != null && !op.Throws.Any(t => t == typeof(IOException) ? error.GetType() == t : t.IsInstanceOfType(error))) faults.Add("threw " + error.GetType().Name);

            var shared = changed.Where(k => k.StartsWith(@"share\")).ToList();
            if (op.Kind != Kind.Write && changed.Count > 0) faults.Add("a read changed the disk");
            if (op.Kind == Kind.Write)
            {
                if (changed.Any(k => k != "share" && !k.StartsWith(@"share\") && !k.StartsWith(@"mine") && !k.StartsWith(@"project\"))) faults.Add("wrote outside the folders it was given");
                var gone = !op.MakesANewGuide && (state == State.Missing || state == State.ParentMissing || state == State.FileInPlace);
                if (gone && shared.Count > 0) faults.Add("made files where the folder is missing");
                if (state == State.GuideMissing && !op.MakesANewGuide && shared.Any(k => k.StartsWith(@"share\guide"))) faults.Add("made files where the guide is missing");
                if (state == State.FeedbackMissing && shared.Any(k => k.StartsWith(@"share\feedback"))) faults.Add("made files where the feedback folder is missing");
                if (state == State.ReadOnly && shared.Count > 0) faults.Add("changed a read-only folder");
                if (error != null && op.MakesANewGuide && shared.Count > 0) faults.Add("failed and left the folder changed");
                var lost = contents.Where(f => !StartsWith(Path.Combine(w.Root, f.Key), f.Value)).Select(f => f.Key).ToList();
                if (lost.Count > 0) { faults.Add("wrote over a file it could not read"); notes.Append("\nWritten over: " + string.Join(", ", lost.ToArray())); }
            }

            // These states hold a readable guide with no owners list, so anyone may change it: that is the documented choice.
            var open = NoOwnersList.Contains(state);
            if (op.NeedsOwner)
            {
                // A check that write access works moves a folder's time: only what was made, removed or written counts.
                var written = shared.Where(k => !(before.ContainsKey(k) && after.ContainsKey(k) && after[k].StartsWith("dir"))).ToList();
                var guide = w.Rel(w.Guide);
                var held = op.Others == ForOthers.Refused
                    ? (error is UnauthorizedAccessException || error is GuideWriteException) && written.Count == 0
                    : !written.Any(k => k.StartsWith(guide)) && (error != null || IsRequest(result));
                if (!held) faults.Add("permission rule not met");
            }
            if (op.Kind == Kind.Write && (state == State.Healthy || error == null))
            {
                var stray = changed.Where(k => !MayChange(w, op, k, before, after)).ToList();
                if (stray.Count > 0) { faults.Add("lost or changed a file it should not touch"); notes.Append("\nNot declared: " + string.Join(", ", stray.ToArray())); }
            }
            if (op.Wrote != null && error == null && op.Succeeded(result))
            {
                try { op.Wrote(w, result); }
                catch (Exception ex) { faults.Add("reports success but the file is not there"); notes.Append("\n" + ex.Message); }
            }
            if (op.Name == "Team.Load" && !open && !NoGuideFolder.Contains(state) && error == null && ((Team)result).IsOwner) faults.Add("permission rule not met");

            if (op.Name.EndsWith("with a bad id"))
            {
                if (error == null && op.Name != "Send with a bad id") faults.Add("accepted a bad id");
                if (error == null && op.Name == "Send with a bad id") faults.Add("sent a bad id");
                if (changed.Count > 0) faults.Add("wrote for a bad id");
            }
            else if (state == State.Healthy && !op.NeedsOwner)
            {
                if (op.MakesANewGuide && !op.OnlyHealthy)
                {
                    if (!(error is InvalidOperationException)) faults.Add("didn't refuse a folder that already holds a guide");
                }
                else if (error != null) faults.Add("failed on a healthy folder");
                else if (op.Right != null)
                {
                    try { op.Right(w, result); }
                    catch (Exception ex) { faults.Add("wrong result on a healthy folder"); notes.Append("\n" + ex.Message); }
                }
            }
            detail = notes.ToString();
            return faults.Count == 0 ? null : string.Join("; ", faults.ToArray());
        }

        private static bool MayChange(World w, Op op, string key, Dictionary<string, string> before, Dictionary<string, string> after)
        {
            string was, now;
            before.TryGetValue(key, out was);
            after.TryGetValue(key, out now);
            // A folder that is made, or whose time moves, is judged by the files in it. One that goes is a loss.
            if (now != null && now.StartsWith("dir") && (was == null || was.StartsWith("dir"))) return true;
            return op.May.Any(may =>
            {
                var path = may.Replace("{guide}", w.Rel(w.Guide)).Replace("{feedback}", w.Rel(w.Feedback)).Replace("{project}", "project").Replace("{new}", w.Rel(w.NewGuide));
                var pattern = "^" + Regex.Escape(path).Replace(@"\*\*", ".*").Replace(@"\*", @"[^\\]*").Replace(@"\?", ".") + "$";
                return Regex.IsMatch(key, pattern, RegexOptions.IgnoreCase);
            });
        }

        private static bool IsRequest(object result)
        {
            var saved = result as RuleSaveResult;
            var changed = result as RuleChangeResult;
            return saved != null ? saved.Request != null : changed != null && changed.Requested;
        }

        private static void ChangeIsThere(World w, object result)
        {
            var c = (RuleChangeResult)result;
            Assert.True(File.Exists(c.Requested ? Path.Combine(w.Requests, c.Request.Id + ".json") : c.File));
        }

        /// <summary>An approval leaves its decision and the change it approved.</summary>
        private static Action<World, object> Applied(string topic, Action<World, string> holds)
        {
            return (w, r) => { Decided(w, r); holds(w, File.ReadAllText(Directory.GetFiles(w.Guide, topic, SearchOption.AllDirectories).Single())); };
        }

        private static bool Differs(Dictionary<string, string> before, Dictionary<string, string> after, string key, Kind kind)
        {
            string a, b;
            before.TryGetValue(key, out a);
            after.TryGetValue(key, out b);
            // A probe makes and deletes a test file, which moves its folder's time: its files and folders must still be the same.
            if (kind == Kind.Probe && a != null && b != null && a.StartsWith("dir") && b.StartsWith("dir")) return false;
            return a != b;
        }

        private static bool StartsWith(string file, byte[] start)
        {
            if (!File.Exists(file)) return false;
            var now = File.ReadAllBytes(file);
            if (now.Length < start.Length) return false;
            for (var i = 0; i < start.Length; i++) if (now[i] != start[i]) return false;
            return true;
        }

        // ---- what operations are given ------------------------------------------------------------------------------

        private static RuleDraft Draft() { return new RuleDraft { Words = "zorp", Use = "send", Why = "plain words" }; }

        private static GuideRequest Request(string id, string kind)
        {
            return new GuideRequest { Id = id, Kind = kind, Writer = Writer, Reason = "why", RuleId = "company:voice/k1", Setting = "off", Created = new DateTime(2026, 10, 1) };
        }

        private static object Approve(World w, GuideRequest q)
        {
            var t = w.Acting();
            return GuideRequests.Approve(t, q, null, (r, d) => GuideRequests.ApplyToGuide(t, r, d, id => w.HeldRule));
        }

        private static void Decided(World w, object earlier)
        {
            Assert.Null(earlier);
            Assert.True(File.Exists(Path.Combine(w.Requests, "r-1.decision.json")));
        }

        private static GitResult FakeGit(string arguments, int timeoutMs)
        {
            return new GitResult { Started = true, ExitCode = 0, Output = new string('b', 40) + "\trefs/heads/main\n", Error = "" };
        }

        // ---- the folders ----------------------------------------------------------------------------------------------

        private sealed class World
        {
            public readonly string Root;
            private static readonly string Run = Path.Combine(Path.GetTempPath(), "team-fast-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            private static readonly Dictionary<State, World> Worlds = new Dictionary<State, World>();
            public string Guide, Feedback;
            public string Local, Personal, Project, ProjectTopic, Template, Bundled, NewGuide;
            public GuideCopy Copies;
            private Held _held;
            public GuideRule HeldRule { get { return _held.Rule; } }
            public RuleDraft HeldDraft { get { return _held.Draft; } }
            public RuleOverride HeldRow { get { return _held.Row; } }
            public RuleOverride HeldLine { get { return _held.Line; } }
            public CatalogRule HeldCatalogRule { get { return _held.CatalogRule; } }
            public CatalogRule HeldChangedRule { get { return _held.ChangedRule; } }
            public string HeldOwnersText { get { return _held.OwnersText; } }
            private readonly List<FileStream> _locks = new List<FileStream>();
            private string _denied;
            private bool _built;
            private State _state;
            private Dictionary<string, Saved> _pristine;
            private Dictionary<string, string> _last;

            private sealed class Saved
            {
                public bool Folder;
                public byte[] Bytes;
                public long Length;
                public DateTime Written;
            }

            public string Requests { get { return Path.Combine(Feedback, "requests"); } }
            public string Style { get { return Path.Combine(Guide, @"Content\Resources\StyleGuide"); } }
            public string TopicFile { get { return Path.Combine(Style, @"Company\Google-overrides.htm"); } }
            public string ProseFile { get { return Path.Combine(Style, @"Company\Voice.htm"); } }

            private World(State state)
            {
                _state = state;
                Root = Path.Combine(Run, ((int)state).ToString());
                Guide = Path.Combine(Root, @"share\guide");
                Feedback = Path.Combine(Root, @"share\feedback");
                Local = Path.Combine(Root, "local");
                Personal = Path.Combine(Root, "mine");
                Project = Path.Combine(Root, "project");
                ProjectTopic = Path.Combine(Project, @"Content\a.htm");
                NewGuide = Path.Combine(Root, @"share\new");
                Template = Path.Combine(Local, "template");
                Bundled = Path.Combine(Local, "bundled");
                Copies = new GuideCopy(Path.Combine(Local, GuideCopy.FolderName));
            }

            public static World For(State state)
            {
                World w;
                if (!Worlds.TryGetValue(state, out w)) Worlds[state] = w = new World(state);
                return w;
            }

            /// <summary>Builds the folders in their state the first time. Call with Paths.Root already pointing at <see cref="Local"/>.</summary>
            public void Ready()
            {
                if (_built) return;
                Build();
                Apply(_state);
                _built = true;
            }

            public string As;                            // who is making this cell's change
            public Team Acting() { return Team(As); }
            public string Rel(string path) { return path.Substring(Root.Length + 1); }

            public Team Team(string writer)
            {
                var t = Core.Actions.Team.Load(Guide, Feedback, writer);
                t.PersonalGuide = Personal;
                return t;
            }

            public StyleEngine Engine()
            {
                return new StyleEngine(new[] { Guide }, Bundled) { Fallback = () => new[] { Bundled }, CopyOf = Copies.Find, PersonalGuide = Personal };
            }

            private static void Put(string path, string text)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }

            private static string Topic(string body)
            {
                return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\">\n<head><title>t</title></head>\n<body>\n" + body + "\n</body>\n</html>\n";
            }

            private static string Table(bool old)
            {
                return "<h1>Changes</h1>\n<table><tr><th>Rule</th><th>Setting</th><th>Reason</th>" + (old ? "" : "<th>Changed by</th><th>Date</th>") + "</tr>\n" +
                       "<tr><td>google:quotation-marks/2</td><td>off</td><td>code</td>" + (old ? "" : "<td>" + Owner + "</td><td>2026-10-01</td>") + "</tr></table>";
            }

            /// <summary>A healthy team guide, feedback folder, project and local record, and what a writer has on screen from them.</summary>
            public void Build()
            {
                Directory.CreateDirectory(Local);
                Put(Path.Combine(Bundled, "Bundled.flprj"), "<CatapultProject Version=\"1\" />");
                Put(Path.Combine(Template, "StyleGuide.flprj"), "<CatapultProject Version=\"1\" />");
                Put(Path.Combine(Template, @"Content\Resources\StyleGuide\About.htm"), Topic("<h1>About</h1>"));

                Put(Path.Combine(Guide, "Guide.flprj"), "<CatapultProject Version=\"1\" />");
                Put(Path.Combine(Guide, @"FlareAI\owners.txt"), "# owners\n" + Owner + "\n");
                Put(Path.Combine(Guide, @"FlareAI\attribution.txt"), "attribution = names\n");
                Put(Path.Combine(Guide, @"FlareAI\guide.txt"), "name = Acme guide\n");
                Put(Path.Combine(Guide, @"FlareAI\layer.txt"), "company\n");
                Put(Path.Combine(Guide, @"FlareAI\models.json"), "{\"review_unit\":\"block\"}");
                Put(TopicFile, Topic(Table(false)));
                Put(ProseFile, Topic("<h1>Voice</h1>\n<ul><li id=\"rule-k1\">Say administrators.</li></ul>\n" +
                                     "<table><tr><th>Avoid</th><th>Use</th></tr><tr id=\"rule-k2\"><td>frobnicate</td><td>adjust</td></tr></table>"));
                Put(Path.Combine(Style, "overrides.ini"), "google:lists/1 = off\n");
                Put(Path.Combine(Style, "glossary.json"), "{\"terms\":[{\"term\":\"tenant\"}]}");
                Put(Path.Combine(Style, "rule-owners.txt"), "company:voice/k1\n");
                Put(Path.Combine(Guide, @".git\HEAD"), "ref: refs/heads/main\n");
                Put(Path.Combine(Guide, @".git\config"), "[remote \"origin\"]\n\turl = https://example.invalid/guide.git\n[branch \"main\"]\n\tremote = origin\n\tmerge = refs/heads/main\n");
                Put(Path.Combine(Guide, @".git\refs\heads\main"), new string('a', 40) + "\n");

                Put(Path.Combine(Feedback, "writer-aaa.jsonl"),
                    "{\"at\":\"2026-10-01T00:00:00Z\",\"writer\":\"writer-aaa\",\"decision\":\"accepted\",\"rule_id\":\"company:voice/k1\"}\n" +
                    "{\"at\":\"2026-10-02T00:00:00Z\",\"writer\":\"writer-aaa\",\"decision\":\"rejected\",\"rule_id\":\"company:voice/k1\"}\n");
                Put(Path.Combine(Requests, "r-1.json"), JsonConvert.SerializeObject(Request("r-1", RequestKinds.TurnOff)));
                var exception = Request("r-2", RequestKinds.ProjectException);
                Put(Path.Combine(Requests, "r-2.json"), JsonConvert.SerializeObject(exception));
                Put(Path.Combine(Requests, "r-2.decision.json"), JsonConvert.SerializeObject(new RequestDecision { Id = "r-2", Status = RequestStatus.Approved, By = Owner, At = new DateTime(2026, 10, 2), Setting = "off" }));

                Put(Path.Combine(Project, "Proj.flprj"), "<CatapultProject Version=\"1\" />");
                Put(ProjectTopic, Topic("<p>Hello.</p>"));
                exception.ProjectPath = ProjectTopic;
                Put(Path.Combine(Local, "requests.json"), JsonConvert.SerializeObject(new { Mine = new[] { "r-1", "r-2", "r-3" }, Sent = new Dictionary<string, GuideRequest> { { "r-2", exception } } }));
                Put(Path.Combine(Local, @"requests-outbox\r-3.json"), JsonConvert.SerializeObject(Request("r-3", RequestKinds.TurnOff)));

                Assert.True(Copies.Refresh(Guide), "the first copy of the healthy guide wasn't saved");
                _held = ReadWhatIsOnScreen();
            }

            private Held ReadWhatIsOnScreen()
            {
                var held = new Held();
                var overrides = File.ReadAllBytes(TopicFile);
                var engine = Engine();
                held.Rule = engine.Rules(null).Single(r => r.Text == "Say administrators.");
                held.Draft = engine.EditableGuide(Guide).ReadRule(held.Rule.Id, ProseFile, held.Rule.Text);
                var changes = RuleOverrides.Read(Guide, "Team");
                held.Row = changes.Single(o => o.RuleId == "google:quotation-marks/2");
                held.Line = changes.Single(o => o.RuleId == "google:lists/1");
                held.CatalogRule = RuleCatalog.Build(engine.Compose(null)).Rules.Single(r => r.Avoid != null && r.Avoid.Contains("frobnicate"));
                GuideOverrides.Set(Guide, "company:voice/k1", "off", "for now");
                held.ChangedRule = RuleCatalog.Build(Engine().Compose(null)).Rules.Single(r => r.Text == "Say administrators.");
                Assert.NotNull(held.Draft);
                Assert.NotNull(held.ChangedRule.Change);
                File.WriteAllBytes(TopicFile, overrides);   // back to one row
                held.OwnersText = File.ReadAllText(Path.Combine(Guide, @"FlareAI\owners.txt"));
                return held;
            }

            private sealed class Held
            {
                public GuideRule Rule;
                public RuleDraft Draft;
                public RuleOverride Row, Line;
                public CatalogRule CatalogRule, ChangedRule;
                public string OwnersText;
            }

            private IEnumerable<string> ExpectedFiles()
            {
                return new[] { Guide, Feedback }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)).ToList();
            }

            private static void Delete(string dir) { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

            private void Apply(State state)
            {
                switch (state)
                {
                    case State.Healthy: break;
                    case State.Missing: Delete(Guide); Delete(Feedback); break;
                    case State.GuideMissing: Delete(Guide); break;
                    case State.FeedbackMissing: Delete(Feedback); break;
                    case State.ParentMissing:
                        Delete(Path.Combine(Root, "share"));
                        Guide = Path.Combine(Root, @"share\gone\guide");
                        Feedback = Path.Combine(Root, @"share\gone\feedback");
                        break;
                    case State.FileInPlace:
                        Delete(Guide); Delete(Feedback);
                        File.WriteAllText(Guide, "not a folder");
                        File.WriteAllText(Feedback, "not a folder");
                        break;
                    case State.EmptyFolder:
                        Delete(Guide); Delete(Feedback);
                        Directory.CreateDirectory(Guide); Directory.CreateDirectory(Feedback);
                        break;
                    case State.ExpectedFilesMissing:   // half synced: the project file and the folders, and nothing in them
                        foreach (var f in ExpectedFiles().Where(f => !f.EndsWith(".flprj"))) File.Delete(f);
                        break;
                    case State.EmptyFiles:
                        foreach (var f in ExpectedFiles()) File.WriteAllBytes(f, new byte[0]);
                        break;
                    case State.Binary:
                        var junk = new byte[4096];
                        new Random(1).NextBytes(junk);
                        foreach (var f in ExpectedFiles()) File.WriteAllBytes(f, junk);
                        break;
                    case State.Malformed:   // a sync conflict or a half-written file
                        foreach (var f in ExpectedFiles().Where(f => new[] { ".htm", ".flprj", ".json", ".jsonl" }.Contains(Path.GetExtension(f))))
                            File.WriteAllText(f, "<<<<<<< HEAD\n<html><body><table><tr><td>unclosed\n{ \"Id\": \n=======\n");
                        break;
                    case State.OldVersion:
                        File.Delete(Path.Combine(Guide, @"FlareAI\attribution.txt"));
                        File.Delete(Path.Combine(Guide, @"FlareAI\guide.txt"));
                        Put(TopicFile, Topic(Table(true)));
                        Put(ProseFile, Topic("<h1>Voice</h1>\n<ul><li>Say administrators.</li></ul>"));
                        Put(Path.Combine(Feedback, "pat.jsonl"), "{\"decision\":\"propose-ignore\",\"rule\":\"Google.WordList\"}\n");
                        Put(Path.Combine(Requests, "r-1.json"), "{\"Id\":\"r-1\",\"Kind\":\"turn-off\",\"Reason\":\"old\"}");
                        break;
                    case State.Huge:
                        // One of each kind: a list, a JSON file, a settings file, a decision log and a request. Padding every file
                        // makes the run longer and reads nothing new.
                        foreach (var f in new[] { Path.Combine(Guide, @"FlareAI\owners.txt"), Path.Combine(Style, "glossary.json"), Path.Combine(Style, "overrides.ini"),
                                                  Path.Combine(Feedback, "writer-aaa.jsonl"), Path.Combine(Requests, "r-1.json") }) Pad(f);
                        break;
                    case State.OddNames:
                        foreach (var name in new[] { "a b%20#&(1).htm", "..hidden.htm", "x..y.htm", "ünïcode.htm", @"sub..dir\t.HTM" })
                            Put(Path.Combine(Style, name), Topic("<h1>Odd</h1>"));
                        Put(Path.Combine(Feedback, "ünïcode..writer.jsonl"), "");
                        Put(Path.Combine(Requests, "..json"), "{}");
                        Put(Path.Combine(Requests, "r ev il.json"), "{\"Id\":\"r ev il\"}");
                        Put(Path.Combine(Requests, "x.json"), "{\"Id\":\"..\\\\..\\\\outside\"}");
                        Put(Path.Combine(Requests, "x.decision.json"), "{\"Id\":\"..\\\\..\\\\outside\",\"Status\":\"approved\"}");
                        break;
                    case State.Locked:
                        Capture();
                        foreach (var f in ExpectedFiles()) _locks.Add(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None));
                        Assert.NotEmpty(_locks);
                        break;
                    case State.ReadOnly:
                        Capture();
                        _denied = Path.Combine(Root, "share");
                        Deny(_denied, true);
                        Assert.Throws<UnauthorizedAccessException>(() => File.AppendAllText(ProseFile, "x"));
                        Assert.Throws<UnauthorizedAccessException>(() => File.WriteAllText(Path.Combine(Requests, "new.json"), "x"));
                        break;
                    default: throw new ArgumentOutOfRangeException("state");
                }
                if (_pristine == null) Capture();
            }

            // ---- putting it back -------------------------------------------------------------------------------------

            private IEnumerable<FileSystemInfo> Everything()
            {
                return new DirectoryInfo(Root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
                    .Where(e => e.FullName.Substring(Root.Length + 1) != @"local\diag.log").ToList();
            }

            private void Capture()
            {
                _pristine = new Dictionary<string, Saved>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in Everything())
                {
                    e.Refresh();
                    var f = e as FileInfo;
                    var saved = new Saved { Folder = f == null };
                    if (f != null)
                    {
                        saved.Length = f.Length;
                        saved.Written = f.LastWriteTimeUtc;
                        saved.Bytes = File.ReadAllBytes(f.FullName);
                    }
                    _pristine[e.FullName.Substring(Root.Length + 1)] = saved;
                }
            }

            /// <summary>Puts back whatever the last cell added, changed or removed, so every cell starts from the same folders.</summary>
            public void Restore()
            {
                var there = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var extra = new List<FileSystemInfo>();
                var rewrite = new List<string>();
                foreach (var e in Everything())
                {
                    var rel = e.FullName.Substring(Root.Length + 1);
                    Saved was;
                    var f = e as FileInfo;
                    if (!_pristine.TryGetValue(rel, out was) || was.Folder != (f == null)) { extra.Add(e); continue; }
                    there.Add(rel);
                    if (f != null && (f.Length != was.Length || f.LastWriteTimeUtc != was.Written)) rewrite.Add(rel);
                }
                // Deepest first, so a folder is empty by the time it is removed.
                foreach (var e in extra.OrderByDescending(x => x.FullName.Length))
                    if (e is DirectoryInfo) Directory.Delete(e.FullName, true);
                    else File.Delete(e.FullName);
                var missing = _pristine.Keys.Where(k => !there.Contains(k)).OrderBy(k => k.Length).ToList();
                foreach (var key in missing.Concat(rewrite))
                {
                    var path = Path.Combine(Root, key);
                    var was = _pristine[key];
                    if (was.Folder) { Directory.CreateDirectory(path); continue; }
                    File.WriteAllBytes(path, was.Bytes);
                    File.SetLastWriteTimeUtc(path, was.Written);
                }
                if (extra.Select(e => e.FullName.Substring(Root.Length + 1)).Concat(missing).Concat(rewrite).Any(k => k != "local" && !k.StartsWith(@"local\")))
                    _last = null;
            }

            /// <summary>The folders as the next cell finds them: the last look, unless something has changed since.</summary>
            public Dictionary<string, string> Before() { return _last ?? Snapshot(); }

            /// <summary>Pads a file without changing what it says: blank lines, spaces or one long comment.</summary>
            private static void Pad(string file)
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                var xml = ext == ".htm";
                var line = xml ? new string('x', 8191) + "\n" : ext == ".json" || ext == ".jsonl" ? new string(' ', 8191) + "\n" : "#" + new string('x', 8190) + "\n";
                var text = new StringBuilder(File.ReadAllText(file)).Append('\n');
                if (xml) text.Append("<!--\n");
                for (var n = 0; n < HugeBytes; n += line.Length) text.Append(line);
                if (xml) text.Append("-->\n");
                File.WriteAllText(file, text.ToString(), new UTF8Encoding(false));
            }

            public static void DeleteAll()
            {
                foreach (var w in Worlds.Values) w.Release();
                Worlds.Clear();
                if (Directory.Exists(Run)) Directory.Delete(Run, true);
            }

            private static void Deny(string dir, bool on)
            {
                var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,
                    FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Deny);
                var acl = Directory.GetAccessControl(dir);
                if (on) acl.AddAccessRule(rule); else acl.RemoveAccessRule(rule);
                Directory.SetAccessControl(dir, acl);
            }

            /// <summary>Every file and folder outside the writer's own data, with size and time.</summary>
            public Dictionary<string, string> Snapshot()
            {
                var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var pending = new Stack<DirectoryInfo>();
                pending.Push(new DirectoryInfo(Root));
                while (pending.Count > 0)
                    foreach (var e in pending.Pop().EnumerateFileSystemInfos())
                    {
                        var rel = e.FullName.Substring(Root.Length + 1);
                        if (rel == "local") continue;
                        var f = e as FileInfo;
                        if (f == null)
                        {
                            pending.Push((DirectoryInfo)e);
                            e.Refresh();   // a listing can show a folder's time late; ask the folder itself
                        }
                        all[rel] = (f == null ? "dir" : f.Length.ToString()) + "|" + e.LastWriteTimeUtc.Ticks;
                    }
                return _last = all;
            }

            public Dictionary<string, byte[]> SharedContents()
            {
                // In the Malformed state only these were broken; the rest a write may rightly change.
                var all = ExpectedFiles().Where(f => _state != State.Malformed || new[] { ".htm", ".flprj", ".json", ".jsonl" }.Contains(Path.GetExtension(f)));
                return all.ToDictionary(f => f.Substring(Root.Length + 1), File.ReadAllBytes);
            }

            private void Release()
            {
                foreach (var l in _locks) l.Dispose();
                _locks.Clear();
                if (_denied != null) Deny(_denied, false);
                _denied = null;
            }
        }
    }
}
