using System;

namespace FlareAI.Core.Editing
{
    /// <summary>A change House Style didn't make. The message is written for the writer and is safe to show.</summary>
    public sealed class ChangeNotMadeException : InvalidOperationException
    {
        public ChangeNotMadeException(string message) : base(message) { }
    }
}
