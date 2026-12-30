using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// Which of Fix Grammar's changes are corrections, made by Change All, and which stay the writer's call. A change is a
    /// correction only when it passed the choice against the text as written and there is evidence of its own for it: the
    /// no-AI checks make the same change, the old word isn't a word or the two are a known pair, or it is of a closed
    /// mechanical kind, among them "this", "that", "these" or "those" put in agreement with its verb. An added article or
    /// subject, a change of capitals only and a change of spacing never are.
    /// </summary>
    internal sealed class GrammarEvidence
    {
        private readonly GrammarPass _pass;
        private readonly HashSet<string> _unpassed;

        /// <summary>The route that confirmed each change kept (<see cref="Key"/>).</summary>
        public readonly Dictionary<string, string> Routes = new Dictionary<string, string>(StringComparer.Ordinal);

        public GrammarEvidence(GrammarPass pass, HashSet<string> unpassed)
        {
            _pass = pass;
            _unpassed = unpassed;
        }

        /// <summary>How a change is told apart: its run, the word before it, and what it puts there.</summary>
        public static string Key(string id, string before, string now)
        {
            return id + "|" + Regex.Match(before, @"[\p{L}\p{N}'’]*(?=[^\p{L}\p{N}]*$)").Value + "|" + now.Trim();
        }

        /// <summary>The run with only the proven changes of <paramref name="made"/>.</summary>
        public string Keep(RunMap map, XmlNode block, string id, string old, string made)
        {
            var a = WordDiff.Tokens(old);
            var b = WordDiff.Tokens(made);
            if ((long)a.Count * b.Count > WordDiff.MaxCells) return old;
            var checks = Checks(map, block, id);
            var chunks = WordDiff.Chunks(a, b, true);
            var keep = new bool[chunks.Count];
            // A change can be what proves the one beside it, as "features" does "are", so each pass reads what is kept so far.
            for (var more = true; more;)
            {
                more = false;
                for (var i = 0; i < chunks.Count; i++)
                {
                    var c = chunks[i];
                    if (keep[i]) continue;
                    var before = Applied(a, b, chunks, keep, 0, i);
                    var after = Applied(a, b, chunks, keep, i + 1, chunks.Count);
                    keep[i] = Route(map, block, id, checks, before, Join(a, c[0], c[1]), Join(b, c[2], c[3]), after) != null;
                    more |= keep[i];
                }
            }
            // Two changes of form or number a word or two apart were made to agree, so one of them alone can leave them not.
            for (var more = true; more;)
            {
                more = false;
                for (var i = 0; i < chunks.Count; i++)
                    foreach (var j in new[] { i - 1, i + 1 })
                        if (keep[i] && j >= 0 && j < chunks.Count && !keep[j] && Agreeing(a, b, chunks[i]) && Agreeing(a, b, chunks[j]) &&
                            Words(a, chunks[Math.Min(i, j)][1], chunks[Math.Max(i, j)][0]) <= 1)
                        {
                            keep[i] = false;
                            more = true;
                        }
            }
            for (var i = 0; i < chunks.Count; i++)
            {
                if (!keep[i]) continue;
                var c = chunks[i];
                var before = Applied(a, b, chunks, keep, 0, i);
                var route = Route(map, block, id, checks, before, Join(a, c[0], c[1]), Join(b, c[2], c[3]), Applied(a, b, chunks, keep, i + 1, chunks.Count));
                if (route != null) Routes[Key(id, before, Join(b, c[2], c[3]))] = route;
            }
            return Applied(a, b, chunks, keep, 0, chunks.Count);
        }

        // The text from the end of chunk from-1 to the start of chunk to, with the chunks kept between them made.
        private static string Applied(List<string> a, List<string> b, List<int[]> chunks, bool[] keep, int from, int to)
        {
            var result = new StringBuilder();
            var at = from == 0 ? 0 : chunks[from - 1][1];
            for (var i = from; i < to; i++)
            {
                var c = chunks[i];
                result.Append(Join(a, at, c[0])).Append(keep[i] ? Join(b, c[2], c[3]) : Join(a, c[0], c[1]));
                at = c[1];
            }
            return result.Append(Join(a, at, to < chunks.Count ? chunks[to][0] : a.Count)).ToString();
        }

        private bool Agreeing(List<string> a, List<string> b, int[] c)
        {
            var was = Join(a, c[0], c[1]).Trim();
            var now = Join(b, c[2], c[3]).Trim();
            if (IsDemonstrative(was) && IsDemonstrative(now)) return true;
            var type = GrammarEdit.TypeOf(was, now, "", _pass.Spelling);
            return type == "noun-number" || type == "verb-number" || type == "verb-form";
        }

        private static int Words(List<string> tokens, int from, int to) { return tokens.GetRange(from, to - from).Count(t => t.Any(char.IsLetterOrDigit)); }

        // The route that shows the change is a correction, or null when none does.
        private string Route(RunMap map, XmlNode block, string id, List<string> checks, string before, string was, string now, string after)
        {
            if (_unpassed.Contains(Key(id, before, now))) return null;
            var type = GrammarEdit.TypeOf(was, now, "", _pass.Spelling);
            if (type == "article-added" || type == "subject-added") return null;
            if (was != now && (Squeeze(was) == Squeeze(now) || string.Equals(was, now, StringComparison.OrdinalIgnoreCase))) return null;
            return checks.Contains(before + now + after) ? FixConfidence.Checked
                : Lists(was, now) ? FixConfidence.Listed
                : Mechanical(map, id, before, was, now, after) ? FixConfidence.Mechanical
                : _pass.English && GrammarCheck.Proves(before, was, now, after, _pass.Spelling, _pass.Language) ? FixConfidence.Proved : null;
        }

        // The checks not judged right often enough on natural text to change anything without asking. What they find is offered.
        internal static readonly HashSet<string> Offered = new HashSet<string>
        {
            GrammarCheck.SpellingGuess, GrammarCheck.ConfusedByPlace, GrammarCheck.Possessive, GrammarCheck.VerbAfterHave,
            GrammarCheck.Abbreviation, GrammarCheck.Punctuation, GrammarCheck.KnownCasing, GrammarCheck.Spacing,
            GrammarCheck.Demonstrative, GrammarCheck.SentenceVerb, GrammarCheck.AuxiliaryForm,
            GrammarCheck.RepeatedPhrase, GrammarCheck.TwoWords, GrammarCheck.LookAlike, GrammarCheck.MethodSpace, GrammarCheck.ProductName,
            // These guess at what the writer meant, which no rule about the words around them can prove.
            GrammarCheck.Confused, GrammarCheck.Doubled, GrammarCheck.MissingWord,
            // Correct sentences written to get past their conditions did.
            GrammarCheck.EndMark, GrammarCheck.NounNumber, GrammarCheck.VerbForm, GrammarCheck.VerbElsewhere, GrammarCheck.Article
        };

        // The run as each finding of the checks, and each pair of them, would leave it.
        private List<string> Checks(RunMap map, XmlNode block, string id)
        {
            var removed = TrackedChanges.RemoveIds(block.OwnerDocument);
            var readable = new StringBuilder();
            var spans = new List<Tuple<XmlNode, int, int>>();
            Action<XmlNode> walk = null;
            walk = n =>
            {
                foreach (XmlNode c in n.ChildNodes)
                    if (c is XmlCharacterData)
                    {
                        if (c.NodeType == XmlNodeType.Comment) continue;
                        spans.Add(Tuple.Create(c, readable.Length, c.Value.Length));
                        readable.Append(c.Value);
                    }
                    else if (c.NodeType == XmlNodeType.Element && !TrackedChanges.IsDeleted(c, removed))
                    {
                        if (GrammarCheck.StandsForSomething((XmlElement)c)) readable.Append('\uFFFC');
                        else walk(c);
                    }
            };
            walk(block);
            var run = map.Runs[id];
            var span = spans.FirstOrDefault(s => s.Item1 == run);
            var old = map.Texts[id];
            var made = new List<string>();
            if (span == null || !_pass.English) return made;
            var found = GrammarCheck.Of(readable.ToString(), new GrammarContext
            {
                Spelling = _pass.Spelling, Language = _pass.Language, IsParagraph = block is XmlElement && GrammarCheck.IsRunningText((XmlElement)block),
                AsWritten = GrammarCheck.Forms(block.OwnerDocument.DocumentElement.InnerText, _pass.Glossary),
                IsName = w => _pass.Glossary.Contains(w, StringComparer.OrdinalIgnoreCase) || _pass.InProject != null && _pass.InProject(w),
                IsProtected = i => spans.Any(s => i >= s.Item2 && i < s.Item2 + s.Item3 && MeaningGuard.InCode((XmlText)(s.Item1 as XmlText ?? run)))
            }).Where(f => !Offered.Contains(f.RuleId) && f.Start >= span.Item2 && f.Start + f.Length <= span.Item2 + span.Item3).OrderByDescending(f => f.Start).ToList();
            for (var i = 0; i < found.Count; i++)
                for (var j = i; j < found.Count; j++)
                {
                    var text = old;
                    foreach (var f in i == j ? new[] { found[i] } : new[] { found[i], found[j] })
                        if (f.Start - span.Item2 + f.Length <= text.Length) text = text.Remove(f.Start - span.Item2, f.Length).Insert(f.Start - span.Item2, f.Replacement);
                    made.Add(text);
                }
            return made;
        }

        private static readonly Regex OneWord = new Regex(@"^\p{L}+(?:['’]\p{L}+)*$");

        private bool Lists(string was, string now)
        {
            was = was.Trim();
            now = now.Trim();
            if (!OneWord.IsMatch(was) || !OneWord.IsMatch(now)) return false;
            if (Corrections.IsListedMisspelling(was.ToLowerInvariant(), now.ToLowerInvariant()) || Corrections.IsConfusablePair(was, now)) return true;
            return _pass.Spelling != null && _pass.Spelling.IsWord(was, _pass.Language) == false && _pass.Spelling.IsWord(now, _pass.Language) == true;
        }

        private bool Mechanical(RunMap map, string id, string before, string was, string now, string after)
        {
            var x = was.Trim();
            var y = now.Trim();
            // A word typed twice.
            if (y.Length == 0 && x.Length > 0 && x.All(char.IsLetter) && (Regex.IsMatch(before, @"(?<![\p{L}])" + x + @"\s*$", RegexOptions.IgnoreCase) || Regex.IsMatch(after, @"^\s*" + x + @"(?![\p{L}])", RegexOptions.IgnoreCase))) return true;
            var a = x.ToLowerInvariant();
            var b = y.ToLowerInvariant();
            // An article only where the word after it shows the one written was wrong.
            if (a == "a" && b == "an" || a == "an" && b == "a")
                return GrammarCheck.Of(x + after, new GrammarContext { Spelling = _pass.Spelling, Language = _pass.Language })
                    .Any(f => f.RuleId == GrammarCheck.Article && f.Start == 0);
            // The mark at the end of a block that has none.
            if (x.Length == 0 && (y == "." || y == "?" || y == ":") && after.Trim().Length == 0 && map.After[id] == '\0') return true;
            if (Agrees(map, id, before, x, y, after)) return true;
            var contraction = Corrections.Contraction(x);
            return contraction != null && string.Equals(contraction, y.Replace('’', '\''), StringComparison.OrdinalIgnoreCase);
        }

        private static readonly string[] Singular = { "this", "that", "is", "was", "has" };
        private static readonly string[] Plurals = { "these", "those", "are", "were", "have" };

        /// <summary>
        /// "This are" to "These are" or "This is": a demonstrative that starts a sentence and the verb right after it can't
        /// disagree. Inside a sentence they can, as in "the settings for this are", so nothing is taken from there.
        /// </summary>
        private static bool Agrees(RunMap map, string id, string before, string was, string now, string after)
        {
            var x = was.ToLowerInvariant();
            var y = now.ToLowerInvariant();
            var demonstrative = IsDemonstrative(x) && IsDemonstrative(y);
            string first, second, lead;
            if (demonstrative)
            {
                first = y;
                second = Regex.Match(after, @"^\s+(is|are|was|were|has|have)\b").Groups[1].Value;
                lead = before;
            }
            else
            {
                var m = Regex.Match(before, @"(?<![\p{L}'’-])(this|that|these|those)\s+$", RegexOptions.IgnoreCase);
                first = m.Groups[1].Value.ToLowerInvariant();
                second = y;
                lead = m.Success ? before.Substring(0, m.Index) : before;
            }
            var other = demonstrative ? second : x;
            // The words disagreed before and agree after.
            if (first.Length == 0 || second.Length == 0 || Number(first) == 0 || Number(first) != Number(second)) return false;
            if (demonstrative ? Number(x) == Number(other) : Number(other) == 0 || Number(other) == Number(first)) return false;
            lead = lead.TrimEnd();
            return lead.Length == 0 ? map.Before[id] == '\0' || ".!?".IndexOf(map.Before[id]) >= 0 : ".!?".IndexOf(lead[lead.Length - 1]) >= 0;
        }

        internal static bool IsDemonstrative(string word)
        {
            word = word.ToLowerInvariant();
            return word == "this" || word == "that" || word == "these" || word == "those";
        }

        private static int Number(string word) { return Singular.Contains(word) ? 1 : Plurals.Contains(word) ? 2 : 0; }

        private static string Squeeze(string s) { return Regex.Replace(s, @"\s+", ""); }

        private static string Join(List<string> tokens, int from, int to) { return string.Concat(tokens.GetRange(from, to - from).ToArray()); }
    }
}
