using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using FlareAI.Core.Llm;
using Newtonsoft.Json;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// Saved AI reviews: the model's findings for a unit (unanchored; callers anchor copies against the live DOM), under
    /// <see cref="ReviewUnit.Identity"/>, the hash of the unit's own request (<see cref="RequestKey"/>). An unchanged unit is
    /// not sent twice, whatever its file name, and a changed guide, model or prompt is a different identity.
    /// <para>
    /// After the author applies the review's own fixes (or the linter's), the identity changes. <see cref="Get"/> then
    /// re-anchors instead of re-reviewing: when the rest of the request is the same (<see cref="ReviewUnit.Context"/>) and
    /// every changed piece of text is one of those fixes, the findings not applied are still the review's answer. The same
    /// goes for the title and section heading the prompt names when they are outside the unit.
    /// </para>
    /// <para>
    /// With a folder, each review is one file, <c>identity.shape.json</c>, written whole and then renamed into place. So two
    /// Flare windows can't overwrite each other's reviews, saving one never rewrites the others, and the file's write time is
    /// when it was last used. The folder is the writer's own (<see cref="Paths.Reviews"/>): never point this at a shared one,
    /// where anyone could plant findings and their replacements.
    /// </para>
    /// </summary>
    public sealed class ReviewCache
    {
        /// <summary>
        /// Reviews kept, least recently used dropped first. Fix Grammar's answers, about two to a paragraph, are kept apart
        /// from them, three times as many, so that neither pushes the other out. Each file is about 1 KB of text and takes
        /// one 4 KB block on disk, so both together are a budget of 32 MB.
        /// </summary>
        public const int DefaultCapacity = 2000;

        private const int AnswersPerReview = 3;

        /// <summary>The format of a saved review. A file of any other version is deleted when read.</summary>
        private const int Version = 2;

        private readonly int _capacity;
        private readonly string _folder;
        private readonly Dictionary<string, KeyValuePair<string, long>> _memory = new Dictionary<string, KeyValuePair<string, long>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Flight> _flights = new Dictionary<string, Flight>(StringComparer.Ordinal);
        private readonly object _gate = new object();
        private long _lastUsed;
        private int _writes;

        /// <summary>A review being made: others that ask for the same unit wait for it.</summary>
        private sealed class Flight
        {
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim();
            public List<StyleFinding> Result;
        }

        /// <summary>
        /// A unit's text as the author reads it, cut at markup: adjacent runs are one segment, because an applied fix is a
        /// tracked change that splits a run into several ("We " + "use" + " the app") while the text reads the same.
        /// </summary>
        private sealed class Layout
        {
            /// <summary>The markup between segments; fixes change text, never this.</summary>
            public string Skeleton;
            public List<string> Texts = new List<string>();
            public List<List<string>> Runs = new List<List<string>>();

            public static Layout Of(RunMap map)
            {
                var l = new Layout();
                var sk = new StringBuilder();
                var at = 0;
                foreach (Match m in Regex.Matches(map.Marked ?? "", @"⟦(r\d+)⟧(.*?)⟦/\1⟧", RegexOptions.Singleline))
                {
                    var gap = map.Marked.Substring(at, m.Index - at);
                    at = m.Index + m.Length;
                    var id = m.Groups[1].Value;
                    string text;
                    if (!map.Texts.TryGetValue(id, out text)) text = m.Groups[2].Value;
                    if (gap.Length > 0 || l.Texts.Count == 0)
                    {
                        sk.Append(gap).Append("⟦t⟧");
                        l.Texts.Add("");
                        l.Runs.Add(new List<string>());
                    }
                    var i = l.Texts.Count - 1;
                    l.Texts[i] += text;
                    l.Runs[i].Add(id);
                }
                sk.Append((map.Marked ?? "").Substring(at));
                l.Skeleton = sk.ToString();
                return l;
            }
        }

        /// <summary>A replacement on offer when the unit was reviewed: where its words were, in which segment.</summary>
        private sealed class Fix
        {
            public int Segment, At;
            /// <summary>The AI finding it comes from (its place in the saved findings); null for a lint fix.</summary>
            public int? Finding;
            /// <summary>Saved for lint fixes only: an AI fix's words are in its finding.</summary>
            public string Excerpt, Replacement;
        }

        /// <summary>A segment as saved: a hash of its text, not the text.</summary>
        private sealed class Segment
        {
            public string Hash;
            public List<string> Runs;
        }

        /// <summary>A title or heading as saved: a hash of its text, and the fixes offered on it then.</summary>
        private sealed class SavedHeading
        {
            public string Hash;
            public List<Fix> Fixes;
        }

        private sealed class Entry
        {
            public int V;
            public List<StyleFinding> Findings;
            public List<Segment> Segments;
            public List<Fix> Fixes;
            public List<SavedHeading> Above, Headings;
        }

        /// <param name="folder">Where to save (the host uses <see cref="Paths.Reviews"/>); null keeps reviews in memory only.</param>
        public ReviewCache(int capacity = DefaultCapacity, string folder = null)
        {
            _capacity = capacity;
            _folder = folder;
            if (folder == null) return;
            // The single file of earlier versions: its keys say nothing about the guide or model, so none of it can be used.
            try { File.Delete(Paths.In("reviews.json")); }
            catch (Exception ex) { Diagnostics.Log("saved reviews: old file", ex); }
            // Saves cut short. A newer one may be another window's, still being written.
            try
            {
                if (Directory.Exists(folder))
                    foreach (var half in new DirectoryInfo(folder).GetFiles("*.tmp"))
                        if (half.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)) half.Delete();
            }
            catch (Exception ex) { Diagnostics.Log("saved reviews " + Diagnostics.Path(folder), ex); }
        }

        /// <summary>The message after Clear Saved AI Reviews.</summary>
        public static string ClearedNote(bool all)
        {
            return all ? "Saved AI reviews are cleared." : "Some saved AI reviews couldn't be deleted. Try again in a moment.";
        }

        /// <summary>How much of a lint came from saved AI reviews, for the pane's status line ("" when none did).</summary>
        public static string SavedNote(int saved, int units)
        {
            if (saved == 0) return "";
            if (units == 1) return "  Used a saved AI review.";
            return "  Used saved AI reviews for " + (saved >= units ? "all " + units : saved + " of " + units) + " sections.";
        }

        /// <summary>The pane's status after Stop AI Review.</summary>
        /// <param name="done">Sections this lint reviewed or answered from a saved review.</param>
        /// <param name="earlier">Sections Review Again with AI didn't reach that show their saved review.</param>
        public static string StoppedNote(int done, int units, int earlier)
        {
            var head = "Stopped after " + done + " of " + Plural.Of(units, "section") + ".";
            if (earlier == 0) return head + " Lint Again reviews the rest.";
            if (done + earlier >= units) return head + " The others show their earlier AI issues.";
            return head + " Some of the others show their earlier AI issues. Lint Again reviews the rest.";
        }

        /// <summary>The note the review pane shows when AI is off and earlier AI reviews of the text were hidden.</summary>
        public const string AiOffNote = "AI is off. Earlier AI issues are hidden.";

        /// <summary>
        /// Copies of the unit's saved findings: a review of this request, or an earlier review of this unit re-anchored when
        /// the only changes since are fixes it (or the linter) proposed. Null = review it.
        /// </summary>
        public List<StyleFinding> Get(ReviewUnit unit)
        {
            if (unit == null || unit.Identity == null) return null;
            lock (_gate)
            {
                foreach (var name in Names(unit.Identity + ".*"))
                {
                    var exact = Read(name);
                    if (exact == null) continue;
                    Touch(name);
                    return exact.Findings.ConvertAll(Copy);
                }
                if (unit.Runs == null) return null;
                var now = Layout.Of(unit.Runs);
                foreach (var name in Names("*." + Shape(unit, now)))
                {
                    var entry = Read(name);
                    var remaining = entry == null ? null : Explain(entry, now, unit);
                    if (remaining == null) continue;
                    Diagnostics.Log("Review: re-anchored " + remaining.Count + " finding(s) after applied fixes");
                    Put(unit, remaining);
                    return remaining.ConvertAll(Copy);
                }
                return null;
            }
        }

        /// <summary>
        /// The saved review, or the one <paramref name="review"/> makes now (then saved). When the same request is already being
        /// reviewed, waits for that one instead of asking again; if it fails, this caller asks itself.
        /// </summary>
        /// <param name="fresh">The writer asked the AI to look again: a saved review is not used (a failed call keeps it).</param>
        /// <param name="reused">True when no call was made for this caller.</param>
        public List<StyleFinding> GetOrReview(ReviewUnit unit, bool fresh, Func<List<StyleFinding>> review, out bool reused)
        {
            var asked = unit.Identity;   // the review can change it, when a gateway answers with another model
            while (true)
            {
                Flight flight;
                var mine = false;
                lock (_gate)
                {
                    var saved = fresh ? null : Get(unit);
                    if (saved != null) { reused = true; return saved; }
                    if (!_flights.TryGetValue(asked, out flight)) { _flights[asked] = flight = new Flight(); mine = true; }
                }
                if (mine)
                {
                    try
                    {
                        var raw = review();
                        Put(unit, raw);
                        flight.Result = raw.ConvertAll(Copy);   // before the caller anchors (and changes) its findings
                        reused = false;
                        return raw;
                    }
                    finally
                    {
                        lock (_gate) _flights.Remove(asked);
                        flight.Done.Set();
                    }
                }
                flight.Done.Wait();
                if (flight.Result != null) { reused = true; return flight.Result.ConvertAll(Copy); }
            }
        }

        /// <summary>Saves the unit's review, with what a later re-anchoring needs.</summary>
        public void Put(ReviewUnit unit, List<StyleFinding> raw)
        {
            var entry = new Entry { V = Version, Findings = raw.ConvertAll(Copy), Segments = new List<Segment>(), Fixes = new List<Fix>(),
                                    Above = new List<SavedHeading>(), Headings = new List<SavedHeading>() };
            foreach (var h in unit.Above ?? new List<UnitHeading>())
                entry.Above.Add(new SavedHeading { Hash = RequestKey.Hash(h.Text), Fixes = LintFixes(new[] { h.Text }, h.Lint) });
            foreach (var h in unit.Headings ?? new List<UnitHeading>())
            {
                var fixes = LintFixes(new[] { h.Text }, h.Lint);
                foreach (var f in entry.Findings)
                {
                    if (f.Replacement == null || string.IsNullOrEmpty(f.Excerpt) || !h.Runs.Contains(f.RunId)) continue;
                    var at = h.Text.IndexOf(f.Excerpt, StringComparison.Ordinal);
                    if (at >= 0) fixes.Add(new Fix { At = at, Excerpt = f.Excerpt, Replacement = f.Replacement });
                }
                entry.Headings.Add(new SavedHeading { Hash = RequestKey.Hash(h.Text), Fixes = fixes });
            }
            var shape = "0";
            if (unit.Runs != null)
            {
                var layout = Layout.Of(unit.Runs);
                shape = Shape(unit, layout);
                for (var i = 0; i < layout.Texts.Count; i++) entry.Segments.Add(new Segment { Hash = RequestKey.Hash(layout.Texts[i]), Runs = layout.Runs[i] });
                for (var k = 0; k < entry.Findings.Count; k++)
                {
                    var f = entry.Findings[k];
                    var seg = layout.Runs.FindIndex(r => r.Contains(f.RunId));
                    if (seg < 0 || f.Replacement == null || string.IsNullOrEmpty(f.Excerpt)) continue;
                    var at = layout.Texts[seg].IndexOf(f.Excerpt, StringComparison.Ordinal);
                    if (at >= 0) entry.Fixes.Add(new Fix { Segment = seg, At = at, Finding = k });
                }
                entry.Fixes.AddRange(LintFixes(layout.Texts, unit.Lint));
            }
            var json = JsonConvert.SerializeObject(entry, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
            lock (_gate)
            {
                var name = unit.Identity + "." + shape;
                foreach (var other in Names(unit.Identity + ".*")) if (other != name) Delete(other);
                Write(name, json);
                Trim();
            }
        }

        /// <summary>
        /// Where lint fixes may land in these texts. A lint finding doesn't say which occurrence it means, so each one is a
        /// place its fix may land.
        /// </summary>
        private static List<Fix> LintFixes(IList<string> texts, List<StyleFinding> lint)
        {
            var fixes = new List<Fix>();
            var offered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in lint ?? new List<StyleFinding>())
            {
                if (f.Replacement == null || string.IsNullOrEmpty(f.Excerpt)) continue;
                for (var seg = 0; seg < texts.Count; seg++)
                    for (var at = texts[seg].IndexOf(f.Excerpt, StringComparison.Ordinal); at >= 0; at = texts[seg].IndexOf(f.Excerpt, at + 1, StringComparison.Ordinal))
                        if (offered.Add(seg + "\n" + at + "\n" + f.Excerpt + "\n" + f.Replacement))
                            fixes.Add(new Fix { Segment = seg, At = at, Excerpt = f.Excerpt, Replacement = f.Replacement });
            }
            return fixes;
        }

        /// <summary>The answer saved for a request's identity (<see cref="RequestKey"/>), or null.</summary>
        public string GetAnswer(string identity)
        {
            var name = identity + ".answer";
            lock (_gate)
            {
                if (_folder == null ? !_memory.ContainsKey(name) : !File.Exists(FileOf(name))) return null;
                try
                {
                    var answer = _folder == null ? _memory[name].Key : File.ReadAllText(FileOf(name), Encoding.UTF8);
                    Touch(name);
                    return answer;
                }
                catch (IOException ex) { Diagnostics.Log("saved answer " + name, ex); return null; }
                catch (UnauthorizedAccessException ex) { Diagnostics.Log("saved answer " + name, ex); return null; }
            }
        }

        public void PutAnswer(string identity, string json)
        {
            lock (_gate)
            {
                Write(identity + ".answer", json);
                Trim();
            }
        }

        /// <summary>Deletes every saved review (Settings). False when any could not be deleted.</summary>
        public bool Clear()
        {
            lock (_gate)
            {
                if (_folder == null) { _memory.Clear(); return true; }
                try
                {
                    if (!Directory.Exists(_folder)) return true;
                    var all = true;
                    foreach (var file in Directory.GetFiles(_folder))   // the reviews, and saves cut short
                        try { File.Delete(file); }
                        catch (Exception ex) { Diagnostics.Log("saved reviews " + Diagnostics.Path(file), ex); all = false; }
                    return all;
                }
                catch (Exception ex) { Diagnostics.Log("saved reviews " + Diagnostics.Path(_folder), ex); return false; }
            }
        }

        private static string Shape(ReviewUnit unit, Layout layout)
        {
            return RequestKey.Hash(unit.Context + "\n" + layout.Skeleton);
        }

        /// <summary>
        /// The findings still open when every changed segment is its old text with some of the offered fixes applied, each
        /// moved to the run that now holds its text; null when nothing changed, or a change isn't explained that way (the
        /// author wrote something else: review it again).
        /// </summary>
        private List<StyleFinding> Explain(Entry was, Layout now, ReviewUnit unit)
        {
            var map = unit.Runs;
            var above = unit.Above ?? new List<UnitHeading>();
            if (was.Segments.Count != now.Texts.Count || was.Above.Count != above.Count) return null;
            var applied = new HashSet<int>();
            var changed = false;
            for (var i = 0; i < above.Count; i++)
            {
                var old = was.Above[i];
                if (old.Hash == RequestKey.Hash(above[i].Text)) continue;
                changed = true;
                if (Matching(old.Hash, above[i].Text, old.Fixes.Concat(HeldFixes(above[i].Holder, old.Hash)).Take(10).ToList()) == null) return null;
            }
            for (var i = 0; i < now.Texts.Count; i++)
            {
                if (was.Segments[i].Hash == RequestKey.Hash(now.Texts[i])) continue;
                changed = true;
                var seg = i;
                var offered = was.Fixes.Where(x => x.Segment == seg)
                                 .Select(x => x.Finding == null ? x : new Fix { Segment = seg, At = x.At, Finding = x.Finding, Excerpt = was.Findings[x.Finding.Value].Excerpt, Replacement = was.Findings[x.Finding.Value].Replacement })
                                 .Take(10).ToList();
                var subset = Matching(was.Segments[i].Hash, now.Texts[i], offered);
                if (subset == null) return null;
                foreach (var x in subset) if (x.Finding != null) applied.Add(x.Finding.Value);
            }
            if (!changed) return null;   // the same text under a different request (a lint rule): a new review
            var kept = new List<StyleFinding>();
            for (var k = 0; k < was.Findings.Count; k++)
            {
                var f = was.Findings[k];
                var seg = was.Segments.FindIndex(s => s.Runs.Contains(f.RunId));
                if (applied.Contains(k) || seg < 0) continue;
                // The run that now holds the excerpt (a fix nearby may have split the old run).
                var run = now.Runs[seg].FirstOrDefault(id => map.Texts[id].IndexOf(f.Excerpt ?? "", StringComparison.Ordinal) >= 0);
                if (run == null) continue;
                var c = Copy(f);
                c.RunId = run;
                kept.Add(c);
            }
            return kept;
        }

        /// <summary>
        /// The fixes offered on a heading by the reviews of the unit that holds it. That unit's review from before the heading
        /// changed is still saved under its shape, whether or not it has been carried over since.
        /// </summary>
        private List<Fix> HeldFixes(ReviewUnit holder, string headingHash)
        {
            var fixes = new List<Fix>();
            if (holder == null || holder.Runs == null) return fixes;
            foreach (var name in Names("*." + Shape(holder, Layout.Of(holder.Runs))))
            {
                var entry = Read(name);
                if (entry == null) continue;
                foreach (var h in entry.Headings)
                    if (h.Hash == headingHash) fixes.AddRange(h.Fixes);
            }
            return fixes;
        }

        /// <summary>
        /// The fixes which, taken back out of <paramref name="now"/>, give the text hashed as <paramref name="oldHash"/>; null
        /// when none do.
        /// </summary>
        private static List<Fix> Matching(string oldHash, string now, List<Fix> offered)
        {
            for (var mask = 1; mask < (1 << offered.Count); mask++)
            {
                var pick = new List<Fix>();
                for (var b = 0; b < offered.Count; b++) if ((mask & (1 << b)) != 0) pick.Add(offered[b]);
                pick = pick.OrderBy(x => x.At).ToList();
                var old = new StringBuilder();
                int read = 0, end = 0;
                var ok = true;
                foreach (var x in pick)
                {
                    var at = read + (x.At - end);   // where its replacement starts in the new text
                    if (x.At < end || at + x.Replacement.Length > now.Length || string.CompareOrdinal(now, at, x.Replacement, 0, x.Replacement.Length) != 0) { ok = false; break; }
                    old.Append(now, read, at - read).Append(x.Excerpt);
                    read = at + x.Replacement.Length;
                    end = x.At + x.Excerpt.Length;
                }
                if (ok && RequestKey.Hash(old.Append(now.Substring(read)).ToString()) == oldHash) return pick;
            }
            return null;
        }

        // ---- the store: a folder of files, or memory ----------------------------------------------------------------

        /// <summary>Saved names matching <paramref name="pattern"/> ("identity.*", "*.shape" or "*"), last used first.</summary>
        private List<string> Names(string pattern)
        {
            if (_folder == null)
            {
                var match = new Regex("^" + Regex.Escape(pattern).Replace(@"\*", ".*") + "$");
                return _memory.Where(kv => match.IsMatch(kv.Key)).OrderByDescending(kv => kv.Value.Value).Select(kv => kv.Key).ToList();
            }
            try
            {
                if (!Directory.Exists(_folder)) return new List<string>();
                return new DirectoryInfo(_folder).GetFiles(pattern + ".json").OrderByDescending(f => f.LastWriteTimeUtc)
                    .Select(f => Path.GetFileNameWithoutExtension(f.Name)).ToList();
            }
            catch (Exception ex) { Diagnostics.Log("saved reviews " + Diagnostics.Path(_folder), ex); return new List<string>(); }
        }

        private string FileOf(string name) { return Path.Combine(_folder, name + ".json"); }

        /// <summary>
        /// The saved review, or null. A file whose content is not a review of this version is deleted. One that can't be opened
        /// just now (another window is replacing it, a virus scan) is left for next time.
        /// </summary>
        private Entry Read(string name)
        {
            string json;
            try { json = _folder == null ? _memory[name].Key : File.ReadAllText(FileOf(name), Encoding.UTF8); }
            catch (FileNotFoundException) { return null; }   // another window dropped it
            catch (IOException ex) { Diagnostics.Log("saved review " + name, ex); return null; }
            catch (UnauthorizedAccessException ex) { Diagnostics.Log("saved review " + name, ex); return null; }
            try
            {
                var e = JsonConvert.DeserializeObject<Entry>(json);
                if (e != null && e.V == Version && Valid(e)) return e;
                Diagnostics.Log("saved review " + name + ": not a review of this version, deleted");
            }
            catch (Exception ex) { Diagnostics.Log("saved review " + name, ex); }
            Delete(name);
            return null;
        }

        private static bool Valid(Entry e)
        {
            if (e.Findings == null || e.Segments == null || e.Fixes == null) return false;
            if (e.Findings.Any(f => f == null || string.IsNullOrEmpty(f.Excerpt)) || e.Segments.Any(s => s == null || s.Runs == null)) return false;
            if (e.Above == null || e.Headings == null) return false;
            foreach (var h in e.Above.Concat(e.Headings))
                if (h == null || h.Fixes == null || h.Fixes.Any(x => x == null || x.At < 0 || x.Excerpt == null || x.Replacement == null)) return false;
            foreach (var x in e.Fixes)
            {
                if (x == null || x.At < 0) return false;
                if (x.Finding == null) { if (x.Excerpt == null || x.Replacement == null) return false; }
                else if (x.Finding < 0 || x.Finding >= e.Findings.Count || e.Findings[x.Finding.Value].Excerpt == null || e.Findings[x.Finding.Value].Replacement == null) return false;
            }
            return true;
        }

        /// <summary>A time later than any this cache gave before (the clock ticks coarsely).</summary>
        private long Now() { return _lastUsed = Math.Max(DateTime.UtcNow.Ticks, _lastUsed + 1); }

        private void Touch(string name)
        {
            if (_folder == null) { _memory[name] = new KeyValuePair<string, long>(_memory[name].Key, Now()); return; }
            try { File.SetLastWriteTimeUtc(FileOf(name), new DateTime(Now(), DateTimeKind.Utc)); }
            catch (Exception ex) { Diagnostics.Log("saved review " + name, ex); }
        }

        private void Write(string name, string json)
        {
            if (_folder == null) { _memory[name] = new KeyValuePair<string, long>(json, Now()); return; }
            var temp = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Directory.CreateDirectory(_folder);
                File.WriteAllText(temp, json, ProjectRules.NoBom);
                var target = FileOf(name);
                try { File.Move(temp, target); }
                catch (IOException) { File.Replace(temp, target, null); }   // already there
                Touch(name);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("saved reviews " + Diagnostics.Path(_folder), ex);
                try { File.Delete(temp); } catch (Exception) { }
            }
        }

        private void Delete(string name)
        {
            if (_folder == null) { _memory.Remove(name); return; }
            try { File.Delete(FileOf(name)); }
            catch (Exception ex) { Diagnostics.Log("saved review " + name, ex); }
        }

        private void Trim()
        {
            // Listing the folder costs more than a write, so a large cache is trimmed once in many writes.
            if (_writes++ % Math.Max(1, _capacity / 16) != 0) return;
            var all = Names("*");
            Func<string, bool> answer = n => n.EndsWith(".answer", StringComparison.Ordinal);
            foreach (var name in all.Where(n => !answer(n)).Skip(_capacity).Concat(all.Where(answer).Skip(_capacity * AnswersPerReview)).ToList()) Delete(name);
        }

        private static StyleFinding Copy(StyleFinding f)
        {
            return new StyleFinding
            {
                Source = f.Source, Rule = f.Rule, Severity = f.Severity, Excerpt = f.Excerpt, Suggestion = f.Suggestion,
                Replacement = f.Replacement, Layer = f.Layer, Link = f.Link, Variable = f.Variable, DocumentPath = f.DocumentPath, RuleId = f.RuleId, RunId = f.RunId
            };
        }
    }
}
