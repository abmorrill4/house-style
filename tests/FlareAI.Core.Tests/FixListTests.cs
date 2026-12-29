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
    public class FixListTests
    {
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
        public void EnoughIgnoresHideAKind_AndEnoughChangesMakeItHigh()
        {
            Assert.Equal(FixLevel.Hidden, FixConfidence.Level("Missing word", FixConfidence.Chosen, Counts("Missing word", FixConfidence.Chosen, 0, 45)));
            Assert.Equal(FixLevel.Low, FixConfidence.Level("Missing word", FixConfidence.Chosen, Counts("Missing word", FixConfidence.Chosen, 0, 12)));
            Assert.Equal(FixLevel.High, FixConfidence.Level("Missing word", FixConfidence.Chosen, Counts("Missing word", FixConfidence.Chosen, 400, 0)));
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
