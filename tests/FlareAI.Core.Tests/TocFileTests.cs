using System.IO;
using System.Linq;
using System.Text;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    [Collection("Core statics")]
    public class TocFileTests : ProjectFilesFixture
    {
        private const string Toc =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<CatapultToc Version=\"1\">\r\n"
            + "    <TocEntry Title=\"[%=System.LinkedTitle%]\" Link=\"/Content/a.htm\" />\r\n"
            + "    <TocEntry Title=\"Book\" conditions=\"Default.Print\">\r\n"
            + "        <TocEntry Title=\"[%=System.LinkedHeader%]\" Link=\"/Content/a.htm#two\" />\r\n"
            + "        <TocEntry Title=\"[%=General.Name%] notes\" Link=\"/Content/b.htm\" />\r\n"
            + "    </TocEntry>\r\n"
            + "    <TocEntry Title=\"More\" Link=\"/Project/TOCs/More.fltoc\" />\r\n"
            + "</CatapultToc>\r\n";

        private TocFile Load(ProjectSources sources)
        {
            Topic("Content/a.htm", "<h1>The heading</h1>", "The title");
            Topic("Content/b.htm", "<h1>B</h1>");
            Write("Project/VariableSets/General.flvar", "<CatapultVariableSet><Variable Name=\"Name\">Acme</Variable></CatapultVariableSet>");
            Write("Project/TOCs/Main.fltoc", Toc);
            return TocFile.Read(sources, Full("Project/TOCs/Main.fltoc"));
        }

        private static string Text(ProjectSources sources) { return Encoding.UTF8.GetString(sources.Edited.Single().ToBytes()).TrimStart('\uFEFF'); }

        [Fact]
        public void EntriesAreReadWithTheirNestingAndLabels()
        {
            var sources = Sources();
            var toc = Load(sources);
            var all = toc.All().ToList();
            Assert.Equal(5, all.Count);
            Assert.Equal(new[] { "The title", "Book", "The heading", "Acme notes", "More" }, all.Select(e => TocFile.Label(sources, e)).ToArray());
            Assert.Equal(Full("Content/a.htm"), all[2].Target);
            Assert.Equal("two", all[2].Bookmark);
            Assert.Equal("Default.Print", all[1].Conditions);
            Assert.Same(all[1], all[2].Parent);
            Assert.True(all[4].IsLinkedToc);
            Assert.Equal(new[] { Full("Project/TOCs/Main.fltoc") }, TocFile.Files(Project).ToArray());
        }

        [Fact]
        public void EntriesAreAddedUnderAndAfter_InTheFilesLayout()
        {
            var sources = Sources();
            var toc = Load(sources);
            toc.AddUnder(toc.Entries[0], new[] { new NewTocEntry { Target = Full("Content/b.htm") } });
            toc.AddAfter(toc.Entries[1].Children[0], new[] { new NewTocEntry { Target = Full("Content/b.htm"), Title = "R&D", Conditions = "Default.Web" } });
            toc.AddUnder(toc.Entries[1], new[] { new NewTocEntry { Target = Full("Content/a.htm"), Bookmark = "two" } });
            var expected = Toc
                .Replace("Link=\"/Content/a.htm\" />\r\n",
                    "Link=\"/Content/a.htm\">\r\n        <TocEntry Title=\"[%=System.LinkedTitle%]\" Link=\"/Content/b.htm\" />\r\n    </TocEntry>\r\n")
                .Replace("a.htm#two\" />", "a.htm#two\" />\r\n        <TocEntry Title=\"R&amp;D\" Link=\"/Content/b.htm\" conditions=\"Default.Web\" />")
                .Replace("b.htm\" />\r\n    </TocEntry>\r\n    <TocEntry Title=\"More\"",
                    "b.htm\" />\r\n        <TocEntry Title=\"[%=System.LinkedTitle%]\" Link=\"/Content/a.htm#two\" />\r\n    </TocEntry>\r\n    <TocEntry Title=\"More\"");
            Assert.Equal(expected, Text(sources));
        }

        [Fact]
        public void ARemovedBooksEntries_MoveUpAndKeepItsCondition()
        {
            var sources = Sources();
            var toc = Load(sources);
            var more = toc.Entries[2];
            toc.Remove(toc.Entries[1]);
            toc.Remove(more);
            Assert.Equal(
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<CatapultToc Version=\"1\">\r\n"
                + "    <TocEntry Title=\"[%=System.LinkedTitle%]\" Link=\"/Content/a.htm\" />\r\n"
                + "        <TocEntry conditions=\"Default.Print\" Title=\"[%=System.LinkedHeader%]\" Link=\"/Content/a.htm#two\" />\r\n"
                + "        <TocEntry conditions=\"Default.Print\" Title=\"[%=General.Name%] notes\" Link=\"/Content/b.htm\" />\r\n"
                + "</CatapultToc>\r\n", Text(sources));
        }

        [Theory]
        [InlineData("<TocEntry Title=\"Only\" />\r\n", "")]
        [InlineData("<TocEntry Title=\"Gone\" />\r\n<TocEntry Title=\"Stays\" />\r\n", "<TocEntry conditions=\"Default.A\" Title=\"Stays\" />\r\n")]
        public void AChildAndThenItsConditionedParent_CanBothBeRemoved(string children, string left)
        {
            Write("Project/TOCs/Nest.fltoc", "<CatapultToc>\r\n<TocEntry Title=\"Book\" conditions=\"Default.A\">\r\n" + children + "</TocEntry>\r\n</CatapultToc>");
            var sources = Sources();
            var toc = TocFile.Read(sources, Full("Project/TOCs/Nest.fltoc"));
            var book = toc.Entries[0];
            toc.Remove(book.Children[0]);
            toc.Remove(book);
            Assert.Equal("<CatapultToc>\r\n" + left + "</CatapultToc>", Encoding.UTF8.GetString(sources.Edited.Single().ToBytes().Skip(3).ToArray()));
        }

        [Theory]
        [InlineData("C# tips.htm", "/Content/C%23%20tips.htm")]
        [InlineData("100% sure.htm", "/Content/100%25%20sure.htm")]
        [InlineData("R&D.htm", "/Content/R&amp;D.htm")]
        public void SpecialCharactersInATopicsName_ReadBackAsTheTopic(string name, string written)
        {
            Topic("Content/" + name.Replace("&", "&"), "<p>x</p>");
            var sources = Sources();
            var toc = Load(sources);
            toc.AddUnder(null, new[] { new NewTocEntry { Target = Full("Content/" + name), Bookmark = "b" } });
            Assert.Contains("Link=\"" + written + "#b\"", Text(sources));
            var change = new ProjectChange(Project, "test");
            sources.AddTo(change);
            change.Apply();
            var added = TocFile.Read(Sources(), Full("Project/TOCs/Main.fltoc")).Entries.Last();
            Assert.Equal(Full("Content/" + name), added.Target);
            Assert.Equal("b", added.Bookmark);
            Assert.Single(TopicLinks.Find(Sources(), Full("Content/" + name)));
        }

        [Fact]
        public void TwoConditionsAreNeverJoined()
        {
            var sources = Sources();
            Write("Project/TOCs/Two.fltoc", "<CatapultToc><TocEntry Title=\"B\" conditions=\"Default.A\"><TocEntry Title=\"C\" conditions=\"Default.B\" /></TocEntry></CatapultToc>");
            var toc = TocFile.Read(sources, Full("Project/TOCs/Two.fltoc"));
            Assert.Throws<ChangeNotMadeException>(() => toc.Remove(toc.Entries[0]));
            Assert.Empty(sources.Edited);
        }

        [Fact]
        public void RepointedAndAddedEntries_GoIntoOneCopyOfTheFile()
        {
            var sources = Sources();
            var toc = Load(sources);
            toc.AddAfter(toc.Entries[0], new[] { new NewTocEntry { Target = Full("Content/b.htm") } });
            TopicLinks.Repoint(sources, new[] { new LinkMove(Full("Content/a.htm"), Full("Content/c.htm")) });
            var change = new ProjectChange(Project, "test");
            sources.AddTo(change);
            change.Apply();
            var text = Read("Project/TOCs/Main.fltoc");
            Assert.Contains("Link=\"/Content/c.htm\" />\r\n    <TocEntry Title=\"[%=System.LinkedTitle%]\" Link=\"/Content/b.htm\" />", text);
            change.Undo();
            Assert.Equal(Utf8Bom.GetPreamble().Concat(Utf8.GetBytes(Toc)).ToArray(), File.ReadAllBytes(Full("Project/TOCs/Main.fltoc")));
        }
    }
}
