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
    /// Fix All in a project saves and closes each topic it opened. Flare can leave the file as it was, whatever IDocument.Save
    /// answers (true after its own "Failed to write file" message, for a file another program holds), and closing the topic
    /// then loses its changes or has Flare ask what to do with them.
    /// </summary>
    public class SaveRefusedTests : IDisposable
    {
        private readonly string _file = Path.Combine(Path.GetTempPath(), "hs-save-" + Guid.NewGuid().ToString("N") + ".htm");

        public SaveRefusedTests() { File.WriteAllText(_file, Topic); }
        public void Dispose() { try { File.Delete(_file); } catch (IOException) { } }

        /// <summary>What a save that works does: the file holds the change, tracked.</summary>
        private void Write() { File.WriteAllText(_file, Topic.Replace("utilize", "<MadCap:change/>use")); }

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
            var flare = new FakeDocument(Topic, _file) { SaveAnswer = false };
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
            var flare = new FakeDocument(Topic, _file) { SaveAnswer = true, OnSave = Write };
            var doc = new FlareDocumentAdapter(flare.Document);
            Change(doc);

            doc.SaveAndClose();

            Assert.Equal(1, flare.Saves);
            Assert.Equal(1, flare.Closes);
        }

        [Theory]
        [InlineData(FileShare.Read)]   // another program is reading it
        [InlineData(FileShare.None)]   // not even its content can be read
        public void AFileAnotherProgramHolds_IsNotCountedAsSaved_ThoughSaveAnswersTrue(FileShare share)
        {
            // Seen in real Flare: its own "Failed to write file" message, and then true.
            var flare = new FakeDocument(Topic, _file) { SaveAnswer = true, OnSave = () => { try { Write(); } catch (IOException) { } } };
            var doc = new FlareDocumentAdapter(flare.Document);
            Change(doc);

            using (new FileStream(_file, FileMode.Open, FileAccess.Read, share))
                Assert.Contains("Flare couldn't save", Assert.Throws<IOException>(() => doc.SaveAndClose()).Message);

            Assert.Equal(0, flare.Closes);   // so Flare never asks "Save changes?", where No throws the change away
            Assert.Equal(Topic, File.ReadAllText(_file));

            doc.SaveAndClose();   // the other program is done with it
            Assert.Equal(1, flare.Closes);
        }

        [Fact]
        public void AFileThatIsGoneAfterTheSave_IsNotCountedAsSaved()
        {
            var flare = new FakeDocument(Topic, _file) { SaveAnswer = true, OnSave = () => File.Delete(_file) };
            var doc = new FlareDocumentAdapter(flare.Document);
            Change(doc);

            Assert.Throws<IOException>(() => doc.SaveAndClose());
            Assert.Equal(0, flare.Closes);
        }

        [Fact]
        public void AFileTheOtherProgramWrote_IsNotCountedAsSaved_WhileFlareStillHasUnsavedChanges()
        {
            // The file is a different one after the save, but not because Flare wrote it.
            var flare = new FakeDocument(Topic, _file) { SaveAnswer = true, OnSave = () => File.WriteAllText(_file, "<html><body><p>Theirs.</p></body></html>") };
            var doc = new FlareDocumentAdapter(flare.Document) { HasUnsavedChanges = path => path == _file };
            Change(doc);

            Assert.Throws<IOException>(() => doc.SaveAndClose());
            Assert.Equal(0, flare.Closes);
        }

        [Fact]
        public void ASavedTopic_IsClosed_WhenFlareCannotSayWhetherItHasUnsavedChanges()
        {
            var flare = new FakeDocument(Topic, _file) { SaveAnswer = true, OnSave = Write };
            var doc = new FlareDocumentAdapter(flare.Document) { HasUnsavedChanges = path => { throw new InvalidOperationException("an editor without a file"); } };
            Change(doc);

            doc.SaveAndClose();
            Assert.Equal(1, flare.Closes);
        }

        [Fact]
        public void ATopicNothingWasChangedIn_IsClosed_WhateverSaveAnswers()
        {
            // Nothing to lose, and Flare can answer false because there was nothing to save.
            var flare = new FakeDocument(Topic, _file) { SaveAnswer = false };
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
            private readonly string _path;
            public bool SaveAnswer;
            public Action OnSave = () => { };
            public int Saves, Closes;

            public FakeDocument(string xhtml, string path) : base(typeof(IDocument)) { _xml.LoadXml(xhtml); _path = path; }

            public IDocument Document { get { return (IDocument)GetTransparentProxy(); } }

            public override IMessage Invoke(IMessage msg)
            {
                var call = (IMethodCallMessage)msg;
                object result = null;
                switch (call.MethodName)
                {
                    case "GetSourceUrl": result = _path; break;
                    case "GetXmlDocument": result = _xml; break;
                    case "get_CurrentEditorView": result = default(EditorView); break;   // not the Text Editor view
                    case "Save": Saves++; OnSave(); result = SaveAnswer; break;
                    case "Close": Closes++; break;
                    case "StartOperation": case "EndOperation": case "UpdateView": case "ReplaceDocumentNode": break;
                    default: return new ReturnMessage(new NotSupportedException(call.MethodName), call);
                }
                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }
    }
}
