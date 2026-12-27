using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>Topic Metadata's description, drafted and written into the open topic (#574).</summary>
    public class DescriptionTests
    {
        private static readonly string Long = string.Join(" ", Enumerable.Repeat("Check your balance.", 12).ToArray());

        private static ScriptedLlmClient Model(params string[] descriptions)
        {
            var next = 0;
            return new ScriptedLlmClient().When(r => r.Task == "assist", r =>
            {
                var json = r.User.Contains("synonym groups") ? "{\"groups\":[]}"
                         : r.User.Contains("micro content") ? "{\"micro_content\":[],\"glossary\":[]}"
                         : "{\"description\":\"" + descriptions[next++] + "\",\"keywords\":[\"[%=General.ProductName%]:sign in\"]}";
                return new LlmResponse { Text = json, StopReason = "end_turn", Model = r.Model ?? "scripted" };
            });
        }

        private static ReviewFixture Fixture(string body, ScriptedLlmClient llm)
        {
            var fx = ReviewFixture.Scratch(body, llm, new System.Collections.Generic.Dictionary<string, string> { { "General.ProductName", "Acme Online Banking" } });
            fx.Runner.VariableValue = fx.Doc.VariableValue;
            return fx;
        }

        private static TopicAssist Draft(ReviewFixture fx)
        {
            return fx.Runner.Assist(fx.Runner.PickAllBlocks(fx.Doc), fx.Doc.SourcePath);
        }

        private const string Body = "<p>Sign in to <MadCap:variable name=\"General.ProductName\" /> to see your balance.</p>";

        private static int Count(ReviewFixture fx, string xpath) { return fx.Doc.Document.SelectNodes(xpath).Count; }

        [Fact]
        public void TheDraftKeepsVariables()
        {
            var llm = Model("See your balance in Acme Online Banking.");
            using (var fx = Fixture(Body, llm))
            {
                var draft = Draft(fx);

                Assert.Equal("See your balance in [%=General.ProductName%].", draft.Description);
                Assert.Equal("Acme Online Banking:sign in", draft.Keywords[0]);
                Assert.Contains(llm.Requests, r => r.User.Contains("Sign in to [%=General.ProductName%] to see"));
                Assert.Equal(3, llm.Calls);
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void TooLong_AsksOnceForAShorterOne()
        {
            var llm = Model(Long, "Check your balance.");
            using (var fx = Fixture(Body, llm))
            {
                Assert.Equal("Check your balance.", Draft(fx).Description);
                Assert.Equal(4, llm.Calls);
            }
        }

        [Fact]
        public void TextOfAnIncludedSnippetIsRead()
        {
            var llm = Model("Short.");
            using (var fx = Fixture("<MadCap:snippetBlock src=\"Note.flsnp\" />", llm))
            {
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(fx.Doc.SourcePath), "Note.flsnp"),
                                  string.Format(ReviewFixture.Wrapper, "<p>Transfers run overnight.</p>"));

                Draft(fx);

                Assert.Contains(llm.Requests, r => r.User.Contains("Transfers run overnight."));
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Theory]
        [InlineData("..\\..\\Outside.flsnp")]
        [InlineData("\\\\host\\share\\Secret.flsnp")]
        public void ASnippetOutsideTheProjectIsNotRead(string src)
        {
            var llm = Model("Short.");
            using (var fx = Fixture("<p>Hello.</p><MadCap:snippetBlock src=\"" + src + "\" />", llm))
            {
                if (!src.StartsWith("\\"))
                    File.WriteAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(fx.Doc.SourcePath), src)),
                                      string.Format(ReviewFixture.Wrapper, "<p>Kept outside.</p>"));

                Draft(fx);

                Assert.DoesNotContain(llm.Requests, r => r.User.Contains("Kept outside."));
                Assert.Contains(llm.Requests, r => r.User.Contains("snippetBlock"));   // left as it was, not looked up
            }
        }

        [Fact]
        public void SeveralDescriptionTagsBecomeOne()
        {
            using (var fx = Fixture(Body, Model()))
            {
                var head = TopicDescription.Head(fx.Doc.Document);
                foreach (var text in new[] { "", "Second." })
                {
                    var meta = TopicDescription.Build(fx.Doc.Document, null, text);
                    head.AppendChild(meta);
                }
                var editor = new DescriptionEditor(fx.Doc, "House Style: description");
                Assert.Equal("Second.", editor.Current);

                editor.Write("New.");

                Assert.Equal(1, Count(fx, "//meta[@name='description']"));
                Assert.Equal("New.", editor.Current);
            }
        }

        [Fact]
        public void TheWindowsButtonAndPutBack()
        {
            using (var fx = Fixture(Body, Model()))
            {
                var editor = new DescriptionEditor(fx.Doc, "House Style: description");
                Assert.Equal("Add to Topic", editor.WriteLabel);
                Assert.Equal("This topic has no description.", editor.Current);
                Assert.False(editor.CanPutBack);

                editor.Write("First.");
                Assert.Equal("Change", editor.WriteLabel);
                editor.Write("Second.");
                Assert.True(editor.CanPutBack);

                // Put Back returns to what the topic had before the window's first write, not to the write before.
                Assert.Equal("The description is removed. Save the topic to keep the change.", editor.PutBack());
                Assert.Null(TopicDescription.Current(fx.Doc.Document));
                Assert.False(editor.CanPutBack);

                editor.Write("Old.");
                var again = new DescriptionEditor(fx.Doc, "House Style: description");
                again.Write("Newer.");
                Assert.Equal("The old description is back. Save the topic to keep the change.", again.PutBack());
                Assert.Equal("Old.", again.Current);
            }
        }

        [Fact]
        public void AnEmptyDescriptionTagCountsAsNone()
        {
            using (var fx = Fixture(Body, Model()))
            {
                TopicDescription.Head(fx.Doc.Document).AppendChild(TopicDescription.Build(fx.Doc.Document, null, "  "));
                var editor = new DescriptionEditor(fx.Doc, "House Style: description");

                Assert.Equal("This topic has no description.", editor.Current);
                Assert.Equal("Add to Topic", editor.WriteLabel);
            }
        }

        [Fact]
        public void Write_ThenUndoAndRedo_KeepsOneHeadAndOneTag_Untracked()
        {
            using (var fx = Fixture(Body, Model()))
            {
                TopicDescription.Write(fx.Doc, "See your balance in [%=General.ProductName%].", "House Style: description");
                TopicDescription.Write(fx.Doc, "A second one.", "House Style: description");

                Assert.Equal(1, Count(fx, "//head"));
                Assert.Equal(1, Count(fx, "//meta[@name='description']"));
                Assert.DoesNotContain("MadCap:change", fx.Doc.Xml);
                Assert.Empty(fx.Doc.UntrackedWrites);
                Assert.Equal(0, fx.Doc.SaveCount);   // saving is the writer's to do

                fx.Doc.Undo();
                Assert.Equal("See your balance in [%=General.ProductName%].", TopicDescription.Current(fx.Doc.Document));
                fx.Doc.Undo();
                Assert.Equal(fx.Original, fx.Doc.Xml);
                fx.Doc.Redo();
                Assert.Equal("See your balance in [%=General.ProductName%].", TopicDescription.Current(fx.Doc.Document));
            }
        }

        [Fact]
        public void PutBack_RestoresTheOldOne_OrTakesTheNewOneOut()
        {
            using (var fx = Fixture(Body, Model()))
            {
                TopicDescription.Write(fx.Doc, "New.", "House Style: description");
                TopicDescription.PutBack(fx.Doc, null, "House Style: description");
                Assert.Null(TopicDescription.Current(fx.Doc.Document));

                TopicDescription.Write(fx.Doc, "Old.", "House Style: description");
                var before = TopicDescription.Current(fx.Doc.Document);
                TopicDescription.Write(fx.Doc, "New.", "House Style: description");
                TopicDescription.PutBack(fx.Doc, before, "House Style: description");
                Assert.Equal("Old.", TopicDescription.Current(fx.Doc.Document));
                Assert.Equal(1, Count(fx, "//meta[@name='description']"));
            }
        }

        [Theory]
        [InlineData("Select <b>Save</b>.")]
        [InlineData("Use [%=General.Nothing%].")]
        public void ADescriptionThatFailsTheCheckIsNotWritten(string text)
        {
            using (var fx = Fixture(Body, Model()))
            {
                Assert.Throws<ChangeNotMadeException>(() => TopicDescription.Write(fx.Doc, text, "House Style: description"));
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }

        [Fact]
        public void FileOpenAsText_IsNotWritten()
        {
            using (var fx = Fixture(Body, Model()))
            {
                fx.Doc.TextView = TextView.TextEditor;
                Assert.Throws<ChangeNotMadeException>(() => TopicDescription.Write(fx.Doc, "New.", "House Style: description"));
                Assert.Equal(fx.Original, fx.Doc.Xml);
            }
        }
    }
}
