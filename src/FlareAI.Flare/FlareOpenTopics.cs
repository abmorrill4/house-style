using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using FlareAI.Core;
using FlareAI.Core.Editing;

namespace FlareAI.Flare
{
    /// <summary>
    /// What every editor open in Flare would save, active or not, read on Flare's UI thread so a project check can lint it
    /// on its worker thread while the writer keeps typing. It asks the editors, not the Plug-In API's documents: an
    /// IDocument keeps the XML from before the writer went to the Text Editor, and a file opened in the Internal Text
    /// Editor has no IDocument at all.
    /// </summary>
    internal sealed class FlareOpenTopics : IOpenTopics
    {
        private readonly Func<Control> _main;

        public FlareOpenTopics(Func<Control> main) { _main = main; }

        public IDictionary<string, string> Read(IList<string> paths)
        {
            var main = _main();
            if (main != null && main.InvokeRequired)
                return (IDictionary<string, string>)main.Invoke(new Func<IDictionary<string, string>>(() => Copy(main, paths)));
            return Copy(main, paths);
        }

        private static IDictionary<string, string> Copy(Control main, IList<string> paths)
        {
            var shown = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var root = main as B3.AppKit.Editor;
            if (root == null) return shown;
            var wanted = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            foreach (var editor in root.MainRootEditor.ContainedEditors)
            {
                try
                {
                    var url = editor.CurrentUrl;
                    if (url == null) continue;
                    var path = url.ToSystemUri().LocalPath;
                    if (!wanted.Contains(path)) continue;
                    // In the Text Editor view the text is in the split editor, and the XML view hasn't got it yet.
                    var view = editor.IsSplitViewEditorActive ? editor.SplitViewEditor : editor;
                    using (var saved = view.SaveToMemory(url))   // writes nothing to disk, and leaves the topic unsaved
                    using (var reader = new StreamReader(new MemoryStream(saved.ToArray()), true))
                        shown[path] = reader.ReadToEnd();
                }
                catch (Exception ex) { Diagnostics.Log("read open topic", ex); }   // that one is checked as saved
            }
            return shown;
        }
    }
}
