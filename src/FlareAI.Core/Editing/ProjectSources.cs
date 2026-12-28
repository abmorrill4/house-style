using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// The XML files and style sheets of one project, each read once, so that every edit one job makes to a file lands in the same copy.
    /// </summary>
    public sealed class ProjectSources
    {
        private readonly Dictionary<string, XmlSource> _read = new Dictionary<string, XmlSource>(StringComparer.OrdinalIgnoreCase);
        private List<XmlSource> _all;
        private ProjectAdapter _project;
        private readonly Dictionary<string, bool> _inside = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _otherText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // By source, with the text the links were read from: an accepted edit makes a new text.
        private readonly Dictionary<XmlSource, KeyValuePair<string, List<TopicLink>>> _outside = new Dictionary<XmlSource, KeyValuePair<string, List<TopicLink>>>();

        public ProjectSources(ProjectFolder folder)
        {
            Folder = folder;
            Unreadable = new List<string>();
            OtherText = new List<string>();
        }

        public ProjectFolder Folder { get; private set; }

        /// <summary>The project's variable values, each set read once.</summary>
        internal string VariableValue(string name)
        {
            if (_project == null) _project = ProjectAdapter.For(Folder.Root);
            return _project == null ? null : _project.VariableValue(name);
        }

        /// <summary>
        /// After <see cref="All"/>: files and folders that were not looked through, because they couldn't be read or lead out
        /// of the project. A link in one of them is not found, so a caller names them to the writer.
        /// </summary>
        public IList<string> Unreadable { get; private set; }

        /// <summary>
        /// After <see cref="All"/>: text files that aren't read as XML or a style sheet. A link in one is only reported.
        /// </summary>
        internal IList<string> OtherText { get; private set; }

        /// <summary><see cref="SafePath.IsInside"/> the project, each path looked up on disk once.</summary>
        internal bool Inside(string full)
        {
            bool inside;
            if (!_inside.TryGetValue(full, out inside)) _inside[full] = inside = SafePath.IsInside(full, Folder.Root);
            return inside;
        }

        /// <summary>The text of one of <see cref="OtherText"/>, read once; null when it can't be read.</summary>
        internal string TextOf(string file)
        {
            string text;
            if (_otherText.TryGetValue(file, out text)) return text;
            try { text = File.ReadAllText(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Diagnostics.Log("project files: " + ex.GetType().Name);
                return null;
            }
            return _otherText[file] = text;
        }

        /// <summary>The links of a source that lead out of the project, worked out once for each text it has.</summary>
        internal List<TopicLink> OutsideLinks(XmlSource source, Func<List<TopicLink>> find)
        {
            KeyValuePair<string, List<TopicLink>> known;
            if (_outside.TryGetValue(source, out known) && ReferenceEquals(known.Key, source.Text)) return known.Value;
            var links = find();
            _outside[source] = new KeyValuePair<string, List<TopicLink>>(source.Text, links);
            return links;
        }

        /// <summary>One file. Throws when it is outside the project or can't be read as XML.</summary>
        public XmlSource Get(string path)
        {
            var full = Folder.Require(path);
            XmlSource source;
            if (_read.TryGetValue(full, out source)) return source;
            try { source = XmlSource.Read(full); }
            catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && File.Exists(full))
            {
                Diagnostics.Log("project files: open " + ex.GetType().Name);
                throw new ChangeNotMadeException("House Style couldn't open this file. Close the programs that are using it, and then try again."
                                                 + Environment.NewLine + Folder.Relative(full));
            }
            return _read[full] = source;
        }

        /// <summary>Every XML file of the project.</summary>
        public IList<XmlSource> All()
        {
            if (_all != null) return _all;
            var all = new List<XmlSource>();
            foreach (var file in Folder.Files(Folder.Root, f => ProjectFolder.IsProjectFile(f) || ProjectFolder.IsOtherTextFile(f), Unreadable, null))
            {
                try
                {
                    XmlSource source;
                    if (!_read.TryGetValue(file, out source))
                    {
                        if (ProjectFolder.IsOtherTextFile(file)) { OtherText.Add(file); continue; }
                        var bytes = File.ReadAllBytes(file);
                        if (file.EndsWith(".css", StringComparison.OrdinalIgnoreCase)) source = XmlSource.ParseText(bytes, file);
                        else if (XmlSource.LooksLikeXml(bytes)) source = XmlSource.Parse(bytes, file);
                        else { OtherText.Add(file); continue; }
                        _read[file] = source;
                    }
                    all.Add(source);
                }
                catch (Exception ex) when (ex is XmlException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    Diagnostics.Log("project files: " + ex.GetType().Name);
                    Unreadable.Add(file);
                }
            }
            return _all = all;
        }

        /// <summary>The files with replacements waiting.</summary>
        public IList<XmlSource> Edited
        {
            get { return _read.Values.Where(s => s.HasEdits).OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase).ToList(); }
        }

        /// <summary>Puts every edited file into <paramref name="change"/>.</summary>
        public void AddTo(ProjectChange change)
        {
            foreach (var s in Edited) change.Modify(s.Path, s.Original, s.ToBytes());
        }
    }
}
