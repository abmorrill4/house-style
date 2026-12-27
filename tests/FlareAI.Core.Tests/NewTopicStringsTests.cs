using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// docs/copy/new-topic-strings.md lists every piece of text in New Topic's code that a writer can see, so a new or
    /// reworded string shows up in review. The list is made from the source, and this test fails when it is out of date.
    /// </summary>
    public class NewTopicStringsTests
    {
        private static readonly string[] Sources =
        {
            @"src\FlareAI.Flare\UI\NewTopicForm.cs", @"src\FlareAI.Flare\UI\ReadingDialog.cs", @"src\FlareAI.Flare\UI\NewTopicUndo.cs", @"src\FlareAI.Flare\Plugin.cs",
            @"src\FlareAI.Core\Actions\NewTopic.cs", @"src\FlareAI.Core\Editing\TopicFile.cs", @"src\FlareAI.Core\Editing\NewTopicCheck.cs"
        };

        // A sentence or a label starts with a capital, or is a fragment joined to one and so has a space in it.
        private static bool IsText(string s)
        {
            if (!s.Any(char.IsLetter) || s.IndexOf('<') >= 0) return false;
            if (s.Contains(" ")) return !s.StartsWith("new topic", StringComparison.Ordinal);
            return char.IsUpper(s[0]) && s.Skip(1).Any(char.IsLower) && s.IndexOf('.') < 0;
        }

        // Plugin.cs is the whole plugin, so only New Topic's two handlers are read from it.
        private static IEnumerable<string> Lines(string path)
        {
            var lines = File.ReadAllLines(path);
            if (!path.EndsWith("Plugin.cs", StringComparison.Ordinal)) return lines;
            return lines.SkipWhile(l => !l.Contains("void OnNewTopic(")).TakeWhile(l => !l.Contains("void OnSettings("));
        }

        private static IEnumerable<string> Strings(string path)
        {
            var found = new List<string>();
            foreach (var line in Lines(path))
            {
                var code = line.Trim();
                // Comments, logs and patterns are not text on screen.
                if (code.StartsWith("//") || code.Contains("Diagnostics.") || code.Contains("Regex") || code.Contains("local-name()") || code.Contains("xmlns") || code.StartsWith("using ")) continue;
                foreach (Match m in Regex.Matches(code, "(?<![@\\\\'])\"((?:[^\"\\\\]|\\\\.)*)\""))
                    if (IsText(m.Groups[1].Value)) found.Add(m.Groups[1].Value);
            }
            return found.Distinct();
        }

        private static string Root()
        {
            var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "FlareAI.sln"))) d = d.Parent;
            return d.FullName;
        }

        [Fact]
        public void TheListOfNewTopicStringsIsCurrent()
        {
            var sb = new StringBuilder("# New Topic strings\n\nMade from the source by `NewTopicStringsTests`. Don't edit it by hand. Parts of a sentence that the code\njoins are listed apart.\n");
            foreach (var source in Sources)
            {
                sb.Append("\n## ").Append(source.Replace('\\', '/')).Append("\n\n");
                foreach (var s in Strings(Path.Combine(Root(), source))) sb.Append("- `").Append(s).Append("`\n");
            }
            var file = Path.Combine(Root(), @"docs\copy\new-topic-strings.md");
            var expected = sb.ToString();
            var actual = File.Exists(file) ? File.ReadAllText(file).Replace("\r\n", "\n") : "";
            if (actual == expected) return;
            var fresh = Path.Combine(Path.GetTempPath(), "new-topic-strings.md");
            File.WriteAllText(fresh, expected);
            Assert.True(false, "docs/copy/new-topic-strings.md is out of date. Copy " + fresh + " over it and check the wording.");
        }
    }
}
