using System;
using System.Collections.Generic;
using FlareAI.Core.Llm;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>A test run calls no live model: a request on its way to one ends the run.</summary>
    public class LiveCallGuardTests
    {
        [Theory]
        [InlineData("https://api.anthropic.com/v1/messages", true)]
        [InlineData("https://api.openai.com/v1/chat/completions", true)]
        [InlineData("https://gateway.company.com/v1/models", true)]
        [InlineData("http://10.0.0.5:8090/v1/chat/completions", true)]
        [InlineData("http://127.0.0.1:5000/v1/messages", false)]
        [InlineData("http://localhost:5000/v1/messages", false)]
        [InlineData("https://gateway.example/v1/messages", false)]
        [InlineData("https://api.example.com/v1/messages", false)]
        public void OnlyAnAddressAModelCouldAnswerFromIsLive(string url, bool live) { Assert.Equal(live, LlmHttp.IsLive(url)); }

        [Fact]
        public void EveryClientIsStoppedBeforeItConnects()
        {
            var was = LlmHttp.LiveCallInTest;
            var stopped = new List<string>();
            LlmHttp.LiveCallInTest = url => { stopped.Add(new Uri(url).Host); throw new InvalidOperationException("stopped"); };
            try
            {
                var request = new LlmRequest { Task = "rewrite", System = "s", User = "u", MaxTokens = 16 };
                foreach (var client in new ILlmClient[]
                {
                    new AnthropicClient("https://api.anthropic.com", "not-a-key", "claude-sonnet-5", 30),
                    new OpenAiClient(Providers.Get("openai"), null, "not-a-key", "gpt-6-luna", 30),
                    new GeminiClient(Providers.Get("gemini"), null, "not-a-key", "gemini-3-flash", 30),
                    new BifrostClient("https://gateway.company.com", "not-a-key", "openai/gpt-6-luna", 30)
                })
                    Assert.Throws<InvalidOperationException>(() => client.Complete(request));
                Assert.Equal(4, stopped.Count);
            }
            finally { LlmHttp.LiveCallInTest = was; }
        }
    }
}
