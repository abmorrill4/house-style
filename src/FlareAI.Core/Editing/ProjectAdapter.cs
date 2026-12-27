using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Style;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// Stands in for the active topic when a project is open in Flare and no topic is (#526): a project check needs a path
    /// inside the project and the project's variables. There is no document, so nothing can be selected or written.
    /// </summary>
    public sealed class ProjectAdapter : IDocumentAdapter
    {
        private readonly string _root;
        private readonly XmlDocument _empty = new XmlDocument();
        private readonly Dictionary<string, Dictionary<string, string>> _variables = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private ProjectAdapter(string projectFile)
        {
            SourcePath = projectFile;
            _root = Path.GetDirectoryName(projectFile);
        }

        /// <summary>
        /// The adapter for the first candidate that leads to a Flare project (its .flprj file, its folder, or a path inside
        /// it), or null when none does.
        /// </summary>
        public static ProjectAdapter For(params string[] candidates)
        {
            foreach (var candidate in candidates ?? new string[0])
            {
                if (string.IsNullOrEmpty(candidate)) continue;
                try
                {
                    var full = Path.GetFullPath(candidate);
                    if (full.EndsWith(".flprj", StringComparison.OrdinalIgnoreCase) && File.Exists(full)) return new ProjectAdapter(full);
                    var root = StyleEngine.FlareProjectRoot(full);
                    var file = root == null ? null : Directory.GetFiles(root, "*.flprj").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                    if (file != null) return new ProjectAdapter(file);
                }
                catch (Exception ex) { Diagnostics.Log("open project: " + ex.GetType().Name); }
            }
            return null;
        }

        /// <summary>
        /// <see cref="For"/> what Flare's main window reports for the open project. Each is read on its own, so one that
        /// fails doesn't hide the other. What each gave goes to diag.log (folder and file names only).
        /// </summary>
        public static ProjectAdapter FromFlare(Func<string> projectFile, Func<string> projectFolder)
        {
            var project = For(Reported("ProjectSourceUrl", projectFile), Reported("ProjectRootUrl", projectFolder));
            Diagnostics.Log("open project: " + (project == null ? "none found" : "using " + Diagnostics.Path(project.SourcePath)));
            return project;
        }

        private static string Reported(string name, Func<string> read)
        {
            try
            {
                var path = read();
                Diagnostics.Log("open project: " + name + " = " + (path == null ? "null" : Diagnostics.Path(path.TrimEnd('\\', '/'))));
                return path;
            }
            catch (Exception ex) { Diagnostics.Log("open project: " + name + " failed, " + ex.GetType().Name); return null; }
        }

        /// <summary>What a project check runs on: the open topic when it is in a project, else the project <paramref name="openProject"/> finds.</summary>
        public static IDocumentAdapter Current(IDocumentAdapter topic, Func<IDocumentAdapter> openProject)
        {
            return topic != null && For(topic.SourcePath) != null ? topic : openProject();
        }

        /// <summary>The project's .flprj file.</summary>
        public string SourcePath { get; private set; }
        public bool IsEditableTopic { get { return false; } }
        public TextView TextView { get { return TextView.None; } }
        public XmlDocument Document { get { return _empty; } }
        public string SelectionText { get { return ""; } }
        public IList<XmlNode> SelectionNodes { get { return new List<XmlNode>(); } }

        /// <summary>The variable's value in the project's variable set file. No topic or target overrides it here.</summary>
        public string VariableValue(string qualifiedName)
        {
            var dot = (qualifiedName ?? "").IndexOf('.');
            if (dot <= 0) return null;
            var name = qualifiedName.Substring(0, dot);
            Dictionary<string, string> values;
            if (!_variables.TryGetValue(name, out values)) _variables[name] = values = ReadVariables(name);
            string value;
            return values.TryGetValue(qualifiedName.Substring(dot + 1), out value) ? value : null;
        }

        private Dictionary<string, string> ReadVariables(string file)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                // The name comes from a topic: only a plain file name is read.
                if (file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return values;
                var path = Path.Combine(Path.Combine(_root, @"Project\VariableSets"), file + ".flvar");
                if (!File.Exists(path)) return values;
                foreach (XmlElement v in SafeXml.Load(path).GetElementsByTagName("Variable"))
                    values[v.GetAttribute("Name")] = v.InnerText.Trim();
            }
            catch (Exception ex) { Diagnostics.Log("variables: " + ex.GetType().Name); }
            return values;
        }

        public bool SelectText(XmlText run, int start, int length) { return false; }
        public bool SelectNode(XmlNode node) { return false; }
        public bool InsertVariable(string name) { return false; }
        public bool ReplaceSpan(XmlText run, int start, int length, string replacement) { return false; }
        public void ReplaceBlocks(string operationName, IList<XmlNode> oldNodes, IList<XmlNode> newNodes) { throw NoTopic(); }
        public void InsertBlocks(string operationName, XmlNode parent, int index, IList<XmlNode> newNodes) { throw NoTopic(); }
        public void Edit(string operationName, Action body) { throw NoTopic(); }
        public void ChangeDescription(string operationName, System.Action<FlareAI.Core.Editing.IHeadNodes> change) { throw NoTopic(); }

        private static InvalidOperationException NoTopic() { return new InvalidOperationException("No topic is open."); }
    }
}
