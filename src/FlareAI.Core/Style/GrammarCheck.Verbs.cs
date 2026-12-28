using System;
using System.Collections.Generic;
using System.Linq;
using Token = FlareAI.Core.Style.GrammarText.Token;

namespace FlareAI.Core.Style
{
    public static partial class GrammarCheck
    {
        private const string Modals = " can cannot could may might must shall should will would can't couldn't mustn't shouldn't won't wouldn't ";
        private const string Adverbs = " not also then only now still never always already just automatically manually first simply no longer either both ";
        private const string Forms_Be = " be is are was were been being ";
        private const string Determiners = " a an the this that these those your its their our my his her each every any some no all both another one ";
        // Words a clause can start after, so that the next word can be its subject.
        private const string Openers = " if when because that unless until as while where once and but so which whether then after before although since whereas ";
        private static readonly HashSet<string> Adjectives = GrammarLexicon.Set("open close clean clear complete correct free live separate secure safe empty idle present back ready absent blank dry welcome direct last correct lower smooth dim slow narrow warm cool sound level blind mute faint dull fit");
        // Bare verbs that are as often adjectives after "is", or nouns after "be".
        private static readonly HashSet<string> NotAfterBe = GrammarLexicon.Set("open close clean clear complete correct free live separate secure safe empty idle " +
            "access support control view type time change use need limit result list name note order place plan point process program result review route scale " +
            "schedule search share sign start state step store structure study test toggle trace track transfer trigger trim turn upload download watch work wrap " +
            "warning respect reply report request query purchase preview prompt offer output monitor mirror map mark match measure log lock load link like label " +
            "issue involve interact highlight host help guide group grant force format flag filter fill feature export exit end draft delay debug count copy convert " +
            "contact conflict compare commit check charge capture call cache bundle block balance audit attempt archive approve amount act be have do go get make " +
            "take see run put read show cut come let set meet hold mean pay");
        // Words that are a noun as readily as a verb, which "have" can take as its object.
        private static readonly HashSet<string> NounAfterHave = GrammarLexicon.Set("access control support need use change limit view time list name note order " +
            "place plan point process result review route scale schedule search share sign start state step store test track transfer work help issue link log lock " +
            "load label group grant force format flag filter feature export end delay count copy contact conflict commit check charge capture call cache block " +
            "balance audit attempt approve act run set read show cut hold mean pay build offer output map mark match request query purchase preview prompt report " +
            "reply respect warning upload download monitor mirror measure like interact host guide fill draft debug convert compare bundle archive amount type");

        private static void Verbs(GrammarText text, Action<string, int, int, string> add)
        {
            var t = text.Tokens;
            for (var i = 0; i < t.Count; i++)
            {
                var w = t[i];
                if (!w.Word || w.Opaque) continue;
                // The word the verb form is judged after, past any adverbs.
                var at = i - 1;
                while (at >= 0 && t[at].Is(Adverbs)) at--;
                var lead = text[at];
                if (lead == null) continue;
                var negated = at < i - 1 && t[at + 1].Low == "not";
                var follower = text[i + 1];
                GrammarLexicon.Verb v;

                if (lead.Is(Modals) && !ClauseStart(text, at))
                {
                    if (GrammarLexicon.Thirds.TryGetValue(w.Low, out v) || GrammarLexicon.Gerunds.TryGetValue(w.Low, out v) && !"thing".Contains(w.Low)
                        || GrammarLexicon.Pasts.TryGetValue(w.Low, out v) || GrammarLexicon.Participles.TryGetValue(w.Low, out v))
                    {
                        // "The key can used by any client" has lost "be", and "can restored the contact" has the wrong form.
                        // A participle is changed only where one reading is left. "Can restored the contact" has an object and
                        // "can used by" none, but "must given a value" could be either, so that is left alone.
                        var participle = (v.Participle == w.Low || v.Past == w.Low) && v.Base != w.Low;
                        var passive = participle && v.Participle == w.Low && !GrammarLexicon.Bases.ContainsKey(w.Low)
                            && (follower == null || GrammarText.EndsSentence(follower) || follower.Is(" by for as in on with to from at if when after before until ") || follower.Word && follower.Low.EndsWith("ly", StringComparison.Ordinal));
                        var active = !participle || follower != null && (follower.Opaque || follower.Is(Determiners) || follower.Is(" it them "))
                            && " give send assign grant show tell offer pay ask deny allow teach award ".IndexOf(" " + v.Base + " ", StringComparison.Ordinal) < 0;
                        if (passive) add(VerbForm, w.At, 0, "be ");
                        else if (active) add(VerbForm, w.At, w.Raw.Length, Cased(w.Raw, v.Base));
                    }
                }
                else if (lead.Is(" do does did don't doesn't didn't ") && (negated || lead.Low.EndsWith("n't", StringComparison.Ordinal)))
                {
                    if (GrammarLexicon.Thirds.TryGetValue(w.Low, out v) || GrammarLexicon.Pasts.TryGetValue(w.Low, out v))
                        add(VerbForm, w.At, w.Raw.Length, Cased(w.Raw, v.Base));
                }
                else if (lead.Is(" has have had having "))
                {
                    if (GrammarLexicon.Pasts.TryGetValue(w.Low, out v) && v.Past != v.Participle && !(follower != null && follower.Is(" of ")))
                        add(VerbAfterHave, w.At, w.Raw.Length, Cased(w.Raw, v.Participle));
                    else if (GrammarLexicon.Bases.TryGetValue(w.Low, out v) && v.Participle != v.Base && !NounAfterHave.Contains(w.Low) && v.Base != "do" && v.Base != "have"
                        // "You have include its identity" may have lost "to" as easily as an ending.
                        && !(follower != null && follower.Word && lead.Low == "have" && text[at - 1] != null && text[at - 1].Is(" you we ")
                            && !(text[at - 2] != null && text[at - 2].Is(" after once when if until ")))
                        && (follower == null || follower.Raw == "," || GrammarText.EndsSentence(follower) || follower.Opaque || follower.Is(Determiners)))
                        add(VerbAfterHave, w.At, w.Raw.Length, Cased(w.Raw, v.Participle));
                    // "You have type x" has the noun "type", so only the pronoun that does something with what follows.
                    else if (w.Low == "type" && follower != null && follower.Opaque && text[at - 1] != null && text[at - 1].Is(" you we they "))
                        add(VerbAfterHave, w.At, w.Raw.Length, "typed");
                }
                else if (lead.Is(" recommend recommends suggest suggests avoid avoids consider ") && GrammarLexicon.Bases.TryGetValue(w.Low, out v)
                    && !NounAfterHave.Contains(w.Low) && follower != null && (follower.Opaque || follower.Is(Determiners)))
                    add(VerbElsewhere, w.At, w.Raw.Length, Cased(w.Raw, v.Gerund));
                // "Ask you to changing your code" and "to viewed your messages". "Prior to installing" and "switch to using" are right.
                else if (lead.Low == "to" && (GrammarLexicon.Gerunds.TryGetValue(w.Low, out v) || GrammarLexicon.Pasts.TryGetValue(w.Low, out v) && v.Past != v.Base) && follower != null
                    && (follower.Opaque || follower.Is(" a an the this these your it them which ")) && text[at - 1] != null
                    && text[at - 1].Is(" you need needs want wants try able how permission order field dropdown have has going plan choose like required "))
                    add(VerbElsewhere, w.At, w.Raw.Length, Cased(w.Raw, v.Base));
                // "To changes" can be a noun, so only a determiner or code after it settles the verb.
                else if (lead.Low == "to" && GrammarLexicon.Thirds.TryGetValue(w.Low, out v) && !NounVerbs.Contains(v.Base) && follower != null
                    && (follower.Opaque || follower.Is(" a an the this these your periodic all ")))
                    add(VerbElsewhere, w.At, w.Raw.Length, Cased(w.Raw, v.Base));
                else if (lead.Is(Forms_Be) && GrammarLexicon.Bases.TryGetValue(w.Low, out v) && v.Participle != v.Base)
                {
                    // "Some changes need to be make" and "the pins are use by the board".
                    if ((w.Low == "make" || w.Low == "use" || w.Low == "show" || w.Low == "create" || w.Low == "update")
                        && (follower == null || GrammarText.EndsSentence(follower) || follower.Is(" by in ") && w.Low != "make"))
                    {
                        add(VerbElsewhere, w.At, w.Raw.Length, Cased(w.Raw, v.Participle));
                        continue;
                    }
                    var afterModal = lead.Low == "be" && text[at - 1] != null && (text[at - 1].Is(Modals) || text[at - 1].Low == "not" && text[at - 2] != null && text[at - 2].Is(Modals));
                    var goesOn = follower == null || GrammarText.EndsSentence(follower) || follower.Is(" by in when on from with after before automatically as at until for ");
                    // "What you can do is restart the server."
                    if (Enumerable.Range(Math.Max(0, at - 4), at - Math.Max(0, at - 4)).Any(k => t[k].Low == "do" || t[k].Low == "is")) continue;
                    if (Adjectives.Contains(w.Low)) continue;
                    if (NotAfterBe.Contains(w.Low) ? afterModal && (w.Low == "use" || follower != null && follower.Is(" by with ")) : afterModal || goesOn)
                        add(VerbElsewhere, w.At, w.Raw.Length, Cased(w.Raw, v.Participle));
                }
            }
        }

        // A modal that opens a question is followed by its subject, not its verb.
        private static bool ClauseStart(GrammarText text, int i)
        {
            var before = text[i - 1];
            return before == null || before.Raw == "," || before.Raw == ":" || before.Raw == ";" || GrammarText.EndsSentence(before) || before.Is(" what which how when where why who ");
        }
    }
}
