using System.Collections.Generic;
using System.Xml;

namespace FlareAI.Core.Editing
{
    /// <summary>
    /// What the writer sees in the topics and snippets open in the editor, saved or not. A project check reads these
    /// instead of the files.
    /// </summary>
    public interface IOpenTopics
    {
        /// <summary>
        /// A copy of each document among <paramref name="paths"/> that is open in the editor, keyed by path without regard
        /// to case. Called from the thread that lints, so an implementation moves to the editor's thread itself.
        /// </summary>
        IDictionary<string, XmlDocument> Read(IList<string> paths);
    }
}
