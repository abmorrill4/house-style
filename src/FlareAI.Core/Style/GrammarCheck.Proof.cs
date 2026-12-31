using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using FlareAI.Core.Actions;
using Token = FlareAI.Core.Style.GrammarText.Token;

namespace FlareAI.Core.Style
{
    // The other way round from the checks: a change is already proposed, and the question is only whether the grammar
    // forbids the word as written and requires the new one. Asked that way, the rules can read far more sentences than a
    // check that has to find the error by itself. Anything they can't read for certain isn't proven.
    public static partial class GrammarCheck
    {
        private static readonly HashSet<string> Pronouns = GrammarLexicon.Set("i you we they he she it");
        private static readonly HashSet<string> Prepositions = GrammarLexicon.Set("of in on for to with from at by below above under about between after before during without inside");
        // A clause starts after one of these, so its subject does too.
        private static readonly HashSet<string> ClauseOpeners = GrammarLexicon.Set("if when because unless until once while although since whereas whether where after before as");
        private static readonly HashSet<string> Measures = GrammarLexicon.Set("seconds minutes hours days weeks months years bytes kilobytes megabytes gigabytes terabytes pixels points percent dollars miles meters characters words kb mb gb tb ms");
        // Words whose number a noun's form doesn't say.
        private static readonly HashSet<string> Uncounted = GrammarLexicon.Set("number majority lot rest half none all some most any couple pair total variety range series set group list");
        private static readonly HashSet<string> Several = GrammarLexicon.Set("two three four five six seven eight nine ten several many multiple both these those");
        private static readonly HashSet<string> IrregularPlurals = GrammarLexicon.Set("people children men women criteria");
        // Plurals the checks leave alone because they also name one thing, as a "Settings" page does.
        private static readonly HashSet<string> CountedPlurals = GrammarLexicon.Set("settings");
        private static readonly HashSet<string> BeForms = GrammarLexicon.Set("be been being is are was were am");
        private static readonly string[][] Numbered =
        {
            new[] { "is", "are" }, new[] { "was", "were" }, new[] { "has", "have" }, new[] { "does", "do" },
            new[] { "isn't", "aren't" }, new[] { "wasn't", "weren't" }, new[] { "hasn't", "haven't" }, new[] { "doesn't", "don't" }
        };
        private static readonly Regex WholeWord = new Regex(@"^\p{L}+(?:['’]\p{L}+)?$");

        /// <summary>
        /// Whether putting <paramref name="now"/> where <paramref name="was"/> is, between <paramref name="before"/> and
        /// <paramref name="after"/>, fixes an error of verb form or of number that the grammar settles.
        /// </summary>
        internal static bool Proves(string before, string was, string now, string after, ISpelling spelling, string language)
        {
            var head = Regex.Match(before, @"[\p{L}'’]*$").Value;
            var tail = Regex.Match(after, @"^[\p{L}'’]*").Value;
            var x = head + was + tail;
            var y = head + now + tail;
            x = x.Trim();
            y = y.Trim();
            before = before.Substring(0, before.Length - head.Length);
            after = after.Substring(tail.Length);
            if (spelling == null || !WholeWord.IsMatch(x) || !WholeWord.IsMatch(y) || string.Equals(x, y, StringComparison.OrdinalIgnoreCase)) return false;
            if (was.Length > 0 && char.IsWhiteSpace(was[0])) before += was.Substring(0, was.Length - was.TrimStart().Length);
            var text = new GrammarText(before + x + after, null);
            var word = text.Tokens.FirstOrDefault(t => t.At == before.Length);
            if (word == null) return false;
            var low = word.Low;
            var made = y.ToLowerInvariant().Replace('’', '\'');
            var context = new GrammarContext { Spelling = spelling, Language = language };
            return VerbFormProven(text, context, word.Index, low, made) || NumberProven(text, context, word.Index, low, made) ||
                   DemonstrativeProven(text, context, word.Index, low, made) || NounProven(text, context, word.Index, low, made);
        }

        private static bool Skipped(Token t) { return t != null && (t.Is(Adverbs) || t.Is(" now then already still currently never always ")); }

        private static bool ClauseEdge(Token t)
        {
            return t == null || GrammarText.EndsSentence(t) || t.Raw == "," || t.Raw == ";" || t.Raw == ":" || t.Raw == "(";
        }

        // "You can viewed", "has been send", "to adding a payee": the word before settles the form.
        private static bool VerbFormProven(GrammarText text, GrammarContext context, int i, string was, string now)
        {
            var at = i - 1;
            var negated = false;
            while (at >= 0 && Skipped(text[at])) negated |= text[at--].Low == "not";
            var lead = text[at];
            if (lead == null) return false;
            var follower = text[i + 1];
            // "By prefix a paragraph" takes the -ing form.
            if (lead.Low == "by" && follower != null && (follower.Opaque || follower.Is(" a an the this these your its their ")) &&
                Verbs(context, was, now).Any(v => was == v.Base && now == v.Gerund)) return true;
            foreach (var verb in Verbs(context, was, now))
            {
                if (verb.Base == "be" || was != verb.Base && was != verb.Third && was != verb.Past && was != verb.Participle && was != verb.Gerund) continue;
                if (now == verb.Base)
                {
                    if (lead.Is(Modals) && !ClauseStart(text, at) && (follower == null || follower.Low != "be")) return true;
                    if (lead.Is(" do does did don't doesn't didn't ") && (negated || lead.Low.EndsWith("n't", StringComparison.Ordinal))) return true;
                    if (lead.Low == "to" && (ClauseEdge(text[at - 1]) || text[at - 1].Is(" need needs want wants able have has try required how like "))) return true;
                }
                if (now == verb.Participle && was != verb.Participle)
                {
                    // "Have write permission" and "have access controls": the word may describe the noun after it.
                    if (lead.Is(" has have had having ") && !(follower != null && follower.Low == "of") && !BeforeANoun(follower)) return true;
                    if (lead.In(BeForms) && !Adjectives.Contains(was) && was != verb.Gerund) return true;
                }
                // "What you have is read only" says what it is, not what it does.
                if (now == verb.Gerund && (was == verb.Base || was == verb.Third) && lead.In(BeForms) && !Adjectives.Contains(was) &&
                    !(follower != null && follower.Low == "only")) return true;
            }
            return false;
        }

        private static bool BeforeANoun(Token next)
        {
            return next != null && next.Word && !next.In(Prepositions) && !next.In(Pronouns) &&
                   !next.Is(" a an the this that these those your its their our my his her all each every some any no and or ") &&
                   !next.Low.EndsWith("ly", StringComparison.Ordinal);
        }

        // The verbs a word can be a form of. The list of verbs is short, so a regular verb that isn't on it is read from the
        // two words themselves where the dictionary has both.
        private static IEnumerable<GrammarLexicon.Verb> Verbs(GrammarContext context, string was, string now)
        {
            var listed = false;
            GrammarLexicon.Verb v;
            foreach (var forms in new[] { GrammarLexicon.Bases, GrammarLexicon.Thirds, GrammarLexicon.Pasts, GrammarLexicon.Participles, GrammarLexicon.Gerunds })
                if (forms.TryGetValue(now, out v))
                {
                    listed = true;
                    yield return v;
                }
            if (listed || context.Spelling.IsWord(was, context.Language) != true || context.Spelling.IsWord(now, context.Language) != true) yield break;
            foreach (var word in new[] { was, now })
            {
                var other = word == was ? now : was;
                if (word.Length < 3) continue;
                var stem = word.EndsWith("e", StringComparison.Ordinal) ? word.Substring(0, word.Length - 1) : word;
                var third = word + (Regex.IsMatch(word, "(?:s|x|z|ch|sh)$") ? "es" : "s");
                if (other == third || other == stem + "ed" || other == stem + "ing")
                    yield return new GrammarLexicon.Verb { Base = word, Third = third, Past = stem + "ed", Participle = stem + "ed", Gerund = stem + "ing" };
            }
        }

        // 1 for the form a singular subject takes, 2 for a plural one, 0 when the two words aren't such a pair.
        private static int VerbNumber(string word, string other)
        {
            foreach (var pair in Numbered)
                if (word == pair[0] && other == pair[1]) return 1;
                else if (word == pair[1] && other == pair[0]) return 2;
            GrammarLexicon.Verb v;
            if (GrammarLexicon.Thirds.TryGetValue(word, out v) && v.Base == other && v.Base != "be") return 1;
            if (GrammarLexicon.Thirds.TryGetValue(other, out v) && v.Base == word && v.Base != "be") return 2;
            if (word == other + (Regex.IsMatch(other, "(?:s|x|z|ch|sh)$") ? "es" : "s")) return 1;
            if (other == word + (Regex.IsMatch(word, "(?:s|x|z|ch|sh)$") ? "es" : "s")) return 2;
            return 0;
        }

        private static bool NumberProven(GrammarText text, GrammarContext context, int i, string was, string now)
        {
            var has = VerbNumber(was, now);
            var takes = VerbNumber(now, was);
            if (has == 0 || takes == 0) return false;
            var end = i - 1;
            while (end >= 0 && Skipped(text[end])) end--;
            // After a modal, "to" or "do" the form isn't the subject's to set.
            if (end < 0 || text[end].Is(Modals) || text[end].Is(" to do does did ") || text[end].In(Several)) return false;
            // "Every response" holds a noun where the verb would be.
            if (text[end].Is(Determiners) || text[end].In(Prepositions)) return false;
            // A word a verb follows is a noun.
            if (text[i + 1] != null && text[i + 1].Is(" is are was were has have ")) return false;
            var start = end;
            while (start > 0 && !ClauseEdge(text[start - 1]) && !text[start - 1].In(ClauseOpeners) && !(text[start - 1].Low == "that" && text[start - 2] != null && text[start - 2].Word)) start--;
            if (start > end || ClauseEdge(text[end]) || text[end].In(ClauseOpeners)) return false;
            // After a comma the words could be the rest of a list, unless what came before it only introduced the sentence.
            var boundary = text[start - 1];
            if (boundary != null && boundary.Raw == ",")
            {
                var first = start - 1;
                while (first > 0 && !GrammarText.EndsSentence(text[first - 1])) first--;
                if (!text[first].In(ClauseOpeners) && !text[first].In(Prepositions)) return false;
            }
            // "We recommend that each user have one" takes the bare verb.
            if (takes == 1 && Regex.IsMatch(text.Text, @"\b(?:recommend|require|request|suggest|insist|ensure|important|essential|necessary)\w*\s+that\b", RegexOptions.IgnoreCase)) return false;
            return SubjectNumber(text, context, start, end, i) == takes;
        }

        private static int SubjectNumber(GrammarText text, GrammarContext context, int start, int end, int verb)
        {
            var first = text[start];
            if (start == end)
            {
                if (first.Low == "there")
                {
                    var next = text[verb + 1];
                    return next == null ? 0 : next.In(Several) ? 2 : next.Is(" a an one ") ? 1 : 0;
                }
                if (first.Is(" you we they these those ")) return 2;
                if (first.Is(" he she it this that ")) return text[start - 1] != null && text[start - 1].Is(" if as ") ? 0 : 1;
                if (first.Is(" i ")) return 0;
            }
            if (first.Word && first.Low.EndsWith("ing", StringComparison.Ordinal) && start < end) return 0;
            // The noun phrase ends before a preposition or before a clause about it.
            var last = start;
            while (last < end && !(last + 1 <= end && (text[last + 1].In(Prepositions) || text[last + 1].In(Pronouns) || text[last + 1].Is(" that which who ")))) last++;
            if (last - start > 5) return 0;
            var one = first.Is(" each every either neither ") || first.Low == "one" && text[start + 1] != null && text[start + 1].Low == "of";
            for (var k = start; k <= last; k++)
            {
                var t = text[k];
                if (!t.Word && !t.Opaque) return 0;
                // "The setup a new user sees": a second noun phrase starts a clause about the first.
                if (k > start && t.Is(" a an the ") && !text[k - 1].In(Prepositions)) return 0;
                if (t.Is(Modals) || t.Is(" is are was were has have had does do did or ")) return 0;
                // "Drag and drop is": two words joined by "and" are as often one thing.
                if (t.Low == "and") return one ? 1 : first.Low == "both" ? 2 : 0;
            }
            if (one) return 1;
            if (first.Low == "both") return 2;
            var head = text[last];
            // "Ten minutes is" and "Two gigabytes is" count one amount.
            if ((first.In(Several) || first.Low.Length > 0 && char.IsDigit(first.Low[0]) || first.Is(" one eleven twelve twenty thirty fifty hundred thousand ")) && head.In(Measures)) return 0;
            if (head.Opaque || head.In(Uncounted) && head.Low != "list" && head.Low != "set" && head.Low != "group") return 0;
            if (head.In(IrregularPlurals) || head.In(CountedPlurals) && first.Is(" these those your the all ")) return 2;
            // "Teams shows" and "Pages has" name a product. A plural with no word such as "the" before it and a capital
            // can't be told from such a name.
            if (last == start && char.IsUpper(head.Raw[0]) && Plural(head, context)) return 0;
            if (Plural(head, context)) return first.Is(" a an this that ") && last > start && !text[last - 1].Word ? 0 : first.Is(" a an ") ? 0 : 2;
            if (!Singular(head) || context.Spelling.IsWord(head.Raw, context.Language) != true || first.Is(" these those ")) return 0;
            return 1;
        }

        private static int Pointed(string word) { return word == "this" || word == "that" ? 1 : word == "these" || word == "those" ? 2 : 0; }

        // The number of the noun at a place, told only where the word can't be describing the one after it.
        private static int NounCount(GrammarText text, GrammarContext context, int i)
        {
            var noun = text[i];
            if (noun == null || !noun.Word || noun.Opaque) return 0;
            var next = text[i + 1];
            var ends = next == null || !next.Word || next.In(Prepositions) || next.Is(Modals) || next.Is(" is are was were has have and or ")
                       || GrammarLexicon.Thirds.ContainsKey(next.Low);
            if (noun.In(IrregularPlurals)) return 2;
            if (noun.In(CountedPlurals)) return ends ? 2 : 0;
            if (Plural(noun, context)) return ends || next.Is(" need appear show apply run ") ? 2 : 0;
            return ends && Singular(noun) && context.Spelling.IsWord(noun.Raw, context.Language) == true ? 1 : 0;
        }

        // "this settings" to "these settings", "that reports are" to "those reports", "This were" at a sentence's start.
        private static bool DemonstrativeProven(GrammarText text, GrammarContext context, int i, string was, string now)
        {
            int has = Pointed(was), takes = Pointed(now);
            if (has == 0 || takes == 0 || has == takes) return false;
            var before = text[i - 1];
            var opens = ClauseEdge(before);
            // Inside a sentence "that" as often joins two clauses as points at a noun.
            if (was == "that" && !opens && !(before != null && before.In(Prepositions))) return false;
            var next = text[i + 1];
            if (next == null) return false;
            if (next.Is(" is are was were has have "))
                return opens && (next.Is(" are were have ") ? 2 : 1) == takes;
            return NounCount(text, context, i + 1) == takes;
        }

        // "these page" to "these pages", "this reports" to "this report".
        private static bool NounProven(GrammarText text, GrammarContext context, int i, string was, string now)
        {
            var noun = text[i];
            var before = text[i - 1];
            if (before == null) return false;
            var one = before.Is(" this a an each every one per ");
            var many = before.In(Several);
            if (!one && !many) return false;
            var next = text[i + 1];
            // "Both client and server" names two things, one of each.
            if (before.Low == "both" && next != null && next.Low == "and") return false;
            // After a plural no verb ends in "s", so "several file types" describes a type.
            if (!(next == null || !next.Word || next.In(Prepositions) || next.Is(Modals) || next.Is(" is are was were has have as and or that which ") ||
                  one && GrammarLexicon.Thirds.ContainsKey(next.Low))) return false;
            if (many) return (now == was + "s" || now == was + "es") && context.Spelling.IsWord(was, context.Language) == true && !noun.Opaque;
            return (was == now + "s" || was == now + "es") && Plural(noun, context);
        }

        /// <summary>
        /// Whether a repeated "is" or "that" can only be a slip: "is is sent", "that that the". Both can be right elsewhere.
        /// </summary>
        internal static bool SlippedRepeat(string word, string following)
        {
            var next = Regex.Match(following, @"^\s*(\p{L}+)").Groups[1].Value.ToLowerInvariant();
            if (word.Equals("that", StringComparison.OrdinalIgnoreCase)) return next == "the" || next == "a" || next == "an" || next == "your" || next == "their" || next == "its";
            return word.Equals("is", StringComparison.OrdinalIgnoreCase) && GrammarLexicon.Participles.ContainsKey(next);
        }
    }
}
