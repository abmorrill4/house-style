using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using B3.PluginAPIKit;
using FlareAI.Core;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;

namespace FlareAI.Flare
{
    /// <summary>
    /// Thin wrapper over Flare's IDocument/ISelection. Holds no logic beyond marshalling.
    /// Note: GetXmlDocument() is fetched once per adapter instance so the nodes we pick and the nodes we
    /// replace come from the same DOM object (unknown whether Flare returns a live DOM or a copy — see PLAN.md).
    /// </summary>
    public sealed class FlareDocumentAdapter : IDocumentAdapter
    {
        private readonly IDocument _doc;
        private XmlDocument _xml;

        public FlareDocumentAdapter(IDocument doc) { _doc = doc; }

        /// <summary>
        /// Inserts a variable at the caret by running Flare's own Insert Variable command on the editor control, so Flare
        /// itself records it as one tracked, undoable change. Reflection: the types are public but not in the plugin API.
        /// </summary>
        public bool InsertVariable(string name)
        {
            if (TextView != TextView.None) return false;
            string error;
            if (TryInsertVariable(name, out error)) return true;
            Diagnostics.Log("InsertVariable: " + error);
            return false;
        }

        public bool TryInsertVariable(string name, out string error)
        {
            error = null;
            try
            {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var field = _doc.GetType().GetField("mBoxView", flags);
                var box = field == null ? null : field.GetValue(_doc);
                if (box == null) { error = "the editor control was not found"; return false; }
                Type Find(string n) { foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { var t = a.GetType(n, false); if (t != null) return t; } return null; }
                var routerType = Find("B3.AppKit.CommandRouter");
                var cmdType = Find("B3.XmlTextApi.TextVariableInsertCommand");
                if (routerType == null || cmdType == null) { error = "Flare's variable command was not found"; return false; }
                var sharedProp = routerType.GetProperty("Shared", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                var router = sharedProp != null ? sharedProp.GetValue(null, null) : routerType.GetField("Shared", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public).GetValue(null);
                var cmd = Activator.CreateInstance(cmdType, new object[] { name });
                System.Reflection.MethodInfo try4 = null;
                foreach (var m in routerType.GetMethods()) if (m.Name == "TryInvoke" && m.GetParameters().Length == 4) try4 = m;
                if (try4 == null) { error = "TryInvoke not found"; return false; }
                var tracking = box.GetType().GetProperty("TrackChanges", flags);
                var was = tracking == null ? null : tracking.GetValue(box, null);
                if (tracking == null || !tracking.CanWrite) { error = "tracking could not be turned on"; return false; }
                try
                {
                    tracking.SetValue(box, true, null);
                    var ok = try4.Invoke(router, new object[] { box, null, cmd, name });
                    return !(ok is bool) || (bool)ok;
                }
                finally { try { tracking.SetValue(box, was, null); } catch (Exception) { } }
            }
            catch (Exception ex) { error = ex.GetBaseException().Message; return false; }
        }

        /// <summary>True when the plugin opened this file (it wasn't open in Flare before): bulk edits save and close it.</summary>
        public bool OpenedByPlugin { get; set; }

        /// <summary>
        /// Saves (tracked changes stay tracked: Review &gt; Reject still works) and closes the editor. Bulk edits across a
        /// project must not leave one tab per file open: past ~100 tabs Windows runs out of window handles and Flare crashes.
        /// Throws, and leaves the editor open, when changes made here aren't in the file: closing would lose them, or have Flare
        /// ask whether to save. Save's answer isn't enough: it is true after Flare's own "Failed to write file" message.
        /// </summary>
        public void SaveAndClose()
        {
            var path = SourcePath;
            FlareAI.Core.Editing.SelfSaves.Mark(path);   // the check-on-save notice is for the writer's own saves
            var before = FileStamp(path);
            var saved = _doc.Save();
            if (_changed && (!saved || !WasWritten(path, before))) throw new IOException("Flare couldn't save " + Path.GetFileName(path ?? "the topic") + ".");
            _doc.Close();
        }

        /// <summary>The file is there and isn't as it was before the save, and Flare has nothing left to save.</summary>
        private bool WasWritten(string path, string before)
        {
            var now = FileStamp(path);
            if (now == null || now == before) return false;
            try { return !HasUnsavedChanges(path); }
            catch (Exception ex) { Diagnostics.Log("unsaved changes in " + path, ex); return true; }   // the file itself says it was written
        }

        /// <summary>When the file was last written and its size, which can be read while another program holds it. Null when there is no file.</summary>
        private static string FileStamp(string path)
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists ? file.LastWriteTimeUtc.Ticks + " " + file.Length : null;
            }
            catch (Exception ex) { Diagnostics.Log("file stamp of " + path, ex); return null; }
        }

        /// <summary>Whether Flare itself still counts unsaved changes in a file. Tests put their own answer here.</summary>
        internal Func<string, bool> HasUnsavedChanges { get; set; } = path => MainWindow != null && new FlareOpenTopics(MainWindow).IsUnsaved(path);

        /// <summary>A change was made through this adapter, so there is something to lose if a save fails.</summary>
        private bool _changed;

        /// <summary>Closes the editor without saving: for a topic that has no unsaved changes.</summary>
        public void Close() { _doc.Close(); }

        /// <summary>Saves as the writer's Ctrl+S does: not marked as the plugin's own save, so check-on-save runs (E2E hook only).</summary>
        internal bool SaveAsWriter() { return _doc.Save(); }

        public string SourcePath
        {
            get { try { return _doc == null ? null : _doc.GetSourceUrl(); } catch (Exception) { return null; } }
        }

        /// <summary>Flare's main window, set when the plugin starts: where the open editors are listed.</summary>
        internal static Func<System.Windows.Forms.Control> MainWindow { get; set; }

        /// <summary>Read from Flare's editors: IDocument keeps the XML from before the writer went to the Text Editor.</summary>
        public TextView TextView
        {
            get
            {
                var main = MainWindow == null ? null : MainWindow();
                // Lint reads this from its worker thread, and Flare's editors answer on their own thread only.
                if (main != null && main.InvokeRequired) return (TextView)main.Invoke(new Func<TextView>(() => ViewNow(main)));
                return ViewNow(main);
            }
        }

        private TextView ViewNow(System.Windows.Forms.Control main)
        {
            var view = main == null ? TextView.None : FlareOpenTopics.ViewOf(main, SourcePath);
            return view == TextView.None && _doc != null && _doc.CurrentEditorView == EditorView.Text ? TextView.TextEditor : view;
        }

        public bool IsEditableTopic
        {
            get
            {
                if (_doc == null) return false;
                var p = SourcePath ?? "";
                var ext = Path.GetExtension(p).ToLowerInvariant();
                if (ext != ".htm" && ext != ".html" && ext != ".flsnp") return false;
                return BlockSelector.FindBody(Document) != null;
            }
        }

        public XmlDocument Document
        {
            get
            {
                if (_xml == null) _xml = _doc.GetXmlDocument();
                return _xml;
            }
        }

        public string SelectionText
        {
            get { try { return _doc.Selection != null ? (_doc.Selection.GetText() ?? "") : ""; } catch (Exception) { return ""; } }
        }

        public IList<XmlNode> SelectionNodes
        {
            get
            {
                try
                {
                    var sel = _doc.Selection;
                    if (sel == null) return new List<XmlNode>();
                    var list = sel.GetXmlNodeList();
                    return list ?? new List<XmlNode>();
                }
                catch (Exception) { return new List<XmlNode>(); }
            }
        }

        public void ReplaceBlocks(string operationName, IList<XmlNode> oldNodes, IList<XmlNode> newNodes)
        {
            TextViews.RequireWritable(this);   // every write in this class starts here, whatever command asked for it
            if (oldNodes == null || oldNodes.Count == 0) throw new InvalidOperationException("Nothing to replace.");
            // Last line of defence (callers check first): never a node operation Flare 22 can't take (flare-api-notes.md).
            var refusal = NodeWrites.Refusal(oldNodes, newNodes ?? new List<XmlNode>());
            if (refusal != null) throw new InvalidOperationException(refusal);
            _doc.StartOperation(operationName);
            _changed = true;
            try
            {
                // Replace the first old block with the first new one, insert the remaining new blocks after it,
                // then remove any remaining old blocks. Every step is a tracked change.
                var parent = oldNodes[0].ParentNode;
                var anchor = oldNodes[0];
                var anchorIndex = IndexOf(parent, anchor);

                if (newNodes.Count > 0)
                {
                    _doc.ReplaceDocumentNode(anchor, newNodes[0], true);
                    for (var i = 1; i < newNodes.Count; i++)
                        _doc.InsertDocumentNode(parent, newNodes[i], anchorIndex + i, true);
                }
                else
                {
                    _doc.RemoveDocumentNode(anchor, true);
                }
                for (var i = 1; i < oldNodes.Count; i++)
                    _doc.RemoveDocumentNode(oldNodes[i], true);
            }
            finally
            {
                _doc.EndOperation();
                try { _doc.UpdateView(); } catch (Exception) { }
            }
        }

        public void InsertBlocks(string operationName, XmlNode parent, int index, IList<XmlNode> newNodes)
        {
            TextViews.RequireWritable(this);
            var refusal = NodeWrites.InsertRefusal(newNodes);
            if (refusal != null) throw new InvalidOperationException(refusal);
            _doc.StartOperation(operationName);
            try
            {
                for (var i = 0; i < newNodes.Count; i++) _doc.InsertDocumentNode(parent, newNodes[i], index + i, true);
            }
            finally
            {
                _doc.EndOperation();
                try { _doc.UpdateView(); } catch (Exception) { }
            }
        }

        /// <summary>
        /// Untracked on purpose: Flare's Next Change, Accept All and Reject All don't see a tracked change in the head, and
        /// Properties hides it, so a later add would write a second tag (flare-api-notes.md, "Topic descriptions").
        /// </summary>
        public void ChangeDescription(string operationName, Action<IHeadNodes> change)
        {
            TextViews.RequireWritable(this);
            if (TopicDescription.Head(Document) == null) throw new InvalidOperationException("The topic has no head element.");
            _doc.StartOperation(operationName);
            try { change(new HeadNodes(_doc)); }
            finally
            {
                _doc.EndOperation();
                try { _doc.UpdateView(); } catch (Exception) { }
            }
        }

        private sealed class HeadNodes : IHeadNodes
        {
            private readonly IDocument _editor;
            public HeadNodes(IDocument editor) { _editor = editor; }
            public void Remove(XmlElement node) { _editor.RemoveDocumentNode(node, false); }
            public void Replace(XmlElement old, XmlElement node) { _editor.ReplaceDocumentNode(old, node, false); }
            public void Insert(XmlElement head, XmlElement node, int index) { _editor.InsertDocumentNode(head, node, index, false); }
        }

        /// <summary>For the E2E hook only: the same tracked insert without the refusal, to show that a refused insert really does crash Flare.</summary>
        internal void E2EInsertRaw(XmlNode parent, int index, IList<XmlNode> newNodes)
        {
            _doc.StartOperation("E2E raw insert");
            try { for (var i = 0; i < newNodes.Count; i++) _doc.InsertDocumentNode(parent, newNodes[i], index + i, true); }
            finally { _doc.EndOperation(); try { _doc.UpdateView(); } catch (Exception) { } }
        }

        /// <summary>For the E2E hook: what Flare reports for the caret, so a test can see how to find the paragraph it is in.</summary>
        internal object E2ECaret()
        {
            var nodes = SelectionNodes;
            var list = new List<object>();
            foreach (var n in nodes)
                list.Add(new { type = n.NodeType.ToString(), name = n.Name, parent = n.ParentNode == null ? null : n.ParentNode.Name, text = n.InnerText.Length > 60 ? n.InnerText.Substring(0, 60) : n.InnerText });
            return new { selected = SelectionText, nodes = list };
        }

        public bool SelectText(XmlText run, int start, int length)
        {
            try
            {
                if (run.ParentNode == null || start < 0 || start + length > run.Value.Length) return false;
                var occurrence = TextSearch.Occurrence(run.Value, ref start, ref length);
                var target = run.Value.Substring(start, length);
                // Put the caret at the start of the run's own element, then search until the selection is the wanted match
                // inside this run. Select(element) selects the whole element and Select(string) goes on from the end of a
                // selection, so the selection is collapsed first. If that misses, TextSearch starts again from the top (#550).
                // A paragraph that starts with a variable and holds a tracked change gives no selection to collapse (Flare 22
                // throws): the search then starts at the top of the topic.
                _doc.Select(run.ParentNode);
                try { _doc.Selection.SetSelectionLength(0); }
                catch (NullReferenceException) { _doc.SetCursorPosition(0); }
                var found = TextSearch.Select(() =>
                {
                    _doc.Select(target);
                    var sel = _doc.Selection;
                    if (sel == null || sel.GetText() != target) return SearchHit.Nothing;
                    var nodes = sel.GetXmlNodeList();
                    return nodes != null && nodes.Contains(run) ? SearchHit.InRun : SearchHit.Elsewhere;
                }, () =>
                {
                    _doc.Selection.SetSelectionLength(0);
                    _doc.SetCursorPosition(0);
                }, () => _doc.GetCursorPosition(), occurrence);
                if (found) PluginSelection.Remember(SourcePath, target);
                else Diagnostics.Log("SelectText: Flare's search didn't reach the text");
                return found;
            }
            catch (Exception ex)
            {
                Diagnostics.Log("SelectText", ex);
                return false;
            }
        }

        /// <summary>
        /// Select an image. <c>Select(XmlNode)</c> doesn't select one (verified Flare 22), and in Flare's text positions an image takes
        /// no room, so a selection can't hold only the image. This finds the text beside the image with <see cref="SelectText"/>, which
        /// leaves Flare's position at that text, works out where the image is, and tries selections there (see <see cref="ImageSelection"/>)
        /// until Flare reports the image among the selected nodes.
        /// </summary>
        public bool SelectNode(XmlNode node)
        {
            try
            {
                if (node == null || node.ParentNode == null) return false;
                var next = ImageSelection.NeighborRun(Document, node, true);
                var previous = ImageSelection.NeighborRun(Document, node, false);
                if (next == null && previous == null)
                {
                    _doc.Select(node.ParentNode);
                    return SelectedImage(node);
                }
                _doc.Select(node.ParentNode);   // the caret goes to the start of the paragraph, so the search below finds the text after it first
                int s, l;
                if (previous != null && next != null)
                {
                    // An image alone in its paragraph doesn't move the caret: start from the text before it.
                    int ps, pl;
                    TextRuns.UniqueSpan(previous.Value, Math.Max(0, previous.Value.Length - 40), Math.Min(previous.Value.Length, 40), out ps, out pl);
                    SelectText(previous, ps, pl);
                }
                int at;   // where the image is, in Flare's text positions
                if (next != null)
                {
                    TextRuns.UniqueSpan(next.Value, 0, Math.Min(next.Value.Length, 40), out s, out l);
                    if (!SelectText(next, s, l)) return false;
                    at = _doc.GetCursorPosition() - s;
                }
                else
                {
                    TextRuns.UniqueSpan(previous.Value, Math.Max(0, previous.Value.Length - 40), Math.Min(previous.Value.Length, 40), out s, out l);
                    if (!SelectText(previous, s, l)) return false;
                    at = _doc.GetCursorPosition() - s + previous.Value.Length;
                }
                // Flare reports no image for a selection when nothing is before it, or nothing after it (an image first or last in the
                // topic). The text beside the image is as close as a selection gets, so select that.
                return ImageSelection.Select(ImageSelection.Candidates(previous != null, next != null, at), (start, length) =>
                {
                    _doc.SetCursorPosition(start);
                    _doc.Selection.SetSelectionLength(length);
                    return SelectedImage(node);
                }, () =>
                {
                    int bs, bl;
                    var run = next ?? previous;
                    // The tries moved the caret: start the search for the text again as the first time.
                    _doc.Select(node.ParentNode);
                    if (next != null) TextRuns.UniqueSpan(next.Value, 0, Math.Min(next.Value.Length, 40), out bs, out bl);
                    else TextRuns.UniqueSpan(previous.Value, Math.Max(0, previous.Value.Length - 40), Math.Min(previous.Value.Length, 40), out bs, out bl);
                    return SelectText(run, bs, bl);
                }) != ImageSelection.Result.None;
            }
            catch (Exception ex)
            {
                Diagnostics.Log("SelectNode", ex);
                return false;
            }
        }

        /// <summary>True when Flare lists the image among the selected nodes. Flare may hand back its own copy of the element, so the same file counts too.</summary>
        private bool SelectedImage(XmlNode node)
        {
            var sel = _doc.Selection;
            var nodes = sel == null ? null : sel.GetXmlNodeList();
            if (nodes == null) return false;
            var src = node is XmlElement ? ((XmlElement)node).GetAttribute("src") : null;
            foreach (var n in nodes)
            {
                if (n == node) return true;
                var e = n as XmlElement;
                if (e != null && e.LocalName == node.LocalName && e.GetAttribute("src") == src) return true;
            }
            return false;
        }

        public void Edit(string operationName, Action body)
        {
            TextViews.RequireWritable(this);
            _doc.StartOperation(operationName);
            try { body(); }
            finally
            {
                _doc.EndOperation();
                RemoveSelectionMarkers();
                try { _doc.UpdateView(); } catch (Exception) { }
            }
        }

        /// <summary>
        /// Native word-level tracked change: select the span and type over it with track changes on, the same
        /// path as an author typing. (Flare's node API can't do sub-element tracked edits that also redo cleanly.)
        /// </summary>
        public bool ReplaceSpan(XmlText run, int start, int length, string replacement)
        {
            if (TextView != TextView.None) return false;
            // SelectText widens a span only when its matches overlap; the extra characters are re-typed unchanged.
            var text = run.Value;
            int s = start, l = length;
            TextSearch.Occurrence(text, ref s, ref l);
            replacement = text.Substring(s, start - s) + replacement + text.Substring(start + length, s + l - start - length);
            if (s == 0 && TextRuns.SplitsBlockAtStart(run))
            {
                Diagnostics.Log("ReplaceSpan: not made, Flare would split the paragraph at this place");
                return false;
            }
            if (!SelectText(run, start, length)) return false;
            var sel = _doc.Selection;
            var wasTracking = sel.TrackChange;
            try
            {
                sel.TrackChange = true;
                var made = sel.ReplaceText(replacement);
                _changed |= made;
                return made;
            }
            catch (Exception ex)
            {
                Diagnostics.Log("ReplaceSpan", ex);
                return false;
            }
            finally
            {
                try { sel.TrackChange = wasTracking; } catch (Exception) { }
                RemoveSelectionMarkers();
            }
        }

        public string VariableValue(string qualifiedName)
        {
            try
            {
                var dot = qualifiedName.IndexOf('.');
                if (dot <= 0) return null;
                return _doc.LookupVariableValue(qualifiedName.Substring(0, dot), qualifiedName.Substring(dot + 1));
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Flare 22's ISelection leaves internal &lt;SelectionMarker/&gt; (and Start/End) elements in the DOM after
        /// ReplaceText; they would be saved into the topic and confuse the next selection. Remove them untracked.
        /// </summary>
        private void RemoveSelectionMarkers()
        {
            var markers = new List<XmlNode>();
            foreach (var name in new[] { "SelectionMarker", "SelectionStartMarker", "SelectionEndMarker" })
                foreach (XmlNode m in Document.GetElementsByTagName(name)) markers.Add(m);
            foreach (var m in markers)
            {
                if (m.ParentNode == null) continue;
                try { _doc.RemoveDocumentNode(m, false); }
                catch (Exception ex) { Diagnostics.Log("RemoveSelectionMarkers", ex); }
            }
        }

        private static int IndexOf(XmlNode parent, XmlNode child)
        {
            var i = 0;
            for (var n = parent.FirstChild; n != null; n = n.NextSibling, i++)
                if (n == child) return i;
            return -1;
        }
    }
}
