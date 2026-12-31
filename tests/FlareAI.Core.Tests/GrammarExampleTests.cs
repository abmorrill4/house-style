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
    /// <summary>Every grammar check is listed with a message. Its sentences are in tests/cases/grammar (QualityTests).</summary>
    public class GrammarExampleTests
    {
        [Fact]
        public void Every_check_is_listed_once_with_a_message()
        {
            var ids = typeof(GrammarCheck).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue())
                .Where(v => v.StartsWith("grammar:", StringComparison.Ordinal)).OrderBy(v => v, StringComparer.Ordinal).ToList();
            Assert.Equal(ids, GrammarCheck.Examples.Select(e => e.Rule).OrderBy(v => v, StringComparer.Ordinal).ToList());
            Assert.All(ids, id => Assert.NotNull(GrammarCheck.Says(id)));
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

        private sealed class AnyWordSpeller : ISpelling
        {
            public bool? IsWord(string word, string language) { return true; }
            public IList<string> Suggest(string word, string language) { return new string[0]; }
        }
    }
}
