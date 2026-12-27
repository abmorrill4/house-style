using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// What Topic Metadata's description section shows and does, kept apart from the window: the current description, the
    /// write button's wording, the character count, and what Put Back returns the topic to.
    /// </summary>
    public sealed class DescriptionEditor
    {
        private readonly IDocumentAdapter _doc;
        private readonly string _operation;
        private IList<KeyValuePair<int, XmlElement>> _before;   // the tags there before the first write from this window

        public DescriptionEditor(IDocumentAdapter doc, string operationName) { _doc = doc; _operation = operationName; }

        public bool CanPutBack { get; private set; }

        public string Current { get { return TopicDescription.Current(_doc.Document) ?? "This topic has no description."; } }

        private bool Has { get { return TopicDescription.Current(_doc.Document) != null; } }

        public string WriteLabel { get { return Has ? "Change" : "Add to Topic"; } }

        public string WriteTip { get { return Has ? "Replace the current description with this one." : "Write this description into the topic."; } }

        public bool CanWrite(string text) { return TopicDescription.Problem(text, _doc.VariableValue) == null; }

        /// <summary>The line under the box.</summary>
        public string Count(string text)
        {
            var problem = TopicDescription.Problem(text, _doc.VariableValue);
            var line = TopicDescription.Length(text, _doc.VariableValue) + " of " + TopicDescription.Limit + " characters";
            var uncounted = TopicDescription.Uncounted(text, _doc.VariableValue);
            if (uncounted.Count > 0) line += ", not counting " + string.Join(", ", uncounted.ToArray());
            return line + (problem == null ? "" : ". " + problem);
        }

        /// <summary>Writes the description and returns what to tell the writer.</summary>
        public string Write(string text)
        {
            var had = TopicDescription.Snapshot(_doc.Document);
            TopicDescription.Write(_doc, text, _operation);
            if (!CanPutBack) _before = had;
            CanPutBack = true;
            return "The description is in the topic. Save the topic to see it in Properties.";
        }

        public string PutBack()
        {
            TopicDescription.PutBack(_doc, _before, _operation);
            CanPutBack = false;
            return _before.All(kv => kv.Value.GetAttribute("content").Trim().Length == 0) ? "The description is removed. Save the topic to keep the change."
                                   : "The old description is back. Save the topic to keep the change.";
        }
    }
}
