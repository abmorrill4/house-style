using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Every grammar check carries its sentences in grammar-checks.json: ones with the slip and their corrections, ones it
    /// says nothing about, and patterns it leaves alone.
    /// </summary>
    public class GrammarExampleTests
    {
        public static IEnumerable<object[]> Rules()
        {
            return GrammarCheck.Examples.Select(e => new object[] { e.Rule });
        }

        [Fact]
        public void Every_check_is_listed_once_with_a_message()
        {
            var ids = typeof(GrammarCheck).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue())
                .Where(v => v.StartsWith("grammar:", StringComparison.Ordinal)).OrderBy(v => v, StringComparer.Ordinal).ToList();
            Assert.Equal(ids, GrammarCheck.Examples.Select(e => e.Rule).OrderBy(v => v, StringComparer.Ordinal).ToList());
            Assert.All(ids, id => Assert.NotNull(GrammarCheck.Says(id)));
        }

        [Theory]
        [MemberData(nameof(Rules))]
        public void Its_sentences_hold(string rule)
        {
            var listed = GrammarCheck.Examples.Single(e => e.Rule == rule);
            Assert.NotEmpty(listed.Clean);
            foreach (var pair in listed.Bad)
            {
                var found = Of(pair[0]).Where(f => f.RuleId == rule).OrderByDescending(f => f.Start);
                var now = found.Aggregate(pair[0], (t, f) => t.Remove(f.Start, f.Length).Insert(f.Start, f.Replacement));
                Assert.True(now == pair[1], pair[0] + " became " + now + " | found " + Said(pair[0]));
            }
            foreach (var clean in listed.Clean) Assert.False(Of(clean).Any(f => f.RuleId == rule), clean + " | found " + Said(clean));
            foreach (var pattern in listed.Antipatterns) new Regex(pattern);
        }

        private static string Said(string text)
        {
            return string.Join(", ", Of(text).Select(f => f.RuleId + " '" + text.Substring(f.Start, f.Length) + "' to '" + f.Replacement + "'").ToArray());
        }

        // Every word is one but the slips the sentences plant.
        private sealed class Speller : ISpelling
        {
            private static readonly string[] Wrong = { "recieve", "doesnt", "MacOS", "macos", "linux" };
            public bool? IsWord(string word, string language) { return !Wrong.Contains(word) && !word.Equals("recieve", StringComparison.OrdinalIgnoreCase); }
            public IList<string> Suggest(string word, string language)
            {
                return word == "recieve" ? new[] { "receive" } : word == "doesnt" ? new[] { "doesn't" } : new string[0];
            }
        }

        private static List<GrammarFinding> Of(string text)
        {
            var glossary = new[] { "macOS", "Linux" };
            return GrammarCheck.Of(text, new GrammarContext
            {
                Language = "en-US",
                IsParagraph = true,
                Spelling = new Speller(),
                AsNamed = GrammarCheck.Names(glossary),
                AsWritten = GrammarCheck.Forms(text, glossary)
            });
        }
    }
}
