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
    /// mechanical kind. An added article or subject and a change of spacing never are.
    /// </summary>
    internal sealed class GrammarEvidence
    {
        private readonly GrammarPass _pass;
        private readonly HashSet<string> _unpassed;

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
            var result = new StringBuilder();
            var at = 0;
            foreach (var c in WordDiff.Chunks(a, b, true))
            {
                result.Append(Join(a, at, c[0]));
                var was = Join(a, c[0], c[1]);
                var now = Join(b, c[2], c[3]);
                var before = Join(a, 0, c[0]);
                var after = Join(a, c[1], a.Count);
                // A capital starts a sentence after a period only when that period was itself proven.
                result.Append(Proven(map, id, checks, before, result.ToString(), was, now, after) ? now : was);
                at = c[1];
            }
            return result.Append(Join(a, at, a.Count)).ToString();
        }

        private bool Proven(RunMap map, string id, List<string> checks, string before, string made, string was, string now, string after)
        {
            if (_unpassed.Contains(Key(id, before, now))) return false;
            var type = GrammarEdit.TypeOf(was, now, "", _pass.Spelling);
            if (type == "article-added" || type == "subject-added") return false;
            if (was != now && Squeeze(was) == Squeeze(now)) return false;
            return checks.Contains(before + now + after) || Lists(was, now) || Mechanical(map, id, made, was, now, after);
        }

        // The checks not judged right often enough on natural text to change anything without asking. What they find is offered.
        private static readonly HashSet<string> Offered = new HashSet<string>
        {
            GrammarCheck.SpellingGuess, GrammarCheck.ConfusedByPlace, GrammarCheck.Possessive, GrammarCheck.VerbAfterHave,
            GrammarCheck.Abbreviation, GrammarCheck.Punctuation, GrammarCheck.KnownCasing, GrammarCheck.Capital, GrammarCheck.Agreement, GrammarCheck.Spacing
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

        private static bool Mechanical(RunMap map, string id, string before, string was, string now, string after)
        {
            var x = was.Trim();
            var y = now.Trim();
            // A word typed twice.
            if (y.Length == 0 && x.Length > 0 && x.All(char.IsLetter) && (Regex.IsMatch(before, @"(?<![\p{L}])" + x + @"\s*$", RegexOptions.IgnoreCase) || Regex.IsMatch(after, @"^\s*" + x + @"(?![\p{L}])", RegexOptions.IgnoreCase))) return true;
            var a = x.ToLowerInvariant();
            var b = y.ToLowerInvariant();
            if (a == "a" && b == "an" || a == "an" && b == "a") return true;
            // The mark at the end of a block that has none.
            if (x.Length == 0 && (y == "." || y == "?" || y == ":") && after.Trim().Length == 0 && map.After[id] == '\0') return true;
            // The capital that starts a sentence.
            if (x.Length > 0 && x != y && y == char.ToUpperInvariant(x[0]) + x.Substring(1))
            {
                var lead = before.TrimEnd();
                if (lead.Length == 0 ? map.Before[id] == '\0' || ".!?".IndexOf(map.Before[id]) >= 0 : ".!?".IndexOf(lead[lead.Length - 1]) >= 0) return true;
            }
            var contraction = Corrections.Contraction(x);
            return contraction != null && string.Equals(contraction, y.Replace('’', '\''), StringComparison.OrdinalIgnoreCase);
        }

        private static string Squeeze(string s) { return Regex.Replace(s, @"\s+", ""); }

        private static string Join(List<string> tokens, int from, int to) { return string.Concat(tokens.GetRange(from, to - from).ToArray()); }
    }
}
