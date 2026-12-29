using System.Collections.Generic;
using System.Linq;
using FlareAI.Core.Style;

namespace FlareAI.Core.Nlp
{
    /// <summary>
    /// Whether a sentence is written in full, with its own subject and finite verb or as an instruction, or clipped, as
    /// headings, labels and changelog entries are, which leave articles and subjects out on purpose.
    /// </summary>
    public static class Register
    {
        /// <summary>Judges the sentence a place stands in. The element is the block's XML name.</summary>
        public static bool IsClipped(string text, int at, string element)
        {
            if (element.Length == 2 && element[0] == 'h' && char.IsDigit(element[1]) || element == "th" || element == "dt") return true;
            var all = new GrammarText(text, null);
            if (all.Tokens.Count == 0) return true;
            var sentences = all.Sentences().ToList();
            var span = sentences.FirstOrDefault(s => all.Tokens[s.Item2 - 1].End >= at) ?? sentences[sentences.Count - 1];
            var tokens = all.Tokens.GetRange(span.Item1, span.Item2 - span.Item1);
            var words = tokens.Select(t => new Tagged { Raw = t.Raw, Low = t.Low, Opaque = t.Opaque }).ToList();
            Tagger.Tag(words);
            var first = words.FindIndex(w => w.Tag != Pos.PUNCT && w.Tag != Pos.NUM);
            if (first < 0) return true;
            // A sentence in full ends in a mark. A cell, an item or a label without one is clipped, whatever its words.
            var last = words[words.Count - 1].Raw;
            if (last != "." && last != "!" && last != "?" && last != ":") return true;
            var open = words[first];
            if (element != "p" && !open.Opaque && GrammarData.In("changelog-openers", open.Low)) return true;
            var verb = open.Opaque ? null : Lexicon.VerbOf(open.Low);
            // "Added a flag", "Allows setting of": a verb with its subject left out, and all that follows in the sentence.
            if (verb != null && open.Low != verb.Base && open.Low != verb.Gerund && verb.Base != "be" && verb.Base != "have" && verb.Base != "do"
                && first + 1 < words.Count && (words[first + 1].Tag & (Pos.VBD | Pos.VBZ | Pos.MD)) == 0)
                return true;
            if (HasSubjectAndVerb(words, first)) return false;
            // An instruction: the sentence, or what follows its opening clause, starts with a bare verb.
            for (var i = first; i < words.Count; i++)
            {
                if (i != first && !(words[i - 1].Raw == "," || words[i - 1].Low == "then" || words[i - 1].Low == "please")) continue;
                var w = words[i];
                if (!w.Opaque && Lexicon.IsBase(w.Low) && (w.Can & Pos.VB) != 0) return false;
            }
            return true;
        }

        private static readonly HashSet<string> Joins = new HashSet<string> { "and", "but", "so" };

        // In the main clause: a subject inside "if" or "that" doesn't make "Present if the stream is open" a full sentence.
        private static bool HasSubjectAndVerb(IList<Tagged> words, int first)
        {
            var from = first;
            // An opening "If ...," is passed over.
            if (GrammarData.In("clause-openers", words[first].Low))
                while (from < words.Count - 1 && words[from].Raw != ",") from++;
            for (var i = from + 1; i < words.Count; i++)
            {
                var w = words[i];
                // A verb of a subordinate clause says nothing, so the walk goes on after its comma. "and", "but" and "so" also
                // join two nouns, so they open no such clause here.
                if (i > from + 1 && (words[i - 1].Tag == Pos.WH || GrammarData.In("clause-openers", words[i - 1].Low) && !Joins.Contains(words[i - 1].Low)))
                {
                    while (i < words.Count && words[i].Raw != ",") i++;
                    if (i >= words.Count) return false;
                    from = i;
                    continue;
                }
                if (w.Opaque) continue;
                // A determiner after it shows a verb too: "get_source() now return an error".
                var finite = w.Tag == Pos.MD || (w.Tag & (Pos.VB | Pos.VBZ | Pos.VBD)) != 0 && (w.Sure || i + 1 < words.Count && words[i + 1].Tag == Pos.DT);
                if (!finite) continue;
                var at = i - 1;
                while (at >= 0 && (words[at].Tag == Pos.RB || words[at].Raw == "(" || words[at].Raw == ")")) at--;
                if (at >= 0 && (words[at].Tag & (Pos.NN | Pos.NNS | Pos.PRP | Pos.DT | Pos.EX | Pos.WH | Pos.NUM)) != 0) return true;
            }
            return false;
        }
    }
}
