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

        public string Current
        {
            get
            {
                var stored = TopicDescription.Current(_doc.Document);
                return stored == null ? "This topic has no description." : Shown(stored);
            }
        }

        /// <summary>Text with its variables as the window shows them.</summary>
        public string Shown(string text) { return TopicDescription.Shown(text, _doc.VariableValue); }

        /// <summary>The window's text as the topic and the clipboard take it.</summary>
        public string Stored(string text) { return TopicDescription.Stored(text, _doc.VariableValue); }

        private bool Has { get { return TopicDescription.Current(_doc.Document) != null; } }

        public string WriteLabel { get { return Has ? "Change" : "Add to Topic"; } }

        public string WriteTip { get { return Has ? "Replace the current description with this one." : "Write this description into the topic."; } }

        public bool CanWrite(string text) { return TopicDescription.Problem(Stored(text), _doc.VariableValue) == null; }

        /// <summary>The line under the box.</summary>
        public string Count(string text)
        {
            text = Stored(text);
            var problem = TopicDescription.Problem(text, _doc.VariableValue);
            var length = TopicDescription.Length(text, _doc.VariableValue);
            var line = length + " of " + TopicDescription.Limit + " characters";
            var uncounted = TopicDescription.Uncounted(text, _doc.VariableValue);
            if (uncounted.Count > 0) line += ", not counting " + string.Join(", ", uncounted.ToArray());
            if (problem != null) return line + ". " + problem;
            var over = length - TopicDescription.Limit;
            // Allowed, so it is said and the write button stays on.
            return over > 0 ? line + ", " + over + " over. Search engines may cut it off." : line;
        }

        /// <summary>Writes the description and returns what to tell the writer.</summary>
        public string Write(string text)
        {
            var had = TopicDescription.Snapshot(_doc.Document);
            TopicDescription.Write(_doc, Stored(text), _operation);
            if (!CanPutBack) _before = had;
            CanPutBack = true;
            var said = "The description is in the topic. Save the topic to see it in Properties.";
            return TopicDescription.KeepsSeveral(_doc.Document) ? said + " This topic has more than one description, and only one of them was changed." : said;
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
