using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;

namespace FlareAI.Core.Style
{
    /// <summary>What a rule does, as the Add Rule window offers it.</summary>
    public static class RuleForms
    {
        /// <summary>"Use a different word or phrase": an Avoid/Use row.</summary>
        public const string Word = "word";
        /// <summary>"Write a term one way": an Avoid/Use row marked class="rule-term".</summary>
        public const string Term = "term";
        /// <summary>"Match a pattern": a Pattern/Use row.</summary>
        public const string Pattern = "pattern";
        /// <summary>"Follow a guideline": a bullet with a bad and a good example, checked by the AI review.</summary>
        public const string Guideline = "guideline";

        public static readonly string[] All = { Word, Term, Guideline, Pattern };

        public static string Label(string form)
        {
            switch (form)
            {
                case Term: return "Write a term one way";
                case Guideline: return "Follow a guideline";
                case Pattern: return "Match a pattern (advanced)";
                default: return "Use a different word or phrase";
            }
        }

        /// <summary>True when only the AI review checks this kind of rule.</summary>
        public static bool NeedsAi(string form) { return form == Guideline; }
    }

    /// <summary>A rule as the Add Rule window holds it, for any of the <see cref="RuleForms"/>.</summary>
    public sealed class RuleDraft
    {
        /// <summary>The longest words or replacement, guideline or example (a reason is cut to it), and pattern.</summary>
        public const int MaxWordsChars = 500, MaxTextChars = 1000, MaxPatternChars = 300;
        private const int MaxTags = 100, MaxTagChars = 200;

        public string Form { get; set; } = RuleForms.Word;
        /// <summary>The words or phrases to avoid, or a term's other spellings. Commas separate them.</summary>
        public string Words { get; set; } = "";
        /// <summary>The word to use (empty flags only, "(delete)" removes), or the term as it should be written.</summary>
        public string Use { get; set; } = "";
        public string Pattern { get; set; } = "";
        /// <summary>A guideline's own words.</summary>
        public string Text { get; set; } = "";
        public string Level { get; set; } = Severity.Warning;
        public string Why { get; set; } = "";
        public string Bad { get; set; } = "";
        public string Good { get; set; } = "";
        /// <summary>Topic condition tags ("Set.Tag"); empty means all topics.</summary>
        public List<string> Topics { get; set; } = new List<string>();
        /// <summary>A Term rule writes only the spellings in <see cref="Words"/>, with no capitals added.</summary>
        public bool ListedOnly { get; set; }

        public bool IsRow { get { return Form != RuleForms.Guideline; } }

        public RuleDraft Copy()
        {
            var c = (RuleDraft)MemberwiseClone();
            c.Topics = new List<string>(Topics);
            return c;
        }

        /// <summary>Text as the guide reads it back: line breaks and runs of spaces are one space.</summary>
        internal static string Clean(string s) { return Regex.Replace(s ?? "", @"[ \t\r\n\f\v]+", " ").Trim(' ', '\t', '\r', '\n'); }

        /// <summary>An example as one line. Its runs of spaces stay, since a rule can be about them.</summary>
        private static string CleanExample(string s) { return Regex.Replace(s ?? "", @"[ \t]*[\r\n\f\v]+[ \t]*|\t", " ").Trim(' '); }

        /// <summary>Trims and collapses every field the way the guide is read, so what is saved reads back the same.</summary>
        public RuleDraft Normalize()
        {
            var d = Copy();
            d.Form = RuleForms.All.Contains(d.Form) ? d.Form : RuleForms.Word;
            d.Words = string.Join(", ", Split(d.Words).ToArray());
            d.Use = Clean(d.Use);
            d.Pattern = (d.Pattern ?? "").Trim();
            d.Text = Clean(d.Text);
            d.Why = Clean(d.Why);
            if (d.Why.Length > MaxTextChars) d.Why = d.Why.Substring(0, MaxTextChars).TrimEnd();
            d.Bad = CleanExample(d.Bad);
            d.Good = CleanExample(d.Good);
            d.Level = Severity.Normalize(string.IsNullOrEmpty(d.Level) ? Severity.Warning : d.Level);
            d.Topics = (d.Topics ?? new List<string>()).Select(Clean).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return d;
        }

        public static List<string> Split(string words)
        {
            return Regex.Split(words ?? "", @"[,;\r\n]+").Select(Clean).Where(w => w.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// The term in other capitals that lint flags with it (as the glossary does): title case, all capitals and all
        /// lower case, for a term with lower-case letters, leaving out a difference only in the first letter.
        /// </summary>
        public static List<string> CapitalVariants(string term)
        {
            term = Clean(term);
            if (!term.Any(char.IsLower)) return new List<string>();
            var title = Regex.Replace(term.ToLowerInvariant(), @"\b[a-z]", m => m.Value.ToUpperInvariant());
            return new[] { title, term.ToUpperInvariant(), term.ToLowerInvariant() }.Distinct(StringComparer.Ordinal)
                .Where(v => v != term && v.Length > 3 && UpperFirst(v) != UpperFirst(term)).ToList();
        }

        private static string UpperFirst(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>The words of the Avoid cell this rule writes.</summary>
        public List<string> AvoidList()
        {
            if (Form == RuleForms.Pattern) return new List<string> { (Pattern ?? "").Trim() };
            var words = Split(Words);
            if (Form != RuleForms.Term) return words;
            var term = Clean(Use);
            words.RemoveAll(w => w == term);
            if (ListedOnly) return words;
            words.AddRange(CapitalVariants(term).Where(v => !words.Contains(v)));
            return words;
        }

        /// <summary>
        /// Why this rule can't be saved, in words for the writer, or null. <paramref name="complete"/> also asks for the
        /// reason and both examples, as the window does. <paramref name="original"/> is the rule being edited as the guide
        /// has it: what it already says is not checked again, so every rule in a guide today can be saved.
        /// </summary>
        public string Problem(bool complete, RuleDraft original = null)
        {
            var d = Normalize();
            var o = original == null ? null : original.Normalize();
            var sameRule = o != null && o.Form == d.Form && o.Words == d.Words && o.Use == d.Use && o.Pattern == d.Pattern && o.Text == d.Text;
            Func<Func<RuleDraft, string>, bool> changed = of => o == null || of(o) != of(d);
            try
            {
                foreach (var s in new[] { d.Words, d.Use, d.Pattern, d.Text, d.Why, d.Bad, d.Good }.Concat(d.Topics))
                    XmlConvert.VerifyXmlChars(s);
            }
            catch (XmlException) { return "Remove the characters that can't be saved in a topic."; }
            if (d.Level != Severity.Error && d.Level != Severity.Warning && d.Level != Severity.Tip) return "Choose Error, Warning or Suggestion.";
            if (original == null || !SameTags(d.Topics, original.Normalize().Topics))
            {
                if (d.Topics.Count > MaxTags || d.Topics.Any(t => t.Length > MaxTagChars)) return "Choose fewer condition tags.";
                if (d.Topics.Any(t => !TagName.IsMatch(t))) return "Write each condition tag as the tag set, a dot and the tag, for example Default.ScreenOnly.";
            }
            if (changed(x => x.Bad) && d.Bad.Length > MaxTextChars || changed(x => x.Good) && d.Good.Length > MaxTextChars)
                return "Each example can be at most 1,000 characters.";
            if (!sameRule)
            {
                switch (d.Form)
                {
                    case RuleForms.Word:
                        if (d.Words.Length == 0) return "Type the word or phrase to avoid.";
                        if (d.Words.Length > MaxWordsChars) return "The words to avoid can be at most 500 characters.";
                        if (d.Use.Length > MaxWordsChars) return "The word to use can be at most 500 characters.";
                        if (Split(d.Words).Any(LintPatterns.MatchesMarkup)) return "Type the words without markup.";
                        // Only capitals differ for every word, so it is a term. A list with other spellings too is fine.
                        if (!GuideLayer.IsDelete(d.Use) && !GuideLayer.IsFlagOnly(d.Use) && Split(d.Words).All(w => string.Equals(w, d.Use, StringComparison.OrdinalIgnoreCase)))
                            return "The word to use is the same as the word to avoid. To fix capitals, choose Write a term one way.";
                        break;
                    case RuleForms.Term:
                        if (d.Use.Length == 0) return "Type the term the way you want it written.";
                        if (d.Use.Length > MaxWordsChars || d.Words.Length > MaxWordsChars) return "The term and its other spellings can be at most 500 characters.";
                        if (d.Use.IndexOfAny(new[] { ',', ';' }) >= 0) return "Type one term, without commas or semicolons.";
                        if (d.AvoidList().Count == 0) return "Type at least one other way people write the term.";
                        if (d.AvoidList().Any(LintPatterns.MatchesMarkup)) return "Type the words without markup.";
                        break;
                    case RuleForms.Pattern:
                        if (d.Use.Length > MaxWordsChars) return "The word to use can be at most 500 characters.";
                        var bad = PatternProblem(d.Pattern);
                        if (bad != null) return bad;
                        break;
                    default:
                        if (d.Text.Length == 0) return "Write the guideline.";
                        if (d.Text.Length > MaxTextChars) return "The guideline can be at most 1,000 characters.";
                        if (Regex.IsMatch(d.Text, @"^(Bad|Good|Why|Only in topics tagged):", RegexOptions.IgnoreCase))
                            return "Start the guideline with your own words.";
                        break;
                }
            }
            if (!complete) return null;
            if (d.Why.Length == 0) return "Type a reason.";
            if (d.Bad.Length == 0) return "Type a bad example.";
            if (d.Good.Length == 0) return "Type a good example.";
            return null;
        }

        /// <summary>The same condition tags, whatever their order and capitals.</summary>
        internal static bool SameTags(IList<string> a, IList<string> b)
        {
            return new HashSet<string>(a, StringComparer.OrdinalIgnoreCase).SetEquals(b);
        }

        private static readonly Regex TagName = new Regex(@"^[^.,;]+\.[^,;]+$");

        public const string SlowPattern = "The pattern takes too long to run. Use a simpler pattern.";
        private static readonly ConcurrentDictionary<string, string> Answers = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// Why a pattern is refused: it is too long, doesn't compile, matches nothing, looks for markup, or runs too long.
        /// It can take a second, so windows call it off the UI thread. The answer is remembered.
        /// </summary>
        public static string PatternProblem(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return "Type the pattern.";
            if (pattern.Length > MaxPatternChars) return "The pattern can be at most 300 characters.";
            var answer = Answers.GetOrAdd(pattern, p => Probe(p) ?? "");
            return answer.Length > 0 ? answer : null;
        }

        internal static bool IsChecked(string pattern)
        {
            return string.IsNullOrWhiteSpace(pattern) || pattern.Length > MaxPatternChars || Answers.ContainsKey(pattern);
        }

        /// <summary>A pattern that ran too long on a project's own text is refused from then on.</summary>
        internal static void MarkSlow(string pattern) { Answers[pattern] = SlowPattern; }

        /// <summary>The pattern with a time limit (the .NET 4.0 reference has no constructor with one; every runtime does).</summary>
        internal static Regex Limited(string pattern, TimeSpan time)
        {
            var limited = typeof(Regex).GetConstructor(new[] { typeof(string), typeof(RegexOptions), typeof(TimeSpan) });
            return limited == null ? new Regex(pattern, RegexOptions.CultureInvariant)
                                   : (Regex)limited.Invoke(new object[] { pattern, RegexOptions.CultureInvariant, time });
        }

        private static string Probe(string pattern)
        {
            if (pattern != Clean(pattern)) return @"Use \s in the pattern instead of line breaks or repeated spaces.";
            try { new Regex(pattern, RegexOptions.CultureInvariant); }
            catch (ArgumentException ex) { return "The pattern isn't valid. " + ex.Message; }
            if (LintPatterns.MatchesMarkup(pattern)) return "Type the pattern without markup.";
            var rx = Limited(pattern, RegexLimit.Timeout);   // what lint gives it
            // Long runs of one kind of character are where a pattern that backtracks badly shows itself, its own letters
            // and digits above all.
            var own = Regex.Replace(pattern, @"\\[pP]\{[^}]*\}|\\.", "").Where(char.IsLetterOrDigit).Distinct().Take(8);
            var probes = new[] { 'a', ' ', '1' }.Concat(own).Distinct().Select(c => new string(c, 40) + "!")
                .Concat(new[] { "word " + string.Join(" ", Enumerable.Repeat("word", 30).ToArray()) + "!" })
                // Its own runs of letters over and over, for choices that overlap, such as (ab|ab). This finds the common
                // cases, not every one: lint's time limit and the preview cover the rest.
                .Concat(Regex.Split(Regex.Replace(pattern.Replace(@"\s", " "), @"\\[pP]\{[^}]*\}|\\.|\{[^}]*\}", "|"), @"[()|\[\]*+?^$.{}\\]")
                    .Where(run => run.Length > 1).Distinct().Take(8).Select(run => string.Concat(Enumerable.Repeat(run, 40).ToArray()) + "!"));
            try
            {
                if (rx.IsMatch("")) return "The pattern matches empty text, so it would match everywhere.";
                foreach (var probe in probes) rx.IsMatch(probe);
            }
            catch (TimeoutException) { return SlowPattern; }
            return null;
        }

        /// <summary>
        /// Everything saving this rule writes, one line each, for an owner deciding a request: nothing written to the guide is
        /// left out, and nothing that isn't written is shown.
        /// </summary>
        public IList<string> Describe()
        {
            var d = Normalize();
            var lines = new List<string> { "What the rule does: " + RuleForms.Label(d.Form) };
            switch (d.Form)
            {
                case RuleForms.Term:
                    lines.Add("Write it like this: " + d.Use);
                    lines.Add("Spellings flagged: " + string.Join(", ", d.AvoidList().ToArray()));
                    break;
                case RuleForms.Guideline:
                    lines.Add("Rule: " + d.Text);
                    break;
                default:
                    lines.Add(d.Form == RuleForms.Pattern ? "Pattern: " + d.Pattern : "Words or phrases to avoid: " + d.Words);
                    lines.Add("Use instead: " + (d.Use.Length == 0 ? "(nothing, the text is only flagged)" : d.Use));
                    break;
            }
            lines.Add("Level: " + Severity.Label(d.Level));
            lines.Add("Bad example: " + (d.Bad.Length == 0 ? "(none)" : d.Bad));
            lines.Add("Good example: " + (d.Good.Length == 0 ? "(none)" : d.Good));
            lines.Add("Where it applies: " + (d.Topics.Count == 0 ? "All topics" : "Topics tagged " + string.Join(", ", d.Topics.ToArray())));
            lines.Add("Reason: " + (d.Why.Length == 0 ? "(none)" : d.Why));
            return lines;
        }

        /// <summary>The rule's short name, for lists and requests.</summary>
        public string Title
        {
            get
            {
                var d = Normalize();
                switch (d.Form)
                {
                    case RuleForms.Term: return "Write \"" + d.Use + "\" one way";
                    case RuleForms.Pattern: return "Match the pattern " + d.Pattern;
                    case RuleForms.Guideline: return d.Text;
                    default:
                        return GuideLayer.IsDelete(d.Use) ? "Delete \"" + d.Words + "\""
                             : GuideLayer.IsFlagOnly(d.Use) ? "Avoid \"" + d.Words + "\""
                             : "Use \"" + d.Use + "\" instead of \"" + d.Words + "\"";
                }
            }
        }

        /// <summary>The rule as a request or an imported suggestion carries it.</summary>
        public RuleCandidate ToCandidate()
        {
            var d = Normalize();
            var c = new RuleCandidate { Form = d.Form, Title = d.Title, Severity = d.Level, Why = d.Why, Good = d.Good, Topics = string.Join(", ", d.Topics.ToArray()) };
            if (d.IsRow)
            {
                c.Avoid = string.Join(", ", d.AvoidList().ToArray());
                if (d.Form == RuleForms.Pattern) c.Avoid = d.Pattern;
                c.Use = d.Use;
                c.Example = d.Bad;
            }
            else { c.Text = d.Text; c.Bad = d.Bad; }
            return c;
        }

        /// <summary>The draft of a candidate; one without a form is a word row or a guideline. Nothing is checked here.</summary>
        public static RuleDraft FromCandidate(RuleCandidate c)
        {
            if (c == null) throw new ArgumentNullException("c");
            var form = RuleForms.All.Contains(c.Form) ? c.Form : c.IsRow ? RuleForms.Word : RuleForms.Guideline;
            // A suggested row that only changes capitals ("github" to "GitHub") is a term written one way.
            if (c.Form == null && c.IsRow && Split(c.Avoid).All(a => string.Equals(a, (c.Use ?? "").Trim(), StringComparison.OrdinalIgnoreCase))) form = RuleForms.Term;
            var d = new RuleDraft
            {
                Form = form, Level = string.IsNullOrEmpty(c.Severity) ? Severity.Warning : c.Severity, Why = c.Why ?? "", Good = c.Good ?? "",
                Topics = (c.Topics ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).ToList()
            };
            if (form == RuleForms.Guideline) { d.Text = c.Text ?? c.Title ?? ""; d.Bad = c.Bad ?? ""; }
            else
            {
                d.Use = c.Use ?? "";
                d.Bad = c.Example ?? "";
                if (form == RuleForms.Pattern) d.Pattern = c.Avoid ?? "";
                else d.Words = c.Avoid ?? "";
                // A rules file says which spellings are wrong. Nothing is added to a name it lists.
                d.ListedOnly = c.Kind == "file";
                if (form == RuleForms.Term && !d.ListedOnly) d.Words = string.Join(", ", Split(d.Words).Except(CapitalVariants(d.Use)).ToArray());
            }
            return d.Normalize();
        }

        /// <summary>A rule to start from an issue: the flagged words and the suggested fix, or a guideline from the AI's reason.</summary>
        public static RuleDraft FromIssue(StyleFinding f)
        {
            if (f == null) throw new ArgumentNullException("f");
            var excerpt = Clean(f.Excerpt);
            var level = Severity.Normalize(f.Severity ?? Severity.Warning);
            var d = new RuleDraft { Level = level == Severity.Error || level == Severity.Tip ? level : Severity.Warning, Bad = excerpt };
            var replacement = f.Replacement == null ? null : Clean(f.Replacement);
            if (excerpt.Length > 0 && IsShort(excerpt) && replacement != null)
            {
                d.Words = excerpt;
                d.Use = replacement.Length == 0 ? "(delete)" : replacement;
                d.Good = replacement;
                if (string.Equals(excerpt, replacement, StringComparison.OrdinalIgnoreCase)) { d.Form = RuleForms.Term; d.Words = excerpt; }
            }
            else
            {
                d.Form = RuleForms.Guideline;
                d.Text = Clean(f.Suggestion);
                d.Good = replacement ?? "";
            }
            d.Why = d.Form == RuleForms.Guideline ? "" : Clean(f.Source == "ai" ? f.Suggestion : "");
            return d;
        }

        /// <summary>A rule to start from text selected in the editor: a few words to avoid, or a longer bad example.</summary>
        public static RuleDraft FromSelection(string selected)
        {
            var text = Clean(selected);
            if (text.Length == 0) return new RuleDraft();
            var words = text.TrimEnd('.', ',', ':', ';');   // punctuation picked up with the selection
            return IsShort(words) ? new RuleDraft { Words = words, Bad = text }
                                 : new RuleDraft { Form = RuleForms.Guideline, Bad = text };
        }

        private static bool IsShort(string text)
        {
            return text.Length <= 60 && text.Split(' ').Length <= 5 && text.IndexOfAny(new[] { ',', ';' }) < 0;
        }
    }
}
