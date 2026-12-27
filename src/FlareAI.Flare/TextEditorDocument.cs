using System;
using System.Collections.Generic;
using System.Xml;
using FlareAI.Core.Editing;

namespace FlareAI.Flare
{
    /// <summary>
    /// A file open only in the Internal Text Editor. Flare gives the plugin no document for it, so this stands in to say
    /// why it can't be changed. It holds no XML, and nothing is written or selected through it.
    /// </summary>
    internal sealed class TextEditorDocument : IDocumentAdapter
    {
        public TextEditorDocument(string path, TextView view) { SourcePath = path; TextView = view; }

        public string SourcePath { get; private set; }
        public TextView TextView { get; private set; }
        public bool IsEditableTopic { get { return false; } }
        public XmlDocument Document { get { return new XmlDocument(); } }
        public string SelectionText { get { return ""; } }
        public IList<XmlNode> SelectionNodes { get { return new List<XmlNode>(); } }
        public void ReplaceBlocks(string operationName, IList<XmlNode> oldNodes, IList<XmlNode> newNodes) { throw Refused(); }
        public void InsertBlocks(string operationName, XmlNode parent, int index, IList<XmlNode> newNodes) { throw Refused(); }
        public bool SelectText(XmlText run, int start, int length) { return false; }
        public bool SelectNode(XmlNode node) { return false; }
        public bool InsertVariable(string name) { return false; }
        public void Edit(string operationName, Action body) { throw Refused(); }
        public void ChangeDescription(string operationName, System.Action<FlareAI.Core.Editing.IHeadNodes> change) { throw Refused(); }
        public bool ReplaceSpan(XmlText run, int start, int length, string replacement) { return false; }
        public string VariableValue(string qualifiedName) { return null; }

        private static InvalidOperationException Refused() { return new InvalidOperationException("Open the file in the XML Editor to change it."); }
    }
}
