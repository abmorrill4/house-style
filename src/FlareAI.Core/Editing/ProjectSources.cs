using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// The XML files of one project, each read once, so that every edit one job makes to a file lands in the same copy.
    /// </summary>
    public sealed class ProjectSources
    {
        private readonly Dictionary<string, XmlSource> _read = new Dictionary<string, XmlSource>(StringComparer.OrdinalIgnoreCase);
        private List<XmlSource> _all;
        private ProjectAdapter _project;

        public ProjectSources(ProjectFolder folder)
        {
            Folder = folder;
            Unreadable = new List<string>();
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

        /// <summary>One file. Throws when it is outside the project or can't be read as XML.</summary>
        public XmlSource Get(string path)
        {
            var full = Folder.Require(path);
            XmlSource source;
            if (!_read.TryGetValue(full, out source)) _read[full] = source = XmlSource.Read(full);
            return source;
        }

        /// <summary>Every XML file of the project.</summary>
        public IList<XmlSource> All()
        {
            if (_all != null) return _all;
            var all = new List<XmlSource>();
            foreach (var file in Folder.XmlFiles(Unreadable))
            {
                try
                {
                    XmlSource source;
                    if (!_read.TryGetValue(file, out source))
                    {
                        var bytes = File.ReadAllBytes(file);
                        if (!XmlSource.LooksLikeXml(bytes)) continue;
                        _read[file] = source = XmlSource.Parse(bytes, file);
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
