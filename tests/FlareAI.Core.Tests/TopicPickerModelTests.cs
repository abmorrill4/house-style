using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>The topic list behind the picker: its two views, filtering, what a tick covers and the counts.</summary>
    [Collection("Core statics")]
    public class TopicPickerModelTests : ProjectFilesFixture
    {
        private TopicPickerModel Model()
        {
            Topic("Content/about.htm", "<h1>About</h1>", "About us");
            Topic("Content/accounts/add.htm", "<h1>Add an account</h1>", "Add an account");
            Topic("Content/accounts/remove.htm", "<h1>Remove an account</h1>", "Remove an account");
            Topic("Content/transfers/send.html", "<h1>Send money</h1>", "Send money");
            Write("Content/Resources/Snippets/note.flsnp", "<html><body><p>Note.</p></body></html>");
            Write("Project/TOCs/Main.fltoc",
                "<CatapultToc Version=\"1\">"
                + "<TocEntry Title=\"Accounts\"><TocEntry Title=\"[%=System.LinkedTitle%]\" Link=\"/Content/accounts/add.htm\" />"
                + "<TocEntry Title=\"[%=System.LinkedTitle%]\" Link=\"/Content/accounts/remove.htm\" /></TocEntry>"
                + "<TocEntry Title=\"Again\" Link=\"/Content/accounts/add.htm\" />"
                + "<TocEntry Title=\"Money\" Link=\"/Project/TOCs/Money.fltoc\" />"
                + "<TocEntry Title=\"Gone\" Link=\"/Content/gone.htm\" />"
                + "</CatapultToc>");
            Write("Project/TOCs/Money.fltoc",
                "<CatapultToc Version=\"1\"><TocEntry Title=\"Send\" Link=\"/Content/transfers/send.html\" />"
                + "<TocEntry Title=\"Loop\" Link=\"/Project/TOCs/Main.fltoc\" /></CatapultToc>");
            return TopicPickerModel.Load(Project);
        }

        private static IEnumerable<string> Lines(PickerNode node, string indent = "")
        {
            return node.Children.SelectMany(c => new[] { indent + c.Label }.Concat(Lines(c, indent + "  ")));
        }

        private static PickerNode Row(PickerNode view, params string[] labels)
        {
            return labels.Aggregate(view, (at, label) => at.Children.Single(c => c.Label == label));
        }

        private string[] Chosen(TopicPickerModel model)
        {
            return model.Selected.Select(p => Path.GetFileName(p)).ToArray();
        }

        [Fact]
        public void TheFolderView_ListsFoldersFirst_AndSnippetsApart()
        {
            var view = Model().ByFolder();
            Assert.Equal(new[]
            {
                "accounts", "  add.htm", "  remove.htm", "transfers", "  send.html", "about.htm", "Snippets", "  note.flsnp"
            }, Lines(view).ToArray());
        }

        [Fact]
        public void TheTocView_HasTheTocsLabels_LinkedTocsAndNoDeadEntries()
        {
            var model = Model();
            var view = model.ByToc(model.Tocs.Single(t => t.EndsWith("Main.fltoc")));
            Assert.Equal(new[]
            {
                "Accounts", "  Add an account", "  Remove an account", "Again", "Money", "  Send", "Snippets", "  note.flsnp"
            }, Lines(view).ToArray());
        }

        [Fact]
        public void ATickOnAFolder_CoversItsTopics_AndTheSameChoiceShowsInBothViews()
        {
            var model = Model();
            var folders = model.ByFolder();
            var toc = model.ByToc(model.Tocs.First());
            model.Check(Row(folders, "accounts"), true);
            Assert.Equal(new[] { "add.htm", "remove.htm" }, Chosen(model));
            Assert.True(model.IsChecked(Row(toc, "Accounts")));
            Assert.True(model.IsChecked(Row(toc, "Again")));
            model.Check(Row(toc, "Again"), false);
            Assert.False(model.IsChecked(Row(folders, "accounts")));
            Assert.Equal(new[] { "remove.htm" }, Chosen(model));
        }

        [Theory]
        [InlineData("remov", new[] { "accounts", "  remove.htm" })]
        [InlineData("ACCOUNTS add", new[] { "accounts", "  add.htm" })]
        [InlineData("transfers", new[] { "transfers", "  send.html" })]
        [InlineData("nothing", new string[0])]
        public void TheFilter_MatchesEveryWordInTheNameOrPath(string filter, string[] shown)
        {
            var model = Model();
            Assert.Equal(shown, Lines(model.Filter(model.ByFolder(), filter)).ToArray());
        }

        [Fact]
        public void SelectAllAndClearAll_WorkOnWhatIsShown_AndSelectAllLeavesSnippets()
        {
            var model = Model();
            var view = model.ByFolder();
            model.SelectAll(model.Filter(view, "acc"));
            Assert.Equal(new[] { "add.htm", "remove.htm" }, Chosen(model));
            model.SelectAll(view);
            Assert.Equal(new[] { "about.htm", "add.htm", "remove.htm", "send.html" }, Chosen(model));
            model.Check(Row(view, "Snippets"), true);
            Assert.Equal(5, model.Count);
            model.ClearAll(model.Filter(view, "note"));
            Assert.Equal(4, model.Count);
            model.ClearAll(view);
            Assert.Equal(0, model.Count);
        }

        [Fact]
        public void ACancelledRead_Stops()
        {
            var model = Model();
            Assert.Throws<System.OperationCanceledException>(() => TopicPickerModel.Load(Project, () => true));
            Assert.Throws<System.OperationCanceledException>(() => model.ByToc(model.Tocs.First(), () => true));
        }

        [Fact]
        public void TheCounts_SayWhatIsSelectedAndShown()
        {
            var model = Model();
            var view = model.ByFolder();
            Assert.Equal("0 of 5 selected", model.Status(view, false));
            model.Select(new[] { Full("Content/about.htm"), Full("Content/unknown.htm") });
            Assert.Equal("1 of 5 selected, 2 shown", model.Status(model.Filter(view, "accounts"), true));
            Assert.Equal("No topics match the filter. 1 of 5 selected", model.Status(model.Filter(view, "zzz"), true));
        }
    }
}
