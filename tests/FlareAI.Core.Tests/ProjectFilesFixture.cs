using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FlareAI.Core.Editing;

namespace FlareAI.Core.Tests
{
    /// <summary>A small Flare project in a temp folder, with the writer's data folder redirected beside it.</summary>
    public abstract class ProjectFilesFixture : IDisposable
    {
        protected static readonly Encoding Utf8Bom = new UTF8Encoding(true);
        protected static readonly Encoding Utf8 = new UTF8Encoding(false);

        protected readonly string Temp = Path.Combine(Path.GetTempPath(), "flareai-project-" + Guid.NewGuid().ToString("N"));
        protected readonly string Root;
        protected readonly ProjectFolder Project;
        private readonly string _oldData = Paths.Root;

        protected ProjectFilesFixture()
        {
            Root = Path.Combine(Temp, "Demo");
            Directory.CreateDirectory(Root);
            Paths.Root = Path.Combine(Temp, "data");
            Write("Demo.flprj", "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<CatapultProject Version=\"1\" />");
            Project = new ProjectFolder(Root);
        }

        public void Dispose()
        {
            Paths.Root = _oldData;
            try
            {
                foreach (var f in Directory.GetFiles(Temp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(Temp, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        protected string Full(string relative) { return Path.Combine(Root, relative.Replace('/', '\\')); }

        protected string Write(string relative, string text, Encoding encoding = null)
        {
            var path = Full(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            encoding = encoding ?? Utf8Bom;
            File.WriteAllBytes(path, encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray());
            return path;
        }

        protected string Topic(string relative, string body, string title = "A topic")
        {
            return Write(relative, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\">\r\n"
                                   + "    <head><title>" + title + "</title></head>\r\n    <body>\r\n" + body + "\r\n    </body>\r\n</html>\r\n");
        }

        protected string Read(string relative) { return File.ReadAllText(Full(relative)); }

        protected ProjectSources Sources() { return new ProjectSources(Project); }

        /// <summary>Every file of the project with its bytes, to show that nothing changed.</summary>
        protected Dictionary<string, string> Snapshot()
        {
            return Directory.GetFiles(Root, "*", SearchOption.AllDirectories)
                .ToDictionary(f => f.Substring(Root.Length + 1), f => Convert.ToBase64String(File.ReadAllBytes(f)));
        }
    }
}
