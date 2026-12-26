using System;
using System.Collections.Generic;
using System.Linq;

namespace FlareAI.Core.Style
{
    /// <summary>
    /// What Import Rules takes from the rules files among its sources. It reads and compares them without touching the
    /// window, so it runs off the UI thread.
    /// </summary>
    public sealed class RulesFileLoad
    {
        /// <summary>The rules to add to the list.</summary>
        public List<RuleCandidate> Rules { get; private set; } = new List<RuleCandidate>();
        /// <summary>Rules already in the list that a file says the opposite of. Their doubt says so.</summary>
        public List<RuleCandidate> Disputed { get; private set; } = new List<RuleCandidate>();
        public List<string> Notes { get; private set; } = new List<string>();
        /// <summary>The sources that aren't rules files.</summary>
        public List<NoteSource> Rest { get; private set; } = new List<NoteSource>();
        public int Files { get; private set; }
        /// <summary>Rows of the files that aren't in <see cref="Rules"/>.</summary>
        public int NotImported { get; private set; }

        public static RulesFileLoad Run(IList<NoteSource> sources, IList<RuleCandidate> listed, StyleEngine style, string project)
        {
            var load = new RulesFileLoad();
            var have = new HashSet<string>(listed.Select(RuleCandidate.Identity), StringComparer.Ordinal);
            var compared = listed.Select(RuleCandidate.Compare).ToList();
            var disputed = new HashSet<RuleCandidate>();
            foreach (var source in sources)
            {
                var file = source.Rules ?? (source.Pdf == null ? RulesFile.TryReadText(source.Text) : null);
                if (file == null) { load.Rest.Add(source); continue; }
                load.Files++;
                try { RulesFile.LeaveOutKnown(file, style, project); }
                catch (Exception ex)
                {
                    // The rules still load. The writer is told they weren't compared with the guide.
                    Diagnostics.Log("Import rules: compare rules file with the guide", ex);
                    file.Notes.Add("House Style couldn't compare these rules with your guide. " + ex.Message);
                }
                file.Leave(file.Rules.Where(c => have.Contains(RuleCandidate.Identity(c)))
                               .Select(c => new KeyValuePair<RuleCandidate, string>(c, "It's already in the list.")).ToList());
                var fresh = file.Rules.Select(RuleCandidate.Compare).ToList();
                foreach (var c in fresh)
                {
                    c.Rule.Source = source.Name;
                    // Another file, or your notes, can say the opposite. Neither stays checked.
                    var others = compared.Where(o => RuleCandidate.Contradicts(o, c)).ToList();
                    if (others.Count == 0) continue;
                    foreach (var o in others)
                        if (disputed.Add(o.Rule)) RulesFile.Doubts(o.Rule, "A rule from " + source.Name + " disagrees with this one. Select only one.");
                    RulesFile.Doubts(c.Rule, "A rule already in the list disagrees with this one. Select only one.");
                    file.Notes.Add(file.Where(c.Rule) + " disagrees with a rule already in the list. Both are there, so select the one you want.");
                }
                compared.AddRange(fresh);
                foreach (var c in file.Rules) have.Add(RuleCandidate.Identity(c));
                load.Rules.AddRange(file.Rules);
                load.NotImported += file.NotImported.Count;
                load.Notes.AddRange(file.Notes.Select(n => source.Name + ". " + n));
            }
            load.Disputed.AddRange(disputed);
            return load;
        }
    }
}
