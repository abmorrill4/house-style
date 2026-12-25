using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Xml;
using B3.PluginAPIKit;
using FlareAI.Core;
using FlareAI.Core.Editing;

namespace FlareAI.Flare
{
    /// <summary>
    /// The DOM of every document open in Flare, active or not, copied on Flare's UI thread so a project check can read it
    /// on its worker thread while the writer keeps typing.
    /// </summary>
    internal sealed class FlareOpenTopics : IOpenTopics
    {
        private readonly Func<Control> _ui;
        private readonly Func<IEditorContext> _editors;

        public FlareOpenTopics(Func<Control> ui, Func<IEditorContext> editors) { _ui = ui; _editors = editors; }

        public IDictionary<string, XmlDocument> Read(IList<string> paths)
        {
            var ui = _ui();
            if (ui != null && ui.InvokeRequired)
                return (IDictionary<string, XmlDocument>)ui.Invoke(new Func<IDictionary<string, XmlDocument>>(() => Copy(paths)));
            return Copy(paths);
        }

        private IDictionary<string, XmlDocument> Copy(IList<string> paths)
        {
            var copies = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);
            var editors = _editors();
            if (editors == null) return copies;   // the plugin has stopped
            var wanted = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            foreach (var o in editors.GetDocuments())
            {
                var doc = o as IDocument;
                if (doc == null) continue;
                try
                {
                    var path = doc.GetSourceUrl();
                    if (path == null || !wanted.Contains(path)) continue;
                    var xml = doc.GetXmlDocument();
                    if (xml != null) copies[path] = (XmlDocument)xml.CloneNode(true);
                }
                catch (Exception ex) { Diagnostics.Log("read open topic", ex); }   // that one is checked as saved
            }
            return copies;
        }
    }
}
