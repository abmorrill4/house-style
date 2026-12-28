using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Actions
{
    /// <summary>A row of the topic list: a topic or snippet, or a folder or book that holds them.</summary>
    public sealed class PickerNode
    {
        public PickerNode(string label, string path = null, bool isSnippet = false)
        {
            Label = label;
            Path = path;
            IsSnippet = isSnippet;
            Children = new List<PickerNode>();
        }

        public string Label { get; private set; }
        /// <summary>The topic or snippet; null for a folder or book.</summary>
        public string Path { get; private set; }
        /// <summary>A snippet, or a folder of snippets.</summary>
        public bool IsSnippet { get; private set; }
        public List<PickerNode> Children { get; private set; }
    }

    /// <summary>
    /// The topics of a project for a writer to choose from, by folder or by TOC, and what has been chosen. One choice holds
    /// in both views. Snippets are listed apart, and are chosen only one at a time or by their own folders.
    /// </summary>
    public sealed class TopicPickerModel
    {
        public const string SnippetsLabel = "Snippets";

        private readonly ProjectFolder _project;
        private readonly string _content;
        private readonly List<string> _topics, _snippets;
        private readonly HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly ProjectSources _sources;

        private TopicPickerModel(ProjectFolder project, Func<bool> cancelled)
        {
            _project = project;
            _content = System.IO.Path.Combine(project.Root, "Content") + "\\";
            _sources = new ProjectSources(project);
            var files = project.Files(project.Root, ProjectFolder.IsProjectFile, null, cancelled).Where(f => f.StartsWith(_content, StringComparison.OrdinalIgnoreCase)).ToList();
            _topics = files.Where(IsTopic).ToList();
            _snippets = files.Where(f => Extension(f, ".flsnp")).ToList();
            Tocs = TocFile.Files(project);
        }

        /// <summary>
        /// Reads the project's list of files. A large project takes a moment, so call it off the UI thread.
        /// <paramref name="cancelled"/> stops the read with an <see cref="OperationCanceledException"/>.
        /// </summary>
        public static TopicPickerModel Load(ProjectFolder project, Func<bool> cancelled = null) { return new TopicPickerModel(project, cancelled); }

        public IList<string> Topics { get { return _topics; } }
        public IList<string> Snippets { get { return _snippets; } }
        /// <summary>The project's TOC files.</summary>
        public IList<string> Tocs { get; private set; }

        /// <summary>The name a TOC is listed by, with its folder when another TOC has the same name.</summary>
        public string TocName(string toc)
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(toc);
            return Tocs.Count(t => System.IO.Path.GetFileNameWithoutExtension(t).Equals(name, StringComparison.OrdinalIgnoreCase)) < 2
                ? name
                : name + " (" + System.IO.Path.GetDirectoryName(_project.Relative(toc)) + ")";
        }

        private static bool Extension(string file, string extension)
        {
            return System.IO.Path.GetExtension(file).Equals(extension, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTopic(string file) { return Extension(file, ".htm") || Extension(file, ".html"); }

        // ---- the two views -----------------------------------------------------------------------

        /// <summary>The Content folder as Content Explorer shows it, folders before files, then the snippets.</summary>
        public PickerNode ByFolder()
        {
            var root = Tree(_topics, false, "");
            AddSnippets(root);
            return root;
        }

        /// <summary>
        /// One TOC, with the TOCs it links to in their places. Entries that lead to no topic and hold none are left out.
        /// It reads each topic whose label is the topic's own title, so call it off the UI thread, one call at a time.
        /// </summary>
        public PickerNode ByToc(string toc, Func<bool> cancelled = null)
        {
            var root = new PickerNode("");
            var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var topics = new HashSet<string>(_topics, StringComparer.OrdinalIgnoreCase);
            // The TOC asked for throws when it can't be read; one it links to is passed over.
            var file = TocFile.Read(_sources, toc);
            open.Add(toc);
            foreach (var entry in file.Entries) AddEntry(entry, root, open, topics, cancelled ?? (() => false));
            AddSnippets(root);
            return root;
        }

        private void AddToc(string path, PickerNode into, HashSet<string> open, HashSet<string> topics, Func<bool> cancelled)
        {
            if (!open.Add(path)) return;   // a TOC that links back to one above it
            TocFile toc;
            try { toc = TocFile.Read(_sources, path); }
            catch (Exception ex) when (ex is XmlException || ex is IOException || ex is UnauthorizedAccessException || ex is ChangeNotMadeException)
            {
                Diagnostics.Log("topic list TOC: " + ex.GetType().Name);
                return;
            }
            foreach (var entry in toc.Entries) AddEntry(entry, into, open, topics, cancelled);
            open.Remove(path);
        }

        private void AddEntry(TocEntry entry, PickerNode into, HashSet<string> open, HashSet<string> topics, Func<bool> cancelled)
        {
            if (cancelled()) throw new OperationCanceledException();
            var node = new PickerNode(TocFile.Label(_sources, entry), entry.Target != null && topics.Contains(entry.Target) ? entry.Target : null);
            if (entry.IsLinkedToc) AddToc(entry.Target, node, open, topics, cancelled);
            foreach (var child in entry.Children) AddEntry(child, node, open, topics, cancelled);
            if (node.Path != null || node.Children.Count > 0) into.Children.Add(node);
        }

        private void AddSnippets(PickerNode root)
        {
            if (_snippets.Count == 0) return;
            // The folders all snippets share say nothing, so the group starts below them.
            var shared = System.IO.Path.GetDirectoryName(_snippets[0]) + "\\";
            foreach (var s in _snippets)
                while (!s.StartsWith(shared, StringComparison.OrdinalIgnoreCase))
                    shared = System.IO.Path.GetDirectoryName(shared.TrimEnd('\\')) + "\\";
            var tree = Tree(_snippets, true, shared.Substring(_content.Length));
            var group = new PickerNode(SnippetsLabel, null, true);
            group.Children.AddRange(tree.Children);
            root.Children.Add(group);
        }

        private PickerNode Tree(IEnumerable<string> files, bool snippets, string below)
        {
            var root = new PickerNode("");
            var folders = new Dictionary<string, PickerNode>(StringComparer.OrdinalIgnoreCase) { { "", root } };
            var prefix = _content.Length + below.Length;
            foreach (var file in files)
            {
                var parts = file.Substring(prefix).Split('\\');
                var key = "";
                var at = root;
                for (var i = 0; i < parts.Length - 1; i++)
                {
                    key += parts[i] + "\\";
                    PickerNode next;
                    if (!folders.TryGetValue(key, out next))
                    {
                        folders[key] = next = new PickerNode(parts[i], null, snippets);
                        at.Children.Add(next);
                    }
                    at = next;
                }
                at.Children.Add(new PickerNode(parts[parts.Length - 1], file, snippets));
            }
            Sort(root);
            return root;
        }

        private static void Sort(PickerNode node)
        {
            var sorted = node.Children.OrderBy(c => c.Path == null ? 0 : 1).ThenBy(c => c.Label, StringComparer.OrdinalIgnoreCase).ToList();
            node.Children.Clear();
            node.Children.AddRange(sorted);
            foreach (var child in sorted) Sort(child);
        }

        // ---- filtering ---------------------------------------------------------------------------

        /// <summary>
        /// The part of a view that matches: every word of the filter is in the label or the path below the project. A
        /// matching folder or book keeps everything in it. The nodes shown are new ones, so a choice made on one covers
        /// only what is shown.
        /// </summary>
        public PickerNode Filter(PickerNode view, string filter)
        {
            var words = (filter ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return view;
            var root = new PickerNode("");
            foreach (var child in view.Children)
            {
                var kept = Keep(child, words);
                if (kept != null) root.Children.Add(kept);
            }
            return root;
        }

        private PickerNode Keep(PickerNode node, string[] words)
        {
            var text = node.Label + "\n" + (node.Path == null ? "" : _project.Relative(node.Path));
            if (words.All(w => text.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0)) return node;
            var copy = new PickerNode(node.Label, null, node.IsSnippet);
            foreach (var child in node.Children)
            {
                var kept = Keep(child, words);
                if (kept != null) copy.Children.Add(kept);
            }
            // A book that is a topic itself but doesn't match is only the way to the ones below it.
            return copy.Children.Count > 0 ? copy : null;
        }

        // ---- the choice --------------------------------------------------------------------------

        /// <summary>
        /// What ticking a row covers: its topic, or for a folder or book everything under it, each once. Snippets are
        /// covered only by their own rows and folders.
        /// </summary>
        public IList<string> Covers(PickerNode node)
        {
            if (node.Path != null) return new[] { node.Path };
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Collect(node, node.IsSnippet, paths, seen);
            return paths;
        }

        private static void Collect(PickerNode node, bool snippets, List<string> into, HashSet<string> seen)
        {
            foreach (var child in node.Children)
            {
                if (child.IsSnippet && !snippets) continue;
                if (child.Path != null && seen.Add(child.Path)) into.Add(child.Path);
                Collect(child, snippets, into, seen);
            }
        }

        /// <summary>True when the row is a chosen topic, or everything it covers is chosen.</summary>
        public bool IsChecked(PickerNode node)
        {
            var covers = Covers(node);
            return covers.Count > 0 && covers.All(_selected.Contains);
        }

        public bool IsSelected(string path) { return _selected.Contains(path); }

        public void Check(PickerNode node, bool on)
        {
            foreach (var path in Covers(node))
                if (on) _selected.Add(path);
                else _selected.Remove(path);
        }

        /// <summary>Chooses topics by path, for the ones ticked when the list opens. Paths that aren't listed are passed over.</summary>
        public void Select(IEnumerable<string> paths)
        {
            var listed = new HashSet<string>(_topics.Concat(_snippets), StringComparer.OrdinalIgnoreCase);
            foreach (var p in paths) if (listed.Contains(p)) _selected.Add(p);
        }

        /// <summary>Ticks every topic shown. Snippets stay as they are.</summary>
        public void SelectAll(PickerNode shown)
        {
            var paths = new List<string>();
            Collect(shown, false, paths, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            foreach (var p in paths) _selected.Add(p);
        }

        /// <summary>Unticks everything shown, snippets included.</summary>
        public void ClearAll(PickerNode shown)
        {
            var paths = new List<string>();
            Collect(shown, true, paths, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            foreach (var p in paths) _selected.Remove(p);
        }

        /// <summary>The chosen files, topics first, each in path order.</summary>
        public List<string> Selected
        {
            get { return _topics.Concat(_snippets).Where(_selected.Contains).ToList(); }
        }

        public int Count { get { return _selected.Count; } }

        /// <summary>"3 of 120 selected", and how many rows of topics show while a filter is on.</summary>
        public string Status(PickerNode shown, bool filtered)
        {
            var status = Count.ToString("N0") + " of " + (_topics.Count + _snippets.Count).ToString("N0") + " selected";
            if (!filtered) return status;
            var paths = new List<string>();
            Collect(shown, true, paths, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            return paths.Count == 0 ? "No topics match the filter. " + status : status + ", " + paths.Count.ToString("N0") + " shown";
        }
    }
}
