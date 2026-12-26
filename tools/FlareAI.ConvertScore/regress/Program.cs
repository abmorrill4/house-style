using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Style;

namespace Regress
{
    /// <summary>Regress styleguide teamGuide out.txt input... Each input is a folder of topics or a file of sentences.</summary>
    internal static class Program
    {
        private static readonly string[] Blocks = { "p", "li", "td", "th", "h1", "h2", "h3", "h4", "h5", "h6", "dt", "dd" };

        private static int Main(string[] args)
        {
            var style = new StyleEngine(new[] { Path.GetFullPath(args[1]) }, Path.GetFullPath(args[0]));
            var output = new StringBuilder();
            foreach (var input in args.Skip(3))
            {
                var files = File.Exists(input) ? new[] { input }
                    : Directory.GetFiles(input, "*.htm", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToArray();
                foreach (var file in files)
                {
                    var lines = File.Exists(input) ? File.ReadAllLines(file).Where(l => !l.StartsWith("#")).ToList() : Lines(file);
                    if (lines.Count == 0) continue;
                    var name = File.Exists(input) ? Path.GetFileName(file) : file.Substring(input.Length).Replace('\\', '/');
                    foreach (var h in style.Lint(lines, new List<int>(), null))
                        output.Append(name).Append('\t').Append(h.Index).Append('\t').Append(h.Start).Append('\t').Append(h.Length).Append('\t')
                              .Append(Flat(h.Match)).Append('\t').Append(h.Replacement == null ? "(none)" : Flat(h.Replacement)).Append('\t')
                              .Append(h.RuleId).Append('\t').Append(Flat(lines[h.Index])).Append('\n');
                }
            }
            File.WriteAllText(args[2], output.ToString(), new UTF8Encoding(false));
            return 0;
        }

        private static string Flat(string s) { return Regex.Replace(s ?? "", @"\s", " "); }

        /// <summary>The text of each block that holds no other block.</summary>
        private static List<string> Lines(string file)
        {
            var doc = new XmlDocument { XmlResolver = null };
            try { doc.Load(file); }
            catch (XmlException) { return new List<string>(); }
            return doc.GetElementsByTagName("*").Cast<XmlElement>()
                .Where(e => Blocks.Contains(e.LocalName) && !e.GetElementsByTagName("*").Cast<XmlElement>().Any(c => Blocks.Contains(c.LocalName)))
                .Select(e => Regex.Replace(e.InnerText, @"[ \t\r\n]+", " ").Trim()).Where(t => t.Length > 0).ToList();
        }
    }
}
