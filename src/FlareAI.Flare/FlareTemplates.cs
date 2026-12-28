using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FlareAI.Core;

namespace FlareAI.Flare
{
    /// <summary>
    /// Flare's template folders, as Template Manager lists them. The plugin API has no member for them, so they are read
    /// by reflection, and an empty list means New Topic offers the project's topics only.
    /// </summary>
    internal static class FlareTemplates
    {
        private const string ManagerType = "B3.CatapultProjectTemplateKit.TemplateFolderManager";

        public static List<KeyValuePair<string, string>> Folders()
        {
            var folders = new List<KeyValuePair<string, string>>();
            try
            {
                var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(ManagerType, false)).FirstOrDefault(t => t != null);
                if (type == null) return folders;
                var all = Member(type, null, "Shared");
                var list = all == null ? null : Member(type, all, "AllTemplateFolders") as IEnumerable;
                if (list == null) return folders;
                foreach (var folder in list)
                {
                    var name = Member(folder.GetType(), folder, "Name") as string;
                    var url = Convert.ToString(Member(folder.GetType(), folder, "Url"));
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) continue;
                    if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) url = new Uri(url).LocalPath;
                    if (!Path.IsPathRooted(url)) continue;
                    folders.Add(new KeyValuePair<string, string>(name, url));
                }
            }
            catch (Exception ex) { Diagnostics.Log("template folders", ex); }
            return folders;
        }

        private static object Member(Type type, object on, string name)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
            var property = type.GetProperty(name, flags);
            if (property != null) return property.GetValue(on, null);
            var field = type.GetField(name, flags);
            return field == null ? null : field.GetValue(on);
        }
    }
}
