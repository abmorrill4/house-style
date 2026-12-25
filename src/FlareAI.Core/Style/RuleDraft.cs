using System;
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

        public bool IsRow { get { return Form != RuleForms.Guideline; } }

        public RuleDraft Copy()
        {
            var c = (RuleDraft)MemberwiseClone();
            c.Topics = new List<string>(Topics);
            return c;
        }

        /// <summary>Text as the guide reads it back: line breaks and runs of spaces are one space.</summary>
        internal static string Clean(string s) { return Regex.Replace(s ?? "", @"[ \t\r\n\f\v]+", " ").Trim(' ', '\t', '\r', '\n'); }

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
            d.Bad = Clean(d.Bad);
            d.Good = Clean(d.Good);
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
            words.AddRange(CapitalVariants(term).Where(v => !words.Contains(v)));
            return words;
        }

        /// <summary>
        /// Why this rule can't be saved, in words for the writer, or null. <paramref name="complete"/> also asks for the
        /// reason and both examples, as the window does.
        /// </summary>
        public string Problem(bool complete)
        {
            var d = Normalize();
            try
            {
                foreach (var s in new[] { d.Words, d.Use, d.Pattern, d.Text, d.Why, d.Bad, d.Good }.Concat(d.Topics))
                    XmlConvert.VerifyXmlChars(s);
            }
            catch (XmlException) { return "Remove the characters that can't be saved in a topic."; }
            if (d.Level != Severity.Error && d.Level != Severity.Warning && d.Level != Severity.Tip) return "Choose Error, Warning or Suggestion.";
            if (d.Topics.Any(t => !TagName.IsMatch(t))) return "Write each condition tag as the tag set, a dot and the tag, for example Default.ScreenOnly.";
            switch (d.Form)
            {
                case RuleForms.Word:
                    if (d.Words.Length == 0) return "Type the word or phrase to avoid.";
                    if (Split(d.Words).Any(LintPatterns.MatchesMarkup)) return "House Style checks the text of a topic, so the words can't contain markup.";
                    if (!GuideLayer.IsDelete(d.Use) && !GuideLayer.IsFlagOnly(d.Use) && Split(d.Words).Any(w => string.Equals(w, d.Use, StringComparison.OrdinalIgnoreCase)))
                        return "The word to use is the same as the word to avoid. To fix capitals, choose Write a term one way.";
                    break;
                case RuleForms.Term:
                    if (d.Use.Length == 0) return "Type the term the way you want it written.";
                    if (d.Use.IndexOfAny(new[] { ',', ';' }) >= 0) return "Type one term, without commas or semicolons.";
                    if (d.AvoidList().Count == 0) return "Type at least one other way people write the term.";
                    if (d.AvoidList().Any(LintPatterns.MatchesMarkup)) return "House Style checks the text of a topic, so the words can't contain markup.";
                    break;
                case RuleForms.Pattern:
                    var bad = PatternProblem(d.Pattern);
                    if (bad != null) return bad;
                    break;
                default:
                    if (d.Text.Length == 0) return "Write the guideline.";
                    if (Regex.IsMatch(d.Text, @"^(Bad|Good|Why|Only in topics tagged):", RegexOptions.IgnoreCase))
                        return "Start the guideline with your own words.";
                    break;
            }
            if (!complete) return null;
            if (d.Why.Length == 0) return "Type a reason.";
            if (d.Bad.Length == 0) return "Type a bad example.";
            if (d.Good.Length == 0) return "Type a good example.";
            return null;
        }

        private static readonly Regex TagName = new Regex(@"^[^.,;]+\.[^,;]+$");

        /// <summary>Why a pattern is refused: it doesn't compile, matches nothing, looks for markup, or runs too long.</summary>
        public static string PatternProblem(string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return "Type the pattern.";
            if (pattern != Clean(pattern)) return @"Use \s in the pattern instead of line breaks or repeated spaces.";
            Regex rx;
            try { rx = new Regex(pattern, RegexOptions.CultureInvariant); }
            catch (ArgumentException ex) { return "The pattern isn't valid. " + ex.Message; }
            // The probes below must end, whatever the process default is. The .NET 4.0 reference has no constructor with a
            // time limit; every runtime that loads Core has it.
            var limited = typeof(Regex).GetConstructor(new[] { typeof(string), typeof(RegexOptions), typeof(TimeSpan) });
            if (limited != null) rx = (Regex)limited.Invoke(new object[] { pattern, RegexOptions.CultureInvariant, RegexLimit.Timeout });
            if (LintPatterns.MatchesMarkup(pattern)) return "House Style checks the text of a topic, so the pattern can't look for markup.";
            try
            {
                if (rx.IsMatch("")) return "The pattern matches empty text, so it would match everywhere.";
                // Long runs of one kind of character are where a pattern that backtracks badly shows itself.
                foreach (var probe in new[] { new string('a', 40) + "!", new string(' ', 40) + "!", new string('1', 40) + "!", "word " + string.Join(" ", Enumerable.Repeat("word", 30).ToArray()) + "!" })
                    rx.IsMatch(probe);
            }
            catch (TimeoutException) { return "The pattern takes too long to run. Use a simpler pattern."; }
            return null;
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
                if (form == RuleForms.Term) d.Words = string.Join(", ", Split(d.Words).Except(CapitalVariants(d.Use)).ToArray());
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
