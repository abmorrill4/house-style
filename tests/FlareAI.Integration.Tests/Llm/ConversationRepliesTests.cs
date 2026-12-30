using System.Collections.Generic;
using System.IO;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Integration.Tests.Support;
using FlareAI.TestKit.Llm;
using FlareAI.TestKit.Workspace;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Integration.Tests.Llm
{
    /// <summary>
    /// The answers the live test ai-conversation-earlier-reply serves. Each one must still be a change House Style offers to
    /// apply, so a change to what it holds back fails here, without Flare.
    /// </summary>
    public class ConversationRepliesTests
    {
        [Fact]
        public void EachRecordedReplyIsAChangeToApply()
        {
            var folder = Path.Combine(Repo.Root, "tests", "e2e", "tests", "ai-conversation-earlier-reply.recording");
            var llm = new ScriptedLlmClient();
            for (var i = 0; i < 3; i++)
                llm.ThenText((string)JObject.Parse(File.ReadAllText(Path.Combine(folder, "script." + i + ".body")))["choices"][0]["message"]["content"]);
            using (var fx = ReviewFixture.Scratch("<p>You can change a payee at any time.</p>", llm))
            {
                var conv = new Conversation(new List<XmlNode> { fx.Doc.Document.SelectSingleNode("//*[local-name()='p']") });
                var replies = new HashSet<string>();
                foreach (var message in new[] { "Make this sentence shorter.", "Now say it a different way, keeping the word payee.", "Now make it formal." })
                {
                    var turn = fx.Runner.Converse(fx.Doc, conv, message);
                    Assert.True(turn.IsChange, turn.Answer);
                    Assert.True(replies.Add(turn.Answer));
                }
            }
        }
    }
}
