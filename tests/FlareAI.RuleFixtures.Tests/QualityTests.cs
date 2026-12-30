using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using FlareAI.Bench;
using FlareAI.Bench.Grammar;
using Xunit;

namespace FlareAI.RuleFixtures.Tests
{
    /// <summary>
    /// What a check must have before it merges, read from tests/cases: sentences it fires on with the exact correction,
    /// correct sentences it says nothing about, near misses among them, a case for every exception, and a current attack
    /// by a model that never saw its code. Offline: spelling answers are recorded, and a missing one fails.
    /// </summary>
    public class QualityTests
    {
        [Fact]
        public void Every_check_holds_to_its_case_file()
        {
            var spelling = new RecordedSpelling(Path.Combine(Cases.Folder(Repo.Root), "spelling.json"), false);
            var problems = Cases.Problems(Repo.Root, spelling);
            Assert.True(problems.Count == 0, string.Join("\n", problems.ToArray()));
        }

        [Fact]
        public void The_manifest_says_what_is_on_disk()
        {
            var manifest = JObject.Parse(File.ReadAllText(Path.Combine(Repo.Root, "tests", "quality.json")));
            var sets = (JArray)manifest["sets"];
            foreach (JObject set in sets)
            {
                var lines = File.ReadLines(Path.Combine(Repo.Root, (string)set["file"])).Where(l => l.Trim().Length > 0).Select(JObject.Parse)
                    .Where(p => (string)p["part"] == (string)set["part"]).ToList();
                var marks = lines.Sum(p => Regex.Matches((string)p["text"], @"\[\[[a-z-]+\|").Count);
                Assert.Equal(set["name"] + " " + set["passages"] + " " + set["marks"], set["name"] + " " + lines.Count + " " + marks);
            }
            var listed = sets.Select(s => (string)s["file"]).Distinct().OrderBy(f => f, StringComparer.Ordinal);
            Assert.Equal(Directory.GetFiles(Path.Combine(Repo.Root, "tests", "grammar"), "passages*.jsonl").Select(f => "tests/grammar/" + Path.GetFileName(f))
                .OrderBy(f => f, StringComparer.Ordinal), listed);
            foreach (JObject feature in (JArray)manifest["features"])
            {
                Assert.Empty(feature["sets"].Values<string>().Except(sets.Select(s => (string)s["name"])));
                Assert.True(File.Exists(Path.Combine(Repo.Root, (string)feature["floor"])), (string)feature["floor"]);
                Assert.True(Directory.Exists(Path.Combine(Repo.Root, (string)feature["cases"])), (string)feature["cases"]);
            }
        }

        [Theory]
        [InlineData("The report show the total.", "The report shows the total.", "show,shows")]
        [InlineData("Add a item.", "Add an item.", "Add")]
        [InlineData("Click Save , then close.", "Click Save, then close.", ",")]
        public void A_near_miss_is_judged_by_what_the_correction_touches(string bad, string good, string triggers)
        {
            Assert.Equal(triggers.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).DefaultIfEmpty(",").OrderBy(t => t), Cases.Triggers(bad, good).OrderBy(t => t));
        }

        [Fact]
        public void Exceptions_are_read_out_of_a_pattern()
        {
            const string pattern = @"(?<![\w(])a(?!(?:b|\))c)d[(?!]";
            Assert.Equal(new[] { @"(?<![\w(])", @"(?!(?:b|\))c)" }, Cases.NegativeLookarounds(pattern).Select(g => pattern.Substring(g.Item1, g.Item2)).ToArray());
        }
    }
}
