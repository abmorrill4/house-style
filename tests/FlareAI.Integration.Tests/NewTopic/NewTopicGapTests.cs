using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.NewTopic
{
    /// <summary>Places the source doesn't cover, template links, Flare's templates and a source too long to send.</summary>
    public partial class NewTopicTests
    {
        private const string Marker = "Add details here.";

        private static JObject Rows(params string[][] rows)
        {
            var b = Block("table", "", 1);
            b["rows"] = new JArray(rows.Select(r => (object)new JArray(r.Cast<object>().ToArray())).ToArray());
            return b;
        }

        private static string[] Shown(TopicDraft draft)
        {
            return draft.Blocks.Skip(1).Select(b => b.InnerText).ToArray();
        }

        [Fact]
        public void AGapInsideASentenceIsAskedAboutAgainAndThenTheSentenceIsLeftOut()
        {
            using (var s = new Setup())
            {
                var answer = Answer("Alerts", Block("h2", "What to expect"),
                    Block("p", "Select Save. After you select Save, {{GAP}}. The alert arrives by email.", 1));
                s.Llm.ThenText(answer).ThenText(answer);
                var draft = s.Runner.DraftTopic(s.Request("Select Save. The alert arrives by email."));

                Assert.Equal(2, s.Llm.Calls);
                Assert.Contains("never inside a sentence", s.Llm.Requests[1].User);
                Assert.Equal(new[] { "What to expect", "Select Save.", Marker, "The alert arrives by email." }, Shown(draft));
                var check = draft.Checks.Single(c => c.Find == "Add details here");
                Assert.Equal("Add details under What to expect. The source doesn't cover this. Left out \u201CAfter you select Save, \u2026.\u201D", check.Text);
                Assert.Equal(0, check.Occurrence);

                var xml = File.ReadAllText(s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "", "gap").Path);
                var doc = SafeXml.LoadXml(xml);
                var note = (XmlElement)doc.SelectSingleNode("//*[local-name()='annotation']");
                Assert.Equal(Marker, note.InnerText);
                Assert.Equal("strong", note.ParentNode.Name);
                foreach (var name in new[] { "createDate", "creator", "initials", "comment", "editor", "editDate" })
                    Assert.NotEqual("", note.GetAttribute(name, BlockSelector.MadCapNs));
                // The note to the writer is in the annotation, and nowhere in the topic's text.
                Assert.DoesNotContain("source doesn't cover", doc.DocumentElement.InnerText);
                Assert.DoesNotContain("After you select Save,", doc.DocumentElement.InnerText);
            }
        }

        [Fact]
        public void TheSecondAnswerIsUsedWhenItPutsTheGapOnItsOwn()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Alerts", Items("ol", "Select Save.", "Enter {{GAP}} as the amount.")));
                s.Llm.ThenText(Answer("Alerts", Items("ol", "Select Save.", "{{GAP}}")));
                var draft = s.Runner.DraftTopic(s.Request("Select Save."));
                Assert.Equal(new[] { "Select Save." + Marker }, Shown(draft));
                Assert.Equal("Add details at the start of the topic. The source doesn't cover this.", draft.Checks.Single(c => c.Find == "Add details here").Text);
            }
        }

        [Fact]
        public void AStepCellOrHeadingNeverKeepsAGapAmongItsWords()
        {
            using (var s = new Setup())
            {
                var answer = Answer("Alerts", Block("h2", "Set the {{GAP}} alert"), Items("ol", "Select Save. {{GAP}}", "Enter {{GAP}} as the amount."),
                    Rows(new[] { "Channel", "Time" }, new[] { "Email", "Within {{GAP}} minutes" }, new[] { "Text", "{{GAP}}" }));
                s.Llm.ThenText(answer).ThenText(answer);
                var draft = s.Runner.DraftTopic(s.Request("Select Save. Channel Time Email Text."));

                Assert.Equal(Marker, draft.Blocks[1].InnerText);
                Assert.Equal(new[] { "Select Save.", Marker, Marker }, draft.Blocks[2].ChildNodes.Cast<XmlNode>().Select(n => n.InnerText).ToArray());
                var cells = draft.Blocks[3].SelectNodes(".//td").Cast<XmlNode>().Select(n => n.InnerText).ToArray();
                Assert.Equal(new[] { "Email", Marker, "Text", Marker }, cells);
                var checks = draft.Checks.Where(c => c.Find == "Add details here").ToList();
                Assert.Equal(new[] { 0, 1, 2, 3, 4 }, checks.Select(c => c.Occurrence).ToArray());
                Assert.Null(NewTopicCheck.Refusal(draft.Blocks));
            }
        }

        [Fact]
        public void ALongParagraphLeftOutOpensToBeRead()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Alerts", Block("p", "Text.", 1)));
                var long_ = string.Join(" ", Enumerable.Repeat("unrelated", 40).ToArray()) + ".";
                var draft = s.Runner.DraftTopic(s.Request("Text.\n\n" + long_));
                Assert.Equal(long_, draft.Checks.Single(c => c.Text == "See what the draft left out (1 paragraph)").Details.Single());
            }
        }

        [Fact]
        public void ATemplatesLinksNeverLeadOutOfTheProject()
        {
            using (var s = new Setup())
            {
                s.Ws.WriteFile(@"Content\templates\bad.htm",
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head>" +
                    "<link href=\"../../../../outside.css\" rel=\"stylesheet\" /><link href=\"https://example.com/a.css\" rel=\"stylesheet\" /></head>" +
                    "<body><h1>Old</h1><MadCap:snippetBlock src=\"..\\..\\..\\outside.flsnp\" /></body></html>");
                s.Llm.ThenText(Answer("Notes", Block("p", "Text.", 1)));
                var draft = s.Runner.DraftTopic(s.Request("Text.", @"Content\templates\bad.htm"));
                var xml = File.ReadAllText(s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "alerts", "links").Path);
                Assert.DoesNotContain("outside", xml);
                Assert.Contains("https://example.com/a.css", xml);
            }
        }

        [Fact]
        public void FlaresTemplatesAreListedByFolderAndTheirLinksOutsideTheProjectAreDropped()
        {
            var factory = Path.Combine(Path.GetTempPath(), "hs-templates-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(factory, "Content"));
                File.WriteAllText(Path.Combine(factory, @"Content\NewTopic.htm"),
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><html><head><link href=\"../StyleSheets/x.css\" rel=\"stylesheet\" /></head><body><h1>Topic Title</h1></body></html>");
                var found = TemplateFolders.Topics(new[]
                {
                    new KeyValuePair<string, string>("Factory Templates", factory + "\\"),
                    new KeyValuePair<string, string>("Gone", factory + "-gone")
                });
                Assert.Equal(@"Factory Templates\NewTopic", found.Single().Key);

                using (var s = new Setup())
                {
                    s.Llm.ThenText(Answer("Notes", Block("p", "Text.", 1)));
                    var request = s.Request("Text.");
                    request.Template = TopicFile.LoadTemplate(found.Single().Value);
                    var draft = s.Runner.DraftTopic(request);
                    var xml = File.ReadAllText(s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "", "factory").Path);
                    Assert.DoesNotContain("x.css", xml);
                }
            }
            finally { try { Directory.Delete(factory, true); } catch (IOException) { } }
        }

        [Fact]
        public void ASourceTooLongForTheModelIsKnownBeforeItIsSent()
        {
            using (var s = new Setup())
            {
                Assert.False(s.Runner.EstimateTopic(s.Request("Short."), "anthropic").TooLong);
                Assert.True(s.Runner.EstimateTopic(s.Request(new string('a', 4200000)), "anthropic").TooLong);
                Assert.Equal(0, s.Llm.Calls);
            }
        }
    }
}
