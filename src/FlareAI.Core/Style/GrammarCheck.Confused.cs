using System;
using System.Collections.Generic;
using System.Linq;
using Token = FlareAI.Core.Style.GrammarText.Token;

namespace FlareAI.Core.Style
{
    // Words that sound or look alike, told apart by the kind of word each position takes.
    public static partial class GrammarCheck
    {
        // What can follow "it is" or "you are" and can't follow "its" or "your".
        private const string Predicative = " a an the not been also still already only just now going ready able sure done welcome possible important " +
            "recommended required safe best better easy available optional necessary because unable unsure about logged signed ok okay ";
        private const string Objects = " of in on to with from for by at about click send enter keep select open save check contact release releases " +
            "show shows update change copy paste review reset confirm verify add remove set get use upload download during before after via through into connect debug debugging ";
        // What "you're server" and "you're blocked from" are told by.
        private static readonly HashSet<string> Yours = GrammarLexicon.Set("server site code monitor account computer device profile password app project browser file files settings phone calendar network smartphone topic new existing current");
        private const string Comparatives = " more less fewer rather other else different differently better worse sooner later earlier newer older larger smaller " +
            "higher lower greater faster slower longer shorter easier harder cheaper safer stronger weaker bigger simpler quicker closer further farther " +
            "wider narrower deeper brighter darker heavier lighter prefer ";

        // What a comparison goes on to, and a sentence's next step ("then wait") doesn't.
        private const string ThanLeadsTo = " the a an one two three that those these this its their your usual expected ever before necessary needed ";
        private const string Effected = " change changes improvement improvements transition transfer repair repairs reconciliation savings reduction increase outcome result cure ";

        // Things that have something of their own. "A settings page" and "a sales order" are not among them.
        private static readonly HashSet<string> Owners = GrammarLexicon.Set("user individual realm page jig argument salesperson organization bot account item dimension channel " +
            "client server calendar event customer vendor member device app project company person owner administrator employee patient entity system");

        private static bool Verbish(Token t)
        {
            return t != null && t.Word && !t.Opaque && (GrammarLexicon.Bases.ContainsKey(t.Low) || GrammarLexicon.Thirds.ContainsKey(t.Low) || GrammarLexicon.Pasts.ContainsKey(t.Low));
        }

        private static bool Stops(Token t) { return t == null || t.Raw == "." || t.Raw == "," || t.Raw == ";" || t.Raw == ":" || t.Raw == "!" || t.Raw == "?" || t.Raw == ")"; }

        // A word that could be the noun "its" or "your" belongs to.
        private static bool Nounish(Token t)
        {
            return t != null && t.Word && !t.Opaque && !t.Is(Predicative) && !t.Is(Determiners) && !t.Is(Modals) && !t.Is(Forms_Be) && !t.Is(Adverbs) && !t.Is(Openers)
                && !t.Is(" to in on at of for with from by or here there empty full secure safe ready open closed clear correct valid active available visible hidden own ") && !t.Low.EndsWith("ed", StringComparison.Ordinal)
                && !t.Low.EndsWith("ing", StringComparison.Ordinal) && !t.Low.EndsWith("ly", StringComparison.Ordinal);
        }

        private static void ConfusedWords(GrammarText text, Action<string, int, int, string> add)
        {
            var t = text.Tokens;
            var from = 0;
            for (var i = 0; i < t.Count; i++)
            {
                var w = t[i];
                if (GrammarText.EndsSentence(w)) from = i + 1;
                if (!w.Word || w.Opaque) continue;
                Token prev = text[i - 1], next = text[i + 1], after = text[i + 2];
                Action<string> put = right => add(ConfusedByPlace, w.At, w.Raw.Length, Cased(w.Raw, right));
                Func<bool> ending = () => next != null && next.Word && !next.Opaque && next.Low.EndsWith("ed", StringComparison.Ordinal)
                    && (Stops(after) || after.Is(" by on when in to with for at automatically "));
                // "your editing, then save it", and not "your editing tools".
                Func<bool> doing = () => next != null && next.Word && !next.Opaque && next.Low.EndsWith("ing", StringComparison.Ordinal) && next.Low != "setting"
                    && !(next.Is(" choosing liking own being ") || prev != null && prev.Is(" of to for "))
                    && (Stops(after) || after.Is(" a an the this to than then "));
                // "Each users account": one of them is meant, so the noun after it is the user's.
                if (prev != null && prev.Is(" a an this each every another someone's ") && w.Low.Length > 3 && w.Low.EndsWith("s", StringComparison.Ordinal) && Owners.Contains(w.Low.Substring(0, w.Low.Length - 1))
                    && next != null && next.Word && !next.Opaque && !next.Is(Modals) && !next.Is(Forms_Be) && !next.Is(" of to in on at for with and or but that who which when if from by as than not then ")
                    && !(next.Low.EndsWith("ly", StringComparison.Ordinal) && !next.Is(" daily weekly monthly reply family supply ")))
                {
                    add(Possessive, w.At, w.Raw.Length, w.Raw.Substring(0, w.Raw.Length - 1) + "'s");
                    continue;
                }
                switch (w.Low)
                {
                    case "elses":
                        put("else's");
                        break;
                    case "its":
                        if (next != null && (next.Is(Predicative) && !next.Is(" best better only safe available required recommended optional logged signed ") || ending())) put("it's");
                        break;
                    case "it's":
                        if (next != null && next.Low == "own" || Nounish(next) && prev != null && (prev.Is(Objects) || prev.Is(" releases switched changed keeps has gets ")) ) put("its");
                        break;
                    case "you're":
                        if (next != null && (next.Low == "own" || next.In(Yours) || next.Low == "remembered") || Nounish(next) && prev != null && prev.Is(Objects)) put("your");
                        break;
                    case "your":
                        if (next != null && (next.Is(" going not sure able ready done welcome a an the ") && !(next.Low == "ready" && Nounish(after)) || doing() || next.Low.EndsWith("ed", StringComparison.Ordinal) && after != null && after.Is(" from by "))
                            // "Update your a sync app account" has a word too many, not the wrong "your".
                            && !(next.Low == "a" && prev != null && prev.Is(Objects))) put("you're");
                        break;
                    case "their":
                        if (next != null && next.Is(" is are was were isn't aren't will ")) put("there");
                        break;
                    case "there":
                        // "If there consumers fail" and "and there property values".
                        if (Nounish(next) && prev != null && prev.Word && !prev.Is(Forms_Be) && !prev.Is(Modals) && !prev.Is(" also out in over up down here hello not ")
                            && prev.Is(" if and that streamline improve view see manage keep ") && (next.Low.EndsWith("s", StringComparison.Ordinal) || after != null && after.Word && after.Low.EndsWith("s", StringComparison.Ordinal))
                            && !(next.Low == "exists" || next.Low == "remains" || next.Low == "seems")) put("their");
                        else if (Nounish(next) && prev != null && prev.Is(" of in on with for until at by about ") && !next.Is(" now today once first instead too as is are ")) put("their");
                        break;
                    case "were":
                        if (prev != null && (prev.Raw == "," || prev.Is(" is situations cases issue bug place places ")) && next != null && (next.Is(" you the a an each it we if ") || next.Opaque)) put("where");
                        break;
                    case "who's":
                        if (next != null && next.Is(" only own ")) put("whose");
                        else if (Nounish(next) && after != null && after.Is(" is are it they ")) put("whose");
                        break;
                    case "threw":
                        if (prev != null && prev.Is(" share others accessible access go pass goes log sign ")) put("through");
                        break;
                    case "ready":
                        if (prev != null && prev.Low == "all" && next != null && next.Is(" have part has been installed exists ")) add(Confused, prev.At, w.At + w.Raw.Length - prev.At, Cased(prev.Raw, "already"));
                        break;
                    case "then":
                        // "Ten or more people, then ..." counts, and compares nothing.
                        if (Enumerable.Range(Math.Max(from, i - 4), i - Math.Max(from, i - 4)).Any(k => t[k].Is(Comparatives) && !(text[k - 1] != null && text[k - 1].Low == "or")
                            && !Enumerable.Range(k, i - k).Any(j => t[j].Raw == ",")) && next != null && next.Is(ThanLeadsTo)) put("than");
                        break;
                    case "than":
                        if (prev != null && prev.Raw == "," && next != null && GrammarLexicon.Bases.ContainsKey(next.Low) || !Enumerable.Range(from, i - from).Any(k => t[k].Is(Comparatives) || t[k].Low.EndsWith("er", StringComparison.Ordinal) && !t[k].Is(" server user container ")
                            || t[k].Is(" as no "))) put("then");
                        break;
                    case "too":
                        if (next != null && GrammarLexicon.Bases.ContainsKey(next.Low) && !next.Is(" many much long large small few open close clean clear ") && after != null && (after.Opaque || after.Is(Determiners))) put("to");
                        break;
                    case "to":
                        if (next != null && next.Is(" large small long short slow fast big high low late early complex old new ") && prev != null && prev.Is(" is are be was were it's ")
                            && (Stops(after) || after.Is(" to for "))) put("too");
                        break;
                    case "affect":
                    case "affects":
                        if (prev != null && (prev.Is(" the an no any this that side same takes take has have in into ") && !prev.Is(" that this ") || prev.Is(" the an no side takes "))) put(w.Low == "affect" ? "effect" : "effects");
                        break;
                    case "effect":
                    case "effects":
                        if (prev != null && next != null && (prev.Is(Modals) || prev.Is(" not to ") && !(text[i - 2] != null && text[i - 2].Is(" due prior ")) || prev.Is(" it which also ") || prev.Opaque && w.Low == "effects")
                            && (next.Is(" the your only all how this these a an its their other ") || next.Opaque) && !next.Is(" a ")
                            // "To effect these changes" brings them about.
                            && !(after != null && after.Is(Effected)) && !(text[i + 3] != null && text[i + 3].Is(Effected))) put(w.Low == "effect" ? "affect" : "affects");
                        break;
                    case "loose":
                        if (prev != null && (prev.Is(Modals) || prev.Is(" to not you will we they "))) put("lose");
                        break;
                    case "of":
                        if (prev != null && prev.Is(" turn turns turned shut shuts ") && (Stops(next) || next.Is(" the a your this "))) put("off");
                        break;
                    case "form":
                        if (prev != null && next != null && next.Is(" the a an your this scratch ") && (prev.Is(" copied removed imported deleted restored downloaded copy remove import delete restore download data message away ") )) put("from");
                        break;
                    case "weather":
                        if (prev != null && !prev.Is(" the ") && (prev.Is(" check checks checking determine determines see ask decide shows show indicates know verify choose ") || next != null && next.Is(" the you it to or there ")))
                            put("whether");
                        break;
                    case "quiet":
                        if (next != null && next.Is(" a an large small long few some different ") && prev != null && prev.Is(" is are be was can ")) put("quite");
                        break;
                    case "accept":
                        if (next != null && next.Is(" for when ") && prev != null && !prev.Is(Modals) && !prev.Is(" to not ")) put("except");
                        break;
                    case "advice":
                        if (prev != null && (prev.Is(Modals) || prev.Is(" to we "))) put("advise");
                        break;
                    case "advise":
                        if (prev != null && prev.Is(" the an this some more ")) put("advice");
                        break;
                    case "whose":
                        if (next != null && next.Is(" a an the not been going ")) put("who's");
                        break;
                    case "setup":
                    case "login":
                    case "backup":
                        if (prev != null && (prev.Is(Modals) || prev.Low == "to" || prev.Is(" you we ")) && next != null && (next.Opaque || next.Is(Determiners) || w.Low == "login" && (Stops(next) || next.Is(" to with "))))
                            put(w.Low == "setup" ? "set up" : w.Low == "login" ? "log in" : "back up");
                        break;
                }
            }
        }
    }
}
