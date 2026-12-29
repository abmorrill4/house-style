using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Editor;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>
    /// A file open as text: the project check reads what was typed, but the XML the plugin can write to is out of date,
    /// so House Style neither changes it nor selects in it.
    /// </summary>
    public class TextViewTests
    {
        private const string Rule = "company:plain-language/1";
        private const string TextEditor = "Switch to the XML Editor to change this.";
        private const string InternalEditor = "Close the file in the Internal Text Editor and open it in the XML Editor to change this.";

        private static string Topic(string body) { return string.Format(ReviewFixture.Wrapper, body); }

        /// <summary>A saved paragraph with the word; then, as text, the writer types a second one above it.</summary>
        private static List<StyleFinding> CheckWithTypedText(ReviewFixture fx, TextView view, ReviewSession session = null)
        {
            fx.Doc.TextView = view;
            fx.Doc.TypedText = Topic("<p>Never utilize it.</p><p>Always utilize the console.</p>");
            fx.Runner.OpenTopics = fx.Ws.OpenTopics;
            session = session ?? fx.Session;
            session.OpenedDocument = path => fx.Ws.OpenDocuments.FirstOrDefault(d => d.SourcePath == path);
            session.Add(fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath)));
            return session.Findings.Where(f => f.RuleId == Rule).ToList();
        }

        private static ReviewFixture Project()
        {
            var fx = ReviewFixture.Scratch("<p>Fine.</p>");
            var path = fx.Ws.PathOf("Content/other.htm");
            fx.Ws.WriteFile("Content/other.htm", Topic("<p>Always utilize the console.</p>"));
            return fx;
        }

        private static FlareSimDocument Other(ReviewFixture fx) { return fx.Ws.Open(fx.Ws.PathOf("Content/other.htm")); }

        [Theory]
        [InlineData(TextView.TextEditor, TextEditor)]
        [InlineData(TextView.InternalTextEditor, InternalEditor)]
        public void Change_IsRefused_AndTheHiddenXmlIsNotTouched(TextView view, string message)
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>"))
            {
                var found = CheckWithTypedText(fx, view);
                Assert.Equal(2, found.Count);
                var before = fx.Doc.Xml;

                foreach (var f in found)
                {
                    fx.Session.Select(f);
                    Assert.Equal(AcceptOutcome.NotApplied, fx.Session.Accept());
                    Assert.Equal(message, fx.Session.Status);
                    Assert.False(f.IsFixed);
                    Assert.False(f.IsStale);
                }
                Assert.Equal(before, fx.Doc.Xml);
                Assert.Equal(0, fx.Doc.UndoCount);
            }
        }

        [Theory]
        [InlineData(TextView.TextEditor, "Switch to the XML Editor to go to this text.")]
        [InlineData(TextView.InternalTextEditor, "Close the file in the Internal Text Editor and open it in the XML Editor to go to this text.")]
        public void GoTo_SelectsNothing_AndSaysWhy(TextView view, string message)
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>"))
            {
                var found = CheckWithTypedText(fx, view);
                fx.Session.GoTo(found[0], true);

                Assert.Equal(message, fx.Session.Status);
                Assert.Null(fx.Doc.SelectedRun);
            }
        }

        [Fact]
        public void GoToAndChange_DontOpenAFileThatIsInTheInternalTextEditor()
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>"))
            {
                var found = CheckWithTypedText(fx, TextView.InternalTextEditor);
                var opened = fx.Host.Opened.Count;

                fx.Session.GoTo(found[0], true);
                fx.Session.Select(found[0]);
                Assert.Equal(AcceptOutcome.NotApplied, fx.Session.Accept());

                Assert.Equal(opened, fx.Host.Opened.Count);
                Assert.Equal(InternalEditor, fx.Session.Status);
            }
        }

        [Fact]
        public void ChangeAll_SkipsTheFileOpenAsText_AndSaysWhy()
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>"))
            {
                var session = fx.NewSession(true);
                var found = CheckWithTypedText(fx, TextView.TextEditor, session);
                var before = fx.Doc.Xml;
                BatchResult result = null;
                session.BatchReported += r => result = r;
                session.Select(found[0]);

                session.ChangeAll();

                Assert.Equal(before, fx.Doc.Xml);
                Assert.Equal("open in the Text Editor", result.Skipped.Single().Reason);
                Assert.Contains(TextEditor, session.Status);
                Assert.All(found, f => Assert.False(f.IsStale));
            }
        }

        [Fact]
        public void ChangeAll_ChangesTheOtherFiles_AndListsTheOneOpenAsText()
        {
            using (var fx = Project())
            {
                var other = Other(fx);
                other.TextView = TextView.TextEditor;
                var before = other.Xml;
                Type(fx.Doc);
                var session = fx.NewSession(true);
                fx.Runner.OpenTopics = fx.Ws.OpenTopics;
                session.Add(fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath)));
                BatchResult result = null;
                session.BatchReported += r => result = r;

                session.FixAllAutomatic();

                Assert.Equal(before, other.Xml);
                Assert.Equal(fx.Doc.SourcePath, result.Changed.Single().Path);
                Assert.Equal("open in the Text Editor", result.Skipped.Single().Reason);
            }
        }

        [Theory]
        [InlineData(TextView.TextEditor, TextEditor)]
        [InlineData(TextView.InternalTextEditor, InternalEditor)]
        public void AiChanges_AreRefused_BeforeAnyAiCall(TextView view, string message)
        {
            // Any AI call would throw this message instead of the refusal.
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>", new UnavailableClient("an AI call was made")))
            {
                fx.Doc.TextView = view;
                var before = fx.Doc.Xml;
                var blocks = fx.Runner.PickAllBlocks(fx.Doc);
                var draft = new DraftProposal { Validation = new ValidationResult() };
                Action[] writes =
                {
                    () => fx.Runner.Rewrite(fx.Doc, blocks, "Shorten it."),
                    () => fx.Runner.Restructure(fx.Doc, blocks, "Make it a list."),
                    () => fx.Runner.Draft(fx.Doc, blocks[0], "Say more."),
                    () => fx.Runner.ApplyInsert(fx.Doc, draft, "House Style: insert"),
                    () => fx.Runner.Converse(fx.Doc, new Conversation(blocks), "Shorten it.")
                };

                foreach (var write in writes) Assert.Equal(message, Assert.ThrowsAny<InvalidOperationException>(write).Message);

                Assert.Equal(before, fx.Doc.Xml);
                Assert.Equal(0, fx.Doc.UndoCount);
            }
        }

        [Fact]
        public void AQuestionAndALint_ReadWhatWasTyped()
        {
            using (var fx = ReviewFixture.Scratch("<p>Fine.</p>"))
            {
                fx.Doc.TextView = TextView.TextEditor;
                fx.Doc.TypedText = Topic("<p>Fine.</p><p>Always utilize the console.</p>");
                fx.Runner.OpenTopics = fx.Ws.OpenTopics;

                Assert.Contains("utilize", string.Join(" ", fx.Runner.PickAllBlocks(fx.Doc).Select(b => b.InnerText).ToArray()));
                Assert.Single(fx.Runner.Lint(fx.Runner.PickCheckBlocks(fx.Doc)), f => f.RuleId == Rule);

                fx.Doc.TextView = TextView.None;
                Assert.DoesNotContain("utilize", string.Join(" ", fx.Runner.PickAllBlocks(fx.Doc).Select(b => b.InnerText).ToArray()));
            }
        }

        private static void Type(FlareSimDocument doc)
        {
            doc.AuthorEdits(() => doc.Document.SelectSingleNode("//*[local-name()='p']").InnerText = "Always utilize it.");
        }

        [Fact]
        public void AnIssueTypedAsText_IsNotTakenAsFixed_BecauseTheHiddenXmlLacksIt()
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>"))
            {
                var found = CheckWithTypedText(fx, TextView.TextEditor);

                Assert.NotEmpty(found);
                fx.Session.RecheckEdited();

                Assert.All(found, f => Assert.False(f.IsFixed));
            }
        }

        [Fact]
        public void UnfinishedXml_LintsTheSavedCopy_AndNamesTheFile()
        {
            using (var fx = ReviewFixture.Scratch("<p>Always utilize the console.</p>"))
            {
                fx.Doc.TextView = TextView.TextEditor;
                fx.Doc.TypedText = fx.Doc.Xml.Replace("</p>", "");
                fx.Runner.OpenTopics = fx.Ws.OpenTopics;

                var found = fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath));

                Assert.Single(found, f => f.RuleId == Rule);
                Assert.Equal("House Style couldn't read your unsaved changes in topic.htm, so it linted the saved file.", fx.Runner.GuideNotice);

                fx.Doc.TypedText = null;
                fx.Runner.LintFiles(ActionRunner.ProjectFiles(fx.Doc.SourcePath));
                Assert.Null(fx.Runner.GuideNotice);
            }
        }

        [Theory]
        [InlineData(false, false, false, false, "first")]
        [InlineData(false, false, true, true, "second")]    // unsaved beats saved
        [InlineData(true, false, false, true, "first")]
        [InlineData(true, false, true, true, "second")]     // both unsaved: the Internal Text Editor
        [InlineData(true, true, true, false, "first")]
        public void OfTwoOpenCopies_TheOneWithUnsavedChangesIsChecked(bool unsaved1, bool internal1, bool unsaved2, bool internal2, string expected)
        {
            var first = new OpenCopy { Xml = "first", Unsaved = unsaved1, InternalTextEditor = internal1 };
            var second = new OpenCopy { Xml = "second", Unsaved = unsaved2, InternalTextEditor = internal2 };

            Assert.Equal(expected, OpenCopy.Prefer(first, second).Xml);
        }
    }
}
