using System;
using System.Collections.Generic;
using System.Linq;
using Token = FlareAI.Core.Style.GrammarText.Token;

namespace FlareAI.Core.Style
{
    // Errors the proofs of GrammarCheck.Proof.cs settle, looked for in the places where the word can only be read one way.
    // The proofs answer "is this change right" about a change already proposed. A check has to find the place by itself, so
    // each of these asks the proof only where the words around leave no other reading.
    public static partial class GrammarCheck
    {
        private static readonly HashSet<string> Flips = GrammarLexicon.Set("this these that those");
        // Words a question or a pointer opens with, whose subject comes after the verb.
        private static readonly HashSet<string> Asking = GrammarLexicon.Set("what why how which who whom whose here where");
        // Verbs far more often than the second noun of a compound, so a noun may follow them.
        private static readonly HashSet<string> Strong = GrammarLexicon.Set("take need require send receive show appear apply become help choose allow contain include provide " +
            "takes needs requires sends receives shows appears applies becomes helps chooses allows contains includes provides");
        private static readonly HashSet<string> Finite = GrammarLexicon.Set("is are was were has have does do");

        private static void Demonstratives(GrammarText text, GrammarContext context, Action<string, int, int, string> add)
        {
            var t = text.Tokens;
            for (var i = 0; i < t.Count; i++)
            {
                var w = t[i];
                if (!w.In(Flips)) continue;
                var now = w.Low == "this" ? "these" : w.Low == "these" ? "this" : w.Low == "that" ? "those" : "that";
                if (text[i + 1] != null && text[i + 1].Low.EndsWith("ed", StringComparison.Ordinal)) continue;
                Token before = text[i - 1], next = text[i + 1], after = text[i + 2];
                if (next == null || !next.Word || next.Opaque || !DemonstrativeProven(text, context, i, w.Low, now)) continue;
                var opens = before == null || GrammarText.EndsSentence(before);
                if (next.In(Finite))
                {
                    // Inside a sentence "that are" joins a clause to its noun.
                    if (!opens) continue;
                }
                else
                {
                    if (next.Is(Adverbs) || next.Is(" often ") || next.Low.EndsWith("ly", StringComparison.Ordinal)) continue;
                    var ends = after == null || !after.Word && !after.Opaque;
                    var verbNext = after != null && after.Word && !after.Opaque && (after.Is(" is are was were has have ") || after.Is(Modals));
                    var preposition = after != null && after.In(Prepositions);
                    if (Pointed(now) == 2)
                    {
                        // "This comes in handy" and "when this happens" point at nothing that could be counted.
                        var objectOf = before != null && before.Word && (before.In(Prepositions) || GrammarLexicon.Bases.ContainsKey(before.Low) || GrammarLexicon.Thirds.ContainsKey(before.Low));
                        var baseNext = after != null && after.Word && GrammarLexicon.Bases.ContainsKey(after.Low) && !after.In(Prepositions);
                        if (GrammarLexicon.Thirds.ContainsKey(next.Low) ? !(verbNext || baseNext || objectOf && ends)
                            : !(ends || verbNext || baseNext)) continue;
                    }
                    else
                    {
                        // "These email links" and "these two types" count the second word.
                        var verbThenObject = after != null && after.Word && GrammarLexicon.Thirds.ContainsKey(after.Low)
                            && text[i + 3] != null && text[i + 3].Is(Determiners);
                        if (!(ends || verbNext || preposition || verbThenObject)) continue;
                        if (preposition && GrammarLexicon.Bases.ContainsKey(next.Low)) continue;
                    }
                }
                add(Demonstrative, w.At, w.Raw.Length, Cased(w.Raw, now));
            }
        }

        // The subject that opens a sentence, or the clause that opens it, and the first verb after it.
        private static void SentenceAgreement(GrammarText text, GrammarContext context, Action<string, int, int, string> add)
        {
            var t = text.Tokens;
            foreach (var sentence in text.Sentences())
            {
                var s = sentence.Item1;
                var first = text[s];
                if (first == null || !first.Word && !first.Opaque || first.Word && !char.IsUpper(first.Raw[0])) continue;
                if (first.In(ClauseOpeners)) first = text[++s];
                if (first == null || first.In(Asking)) continue;
                var pronoun = first.In(Pronouns);
                if (!pronoun && first.Word && (first.Low.EndsWith("ly", StringComparison.Ordinal) || first.Is(" please therefore then also "))) continue;
                // "There are a couple of reasons" counts what follows.
                if (first.Low == "there" && text[s + 2] != null && text[s + 2].Low == "a" && text[s + 3] != null && text[s + 3].Is(" couple few number lot variety range total ")) continue;
                var determined = first.Is(Determiners);
                // "Review the list" tells the reader to, and has no subject.
                if (first.Word && GrammarLexicon.Bases.ContainsKey(first.Low) && text[s + 1] != null && (text[s + 1].Is(Determiners) || text[s + 1].Opaque)) continue;
                for (var v = s + 1; v < sentence.Item2 && v <= s + 9; v++)
                {
                    var w = t[v];
                    if (!w.Word && !w.Opaque) break;
                    if (w.Opaque) continue;
                    var low = w.Low;
                    var be = Finite.Contains(low);
                    // "Errors caught by Flutter are": past a preposition, "of" aside, either noun may be the subject.
                    if (w.Is(Modals) || w.Is(" and or but that which who than as following wont dont cant doesnt within into about between through across under over during against there ") || low != "of" && w.In(Prepositions)) break;
                    // What follows "does" or "don't" is bare, whatever the subject.
                    if (v - 1 > s && text[v - 1].Is(" do does don't doesn't ")) break;
                    // A pronoun further on is the subject of what follows it, and "probably" hides which word is.
                    if (w.In(Pronouns) || pronoun && v > s + 1) break;
                    // "This functions sets" has the determiner or the noun wrong, and the verb may well be right.
                    if (first.Is(" this a an each every ") && v - 1 > s && Plural(text[v - 1], context)) break;
                    // A participle before the verb says more about the subject, and either noun may then be it.
                    if (!be && GrammarLexicon.Pasts.ContainsKey(low) && !GrammarLexicon.Bases.ContainsKey(low) || low.EndsWith("ed", StringComparison.Ordinal) && low.Length > 4) break;
                    string other = null;
                    if (be)
                        other = ForOne(low) ?? ForMany(low);
                    else if (GrammarLexicon.Thirds.ContainsKey(low))
                        other = GrammarLexicon.Thirds[low].Base;
                    else if (GrammarLexicon.Bases.ContainsKey(low) && GrammarLexicon.Bases[low].Base != "be")
                        other = GrammarLexicon.Bases[low].Third;
                    if (other == null) continue;
                    var next = text[v + 1];
                    if (!be)
                    {
                        // Only a sentence that ends as one, about a subject its determiner or its plural makes plain: an
                        // instruction, a heading and a label have the same words.
                        if (!(determined && v > s + 1 || v == s + 1 && Plural(first, context)) || !EndsInAMark(text, sentence)) continue;
                        // "The user list shows": a word another verb follows is a noun.
                        if (next != null && next.Word && !next.Opaque && (next.In(Finite) || next.Is(Modals) || GrammarLexicon.Thirds.ContainsKey(next.Low))) continue;
                        // "A widget test (in other frameworks)" and "a host display with a slot" end in nouns.
                        var object_ = next != null && (next.Opaque || next.Is(Determiners) && next.Low != "that" || next.Is(" you us them "));
                        if (!(object_ || Strong.Contains(low) && next != null && (next.Word || next.Raw == "."))) continue;
                    }
                    // "The signature are": the noun may as well have lost its plural, so the verb is not the one to change.
                    if (be && v == s + 2 && first.Is(" the its their your our ") && !Plural(text[s + 1], context) && (low == "are" || low == "were")) break;
                    if (NumberProven(text, context, v, low, other)) add(SentenceVerb, w.At, w.Raw.Length, Cased(w.Raw, other));
                    break;
                }
            }
        }

        private static bool EndsInAMark(GrammarText text, Tuple<int, int> sentence)
        {
            var last = text[sentence.Item2 - 1];
            return GrammarText.EndsSentence(last);
        }

        // The form a verb takes after have, be, a negated do, or an opening "to".
        private static void AuxiliaryForms(GrammarText text, GrammarContext context, Action<string, int, int, string> add)
        {
            var t = text.Tokens;
            for (var i = 1; i < t.Count; i++)
            {
                var w = t[i];
                if (!w.Word || w.Opaque) continue;
                var at = i - 1;
                var adverb = false;
                while (at >= 0 && (Skipped(t[at]) || t[at].Is(" successfully "))) { adverb = true; at--; }
                var lead = text[at];
                if (lead == null || !lead.Word) continue;
                var follower = text[i + 1];
                var ends = follower == null || !follower.Word && !follower.Opaque;
                var low = w.Low;
                GrammarLexicon.Verb verb;
                string now = null;
                if (GrammarLexicon.Bases.TryGetValue(low, out verb) && verb.Base != "be" && verb.Participle != verb.Base && !Adjectives.Contains(low))
                {
                    if (lead.Is(" has have had "))
                    {
                        // "You have access" has a noun. "Have already sign in" can't.
                        var particle = follower != null && follower.Is(" in out up on ");
                        if ((!NounAfterHave.Contains(low) || adverb && particle) && (ends || particle || follower.Opaque || follower.Is(Determiners))) now = verb.Participle;
                    }
                    else if (lead.Is(" be been being was were is are "))
                    {
                        var shows = ends || follower.Word && (follower.Low.EndsWith("ly", StringComparison.Ordinal) || follower.Is(" by after before "))
                            || follower.Is(" as ") && text[i + 2] != null && text[i + 2].Is(" a an ");
                        // "It is time", "is access": after "is" many of these are nouns.
                        if (shows && (!NotAfterBe.Contains(low) || lead.Is(" be being was were ") && !NounAfterHave.Contains(low) || lead.Is(" be being was ") && !ends)) now = verb.Participle;
                    }
                }
                if (now == null && GrammarLexicon.Gerunds.TryGetValue(low, out verb))
                {
                    var doNot = lead.Is(" do does did don't doesn't didn't ") && (lead.Low.EndsWith("n't", StringComparison.Ordinal) || at < i - 1 && t[at + 1].Low == "not");
                    var opening = lead.Low == "to" && (text[at - 1] == null || GrammarText.EndsSentence(text[at - 1]));
                    if (doNot || opening) now = verb.Base;
                }
                if (now != null && VerbFormProven(text, context, i, low, now)) add(AuxiliaryForm, w.At, w.Raw.Length, Cased(w.Raw, now));
            }
        }
    }
}
