using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FlareAI.Core.Nlp
{
    /// <summary>What grammar-rules.txt says.</summary>
    public static class GrammarData
    {
        internal sealed class TagRule
        {
            public Pos Give, Prev, Next;
            public string[] PrevWords, NextWords;
            public string PrevLemma;
            public bool Start;
        }

        internal static readonly Dictionary<string, Pos> Closed = new Dictionary<string, Pos>(StringComparer.Ordinal);
        internal static readonly List<TagRule> TagRules = new List<TagRule>();
        private static readonly Dictionary<string, HashSet<string>> Lists = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        public static readonly List<string> Good = new List<string>(), Bad = new List<string>();

        static GrammarData()
        {
            using (var stream = typeof(GrammarData).Assembly.GetManifestResourceStream("FlareAI.Core.Nlp.grammar-rules.txt"))
            using (var reader = new StreamReader(stream))
            {
                string line, section = "";
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    if (line[0] == '[') { section = line.Trim('[', ']'); continue; }
                    if (section.StartsWith("closed ", StringComparison.Ordinal))
                    {
                        var pos = Class(section.Substring(7));
                        foreach (var word in line.Split(' ')) Closed[word] = pos;
                    }
                    else if (section.StartsWith("list ", StringComparison.Ordinal))
                        Lists[section.Substring(5)] = new HashSet<string>(line.Split(' '), StringComparer.Ordinal);
                    else if (section == "good") Good.Add(line);
                    else if (section == "bad") Bad.Add(line);
                    else TagRules.Add(Rule(line));
                }
            }
        }

        internal static bool In(string list, string word) { return Lists[list].Contains(word); }

        private static Pos Class(string name) { return (Pos)Enum.Parse(typeof(Pos), name); }

        private static TagRule Rule(string line)
        {
            var parts = line.Split(' ');
            var rule = new TagRule { Give = Class(parts[0]) };
            foreach (var part in parts.Skip(1))
            {
                var at = part.IndexOf('=');
                var name = at < 0 ? part : part.Substring(0, at);
                var value = at < 0 ? "" : part.Substring(at + 1);
                if (name == "start") rule.Start = true;
                else if (name == "prev") rule.Prev = value.Split(',').Aggregate(Pos.None, (a, c) => a | Class(c));
                else if (name == "next") rule.Next = value.Split(',').Aggregate(Pos.None, (a, c) => a | Class(c));
                else if (name == "prevword") rule.PrevWords = value.Split('|');
                else if (name == "nextword") rule.NextWords = value.Split('|');
                else if (name == "prevlemma") rule.PrevLemma = value;
                else throw new InvalidDataException("Unknown condition in grammar-rules.txt: " + line);
            }
            return rule;
        }
    }
}
