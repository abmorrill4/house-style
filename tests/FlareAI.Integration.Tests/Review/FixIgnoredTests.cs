using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using Xunit;

namespace FlareAI.Integration.Tests.Review
{
    /// <summary>An ignored row is the same row on a later check, whatever changed around it, and only that one.</summary>
    public class FixIgnoredTests
    {
        private static List<Suggestion> Rows(string text, string answer, string above = "", string below = "")
        {
            var llm = new ScriptedLlmClient()
                .Choosing((a, b) => Right(a) >= Right(b) ? "A" : "B")
                .When(r => r.Task == "rewrite", ScriptedReview.RewriteRun(text, answer));
            using (var fx = ReviewFixture.Scratch(above + "<p id=\"it\">" + text + "</p>" + below, llm))
            {
                var blocks = new List<XmlNode> { BlockSelector.FindBody(fx.Doc.Document).SelectSingleNode("*[@id='it']") };
                var proposal = fx.Runner.Rewrite(fx.Doc, blocks, fx.Runner.PresetInstruction(RewritePresets.FixGrammar), true, "rewrite", true);
                return FixList.Of(proposal, fx.Runner.Spelling).Rows.Select(r => r.Change).ToList();
            }
        }

        private static int Right(string text) { return (text.Contains("every day") ? 1 : 0) + (text.Contains("night") ? 1 : 0) + (text.TrimEnd().EndsWith(".") ? 1 : 0); }


        private static List<Suggestion> EveryDay(IEnumerable<Suggestion> rows)
        {
            return rows.Where(s => s.Edits.Any(e => e.Text.Contains(" "))).OrderBy(s => s.Edits[0].Start).ToList();
        }

        [Theory]
        [InlineData("The backup runs everyday night tasks.")]              // the word after was corrected
        [InlineData("Each backup runs everyday night tasks.")]             // and a word further off
        [InlineData("The backup now runs everyday night tasks.")]          // a word was put in before it
        public void AnIgnoreOutlivesChangesToItsNeighbours(string later)
        {
            FixIgnored.Clear();
            var first = EveryDay(Rows("The backup runs everyday nihgt tasks.", "The backup runs every day night tasks."));
            FixIgnored.Add("topic", Assert.Single(first));

            var again = EveryDay(Rows(later, later.Replace("everyday", "every day")));

            Assert.True(FixIgnored.Has("topic", Assert.Single(again)));
        }

        [Fact]
        public void AnIgnoreIsForOneOccurrence_NotTheSameWordsElsewhereInTheParagraph()
        {
            FixIgnored.Clear();
            const string text = "Run everyday tasks. Run everyday tasks.";
            var rows = EveryDay(Rows(text, text.Replace("everyday", "every day")));
            Assert.Equal(2, rows.Count);

            FixIgnored.Add("topic", rows[0]);

            var again = EveryDay(Rows(text, text.Replace("everyday", "every day")));
            Assert.True(FixIgnored.Has("topic", again[0]));
            Assert.False(FixIgnored.Has("topic", again[1]));
            Assert.False(FixIgnored.Has("another topic", again[0]));
        }

        private const string Backup = "The backup runs everyday nihgt tasks.";

        private static void IgnoreEveryDay()
        {
            FixIgnored.Clear();
            FixIgnored.Add("topic", Assert.Single(EveryDay(Rows(Backup, "The backup runs every day night tasks."))));
        }

        [Fact]
        public void AnIgnoreOutlivesTextAddedToItsParagraph()
        {
            IgnoreEveryDay();
            const string later = "The backup runs everyday night tasks. It also copies the database, the settings and every log file to the second server.";

            var again = EveryDay(Rows(later, later.Replace("everyday", "every day")));

            Assert.True(FixIgnored.Has("topic", Assert.Single(again)));
        }

        [Fact]
        public void AnIgnoreOutlivesAParagraphPutInAboveOrBelow()
        {
            IgnoreEveryDay();
            var again = Rows(Backup, "The backup runs every day night tasks.", "<p>Read this first.</p><p>Then read this.</p>", "<p>Read this last.</p>");

            Assert.True(FixIgnored.Has("topic", Assert.Single(EveryDay(again))));
        }

        [Fact]
        public void AnIgnoredOccurrenceStaysIgnored_WhenAnEarlierOneIsDeleted()
        {
            FixIgnored.Clear();
            const string two = "Run everyday tasks. Copy everyday files.";
            FixIgnored.Add("topic", EveryDay(Rows(two, two.Replace("everyday", "every day")))[1]);
            const string one = "Copy everyday files.";

            Assert.True(FixIgnored.Has("topic", Assert.Single(EveryDay(Rows(one, one.Replace("everyday", "every day"))))));
        }

        // The end mark on its own row, in the last of the paragraphs given.
        private static Suggestion EndMark(params string[] paragraphs)
        {
            var doc = new XmlDocument();
            doc.LoadXml("<html><body><p>" + string.Join("</p><p>", paragraphs) + "</p></body></html>");
            var p = (XmlElement)BlockSelector.FindBody(doc).LastChild;
            var text = p.InnerText;
            return new Suggestion { Edits = new List<TextEdit> { new TextEdit { Element = p, Original = text, Start = text.Length, Length = 0, Text = "." } } };
        }

        [Theory]
        [InlineData("Run the backup every night")]                                       // the word before the mark was corrected
        [InlineData("Run the backup every nihgt and copy the logs to the other server")] // text was added
        public void AnIgnoredEndMarkStaysIgnored(string later)
        {
            FixIgnored.Clear();
            FixIgnored.Add("topic", EndMark("Run the backup every nihgt"));

            Assert.True(FixIgnored.Has("topic", EndMark(later)));
        }

        [Fact]
        public void AnIgnoredEndMarkIsForItsOwnBlock()
        {
            FixIgnored.Clear();
            const string text = "Run the backup every night";
            FixIgnored.Add("topic", EndMark("Other text", text));

            Assert.True(FixIgnored.Has("topic", EndMark("New first paragraph", "Other text", text)));
            // Another block of the topic, with one more block after it than the ignored one had before it.
            var doc = EndMark(text, "Other text", "Last").Edits[0].Element.OwnerDocument;
            var first = (XmlElement)BlockSelector.FindBody(doc).FirstChild;
            Assert.False(FixIgnored.Has("topic", new Suggestion { Edits = new List<TextEdit> { new TextEdit { Element = first, Original = text, Start = text.Length, Length = 0, Text = "." } } }));
        }
    }
}
