using System;
using System.IO;
using System.Linq;
using System.Threading;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Update;
using FlareAI.TestKit.Llm;
using FlareAI.TestKit.Workspace;
using Xunit;

namespace FlareAI.Integration.Tests.NewTopic
{
    public partial class NewTopicTests
    {
        [Fact]
        public void DraftAgainSendsTheDraftTheChangeIsFor()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Alerts", Items("ol", "Open Accounts.", "Pick the account.", "Select the checkbox beside each alert that you want.")));
                s.Llm.ThenText(Answer("Alerts", Items("ol", "Open Accounts.", "Pick the account.", "Select your alerts.")));
                var first = s.Runner.DraftTopic(s.Request("Turn on alerts."));
                var request = s.Request("Turn on alerts.");
                request.Request = request.Change = "shorten step 3";
                request.Current = first;
                var second = s.Runner.DraftTopic(request);

                var sent = s.Llm.Requests.Last().User;
                Assert.Contains("Select the checkbox beside each alert that you want.", sent);
                Assert.Contains("shorten step 3", sent);
                Assert.DoesNotContain("<draft>", s.Llm.Requests.First().User);
                Assert.True(second.Usable);
            }
        }

        [Fact]
        public void AnAddressAtTheEndOfAnItemDoesNotJoinTheNextOne()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Sign in", Items("ul", "Go to https://acme.example/login", "Then sign in")));
                var draft = s.Runner.DraftTopic(s.Request("Go to https://acme.example/login and sign in."));
                Assert.True(draft.Usable, string.Join(" ", draft.Errors));
                Assert.Equal(1, s.Llm.Calls);
            }
        }

        [Fact]
        public void NumbersInNeighboringCellsStaySeparate()
        {
            using (var s = new Setup())
            {
                var table = Block("table", "", 1);
                ((Newtonsoft.Json.Linq.JArray)table["rows"]).Add(new Newtonsoft.Json.Linq.JArray("5", "10"));
                s.Llm.ThenText(Answer("Limits", table));
                var draft = s.Runner.DraftTopic(s.Request("The limits are 5 and 10."));
                Assert.DoesNotContain(draft.Checks, c => c.Text.StartsWith("Not in your source"));
            }
        }

        [Fact]
        public void ASecondPassThatRemovesAnAddressWinsEvenWithAStyleIssue()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Notes", Block("p", "Open https://made.up/page now.", 1)));
                s.Llm.ThenText(Answer("Notes", Block("p", "Please click here to utilize the app.", 1)));
                var draft = s.Runner.DraftTopic(s.Request("Use the app."));
                Assert.True(draft.Usable, string.Join(" ", draft.Errors));
                Assert.DoesNotContain("made.up", draft.Blocks.Last().InnerText);
                Assert.NotEmpty(draft.RemainingLint);
            }
        }

        [Fact]
        public void AGapInTheTitleOrInCodeIsNeverWrittenAsAMarker()
        {
            using (var s = new Setup())
            {
                var answer = Answer("Set up {{GAP}}", Block("p", "Type `open {{GAP}}` to start.", 1), Block("pre", "run {{GAP}}", 1));
                s.Llm.ThenText(answer).ThenText(answer);
                var draft = s.Runner.DraftTopic(s.Request("Type open to start."));
                var file = s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "alerts", "gap.htm");
                var xml = File.ReadAllText(file.Path);
                Assert.DoesNotContain("{{GAP}}", xml);
                Assert.Contains("<h1>Set up</h1>", xml);
                Assert.DoesNotContain("<code>", xml);
                Assert.Contains("<pre>run Add details here</pre>", xml);
                Assert.Equal(2, draft.Gaps);
                Assert.Contains(draft.Checks, c => c.Text == "The source doesn't cover part of the title. Check Title.");
            }
        }

        [Fact]
        public void ACanceledDraftSendsNothingMore()
        {
            using (var s = new Setup())
            using (var cancel = new CancellationTokenSource())
            {
                s.Llm.Then(r => { cancel.Cancel(); return ScriptedLlmClient.Reply.Text(Answer("Notes", Block("p", "Please click here to utilize the app.", 1)))(r); });
                var request = s.Request("Use the app.");
                request.Cancel = cancel.Token;
                Assert.Throws<OperationCanceledException>(() => s.Runner.DraftTopic(request));
                Assert.Equal(1, s.Llm.Calls);
                Assert.True(s.Llm.Requests[0].Cancel.IsCancellationRequested);
            }
        }

        [Theory]
        [InlineData("anthropic")]
        [InlineData("gateway")]
        public void CancelClosesTheConnection(string route)
        {
            using (var server = new MockLlmServer())
            using (var cancel = new CancellationTokenSource(500))
            {
                server.Enqueue(MockReply.Hang());
                var client = route == "gateway" ? (ILlmClient)new BifrostClient(server.BaseUrl, "vk-test", "claude-sonnet-5-5", 30)
                    : new AnthropicClient(server.BaseUrl, "sk-test", "claude-sonnet-5-5", 30);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Assert.Throws<OperationCanceledException>(() => client.Complete(new LlmRequest { User = "hi", Cancel = cancel.Token }));
                Assert.True(watch.Elapsed.TotalSeconds < 10, "took " + watch.Elapsed.TotalSeconds + " s");
            }
        }

        [Fact]
        public void DeviceNamesAndJunctionsOutOfContentAreRefused()
        {
            using (var ws = FakeWorkspace.FromCorpus("DigitalBanking"))
            {
                var content = ws.ContentDir;
                foreach (var name in new[] { "CONIN$", "conout$.htm" })
                    Assert.Equal(TopicFile.BadName, Assert.Throws<InvalidOperationException>(() => TopicFile.Target(content, "", name)).Message);
                var outside = Path.Combine(Path.GetTempPath(), "hs-outside-" + Guid.NewGuid().ToString("N"));
                var link = Path.Combine(content, "shared");
                Directory.CreateDirectory(outside);
                try
                {
                    Junction.Create(link, outside);
                    foreach (var folder in new[] { "shared", @"shared\new" })
                        Assert.Equal(TopicFile.BadFolder, Assert.Throws<InvalidOperationException>(() => TopicFile.Target(content, folder, "a")).Message);
                }
                finally
                {
                    Junction.Remove(link);
                    Directory.Delete(outside);
                }
            }
        }

        [Fact]
        public void CommentsAndADefaultNamespaceSurviveTheTemplate()
        {
            using (var s = new Setup())
            {
                // Flare's factory NewTopic.htm, with comments and XHTML as the default namespace.
                File.WriteAllText(s.Ws.PathOf(@"Content\template.htm"),
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\">\r\n" +
                    "    <!-- in html -->\r\n    <head>\r\n        <!-- in head -->\r\n    </head>\r\n    <body>\r\n        <!-- in body -->\r\n" +
                    "        <h1>Topic Title</h1>\r\n        <ul>\r\n            <!-- in list -->\r\n            <li>Item</li>\r\n        </ul>\r\n" +
                    "        <MadCap:snippetBlock src=\"Resources/Snippets/a.flsnp\" />\r\n    </body>\r\n</html>\r\n");
                s.Llm.ThenText(Answer("Alerts", Block("p", "Turn on alerts.", 1), Items("ul", "One", ">Two")));
                var draft = s.Runner.DraftTopic(s.Request("Turn on alerts.", @"Content\template.htm"));
                var file = s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "", "made.htm");
                var xml = File.ReadAllText(file.Path);
                foreach (var comment in new[] { "<!-- in html -->", "<!-- in head -->" }) Assert.Contains(comment, xml);
                Assert.DoesNotContain("xmlns=\"\"", xml);
                Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(xml, "xmlns=\"").Count);

                var template = TopicFile.LoadTemplate(s.Ws.PathOf(@"Content\template.htm"));
                var copied = TopicFile.Write(template.Document);
                foreach (var comment in new[] { "<!-- in body -->", "<!-- in list -->" }) Assert.Contains(comment, copied);
            }
        }

        [Fact]
        public void UndoLeavesAFileThatClosingChanged()
        {
            using (var ws = FakeWorkspace.FromCorpus("DigitalBanking"))
            {
                var file = NewFile.Create(Path.Combine(ws.ContentDir, "n.htm"), "<html />");
                Assert.False(file.Undo(false, () => File.AppendAllText(file.Path, " ")));
                Assert.True(File.Exists(file.Path));
                Assert.False(file.Undo(true, () => { }));
            }
        }
    }
}
