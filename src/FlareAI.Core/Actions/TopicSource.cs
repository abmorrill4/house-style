using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FlareAI.Core.Llm;
using FlareAI.Core.Style;

namespace FlareAI.Core.Actions
{
    /// <summary>
    /// What a new topic is written from: the pasted text and the added files, split into numbered paragraphs so each part of
    /// the draft can say where it came from. PDFs go to the model as they are and have no numbers.
    /// </summary>
    public sealed class TopicSource
    {
        /// <summary>The paragraphs, in order; paragraph n is at index n - 1.</summary>
        public List<string> Paragraphs { get; private set; }
        /// <summary>PDF files, sent ahead of the prompt.</summary>
        public List<LlmImage> Documents { get; private set; }

        public bool IsEmpty { get { return Paragraphs.Count == 0 && Documents.Count == 0; } }

        public static TopicSource From(string pasted, IEnumerable<NoteSource> files = null)
        {
            var source = new TopicSource { Paragraphs = new List<string>(), Documents = new List<LlmImage>() };
            source.Paragraphs.AddRange(Split(pasted));
            foreach (var f in files ?? new NoteSource[0])
            {
                if (f.Pdf != null) source.Documents.Add(new LlmImage { MediaType = "application/pdf", Base64 = Convert.ToBase64String(f.Pdf) });
                else source.Paragraphs.AddRange(Split(f.Text));
            }
            return source;
        }

        /// <summary>The paragraphs as the model sees them, each after its number.</summary>
        public string Numbered()
        {
            var sb = new StringBuilder();
            for (var i = 0; i < Paragraphs.Count; i++)
                // The closing tag ends the source in the prompt, so text can't close it early.
                sb.Append('[').Append(i + 1).Append("] ").Append(Regex.Replace(Paragraphs[i], "</(?=source)", "< /", RegexOptions.IgnoreCase)).Append("\n\n");
            if (Documents.Count > 0) sb.Append("The attached PDF files are also source material.\n");
            return sb.ToString().TrimEnd();
        }

        public string Text { get { return string.Join("\n", Paragraphs.ToArray()); } }

        // A block of many short lines is a transcript or a wrapped export: its lines are joined into paragraphs.
        private const int TranscriptLines = 15, ParagraphLength = 500, LongestParagraph = 1200;

        /// <summary>Text as paragraphs: split at blank lines; a list item or a line of its own stays one.</summary>
        internal static List<string> Split(string text)
        {
            var result = new List<string>();
            foreach (var block in Regex.Split((text ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), @"\n[ \t]*\n"))
            {
                var lines = block.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                if (lines.Count == 0) continue;
                if (lines.Count < TranscriptLines || lines.Average(l => l.Length) >= 120) { result.AddRange(lines); continue; }
                var p = new StringBuilder();
                foreach (var line in lines)
                {
                    if (p.Length > 0) p.Append(' ');
                    p.Append(line);
                    var ends = ".!?".IndexOf(line[line.Length - 1]) >= 0;
                    if (p.Length >= LongestParagraph || ends && p.Length >= ParagraphLength) { result.Add(p.ToString()); p.Length = 0; }
                }
                if (p.Length > 0) result.Add(p.ToString());
            }
            return result;
        }
    }
}
