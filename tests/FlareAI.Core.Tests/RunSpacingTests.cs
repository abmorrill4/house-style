using System.Collections.Generic;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class RunSpacingTests
    {
        [Theory]
        // The stray space before a comma or a period, taken out by the answer, stays out.
        [InlineData(" , and then select it.", ", and then select it.", 'e', ", and then select it.")]
        [InlineData(" .", ".", ')', ".")]
        // The answer changed nothing about the start, so the run keeps its space.
        [InlineData(" , and then selct it.", " , and then select it.", 'e', " , and then select it.")]
        // A word the model trimmed, and an ellipsis, keep their space.
        [InlineData(" and selct it.", "and select it.", 'e', " and select it.")]
        [InlineData(" ... and so onn.", "... and so on.", 'e', " ... and so on.")]
        public void TheSpaceAtTheStartOfARun(string old, string answer, char before, string expected)
        {
            Assert.Equal(expected, RunText.Spaced(old, answer, before, '\0'));
        }

        [Fact]
        public void AnAnswerThatOnlyTakesOutTheSpaceAfterCodeIsAChange()
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.LoadXml("<p>Run <code>flutter build</code> , and wait.</p>");
            var map = RunMap.Of(new List<XmlNode> { doc.DocumentElement });
            var run = map.Ids.Single(id => map.Texts[id] == " , and wait.");
            var answer = new JObject { ["changes"] = new JArray(new JObject { ["run_id"] = run, ["text"] = ", and wait." }) };
            bool restructure;
            string note;
            var changes = Contracts.ReadRewrite(answer, map, new List<string>(), out restructure, out note, null, true);
            Assert.Equal(", and wait.", changes[run]);
        }
    }
}
