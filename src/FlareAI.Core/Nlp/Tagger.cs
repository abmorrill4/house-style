using System;
using System.Collections.Generic;
using System.Linq;

namespace FlareAI.Core.Nlp
{
    /// <summary>One word of a sentence with its class.</summary>
    public sealed class Tagged
    {
        public string Raw, Low;
        /// <summary>Code, a label, a variable or a name with marks in it, which stands for a noun.</summary>
        public bool Opaque;
        public Pos Can, Tag;
        /// <summary>The word has one class here, or a rule picked it. A guess is false, and no check rests on one.</summary>
        public bool Sure;
    }

    /// <summary>Gives each word of a sentence a class: the lexicon's candidates, then the rules of grammar-rules.txt.</summary>
    public static class Tagger
    {
        public static void Tag(IList<Tagged> words, bool rules = true)
        {
            foreach (var w in words) Candidates(w);
            for (var i = 0; i < words.Count; i++)
            {
                var w = words[i];
                if (w.Sure || !rules) continue;
                var at = i - 1;
                while (at >= 0 && words[at].Tag == Pos.RB) at--;
                var prev = at < 0 ? null : words[at];
                var next = i + 1 < words.Count ? words[i + 1] : null;
                var start = i == 0 || words[i - 1].Tag == Pos.PUNCT;
                foreach (var rule in GrammarData.TagRules)
                {
                    if ((w.Can & rule.Give) == 0) continue;
                    if (rule.Start && !start) continue;
                    if (rule.Prev != Pos.None && (prev == null || (prev.Tag & rule.Prev) == 0)) continue;
                    if (rule.Next != Pos.None && ((next == null ? Pos.END : next.Tag) & rule.Next) == 0) continue;
                    if (rule.PrevWords != null && (prev == null || Array.IndexOf(rule.PrevWords, prev.Low) < 0)) continue;
                    if (rule.NextWords != null && (next == null || Array.IndexOf(rule.NextWords, next.Low) < 0)) continue;
                    if (rule.PrevLemma != null)
                    {
                        var verb = prev == null || prev.Opaque ? null : Lexicon.VerbOf(prev.Low);
                        if (verb == null || verb.Base != rule.PrevLemma) continue;
                    }
                    w.Tag = rule.Give;
                    w.Sure = true;
                    break;
                }
            }
        }

        private static void Candidates(Tagged w)
        {
            Pos closed;
            if (w.Opaque)
            {
                w.Can = w.Tag = w.Raw.Length > 0 && char.IsDigit(w.Raw[0]) ? Pos.NUM : Pos.NN;
                w.Sure = true;
                return;
            }
            if (w.Raw.Length > 0 && !w.Raw.Any(char.IsLetterOrDigit))
            {
                w.Can = w.Tag = Pos.PUNCT;
                w.Sure = true;
                return;
            }
            if (GrammarData.Closed.TryGetValue(w.Low, out closed))
            {
                w.Can = w.Tag = closed;
                w.Sure = true;
                return;
            }
            Pos usual;
            w.Can = Lexicon.Of(w.Low, out usual);
            if (w.Can == Pos.None)
            {
                // A word the lexicon lacks, by how it ends.
                if (char.IsDigit(w.Low[0])) w.Can = usual = Pos.NUM;
                else if (w.Low.EndsWith("ly", StringComparison.Ordinal)) w.Can = usual = Pos.RB;
                else if (w.Low.EndsWith("ing", StringComparison.Ordinal)) { w.Can = Pos.VBG | Pos.NN; usual = Pos.VBG; }
                else if (w.Low.EndsWith("ed", StringComparison.Ordinal)) { w.Can = Pos.VBD | Pos.VBN | Pos.JJ; usual = Pos.VBN; }
                else if (w.Low.EndsWith("s", StringComparison.Ordinal) && !w.Low.EndsWith("ss", StringComparison.Ordinal)) { w.Can = Pos.NNS | Pos.NN; usual = Pos.NNS; }
                else w.Can = usual = Pos.NN;
                w.Tag = usual;
                return;
            }
            w.Tag = usual;
            w.Sure = (w.Can & (w.Can - 1)) == 0;
        }
    }
}
