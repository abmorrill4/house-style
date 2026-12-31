using System.Collections.Generic;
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
                if (r.User.Contains("Your first description was") && descriptions.Length == 1)
                    throw new LlmException("Can't reach Anthropic.", 0, null, LlmFailure.Contract);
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
        public void AFailedShorteningKeepsTheFirstDrafts()
        {
            var llm = Model(Long);   // there is no second answer, so asking for a shorter one fails
            using (var fx = Fixture(Body, llm))
            {
                var draft = Draft(fx);

                Assert.Equal(Long, draft.Description);
                Assert.Single(draft.Keywords);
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

        [Theory]
        [InlineData("<meta name=\"description\" content=\"Print.\" MadCap:conditions=\"Default.PrintOnly\" />", "<meta name=\"description\" content=\"Plain.\" />", "Plain.")]
        [InlineData("<meta name=\"description\" content=\"Plain.\" />", "<meta name=\"description\" content=\"Web.\" MadCap:conditions=\"Default.WebOnly\" />", "Plain.")]
        [InlineData("<meta name=\"description\" content=\"Print.\" MadCap:conditions=\"Default.PrintOnly\" />", "<meta name=\"description\" content=\"Web.\" MadCap:conditions=\"Default.WebOnly\" />", "Print.")]
        public void DescriptionsForDifferentOutputsAreKept(string first, string second, string changed)
        {
            using (var fx = Fixture(Body, Model()))
            {
                var head = TopicDescription.Head(fx.Doc.Document);
                var holder = new XmlDocument();
                holder.LoadXml("<head xmlns:MadCap=\"" + BlockSelector.MadCapNs + "\">" + first + second + "</head>");
                foreach (XmlNode m in holder.DocumentElement.ChildNodes) head.AppendChild(fx.Doc.Document.ImportNode(m, true));
                var was = head.OuterXml;
                var editor = new DescriptionEditor(fx.Doc, "House Style: description");
                Assert.Equal(changed, editor.Current);

                var said = editor.Write("New.");

                Assert.Equal("The description is in the topic. Save the topic to see it in Properties. This topic has more than one description, and only one of them was changed.", said);
                Assert.Equal(was.Replace("\"" + changed + "\"", "\"New.\""), head.OuterXml);
                editor.PutBack();
                Assert.Equal(was, head.OuterXml);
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
        public void TheWindowShowsAVariableByName_AndStoresFlaresForm()
        {
            var variables = new Dictionary<string, string> { { "General.ProductName", "Acme Pay" } };
            using (var fx = ReviewFixture.Scratch(Body, Model(), variables))
            {
                var editor = new DescriptionEditor(fx.Doc, "House Style: description");
                Assert.Equal("Set up [General.ProductName].", editor.Shown("Set up [%=General.ProductName%]."));
                Assert.Equal("See [%=General.Missing%].", editor.Shown("See [%=General.Missing%]."));   // the project has no such variable
                Assert.Equal("See [the list]. Use [%=General.ProductName%].", editor.Stored("See [the list]. Use [General.ProductName]."));
                Assert.Equal("16 of 155 characters", editor.Count("Set up [General.ProductName]."));

                editor.Write("Set up [General.ProductName].");

                Assert.Equal("Set up [%=General.ProductName%].", TopicDescription.Current(fx.Doc.Document));
                Assert.Equal("Set up [General.ProductName].", editor.Current);
            }
        }

        [Fact]
        public void TooLongIsSaid_AndCanStillBeWritten()
        {
            using (var fx = Fixture(Body, Model()))
            {
                var editor = new DescriptionEditor(fx.Doc, "House Style: description");

                Assert.Equal("155 of 155 characters", editor.Count(new string('a', 155)));
                Assert.Equal("224 of 155 characters, 69 over. Search engines may cut it off.", editor.Count(new string('a', 224)));
                Assert.True(editor.CanWrite(new string('a', 224)));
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

        [Theory]
        [InlineData("")]
        [InlineData("<meta name=\"description\" content=\"Old.\" />")]
        [InlineData("<meta name=\"description\" content=\"\" />")]
        [InlineData("<meta name=\"description\" content=\"\" /><meta name=\"keywords\" content=\"k\" /><meta name=\"Description\" content=\"Second.\" />")]
        public void PutBack_ReturnsTheHeadToExactlyWhatItWas(string metas)
        {
            using (var fx = Fixture(Body, Model()))
            {
                var head = TopicDescription.Head(fx.Doc.Document);
                if (metas.Length > 0)
                {
                    var holder = new XmlDocument();
                    holder.LoadXml("<head>" + metas + "</head>");
                    foreach (XmlNode m in holder.DocumentElement.ChildNodes) head.AppendChild(fx.Doc.Document.ImportNode(m, true));
                }
                var was = head.OuterXml;
                var editor = new DescriptionEditor(fx.Doc, "House Style: description");

                editor.Write("New.");
                editor.Write("Newer.");
                Assert.Equal(1, Count(fx, "//meta[@name='description' or @name='Description']"));
                editor.PutBack();

                Assert.Equal(was, TopicDescription.Head(fx.Doc.Document).OuterXml);
                Assert.False(editor.CanPutBack);
            }
        }

        [Theory]
        [InlineData("absolute")]
        [InlineData("\\\\?\\C:\\x.flsnp")]
        [InlineData("//host~1/share/x.flsnp")]
        public void ASnippetNamedByAnythingButARelativePathIsNotRead(string src)
        {
            var llm = Model("Short.");
            using (var fx = Fixture(Body, llm))
            {
                var note = Path.Combine(Path.GetDirectoryName(fx.Doc.SourcePath), "Note.flsnp");
                File.WriteAllText(note, string.Format(ReviewFixture.Wrapper, "<p>Named in full.</p>"));
                var include = fx.Doc.Document.CreateElement("MadCap", "snippetBlock", BlockSelector.MadCapNs);
                include.SetAttribute("src", src == "absolute" ? note : src);
                BlockSelector.FindBody(fx.Doc.Document).AppendChild(include);

                Draft(fx);

                Assert.DoesNotContain(llm.Requests, r => r.User.Contains("Named in full."));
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
