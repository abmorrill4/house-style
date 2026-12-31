using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Xml;
using B3.PluginAPIKit;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>
    /// Fix All in a project saves and closes each topic it opened. IDocument.Save answers false when Flare didn't save, and
    /// closing the topic then loses its changes.
    /// </summary>
    public class SaveRefusedTests
    {
        private const string Topic = "<html><body><p>Never utilize jargon.</p></body></html>";

        private static void Change(FlareDocumentAdapter doc)
        {
            var p = doc.Document.SelectSingleNode("//p");
            var now = p.CloneNode(true);
            now.InnerText = "Never use jargon.";
            doc.ReplaceBlocks("Fix", new List<XmlNode> { p }, new List<XmlNode> { now });
        }

        [Fact]
        public void ASaveFlareRefuses_LeavesTheChangedTopicOpen_AndSaysSo()
        {
            var flare = new FakeDocument(Topic) { SaveAnswer = false };
            var doc = new FlareDocumentAdapter(flare.Document);
            Change(doc);

            var ex = Assert.Throws<IOException>(() => doc.SaveAndClose());

            Assert.Contains("Flare couldn't save", ex.Message);
            Assert.Equal(1, flare.Saves);
            Assert.Equal(0, flare.Closes);
        }

        [Fact]
        public void ASavedTopic_IsClosed()
        {
            var flare = new FakeDocument(Topic) { SaveAnswer = true };
            var doc = new FlareDocumentAdapter(flare.Document);
            Change(doc);

            doc.SaveAndClose();

            Assert.Equal(1, flare.Saves);
            Assert.Equal(1, flare.Closes);
        }

        [Fact]
        public void ATopicNothingWasChangedIn_IsClosed_WhateverSaveAnswers()
        {
            // Nothing to lose, and Flare can answer false because there was nothing to save.
            var flare = new FakeDocument(Topic) { SaveAnswer = false };
            new FlareDocumentAdapter(flare.Document).SaveAndClose();
            Assert.Equal(1, flare.Closes);
        }

        /// <summary>
        /// A document that counts its saves and closes. A proxy, so it builds against Flare's own DLL and against the stubs,
        /// which declare fewer members.
        /// </summary>
        private sealed class FakeDocument : RealProxy
        {
            private readonly XmlDocument _xml = new XmlDocument();
            public bool SaveAnswer;
            public int Saves, Closes;

            public FakeDocument(string xhtml) : base(typeof(IDocument)) { _xml.LoadXml(xhtml); }

            public IDocument Document { get { return (IDocument)GetTransparentProxy(); } }

            public override IMessage Invoke(IMessage msg)
            {
                var call = (IMethodCallMessage)msg;
                object result = null;
                switch (call.MethodName)
                {
                    case "GetSourceUrl": result = "Content/Topic.htm"; break;
                    case "GetXmlDocument": result = _xml; break;
                    case "get_CurrentEditorView": result = default(EditorView); break;   // not the Text Editor view
                    case "Save": Saves++; result = SaveAnswer; break;
                    case "Close": Closes++; break;
                    case "StartOperation": case "EndOperation": case "UpdateView": case "ReplaceDocumentNode": break;
                    default: return new ReturnMessage(new NotSupportedException(call.MethodName), call);
                }
                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }
    }
}
