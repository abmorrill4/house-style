using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Actions
{
    /// <summary>A kind of topic the writer can ask for, with the prompt file that says what it is for.</summary>
    public sealed class TopicType
    {
        public string Name { get; private set; }
        public string Prompt { get; private set; }
        public override string ToString() { return Name; }

        public static readonly TopicType ReleaseNote = new TopicType { Name = "Release Note", Prompt = "topic-release-note.md" };
        public static readonly TopicType Task = new TopicType { Name = "Task", Prompt = "topic-task.md" };
        public static readonly TopicType Guide = new TopicType { Name = "Guide", Prompt = "topic-guide.md" };
        public static readonly TopicType Overview = new TopicType { Name = "Overview", Prompt = "topic-overview.md" };
        public static readonly IList<TopicType> All = new List<TopicType> { ReleaseNote, Task, Guide, Overview };
    }

    public sealed class TopicRequest
    {
        public TopicSource Source { get; set; }
        public TopicType Type { get; set; }
        /// <summary>What else the writer asked for, including changes asked for after a draft.</summary>
        public string Request { get; set; }
        public TopicFile.Template Template { get; set; }
        /// <summary>The project's Content folder, where the topic will go.</summary>
        public string Content { get; set; }
        /// <summary>Told what is happening each time the drafting moves on, on the thread that drafts.</summary>
        public Action<string> Progress { get; set; }
        /// <summary>The draft on screen, when the writer asks for a change to it; null for a first draft.</summary>
        public TopicDraft Current { get; set; }
        /// <summary>The change asked for to <see cref="Current"/>. <see cref="Request"/> holds it too.</summary>
        public string Change { get; set; }
        /// <summary>Canceled when the writer closes the window: the request is aborted.</summary>
        public CancellationToken Cancel { get; set; }
    }

    /// <summary>One line of Things to check.</summary>
    public sealed class CheckItem
    {
        public string Text { get; set; }
        /// <summary>Words to show in the draft when the line is selected; null when there is nowhere to go.</summary>
        public string Find { get; set; }
        /// <summary>Which time those words appear in the draft, from 0.</summary>
        public int Occurrence { get; set; }
        /// <summary>Text to read in full (source paragraphs the draft left out); null otherwise.</summary>
        public IList<string> Details { get; set; }
    }

    /// <summary>A drafted topic: its checked body, what to look at before creating it, and what it cost.</summary>
    public sealed class TopicDraft
    {
        public string Title { get; set; }
        /// <summary>The body blocks, the title heading first, in a document of their own.</summary>
        public List<XmlElement> Blocks { get; set; }
        /// <summary>Why the answer can't be used; the draft can't be created when there is any.</summary>
        public List<string> Errors { get; set; }
        public List<CheckItem> Checks { get; set; }
        public List<StyleFinding> RemainingLint { get; set; }
        public int Gaps { get; set; }
        public double Usd { get; set; }
        public bool Priced { get; set; }
        public long Tokens { get; set; }
        public double Seconds { get; set; }
        public string Model { get; set; }
        public int Calls { get; set; }
        internal TopicFile.Template Template;
        internal string Note;
        /// <summary>The answer the draft was built from, sent back when a change is asked for.</summary>
        internal JObject Answer;
        /// <summary>Parts the model wrote a placeholder inside, as it wrote them. None of them is in the draft.</summary>
        internal readonly List<string> MidGaps = new List<string>();
        /// <summary>The model's title, when it held a placeholder and so the writer has to type one.</summary>
        internal string TitleWithGap;
        /// <summary>The lines of <see cref="Checks"/> about the template's links, for the folder they were last worked out for.</summary>
        internal List<CheckItem> TemplateLines = new List<CheckItem>();
        /// <summary>The source paragraphs the draft says it used.</summary>
        internal readonly HashSet<int> Used = new HashSet<int>();
        public bool Usable { get { return Errors.Count == 0; } }
    }

    /// <summary>What a draft is likely to cost before it is made.</summary>
    public sealed class DraftEstimate
    {
        public bool Priced { get; set; }
        public double Usd { get; set; }
        public long Tokens { get; set; }
        /// <summary>The source holds more text than the model can read, so there is nothing to price.</summary>
        public bool TooLong { get; set; }
    }

    public sealed partial class ActionRunner
    {
        private const string NewTopicTask = "newtopic";
        /// <summary>A long source takes longer to answer than the writer's usual wait allows.</summary>
        internal const int NewTopicTimeoutSeconds = 300;
        private const int TypicalDraftTokens = 3000;

        /// <summary>
        /// Drafts a topic from the source. One model call, plus one more when the draft breaks style rules or adds a web
        /// address. Nothing is written: <see cref="CreateTopic"/> does that when the writer agrees.
        /// </summary>
        public const string WritingStage = "Writing the draft…";
        public const string CheckingStage = "Checking the draft…";
        public const string RewritingStage = "Writing the draft again to fix what the check found…";

        public TopicDraft DraftTopic(TopicRequest r)
        {
            if (r.Source == null || r.Source.IsEmpty) throw new InvalidOperationException("Paste your notes or add a file first.");
            var watch = Stopwatch.StartNew();
            var spent = new Spent();
            var scope = TopicScope(r);
            var progress = r.Progress ?? (stage => { });
            progress(WritingStage);
            var draft = DraftTopicOnce(r, r.Current == null ? null : r.Current.Answer, r.Change, scope, spent);
            progress(CheckingStage);
            var left = draft.Usable ? TopicLint(draft) : new List<StyleFinding>();
            var fix = Fixes(r, draft, left);
            string noSecond = null;
            if (fix.Length > 0)
            {
                progress(RewritingStage);
                TopicDraft again = null;
                try { again = DraftTopicOnce(r, draft.Answer, "Also fix these, which your first version left in:\n" + fix, scope, spent); }
                catch (Exception ex) when (!(ex is OperationCanceledException) && !r.Cancel.IsCancellationRequested && !Refused(r, draft))
                {
                    // The first draft is paid for and can be used, so it is kept.
                    Diagnostics.Log("new topic second draft", ex);
                    noSecond = "House Style couldn't get a second draft to fix what the check found, so this is the first one." +
                               (ex is LlmException ? " " + ex.Message : "");
                }
                if (again != null)
                {
                    var leftAfter = again.Usable ? TopicLint(again) : left;
                    // A draft that would be refused is never preferred to one that would be accepted.
                    // A sentence left out for its gap loses more than a style issue, so fewer of those wins first.
                    if (!Refused(r, again) && (Refused(r, draft) || again.MidGaps.Count < draft.MidGaps.Count
                        || again.MidGaps.Count == draft.MidGaps.Count && leftAfter.Count <= left.Count)) { draft = again; left = leftAfter; }
                    else if (Refused(r, again))
                        noSecond = "The second draft, asked for to fix what the check found, couldn't be used, so this is the first one.";
                }
            }
            if (draft.Usable)
            {
                // With a PDF attached an address may come from it, so it is listed to check and not refused.
                if (r.Source.Documents.Count == 0)
                    foreach (var address in Addresses(r, draft))
                        draft.Errors.Add("The draft has a web address that isn't in your source: " + address);
                var variables = ApplyVariables(draft.Blocks, draft.Blocks);
                draft.RemainingLint = TopicLint(draft);
                draft.Checks = TopicChecks(r, draft, variables);
                if (noSecond != null) draft.Checks.Insert(0, new CheckItem { Text = noSecond });
            }
            draft.Seconds = watch.Elapsed.TotalSeconds;
            draft.Usd = spent.Usd; draft.Priced = spent.Priced; draft.Tokens = spent.Tokens; draft.Calls = spent.Calls;
            draft.Model = spent.Model ?? Routing.For(NewTopicTask).Model;
            return draft;
        }

        /// <summary>The likely cost of one draft, from the size of what would be sent.</summary>
        public DraftEstimate EstimateTopic(TopicRequest r, string provider)
        {
            var system = _prompts.BuildSystemParts(TopicScope(r));
            long guide = system.Sum(p => (p ?? "").Length) / 4;
            long text = TopicPrompt(r, null, null).Length / 4;
            long user = text + r.Source.Documents.Sum(d => d.Base64.Length) / 40;
            var price = Providers.Price(provider, Routing.For(NewTopicTask).Model);
            var context = Providers.Context(provider, Routing.For(NewTopicTask).Model);
            return new DraftEstimate
            {
                // Text only: a PDF's size in tokens can't be told from its bytes, so the server decides about those.
                TooLong = context > 0 && guide + text > context,
                Priced = price != null,
                Tokens = guide + user + TypicalDraftTokens,
                Usd = price == null ? 0 : (guide * price[0] * 1.25 + user * price[0] + TypicalDraftTokens * price[1]) / 1e6
            };
        }

        /// <summary>
        /// Writes the draft as a new topic in <paramref name="content"/> and returns it, so it can be undone. The file is
        /// only created when the body passes <see cref="NewTopicCheck"/> and the name is free.
        /// </summary>
        public NewFile CreateTopic(TopicDraft draft, string title, string content, string folder, string fileName)
        {
            if (draft == null || !draft.Usable) throw new InvalidOperationException("The draft can't be used.");
            title = Regex.Replace(Clean(title), @"\s+", " ").Trim();
            if (title.Length == 0) throw new InvalidOperationException("Type a title for the topic.");
            var target = TopicFile.Target(content, folder, fileName);
            var blocks = draft.Blocks.ToList();
            if (title != draft.Title)
            {
                var heading = blocks[0].OwnerDocument.CreateElement("h1");
                heading.InnerText = title;
                blocks[0].ParentNode.ReplaceChild(heading, blocks[0]);
                blocks[0] = heading;
                draft.Blocks[0] = heading;
                draft.Title = title;
                ApplyVariables(draft.Blocks, new[] { heading });
            }
            var refusal = NewTopicCheck.Refusal(blocks);
            if (refusal != null) throw new InvalidOperationException(refusal);
            var links = new TopicFile.TemplateLinks();
            var doc = TopicFile.Build(draft.Template, blocks, title, target, content, links);
            // A link of a template from outside the project is read from the topic's folder, so another folder can
            // take out other links than the ones listed. Nothing is written until the writer has been told.
            var lines = TemplateChecks(links).ToList();
            if (!lines.Select(l => l.Text).SequenceEqual(draft.TemplateLines.Select(l => l.Text)))
            {
                var at = draft.TemplateLines.Count > 0 ? draft.Checks.IndexOf(draft.TemplateLines[0]) : draft.Checks.Count;
                draft.Checks.RemoveAll(draft.TemplateLines.Contains);
                draft.Checks.InsertRange(at, lines);
                draft.TemplateLines = lines;
                throw new InvalidOperationException("Things to check has changed for this folder. Read it, then select Create Topic again.");
            }
            var file = NewFile.Create(target, TopicFile.Write(doc));
            Diagnostics.Log("New topic: " + Diagnostics.Path(file.Path) + ", " + blocks.Count + " blocks");
            return file;
        }

        // ---- one attempt -----------------------------------------------------------------------

        private sealed class Spent
        {
            public double Usd; public long Tokens; public int Calls; public bool Priced = true; public string Model;
        }

        private string TopicPrompt(TopicRequest r, JObject current, string change)
        {
            return _prompts.BuildNewTopic(r.Type.Prompt, string.Join("\n", r.Template.Outline.ToArray()), r.Request, r.Source.Numbered(),
                current == null ? null : current.ToString(Newtonsoft.Json.Formatting.None), change);
        }

        private static GuideScope TopicScope(TopicRequest r)
        {
            return GuideScope.Of(new[] { "Tables" }, r.Source.Text + " " + r.Request);
        }

        private TopicDraft DraftTopicOnce(TopicRequest r, JObject current, string change, GuideScope scope, Spent spent)
        {
            r.Cancel.ThrowIfCancellationRequested();
            var resp = Ask(NewTopicTask, TopicPrompt(r, current, change), Contracts.Topic(), null, scope, true, null, r.Source.Documents.Count == 0 ? null : r.Source.Documents, r.Cancel);
            var model = Routing.For(NewTopicTask).Model;
            bool priced;
            spent.Usd += Usage.Usd(model, resp, out priced);
            spent.Priced &= priced;
            spent.Tokens += resp.InputTokens + resp.CacheReadTokens + resp.CacheWriteTokens + resp.OutputTokens;
            spent.Calls++;
            spent.Model = string.IsNullOrEmpty(resp.Model) ? model : resp.Model;
            var draft = ReadTopic(resp.Json, r);
            draft.Answer = resp.Json;
            return draft;
        }

        /// <summary>The answer as XHTML built here: the model gives words and structure, never markup.</summary>
        internal static TopicDraft ReadTopic(JObject json, TopicRequest r)
        {
            var doc = new XmlDocument { PreserveWhitespace = false, XmlResolver = null };
            doc.AppendChild(doc.CreateElement("body"));
            var draft = new TopicDraft
            {
                Title = Regex.Replace(Clean((string)json["title"]).Replace("**", "").Replace("`", ""), @"\s+", " ").Trim(),
                Blocks = new List<XmlElement>(), Errors = new List<string>(), Checks = new List<CheckItem>(),
                RemainingLint = new List<StyleFinding>(), Template = r.Template, Note = Readable(Regex.Replace(Clean((string)json["note"]), @"\s+", " ").Trim())
            };
            Func<string, XmlElement> add = name =>
            {
                var e = (XmlElement)doc.DocumentElement.AppendChild(doc.CreateElement(name));
                draft.Blocks.Add(e);
                return e;
            };
            if (draft.Title.Length == 0) draft.Errors.Add("The draft has no title.");
            else if (Holds(draft.Title))
            {
                // A title can't be left out and replaced, so the writer types it.
                draft.TitleWithGap = draft.Title;
                draft.MidGaps.Add(draft.Title);
                draft.Title = "";
            }
            var h1 = add("h1");
            h1.InnerText = draft.Title;
            var level = 1;
            var used = draft.Used;
            foreach (var block in (json["blocks"] as JArray ?? new JArray()).OfType<JObject>())
            {
                var type = (string)block["type"];
                var text = Clean((string)block["text"]);
                foreach (var n in block["sources"] as JArray ?? new JArray())
                    if (n.Type == JTokenType.Integer && (long)n >= 1 && (long)n <= r.Source.Paragraphs.Count) used.Add((int)n);
                if (Array.IndexOf(Contracts.TopicBlocks, type) < 0) { draft.Errors.Add("The draft used a part that isn't allowed."); continue; }
                if (type == "gap") Fill(draft, add("p"), text.Trim(), true);
                else if (type == "table") Table(draft, add, block["rows"] as JArray);
                else if (type == "ul" || type == "ol") List(draft, add, type, block["items"] as JArray);
                else if (text.Trim().Length == 0) continue;
                else if (Holds(text)) LeaveOut(draft, add("p"), text.Trim());
                else if (type[0] == 'h')
                {
                    // A level is never skipped: a heading is at most one level below the one before it.
                    level = Math.Max(2, Math.Min(type[1] - '0', level + 1));
                    Inline(draft, add("h" + level), text.Replace("**", "").Trim());
                }
                else if (type == "p") Inline(draft, add("p"), text.Trim());
                else add("pre").InnerText = text.Trim('\n');
            }
            if (draft.Blocks.Count == 1) draft.Errors.Add("The draft has no text.");
            var refusal = NewTopicCheck.Refusal(draft.Blocks);
            if (refusal != null && draft.Errors.Count == 0) draft.Errors.Add(refusal);
            return draft;
        }

        private static readonly Regex Placeholder = new Regex(@"\{\{\s*GAP\s*\}\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Whether the model left a placeholder inside text, where it must never be.</summary>
        private static bool Holds(string text) { return Placeholder.IsMatch(text); }

        private static bool IsGap(JToken part)
        {
            return part["gap"] != null && part["gap"].Type == JTokenType.Boolean && (bool)part["gap"];
        }

        /// <summary>
        /// The whole part goes, never a piece of it: no code can tell that the words left around a placeholder still read.
        /// </summary>
        private static void LeaveOut(TopicDraft draft, XmlElement parent, string text)
        {
            draft.MidGaps.Add(text);
            Marker(draft, parent, text);
        }

        /// <summary>A step or cell as the model gave it: words, a gap of its own, or words with a placeholder inside.</summary>
        private static void Fill(TopicDraft draft, XmlElement parent, string text, bool gap)
        {
            if (Holds(text)) LeaveOut(draft, parent, text);
            else if (!gap) Inline(draft, parent, text);
            // Words beside the gap flag would be lost, so they are reported like any other part that was left out.
            else if (text.Length > 0) LeaveOut(draft, parent, text);
            else Marker(draft, parent, null);
        }

        private static void List(TopicDraft draft, Func<string, XmlElement> add, string type, JArray items)
        {
            var entries = (items ?? new JArray()).OfType<JObject>()
                .Select(i => new { Text = Clean((string)i["text"]).Trim(), Gap = IsGap(i), Level = i["level"] != null && i["level"].Type == JTokenType.Integer ? (int)i["level"] : 1 })
                .Where(i => i.Text.Length > 0 || i.Gap).ToList();
            if (entries.Count == 0) return;
            var list = add(type);
            XmlElement last = null, nested = null;
            var underGap = false;
            foreach (var entry in entries)
            {
                if (entry.Level == 1) underGap = entry.Gap || Holds(entry.Text);
                var li = list.OwnerDocument.CreateElement("li");
                Fill(draft, li, entry.Text, entry.Gap);
                // Nothing nests under a gap: its sub-steps belonged to words that aren't there, so they become steps.
                if (entry.Level > 1 && last != null && !underGap)
                {
                    if (nested == null) nested = (XmlElement)last.AppendChild(list.OwnerDocument.CreateElement("ul"));
                    nested.AppendChild(li);
                }
                else { list.AppendChild(li); last = li; nested = null; }
            }
        }

        private static void Table(TopicDraft draft, Func<string, XmlElement> add, JArray rows)
        {
            var cells = (rows ?? new JArray()).OfType<JArray>().Select(row => row.OfType<JObject>().ToList()).Where(row => row.Count > 0).ToList();
            if (cells.Count == 0) return;
            var columns = cells.Max(row => row.Count);
            var table = add("table");
            var doc = table.OwnerDocument;
            var head = (XmlElement)table.AppendChild(doc.CreateElement("thead"));
            var body = cells.Count > 1 ? (XmlElement)table.AppendChild(doc.CreateElement("tbody")) : null;
            for (var i = 0; i < cells.Count; i++)
            {
                var tr = (XmlElement)(i == 0 ? head : body).AppendChild(doc.CreateElement("tr"));
                for (var c = 0; c < columns; c++)
                {
                    var cell = (XmlElement)tr.AppendChild(doc.CreateElement(i == 0 ? "th" : "td"));
                    if (c < cells[i].Count) Fill(draft, cell, Clean((string)cells[i][c]["text"]).Trim(), IsGap(cells[i][c]));
                }
            }
        }

        private const string GapAuthor = "House Style";
        private const string GapReason = "The source doesn't cover this.";

        /// <summary>
        /// The placeholder for a missing fact: the words in bold, with an annotation so the editor shades them and Analysis
        /// lists the file. The annotation's comment is a note to the writer and is not part of the output.
        /// </summary>
        private static void Marker(TopicDraft draft, XmlElement parent, string dropped)
        {
            draft.Gaps++;
            var doc = parent.OwnerDocument;
            var note = doc.CreateElement("MadCap", "annotation", BlockSelector.MadCapNs);
            var now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
            Action<string, string> set = (name, value) =>
            {
                var attribute = doc.CreateAttribute("MadCap", name, BlockSelector.MadCapNs);
                attribute.Value = value;
                note.Attributes.Append(attribute);
            };
            set("createDate", now);
            set("creator", GapAuthor);
            set("initials", "HS");
            set("comment", dropped == null ? GapReason : GapReason + " Left out \u201C" + Readable(dropped) + "\u201D");
            set("editor", GapAuthor);
            set("editDate", now);
            note.InnerText = GapWords + ".";
            parent.AppendChild(doc.CreateElement("strong")).AppendChild(note);
        }

        /// <summary>The model's words as the writer reads them: no marks, and a placeholder as an ellipsis.</summary>
        private static string Readable(string text)
        {
            return Placeholder.Replace(text, "\u2026").Replace("**", "").Replace("`", "");
        }

        private static readonly Regex Marks = new Regex(@"\*\*(?<strong>.+?)\*\*|`(?<code>[^`]+)`|(?<![\w*])\*(?![\s*])(?<em>[^*]+?)(?<![\s*])\*(?![\w*])", RegexOptions.CultureInvariant);

        /// <summary>Adds the text to the element, turning **bold**, `code` and *italic* into elements.</summary>
        private static void Inline(TopicDraft draft, XmlElement parent, string text)
        {
            var doc = parent.OwnerDocument;
            var at = 0;
            foreach (Match m in Marks.Matches(text))
            {
                if (m.Index > at) parent.AppendChild(doc.CreateTextNode(text.Substring(at, m.Index - at)));
                at = m.Index + m.Length;
                if (m.Groups["code"].Success)
                {
                    var code = doc.CreateElement("code");
                    code.InnerText = m.Groups["code"].Value;
                    parent.AppendChild(code);
                }
                else
                {
                    var strong = m.Groups["strong"].Success;
                    var e = (XmlElement)parent.AppendChild(doc.CreateElement(strong ? "strong" : "em"));
                    Inline(draft, e, m.Groups[strong ? "strong" : "em"].Value);
                }
            }
            if (at < text.Length) parent.AppendChild(doc.CreateTextNode(text.Substring(at)));
        }

        private const string GapWords = "Add details here";

        /// <summary>The text without the characters XML can't hold.</summary>
        private static string Clean(string s)
        {
            return new string((s ?? "").Where((c, i) => c == '\t' || c == '\n' || c >= ' ' && c != '\uFFFE' && c != '\uFFFF').ToArray());
        }

        // ---- checks ----------------------------------------------------------------------------

        private List<StyleFinding> TopicLint(TopicDraft draft)
        {
            if (_style == null) return new List<StyleFinding>();
            var notes = new List<string>();
            // Typed variable values are not issues here: ApplyVariables puts the variable in.
            return Significant(SafeLint(draft.Blocks.Cast<XmlNode>().ToList(), notes).Where(f => f.Variable == null).ToList());
        }

        private static List<string> Addresses(TopicRequest r, TopicDraft draft)
        {
            var known = (r.Source.Text + " " + r.Request).ToLowerInvariant();
            return draft.Blocks.SelectMany(b => Regex.Matches(TextLines.BlockTextOf(b), @"(?:https?://|www\.)[^\s""'<>()]+", RegexOptions.IgnoreCase).Cast<Match>())
                .Select(m => m.Value.TrimEnd('.', ',', ';', ':')).Where(a => !known.Contains(a.ToLowerInvariant())).Distinct().ToList();
        }

        /// <summary>Whether the draft can't be offered to the writer.</summary>
        private static bool Refused(TopicRequest r, TopicDraft draft)
        {
            return !draft.Usable || r.Source.Documents.Count == 0 && Addresses(r, draft).Count > 0;
        }

        private static string Fixes(TopicRequest r, TopicDraft draft, List<StyleFinding> left)
        {
            if (!draft.Usable) return string.Join("\n", draft.Errors.Select(e => "- " + e).ToArray());
            var lines = draft.MidGaps.Select(s => "- This part has a placeholder inside its text. Restate it with only what the source says, and make what is missing a gap of its own (a \"gap\" block, or a list item or table cell with \"gap\" true). A title and a heading must be complete. You wrote \"" + s + "\"").ToList();
            if (left.Count > 0) lines.Add(Summarize(left));
            if (r.Source.Documents.Count == 0)
                lines.AddRange(Addresses(r, draft).Select(a => "- Remove the web address " + a + ". It isn't in the source."));
            return string.Join("\n", lines.ToArray());
        }

        private sealed class VariableUse
        {
            public readonly Dictionary<string, int> Used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, int> Shared = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        /// <summary>
        /// Puts the project's variables where the text types their values, as the linter finds them (not in code, web
        /// addresses or paths). A value two variables share stays as text.
        /// </summary>
        private VariableUse ApplyVariables(IList<XmlElement> all, IList<XmlElement> blocks)
        {
            var use = new VariableUse();
            if (_style == null || string.IsNullOrEmpty(_project)) return use;
            var values = VariableValues(_project);
            var lines = TextLines.Of(blocks.Cast<XmlNode>().ToList(), VariableValue);
            var places = new List<Tuple<XmlText, int, int, string>>();
            foreach (var hit in _style.Lint(lines.ConvertAll(l => l.ToLint()), _project).Where(h => h.Variable != null))
            {
                int start = hit.Start, end = hit.Start + hit.Length;
                var pieces = lines[hit.Index].Segments.Where(s => s.Text.Length > 0 && s.Offset < end && start < s.Offset + s.Text.Length).ToList();
                if (pieces.Count != 1 || pieces[0].Run == null || (pieces[0].Context & TextContext.Code) != 0) continue;
                var text = pieces[0].Run.Value.Substring(start - pieces[0].Offset, hit.Length);
                List<string> names;
                if (values.TryGetValue(text, out names) && names.Count > 1) { use.Shared[text] = names.Count; continue; }
                places.Add(Tuple.Create(pieces[0].Run, start - pieces[0].Offset, hit.Length, hit.Variable));
                use.Values[hit.Variable] = text;
            }
            // From the end of each run, so the earlier places keep their positions.
            foreach (var p in places.OrderByDescending(x => x.Item2))
            {
                var run = p.Item1;
                if (run.ParentNode == null) continue;
                run.SplitText(p.Item2 + p.Item3);
                var middle = run.SplitText(p.Item2);
                var variable = run.OwnerDocument.CreateElement("MadCap", "variable", BlockSelector.MadCapNs);
                variable.SetAttribute("name", p.Item4);
                middle.ParentNode.ReplaceChild(variable, middle);
                int n;
                use.Used.TryGetValue(p.Item4, out n);
                use.Used[p.Item4] = n + 1;
            }
            foreach (var block in all)
                foreach (var empty in block.SelectNodes(".//text()").Cast<XmlNode>().Where(t => t.Value.Length == 0).ToList())
                    empty.ParentNode.RemoveChild(empty);
            return use;
        }

        /// <summary>Each variable value in the project and the variables that have it.</summary>
        private static Dictionary<string, List<string>> VariableValues(string projectPath)
        {
            var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var project = ProjectAdapter.For(projectPath);
            var folder = project == null ? null : Path.Combine(Path.GetDirectoryName(project.SourcePath), @"Project\VariableSets");
            if (folder == null || !Directory.Exists(folder)) return values;
            foreach (var file in Directory.GetFiles(folder, "*.flvar"))
            {
                try
                {
                    foreach (XmlElement v in SafeXml.Load(file).GetElementsByTagName("Variable"))
                    {
                        var value = v.InnerText.Trim();
                        List<string> names;
                        if (!values.TryGetValue(value, out names)) values[value] = names = new List<string>();
                        names.Add(Path.GetFileNameWithoutExtension(file) + "." + v.GetAttribute("Name"));
                    }
                }
                catch (XmlException ex) { Diagnostics.Log("variables: " + ex.GetType().Name); }
            }
            return values;
        }

        private static IEnumerable<CheckItem> TemplateChecks(TopicFile.TemplateLinks links)
        {
            foreach (var link in links.Network.Distinct())
                yield return new CheckItem { Text = "Removed the link " + link + " from the template. It leads to a network path." };
            foreach (var link in links.Outside.Distinct())
                yield return new CheckItem { Text = "Removed the link " + link + " from the template. It leads outside the project." };
            foreach (var link in links.Missing.Distinct())
                yield return new CheckItem { Text = "Removed the link " + link + " from the template. The file isn't in your project." };
            if (links.StyleChanged)
                yield return new CheckItem { Text = "Check the template's styles. A style declaration with a removed link was taken out." };
            foreach (var empty in links.Empty)
                yield return new CheckItem
                {
                    Text = "Check the " + empty.Element + " element from the template. Its file link was removed." +
                           (empty.Text.Length > 0 ? " It reads \u201C" + empty.Text + "\u201D" : "")
                };
            if (links.ProtocolRelative.Count > 0)
                yield return new CheckItem { Text = "Kept these addresses from the template. Check that they work where you publish. " + string.Join(", ", links.ProtocolRelative.Distinct().ToArray()) };
            foreach (var link in links.Uncorrected.Distinct())
                yield return new CheckItem { Text = "Check the link " + link + " from the template. House Style can't correct it for another folder." };
        }

        private static List<CheckItem> TopicChecks(TopicRequest r, TopicDraft draft, VariableUse variables)
        {
            var items = new List<CheckItem>();
            var text = string.Join("\n", draft.Blocks.Select(b => TextLines.BlockTextOf(b)).ToArray());
            if (r.Source.Documents.Count == 0)
            {
                var known = r.Source.Text + " " + r.Request + " " + string.Join(" ", r.Template.Outline.ToArray()) + " " + string.Join(" ", variables.Values.Values.ToArray());
                var terms = DraftFacts.NewTerms(known, text, 12);
                if (terms.Count > 0) items.Add(new CheckItem { Text = "Not in your source: " + string.Join(", ", terms.ToArray()), Find = terms[0] });
            }
            else
            {
                items.Add(new CheckItem { Text = "Names and numbers weren't checked, because you added PDF files." });
                foreach (var address in Addresses(r, draft))
                    items.Add(new CheckItem { Text = "Check " + address + " against your PDF files. It isn't anywhere else in your source.", Find = address });
            }
            items.AddRange(GapChecks(draft));
            if (r.Content != null) draft.TemplateLines = TemplateChecks(TopicFile.CheckTemplate(r.Template, r.Content)).ToList();
            items.AddRange(draft.TemplateLines);
            if (draft.TitleWithGap != null)
                items.Add(new CheckItem { Text = "Type a title. The source doesn't cover part of \u201C" + Readable(draft.TitleWithGap) + "\u201D" });
            if (draft.RemainingLint.Count > 0)
                items.Add(new CheckItem
                {
                    Text = Plural.Of(draft.RemainingLint.Count, "style issue") + " will show in House Style Issues.",
                    Find = draft.RemainingLint[0].Excerpt,
                    Details = draft.RemainingLint.Select(f => "\"" + f.Excerpt + "\" " + f.Suggestion).ToList()
                });
            if (variables.Used.Count > 0)
            {
                var short_ = variables.Used.Keys.GroupBy(n => n.Substring(n.IndexOf('.') + 1), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                var list = variables.Used.Select(v =>
                {
                    var name = v.Key.Substring(v.Key.IndexOf('.') + 1);
                    return (short_.Contains(name, StringComparer.OrdinalIgnoreCase) ? v.Key : name) + " " + Plural.Of(v.Value, "time");
                }).ToArray();
                items.Add(new CheckItem { Text = "Variables used: " + string.Join(", ", list), Find = variables.Values[variables.Used.Keys.First()] });
            }
            foreach (var shared in variables.Shared)
                items.Add(new CheckItem { Text = shared.Key + " matches " + shared.Value + " variables, so it was left as text.", Find = shared.Key });
            var unused = Enumerable.Range(1, r.Source.Paragraphs.Count).Where(n => !draft.Used.Contains(n)).ToList();
            // One short paragraph is read where it is listed.
            if (unused.Count == 1 && r.Source.Paragraphs[unused[0] - 1].Length <= 200)
                items.Add(new CheckItem { Text = "The draft left out \u201C" + r.Source.Paragraphs[unused[0] - 1] + "\u201D" });
            else if (unused.Count > 0)
                items.Add(new CheckItem
                {
                    Text = "See what the draft left out (" + Plural.Of(unused.Count, "paragraph") + ")",
                    Details = unused.Select(n => r.Source.Paragraphs[n - 1]).ToList()
                });
            if (!string.IsNullOrEmpty(draft.Note)) items.Add(new CheckItem { Text = draft.Note });
            return items;
        }

        /// <summary>One line for each place to fill in, saying where it is and what was left out there.</summary>
        private static IEnumerable<CheckItem> GapChecks(TopicDraft draft)
        {
            string section = null;
            var found = 0;
            foreach (var block in draft.Blocks)
            {
                if (block.Name.Length == 2 && block.Name[0] == 'h' && block.Name[1] != '1') section = TextLines.BlockTextOf(block).Trim();
                foreach (XmlNode text in block.SelectNodes(".//text()"))
                    for (var at = text.Value.IndexOf(GapWords, StringComparison.Ordinal); at >= 0; at = text.Value.IndexOf(GapWords, at + 1, StringComparison.Ordinal))
                    {
                        var where = section == null ? "at the start of the topic" : "under " + section;
                        var note = text.ParentNode as XmlElement;
                        var comment = note != null && note.LocalName == "annotation" ? note.GetAttribute("comment", BlockSelector.MadCapNs) : GapReason;
                        yield return new CheckItem { Text = "Add details " + where + ". " + comment, Find = GapWords, Occurrence = found++ };
                    }
            }
        }
    }
}
