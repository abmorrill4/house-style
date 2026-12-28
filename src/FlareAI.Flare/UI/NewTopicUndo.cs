using System;
using System.IO;
using FlareAI.Core.Editing;

namespace FlareAI.Flare.UI
{
    /// <summary>Undo after New Topic: removes the file unless it has changed, and says which happened.</summary>
    internal static class NewTopicUndo
    {
        public static bool Run(NewFile file, bool unsaved, Action close, out string message)
        {
            var name = Path.GetFileName(file.Path);
            var removed = file.Undo(unsaved, close);
            message = removed
                ? "Removed " + name + "."
                : name + " has changed since it was created, so it wasn't removed. Delete it in Content Explorer.";
            return removed;
        }
    }
}
