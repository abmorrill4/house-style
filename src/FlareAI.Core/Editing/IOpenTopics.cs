using System.Collections.Generic;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// What the writer sees in the topics and snippets open in the editor, saved or not. A project check reads these
    /// instead of the files.
    /// </summary>
    public interface IOpenTopics
    {
        /// <summary>
        /// The XML of each file among <paramref name="paths"/> that is open in the editor, as saving it now would write it,
        /// keyed by path without regard to case. The value is null for an open file the editor couldn't give. Called from
        /// the thread that lints, so an implementation moves to the editor's thread itself.
        /// </summary>
        IDictionary<string, string> Read(IList<string> paths);
    }

    /// <summary>One editor's copy of an open file. A file can be open in the XML Editor and the Internal Text Editor at once.</summary>
    public sealed class OpenCopy
    {
        /// <summary>The XML a save would write now, or null when the editor couldn't give it.</summary>
        public string Xml { get; set; }
        /// <summary>The editor has changes that aren't saved.</summary>
        public bool Unsaved { get; set; }
        /// <summary>The copy is in Flare's Internal Text Editor.</summary>
        public bool InternalTextEditor { get; set; }

        /// <summary>
        /// The copy to check. Unsaved changes are what the writer is working on, so they win over a saved copy. When both
        /// have them, the Internal Text Editor's copy wins: nothing listed from that file is changed by House Style.
        /// </summary>
        public static OpenCopy Prefer(OpenCopy first, OpenCopy second)
        {
            if (first.Unsaved != second.Unsaved) return first.Unsaved ? first : second;
            return second.InternalTextEditor && !first.InternalTextEditor ? second : first;
        }
    }
}
