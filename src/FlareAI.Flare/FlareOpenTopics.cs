using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        private readonly Control _main;

        /// <summary>Call on Flare's UI thread: the main window is asked for here, never from the thread that lints.</summary>
        public FlareOpenTopics(Func<Control> main) { _main = main(); }

        public IDictionary<string, string> Read(IList<string> paths)
        {
            if (_main != null && _main.InvokeRequired)
                return (IDictionary<string, string>)_main.Invoke(new Func<IDictionary<string, string>>(() => Copy(_main, paths)));
            return Copy(_main, paths);
        }

        /// <summary>Whether an editor holds changes to the file that aren't saved. Call on Flare's UI thread.</summary>
        public bool IsUnsaved(string path)
        {
            var root = _main as B3.AppKit.Editor;
            if (root == null) return false;
            foreach (var editor in Editors(root))
            {
                try
                {
                    if (!string.Equals(PathOf(editor), path, StringComparison.OrdinalIgnoreCase)) continue;
                    var view = editor.IsSplitViewEditorActive ? editor.SplitViewEditor : editor;
                    if (editor.Modified != 0 || view.Modified != 0) return true;
                }
                catch (Exception ex) { Diagnostics.Log("unsaved changes", ex); }   // one tab that can't be read says nothing about the others
            }
            return false;
        }

        /// <summary>Whether the writer has the file open as text, in a topic's Text Editor view or in the Internal Text Editor.</summary>
        public static TextView ViewOf(Control main, string path)
        {
            var view = TextView.None;
            var root = main as B3.AppKit.Editor;
            if (root == null || path == null) return view;
            foreach (var editor in Editors(root))
            {
                try
                {
                    if (!string.Equals(PathOf(editor), path, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsInternalTextEditor(editor)) return TextView.InternalTextEditor;
                    if (editor.IsSplitViewEditorActive) view = TextView.TextEditor;
                }
                catch (Exception ex) { Diagnostics.Log("editor view", ex); }
            }
            return view;
        }

        /// <summary>Every open editor, without the text halves that belong to another editor's split view.</summary>
        private static IList<B3.AppKit.Editor> Editors(B3.AppKit.Editor root)
        {
            var all = root.MainRootEditor.ContainedEditors.ToList();
            var halves = new List<B3.AppKit.Editor>();
            foreach (var editor in all)
                try { if (editor.SplitViewEditor != null) halves.Add(editor.SplitViewEditor); }
                catch (Exception ex) { Diagnostics.Log("split view", ex); }
            return all.Where(e => !halves.Contains(e)).ToList();
        }

        private static string PathOf(B3.AppKit.Editor editor)
        {
            var url = editor.CurrentUrl;
            return url == null ? null : url.ToSystemUri().LocalPath;
        }

        // Flare's code editor, matched by name so the plugin needs no reference to its assembly.
        private static bool IsInternalTextEditor(B3.AppKit.Editor editor)
        {
            for (var type = editor.GetType(); type != null; type = type.BaseType)
                if (type.FullName == "B3.CodeEditorKit.CodeEditor") return true;
            return false;
        }

        private static IDictionary<string, string> Copy(Control main, IList<string> paths)
        {
            var copies = new Dictionary<string, OpenCopy>(StringComparer.OrdinalIgnoreCase);
            var root = main as B3.AppKit.Editor;
            if (root != null)
            {
                var wanted = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
                foreach (var editor in Editors(root))
                {
                    var copy = new OpenCopy();
                    string path = null;
                    try
                    {
                        path = PathOf(editor);
                        if (path == null || !wanted.Contains(path)) continue;
                        copy.InternalTextEditor = IsInternalTextEditor(editor);
                        // In the Text Editor view the text is in the split editor, and the XML view hasn't got it yet.
                        var view = editor.IsSplitViewEditorActive ? editor.SplitViewEditor : editor;
                        copy.Unsaved = editor.Modified != 0 || view.Modified != 0;   // Flare counts the changes since the last save
                        using (var saved = view.SaveToMemory(editor.CurrentUrl))   // writes nothing to disk, and leaves the topic unsaved
                        using (var reader = new StreamReader(new MemoryStream(saved.ToArray()), true))
                            copy.Xml = reader.ReadToEnd();
                    }
                    catch (Exception ex)
                    {
                        Diagnostics.Log("read open topic", ex);   // left without XML: the check says it used the saved file
                        if (path == null) continue;
                    }
                    OpenCopy other;
                    copies[path] = copies.TryGetValue(path, out other) ? OpenCopy.Prefer(other, copy) : copy;
                }
            }
            return copies.ToDictionary(c => c.Key, c => c.Value.Xml, StringComparer.OrdinalIgnoreCase);
        }
    }
}
