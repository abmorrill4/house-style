using System;
using System.IO;
using FlareAI.Core;
using FlareAI.Core.Style;

namespace FlareAI.Flare.UI
{
    /// <summary>Reading a file the writer adds as material for the AI: notes for the style guide, or the source of a new topic.</summary>
    internal static class SourceFiles
    {
        public const string Filter = "Documents|*.docx;*.xlsx;*.csv;*.pptx;*.odt;*.rtf;*.txt;*.md;*.htm;*.html;*.pdf|All files|*.*";

        /// <summary>The file's text, or its bytes for a PDF; null with the reason when it can't be used. Call it off the UI thread.</summary>
        public static NoteSource Read(string file, string logAs, string task, out string problem)
        {
            problem = null;
            var name = Path.GetFileName(file);
            try
            {
                var pdf = NoteText.ReadPdf(file);
                if (pdf == null) return new NoteSource { Name = name, Text = NoteText.ReadFile(file) };
                var noPdf = FlareAI.Core.Llm.LlmClientFactory.PdfProblem(FlareAI.Core.Settings.PluginSettings.Load(),
                    FlareAI.Core.Actions.Team.Current == null ? null : FlareAI.Core.Actions.Team.Current.GuideRoot, task);
                if (noPdf == null) return new NoteSource { Name = name, Pdf = pdf };
                problem = name + ": " + noPdf.Message;
            }
            catch (Exception ex)
            {
                Diagnostics.Log(logAs, ex);
                problem = name + ": " + Problem(ex);
            }
            return null;
        }

        public static string Problem(Exception ex)
        {
            if (ex is IOException && !(ex is FileNotFoundException) && !(ex is DirectoryNotFoundException) && !(ex is InvalidDataException))
            {
                var code = System.Runtime.InteropServices.Marshal.GetHRForException(ex) & 0xFFFF;
                if (code == 32 || code == 33) return "This file is open in another program (Word, for example) and can't be read. Close it there, or save a copy and load that.";
            }
            if (ex is UnauthorizedAccessException) return "House Style isn't allowed to read that file. Pick another file, or check its permissions.";
            return "House Style couldn't read that file. " + ex.Message;
        }
    }
}
