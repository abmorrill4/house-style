using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Correct technical sentences written to trip the checks that read a few words around a place: product names that end
    /// in "s", "setup" and "login" as nouns, paths, addresses, commands, headings and list fragments.
    /// </summary>
    public class MustStaySilentTests
    {
        private static readonly string[] Narrow =
        {
            GrammarCheck.Demonstrative, GrammarCheck.SentenceVerb, GrammarCheck.AuxiliaryForm, GrammarCheck.RepeatedPhrase,
            GrammarCheck.TwoWords, GrammarCheck.LookAlike, GrammarCheck.MethodSpace, GrammarCheck.ProductName, GrammarCheck.KnownCasing
        };

        private readonly ITestOutputHelper _out;
        public MustStaySilentTests(ITestOutputHelper output) { _out = output; }

        private static IEnumerable<string> Sentences()
        {
            return File.ReadAllLines(Path.Combine(AiCostTests.Repo, "tests", "grammar", "must-stay-silent.txt"))
                .Where(l => l.Trim().Length > 0 && !l.StartsWith("#", StringComparison.Ordinal));
        }

        [Fact]
        public void The_narrow_checks_say_nothing()
        {
            var glossary = new[] { "macOS", "iOS", "Linux", "GitHub", "JavaScript", "PowerShell" };
            var said = new List<string>();
            foreach (var text in Sentences())
                foreach (var f in GrammarCheck.Of(text, new GrammarContext
                {
                    Language = "en-US", IsParagraph = true, Spelling = new AnyWordSpeller(),
                    AsNamed = GrammarCheck.Names(glossary), AsWritten = GrammarCheck.Forms(text, glossary)
                }).Where(f => Narrow.Contains(f.RuleId)))
                    said.Add(text + " | " + f.RuleId + " '" + text.Substring(f.Start, f.Length) + "' to '" + f.Replacement + "'");
            Assert.True(said.Count == 0, string.Join("\n", said.ToArray()));
        }

        [Fact]
        public void The_glossary_says_nothing()
        {
            var guide = Path.Combine(AiCostTests.Repo, "styleguide");
            var engine = new StyleEngine(new[] { guide }, guide);
            var said = Sentences().SelectMany(text => engine.Lint(new[] { text }, null, null)
                .Where(h => h.Rule.EndsWith("GlossaryTerms", StringComparison.Ordinal)).Select(h => text + " | '" + h.Match + "'")).ToList();
            Assert.True(said.Count == 0, string.Join("\n", said.ToArray()));
        }

        // The same judgement lets Change All make a change, so a name must not be proven a plural there either.
        [Theory]
        [InlineData("Teams", "shows", "show", " a notification.")]
        [InlineData("Pages", "has", "have", " a template.")]
        [InlineData("Actions", "requires", "require", " a file.")]
        public void A_product_name_proves_no_change(string subject, string was, string now, string rest)
        {
            Assert.False(GrammarCheck.Proves(subject + " ", was, now, rest, new AnyWordSpeller(), "en-US"));
        }

        // Names are words the dictionary knows only with their capitals.
        private sealed class AnyWordSpeller : ISpelling
        {
            private static readonly string[] Unknown = { "macos", "linux", "github", "javascript", "powershell", "ios" };
            public bool? IsWord(string word, string language) { return !Unknown.Contains(word); }
            public IList<string> Suggest(string word, string language) { return new string[0]; }
        }
    }
}
