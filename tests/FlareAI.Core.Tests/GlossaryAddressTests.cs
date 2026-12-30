using System;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>A glossary term's other capitals are flagged in prose, never in an address, path, command or code.</summary>
    public class GlossaryAddressTests : IDisposable
    {
        private readonly string _project = Path.Combine(Path.GetTempPath(), "fa-gloss-" + Guid.NewGuid().ToString("N"));

        public GlossaryAddressTests()
        {
            Directory.CreateDirectory(Path.Combine(_project, @"Project\Glossaries"));
            File.WriteAllText(Path.Combine(_project, "Team.flprj"), "<CatapultProject />");
            File.WriteAllText(Path.Combine(_project, @"Project\Glossaries\Team.flglo"),
                "<CatapultGlossary><GlossaryEntry><Terms><Term>ConToso</Term></Terms><Definition>A company.</Definition></GlossaryEntry></CatapultGlossary>");
        }

        public void Dispose() { try { Directory.Delete(_project, true); } catch (IOException) { } }

        private string[] Flagged(string text)
        {
            return new StyleEngine(new[] { _project }, _project).Lint(new[] { text }, null, null)
                .Where(h => h.Rule.EndsWith("GlossaryTerms", StringComparison.Ordinal)).Select(h => h.Match).ToArray();
        }

        [Theory]
        [InlineData("Clone it from contoso.com/app.")]
        [InlineData("Clone it from git.contoso/app.")]
        [InlineData("The runner keeps its files in /home/contoso/runner.")]
        [InlineData("The link uses contoso:void(0) as its target.")]
        [InlineData("Add your key for git@contoso.com to the agent.")]
        [InlineData(@"Open C:\Program Files\contoso\app.exe as an administrator.")]
        [InlineData("The workflow uses actions/contoso-script.")]
        [InlineData("Edit the .contoso folder.")]
        [InlineData("Run contoso --help for the options.")]
        public void Left_alone(string text) { Assert.Empty(Flagged(text)); }

        [Fact]
        public void Flagged_in_prose()
        {
            Assert.Equal(new[] { "contoso" }, Flagged("Ask contoso for a key."));
        }

        [Fact]
        public void Left_alone_in_code_elements()
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.LoadXml("<html xmlns:MadCap=\"http://www.madcapsoftware.com/Schemas/MadCap.xsd\"><body><p>Run <code>contoso</code> or <kbd>contoso</kbd> first.</p><pre>contoso up</pre></body></html>");
            var path = Path.Combine(_project, "t.htm");
            File.WriteAllText(path, doc.OuterXml);
            var engine = new StyleEngine(new[] { _project }, _project);
            var lines = TextLines.Of(doc.DocumentElement.ChildNodes.Cast<XmlNode>().SelectMany(n => n.ChildNodes.Cast<XmlNode>()).ToList(), null).ConvertAll(l => l.ToLint());
            Assert.DoesNotContain(engine.Lint(lines, path), h => h.Rule.EndsWith("GlossaryTerms", StringComparison.Ordinal));
        }
    }
}
