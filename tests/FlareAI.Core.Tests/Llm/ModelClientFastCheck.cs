using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using FlareAI.Core.Llm;
using FlareAI.TestKit.Llm;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Every model client and model list against every way a server can go wrong. A call must end in time, end with an
    /// <see cref="LlmException"/> a writer can read, never pass off a bad reply as an answer, and end when the writer
    /// selects Stop. Everything is on this computer.
    /// <para>
    /// The model clients don't accept a timeout under 10 seconds, and no public setting goes lower, so the test writes the
    /// client's own timeout field. The model lists take 1 second as it is.
    /// </para>
    /// </summary>
    public class ModelClientFastCheck
    {
        private const int TimeoutMs = 1000;

        /// <summary>
        /// How long a call that should end is waited for. A call that ends does so in about 1.2 seconds, and one that
        /// hangs never ends, so this only has to tell the two apart on a computer busy with other work. It is not a
        /// limit on how fast a call ends.
        /// </summary>
        private const int EndsWithinMs = 30000;

        /// <summary>A trickled reply is a hang once bytes have kept coming for three timeouts and the call is still waiting.</summary>
        private const int TrickledForMs = 3 * TimeoutMs;

        /// <summary>Stop aborts the connection, which took under 0.1 s when this was written. The rest is for a busy machine.</summary>
        private const int StopsWithinMs = 2000;

        private const string Key = "fake-fake-fake-fake-fake-fake";
        private const string Answer = "A normal answer.";

        private static readonly string[] Models = { "anthropic", "gateway", "openai", "gemini" };
        private static readonly string[] Lists = { "anthropic-list", "gateway-list" };
        private static readonly string[] Stuck = { "never-answers", "stops-after-headers", "trickles" };
        private static readonly string[] Bad = Stuck.Concat(new[]
        {
            "drops-mid-body", "cut-off-json", "not-json", "wrong-shape", "wrong-types", "empty-body", "huge-body", "500-html", "redirect-loop"
        }).ToArray();

        /// <summary>
        /// Faults in the product today (#638). Each row asserts that the fault is still there, so the row fails once it is fixed:
        /// then remove its entry, and the row checks the right behaviour from then on.
        /// </summary>
        private static readonly Dictionary<string, string> Known = Faults(
            // The model clients' timeouts start again with every byte, so a reply that trickles is waited for without end.
            // Only Stop ends it. The model lists have a timer for the whole answer (AnthropicModels.Get).
            Fault("hang", "trickles", "anthropic", "gateway", "openai", "gemini"),
            // "HTTP 500: <html><body>..." is what the writer reads when an error page isn't JSON (LlmErrors.FromHttp).
            Fault("unreadable message", "500-html", "anthropic", "gateway", "openai", "gemini"),
            // A 200 reply that isn't this provider's answer comes back as an empty answer, or as a list with no models.
            Fault("returns an answer", "wrong-shape", "anthropic", "anthropic-list", "gateway-list"),
            Fault("returns an answer", "wrong-types", "gateway-list"),
            // A number where an object belongs ({"choices":[1]}) is not caught, so the parser's own exception comes out.
            Fault("raw InvalidOperationException", "wrong-types", "anthropic", "gateway", "openai", "gemini", "anthropic-list"));

        private static IEnumerable<KeyValuePair<string, string>> Fault(string outcome, string behaviour, params string[] clients)
        {
            return clients.Select(c => new KeyValuePair<string, string>(c + "/" + behaviour, outcome));
        }

        private static Dictionary<string, string> Faults(params IEnumerable<KeyValuePair<string, string>>[] faults)
        {
            return faults.SelectMany(f => f).ToDictionary(f => f.Key, f => f.Value);
        }

        private readonly ITestOutputHelper _out;

        public ModelClientFastCheck(ITestOutputHelper output) { _out = output; }

        public static IEnumerable<object[]> BadRows() { return Models.Concat(Lists).SelectMany(c => Bad.Select(b => new object[] { c, b })); }

        [Theory]
        [MemberData(nameof(BadRows))]
        public void ABadServer_EndsTheCallInTime_WithAMessageAWriterCanRead(string client, string behaviour)
        {
            Call call = null;
            string outcome = null, shown = null;
            // A trickle proves nothing if this computer was too busy to send it steadily: a gap longer than the client's
            // timeout is a server that stopped, not one that trickles. Such a try is made again, and three in a row fail.
            var steady = false;
            var tries = "";
            for (var attempt = 0; attempt < 3 && !steady; attempt++)
            {
                using (var server = new MockLlmServer())
                {
                    Serve(server, client, Reply(server, client, behaviour));
                    // Only a server that goes quiet is met with the short timeout. One that answers at once is given a long one,
                    // so a busy computer that takes a second over the round trip can't turn a bad reply into a timeout.
                    call = new Call(client, server, CancellationToken.None, Stuck.Contains(behaviour) ? TimeoutMs : EndsWithinMs);
                    if (behaviour == "trickles") SpinWait.SpinUntil(() => call.Ended(0) || call.RunningMs > TrickledForMs + TimeoutMs, EndsWithinMs);
                    else call.Ended(EndsWithinMs);
                    outcome = call.Outcome();   // taken before the server is gone, so a hang stays a hang
                    shown = call.Shown();
                    steady = behaviour != "trickles" || server.TrickledBytes > 0 && server.TrickleLongestGapMs < TimeoutMs / 2;
                    tries += " [" + server.TrickledBytes + " bytes, longest gap " + server.TrickleLongestGapMs + " ms, call " + outcome + " at " + call.RunningMs + " ms]";
                }
                Assert.True(call.Ended(EndsWithinMs), "The call was still running after the server stopped.");
            }
            Assert.True(steady, "This computer was too busy to trickle a reply steadily, three times in a row, so the row shows nothing." + tries);
            _out.WriteLine(client + " | " + behaviour + " | " + outcome + " | " + call.Ms + " ms | " + shown);

            string fault;
            if (Known.TryGetValue(client + "/" + behaviour, out fault))
                Assert.True(outcome == fault, "A known fault changed. Expected \"" + fault + "\", got \"" + outcome + "\". If it is fixed, remove " + client + "/" + behaviour + " from Known (#638). " + shown);
            else
                Assert.True(outcome == "readable error", client + ", " + behaviour + ": " + outcome + ". " + shown);
        }

        /// <summary>
        /// Issue 583. At its output limit gpt-6-luna answers through the gateway with no choices and no usage. That is a
        /// cut-off answer, and only that kind of failure is retried with more room. The body is written from the issue.
        /// </summary>
        [Fact]
        public void TheGatewaysCutOffReply_StillReadsAsUnreadable_SoNothingRetries()
        {
            using (var server = new MockLlmServer())
            {
                server.Default = MockReply.Json("{\"model\":\"openai/gpt-6-luna\",\"choices\":[],\"usage\":{\"prompt_tokens\":0,\"completion_tokens\":0}}");
                var error = Assert.Throws<LlmException>(() => new BifrostClient(server.BaseUrl, Key, "openai/gpt-6-luna", 10).Complete(new LlmRequest { User = "hi" }));
                Assert.True(error.Failure == LlmFailure.Contract, "Issue 583 changed (now " + error.Failure + "). If it is fixed, assert LlmFailure.Truncated here.");
            }
        }

        // Classes of their own, so xunit runs the three groups side by side.

        public class Stopping
        {
            private readonly ITestOutputHelper _out;

            public Stopping(ITestOutputHelper output) { _out = output; }

            /// <summary>The Anthropic model list has no way to stop it, so it has no row.</summary>
            public static IEnumerable<object[]> StopRows() { return Models.Concat(new[] { "gateway-list" }).SelectMany(c => Stuck.Select(b => new object[] { c, b })); }

            [Theory]
            [MemberData(nameof(StopRows))]
            public void Stop_EndsTheWait(string client, string behaviour)
            {
                Call call;
                using (var server = new MockLlmServer())
                using (var stop = new CancellationTokenSource())
                {
                    Serve(server, client, Reply(server, client, behaviour));
                    // The timeout is left long, so only Stop can end the call.
                    call = new Call(client, server, stop.Token, 60000);
                    Assert.True(SpinWait.SpinUntil(() => server.Received.Count + server.ListRequests > 0, 10000), "The request never arrived.");
                    Assert.False(call.Ended(200), "The call ended before Stop. " + call.Shown());
                    var clock = Stopwatch.StartNew();
                    stop.Cancel();
                    Assert.True(call.Ended(StopsWithinMs), "Still waiting " + StopsWithinMs + " ms after Stop.");
                    _out.WriteLine(client + " | " + behaviour + " | Stop | " + clock.ElapsedMilliseconds + " ms");
                    Assert.IsType<OperationCanceledException>(call.Error);
                }
            }
        }

        public class GoodReplies
        {
            public static IEnumerable<object[]> GoodRows() { return Models.Concat(Lists).SelectMany(c => new[] { "normal", "slow", "large" }.Select(b => new object[] { c, b })); }

            [Theory]
            [MemberData(nameof(GoodRows))]
            public void AGoodReply_IsReturned(string client, string behaviour)
            {
                // Large is a 2 MB answer, or a list of 50,000 models.
                var text = behaviour == "large" && !IsList(client) ? Answer + new string('a', 2000000) : Answer;
                var models = behaviour == "large" && IsList(client) ? 50000 : 1;
                using (var server = new MockLlmServer())
                {
                    var reply = Good(client, text, models);
                    // Slow is 1.5 seconds against a 10 second timeout: well inside it, and longer than the bad rows are given.
                    Serve(server, client, behaviour == "slow" ? reply.After(1500) : reply);
                    var call = new Call(client, server, CancellationToken.None, 10000);
                    Assert.True(call.Ended(15000), "Still running.");
                    Assert.True(call.Error == null, call.Shown());
                    Assert.Equal(IsList(client) ? string.Join(",", Enumerable.Range(0, models).Select(ModelName)) : text, call.Result);
                }
            }
        }

        private static bool IsList(string client) { return Lists.Contains(client); }

        private static string ModelName(int n) { return "model-" + n; }

        private static void Serve(MockLlmServer server, string client, MockReply reply)
        {
            if (client == "gateway-list") server.ListReply = reply;
            else server.Default = reply;
        }

        private static MockReply Reply(MockLlmServer server, string client, string behaviour)
        {
            switch (behaviour)
            {
                case "never-answers": return MockReply.Hang();
                case "stops-after-headers": return MockReply.Stall();
                case "trickles": return MockReply.Trickle();
                case "drops-mid-body": return MockReply.TruncatedBody();
                case "cut-off-json": var whole = Good(client, Answer).Text; return MockReply.Json(whole.Substring(0, whole.Length / 2));
                case "not-json": return MockReply.Malformed();
                case "wrong-shape": return MockReply.Json("{\"status\":\"ok\"}");
                case "wrong-types": return MockReply.Json("{\"content\":[1],\"choices\":[1],\"candidates\":[1],\"data\":[1]}");
                case "empty-body": return MockReply.Json("");
                case "huge-body": return MockReply.Json("<html>" + new string('x', 20 * 1024 * 1024));
                case "500-html": return MockReply.Json("<html><body><h1>500 Internal Server Error</h1></body></html>", 500);
                // Every request is sent back to the same server. A client that followed would go round.
                case "redirect-loop": return MockReply.Redirect(server.BaseUrl + "/v1/models", 307);
                default: throw new ArgumentException(behaviour);
            }
        }

        /// <summary>A right reply for this client, holding <paramref name="text"/> or, for a list, this many models.</summary>
        private static MockReply Good(string client, string text, int models = 1)
        {
            JObject body;
            if (IsList(client)) body = new JObject { ["data"] = new JArray(Enumerable.Range(0, models).Select(n => (object)new JObject { ["id"] = ModelName(n) }).ToArray()) };
            else if (client == "anthropic") body = new JObject { ["content"] = new JArray(new JObject { ["type"] = "text", ["text"] = text }), ["stop_reason"] = "end_turn" };
            else if (client == "gemini") body = new JObject { ["candidates"] = new JArray(new JObject { ["content"] = new JObject { ["parts"] = new JArray(new JObject { ["text"] = text }) }, ["finishReason"] = "STOP" }) };
            else body = new JObject { ["choices"] = new JArray(new JObject { ["message"] = new JObject { ["content"] = text }, ["finish_reason"] = "stop" }) };
            return MockReply.Json(body.ToString(Formatting.None));
        }

        /// <summary>One call on a thread of its own, so the test can stop waiting for it.</summary>
        private sealed class Call
        {
            private readonly Thread _thread;
            private readonly Stopwatch _clock = Stopwatch.StartNew();

            public Call(string client, MockLlmServer server, CancellationToken cancel, int timeoutMs = TimeoutMs)
            {
                var url = server.BaseUrl;
                _thread = new Thread(() =>
                {
                    try { Result = Run(client, url, cancel, timeoutMs); }
                    catch (Exception ex) { Error = ex; }   // kept, and asserted on
                    Ms = _clock.ElapsedMilliseconds;
                }) { IsBackground = true, Name = "model call under test" };
                _thread.Start();
            }

            public string Result { get; private set; }
            public Exception Error { get; private set; }
            public long Ms { get; private set; }

            public bool Ended(int withinMs) { return _thread.Join(withinMs); }

            public long RunningMs { get { return _clock.ElapsedMilliseconds; } }

            public string Outcome()
            {
                if (_thread.IsAlive) return "hang";
                if (Error == null) return "returns an answer";
                if (!(Error is LlmException)) return "raw " + Error.GetType().Name;
                var unreadable = new[] { "<", "Exception", "Object reference", "Unexpected character", "Unexpected end", "Error reading", "Cannot access", "Path '", Key };
                return string.IsNullOrWhiteSpace(Error.Message) || Error.Message.Length > 400 || unreadable.Any(Error.Message.Contains) ? "unreadable message" : "readable error";
            }

            public string Shown()
            {
                if (_thread.IsAlive) return "(still running)";
                var s = Error == null ? "Returned \"" + Result + "\"" : Error.GetType().Name + ": " + Error.Message;
                return s.Length > 200 ? s.Substring(0, 200) : s;
            }

            private static string Run(string client, string url, CancellationToken cancel, int timeoutMs)
            {
                var seconds = Math.Max(1, timeoutMs / 1000);
                if (client == "anthropic-list") return string.Join(",", AnthropicModels.List(url, Key, seconds).Select(m => m.Id));
                // A key of its own each time, because what a gateway listed is remembered for the whole process.
                if (client == "gateway-list") return string.Join(",", GatewayDefault.List(url, Key + Guid.NewGuid().ToString("N"), seconds, null, cancel).Select(m => m.Id));
                var model = Client(client, url);
                var field = model.GetType().GetField("_timeoutMs", BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.NotNull(field);
                field.SetValue(model, timeoutMs);
                return model.Complete(new LlmRequest { User = "Check this.", Cancel = cancel }).Text;
            }

            private static ILlmClient Client(string client, string url)
            {
                if (client == "anthropic") return new AnthropicClient(url, Key, "claude-sonnet-5-5", 10);
                if (client == "gateway") return new BifrostClient(url, Key, "claude-sonnet-5-5", 10);
                // A shipped provider with its address made typeable, so it can point at this computer.
                var def = JsonConvert.DeserializeObject<ProviderDef>(JsonConvert.SerializeObject(Providers.Get(client)));
                def.EditableUrl = true;
                def.DefaultPath = null;
                if (client == "gemini") return new GeminiClient(def, url, Key, "gemini-model", 10);
                return new OpenAiClient(def, url, Key, "openai-model", 10);
            }
        }
    }
}
