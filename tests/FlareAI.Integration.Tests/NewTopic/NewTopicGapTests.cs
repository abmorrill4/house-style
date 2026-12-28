using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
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
            b["rows"] = new JArray(rows.Select(r => (object)new JArray(r.Select(c => (object)new JObject { ["text"] = c == "[gap]" ? "" : c, ["gap"] = c == "[gap]" }).ToArray())).ToArray());
            return b;
        }

        private static string[] Shown(TopicDraft draft)
        {
            return draft.Blocks.Skip(1).Select(b => b.InnerText).ToArray();
        }

        // Code can't tell where a sentence ends, so these are never cut up.
        [Theory]
        [InlineData("The fee is approx. {{GAP}} per month.")]
        [InlineData("Wait up to 5 min. {{GAP}} is sent.")]
        [InlineData("Select No. {{GAP}} is shown in the list.")]
        [InlineData("Choose Save, Cancel, etc. {{GAP}} then appears.")]
        [InlineData("Pay by 5 p.m. {{GAP}} applies.")]
        [InlineData("Open Acme Inc. {{GAP}} and select Save.")]
        [InlineData("Enter the amount. {{ gap }}")]
        public void APartWithAPlaceholderInItIsLeftOutWholeAndShownWhole(string text)
        {
            using (var s = new Setup())
            {
                var answer = Answer("Fees", Block("h2", "Costs"), Block("p", text, 1));
                s.Llm.ThenText(answer).ThenText(answer);
                var draft = s.Runner.DraftTopic(s.Request("Fees apply."));

                Assert.Equal(2, s.Llm.Calls);
                Assert.Contains("placeholder inside its text", s.Llm.Requests[1].User);
                Assert.Equal(new[] { "Costs", Marker }, Shown(draft));
                var shown = text.Replace("{{GAP}}", "\u2026").Replace("{{ gap }}", "\u2026");
                var check = draft.Checks.Single(c => c.Find == "Add details here");
                Assert.Equal("Add details under Costs. The source doesn't cover this. Left out \u201C" + shown + "\u201D", check.Text);
                Assert.DoesNotContain(draft.Checks, c => c.Text.IndexOf("gap}", StringComparison.OrdinalIgnoreCase) >= 0);
            }
        }

        [Fact]
        public void NoRawPlaceholderReachesTheTopicOrTheListWhereverTheModelPutsIt()
        {
            using (var s = new Setup())
            {
                var answer = new JObject
                {
                    ["title"] = "Set up {{GAP}}",
                    ["note"] = "Missing {{GAP}} value",
                    ["blocks"] = new JArray(Block("h2", "The {{GAP}} alert"), Block("pre", "run {{GAP}}\nstop", 1),
                        Items("ol", "Type `open {{GAP}}` to start."), Rows(new[] { "Channel" }, new[] { "**{{GAP}}**" }))
                }.ToString();
                s.Llm.ThenText(answer).ThenText(answer);
                var draft = s.Runner.DraftTopic(s.Request("Run it."));

                Assert.Equal("", draft.Title);
                Assert.Contains(draft.Checks, c => c.Text == "Type a title. The source doesn't cover part of \u201CSet up \u2026\u201D");
                Assert.Contains(draft.Checks, c => c.Text == "Missing \u2026 value");
                Assert.Contains(draft.Checks, c => c.Text.Contains("Left out \u201Crun \u2026"));
                Assert.DoesNotContain(draft.Checks, c => c.Text.Contains("{{"));
                Assert.Empty(draft.Blocks.Where(b => b.Name == "pre"));
                Assert.Throws<InvalidOperationException>(() => s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "", "x"));
                var xml = File.ReadAllText(s.Runner.CreateTopic(draft, "Set up alerts", s.Ws.ContentDir, "", "raw").Path);
                Assert.DoesNotContain("{{", xml);
                Assert.Equal(4, draft.Gaps);
                Assert.Equal(4, SafeXml.LoadXml(xml).SelectNodes("//*[local-name()='annotation']").Count);
            }
        }

        [Fact]
        public void TheSecondAnswerIsUsedWhenItMakesTheGapItsOwnPart()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Alerts", Items("ol", "Select Save.", "Enter {{GAP}} as the amount.")));
                s.Llm.ThenText(Answer("Alerts", Items("ol", "Select Save.", "[gap]")));
                var draft = s.Runner.DraftTopic(s.Request("Select Save."));
                Assert.Equal(new[] { "Select Save." + Marker }, Shown(draft));
                Assert.Equal("Add details at the start of the topic. The source doesn't cover this.", draft.Checks.Single(c => c.Find == "Add details here").Text);
            }
        }

        [Fact]
        public void SubStepsNeverNestUnderAGap()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Alerts", Items("ol", "Open Settings.", "[gap]", ">Pick a tab.", ">Pick a row.", "Select Save.", ">Check it.")));
                var draft = s.Runner.DraftTopic(s.Request("Open Settings. Pick a tab. Pick a row. Select Save. Check it."));
                var steps = draft.Blocks[1].ChildNodes.Cast<XmlNode>().Select(n => n.InnerText).ToArray();
                Assert.Equal(new[] { "Open Settings.", Marker, "Pick a tab.", "Pick a row.", "Select Save.Check it." }, steps);
                Assert.Null(NewTopicCheck.Refusal(draft.Blocks));
            }
        }

        [Fact]
        public void EveryGapHasItsLineAndItsAnnotation()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Alerts", Block("h2", "Set it"), Block("gap", ""), Items("ol", "Select Save.", "[gap]"),
                    Rows(new[] { "Channel", "Time" }, new[] { "Email", "[gap]" })));
                var draft = s.Runner.DraftTopic(s.Request("Select Save. Channel Time Email."));
                Assert.Equal(1, s.Llm.Calls);
                var checks = draft.Checks.Where(c => c.Find == "Add details here").ToList();
                Assert.Equal(new[] { 0, 1, 2 }, checks.Select(c => c.Occurrence).ToArray());

                var xml = File.ReadAllText(s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "", "gap").Path);
                var doc = SafeXml.LoadXml(xml);
                var note = (XmlElement)doc.SelectSingleNode("//*[local-name()='annotation']");
                Assert.Equal(Marker, note.InnerText);
                Assert.Equal("strong", note.ParentNode.Name);
                foreach (var name in new[] { "createDate", "creator", "initials", "comment", "editor", "editDate" })
                    Assert.NotEqual("", note.GetAttribute(name, BlockSelector.MadCapNs));
                // The note to the writer is in the annotation, and nowhere in the topic's text.
                Assert.DoesNotContain("source doesn't cover", doc.DocumentElement.InnerText);
            }
        }

        [Fact]
        public void WithAPdfAWebAddressIsListedToCheckAndNotRefused()
        {
            using (var s = new Setup())
            {
                s.Llm.ThenText(Answer("Notes", Block("p", "See https://example.com/x and https://example.com/ok today.", 1)));
                var request = s.Request("The page is https://example.com/ok today.");
                request.Source = TopicSource.From("The page is https://example.com/ok today.",
                    new List<FlareAI.Core.Style.NoteSource> { new FlareAI.Core.Style.NoteSource { Name = "a.pdf", Pdf = new byte[] { 37, 80, 68, 70 } } });
                var draft = s.Runner.DraftTopic(request);
                Assert.True(draft.Usable, string.Join(" ", draft.Errors));
                Assert.Contains(draft.Checks, c => c.Text == "Names and numbers weren't checked, because you added PDF files.");
                Assert.Equal("Check https://example.com/x against your PDF files. It isn't anywhere else in your source.",
                    draft.Checks.Single(c => c.Find != null && c.Find.StartsWith("https://")).Text);
            }
        }

        // The reviewed text of the type prompts. They say what a kind of topic holds and no writing rules, which belong
        // to the style guide, so a change to one is made here on purpose too.
        [Theory]
        [InlineData("topic-task.md", "A task. It gets the reader through one job from start to finish. Its parts, in this order, are what the reader gets done and when to do it, what they need first if anything, the steps in the order the reader does them, and what the reader sees when it has worked.")]
        [InlineData("topic-release-note.md", "A release note. It tells people who use the product what changed in one release, so they can decide what to do. Its parts, in this order, are an opening that names the release and what it is about, then the changes grouped under headings such as new features, improvements and fixed issues, using only the groups the source supports. It covers the changes people who use the product can see.")]
        [InlineData("topic-guide.md", "A guide. It takes the reader through a larger subject that has several jobs or parts. Its parts, in this order, are an opening that says what the guide covers and who it is for, then a heading for each job or part in the order the reader meets them, with its steps where the reader does something.")]
        [InlineData("topic-overview.md", "An overview. It explains what something is and why it matters, before the reader does anything with it. Its parts, in this order, are what it is, what it is for and how its main parts fit together. It has no procedure.")]
        public void TheTypePromptsAreTheReviewedText(string prompt, string reviewed)
        {
            Assert.Equal(reviewed, File.ReadAllText(Path.Combine(FlareAI.TestKit.Workspace.Repo.Root, @"src\FlareAI.Core\Prompts", prompt)).Trim());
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

        private const string Head = "<?xml version=\"1.0\" encoding=\"utf-8\"?><html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"";

        private static string FromTemplate(Setup s, string html)
        {
            s.Ws.WriteFile(@"Content\templates\t.htm", Head + html);
            s.Llm.ThenText(Answer("Notes", Block("p", "Text.", 1)));
            var draft = s.Runner.DraftTopic(s.Request("Text.", @"Content\templates\t.htm"));
            return File.ReadAllText(s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "a\\b", "t").Path);
        }

        [Fact]
        public void TheMasterPageInATemplatesStyleIsCorrectedForTheNewFolder()
        {
            using (var s = new Setup())
            {
                s.Ws.WriteFile(@"Content\Resources\TemplatePages\Popups.flmsp", "<html />");
                var xml = FromTemplate(s, " style=\"mc-master-page: url('../Resources/TemplatePages/Popups.flmsp');\"><head></head><body><h1>Old</h1></body></html>");
                Assert.Contains("url('../../Resources/TemplatePages/Popups.flmsp')", xml);
            }
        }

        [Fact]
        public void ATemplateLinkThatCannotBeCorrectedIsListedToCheck()
        {
            using (var s = new Setup())
            {
                s.Ws.WriteFile(@"Content\templates\run.js", "x");
                s.Ws.WriteFile(@"Content\templates\t.htm", Head + "><head></head><body onload=\"load('run.js')\"><h1>Old</h1></body></html>");
                s.Llm.ThenText(Answer("Notes", Block("p", "Text.", 1)));
                var draft = s.Runner.DraftTopic(s.Request("Text.", @"Content\templates\t.htm"));
                Assert.Contains(draft.Checks, c => c.Text == "Check the link run.js from the template. House Style can't correct it for another folder.");
            }
        }

        [Fact]
        public void AUrlInAStyleNeverLeadsOutOfTheProjectOrToANetworkPath()
        {
            using (var s = new Setup())
            {
                var xml = FromTemplate(s, " style=\"mc-master-page: url('file://server/share/m.flmsp'); background: url('../../../../out.png');\"><head></head><body><h1>Old</h1></body></html>");
                Assert.DoesNotContain("server", xml);
                Assert.DoesNotContain("out.png", xml);
            }
        }

        [Fact]
        public void WhatHappensToATemplatesLinksIsListedToCheck()
        {
            using (var s = new Setup())
            {
                s.Ws.WriteFile(@"Content\templates\t.htm", Head + " style=\"background: url('../../../../out.png');\"><head>" +
                    "<link href=\"//server.example.com/a.css\" rel=\"stylesheet\" /><link href=\"\\\\server\\share\\b.css\" rel=\"stylesheet\" />" +
                    "<link href=\"../../../../c.css\" rel=\"stylesheet\" id=\"kept\" /></head><body><h1>Old</h1></body></html>");
                s.Llm.ThenText(Answer("Notes", Block("p", "Text.", 1)));
                var draft = s.Runner.DraftTopic(s.Request("Text.", @"Content\templates\t.htm"));
                var checks = draft.Checks.Select(c => c.Text).ToList();
                Assert.Contains(@"Removed the link \\server\share\b.css from the template. It leads to a network path.", checks);
                Assert.Contains("Removed the link ../../../../out.png from the template. It leads outside the project.", checks);
                Assert.Contains("Removed the link ../../../../c.css from the template. It leads outside the project.", checks);
                Assert.Contains("Check the template's styles. A style declaration with a removed link was taken out.", checks);
                Assert.Contains("Check the link element from the template. Its file link was removed.", checks);
                Assert.Single(checks, c => c == "Kept these addresses from the template. Check that they work where you publish. //server.example.com/a.css");
                var xml = File.ReadAllText(s.Runner.CreateTopic(draft, draft.Title, s.Ws.ContentDir, "", "listed").Path);
                Assert.Contains("//server.example.com/a.css", xml);
                Assert.DoesNotContain("b.css", xml);
                Assert.DoesNotContain("c.css", xml);
                Assert.DoesNotContain("out.png", xml);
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
