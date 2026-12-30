using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Workspace;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.Llm
{
    /// <summary>
    /// The docs screenshots and clips that use AI replay the answers in tests/e2e/media/ai-recordings, found by the exact
    /// bytes of each request. This follows each one's script in tests/e2e/media, with the settings media.ps1 writes (the
    /// gateway, no model chosen), so a change to a prompt, a request body, the default model or the Google rules fails
    /// here instead of in the media retake. Record again with vm.ps1 docs-shots or docs-video and -Record.
    /// </summary>
    public class MediaRecordingsTests
    {
        private static string Media { get { return Path.Combine(Repo.Root, @"tests\e2e\media"); } }
        private static string Recordings { get { return Path.Combine(Media, "ai-recordings"); } }

        private static JObject Read(params string[] path) { return JObject.Parse(File.ReadAllText(Path.Combine(Media, Path.Combine(path)))); }

        /// <summary>The steps of each take that runs with replayed AI: a screenshot with those it continues from, or a clip.</summary>
        private static Dictionary<string, List<JToken>> Takes()
        {
            var setups = Read("setups.json");
            Func<JToken, bool> replay = setup => (string)setups[(string)setup]["ai"] == "replay";
            var takes = new Dictionary<string, List<JToken>>();
            var chain = new Dictionary<string, string>();   // shot name to the take it belongs to
            foreach (var shot in Read("shots.json")["shots"])
            {
                var name = (string)shot["name"];
                string take;
                if (shot["continues"] != null) { if (!chain.TryGetValue((string)shot["continues"], out take)) continue; }
                else if (replay(shot["setup"])) takes[take = name] = new List<JToken>();
                else continue;
                chain[name] = take;
                takes[take].AddRange(shot["steps"]);
            }
            foreach (var file in Directory.GetFiles(Path.Combine(Media, "clips"), "*.json"))
            {
                var clip = JObject.Parse(File.ReadAllText(file));
                if (replay(clip["setup"])) takes[Path.GetFileNameWithoutExtension(file)] = clip["prepare"].Concat(clip["steps"]).ToList();
            }
            return takes;
        }

        public static IEnumerable<object[]> Names() { return Takes().Keys.Select(n => new object[] { n }); }

        [Theory]
        [MemberData(nameof(Names))]
        public void EveryRequestOfTheTakeIsRecorded(string take)
        {
            var served = Path.Combine(Path.GetTempPath(), "hs-media-" + Guid.NewGuid().ToString("N"));
            Files.Copy(Recordings, served);
            foreach (var old in Directory.GetFiles(served, "*.missed.json")) File.Delete(old);
            File.Delete(Path.Combine(served, "index.jsonl"));
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            var port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            ReplayGateway.Stop();
            ReplayGateway.Instant = true;
            ReplayGateway.Start(port, "replay", served, "");
            try
            {
                try { Play(Takes()[take], "http://127.0.0.1:" + port); }
                catch (Exception) when (ReplayGateway.Misses > 0) { }
                Assert.True(ReplayGateway.Misses == 0, Missed(take, served));
                Assert.True(ReplayGateway.Requests > 0, take + " uses replayed AI, but its script sent no request here. Teach Play the step that sends it.");
            }
            finally
            {
                ReplayGateway.Stop();
                ReplayGateway.Instant = false;
                try { Directory.Delete(served, true); } catch (IOException) { }
            }
        }

        /// <summary>The script's steps as the plugin acts on them. Steps that only move around the screen are passed over.</summary>
        private static void Play(List<JToken> steps, string gateway)
        {
            var settings = new PluginSettings { Provider = LlmProvider.Bifrost, BaseUrl = gateway, AiOff = false, AutoUpdate = false };
            var llm = new BifrostClient(gateway, "no-key-needed", settings.Model, 30);
            var ws = ReviewFixture.Corpus("DigitalBanking");
            ws.WriteFile("Content/billpay/schedule-a-payment.htm", File.ReadAllText(Path.Combine(Media, @"seed\schedule-a-payment.htm")));

            ReviewFixture fx = null;
            try
            {
                string dialog = null, field = null, typed = null, ask = null;
                IList<XmlNode> blocks = null;
                RewriteProposal proposal = null;
                var notes = new List<NoteSource>();
                Action<string> open = topic => { if (fx != null) fx.Doc.Close(); fx = new ReviewFixture(null, topic, llm, false, ws, settings: settings); };

                foreach (var step in steps)
                {
                    var action = (string)step["do"];
                    var on = step["on"] as JObject;
                    var target = on == null ? null : on.Properties().First();
                    if (action == "open") open(((string)step["topic"]).Replace('\\', '/'));
                    else if (action == "select") Select(fx, (string)step["text"]);
                    else if (action == "type") typed = (string)step["text"];
                    else if (action == "keys" && (string)step["keys"] == "{ENTER}" && field == "Add Files…")
                        notes.Add(new NoteSource { Name = Path.GetFileName(typed), Pdf = File.ReadAllBytes(Path.Combine(Media, "seed", Path.GetFileName(typed))) });
                    else if (action != "click") continue;
                    else if (target.Name == "ribbon" && (string)target.Value == "Lint Topic") Lint(fx);
                    else if (target.Name == "menu" && (string)target.Value == "Rules and AI Review") Lint(fx);
                    else if (target.Name == "menu" && (string)target.Value == "Shorten")
                    {
                        dialog = "Shorten";
                        blocks = fx.Runner.PickBlocks(fx.Doc);
                        proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.Shorten));
                    }
                    else if (target.Name == "ribbon" && (string)target.Value == "Ask AI") { dialog = "Ask AI"; ask = null; }
                    else if (target.Name == "uia")
                    {
                        field = (string)target.Value["name"];
                        if (field == "Add Files…" && typed != null) { notes.Add(new NoteSource { Name = "Pasted text", Text = typed }); typed = null; }
                        if (field == "Extract rules") Assert.NotEmpty(WithNoTopic(settings, llm).ExtractRules(notes));
                    }
                    else if (target.Name == "pane" && (string)target.Value["kind"] == "button" && (string)target.Value["text"] == "Change" && steps.Any(s => (string)s["title"] == "Rewrite Paragraph"))
                    {
                        // The clip selects the third row of the pane (rowMenu's index 2), and Change opens Rewrite Paragraph.
                        List<StyleFinding> related;
                        var row = fx.Session.Visible()[(int)steps.Last(s => (string)s["verb"] == "rowMenu")["extra"]["index"]];
                        var block = fx.Session.RewriteTarget(row, out related);
                        Assert.NotNull(block);
                        fx.Runner.Rewrite(fx.Doc, new List<XmlNode> { block }, "Resolve these review issues and change nothing else:\n" + ActionRunner.Summarize(related));
                    }
                    else if (target.Name == "dialog")
                    {
                        var name = (string)target.Value["name"];
                        if (dialog == "Ask AI" && name != "Run" && name != "Instruction") ask = name;
                        else if (dialog == "Ask AI" && name == "Run")
                        {
                            Assert.NotNull(typed);
                            if (ask == "Have a conversation")
                                fx.Runner.Converse(fx.Doc, new Conversation(fx.Runner.PickBlocks(fx.Doc)), typed);
                            else if (ask == "Ask a question") fx.Runner.Answer(fx.Doc, fx.Runner.PickQuestionBlocks(fx.Doc), typed);
                            else
                            {
                                Assert.Equal("Make a change", ask);
                                fx.Runner.Rewrite(fx.Doc, fx.Runner.PickBlocks(fx.Doc), typed);
                            }
                        }
                        else if (dialog == "Shorten" && name == "Change") fx.Runner.Apply(fx.Doc, proposal, "Shorten");
                    }
                }
            }
            finally
            {
                if (fx != null) fx.Dispose();
                else ws.Dispose();
            }
        }

        /// <summary>Import Rules with no topic open, so no project's rules are sent.</summary>
        private static ActionRunner WithNoTopic(PluginSettings settings, ILlmClient llm)
        {
            var style = new StyleEngine(new[] { Repo.StyleGuide }, Repo.StyleGuide);
            return new ActionRunner(llm, PromptBuilder.For(style, null), settings.MaxTokens, style, null, settings.Routing(null));
        }

        private static void Lint(ReviewFixture fx)
        {
            int calls;
            fx.PaneCheck(new ReviewCache(), out calls);
        }

        private static void Select(ReviewFixture fx, string text)
        {
            var run = fx.Doc.Document.SelectNodes("//text()").OfType<XmlText>().First(t => t.Value.Contains(text));
            Assert.True(fx.Doc.SelectText(run, run.Value.IndexOf(text, StringComparison.Ordinal), text.Length), "Couldn't select: " + text);
        }

        /// <summary>Where the request that was asked for first differs from the closest recorded one.</summary>
        private static string Missed(string take, string served)
        {
            var missed = Directory.GetFiles(served, "*.missed.json").FirstOrDefault();
            if (missed == null) return take + " asked for something with no recording.";
            var asked = File.ReadAllText(missed);
            var best = Directory.GetFiles(Recordings, "*.request.json")
                .Select(f => new { f, t = File.ReadAllText(f) })
                .Select(x => new { x.f, x.t, at = Enumerable.Range(0, Math.Min(x.t.Length, asked.Length)).TakeWhile(i => x.t[i] == asked[i]).Count() })
                .OrderByDescending(x => x.at).First();
            Func<string, int, string> around = (s, at) => s.Substring(Math.Max(0, at - 80), Math.Min(200, s.Length - Math.Max(0, at - 80)));
            return "No recording answers a request of " + take + ", so it can't be retaken. Closest is " + Path.GetFileName(best.f)
                + ", different from character " + best.at + ".\nRecorded: ..." + around(best.t, best.at) + "\nAsked:    ..." + around(asked, best.at);
        }
    }
}
