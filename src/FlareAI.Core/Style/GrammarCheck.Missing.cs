using System;
using System.Linq;
using Token = FlareAI.Core.Style.GrammarText.Token;

namespace FlareAI.Core.Style
{
    // Small words left out where English leaves no other reading.
    public static partial class GrammarCheck
    {
        // "The licenses you need expire" holds its verb further on: a noun stands before "you need".
        private static bool InRelativeClause(GrammarText text, int need)
        {
            var before = text[need - 2];
            return before != null && before.Word && !before.Is(" and or but so if when then because that ");
        }

        private static void MissingWords(GrammarText text, Action<string, int, int, string> add)
        {
            var t = text.Tokens;
            for (var i = 0; i + 1 < t.Count; i++)
            {
                Token w = t[i], next = t[i + 1], after = text[i + 2], prev = text[i - 1];
                if (!w.Word || w.Opaque) continue;
                Action<string> before = word => add(MissingWord, next.At, 0, word + " ");
                Func<bool> names = () => after == null || after.Opaque || after.Is(Determiners) || after.Is(" it them or your ");
                if (next.Word && !next.Opaque && GrammarLexicon.Bases.ContainsKey(next.Low))
                {
                    // "Able access", "want publish" and "need install the module".
                    if (w.Low == "able" && next.Low != "enough") before("to");
                    else if (w.Is(" want wants ") && !NounAfterHave.Contains(next.Low)) before("to");
                    else if (w.Is(" need needs ") && prev != null && prev.Is(" you we they may will might who ") && !InRelativeClause(text, i) && !NounAfterHave.Contains(next.Low) && names()) before("to");
                    else if (w.Low == "used" && prev != null && (prev.Raw == "," || prev.Is(Forms_Be)) && !NounAfterHave.Contains(next.Low) && after != null && (after.Opaque || after.Is(Determiners))) before("to");
                    else if (w.Low == "have" && prev != null && prev.Is(Modals) && !NounAfterHave.Contains(next.Low) && after != null && (after.Opaque || after.Is(Determiners) || next.Low == "run")) before("to");
                }
                if (next.Is(" the a an your this these "))
                {
                    if (w.Low == "related" || w.Low == "access" && prev != null && prev.Is(" have has get gets ")) before("to");
                    else if (w.Low == "part" && prev != null && prev.Is(" type enter select delete copy all ")) before("of");
                }
                // "One your devices" and "one these browsers".
                if (w.Low == "one" && next.Is(" your these those the ") && !(prev != null && prev.Is(" no each every another the this that which only first last next same new old other right wrong ")) && Enumerable.Range(i + 2, 3).Any(k => text[k] != null && text[k].Word && !text[k].Opaque
                    && text[k].Low.Length > 3 && text[k].Low.EndsWith("s", StringComparison.Ordinal) && !text[k].Low.EndsWith("ss", StringComparison.Ordinal))) before("of");
                if (w.Low == "set" && next.Is(" true false ") && prev != null && prev.Low == "be") before("to");
                if ((prev == null || GrammarText.EndsSentence(prev)) && w.Low == "this" && next.Is(" a an ")) before("is");
                if (w.Low == "it" && next.Low == "not" && !(after != null && after.Is(" only just merely simply ")) && (prev == null || prev.Raw == ";" || prev.Is(" and but because so "))) before("is");
                if (w.Low == "can" && next.Low == "not" && next.Index == w.Index + 1 && !(after != null && after.Is(" only just merely simply ")))
                    add(Confused, w.At, next.At + next.Raw.Length - w.At, w.Raw + "not");
            }
        }
    }
}
