using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace FlareAI.Scoring
{
    /// <summary>A Flare project's variables, keyed "Set.Name", as <see cref="Xhtml.Extract"/> expands them.</summary>
    public static class FlareVariables
    {
        public static Dictionary<string, string> Load(string projectDir)
        {
            var values = new Dictionary<string, string>();
            string sets = Path.Combine(projectDir, "Project", "VariableSets");
            foreach (var f in Directory.Exists(sets) ? Directory.GetFiles(sets, "*.flvar") : new string[0])
            {
                var x = new XmlDocument { XmlResolver = null };
                x.Load(f);
                foreach (XmlElement v in x.GetElementsByTagName("Variable")) values[Path.GetFileNameWithoutExtension(f) + "." + v.GetAttribute("Name")] = v.InnerText;
            }
            return values;
        }
    }
}
