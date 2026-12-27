using System;
using System.Collections.Generic;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>Where the writer has a file open as XML text, which can't be changed or selected through the plugin.</summary>
    public enum TextView
    {
        /// <summary>In the XML Editor, or not open.</summary>
        None,
        /// <summary>The topic's Text Editor view.</summary>
        TextEditor,
        /// <summary>Flare's Internal Text Editor.</summary>
        InternalTextEditor
    }

    /// <summary>
    /// The one refusal for a file open as text: the XML the plugin could write to is out of date, so a write would be lost
    /// or would replace what the writer typed.
    /// </summary>
    public static class TextViews
    {
        /// <summary>What the writer has to do first. <paramref name="goTo"/>: selecting text rather than changing it.</summary>
        public static string Refusal(TextView view, bool goTo = false)
        {
            return (view == TextView.TextEditor ? "Switch to the XML Editor" : "Close the file in the Internal Text Editor and open it in the XML Editor")
                   + (goTo ? " to go to this text." : " to change this.");
        }

        /// <summary>Throws the refusal when <paramref name="doc"/> is open as text. Call before anything that leads to a write.</summary>
        public static void RequireWritable(IDocumentAdapter doc)
        {
            var view = doc.TextView;
            if (view != TextView.None) throw new ChangeNotMadeException(Refusal(view));
        }
    }

    /// <summary>The node changes a topic's head takes.</summary>
    public interface IHeadNodes
    {
        void Remove(XmlElement node);
        void Replace(XmlElement old, XmlElement node);
        void Insert(XmlElement head, XmlElement node, int index);
    }

    /// <summary>Plain DOM changes, for an editor that needs nothing more than its document changed.</summary>
    public sealed class DomHeadNodes : IHeadNodes
    {
        public void Remove(XmlElement node) { node.ParentNode.RemoveChild(node); }
        public void Replace(XmlElement old, XmlElement node) { old.ParentNode.ReplaceChild(node, old); }
        public void Insert(XmlElement head, XmlElement node, int index) { head.InsertBefore(node, index < head.ChildNodes.Count ? head.ChildNodes[index] : null); }
    }

    /// <summary>
    /// Everything Core needs from the host editor. The Flare implementation wraps IDocument/ISelection;
    /// tests use FakeDocumentAdapter over a fixture file. No Flare types leak through this interface.
    /// </summary>
    public interface IDocumentAdapter
    {
        /// <summary>Absolute path of the open topic, or null.</summary>
        string SourcePath { get; }

        /// <summary>True when the active file is a Flare topic/snippet (XHTML with a body).</summary>
        bool IsEditableTopic { get; }

        /// <summary>
        /// Not <see cref="Editing.TextView.None"/> while the writer has the file open as text. <see cref="Document"/> may
        /// then be out of date, so nothing is written to it or selected in it.
        /// </summary>
        TextView TextView { get; }

        /// <summary>The topic DOM. Nodes returned by SelectionNodes belong to this document.</summary>
        XmlDocument Document { get; }

        /// <summary>Plain text of the current selection ("" when caret only).</summary>
        string SelectionText { get; }

        /// <summary>Nodes the selection spans (may be text nodes), in document order; empty when caret only.</summary>
        IList<XmlNode> SelectionNodes { get; }

        /// <summary>
        /// Replace <paramref name="oldNodes"/> (siblings, document order) with <paramref name="newNodes"/> as one
        /// undoable, track-changed operation. newNodes must already be imported into <see cref="Document"/>.
        /// </summary>
        void ReplaceBlocks(string operationName, IList<XmlNode> oldNodes, IList<XmlNode> newNodes);

        /// <summary>
        /// Insert <paramref name="newNodes"/> (already imported into <see cref="Document"/>) as new children of <paramref name="parent"/>
        /// starting at child index <paramref name="index"/>, as one undoable, track-changed operation. Callers check
        /// <see cref="NodeWrites.InsertRefusal"/> first and the Flare adapter refuses again.
        /// </summary>
        void InsertBlocks(string operationName, XmlNode parent, int index, IList<XmlNode> newNodes);

        /// <summary>Select a span of one text node in the editor so the author sees it. False if the editor could not.</summary>
        bool SelectText(XmlText run, int start, int length);

        /// <summary>Select one element (an image) in the editor so the author sees it. False if the editor could not.</summary>
        bool SelectNode(XmlNode node);

        /// <summary>
        /// Replaces the selection (or inserts at the caret) with the project variable "Set.Name", as one tracked, undoable
        /// change. False when the editor could not do it (nothing changed).
        /// </summary>
        bool InsertVariable(string name);

        /// <summary>Runs <paramref name="body"/> as one undoable operation (one Ctrl+Z), then refreshes the view.</summary>
        void Edit(string operationName, System.Action body);

        /// <summary>
        /// Replace Length chars at Start of one text node with Replacement as a word-level tracked change.
        /// Call inside <see cref="Edit"/>. False when the editor could not do it (nothing changed).
        /// </summary>
        bool ReplaceSpan(XmlText run, int start, int length, string replacement);

        /// <summary>
        /// Changes the description tags in the topic's head as one undoable operation, never tracked. Core calls it through
        /// <see cref="TopicDescription"/>, which decides the node changes; the editor makes each one its own way.
        /// </summary>
        void ChangeDescription(string operationName, Action<IHeadNodes> change);

        /// <summary>Current value of a project variable ("Set.Name"), or null if unknown.</summary>
        string VariableValue(string qualifiedName);
    }
}
