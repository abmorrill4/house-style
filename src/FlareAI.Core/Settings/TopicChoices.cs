using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace FlareAI.Core.Settings
{
    /// <summary>The template the writer last chose in New Topic, for each project and kind of topic. Never throws.</summary>
    public static class TopicChoices
    {
        private static string FilePath { get { return Paths.In("new-topic.json"); } }

        /// <summary>The template, relative to Content; "" for a blank topic or when nothing was chosen yet.</summary>
        public static string Template(string content, string type)
        {
            string value;
            return Read().TryGetValue(Key(content, type), out value) ? value : "";
        }

        public static void Remember(string content, string type, string template)
        {
            try
            {
                var all = Read();
                all[Key(content, type)] = template ?? "";
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, JsonConvert.SerializeObject(all, Formatting.Indented));
            }
            catch (Exception ex) { Diagnostics.Log("new topic choices: write", ex); }
        }

        /// <summary>The folder files were last added from, for this project; "" when none were.</summary>
        public static string SourceFolder(string content) { return Template(content, Files); }

        public static void RememberSourceFolder(string content, string folder) { Remember(content, Files, folder); }

        // Not a kind of topic, so it can share the file with the templates.
        private const string Files = "#files";

        private static string Key(string content, string type) { return (content ?? "").ToLowerInvariant() + "|" + type; }

        private static Dictionary<string, string> Read()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new Dictionary<string, string>();
            }
            catch (Exception ex) { Diagnostics.Log("new topic choices: read", ex); }
            return new Dictionary<string, string>();
        }
    }
}
