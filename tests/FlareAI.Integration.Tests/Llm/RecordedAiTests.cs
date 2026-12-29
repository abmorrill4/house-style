using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.Llm
{
    /// <summary>
    /// The recording of a live test still answers the requests the product builds. The live test (tests/e2e/tests) replays it
    /// by the exact bytes of each request, so a change to a prompt, the Google rules or the linter fails here first. Record it
    /// again the way the live test's first lines say.
    /// </summary>
    public class RecordedAiTests
    {
        [Fact]
        public void TwinRewrite_TheReviewAndTheRewriteAreRecorded()
        {
            var tests = Path.Combine(Repo.Root, @"tests\e2e\tests");
            var script = File.ReadAllText(Path.Combine(tests, "ai-twin-rewrite.ps1")).Replace("\r\n", "\n");
            var model = Regex.Match(script, "(?m)^\\$model = \"([^\"]+)\"").Groups[1].Value;
            var sentence = Regex.Match(script, "(?m)^\\$sentence = \"([^\"]+)\"").Groups[1].Value;
            var topic = Regex.Match(script, "(?s)@\"\n(<\\?xml.*?</html>)\n\"@").Groups[1].Value.Replace("$sentence", sentence);
            Assert.True(model.Length > 0 && sentence.Length > 0 && topic.Length > 0, "The test's model, sentence or topic couldn't be read from ai-twin-rewrite.ps1.");

            // The pane's words for Change, read from its source: the pane itself needs Flare.
            var pane = File.ReadAllText(Path.Combine(Repo.Root, @"src\FlareAI.Flare\UI\FindingsPanel.cs"));
            var ask = Regex.Match(pane, "var instruction = \"(Resolve [^\"]*)\" \\+ ActionRunner\\.Summarize\\(related\\);").Groups[1].Value.Replace("\\n", "\n");
            Assert.True(ask.Length > 0, "The Rewrite Paragraph instruction couldn't be read from FindingsPanel.cs.");

            var served = Path.Combine(Path.GetTempPath(), "hs-replay-" + Guid.NewGuid().ToString("N"));
            var saved = Path.Combine(tests, "ai-twin-rewrite.recording");
            Files.Copy(saved, served);
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            var port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            ReplayGateway.Stop();
            ReplayGateway.Instant = true;
            ReplayGateway.Start(port, "replay", served, "");
            try
            {
                var settings = new PluginSettings { Provider = LlmProvider.Bifrost, Model = model, FastModel = model, DeepModel = model };
                var llm = new BifrostClient("http://127.0.0.1:" + port, "no-key-needed", model, 30);
                var ws = ReviewFixture.Corpus("DigitalBanking");
                ws.WriteFile("Content/alerts/twin-rewrite.htm", topic);
                using (var fx = new ReviewFixture(null, "Content/alerts/twin-rewrite.htm", llm, false, ws, settings: settings))
                {
                    // Lint Again, then Change on the second step's issue that needs a rewrite.
                    int calls;
                    Answered(() => fx.PaneCheck(new ReviewCache(), out calls), saved, served);
                    var rewrites = fx.Session.Findings.Where(f => f.Layer == "ai" && f.Replacement == null).ToList();
                    Assert.True(ReplayGateway.Misses == 0 && rewrites.Count == 2, Missed(saved, served));

                    List<StyleFinding> related;
                    var block = fx.Session.RewriteTarget(rewrites[1], out related);
                    Answered(() => fx.Runner.Rewrite(fx.Doc, new List<XmlNode> { block }, ask + ActionRunner.Summarize(related)), saved, served);
                }
                var asked = File.ReadAllLines(Path.Combine(served, "index.jsonl")).Select(l => Regex.Match(l, "\"key\":\"(\\w+)\"").Groups[1].Value).Distinct().ToList();
                var unused = Directory.GetFiles(saved, "*.request.json").Select(f => Path.GetFileName(f).Split('.')[0]).Except(asked).ToList();
                Assert.True(unused.Count == 0, "Recorded requests the product no longer makes: " + string.Join(", ", unused));
            }
            finally
            {
                ReplayGateway.Stop();
                ReplayGateway.Instant = false;
                try { Directory.Delete(served, true); } catch (IOException) { }
            }
        }

        [Fact]
        public void FixGrammarSuggestions_TheAnswerIsRecorded()
        {
            var tests = Path.Combine(Repo.Root, @"tests\e2e\tests");
            var script = File.ReadAllText(Path.Combine(tests, "ai-fix-grammar-suggestions.ps1")).Replace("\r\n", "\n");
            var model = Regex.Match(script, "(?m)^\\$model = \"([^\"]+)\"").Groups[1].Value;
            var sentence = Regex.Match(script, "(?m)^\\$sentence = \"([^\"]+)\"").Groups[1].Value;
            var topic = Regex.Match(script, "(?s)@\"\n(<\\?xml.*?</html>)\n\"@").Groups[1].Value.Replace("$sentence", sentence);
            Assert.True(model.Length > 0 && sentence.Length > 0 && topic.Length > 0, "The test's model, sentence or topic couldn't be read from ai-fix-grammar-suggestions.ps1.");

            var served = Path.Combine(Path.GetTempPath(), "hs-replay-" + Guid.NewGuid().ToString("N"));
            var saved = Path.Combine(tests, "ai-fix-grammar-suggestions.recording");
            if (Directory.Exists(saved)) Files.Copy(saved, served);
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            var port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            ReplayGateway.Stop();
            ReplayGateway.Instant = true;
            ReplayGateway.Start(port, "replay", served, "");
            try
            {
                var settings = new PluginSettings { Provider = LlmProvider.Bifrost, Model = model, FastModel = model, DeepModel = model };
                var llm = new BifrostClient("http://127.0.0.1:" + port, "no-key-needed", model, 30);
                var ws = ReviewFixture.Corpus("DigitalBanking");
                ws.WriteFile("Content/alerts/fix-grammar-suggestions.htm", topic);
                using (var fx = new ReviewFixture(null, "Content/alerts/fix-grammar-suggestions.htm", llm, false, ws, settings: settings))
                {
                    var block = FlareAI.Core.Editing.BlockSelector.FindBody(fx.Doc.Document).SelectSingleNode("*[local-name()='p']");
                    RewriteProposal proposal = null;
                    try
                    {
                        proposal = fx.Runner.Rewrite(fx.Doc, new List<XmlNode> { block }, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
                    }
                    catch (LlmException) when (ReplayGateway.Misses > 0) { }
                    var missed = Directory.GetFiles(served, "*.missed.json").FirstOrDefault();
                    if (missed != null)
                    {
                        var kept = Path.Combine(Path.GetTempPath(), Path.GetFileName(missed));
                        File.Copy(missed, kept, true);
                        Assert.Fail("The recording has no answer for a request the product builds. It is in " + kept);
                    }
                    // What the live test clicks through: one correction and two suggestions.
                    Assert.Single(proposal.WordPlan);
                    Assert.Equal(2, proposal.Suggestions.Count);
                    Assert.Single(proposal.Held);   // the change the second check refused
                }
            }
            finally
            {
                ReplayGateway.Stop();
                ReplayGateway.Instant = false;
                try { Directory.Delete(served, true); } catch (IOException) { }
            }
        }

        /// <summary>Makes a request of the recording; a miss fails with what differs rather than the gateway's 502.</summary>
        private static void Answered(Action ask, string saved, string served)
        {
            try { ask(); }
            catch (LlmException) when (ReplayGateway.Misses > 0) { }
            Assert.True(ReplayGateway.Misses == 0, Missed(saved, served));
        }

        /// <summary>Where the request that was asked for first differs from the closest recorded one.</summary>
        private static string Missed(string saved, string served)
        {
            var missed = Directory.GetFiles(served, "*.missed.json").FirstOrDefault();
            if (missed == null) return "The recorded review no longer yields two issues that need a rewrite. Record ai-twin-rewrite again.";
            var asked = File.ReadAllText(missed);
            var best = Directory.GetFiles(saved, "*.request.json").Select(File.ReadAllText)
                .Select(t => new { t, at = Enumerable.Range(0, Math.Min(t.Length, asked.Length)).TakeWhile(i => t[i] == asked[i]).Count() })
                .OrderByDescending(x => x.at).First();
            Func<string, int, string> around = (s, at) => s.Substring(Math.Max(0, at - 80), Math.Min(200, s.Length - Math.Max(0, at - 80)));
            return "The recording has no answer for a request the product builds. Record ai-twin-rewrite again (see its first lines).\n"
                + "Recorded: ..." + around(best.t, best.at) + "\nBuilt:    ..." + around(asked, best.at);
        }
    }
}
