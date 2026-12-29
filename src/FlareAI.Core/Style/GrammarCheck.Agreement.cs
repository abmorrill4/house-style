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

        // Words that stand where a subject's noun would and aren't one, with every -ed, -ing and -ly word.
        private static readonly HashSet<string> NotHead = GrammarLexicon.Set("below above following here there afterwards shown sought means put both like all rest");
        private static readonly HashSet<string> OnlyVerbs = GrammarLexicon.Set("contains includes provides requires returns makes allows describes defines creates has does is");
        // Bare verbs that are seldom the second noun of a compound, so a preposition may follow them.
        private static readonly HashSet<string> SureVerbs = GrammarLexicon.Set("appear work exist remain occur happen belong depend require need apply contain include seem accept");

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

        private static bool OpensClause(GrammarText text, int i)
        {
            var before = text[i - 1];
            if (before == null || GrammarText.EndsSentence(before) || before.Raw == "," || before.Raw == ";" || before.Raw == ":" || before.Raw == "(") return true;
            return before.Is(Openers) || before.Low == "sure" || before.Low == "default" && text[i - 2] != null && text[i - 2].Low == "by";
        }

        private static void Agreements(GrammarText text, GrammarContext context, Action<string, int, int, string> add)
        {
            var t = text.Tokens;
            // "We recommend that each user have one" takes the bare verb.
            var subjunctive = System.Text.RegularExpressions.Regex.IsMatch(text.Text, @"\b(?:recommend|require|request|suggest|insist|ensure|important|essential|necessary)\w*\s+that\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Action<Token, string> put = (w, right) => { if (right != null && right != w.Low) add(Agreement, w.At, w.Raw.Length, Cased(w.Raw, right)); };
            for (var i = 0; i < t.Count; i++)
            {
                var s = t[i];
                var v = i + 1;
                while (v < t.Count && t[v].Is(" also not always only now still never then already ")) v++;
                var verb = text[v];

                if (s.Is(" it he she ") && verb != null && verb.Word && !verb.Opaque && OpensClause(text, i) && !(s.Low != "it" && verb.Low == "were"))
                {
                    if (!(subjunctive && s.Is(" he she it ")) && !(verb.Low == "were" && text[i - 1] != null && text[i - 1].Is(" if as ")) && !NounVerbs.Contains(verb.Low))
                        put(verb, ForOne(verb.Low));
                    else if (verb.Is(" are have do don't ")) put(verb, ForOne(verb.Low));
                }
                else if (s.Is(" you we they ") && verb != null && verb.Word && !verb.Opaque && OpensClause(text, i))
                {
                    // "If they requires" and "you uses". "Gives you logs" has "you" as an object, which opens no clause.
                    put(verb, ForMany(verb.Low));
                }
                else if (s.Low == "this" && verb != null && GrammarLexicon.Bases.ContainsKey(verb.Low) && (text[i - 1] == null || GrammarText.EndsSentence(text[i - 1]))
                    && text[i + 2] != null && text[i + 2].Is(" you the a an all us them your its their ") && (!NounVerbs.Contains(verb.Low) || text[i + 2].Low == "you") && ForOne(verb.Low) != null)
                    put(verb, ForOne(verb.Low));
                else if (s.Low == "this" && verb != null && verb.Low == "are" && OpensClause(text, i))
                    put(verb, "is");
                else if (s.Is(" there ") && verb != null && verb.Is(" is was ") && text[v + 1] != null && text[v + 1].Is(" two three four five six seven eight nine ten several many multiple "))
                    put(verb, ForMany(verb.Low));
                else if (s.Is(" that which who ") && verb != null && verb.Word && !verb.Opaque && text[i - 1] != null)
                    Relative(text, context, i, v, put);

                if (OpensClause(text, i)) Phrase(text, context, i, subjunctive, put);
            }
        }

        // "images that has": the noun before "that" sets the verb, unless an "of" leaves two nouns it could be.
        private static void Relative(GrammarText text, GrammarContext context, int i, int v, Action<Token, string> put)
        {
            var head = text[i - 1];
            var verb = text[v];
            var ambiguous = Enumerable.Range(Math.Max(0, i - 5), i - Math.Max(0, i - 5)).Any(k => text[k].Is(" of and or "));
            // In "messages matching the query that" and "to retain records that", either noun can be meant.
            if (Enumerable.Range(Math.Max(0, i - 5), Math.Max(0, i - 1 - Math.Max(0, i - 5))).Any(k => text[k].Word && !text[k].Opaque
                && (text[k].Low.EndsWith("ing", StringComparison.Ordinal) && text[k].Low != "setting" || text[k].Low == "to"))) return;
            // "A bug that log serializer will log" names the log serializer.
            if (ambiguous || Enumerable.Range(v + 1, 3).Any(k => text[k] != null && text[k].Is(Modals))) return;
            // "An option in the file that" reads the same either way; "the images in the folder that" doesn't.
            var back = Math.Max(0, i - 7);
            for (var k = i - 2; k >= back && !GrammarText.EndsSentence(text[k]); k--)
                if (text[k].Is(" in on for with from ") && Enumerable.Range(back, k - back).Any(j => text[j].Low.EndsWith("s", StringComparison.Ordinal)) != head.Low.EndsWith("s", StringComparison.Ordinal)) return;
            if (Plural(head, context)) put(verb, ForMany(verb.Low));
            else if (Singular(head) && text[i].Low == "that" && text[i - 2] != null && text[i - 2].Is(" a an each every the this ")) put(verb, ForOne(verb.Low));
        }

        // A subject at the start of a clause: a determiner or none, up to three words, and the noun the verb follows.
        private static void Phrase(GrammarText text, GrammarContext context, int i, bool subjunctive, Action<Token, string> put)
        {
            var first = text[i];
            var determined = first.Is(" the this that each every a an these those all some no other ");
            var before = text[i - 1];
            // "The software and this guide are" has two subjects, and "as a message" none.
            if (before != null && before.Is(" and or as ")) return;
            // With no determiner, only a sentence's own opening is sure to be its subject.
            if (!determined && (first.Low.EndsWith("ing", StringComparison.Ordinal) || !(before == null || GrammarText.EndsSentence(before) || before.Raw == ":"))) return;
            var one = first.Is(" this that each every a an ");
            var many = first.Is(" these those ");
            for (var v = i + 1; v <= i + 5 && v < text.Tokens.Count; v++)
            {
                var verb = text[v];
                if (verb.Raw == "," || GrammarText.EndsSentence(verb) || verb.Is(" and or of in on to for with from by at that which who if when how why what where whether the a an you we they it i ")) return;
                // "If this options is" has the determiner or the noun wrong, and the verb may well be right.
                if (v - 2 >= 0 && text[v - 2].Is(" this a an each every ") && text[v - 1].Word && Plural(text[v - 1], context)) return;
                if (!verb.Word || verb.Opaque) continue;
                var head = text[v - 1];
                if (head.Index == i && determined) continue;
                // "The events now encode": the noun is the word before the adverb.
                if (head.Is(Adverbs) || head.Is(" now then already still currently ")) continue;
                if (!head.Opaque && (head.Is(Modals) || head.Is(" doesnt dont do does did is are also not ") || context.Spelling == null || context.Spelling.IsWord(head.Raw, context.Language) != true)) return;
                if (!head.Opaque && (NotHead.Contains(head.Low) || OnlyVerbs.Contains(head.Low) || head.Low.EndsWith("ed", StringComparison.Ordinal)
                    || head.Low.EndsWith("ing", StringComparison.Ordinal) && head.Low != "setting" || head.Low.EndsWith("ly", StringComparison.Ordinal) && head.Low != "assembly")) continue;
                // "Restating controls does not help" has the restating for its subject.
                if (v - 2 >= 0 && text[v - 2].Word && !text[v - 2].Opaque && text[v - 2].Low.EndsWith("ing", StringComparison.Ordinal) && text[v - 2].Low != "setting") return;
                // A verb before this one already has the subject.
                if (Enumerable.Range(i + 1, v - i - 1).Any(k => OnlyVerbs.Contains(text[k].Low))) return;
                var be = verb.Is(" is are was were has have does don't doesn't isn't aren't wasn't weren't hasn't haven't ");
                GrammarLexicon.Verb form;
                var bare = GrammarLexicon.Bases.TryGetValue(verb.Low, out form) && form.Base != "be" && form.Base != "have" && form.Base != "do";
                var third = GrammarLexicon.Thirds.TryGetValue(verb.Low, out form);
                var next = text[v + 1];
                if (!be && !bare && !third) continue;
                // A lexical verb has to be followed as a verb is, not as one noun of a compound.
                var asVerb = next != null && (next.Opaque || next.Is(" a an the no all any you us your its their this these more some one two three four five "))
                    || next != null && SureVerbs.Contains(verb.Low) && next.Is(" to for in on at over ");
                var determinerNext = next != null && (next.Opaque || next.Is(" a an the this these your no all "));
                // Whether the noun is one or several, from the noun itself.
                if (Plural(head, context) && !one)
                {
                    if (be ? ForMany(verb.Low) != null && (determined || head.Index > i) && head.Raw == head.Low : third && asVerb && determined && !NounVerbs.Contains(head.Low))
                    {
                        put(verb, ForMany(verb.Low));
                        return;
                    }
                    // "Routes has a new field".
                    else if (head.Index == i && head.Index == i && verb.Is(" has does ") && determinerNext && (text[i - 1] == null || GrammarText.EndsSentence(text[i - 1]) || text[i - 1].Raw == ":")
                        && (context.IsName == null || !context.IsName(head.Raw)))
                    {
                        put(verb, ForMany(verb.Low));
                        return;
                    }
                }
                else if (!many && (Singular(head) || head.Opaque && determined && be && !head.Low.EndsWith("s", StringComparison.Ordinal)))
                {
                    var subject = determined && head.Index > i;
                    if (!subject) { if (be) return; continue; }
                    if (be) { if (ForOne(verb.Low) != null && !(subjunctive && verb.Low == "have")) put(verb, ForOne(verb.Low)); return; }
                    if (bare && !subjunctive && (asVerb || next != null && next.Is(" code ")) && (!NounVerbs.Contains(verb.Low) || determinerNext))
                    {
                        put(verb, ForOne(verb.Low));
                        return;
                    }
                }
                if (be) return;
            }
        }
    }
}
