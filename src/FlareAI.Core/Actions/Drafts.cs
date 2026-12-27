using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Logging;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>New text drafted for the place after a paragraph or heading, checked and ready to insert (or not).</summary>
    public sealed class DraftProposal
    {
        /// <summary>The paragraph or heading the new text follows.</summary>
        public XmlNode Anchor { get; set; }
        /// <summary>The new blocks, imported into the topic's document but not attached.</summary>
        public IList<XmlNode> ProposedBlocks { get; set; }
        public string ProposedXml { get; set; }
        public ValidationResult Validation { get; set; }
        public LlmResponse Raw { get; set; }
        /// <summary>Style issues still in the draft after the one repair round.</summary>
        public List<StyleFinding> RemainingLint { get; set; }
        public List<string> Notes { get; set; }
        /// <summary>How many places the draft leaves for the author to fill in ("Add details here.").</summary>
        public int Gaps { get; set; }
        /// <summary>Numbers, names and code the draft uses that the topic and the instruction don't contain. A warning, not proof.</summary>
        public List<string> NewTerms { get; set; }
        /// <summary>What the topic doesn't say that the model would have needed.</summary>
        public string Missing { get; set; }
    }

    /// <summary>Checks on a draft that need no model.</summary>
    public static class DraftFacts
    {
        public const string GapToken = "{{GAP}}";
        public const string GapHtml = "<strong>Add details here.</strong> The topic doesn't cover this.";

        /// <summary>Swaps every {{GAP}} for the visible gap text. Returns the number of gaps.</summary>
        public static int FillGaps(ref string xml)
        {
            if (string.IsNullOrEmpty(xml)) return 0;
            var n = Regex.Matches(xml, Regex.Escape(GapToken)).Count;
            xml = xml.Replace(GapToken, GapHtml);
            return n;
        }

        /// <summary>
        /// Numbers and capitalized names (not at the start of a sentence) in <paramref name="draft"/> that appear nowhere in
        /// <paramref name="known"/> (the topic text and the instruction). At most <paramref name="most"/>. Numbers are compared
        /// by value, so "99" matches "$99" and "ninety nine dollars". Names match as whole words, singular or plural.
        /// </summary>
        public static List<string> NewTerms(string known, string draft, int most = 6)
        {
            var numbers = KnownNumbers(known ?? "");
            var words = KnownWords(known ?? "");
            var found = new List<string>();
            foreach (Match m in Regex.Matches(draft ?? "", @"(?<![\w.])(?<n>" + Digits + ")(?:" + Unit + @")?|(?<=[a-z,;:] )[A-Z][A-Za-z0-9]{2,}"))
            {
                var term = m.Value.Trim();
                if (found.Contains(term) || term == "Add" || term == "The") continue;
                if (m.Groups["n"].Success ? HasNumber(numbers, Number(m.Groups["n"].Value), UnitName(m.Groups["u"].Value)) : HasWord(words, term.ToLowerInvariant())) continue;
                found.Add(term);
                if (found.Count == most) break;
            }
            return found;
        }

        private const string Digits = @"\d+(?:,\d{3})*(?:\.\d+)*";
        private const string Unit = @"\s?(?<u>(?:seconds?|secs?|minutes?|mins?|hours?|hrs?|days?|percent|MB|GB|KB)\b|%)";

        private static readonly string[] Ones = "zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen".Split(' ');
        private static readonly string[] Tens = "twenty thirty forty fifty sixty seventy eighty ninety".Split(' ');

        private static string Number(string digits)
        {
            var n = digits.Replace(",", "");
            if (n.IndexOf('.') >= 0) return n;
            n = n.TrimStart('0');
            return n.Length == 0 ? "0" : n;
        }

        private static string UnitName(string unit)
        {
            var u = (unit ?? "").ToLowerInvariant().TrimEnd('s');
            if (u == "%") return "percent";
            if (u == "sec") return "second";
            if (u == "min") return "minute";
            if (u == "hr") return "hour";
            return u;
        }

        /// <summary>A number with a unit is known when the source has the value with that unit or with none.</summary>
        private static bool HasNumber(Dictionary<string, HashSet<string>> known, string value, string unit)
        {
            HashSet<string> units;
            return known.TryGetValue(value, out units) && (unit.Length == 0 || units.Contains("") || units.Contains(unit));
        }

        private static void AddNumber(Dictionary<string, HashSet<string>> known, string value, string unit)
        {
            HashSet<string> units;
            if (!known.TryGetValue(value, out units)) known[value] = units = new HashSet<string>();
            units.Add(unit);
        }

        /// <summary>Every number in the text, written in digits or in words ("forty eight", "version two point five").</summary>
        private static Dictionary<string, HashSet<string>> KnownNumbers(string text)
        {
            var known = new Dictionary<string, HashSet<string>>();
            foreach (Match m in Regex.Matches(text, "(?<n>" + Digits + ")(?:" + Unit + ")?", RegexOptions.IgnoreCase))
                AddNumber(known, Number(m.Groups["n"].Value), UnitName(m.Groups["u"].Value));

            var words = Regex.Matches(text.ToLowerInvariant(), "[a-z]+").Cast<Match>().Select(m => m.Value).ToList();
            long previous = -1;
            var previousEnd = -1;
            for (var i = 0; i < words.Count;)
            {
                long value;
                var end = SpokenNumber(words, i, out value);
                if (end == i) { i++; continue; }
                var text_ = value.ToString(CultureInfo.InvariantCulture);
                var next = end;
                if (next + 1 < words.Count && words[next] == "point" && Array.IndexOf(Ones, words[next + 1]) >= 0)
                {
                    text_ += ".";
                    for (next++; next < words.Count && Array.IndexOf(Ones, words[next]) >= 0 && Array.IndexOf(Ones, words[next]) < 10; next++)
                        text_ += Array.IndexOf(Ones, words[next]).ToString(CultureInfo.InvariantCulture);
                }
                var unit = next < words.Count && Regex.IsMatch(words[next], "^(seconds?|minutes?|hours?|days?|percent)$") ? UnitName(words[next]) : "";
                AddNumber(known, text_, unit);
                // A spoken year is two numbers side by side: "twenty twenty six".
                if (i == previousEnd && (previous == 19 || previous == 20) && value >= 10 && value <= 99)
                    AddNumber(known, (previous * 100 + value).ToString(CultureInfo.InvariantCulture), unit);
                previous = value;
                previousEnd = end;
                i = next;
            }
            return known;
        }

        /// <summary>Reads the number that starts at <paramref name="start"/>. Returns where it ends, or start when there is none.</summary>
        private static int SpokenNumber(List<string> words, int start, out long value)
        {
            long total = 0, part = 0;
            var i = start;
            if (words[i] == "a" && i + 1 < words.Count && Multiplier(words[i + 1]) > 0) { part = 1; i++; }
            for (; i < words.Count; i++)
            {
                var one = Array.IndexOf(Ones, words[i]);
                var ten = Array.IndexOf(Tens, words[i]);
                var times = Multiplier(words[i]);
                if (ten >= 0 && part % 100 == 0) part += (ten + 2) * 10;
                else if (one >= 0 && (part % 100 == 0 || (one > 0 && one < 10 && part % 100 >= 20 && part % 10 == 0))) part += one;
                else if (times == 100) part = Math.Max(part, 1) * 100;
                else if (times > 0) { total += Math.Max(part, 1) * times; part = 0; }
                else if (words[i] == "and" && i > start && Multiplier(words[i - 1]) > 0 && i + 1 < words.Count && (Array.IndexOf(Ones, words[i + 1]) > 0 || Array.IndexOf(Tens, words[i + 1]) >= 0)) continue;
                else break;
            }
            value = total + part;
            return i;
        }

        private static long Multiplier(string word)
        {
            return word == "hundred" ? 100 : word == "thousand" ? 1000 : word == "million" ? 1000000 : word == "dozen" ? 12 : 0;
        }

        /// <summary>The words of the text, and each pair of neighbors joined, so "ChatGPT" matches "chat gpt".</summary>
        private static HashSet<string> KnownWords(string text)
        {
            var words = Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{N}]+").Cast<Match>().Select(m => m.Value).ToList();
            var known = new HashSet<string>(words);
            for (var i = 1; i < words.Count; i++) known.Add(words[i - 1] + words[i]);
            return known;
        }

        private static bool HasWord(HashSet<string> known, string word)
        {
            var forms = new List<string> { word, word + "s", word + "es", word + "ed", word + "ing" };
            if (word.EndsWith("e")) { forms.Add(word + "d"); forms.Add(word.Substring(0, word.Length - 1) + "ing"); }
            if (word.EndsWith("y")) forms.Add(word.Substring(0, word.Length - 1) + "ies");
            foreach (var ending in new[] { "s", "es", "ed", "ing" })
                if (word.Length > ending.Length + 2 && word.EndsWith(ending)) forms.Add(word.Substring(0, word.Length - ending.Length));
            if (word.Length > 4 && word.EndsWith("ies")) forms.Add(word.Substring(0, word.Length - 3) + "y");
            return forms.Any(known.Contains);
        }
    }

    public sealed partial class ActionRunner
    {
        /// <summary>
        /// Drafts new blocks to go right after <paramref name="anchor"/> (see <see cref="DraftAnchor"/>). One model call, plus one repair
        /// round when the draft breaks style rules. Nothing is written: the proposal goes to <see cref="ApplyInsert"/> when the author agrees.
        /// </summary>
        public DraftProposal Draft(IDocumentAdapter doc, XmlNode anchor, string instruction)
        {
            if (doc == null || anchor == null) throw new InvalidOperationException(DraftAnchor.NoPlace);
            TextViews.RequireWritable(doc);
            var body = BlockSelector.FindBody(doc.Document);
            if (body == null || DraftAnchor.InsertIndex(body, anchor) < 0) throw new InvalidOperationException(DraftAnchor.NoPlace);
            if (string.IsNullOrEmpty((instruction ?? "").Trim())) throw new InvalidOperationException("Type what the new text should say.");

            var section = SectionBlocks(body, anchor);
            var sectionText = string.Join("\n", section.Select(b => Regex.Replace(AcceptedView.Of(new List<XmlNode> { b })[0].InnerText, @"\s+", " ").Trim()).Where(t => t.Length > 0).ToArray());
            if (sectionText.Length > 3000) sectionText = sectionText.Substring(sectionText.Length - 3000);
            var after = Regex.Replace(AcceptedView.Of(new List<XmlNode> { anchor })[0].InnerText, @"\s+", " ").Trim();
            var scope = ScopeOf(section.Count > 0 ? section : new List<XmlNode> { anchor });
            var title = TopicTitle(doc.Document);
            var headings = HeadingPath(body, anchor);
            var known = sectionText + " " + title + " " + instruction;

            var notes = new List<string>();
            var proposal = DraftOnce(doc, anchor, _prompts.BuildCompose(instruction, title, headings, sectionText, after), scope, known, notes);
            if (!proposal.Validation.IsValid || _style == null) { proposal.Notes = notes; return proposal; }

            // Self-check, as Rewrite does: lint the draft and give the model one chance to fix what it left in.
            var at = new[] { anchor.ParentNode };
            var left = Significant(SafeLint(proposal.ProposedBlocks, notes, at));
            if (left.Count > 0)
            {
                var again = DraftOnce(doc, anchor, _prompts.BuildCompose(instruction + "\nAlso fix these, which your first version left in:\n" + Summarize(left), title, headings, sectionText, after), scope, known, notes);
                var leftAfter = again.Validation.IsValid ? Significant(SafeLint(again.ProposedBlocks, notes, at)) : left;
                if (again.Validation.IsValid && leftAfter.Count < left.Count) { proposal = again; left = leftAfter; }
            }
            proposal.RemainingLint = left;
            proposal.Notes = notes;
            return proposal;
        }

        /// <summary>The fixed instruction for Write an Introduction.</summary>
        public string IntroductionInstruction() { return _prompts.BuildIntroduction(); }

        private DraftProposal DraftOnce(IDocumentAdapter doc, XmlNode anchor, string user, GuideScope scope, string known, List<string> notes)
        {
            var resp = Ask("compose", user, Contracts.EditSchema, null, scope);
            var p = new DraftProposal
            {
                Anchor = anchor, Raw = resp, Validation = new ValidationResult(), RemainingLint = new List<StyleFinding>(),
                Notes = notes, NewTerms = new List<string>(), ProposedBlocks = new List<XmlNode>()
            };
            try
            {
                var xml = Contracts.ReadRevised(resp);
                p.Gaps = DraftFacts.FillGaps(ref xml);
                p.ProposedXml = xml;
                p.Missing = resp.Json == null ? null : (string)resp.Json["note"];
                p.ProposedBlocks = XhtmlFragment.ParseInto(xml, doc.Document);
                var refusal = NodeWrites.InsertRefusal(p.ProposedBlocks);
                if (refusal != null) p.Validation.Errors.Add(refusal);
                else p.NewTerms = DraftFacts.NewTerms(known, string.Join(" ", p.ProposedBlocks.Select(b => b.InnerText).ToArray()));
            }
            catch (XmlException xe) { p.Validation.Errors.Add("The draft was not well-formed XML, so nothing was changed. " + xe.Message); }
            catch (FormatException fe) { p.Validation.Errors.Add(fe.Message); }
            return p;
        }

        /// <summary>Inserts a valid draft right after its anchor as one undoable tracked change. Refuses an invalid one.</summary>
        public string ApplyInsert(IDocumentAdapter doc, DraftProposal proposal, string operationName)
        {
            if (proposal == null || !proposal.Validation.IsValid) throw new InvalidOperationException("Cannot insert: the draft failed its checks.");
            TextViews.RequireWritable(doc);
            var body = BlockSelector.FindBody(doc.Document);
            var index = DraftAnchor.InsertIndex(body, proposal.Anchor);
            if (index < 0) throw new InvalidOperationException("The paragraph the new text follows is no longer in the topic. Click in the topic and try again.");
            var blocks = proposal.ProposedBlocks.Where(b => b.NodeType == XmlNodeType.Element).ToList();
            var refusal = NodeWrites.InsertRefusal(blocks);
            if (refusal != null) throw new InvalidOperationException(refusal);
            WriteTracked(doc.SourcePath, () => doc.InsertBlocks(operationName, body, index, blocks));
            Diagnostics.Log("Applied " + operationName + ": " + blocks.Count + " blocks inserted");
            return "Inserted " + Plural.Of(blocks.Count, "block") + " as a tracked change.";
        }

        /// <summary>The blocks of the section the anchor is in: from the heading above it (or the top) to the next heading.</summary>
        private static List<XmlNode> SectionBlocks(XmlNode body, XmlNode anchor)
        {
            var all = body.ChildNodes.Cast<XmlNode>().Where(n => n.NodeType == XmlNodeType.Element).ToList();
            var at = all.IndexOf(anchor);
            if (at < 0) return new List<XmlNode>();
            var start = at;
            while (start > 0 && !IsHeading(all[start])) start--;
            var end = at;
            while (end + 1 < all.Count && !IsHeading(all[end + 1])) end++;
            return all.GetRange(start, end - start + 1);
        }

        private static bool IsHeading(XmlNode n) { var s = n.LocalName; return s.Length == 2 && s[0] == 'h' && s[1] >= '1' && s[1] <= '6'; }

        /// <summary>"Install the agent > Before you start": the headings above the anchor, outermost first.</summary>
        private static string HeadingPath(XmlNode body, XmlNode anchor)
        {
            var all = body.ChildNodes.Cast<XmlNode>().Where(n => n.NodeType == XmlNodeType.Element).ToList();
            var at = all.IndexOf(anchor);
            var path = new List<string>();
            var level = 7;
            for (var i = at; i >= 0; i--)
            {
                if (!IsHeading(all[i])) continue;
                var l = all[i].LocalName[1] - '0';
                if (l >= level) continue;
                level = l;
                path.Insert(0, Regex.Replace(all[i].InnerText, @"\s+", " ").Trim());
            }
            return string.Join(" > ", path.ToArray());
        }
    }
}
