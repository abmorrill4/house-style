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
        /// keyed by path without regard to case. Called from the thread that lints, so an implementation moves to the
        /// editor's thread itself.
        /// </summary>
        IDictionary<string, string> Read(IList<string> paths);
    }
}
