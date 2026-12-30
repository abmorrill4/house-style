using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>A gateway is asked for the model the writer or team names, with that model's provider's request fields.</summary>
    public class GatewayModelTests
    {
        private static JObject Body(string model, LlmRequest req = null)
        {
            return JObject.Parse(BifrostClient.BuildBody(model, req ?? new LlmRequest { User = "x" }));
        }

        private static LlmRequest Full()
        {
            return new LlmRequest { Task = "review", System = "S", SystemPacks = "P", User = "U", Effort = "medium", MaxTokens = 100 };
        }

        [Theory]
        [InlineData(null, "openai/gpt-6-luna")]
        [InlineData("", "openai/gpt-6-luna")]
        [InlineData("claude-haiku-5-5", "anthropic/claude-haiku-5-5")]
        [InlineData("claude-sonnet-4-5", "anthropic/claude-sonnet-4-5")]
        [InlineData("openai/gpt-6-luna", "openai/gpt-6-luna")]
        [InlineData("bedrock/anthropic.claude-sonnet-5-5", "bedrock/anthropic.claude-sonnet-5-5")]
        [InlineData("gpt-6-luna", "gpt-6-luna")]
        [InlineData("team-default", "team-default")]
        public void TheNameIsSentInTheGatewaysForm(string asked, string sent)
        {
            Assert.Equal(sent, (string)Body(asked)["model"]);
        }

        [Fact]
        public void TheRequestsModel_WinsOverTheClients()
        {
            var body = Body("claude-sonnet-5-5", new LlmRequest { User = "x", Model = "openai/gpt-6-luna" });
            Assert.Equal("openai/gpt-6-luna", (string)body["model"]);
        }

        [Fact]
        public void AnOpenAiModel_GetsOpenAiFields()
        {
            var body = Body("openai/gpt-6-luna", Full());
            Assert.Equal(100, (int)body["max_completion_tokens"]);
            Assert.Null(body["max_tokens"]);
            Assert.Equal("medium", (string)body["reasoning_effort"]);
            Assert.Equal(new[] { "S", "P" }, body["messages"][0]["content"].Select(p => (string)p["text"]).ToArray());
            Assert.All(body["messages"][0]["content"], p => Assert.Equal("explicit", (string)p["prompt_cache_breakpoint"]["mode"]));
            Assert.Equal("explicit", (string)body["prompt_cache_options"]["mode"]);
            Assert.DoesNotContain("cache_control", body.ToString());
        }

        [Fact]
        public void AClaudeModel_KeepsItsCacheMarkers()
        {
            var body = Body("anthropic/claude-sonnet-5-5", Full());
            Assert.Equal(100, (int)body["max_tokens"]);
            Assert.Equal("medium", (string)body["reasoning_effort"]);
            Assert.NotNull(body["messages"][0]["content"][0]["cache_control"]);
        }

        [Fact]
        public void EffortFollowsTheModel()
        {
            var req = new LlmRequest { User = "x", Effort = "xhigh" };
            Assert.Equal("medium", (string)Body("xai/grok-4.3", req)["reasoning_effort"]);
            Assert.Null(Body("mistral/mistral-small-2603", req)["reasoning_effort"]);
            Assert.Null(Body("ollama/llama3.1", req)["reasoning_effort"]);
        }

        [Fact]
        public void PdfInputFollowsTheProvider()
        {
            var req = new LlmRequest { User = "x", Documents = new List<LlmImage> { new LlmImage { MediaType = "application/pdf", Base64 = "AAAA" } } };
            foreach (var model in new[] { "openai/gpt-6-luna", "mistral/mistral-large-4-0", "ollama/llama3.1", "anthropic/claude-sonnet-5-5" })
                Assert.Equal("file", (string)Body(model, req)["messages"][0]["content"][0]["type"]);
            Assert.Throws<LlmException>(() => Body("xai/grok-4.7", req));
        }

        [Fact]
        public void APdfProblemOnAGatewayNamesTheModel_AndSaysToChooseAnother()
        {
            var s = new PluginSettings { Provider = LlmProvider.Bifrost, Model = "xai/grok-4.7" };
            var message = LlmClientFactory.PdfProblem(s, null).Message;
            Assert.StartsWith("xai/grok-4.7 can't read PDF files", message);
            Assert.Contains("choose another model", message);
            Assert.DoesNotContain("provider", message);
            var pdf = new LlmRequest { User = "x", Documents = new List<LlmImage> { new LlmImage { MediaType = "application/pdf", Base64 = "AAAA" } } };
            Assert.Equal(message, Assert.Throws<LlmException>(() => Body("xai/grok-4.7", pdf)).Message);

            foreach (var model in new[] { "openai/gpt-6-luna", "ollama/llama3.1", "claude-sonnet-5-5", null })
            {
                s.Model = model;
                Assert.Null(LlmClientFactory.PdfProblem(s, null));
            }
        }

        [Fact]
        public void APdfProblemFollowsTheModelOfTheTaskAsked()
        {
            var s = new PluginSettings { Provider = LlmProvider.Bifrost, Model = "xai/grok-4.7" };
            Assert.StartsWith("xai/grok-4.7 can't read PDF files", LlmClientFactory.PdfProblem(s, null, "newtopic").Message);
            s.Model = "openai/gpt-6-luna";
            Assert.Null(LlmClientFactory.PdfProblem(s, null, "newtopic"));
        }

        [Theory]
        [InlineData("openai/gpt-6-luna", 0.10)]
        [InlineData("gpt-6-luna", 0.10)]
        [InlineData("anthropic/claude-sonnet-5-5", 2.00)]
        [InlineData("claude-sonnet-5-5", 2.00)]
        public void AGatewayModelIsPricedFromItsProvidersList(string model, double input)
        {
            Assert.Equal(input, Providers.Price(null, model)[0]);
        }

        [Fact]
        public void AnUnlistedGatewayModelHasNoPrice()
        {
            Assert.Null(Providers.Price(null, "ollama/llama3.1"));
            Assert.Null(Providers.Price(null, "openai/gpt-nobody"));
        }

        [Fact]
        public void GatewaySettings_DefaultToLuna_AndTakeTheWritersModels()
        {
            var s = new PluginSettings();
            AiChoices.Apply(s, AiChoice.Gateway);
            var routing = s.Routing(null);
            foreach (var task in new[] { "assist", "review", "draft" })
            {
                Assert.Equal("openai/gpt-6-luna", routing.For(task).Model);
                Assert.True(routing.For(task).IsDefault);
            }
            Assert.Equal("x/y", Providers.GatewayModels("x/y").DefaultModel(Routing.Standard));

            s.Model = "anthropic/claude-sonnet-5-5";
            routing = s.Routing(null);
            Assert.Equal("anthropic/claude-sonnet-5-5", routing.For("review").Model);
            Assert.False(routing.For("review").IsDefault);
            Assert.Equal("openai/gpt-6-luna", routing.For("assist").Model);
            Assert.True(routing.For("assist").IsDefault);
            Assert.DoesNotContain(Providers.All, p => p.Id == Providers.Gateway);
        }

        [Fact]
        public void ATeamFilesGatewayNames_ApplyOnTheGatewayOnly()
        {
            var root = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(Path.Combine(root, "FlareAI"));
            try
            {
                File.WriteAllText(Path.Combine(root, "FlareAI", "models.json"), "{\"tiers\":{\"standard\":{\"model\":\"xai/grok-4.7\"},\"fast\":{\"model\":\"openai//x\"}}}");
                var gateway = new PluginSettings { Provider = LlmProvider.Bifrost }.Routing(root);
                Assert.Equal("xai/grok-4.7", gateway.For("review").Model);
                Assert.False(gateway.For("review").IsDefault);
                Assert.Equal("openai/gpt-6-luna", gateway.For("assist").Model);
                Assert.Equal("gpt-6-luna", new PluginSettings().Routing(root).For("review").Model);
                Assert.True(gateway.TeamSets("xai/grok-4.7"));
                Assert.False(gateway.TeamSets("anthropic/claude-haiku-5-5"));
            }
            finally { Directory.Delete(root, true); }
        }

        [Theory]
        [InlineData(false, "Your key can't use openai/gpt-6-luna. Pick another model in Settings.")]
        [InlineData(true, "Your key can't use openai/gpt-6-luna, which your team sets. Ask your style guide owner.")]
        public void TheIssuesPaneNamesARefusedModel(bool teamSetsIt, string expected)
        {
            Assert.Equal(expected, LlmErrors.RefusedModel("openai/gpt-6-luna", teamSetsIt));
        }
    }
}
