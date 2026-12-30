using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    [Collection("Core statics")]   // sets Core.Paths.Root and FixConfidence.Table
    public class FixListTests : IDisposable
    {
        // Back to the shipped table for the classes that run after these.
        public void Dispose() { FixConfidence.Table = null; }

        // A table of its own, so that a new measurement changes no test.
        public FixListTests()
        {
            FixConfidence.Table = new List<FixMeasure>
            {
                Measured("Spelling", FixConfidence.Proof, 200, 200, 100),
                Measured("Missing word", FixConfidence.Chosen, 80, 100, 100),
                Measured("Comma", FixConfidence.Chosen, 90, 100, 100),
                Measured("Article", FixConfidence.Chosen, 20, 20, 100),
                Measured("Hyphen", FixConfidence.Chosen, 200, 200, 97),
                Measured("Capital", FixConfidence.Chosen, 200, 200, 79),
                Measured("grammar:spelling", FixConfidence.Check, 200, 200, 100)
            };
        }

        private static FixMeasure Measured(string kind, string source, int right, int total, int left)
        {
            return new FixMeasure { Kind = kind, Source = source, Right = right, Total = total, Left = left, Aimed = 100 };
        }

        [Theory]
        [InlineData("This are new.", 0, 4, "These", "Agreement")]
        [InlineData("I saw these item.", 6, 5, "this", "Agreement")]
        [InlineData("Those file is old.", 0, 5, "That", "Agreement")]
        [InlineData("Open this item.", 5, 4, "that", "Word choice")]
        [InlineData("Then this is done.", 5, 4, "it", "Word choice")]
        public void ADemonstrativeThatChangesNumberIsAgreement(string text, int start, int length, string now, string kind)
        {
            var doc = new XmlDocument();
            doc.LoadXml("<p>" + text + "</p>");
            var edit = new TextEdit { Element = doc.DocumentElement, Original = text, Start = start, Length = length, Text = now };
            Assert.Equal(kind, FixKind.Of(edit, null));
        }

        [Fact]
        public void HighNeedsEnoughRightOnRealText_AndCorrectSentencesLeftAlone()
        {
            Assert.Equal(FixLevel.High, FixConfidence.Level("Spelling", FixConfidence.Proof, null));
            Assert.Equal(FixLevel.High, FixConfidence.Level("Spelling", FixConfidence.Check, null, "grammar:spelling"));
            Assert.Equal(FixLevel.Low, FixConfidence.Level("Article", FixConfidence.Chosen, null));      // all right, but thin
            Assert.Equal(FixLevel.Medium, FixConfidence.Level("Hyphen", FixConfidence.Chosen, null));    // 97 of 100 left alone
            Assert.Equal(FixLevel.Low, FixConfidence.Level("Capital", FixConfidence.Chosen, null));      // 79 of 100 left alone
            Assert.Equal(FixLevel.Low, FixConfidence.Level("Word order", FixConfidence.Chosen, null));   // never aimed at
        }

        [Fact]
        public void TwentyRightOfThirtyIsNotMedium_HoweverWellOtherKindsDid()
        {
            FixConfidence.Table.Add(Measured("End mark", FixConfidence.Chosen, 20, 30, 100));
            Assert.Equal(FixLevel.Low, FixConfidence.Level("End mark", FixConfidence.Chosen, null));
        }

        // Every check and every kind, by every route, against the shipped table: no level is better than that source's own
        // record allows, and a change with two sources never takes the better one.
        [Fact]
        public void NoSourceIsShownBetterThanItsOwnRecordAllows()
        {
            FixConfidence.Table = null;
            var table = FixConfidence.Table;
            var keys = Style.GrammarCheck.Examples.Select(e => e.Rule).Concat(FixKind.All).ToList();
            var routes = FixConfidence.Routes.Concat(new[] { "unknown" }).ToList();
            Assert.All(table, r => Assert.Contains(r.Kind, keys));
            Assert.All(table, r => Assert.Contains(r.Source, routes));

            var levels = new Dictionary<FixSource, FixLevel>();
            foreach (var key in keys)
                foreach (var route in routes)
                {
                    var own = table.Where(r => r.Kind == key && r.Source == route).ToList();
                    var allowed = FixLevel.Low;
                    if (own.Count == 1 && own[0].Total >= 30 && own[0].Aimed > 0)
                    {
                        double right = (double)own[0].Right / own[0].Total, left = (double)own[0].Left / own[0].Aimed;
                        if (FixConfidence.LowerEnd(own[0].Right, own[0].Total) >= 0.70 && left >= 0.80) allowed = FixLevel.Medium;
                        if (right >= 0.95 && left >= 0.98 && FixConfidence.LowerEnd(own[0].Right, own[0].Total) > 0.90) allowed = FixLevel.High;
                    }
                    var source = new FixSource { Key = key, Route = route };
                    var level = FixConfidence.Level(new[] { source }, null, "Spelling", FixConfidence.Proof);
                    Assert.True(level <= allowed, key + " by " + route + " is " + level + ", its record allows " + allowed);
                    levels[source] = level;
                }

            var best = levels.OrderByDescending(p => p.Value).First().Key;
            foreach (var other in levels)
                Assert.Equal(other.Value, FixConfidence.Level(new[] { best, other.Key }, null, "Spelling", FixConfidence.Proof));
            // The walk would pass on a table that trusted nothing.
            Assert.Contains(levels.Values, l => l > FixLevel.Low);
        }

        private static string Folder()
        {
            var path = Path.Combine(Path.GetTempPath(), "fix-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static Suggestion Change(string was, string now, string source = FixConfidence.Chosen, string kind = "Comma")
        {
            var document = new XmlDocument();
            document.LoadXml("<p>a " + was + " b</p>");
            return new Suggestion
            {
                Kind = kind, Source = source, Corrections = new List<TextEdit>(),
                Edits = new List<TextEdit> { new TextEdit { Element = document.DocumentElement, Original = "a " + was + " b", Start = 2, Length = was.Length, Text = now } }
            };
        }

        private static FixCounts Counts(string kind, string source, int changed, int ignored)
        {
            var counts = new FixCounts();
            counts.Add(kind, source, changed, ignored);
            return counts;
        }

        [Fact]
        public void AFewChoicesMoveNothing()
        {
            var shipped = FixConfidence.Level("Missing word", FixConfidence.Chosen, null);
            Assert.Equal(FixLevel.Medium, shipped);
            Assert.Equal(shipped, FixConfidence.Level("Missing word", FixConfidence.Chosen, Counts("Missing word", FixConfidence.Chosen, 0, 9)));
        }

        [Fact]
        public void EnoughIgnoresHideAKind_AndChangesNeverRaiseIt()
        {
            Assert.Equal(FixLevel.Hidden, FixConfidence.Level("Missing word", FixConfidence.Chosen, Counts("Missing word", FixConfidence.Chosen, 0, 45)));
            Assert.Equal(FixLevel.Low, FixConfidence.Level("Missing word", FixConfidence.Chosen, Counts("Missing word", FixConfidence.Chosen, 0, 12)));
            Assert.Equal(FixLevel.Medium, FixConfidence.Level("Missing word", FixConfidence.Chosen, Counts("Missing word", FixConfidence.Chosen, 400, 0)));
        }

        [Fact]
        public void TheSameReplacementIgnoredThreeTimesStops_InThatProjectOnly_AndTheFileHoldsNoWords()
        {
            Core.Paths.Root = Folder();
            var memory = FixMemory.Open(null, @"C:\one");
            var change = Change("kumquat", "persimmon");
            for (var i = 0; i < 2; i++) memory.Record(change, false);
            Assert.False(memory.Stopped(change));
            memory.Record(change, false);
            Assert.True(FixMemory.Open(null, @"C:\one").Stopped(change));
            Assert.False(FixMemory.Open(null, @"C:\two").Stopped(change));
            var file = File.ReadAllText(Path.Combine(Core.Paths.Root, "fix-choices.json"));
            Assert.DoesNotContain("kumquat", file);
            Assert.DoesNotContain("persimmon", file);
            Assert.DoesNotContain("one", file.Replace("None", ""));
        }

        [Fact]
        public void KeepingAKindIgnoresItsCounts()
        {
            Core.Paths.Root = Folder();
            var memory = FixMemory.Open(null, null);
            for (var i = 0; i < 45; i++) memory.Record(Change("x" + i, "y", FixConfidence.Chosen, "Missing word"), false);
            Assert.Equal(FixLevel.Hidden, FixConfidence.Level("Missing word", FixConfidence.Chosen, memory.Counts()));
            memory.Keep("Missing word");
            Assert.Equal(FixLevel.Medium, FixConfidence.Level("Missing word", FixConfidence.Chosen, FixMemory.Open(null, null).Counts()));
        }

        [Fact]
        public void TheTeamsCountsAreRead_AndNothingElseInTheirFilesIsTrusted()
        {
            Core.Paths.Root = Folder();
            var guide = Folder();
            var team = Path.Combine(guide, @"FlareAI\fix-choices");
            Directory.CreateDirectory(team);
            Action<string, string> write = (name, text) => File.WriteAllText(Path.Combine(team, name), text);
            write(Guid.NewGuid().ToString("N") + ".json", "{\"counts\":{\"Comma|chosen\":[1000000,3]}}");
            write(Guid.NewGuid().ToString("N") + ".json", "{\"counts\":{\"Comma|chosen\":[-5,1],\"Comma|split\":[\"9\",9],\"../..|chosen\":[1,1],\"Comma|chosen|x\":[1,1]}}");
            write(Guid.NewGuid().ToString("N") + ".json", "not json");
            write(Guid.NewGuid().ToString("N") + ".json", "{\"counts\":{\"Comma|chosen\":[999999999999999999999,1]}}");
            write(Guid.NewGuid().ToString("N") + ".json", "{\"counts\":{\"Comma|chosen\":[7,7]}," + new string(' ', 70000) + "\"x\":1}");
            write("evil.json", "{\"counts\":{\"Comma|chosen\":[50,50]}}");

            var memory = FixMemory.Open(guide, null);
            int changed, ignored;
            Assert.True(memory.Counts().Get("Comma", FixConfidence.Chosen, out changed, out ignored));
            Assert.Equal(100, changed);
            Assert.Equal(3, ignored);
            Assert.False(memory.Counts().Get("Comma", FixConfidence.Split, out changed, out ignored));

            memory.Record(Change("x", "y"), true);
            Assert.True(memory.Counts().Get("Comma", FixConfidence.Chosen, out changed, out ignored));
            Assert.Equal(101, changed);   // the writer's own, once
            Assert.Equal(7, Directory.GetFiles(team).Length);
        }
    }
}
