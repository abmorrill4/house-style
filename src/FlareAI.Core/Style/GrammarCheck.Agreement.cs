using System;
using System.Collections.Generic;
using System.Linq;
using Token = FlareAI.Core.Style.GrammarText.Token;

namespace FlareAI.Core.Style
{
    public static partial class GrammarCheck
    {
        private static readonly HashSet<string> MassOrPlural = GrammarLexicon.Set("data people police staff media criteria children feedback information software hardware content news series species " +
            "analysis basis status axis thesis this its his yes plus bus alias canvas atlas bias focus radius virus campus corpus consensus surplus apparatus " +
            "windows kubernetes analytics settings mathematics physics logistics means headquarters lens gas");
        private static readonly HashSet<string> NounVerbs = GrammarLexicon.Set("run work set file share name state order sign view log list link load lock change check " +
            "build update download upload request report query test release branch merge commit push pull review route result process program record return debug");


        // The verb in the number its subject takes, or null when this form already is or isn't known.
        private static string ForOne(string low)
        {
            switch (low)
            {
                case "are": return "is";
                case "were": return "was";
                case "have": return "has";
                case "do": return "does";
                case "don't": return "doesn't";
                case "haven't": return "hasn't";
                case "aren't": return "isn't";
                case "weren't": return "wasn't";
                default:
                    GrammarLexicon.Verb v;
                    // "Reset" may as well be the past, which takes no number.
                    return GrammarLexicon.Bases.TryGetValue(low, out v) && v.Base != "be" && v.Base != "like" && v.Past != v.Base ? v.Third : null;
            }
        }

        private static string ForMany(string low)
        {
            switch (low)
            {
                case "is": return "are";
                case "was": return "were";
                case "has": return "have";
                case "does": return "do";
                case "doesn't": return "don't";
                case "hasn't": return "haven't";
                case "isn't": return "aren't";
                case "wasn't": return "weren't";
                default:
                    GrammarLexicon.Verb v;
                    return GrammarLexicon.Thirds.TryGetValue(low, out v) ? v.Base : null;
            }
        }

        private static bool Plural(Token t, GrammarContext context)
        {
            var w = t.Low;
            if (!t.Word || t.Opaque || w.Length < 3 || !w.EndsWith("s", StringComparison.Ordinal) || w.EndsWith("ss", StringComparison.Ordinal)
                || w.EndsWith("us", StringComparison.Ordinal) || w.EndsWith("is", StringComparison.Ordinal) || w.Contains("'") || MassOrPlural.Contains(w)) return false;
            var one = w.EndsWith("ies", StringComparison.Ordinal) ? w.Substring(0, w.Length - 3) + "y" : w.Substring(0, w.Length - 1);
            return context.Spelling != null && context.Spelling.IsWord(one, context.Language) == true;
        }

        private static bool Singular(Token t)
        {
            return t.Word && !t.Opaque && t.Low.Length > 2 && !t.Low.EndsWith("s", StringComparison.Ordinal) && !MassOrPlural.Contains(t.Low) && !t.Low.Contains("'");
        }
    }
}
