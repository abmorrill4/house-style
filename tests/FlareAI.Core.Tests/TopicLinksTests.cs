using System;
using FlareAI.TestKit;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    [Collection("Core statics")]
    public class TopicLinksTests : ProjectFilesFixture
    {
        private string Repointed(string from, string to, params string[] files)
        {
            var sources = Sources();
            TopicLinks.Repoint(sources, new[] { new LinkMove(Full(from), Full(to)) });
            var change = new ProjectChange(Project, "test");
            sources.AddTo(change);
            change.Apply();
            return string.Join("\n", files.Select(Read).ToArray());
        }

        [Theory]
        // the file with the link, the link, the topic's new place, the link after
        [InlineData("Content/a/x.htm", "old.htm", "Content/a/new.htm", "new.htm")]
        [InlineData("Content/a/x.htm", "./old.htm", "Content/a/new.htm", "./new.htm")]
        [InlineData("Content/x.htm", "a/old.htm", "Content/a/new.htm", "a/new.htm")]
        [InlineData("Content/b/c/x.htm", "../../a/old.htm", "Content/a/new.htm", "../../a/new.htm")]
        [InlineData("Content/b/x.htm", "..\\a\\old.htm", "Content/a/new.htm", "..\\a\\new.htm")]
        [InlineData("Content/b/x.htm", "../a/old.htm", "Content/new.htm", "../new.htm")]
        [InlineData("Content/b/x.htm", "../a/old.htm", "Content/b/c/new.htm", "c/new.htm")]
        [InlineData("Content/b/x.htm", "/Content/a/old.htm", "Content/c/new.htm", "/Content/c/new.htm")]
        [InlineData("Content/b/x.htm", "../a/old.htm#step-2", "Content/a/new.htm", "../a/new.htm#step-2")]
        [InlineData("Content/b/x.htm", "../A/OLD.htm", "Content/a/new.htm", "../A/new.htm")]
        [InlineData("Content/b/x.htm", "../a/old.htm", "Content/a/New topic.htm", "../a/New%20topic.htm")]
        [InlineData("Content/b/x.htm", "../a/old.htm", "Content/a/R&amp;D #1 100%.htm", "../a/R&amp;D%20%231%20100%25.htm")]
        [InlineData("Content/b/x.htm", "../a/old.htm||../a/keep.htm", "Content/a/new.htm", "../a/new.htm||../a/keep.htm")]
        public void EveryFormOfALink_FollowsTheTopic(string file, string link, string to, string expected)
        {
            var target = to.Replace("&amp;", "&");
            Topic("Content/a/old.htm", "<p>Old.</p>");
            Topic(file, "<p><a href=\"" + link + "\">see</a></p>");
            Assert.Contains("href=\"" + expected + "\"", Repointed("Content/a/old.htm", target, file));
        }

        [Theory]
        [InlineData("../a/My%20old%20topic.htm", "../a/My%20new%20topic.htm")]
        [InlineData("../a/My old topic.htm", "../a/My new topic.htm")]
        public void SpacesAreWrittenAsTheLinkHadThem(string link, string expected)
        {
            Topic("Content/a/My old topic.htm", "<p>Old.</p>");
            Topic("Content/b/x.htm", "<p><a href=\"" + link + "\">see</a></p>");
            Assert.Contains("href=\"" + expected + "\"", Repointed("Content/a/My old topic.htm", "Content/a/My new topic.htm", "Content/b/x.htm"));
        }

        [Fact]
        public void EncodedLettersAreFound_AndStayEncoded()
        {
            Topic("Content/caf\u00e9.htm", "<p>Old.</p>");
            Topic("Content/x.htm", "<p><a href=\"caf%C3%A9.htm\">see</a></p>");
            Assert.Contains("href=\"th%C3%A9.htm\"", Repointed("Content/caf\u00e9.htm", "Content/th\u00e9.htm", "Content/x.htm"));
        }

        [Fact]
        public void AFileNamedWithPercent20_IsNotTakenForASpace()
        {
            Topic("Content/My topic.htm", "<p>Spaced.</p>");
            Topic("Content/My%20topic.htm", "<p>Literal.</p>");
            Topic("Content/x.htm", "<p><a href=\"My%20topic.htm\">see</a></p>");
            Assert.Empty(TopicLinks.Find(Sources(), Full("Content/My topic.htm")));
            Assert.Single(TopicLinks.Find(Sources(), Full("Content/My%20topic.htm")));
        }

        [Fact]
        public void EveryKindOfFileAndLink_IsFound()
        {
            Topic("Content/a/old.htm", "<p><a href=\"#top\">top</a></p>");
            Topic("Content/x.htm",
                "<p MadCap:conditions=\"Default.Print\"><a href=\"a/old.htm\">link</a></p>\r\n"
                + "<p><MadCap:xref href=\"a/old.htm#step\">see <span MadCap:conditions=\"Default.Web\">this</span></MadCap:xref></p>\r\n"
                + "<MadCap:relatedTopics><MadCap:relatedTopic href=\"a/old.htm\" /></MadCap:relatedTopics>\r\n"
                + "<p><MadCap:popup><a href='a/old.htm'>popup</a></MadCap:popup></p>\r\n"
                + "<!-- <a href=\"a/old.htm\">commented out</a> -->\r\n"
                + "<p><a href=\"http://example.com/a/old.htm\">web</a> <a href=\"../../a/old.htm\">outside</a> <a href=\"//server/a/old.htm\">share</a> <img src=\"a/old.png\" alt=\"a/old.htm\" /></p>");
            Write("Content/Resources/Snippets/note.flsnp", "<html><body><p><a href=\"../../a/old.htm\">x</a></p></body></html>");
            Write("Project/TOCs/Main.fltoc", "<CatapultToc Version=\"1\"><TocEntry Title=\"Old\" Link=\"/Content/a/old.htm\" conditions=\"Default.Print\"><TocEntry Title=\"Step\" Link=\"/Content/a/old.htm#step\" /></TocEntry></CatapultToc>");
            Write("Project/Advanced/Sequence.flbrs", "<CatapultToc Version=\"1\"><TocEntry Title=\"Old\" Link=\"/Content/a/old.htm\" /></CatapultToc>", Encoding.Unicode);
            Write("Project/Advanced/Alias.flali", "<CatapultAliasFile><Map Name=\"old\" Link=\"/Content/a/old.htm\" ResolvedId=\"1000\" /></CatapultAliasFile>");
            Write("Project/Targets/Web.fltar", "<CatapultTarget Version=\"1\" StartTopic=\"/Content/a/old.htm\" />");
            Write("Project/Advanced/Table.flrtl", "<CatapultRelationshipTable><tbody><tr><td><link href=\"/Content/a/old.htm\" /></td></tr></tbody></CatapultRelationshipTable>");
            Write("Output/copy.htm", "<html><body><a href=\"../Content/a/old.htm\">built</a></body></html>");
            Write("Content/Reports/kept.htm", "<html><body><a href=\"../a/old.htm\">the writer's folder</a></body></html>");

            var found = TopicLinks.Find(Sources(), Full("Content/a/old.htm"));

            var byFile = found.GroupBy(l => Path.GetFileName(l.File)).ToDictionary(g => g.Key, g => g.Count());
            Assert.Equal(4, byFile["x.htm"]);
            Assert.Equal(2, byFile["Main.fltoc"]);
            Assert.Equal(1, byFile["note.flsnp"]);
            Assert.Equal(1, byFile["Sequence.flbrs"]);
            Assert.Equal(1, byFile["Alias.flali"]);
            Assert.Equal(1, byFile["Web.fltar"]);
            Assert.Equal(1, byFile["Table.flrtl"]);
            Assert.Equal(1, byFile["kept.htm"]);
            Assert.Equal(1, byFile["old.htm"]);
            Assert.Equal(9, byFile.Count);
            Assert.Equal(2, TopicLinks.Find(Sources(), Full("Content/a/old.htm"), "step").Count);

            var sources = Sources();
            TopicLinks.Repoint(sources, new[] { new LinkMove(Full("Content/a/old.htm"), Full("Content/b/new.htm")) });
            Assert.Equal(8, sources.Edited.Count);   // the topic's own "#top" stays as it is
        }

        [Fact]
        public void ASnippetCanBeMoved()
        {
            Write("Content/Resources/Snippets/note.flsnp", "<html><body><p>Note.</p></body></html>");
            Topic("Content/x.htm", "<MadCap:snippetBlock src=\"Resources/Snippets/note.flsnp\" /><p><MadCap:snippetText src=\"Resources/Snippets/note.flsnp\" /></p>");
            var after = Repointed("Content/Resources/Snippets/note.flsnp", "Content/Resources/Snippets/warning.flsnp", "Content/x.htm");
            Assert.Equal(3, after.Split(new[] { "warning.flsnp" }, StringSplitOptions.None).Length);
        }

        [Fact]
        public void ABookmarkCanMoveToAnotherTopic_AndTheOtherLinksStay()
        {
            Topic("Content/guide.htm", "<h2><a name=\"install\"></a>Install</h2><p><a href=\"#install\">below</a> <a href=\"#use\">use</a></p>");
            Topic("Content/b/x.htm", "<p><a href=\"../guide.htm#install\">a</a> <a href=\"../guide.htm#use\">b</a> <a href=\"../guide.htm\">c</a></p>");
            var sources = Sources();
            var changed = TopicLinks.Repoint(sources, new[] { new LinkMove(Full("Content/guide.htm"), "install", Full("Content/b/install.htm"), null) });
            var change = new ProjectChange(Project, "test");
            sources.AddTo(change);
            change.Apply();

            Assert.Equal(2, changed.Changed.Count);
            Assert.Contains("href=\"install.htm\">a</a> <a href=\"../guide.htm#use\">b</a> <a href=\"../guide.htm\">c", Read("Content/b/x.htm"));
            Assert.Contains("href=\"b/install.htm\">below</a> <a href=\"#use\">use", Read("Content/guide.htm"));
        }

        [Fact]
        public void AMovedBookmarkCanBeRenamed_AndAWholeFileMoveKeepsTheOthers()
        {
            Topic("Content/one.htm", "<p>One.</p>");
            Topic("Content/x.htm", "<p><a href=\"one.htm#a\">a</a> <a href=\"one.htm#b\">b</a> <a href=\"one.htm\">c</a></p>");
            var sources = Sources();
            TopicLinks.Repoint(sources, new[]
            {
                new LinkMove(Full("Content/one.htm"), Full("Content/two.htm")),
                new LinkMove(Full("Content/one.htm"), "a", Full("Content/three.htm"), "top")
            });
            var text = Encoding.UTF8.GetString(sources.Edited.Single().ToBytes());
            Assert.Contains("href=\"three.htm#top\">a</a> <a href=\"two.htm#b\">b</a> <a href=\"two.htm\">c", text);
        }

        [Fact]
        public void MovedText_KeepsItsLinksWorkingFromItsNewFolder()
        {
            Topic("Content/a/other.htm", "<p>Other.</p>");
            Write("Content/Resources/Images/p.png", "png");
            var old = Topic("Content/a/old.htm", "<p><a href=\"other.htm#x\">o</a> <img src=\"../Resources/Images/p.png\" /> <a href=\"#here\">h</a> <a href=\"/Content/a/other.htm\">r</a></p>");
            var moved = XmlSource.Parse(File.ReadAllBytes(old), Full("Content/b/c/new.htm"));
            TopicLinks.Rebase(Project, moved, old);
            var text = Encoding.UTF8.GetString(moved.ToBytes());
            Assert.Contains("href=\"../../a/other.htm#x\"", text);
            Assert.Contains("src=\"../../Resources/Images/p.png\"", text);
            Assert.Contains("href=\"#here\"", text);
            Assert.Contains("href=\"/Content/a/other.htm\"", text);
        }

        public static IEnumerable<object[]> Encodings()
        {
            foreach (var newline in new[] { "\r\n", "\n" })
            {
                yield return new object[] { "utf-8", false, newline };
                yield return new object[] { "utf-8", true, newline };
                yield return new object[] { "utf-16", true, newline };
                yield return new object[] { "utf-16BE", true, newline };
                yield return new object[] { "windows-1252", false, newline };
            }
        }

        [Theory]
        [MemberData(nameof(Encodings))]
        public void OnlyTheLinkChanges_InEveryEncoding(string name, bool mark, string newline)
        {
            var encoding = name == "utf-8" ? new UTF8Encoding(mark) : Encoding.GetEncoding(name);
            var text = "<?xml version='1.0' encoding='" + name + "'?>\n<!DOCTYPE html [ <!ENTITY x \"<y>\"> ]>\n<html>\n  <body   >\n\t<p title = 'a>b'>caf\u00e9 &amp; <a  href = 'old.htm' >x</a></p><![CDATA[<a href='old.htm'>]]>\n  </body>\n</html>";
            text = text.Replace("\n", newline);
            Topic("Content/old.htm", "<p>Old.</p>");
            var path = Write("Content/x.htm", text, encoding);
            var before = File.ReadAllBytes(path);

            var sources = Sources();
            TopicLinks.Repoint(sources, new[] { new LinkMove(Full("Content/old.htm"), Full("Content/new.htm")) });
            var after = sources.Edited.Single().ToBytes();

            var expected = encoding.GetPreamble().Concat(encoding.GetBytes(text.Replace("href = 'old.htm'", "href = 'new.htm'"))).ToArray();
            Assert.Equal(expected, after);
            Assert.Equal(before, File.ReadAllBytes(path));
        }

        [Fact]
        public void OnlyLinksAreRewritten_WhateverElseNamesAFile()
        {
            // Folders beside the topic with the names that attributes hold.
            Write("Content/a/note/x.txt", "x");
            Write("Content/a/Images/p.png", "png");
            Topic("Content/a/other.htm", "<p>Other.</p>");
            var old = Topic("Content/a/old.htm",
                "<p class=\"note\" id=\"Images\"><a name=\"note\"></a><MadCap:keyword term=\"note\" /><img src=\"Images/p.png\" alt=\"note\" /> <a href=\"other.htm\">o</a></p>");
            var moved = XmlSource.Parse(File.ReadAllBytes(old), Full("Content/b/old.htm"));

            var result = TopicLinks.Rebase(Project, moved, old);

            var expected = File.ReadAllText(old).Replace("src=\"Images/p.png\"", "src=\"../a/Images/p.png\"").Replace("href=\"other.htm\"", "href=\"../a/other.htm\"");
            Assert.Equal(expected, Encoding.UTF8.GetString(moved.ToBytes().Skip(3).ToArray()));
            Assert.Equal(2, result.Changed.Count);
            Assert.Empty(result.NotHandled);
        }

        [Fact]
        public void AnAttributeThatIsNotAKnownLink_IsReportedAndLeft()
        {
            Topic("Content/old.htm", "<p>Old.</p>");
            var x = Topic("Content/x.htm", "<p data-see=\"old.htm\" title=\"old.htm\" data-from-content=\"old.htm#a\">x</p>");
            var result = TopicLinks.Repoint(Sources(), new[] { new LinkMove(Full("Content/old.htm"), Full("Content/new.htm")) });
            Assert.Empty(result.Changed);
            Assert.Equal(new[] { "data-see", "data-from-content" }, result.NotHandled.Select(l => l.Attribute).ToArray());
            Assert.NotEmpty(TopicLinks.Find(Sources(), Full("Content/old.htm")));
            Assert.All(TopicLinks.Find(Sources(), Full("Content/old.htm")), l => Assert.False(l.Handled));
        }

        [Fact]
        public void UrlsInStylesAndStyleSheets_AndSrcsets_FollowTheFile()
        {
            Write("Content/Resources/Images/old.png", "png");
            Write("Content/Resources/Images/keep.png", "png");
            var sheet = "/* url('../Images/old.png') */\r\n@import \"old.png\";\r\np { background: url(../Images/old.png); }\r\n"
                        + "h1 { background: url( \"../Images/old.png\" ) } h2 { background: url('../Images/keep.png') }\r\n";
            Write("Content/Resources/Stylesheets/s.css", sheet);
            Topic("Content/x.htm", "<style>p { background: url('Resources/Images/old.png'); }</style>"
                + "<p style=\"background: url('Resources/Images/old.png')\">x</p><p style=\"b: url(&quot;Resources/Images/old.png&quot;)\">y</p>"
                + "<img srcset=\"Resources/Images/keep.png 1x, Resources/Images/old.png 2x\" />");
            var sources = Sources();

            var result = TopicLinks.Repoint(sources, new[] { new LinkMove(Full("Content/Resources/Images/old.png"), Full("Content/Resources/Images/new one.png")) });

            Assert.Empty(result.NotHandled);
            Assert.Equal(6, result.Changed.Count);
            var change = new ProjectChange(Project, "test");
            sources.AddTo(change);
            change.Apply();
            Assert.Equal(sheet.Replace("url(../Images/old.png)", "url(../Images/new%20one.png)").Replace("( \"../Images/old.png\" )", "( \"../Images/new one.png\" )"),
                         Read("Content/Resources/Stylesheets/s.css"));
            var topic = Read("Content/x.htm");
            Assert.DoesNotContain("old.png", topic);
            Assert.Contains("keep.png 1x, Resources/Images/new%20one.png 2x", topic);
            Assert.Contains("url(&quot;Resources/Images/new one.png&quot;)", topic);
        }

        [Fact]
        public void FormsThatAreNotRewritten_AreReported()
        {
            Topic("Content/a/old.htm", "<p>Old.</p>");
            Topic("Content/x.htm", "<p><a href=\"[%=General.Folder%]/old.htm\">v</a> <a href=\"a/[%=General.Name%].htm\">w</a></p>");
            Write("Content/Resources/Scripts/go.js", "location = 'a/old.htm';");
            Write("Project/VariableSets/General.flvar", "<CatapultVariableSet><Variable Name=\"Start\">/Content/a/old.htm</Variable></CatapultVariableSet>");
            Write("Project/Advanced/words.mcsyns", "<MadCapSynonyms><Directional Source=\"a/old.htm\" /></MadCapSynonyms>");

            var result = TopicLinks.Repoint(Sources(), new[] { new LinkMove(Full("Content/a/old.htm"), Full("Content/a/new.htm")) });

            Assert.Empty(result.Changed);
            Assert.Equal(new[] { "General.flvar", "go.js", "words.mcsyns", "x.htm", "x.htm" },
                         result.NotHandled.Select(l => Path.GetFileName(l.File)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray());
        }

        [Fact]
        public void CssIsReadAsCss_SoWhatLooksLikeACommentInAStringIsNot()
        {
            Write("Content/b.png", "png");
            var sheet = "a::after { content: \"/*\"; }\r\nb { background: url(b.png) }\r\n/* url(b.png) */\r\nc { content: \"url(b.png)\" }\r\n"
                        + "d { content: '*/' } e { background: URL( 'b.png' ) }\r\n";
            Write("Content/s.css", sheet);
            var sources = Sources();
            var result = TopicLinks.Repoint(sources, new[] { new LinkMove(Full("Content/b.png"), Full("Content/z.png")) });
            Assert.Equal(2, result.Changed.Count);
            Assert.Equal(sheet.Replace("url(b.png) }", "url(z.png) }").Replace("URL( 'b.png' )", "URL( 'z.png' )"),
                         Encoding.UTF8.GetString(sources.Edited.Single().ToBytes().Skip(3).ToArray()));
        }

        [Fact]
        public void LinksThatCantBeRewritten_AreReportedRatherThanPassedOver()
        {
            Topic("Content/t.htm", "<p>T.</p>");
            Topic("Content/x.htm", "<p><a href=\"t.htm \">space</a> <span onclick=\"window.open('t.htm')\">click</span></p>\r\n"
                                   + "<script>var page = \"t.htm\";</script><p style=\"background: url('t.htm ')\">s</p>");
            Write("Content/notes.md", "[x](t.htm)");
            Write("Content/page.xhtml", "<html><body><a href=\"t.htm\">x</a></body></html>");
            Write("Project/Glossaries/g.flglo", "<CatapultGlossary><GlossaryEntry><Definition Link=\"/Content/t.htm\">d</Definition></GlossaryEntry></CatapultGlossary>");
            Write("Project/Advanced/r.flrtb", "<reltable><relrow><relcell><topicref href=\"../../Content/t.htm\" /></relcell></relrow></reltable>");

            var result = TopicLinks.Repoint(Sources(), new[] { new LinkMove(Full("Content/t.htm"), Full("Content/u.htm")) });

            Assert.Empty(result.Changed);
            Assert.Equal(new[] { "g.flglo", "notes.md", "page.xhtml", "r.flrtb", "x.htm", "x.htm", "x.htm", "x.htm" },
                         result.NotHandled.Select(l => Path.GetFileName(l.File)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray());
        }

        [Fact]
        public void CssEscapesAndSpacedBookmarksAreReported_AndImageSetIsRewritten()
        {
            Write("Content/b c.png", "png");
            Topic("Content/t.htm", "<p>T.</p>");
            Write("Content/s.css", "a { x: url(b\\ c.png) }\r\nb { x: url(\"b\\20 c.png\") }\r\nc { x: image-set(\"b c.png\" 1x, url('b c.png') type(\"image/png\") 2x) }\r\n");
            var sources = Sources();
            var css = TopicLinks.Repoint(sources, new[] { new LinkMove(Full("Content/b c.png"), Full("Content/z.png")) });
            Assert.Equal(2, css.NotHandled.Count);
            Assert.Equal(2, css.Changed.Count);
            Assert.Contains("image-set(\"z.png\" 1x, url('z.png') type(\"image/png\") 2x)", Encoding.UTF8.GetString(sources.Edited.Single().ToBytes()));

            Topic("Content/x.htm", "<h2 id=\"x\">X</h2><p><a href=\" #x\">spaced</a></p>");
            var found = TopicLinks.Repoint(Sources(), new[] { new LinkMove(Full("Content/x.htm"), "x", Full("Content/t.htm"), "x") });
            Assert.Equal(" #x".Trim(), Assert.Single(found.NotHandled).Value);
        }

        [Fact]
        public void ManyEditsInOneFileStayQuick()
        {
            var bytes = Encoding.UTF8.GetBytes("<r>" + string.Concat(Enumerable.Repeat("<a h=\"x\"/>", 100000)) + "</r>");
            var source = XmlSource.Parse(bytes, Full("Content/big.htm"));
            byte[] result = null;
            var cpu = CpuTime.Of(() =>
            {
                foreach (var e in source.Elements.Skip(1)) source.Replace(e.Attributes[0].ValueStart, 1, "y");
                result = source.ToBytes();
            });
            Assert.True(cpu < TimeSpan.FromSeconds(5), cpu.ToString());
            Assert.Equal(bytes.Length, result.Length);
            Assert.Throws<InvalidOperationException>(() => source.Replace(source.Elements[500].Attributes[0].ValueStart, 1, "z"));
        }

        [Fact]
        public void SplittingATopic_KeepsBookmarkLinksWorkingBothWays()
        {
            var old = Topic("Content/guide.htm",
                "<p><a href=\"#install\">went</a> <a href=\"#use\">stayed</a></p>\r\n"
                + "<h2><a name=\"use\"></a>Use</h2>\r\n<h2><a name=\"install\"></a>Install</h2><p><a href=\"#use\">back</a> <a href=\"#install\">here</a> "
                + "<a href=\"guide.htm#install\">named</a> <a href=\"guide.htm#use\">other</a> <a href=\"#nowhere\">broken</a></p>");
            var part = "<html><body><h2><a name=\"install\"></a>Install</h2><p><a href=\"#use\">back</a> <a href=\"#install\">here</a> "
                       + "<a href=\"guide.htm#install\">named</a> <a href=\"guide.htm#use\">other</a> <a href=\"#nowhere\">broken</a></p></body></html>";
            var sources = Sources();

            var staying = TopicLinks.Repoint(sources, new[] { new LinkMove(old, "install", Full("Content/parts/install.htm"), "install") });
            var moved = XmlSource.Parse(Encoding.UTF8.GetBytes(part), Full("Content/parts/install.htm"));
            var going = TopicLinks.Rebase(Project, moved, old);

            var stayed = Encoding.UTF8.GetString(sources.Edited.Single().ToBytes());
            Assert.Contains("href=\"parts/install.htm#install\">went</a> <a href=\"#use\">stayed", stayed);
            Assert.Empty(staying.NotHandled);
            Assert.Contains("<a href=\"../guide.htm#use\">back</a> <a href=\"#install\">here</a> <a href=\"#install\">named</a> "
                            + "<a href=\"../guide.htm#use\">other</a> <a href=\"#nowhere\">broken</a>", Encoding.UTF8.GetString(moved.ToBytes()));
            Assert.Empty(going.NotHandled);

            // The same folder, where only the bare bookmarks need it.
            var beside = XmlSource.Parse(Encoding.UTF8.GetBytes(part), Full("Content/install.htm"));
            TopicLinks.Rebase(Project, beside, old);
            Assert.Contains("href=\"guide.htm#use\">back</a> <a href=\"#install\">here</a> <a href=\"#install\">named</a>", Encoding.UTF8.GetString(beside.ToBytes()));
        }

        [Fact]
        public void APathFromAFileNeverNamesAnotherHostOrLeavesTheProject()
        {
            var share = new ProjectFolder(@"\\hs-no-such-host\share\Project");
            Assert.Null(share.TryRequire(@"\\hs-other-host\share\x.htm"));
            Assert.Null(share.TryRequire("//hs-other-host/share/Project/x.htm"));
            Assert.Null(share.TryRequire(@"\\hs-no-such-host\share\Project\..\x.htm"));
            Assert.Null(Project.TryRequire(@"\\hs-no-such-host\share\x.htm"));
            Assert.Null(Project.TryRequire(Full("Content/../../x.htm")));
        }

        [Fact]
        public void AJunctionOutOfTheProject_IsNotEnteredAndIsNamed()
        {
            var outside = Path.Combine(Temp, "outside");
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "x.htm"), "<html />");
            Directory.CreateDirectory(Full("Content"));
            FlareAI.Core.Update.Junction.Create(Full("Content/out"), outside);
            try
            {
                Assert.Null(Project.TryRequire(Full("Content/out/x.htm")));
                var sources = Sources();
                Assert.DoesNotContain(sources.All(), s => s.Path.EndsWith("x.htm"));
                Assert.Equal(Full("Content/out"), sources.Unreadable.Single());
            }
            finally { FlareAI.Core.Update.Junction.Remove(Full("Content/out")); }
        }

        [Fact]
        public void AFolderThatMayNotBeOpened_IsNamedRatherThanThrown()
        {
            Topic("Content/closed/x.htm", "<p>x</p>");
            var folder = new DirectoryInfo(Full("Content/closed"));
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.ListDirectory, AccessControlType.Deny);
            var security = folder.GetAccessControl();
            security.AddAccessRule(rule);
            folder.SetAccessControl(security);
            try
            {
                var sources = Sources();
                sources.All();
                Assert.Equal(folder.FullName, sources.Unreadable.Single());
                Assert.Empty(TocFile.Files(Project));
            }
            finally
            {
                security.RemoveAccessRule(rule);
                folder.SetAccessControl(security);
            }
        }

        [Fact]
        public void AFileThatCantBeRead_IsNamed()
        {
            Write("Content/broken.htm", "<html><body><p>no end</body></html>");
            var sources = Sources();
            sources.All();
            Assert.Equal(Full("Content/broken.htm"), sources.Unreadable.Single());
        }
    }
}
