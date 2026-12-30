using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace FlareAI.Core.Style
{
    /// <summary>A paragraph's text as words and marks, cut into sentences, which the grammar checks read.</summary>
    internal sealed class GrammarText
    {
        internal sealed class Token
        {
            public int At, Index;
            public string Raw, Low;
            /// <summary>Letters only, with apostrophes: a word of prose.</summary>
            public bool Word;
            /// <summary>Code, a label, a variable, or a number or name with marks in it. It stands for a noun nobody may change.</summary>
            public bool Opaque;
            public bool SpaceBefore;
            public int End { get { return At + Raw.Length; } }
            public bool Is(string set) { return Word && !Opaque && set.IndexOf(" " + Low + " ", StringComparison.Ordinal) >= 0; }
            public bool In(HashSet<string> set) { return Word && !Opaque && set.Contains(Low); }
        }

        private static readonly Regex Pattern = new Regex(@"\uFFFC|[\p{L}\p{N}_]+(?:['’.\-/\\:+@][\p{L}\p{N}_]+)*|\S", RegexOptions.Compiled);
        private static readonly Regex Letters = new Regex(@"^\p{L}+(?:(?:['’]|-)\p{L}+)*$", RegexOptions.Compiled);

        public readonly string Text;
        public readonly List<Token> Tokens = new List<Token>();

        public GrammarText(string text, Func<int, bool> isProtected)
        {
            Text = text;
            foreach (Match m in Pattern.Matches(text))
                Tokens.Add(new Token
                {
                    At = m.Index, Index = Tokens.Count, Raw = m.Value, Low = m.Value.ToLowerInvariant().Replace('’', '\''),
                    Word = Letters.IsMatch(m.Value),
                    Opaque = m.Value == "\uFFFC" || isProtected != null && isProtected(m.Index) || m.Value.Length > 1 && !Letters.IsMatch(m.Value),
                    SpaceBefore = m.Index == 0 || char.IsWhiteSpace(text[m.Index - 1])
                });
        }

        /// <summary>The token at a place, or null past either end.</summary>
        public Token this[int i] { get { return i >= 0 && i < Tokens.Count ? Tokens[i] : null; } }

        public static bool EndsSentence(Token t) { return t != null && (t.Raw == "." || t.Raw == "!" || t.Raw == "?"); }

        /// <summary>Each sentence as the places of its first token and of the token after its last.</summary>
        public IEnumerable<Tuple<int, int>> Sentences()
        {
            var from = 0;
            for (var i = 0; i < Tokens.Count; i++)
            {
                var next = this[i + 1];
                if (!(EndsSentence(Tokens[i]) && (next == null || next.SpaceBefore)) && next != null) continue;
                yield return Tuple.Create(from, i + 1);
                from = i + 1;
            }
        }
    }
}
