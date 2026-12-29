using System;
using System.Collections.Generic;
using Token = FlareAI.Core.Style.GrammarText.Token;

namespace FlareAI.Core.Style
{
    // One or several: the word before a noun says which, for the nouns documentation counts.
    public static partial class GrammarCheck
    {
        // Only nouns that are counted, and seldom stand in front of another noun in the plural.
        private static readonly HashSet<string> Counted = GrammarLexicon.Set("input group reason board screen file platform model widget instruction header user folder type image app " +
            "detail difference step page mode field number item order year change tool log browser method project list level system option setting minute section value server " +
            "account key record table topic channel message device line entry event feature plugin port pin command parameter property tab button role report document " +
            "customer vendor plan rule link column row view task calendar contact notification request response version component module service client site product " +
            "invoice journal batch code package object class function variable argument endpoint day hour second week month");

        // What can follow a noun that ends its phrase. Another noun would make it the first half of a compound.
        private const string Closes = " why where how of in on to with from for by at about into if when while that which who and or but is are was were be can cannot will would may might " +
            "must should could has have had than then so because until after before during through designed you as not ";

        private static bool EndsPhrase(Token next)
        {
            return next == null || next.Opaque && next.Raw == "\uFFFC" || next.Is(Closes) || next.Raw == "." || next.Raw == "," || next.Raw == ":" || next.Raw == ";"
                || next.Raw == "!" || next.Raw == "?" || next.Raw == ")" || next.Raw == "(";
        }

        private static void NounNumbers(GrammarText text, Action<string, int, int, string> add)
        {
            var t = text.Tokens;
            for (var i = 1; i < t.Count; i++)
            {
                var w = t[i];
                if (!w.Word || w.Opaque || !EndsPhrase(text[i + 1])) continue;
                var at = i - 1;
                var lead = t[at];
                // One word may stand between, such as "several possible reasons".
                if (!lead.Is(Counts) && !lead.Is(Ones) && at > 0 && lead.Word && !lead.Opaque && !lead.Is(Closes) && !lead.Is(Determiners)
                    && !Counted.Contains(lead.Low) && !lead.Low.EndsWith("s", StringComparison.Ordinal)) lead = t[--at];
                // A number with a capital in mid-sentence is part of a name, as in "the Level Five report".
                if (lead.Is(Counts) && char.IsUpper(lead.Raw[0]) && text[at - 1] != null && !GrammarText.EndsSentence(text[at - 1])) continue;
                var low = w.Low;
                // "These feature is" and "this options are": the verb agrees with the noun, so the word before it is the slip.
                var verb = text[i + 1];
                var plural = low.EndsWith("s", StringComparison.Ordinal);
                if (verb != null && (lead.Is(" these those this ")) && (plural ? verb.Is(" are were have ") : verb.Is(" is was has "))) continue;
                if (lead.Is(Counts) && Counted.Contains(low))
                {
                    // "Set these type" and "one or two", and not "for these reasons" already plural.
                    add(NounNumber, w.At, w.Raw.Length, w.Raw + (low == "class" || low == "batch" ? "es" : low.EndsWith("y", StringComparison.Ordinal) && !low.EndsWith("ey", StringComparison.Ordinal) && low != "day" ? "" : "s"));
                }
                else if (lead.Is(Ones) && low.EndsWith("s", StringComparison.Ordinal) && Counted.Contains(low.Substring(0, low.Length - 1))
                    // "A few minutes" and "every two days" count several.
                    && !(text[at - 1] != null && text[at - 1].Is(" every once "))
                    // "Each containing details" and "a password changes" hold a verb, not a second noun.
                    && at == i - 1
                    // "This steps through the code" has "this" for its subject.
                    && !(lead.Low == "this" && !(text[at - 1] != null && text[at - 1].Is(" in of on to with for from at by after ")) && !(text[i + 1] != null && (text[i + 1].Is(Modals) || text[i + 1].Is(Forms_Be)))))
                    add(NounNumber, w.At, w.Raw.Length, w.Raw.Substring(0, w.Raw.Length - 1));
            }
        }

        private const string Counts = " several many various multiple two three four five six seven eight nine ten these those few ";
        private const string Ones = " a an each every another this one ";
    }
}
