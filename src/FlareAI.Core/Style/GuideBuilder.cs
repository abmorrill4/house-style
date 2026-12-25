using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Style
{
    /// <summary>One form of a term and how often the content uses it.</summary>
    public sealed class TermForm
    {
        public string Text { get; set; }
        public int Count { get; set; }
        /// <summary>The plural counted with this form ("members" for "member"), or null.</summary>
        public string Plural { get; set; }
    }

    /// <summary>A sentence from the content (or the author's notes) that shows a candidate rule.</summary>
    public sealed class CandidateExample { public string Text { get; set; } public string File { get; set; } public string Form { get; set; } }

    /// <summary>
    /// A proposed style-guide rule: mined from the project's content (spelling variants, competing words,
    /// capitalization, heading case) or extracted by the AI from notes or an old guide. Becomes a table row
    /// (Avoid/Use/Severity/Why/Example, enforced by the linter) or a bullet with Bad/Good (applied by the AI).
    /// </summary>
    public sealed class RuleCandidate
    {
        public string Id { get; set; }
        /// <summary>spelling, synonym, capitalization, heading, or notes.</summary>
        public string Kind { get; set; }
        public string Title { get; set; }
        public List<TermForm> Forms { get; set; } = new List<TermForm>();
        public List<CandidateExample> Examples { get; set; } = new List<CandidateExample>();
        /// <summary>The preferred form (the most used, until the owner picks another).</summary>
        public string Prefer { get; set; }
        // As a table row
        public string Avoid { get; set; }
        public string Use { get; set; }
        public string Severity { get; set; } = "warning";
        public string Why { get; set; }
        public string Example { get; set; }
        // As a bullet
        public string Text { get; set; }
        public string Bad { get; set; }
        public string Good { get; set; }
        /// <summary>"word", "term", "pattern" or "guideline" for a rule from a rules file; else null.</summary>
        public string Form { get; set; }
        /// <summary>What the writer should know about how this rule sits against the guide, shown with its evidence.</summary>
        public string GuideNote { get; set; }
        /// <summary>Why the writer has to look before picking this rule. Such a rule is never checked for them.</summary>
        public string Doubt { get; set; }
        /// <summary>Where a notes-extracted rule came from (quoted from the notes).</summary>
        public string Quote { get; set; }
        /// <summary>The file name, or "Pasted text", of the notes the rule was extracted from.</summary>
        public string Source { get; set; }
        public int Impact { get; set; }

        public bool IsRow { get { return !string.IsNullOrEmpty(Avoid); } }

        /// <summary>
        /// True when two suggested rules say the same thing, so a second import that words a rule a little differently is not listed again.
        /// Rows are the same when they avoid the same words (the preferred word may be phrased differently or left open). Prose rules are the
        /// same when their titles match, or most of their meaningful words do.
        /// </summary>
        public static bool SameRule(RuleCandidate a, RuleCandidate b)
        {
            if (a == null || b == null) return false;
            // A rules file says what its author meant, so only an identical rule of it is a repeat.
            var file = a.Kind == "file" || b.Kind == "file";
            if (a.Form == "pattern" || b.Form == "pattern")
                return a.Form == b.Form && a.Avoid == b.Avoid && (!file || SameUse(a.Use, b.Use));
            if (a.IsRow || b.IsRow)
                return a.IsRow && b.IsRow && Entries(a.Avoid).SetEquals(Entries(b.Avoid)) && (!file || SameUse(a.Use, b.Use));
            if (file) return Exact(a.Text) == Exact(b.Text);
            var ta = Words(a.Title); var tb = Words(b.Title);
            if (ta.Count > 0 && ta.SetEquals(tb)) return true;
            var wa = Words((a.Title ?? "") + " " + (a.Text ?? "")); var wb = Words((b.Title ?? "") + " " + (b.Text ?? ""));
            if (wa.Count == 0 || wb.Count == 0) return false;
            var shared = wa.Count(wb.Contains);
            return shared * 10 >= Math.Min(wa.Count, wb.Count) * 7;   // 70% of the shorter rule's words are in the other
        }

        private static readonly HashSet<string> Filler = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "a", "an", "the", "of", "to", "and", "or", "in", "on", "for", "is", "are", "be", "it", "that", "this", "with", "as", "at", "by", "never", "always", "do", "not", "use", "write", "avoid" };

        /// <summary>The words of a row as typed, symbols included.</summary>
        private static HashSet<string> Entries(string list)
        {
            return new HashSet<string>((list ?? "").Split(',', ';').Select(w => w.Trim()).Where(w => w.Length > 0), StringComparer.OrdinalIgnoreCase);
        }

        private static bool SameUse(string a, string b)
        {
            a = (a ?? "").Trim(); b = (b ?? "").Trim();
            return a == b || GuideLayer.IsDelete(a) && GuideLayer.IsDelete(b) || GuideLayer.IsFlagOnly(a) && GuideLayer.IsFlagOnly(b);
        }

        /// <summary>A sentence for comparing: capitals, runs of spaces and the closing period don't count.</summary>
        internal static string Exact(string text)
        {
            return System.Text.RegularExpressions.Regex.Replace((text ?? "").ToLowerInvariant(), @"\s+", " ").Trim().TrimEnd('.');
        }

        /// <summary>
        /// True when two rules say different things about the same words or pattern, swap two words both ways, or when
        /// one guideline asks for what the other says to leave out or calls wrong.
        /// </summary>
        public static bool Contradicts(RuleCandidate a, RuleCandidate b)
        {
            if (a == null || b == null || a.IsRow != b.IsRow) return false;
            if (a.IsRow)
            {
                if ((a.Form == "pattern") != (b.Form == "pattern")) return false;
                if (a.Form == "pattern") return a.Avoid == b.Avoid && !SameUse(a.Use, b.Use);
                var bothWays = Entries(a.Avoid).Contains((b.Use ?? "").Trim()) && Entries(b.Avoid).Contains((a.Use ?? "").Trim());
                return !SameUse(a.Use, b.Use) && (bothWays || Entries(a.Avoid).Overlaps(Entries(b.Avoid)));
            }
            // A rule for one place or case is an exception to the general rule, not the opposite of it.
            if (Limited(a.Text) != Limited(b.Text)) return false;
            bool na, nb;
            var sa = Subject(a.Text, out na); var sb = Subject(b.Text, out nb);
            // One's good example is the other's bad one, about the same thing ("Title Case" and "sentence case").
            if ((SameExample(a.Good, b.Bad) || SameExample(b.Good, a.Bad)) && sa.Overlaps(sb)) return true;
            if (na == nb) return false;
            var small = sa.Count <= sb.Count ? sa : sb;
            return small.Count >= 2 && small.IsSubsetOf(sa.Count <= sb.Count ? sb : sa);
        }

        private static bool Limited(string guideline)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(guideline ?? "", @"\b(in(?! full\b)|on|for|when|where|except|unless|only)\b",
                                                               System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        /// <summary>The same sentence, capitals included, since capitals can be what a rule is about.</summary>
        private static bool SameExample(string a, string b)
        {
            a = (a ?? "").Trim();
            return a.Length > 0 && a == (b ?? "").Trim();
        }

        private static HashSet<string> Subject(string guideline, out bool negative)
        {
            var text = (guideline ?? "").ToLowerInvariant().Replace('\u2019', '\'');
            const string No = @"\b(omit|avoid|never|don't|do not|no|without|skip|leave out|leave off)\b";
            negative = System.Text.RegularExpressions.Regex.IsMatch(text, No);
            var set = Words(System.Text.RegularExpressions.Regex.Replace(text, No, " "));
            set.ExceptWith(new[] { "use", "add", "include", "always", "write" });
            return set;
        }

        private static HashSet<string> Words(string text)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text ?? "", @"[A-Za-z0-9']+"))
                if (!Filler.Contains(m.Value)) set.Add(m.Value.ToLowerInvariant());
            return set;
        }

        /// <summary>The owner picked another preferred form: avoid the others, and use an example that breaks the new rule.</summary>
        public void Choose(string form)
        {
            if (Forms.Count == 0 || form == null) return;
            Prefer = form;
            var chosen = Forms.FirstOrDefault(f => f.Text == form);
            var avoid = new List<string>();
            var use = new List<string>();
            foreach (var o in Forms.Where(f => f.Text != form))
            {
                avoid.Add(o.Text); use.Add(form);
                if (o.Plural != null) { avoid.Add(o.Plural); use.Add(chosen != null && chosen.Plural != null ? chosen.Plural : form); }
            }
            var others = Forms.Where(f => f.Text != form).Select(f => f.Text).ToList();
            Avoid = string.Join(", ", avoid.ToArray());
            Use = string.Join(", ", use.ToArray());
            var ex = Examples.FirstOrDefault(e => e.Form != form && others.Contains(e.Form));
            Example = ex == null ? "" : ex.Text;
        }
    }

    public static class GuideBuilder
    {
        /// <summary>Candidates from the docstyle server's mine_style result.</summary>
        public static List<RuleCandidate> ParseMined(JObject result)
        {
            var list = new List<RuleCandidate>();
            foreach (var c in result["candidates"] ?? new JArray())
            {
                var rc = new RuleCandidate
                {
                    Id = (string)c["id"], Kind = (string)c["kind"], Title = (string)c["title"], Prefer = (string)c["prefer"], Impact = (int?)c["impact"] ?? 0
                };
                foreach (var f in c["forms"] ?? new JArray()) rc.Forms.Add(new TermForm { Text = (string)f["text"], Count = (int?)f["count"] ?? 0, Plural = (string)f["plural"] });
                foreach (var e in c["examples"] ?? new JArray()) rc.Examples.Add(new CandidateExample { Text = (string)e["text"], File = (string)e["file"], Form = (string)e["form"] });
                var row = c["row"] as JObject;
                if (row != null) { rc.Avoid = (string)row["avoid"]; rc.Use = (string)row["use"]; rc.Severity = (string)row["severity"] ?? "warning"; rc.Why = (string)row["why"]; rc.Example = (string)row["example"]; }
                var bullet = c["bullet"] as JObject;
                if (bullet != null) { rc.Text = (string)bullet["text"]; rc.Bad = (string)bullet["bad"]; rc.Good = (string)bullet["good"]; }
                list.Add(rc);
            }
            return list;
        }

        /// <summary>
        /// Notes split into paragraph-sized pieces, each read on its own: paragraphs (blank lines), small ones merged, and a
        /// new piece at a heading once the current one has some text. Text with one line per paragraph and no blank lines
        /// (a Word document, see <see cref="NoteText.FromDocx"/>) is split by line the same way: before, a .docx guide came
        /// out as 3 pieces of up to 4,900 characters where its .txt copy gave 18, and lost rules.
        /// </summary>
        public static List<string> Chunks(string notes, int min = 400, int max = 3000)
        {
            var units = new List<string>();
            foreach (var para in System.Text.RegularExpressions.Regex.Split((notes ?? "").Replace("\r\n", "\n"), @"\n\s*\n"))
            {
                var p = para.Trim();
                if (p.Length == 0) continue;
                // A long paragraph of many lines is many paragraphs written one per line.
                if (p.Length > min && p.IndexOf('\n') >= 0) units.AddRange(p.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
                else units.Add(p);
            }
            var chunks = new List<string>();
            var cur = new StringBuilder();
            for (var i = 0; i < units.Count; i++)
            {
                var p = units[i];
                var heading = i + 1 < units.Count && IsHeading(p);
                if (cur.Length > 0 && (cur.Length >= min || cur.Length + p.Length > max || (heading && cur.Length >= min / 2))) { chunks.Add(cur.ToString()); cur.Clear(); }
                if (cur.Length > 0) cur.Append("\n\n");
                cur.Append(p.Length > max ? p.Substring(0, max) : p);
                for (var at = max; at < p.Length; at += max) { chunks.Add(cur.ToString()); cur.Clear(); cur.Append(p.Substring(at, Math.Min(max, p.Length - at))); }
            }
            if (cur.Length > 0) chunks.Add(cur.ToString());
            return chunks;
        }

        /// <summary>A line that reads like a heading: short, no sentence punctuation at the end, not a list item.</summary>
        private static bool IsHeading(string line)
        {
            return line.Length > 0 && line.Length <= 60 && line.IndexOf('\n') < 0 && ".:;,!?".IndexOf(line[line.Length - 1]) < 0 &&
                   !System.Text.RegularExpressions.Regex.IsMatch(line, @"^(?:[-*•]|\d+[.)])\s") && char.IsUpper(line[0]);
        }

        /// <summary>Candidates from the extract contract's rules (or a bare JSON array of them, from older answers).</summary>
        public static List<RuleCandidate> ParseExtracted(string modelText)
        {
            var s = (modelText ?? "").Trim();
            if (s.StartsWith("{")) return FromExtracted((JArray)(JObject.Parse(s)["rules"] ?? new JArray()));
            int start = s.IndexOf('['), end = s.LastIndexOf(']');
            if (start < 0 || end <= start) throw new FormatException("Model did not return a JSON array.");
            return FromExtracted(JArray.Parse(s.Substring(start, end - start + 1)));
        }

        public static List<RuleCandidate> FromExtracted(JArray rules)
        {
            var list = new List<RuleCandidate>();
            var n = 0;
            foreach (var c in rules)
            {
                var avoid = ((string)c["kind"] == "prose" ? "" : ((string)c["avoid"] ?? "")).Trim();
                var rc = new RuleCandidate
                {
                    Id = "notes:" + (++n), Kind = "notes", Title = (string)c["title"] ?? (string)c["text"] ?? avoid,
                    Avoid = avoid.Length > 0 ? avoid : null, Use = (string)c["use"] ?? "", Why = (string)c["why"], Example = (string)c["example"],
                    Text = Empty((string)c["text"]), Bad = Empty((string)c["bad"]), Good = Empty((string)c["good"]), Quote = (string)c["quote"]
                };
                var sev = Severity.Normalize((string)c["severity"] ?? "warning");
                rc.Severity = sev == "error" || sev == "suggestion" ? sev : "warning";
                if (rc.IsRow)
                {
                    foreach (var prose in SplitContextDependent(rc)) { prose.Id = "notes:" + (++n); list.Add(prose); }
                    if (!rc.IsRow) continue;   // every word was context-dependent: only the prose rules remain
                }
                if (rc.IsRow || !string.IsNullOrEmpty(rc.Text)) list.Add(rc);
            }
            return list;
        }

        /// <summary>
        /// Words that are wrong only in some senses or places ("click here" yes, "here" no; "once" meaning "after"; the noun
        /// "setup" is fine, the verb isn't): as an Avoid row the linter would flag every use. Measured: an import turned
        /// "here", "once", "below"/"above", "setup" and "hit" into blanket rows.
        /// </summary>
        public static readonly HashSet<string> ContextDependent = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "here", "there", "this", "that", "these", "those", "once", "below", "above", "following", "later", "earlier", "former", "latter",
            "since", "while", "as", "setup", "login", "logon", "signup", "backup", "checkout", "hit", "check", "via"
        };

        /// <summary>
        /// Takes the context-dependent single words out of a row (<see cref="ContextDependent"/>) and returns a prose rule for
        /// each: the AI reviewer applies a prose rule with judgment; the linter would flag every use. Phrases ("click here")
        /// stay in the row. The row is left with no Avoid text when every word was context-dependent.
        /// </summary>
        private static List<RuleCandidate> SplitContextDependent(RuleCandidate row)
        {
            var avoid = row.Avoid.Split(',').Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
            var use = (row.Use ?? "").Split(',').Select(u => u.Trim()).ToList();
            var paired = use.Count == avoid.Count;
            var prose = new List<RuleCandidate>();
            var keepAvoid = new List<string>();
            var keepUse = new List<string>();
            for (var i = 0; i < avoid.Count; i++)
            {
                var replacement = paired ? use[i] : (use.Count == 1 ? use[0] : "");
                if (replacement == "(delete)") replacement = "";
                if (!ContextDependent.Contains(avoid[i])) { keepAvoid.Add(avoid[i]); if (paired) keepUse.Add(use[i]); continue; }
                var w = avoid[i];
                prose.Add(new RuleCandidate
                {
                    Kind = "notes", Title = row.Title, Severity = row.Severity, Why = row.Why, Quote = row.Quote,
                    Text = replacement.Length > 0
                        ? "Where \"" + w + "\" means \"" + replacement + "\", write \"" + replacement + "\"; in its other senses \"" + w + "\" is fine."
                        : "Don't use \"" + w + "\" where it is vague (for example as link text, or to point at a place the reader can't see); where its meaning is clear it is fine.",
                    Bad = Empty(row.Example),
                    Good = replacement.Length > 0 && !string.IsNullOrEmpty(row.Example)
                        ? System.Text.RegularExpressions.Regex.Replace(row.Example, @"\b" + System.Text.RegularExpressions.Regex.Escape(w) + @"\b",
                                                                        m => char.IsUpper(m.Value[0]) ? char.ToUpper(replacement[0]) + replacement.Substring(1) : replacement,
                                                                        System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                        : null
                });
            }
            if (prose.Count == 0) return prose;
            row.Avoid = keepAvoid.Count > 0 ? string.Join(", ", keepAvoid.ToArray()) : null;
            if (paired) row.Use = string.Join(", ", keepUse.ToArray());
            return prose;
        }

        private static string Empty(string s) { return string.IsNullOrEmpty(s) ? null : s; }

        /// <summary>The topic Build style guide adds rules to.</summary>
        public const string ContentTopic = "From-our-content.htm";

        /// <summary>
        /// Adds accepted candidates to the guide rule changes go to (the team's, or the writer's own, created on first use;
        /// never the read-only guide in the plugin folder): <see cref="ContentTopic"/> in its StyleGuide folder.
        /// Returns the topic written; <paramref name="added"/> is how many rules were added.
        /// </summary>
        public static string AddToGuide(FlareAI.Core.Actions.Team team, IList<RuleCandidate> accepted, out int added)
        {
            if (team == null) throw new ArgumentNullException("team");
            GuideOverrides.RefuseUnreachable(team);
            var root = team.WritableGuide();
            var folder = Directory.GetFiles(root, "*.flprj").Length > 0 ? Path.Combine(root, @"Content\Resources\StyleGuide") : root;
            var topic = Path.Combine(folder, ContentTopic);
            added = Write(topic, accepted, "From our content");
            return topic;
        }

        /// <summary>A table cell or example line whose runs of spaces are kept when the guide is read back.</summary>
        private static XmlElement Kept(XmlElement e)
        {
            if (e.InnerText.Contains("  ")) e.SetAttribute("space", "http://www.w3.org/XML/1998/namespace", "preserve");
            return e;
        }

        /// <summary>
        /// Writes accepted candidates into the guide: rows go into the Avoid/Use table and bullets into the list of the
        /// topic <paramref name="topicPath"/> (created with both when missing). Returns how many were added.
        /// </summary>
        public static int Write(string topicPath, IList<RuleCandidate> accepted, string title)
        {
            GuideCopy.RefuseWrite(topicPath);
            // A pattern can also arrive in a request from a shared folder, so it is checked again before anything is written.
            foreach (var c in accepted.Where(c => c.Form == "pattern"))
            {
                var wrong = RulesFile.PatternProblem(c.Avoid);
                if (wrong != null) throw new InvalidOperationException(wrong);
            }
            var doc = new XmlDocument { PreserveWhitespace = false };
            if (File.Exists(topicPath)) FlareAI.Core.Editing.SafeXml.Load(doc, topicPath);
            else FlareAI.Core.Editing.SafeXml.LoadXml(doc, "<?xml version=\"1.0\" encoding=\"utf-8\"?><html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><head><title>" +
                             Esc(title) + "</title></head><body><h1>" + Esc(title) + "</h1></body></html>");
            var body = (XmlElement)doc.SelectSingleNode("//*[local-name()='body']");
            var ns = body.NamespaceURI;
            XmlElement table = null, patterns = null, list = null;
            foreach (XmlElement t in body.SelectNodes(".//*[local-name()='table']"))
            {
                var head = t.SelectSingleNode(".//*[local-name()='tr']");
                var heads = head == null ? "" : Regex.Replace(head.InnerText, @"\s", "");
                if (table == null && heads.StartsWith("AvoidUse", StringComparison.OrdinalIgnoreCase)) table = t;
                if (patterns == null && heads.StartsWith("PatternUse", StringComparison.OrdinalIgnoreCase)) patterns = t;
            }
            foreach (XmlElement u in body.SelectNodes("./*[local-name()='ul']")) list = u;

            // The correct spellings of terms, from this import and from earlier ones. No imported row may flag them.
            var terms = accepted.Where(c => c.Form == "term").Select(c => (c.Use ?? "").Trim()).ToList();
            if (table != null)
                terms.AddRange(table.SelectNodes(".//*[local-name()='tr']/*[local-name()='td'][2]").Cast<XmlNode>().Select(td => td.InnerText.Trim()));
            terms = terms.Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();

            var added = 0;
            foreach (var c in accepted)
            {
                if (c.IsRow)
                {
                    // (is it a pattern row, what it looks for)
                    var rows = new List<KeyValuePair<bool, string>>();
                    if (c.Form == "pattern") rows.Add(new KeyValuePair<bool, string>(true, RulesFile.KeepSpaces(c.Avoid)));
                    else
                    {
                        var plain = c.Avoid;
                        if (c.Form != null)
                        {
                            // A wrong form inside a right one ("Ledger" in "Northwind Ledger", its own or another row's)
                            // becomes a pattern that passes over the right one.
                            var words = (c.Avoid ?? "").Split(',').Select(w => w.Trim()).Where(w => w.Length > 0).ToList();
                            var inside = words.Select(w => new { w, p = OutsideOf(w, new[] { c.Use }.Concat(terms)) }).Where(x => x.p != null).ToList();
                            rows.AddRange(inside.Select(x => new KeyValuePair<bool, string>(true, x.p)));
                            plain = string.Join(", ", words.Except(inside.Select(x => x.w)).ToArray());
                        }
                        if (!string.IsNullOrEmpty(plain))
                            rows.AddRange((c.Form == "term" ? TermRows(plain, c.Use) : new List<string> { plain }).Select(a => new KeyValuePair<bool, string>(false, a)));
                        var capitals = c.Form == "term" ? OtherCapitals(c.Use) : null;
                        if (capitals != null) rows.Add(new KeyValuePair<bool, string>(true, capitals));
                    }
                    foreach (var entry in rows)
                    {
                        var pattern = entry.Key;
                        var avoid = entry.Value;
                        var target = pattern ? patterns : table;
                        if (target == null)
                        {
                            body.AppendChild(El(doc, ns, "h2", pattern ? "Patterns" : "Terms"));
                            target = El(doc, ns, "table", null);
                            var tr = El(doc, ns, "tr", null);
                            foreach (var h in new[] { pattern ? "Pattern" : "Avoid", "Use", "Severity", "Why", "Example" }) tr.AppendChild(El(doc, ns, "th", h));
                            target.AppendChild(tr);
                            body.AppendChild(target);
                            if (pattern) patterns = target; else table = target;
                        }
                        var row = El(doc, ns, "tr", null);
                        // One example for several rows: a row it doesn't break gets its own first word.
                        var breaks = !pattern ? avoid.Split(',').Any(w => (c.Example ?? "").IndexOf(w.Trim(), StringComparison.Ordinal) >= 0)
                            : c.Form == "pattern" || System.Text.RegularExpressions.Regex.IsMatch(c.Example ?? "", avoid);
                        // The row for a name's other capitals is shown by the name in small letters.
                        if (pattern && c.Form == "term" && avoid == OtherCapitals(c.Use)) { breaks = false; }
                        var example = c.Form != "pattern" && c.Form != null && !string.IsNullOrEmpty(c.Example) && !breaks ? avoid.Split(',')[0].Trim() : c.Example;
                        if (pattern && c.Form != "pattern" && !breaks) example = "";
                        if (pattern && c.Form == "term" && avoid == OtherCapitals(c.Use)) example = (c.Use ?? "").ToLowerInvariant();
                        foreach (var cell in new[] { avoid, c.Use, c.Severity, c.Why, example }) row.AppendChild(Kept(El(doc, ns, "td", cell ?? "")));
                        target.AppendChild(row);
                    }
                }
                else
                {
                    if (list == null)
                    {
                        body.AppendChild(El(doc, ns, "h2", "Conventions"));
                        list = El(doc, ns, "ul", null);
                        body.AppendChild(list);
                    }
                    var li = El(doc, ns, "li", c.Text);
                    if (!string.IsNullOrEmpty(c.Bad) || !string.IsNullOrEmpty(c.Good))
                    {
                        var sub = El(doc, ns, "ul", null);
                        if (!string.IsNullOrEmpty(c.Bad)) sub.AppendChild(Kept(El(doc, ns, "li", "Bad: " + c.Bad)));
                        if (!string.IsNullOrEmpty(c.Good)) sub.AppendChild(Kept(El(doc, ns, "li", "Good: " + c.Good)));
                        li.AppendChild(sub);
                    }
                    list.AppendChild(li);
                }
                added++;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(topicPath));
            var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
            using (var w = XmlWriter.Create(topicPath, settings)) doc.Save(w);
            return added;
        }

        /// <summary>
        /// The pattern that finds <paramref name="word"/> except where the text already reads as one of
        /// <paramref name="rights"/>, or null when the word isn't a whole part of a longer one of them.
        /// </summary>
        private static string OutsideOf(string word, IEnumerable<string> rights)
        {
            var anyCase = !word.Any(char.IsUpper);
            var guards = new List<string>();
            foreach (var right in rights)
            {
                var use = (right ?? "").Trim();
                if (GuideLayer.IsDelete(use) || GuideLayer.IsFlagOnly(use) || use.Length <= word.Length) continue;
                var at = System.Text.RegularExpressions.Regex.Match(use, (anyCase ? "(?i)" : "") + Whole(word));
                if (!at.Success) continue;
                var before = use.Substring(0, at.Index);
                var head = before.Length == 0 ? "" : Words(before, anyCase, true);
                var guard = "(?!" + (head.Length == 0 ? "" : "(?<=" + head + ")") + Words(use.Substring(at.Index), anyCase, false) + @"(?!\w))";
                if (!guards.Contains(guard)) guards.Add(guard);
            }
            if (guards.Count == 0) return null;
            var pattern = (anyCase ? "(?i)" : "") + string.Join("", guards.ToArray()) + Whole(word);
            // A guide with very many terms inside one another keeps the row's own word.
            return pattern.Length > RulesFile.MaxPatternChars ? null : pattern;
        }

        /// <summary>
        /// The pattern that finds a name written with any other capitals, or null. A name has a capital after its first
        /// letter and a small letter, so an acronym such as "REST" is left alone: in other capitals it's another word.
        /// </summary>
        private static string OtherCapitals(string name)
        {
            name = (name ?? "").Trim();
            if (!name.Skip(1).Any(char.IsUpper) || !name.Any(char.IsLower)) return null;
            var pattern = @"(?<!\w)(?!" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?!\w))(?i:" + System.Text.RegularExpressions.Regex.Escape(name) + @")(?!\w)";
            return pattern.Length > RulesFile.MaxPatternChars ? null : pattern;
        }

        private static string Whole(string word)
        {
            return (char.IsLetterOrDigit(word[0]) ? @"(?<!\w)" : "") + System.Text.RegularExpressions.Regex.Escape(word) +
                   (char.IsLetterOrDigit(word[word.Length - 1]) ? @"(?!\w)" : "");
        }

        /// <summary>The words of a use as a pattern. Its first letter may be a capital where a sentence starts.</summary>
        private static string Words(string text, bool anyCase, bool first)
        {
            var p = string.Join(@"\s+", text.Split(' ').Select(System.Text.RegularExpressions.Regex.Escape).ToArray());
            if (first && !anyCase && char.IsLower(text[0])) p = "[" + char.ToUpperInvariant(text[0]) + text[0] + "]" + p.Substring(1);
            return p;
        }

        /// <summary>
        /// A row matches in any capitals unless one of its words has a capital. So the spellings that differ only in
        /// capitals get a row of their own, and the others keep matching at the start of a sentence.
        /// </summary>
        private static List<string> TermRows(string avoid, string use)
        {
            var words = (avoid ?? "").Split(',').Select(w => w.Trim()).Where(w => w.Length > 0).ToList();
            var capitals = words.Where(w => string.Equals(w, use, StringComparison.OrdinalIgnoreCase)).ToList();
            var others = words.Except(capitals).ToList();
            // With no capital the row would match the term itself and never fire.
            if (capitals.Count > 0 && !capitals.Any(w => w.Any(char.IsUpper))) capitals.Add(char.ToUpperInvariant(capitals[0][0]) + capitals[0].Substring(1));
            return new[] { others, capitals }.Where(g => g.Count > 0).Select(g => string.Join(", ", g.ToArray())).ToList();
        }

        private static XmlElement El(XmlDocument doc, string ns, string name, string text)
        {
            var e = doc.CreateElement(name, ns);
            if (text != null) e.InnerText = text;
            return e;
        }

        private static string Esc(string s) { return System.Security.SecurityElement.Escape(s ?? ""); }
    }
}
