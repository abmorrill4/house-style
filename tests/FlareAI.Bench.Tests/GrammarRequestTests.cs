using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Bench.Grammar;
using FlareAI.Core.Editing;
using FlareAI.Core.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Bench.Tests
{
    /// <summary>
    /// The grammar bench must measure the request the installed plugin sends. The live test ai-fix-grammar-suggestions
    /// keeps that request as the gateway received it, so the bench's own code is run over the same topic and compared.
    /// </summary>
    public class GrammarRequestTests
    {
        private sealed class Kept : ILlmClient
        {
            private readonly BifrostClient _wire;
            public readonly List<string> Bodies = new List<string>();
            public Kept(string model) { _wire = new BifrostClient("http://127.0.0.1:9", "none", model, 30); }
            public string Wire(LlmRequest request) { return _wire.Wire(request); }
            public LlmResponse Complete(LlmRequest request)
            {
                Bodies.Add(_wire.Wire(request).Substring("gateway\n".Length));
                return new LlmResponse { Text = "{\"findings\":[],\"changes\":[],\"needs_restructure\":false,\"note\":\"\",\"revised\":\"\"}" };
            }
        }

        internal static string Repo()
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(new System.Uri(typeof(GrammarRequestTests).Assembly.CodeBase).LocalPath));
            while (!File.Exists(Path.Combine(dir.FullName, "FlareAI.sln"))) dir = dir.Parent;
            return dir.FullName;
        }

        [Fact]
        public void TheBenchSendsTheRequestThePluginSends()
        {
            var tests = Path.Combine(Repo(), "tests", "e2e", "tests");
            var script = File.ReadAllText(Path.Combine(tests, "ai-fix-grammar-suggestions.ps1")).Replace("\r\n", "\n");
            var model = Regex.Match(script, "(?m)^\\$model = \"([^\"]+)\"").Groups[1].Value;
            var sentence = Regex.Match(script, "(?m)^\\$sentence = \"([^\"]+)\"").Groups[1].Value;
            var xml = Regex.Match(script, "(?s)@\"\n(<\\?xml.*?</html>)\n\"@").Groups[1].Value.Replace("$sentence", sentence);
            // The first request of the recording. The others ask which of two versions is right.
            var recorded = Directory.GetFiles(Path.Combine(tests, "ai-fix-grammar-suggestions.recording"), "*.request.json")
                .Select(f => JObject.Parse(File.ReadAllText(f))).Single(r => ((string)r["messages"].Last["content"]).Contains("Text:\n"));

            var pipeline = new Pipeline(Repo(), model);
            var path = Path.Combine(Repo(), "corpus", "DigitalBanking", "Content", "alerts", "fix-grammar-suggestions.htm");
            var topic = new XmlDocument { PreserveWhitespace = true };
            topic.LoadXml(xml.Replace("\n", "\r\n"));
            var paragraph = (XmlElement)BlockSelector.FindBody(topic).SelectSingleNode("*[local-name()='p']");
            var client = new Kept(model);
            pipeline.FixGrammar(pipeline.Runner(client, path, null), path, topic, paragraph);
            var sent = JObject.Parse(client.Bodies[0]);

            Assert.Equal((string)recorded["model"], (string)sent["model"]);
            Assert.Equal("medium", (string)sent["reasoning_effort"]);
            Assert.Equal((string)recorded["reasoning_effort"], (string)sent["reasoning_effort"]);
            Assert.Equal((int)recorded["max_completion_tokens"], (int)sent["max_completion_tokens"]);
            Assert.Null(sent["max_tokens"]);
            Assert.Null(sent["temperature"]);
            Assert.Equal(recorded.Properties().Select(p => p.Name), sent.Properties().Select(p => p.Name));
            Assert.Equal(recorded["response_format"].ToString(), sent["response_format"].ToString());
            // Every byte of every message, the cache marks among them.
            Assert.Equal(recorded["messages"].ToString(), sent["messages"].ToString());
            Assert.Equal(recorded["prompt_cache_options"].ToString(), sent["prompt_cache_options"].ToString());
        }
    }
}
