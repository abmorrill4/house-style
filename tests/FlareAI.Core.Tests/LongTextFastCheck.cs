using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using FlareAI.TestKit;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// The fast check for long text: each step that reads a paragraph or a topic takes about four times as long for
    /// four times the text. Run it with <c>dotnet test tests/FlareAI.Core.Tests --filter "FullyQualifiedName~LongTextFastCheck"</c>.
    /// A step that compares every word with every other word is fine on an ordinary paragraph and takes minutes on a
    /// very long one (#633), which no test with a short paragraph shows.
    /// </summary>
    [Collection("Core statics")]
    public class LongTextFastCheck
    {
        private readonly ITestOutputHelper _output;
        public LongTextFastCheck(ITestOutputHelper output) { _output = output; }

        // Steps known to fall behind on long text, each with its issue. When a step listed here keeps pace again the
        // test fails until its line is removed, so the list can't go out of date.
        private static readonly Dictionary<string, int> FallsBehind = new Dictionary<string, int>
        {
            { "grammar checks without AI, one paragraph", 633 },
            { "word changes between two versions of a paragraph", 633 },
            { "lint, one paragraph", 636 },
            { "readable diff of two versions of a paragraph", 636 },
            { "plan word edits for a rewritten paragraph", 636 },
        };

        private static readonly Dictionary<string, Step> Steps = new[]
        {
            new Step("lint, one paragraph", 8000, n => { var e = Engine(); var t = new List<string> { Prose(n) }; return () => e.Lint(t, new List<int>(), null); }),
            new Step("lint, many paragraphs", 8000, n => { var e = Engine(); var t = Enumerable.Range(0, n / 160).Select(i => Prose(160)).ToList(); return () => e.Lint(t, new List<int>(), null); }),
            new Step("grammar checks without AI, one paragraph", 2000, n => { var t = Prose(n); return () => GrammarCheck.Of(t, new GrammarContext { Spelling = WindowsSpelling.Instance, Language = "en-US", IsParagraph = true }); }),
            new Step("word changes between two versions of a paragraph", 2000, n => { string a = Prose(n), b = a.Replace("utilize", "use"); return () => TextChanges.Diff(a, b); }),
            new Step("readable diff of two versions of a paragraph", 16000, n => { string a = Prose(n), b = a.Replace("utilize", "use"); return () => ReadableDiff.OfText(a, b); }),
            new Step("validate a rewritten paragraph", 16000, n => { var a = Paragraph(Prose(n)); var b = Paragraph(Prose(n).Replace("utilize", "use")); return () => XhtmlValidator.Validate(a, b); }),
            new Step("plan word edits for a rewritten paragraph", 64000, n => { var a = Paragraph(Prose(n)); var b = Paragraph(Prose(n).Replace("utilize", "use")); return () => WordDiff.Plan(a, b, a); }),
        }.ToDictionary(s => s.Name);

        public static IEnumerable<object[]> StepNames() { return Steps.Keys.Select(k => new object[] { k }); }

        [Theory]
        [MemberData(nameof(StepNames))]
        public void FourTimesTheText_TakesAboutFourTimesAsLong(string name)
        {
            var step = Steps[name];
            var measured = Timed(() => Scaling.Of(step.Prepare, step.Size));
            _output.WriteLine(name + ": " + measured);

            int issue;
            if (FallsBehind.TryGetValue(name, out issue))
                Assert.False(measured.ClearlyKeepsPace, name + " now keeps pace with its text (" + measured + "). Remove it from FallsBehind, and close #" + issue + " if it was the last.");
            else
                Assert.True(measured.KeepsPace, name + " falls behind on long text: " + measured);
        }

        [Fact]
        public void EveryKnownSlowStepIsAStep()
        {
            Assert.All(FallsBehind.Keys, k => Assert.Contains(k, Steps.Keys));
            Assert.All(FallsBehind.Values, issue => Assert.True(issue > 0, "a step that falls behind names its issue"));
        }

        // The measure itself: it must flag work that compares every part with every other part, and pass work that
        // reads its input once or sorts it.
        [Fact]
        public void TheMeasure_FlagsEveryPartAgainstEveryOther_AndPassesOnceThroughAndSorting()
        {
            var once = Scaling.Of(n => { var t = Prose(n * 40); return () => t.Count(c => c == 'e'); }, 8000);
            var sorting = Scaling.Of(n => { var r = new Random(7); var t = Enumerable.Range(0, n * 4).Select(i => r.Next()).ToArray(); return () => { var copy = (int[])t.Clone(); Array.Sort(copy); }; }, 8000);
            var pairs = Scaling.Of(n => { var t = Prose(n); return () => { var same = 0; for (var i = 0; i < t.Length; i++) for (var j = 0; j < t.Length; j++) if (t[i] == t[j]) same++; }; }, 2000);
            _output.WriteLine("once through: " + once + "\nsorting: " + sorting + "\nevery pair: " + pairs);

            Assert.True(once.KeepsPace, "once through: " + once);
            Assert.True(sorting.KeepsPace, "sorting: " + sorting);
            Assert.False(pairs.KeepsPace, "every pair: " + pairs);
            Assert.Throws<InvalidOperationException>(() => Scaling.Of(n => () => { }, 8000));   // work that does nothing is not a pass
        }

        // A step that hangs must fail by name, not hold up the run until the five-minute limit ends it.
        private static Scaling.Measured Timed(Func<Scaling.Measured> measure)
        {
            Scaling.Measured result = null;
            Exception error = null;
            var thread = new Thread(() => { try { result = measure(); } catch (Exception e) { error = e; } }) { IsBackground = true };
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "still running after 90 seconds");
            if (error != null) throw new InvalidOperationException("the step threw: " + error.Message, error);
            return result;
        }

        private sealed class Step
        {
            public readonly string Name; public readonly int Size; public readonly Func<int, Action> Prepare;
            public Step(string name, int size, Func<int, Action> prepare) { Name = name; Size = size; Prepare = prepare; }
        }

        private static StyleEngine Engine()
        {
            var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (!File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
            var guide = Path.Combine(d.FullName, "styleguide");
            var engine = new StyleEngine(new[] { guide }, guide);
            engine.Lint(new List<string> { "Ready." }, new List<int>(), null);
            return engine;
        }

        // Ordinary help text with a few things for the checks to find, cut to the length asked for.
        private static string Prose(int chars)
        {
            const string sentences = "To configure the server, click Settings and then select the option that you want to use. "
                + "The file are saved in the the folder, and you can utilize it later. ";
            var text = new StringBuilder();
            while (text.Length < chars) text.Append(sentences);
            return text.ToString(0, chars);
        }

        private static List<XmlNode> Paragraph(string text)
        {
            return XhtmlFragment.ParseInto("<p>" + text.Replace("Settings", "<b>Settings</b>") + "</p>", new XmlDocument { PreserveWhitespace = true }).ToList();
        }
    }
}
