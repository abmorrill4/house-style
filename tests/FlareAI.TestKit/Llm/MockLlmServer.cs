using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.TestKit.Llm
{
    /// <summary>What the mock server does with one request.</summary>
    public sealed class MockReply
    {
        public enum Kinds { Ok, Error, Malformed, TruncatedBody, Hang, Redirect, Raw, Stall, Trickle }

        public Kinds Kind { get; private set; }
        public int Status { get; private set; }
        public string Text { get; private set; }
        public string StopReason { get; private set; }
        public string ErrorType { get; private set; }
        public string Message { get; private set; }
        /// <summary>Delay before answering (a slow model or gateway).</summary>
        public int DelayMs { get; private set; }
        /// <summary>Where a redirect points.</summary>
        public string Location { get; private set; }

        /// <summary>A Retry-After header to send with the reply.</summary>
        public string RetryAfter { get; set; }

        /// <summary>A 3xx answer that points at <paramref name="location"/>.</summary>
        public static MockReply Redirect(string location, int status = 302) { return new MockReply { Kind = Kinds.Redirect, Status = status, Location = location }; }

        /// <summary>A completion with this text, shaped for the endpoint called (Anthropic messages or gateway chat completions).</summary>
        public static MockReply Ok(string text, string stopReason = "end_turn") { return new MockReply { Kind = Kinds.Ok, Status = 200, Text = text, StopReason = stopReason }; }

        /// <summary>An error body in the endpoint's shape: <c>{"type":"error","error":{"type","message"}}</c> or <c>{"error":{"type","message"}}</c>.</summary>
        public static MockReply Error(int status, string type, string message) { return new MockReply { Kind = Kinds.Error, Status = status, ErrorType = type, Message = message }; }

        /// <summary>This body exactly, for a provider whose shapes the mock doesn't build.</summary>
        public static MockReply Json(string body, int status = 200) { return new MockReply { Kind = Kinds.Raw, Status = status, Text = body }; }

        public static MockReply Unauthorized() { return Error(401, "authentication_error", "invalid x-api-key"); }
        public static MockReply ModelDenied() { return Error(403, "permission_error", "model not allowed for this key"); }
        public static MockReply RateLimited() { return Error(429, "rate_limit_error", "Number of request tokens has exceeded your per-minute rate limit"); }
        public static MockReply ServerError(int status = 500) { return Error(status, status == 529 ? "overloaded_error" : "api_error", status == 529 ? "Overloaded" : "Internal server error"); }

        /// <summary>HTTP 200 whose body is not JSON.</summary>
        public static MockReply Malformed() { return new MockReply { Kind = Kinds.Malformed, Status = 200 }; }

        /// <summary>HTTP 200 that announces the full body length, sends half of it, and drops the connection.</summary>
        public static MockReply TruncatedBody(string text = "{\"findings\":[]}") { return new MockReply { Kind = Kinds.TruncatedBody, Status = 200, Text = text, StopReason = "end_turn" }; }

        /// <summary>Never answers until the server stops (exercises client timeouts).</summary>
        public static MockReply Hang() { return new MockReply { Kind = Kinds.Hang }; }

        /// <summary>HTTP 200 with its headers and the first byte of the body, then nothing until the server stops.</summary>
        public static MockReply Stall() { return new MockReply { Kind = Kinds.Stall, Status = 200 }; }

        /// <summary>HTTP 200 whose body arrives a byte at a time, <paramref name="everyMs"/> apart, and never ends.</summary>
        public static MockReply Trickle(int everyMs = 100) { return new MockReply { Kind = Kinds.Trickle, Status = 200, IntervalMs = everyMs }; }

        /// <summary>Between the bytes of a trickled body.</summary>
        public int IntervalMs { get; private set; }

        /// <summary>The same reply after <paramref name="ms"/> milliseconds.</summary>
        public MockReply After(int ms)
        {
            return new MockReply { Kind = Kind, Status = Status, Text = Text, StopReason = StopReason, ErrorType = ErrorType, Message = Message, Location = Location, RetryAfter = RetryAfter, IntervalMs = IntervalMs, DelayMs = ms };
        }
    }

    /// <summary>One request the mock received. Header values are kept in memory only, for assertions.</summary>
    public sealed class MockRequest
    {
        public string Path { get; set; }
        public string Method { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        public string Body { get; set; }
        public bool IsGateway { get { return Path.EndsWith("/chat/completions", StringComparison.Ordinal); } }
    }

    /// <summary>
    /// A localhost <see cref="HttpListener"/> that answers like the Anthropic Messages API (<c>/v1/messages</c>) or the
    /// Bifrost gateway (<c>/v1/chat/completions</c>, OpenAI-shaped), so AnthropicClient and BifrostClient run for real
    /// against 401, 403 model denied, 429, 5xx, malformed JSON, a truncated body and slow answers. Replies queued with
    /// <see cref="Enqueue"/> are used in order, then <see cref="Default"/>.
    /// </summary>
    public sealed class MockLlmServer : IDisposable
    {
        private HttpListener _listener;
        private readonly Queue<MockReply> _queue = new Queue<MockReply>();
        private readonly List<MockRequest> _received = new List<MockRequest>();
        private readonly object _gate = new object();
        private readonly ManualResetEvent _stopping = new ManualResetEvent(false);
        private readonly Thread _thread;

        public MockLlmServer()
        {
            FlareAI.TestKit.PoolFloor.Raise();
            for (var attempt = 0; ; attempt++)
            {
                Port = FreePort();
                BaseUrl = "http://127.0.0.1:" + Port;
                _listener = new HttpListener();   // a failed Start() disposes the listener: use a fresh one per attempt
                _listener.Prefixes.Add(BaseUrl + "/");
                try { _listener.Start(); break; }
                catch (HttpListenerException) { try { _listener.Close(); } catch (Exception) { } if (attempt >= 20) throw; }   // another test process took the port
            }
            Default = MockReply.Ok("{}");
            _thread = new Thread(Loop) { IsBackground = true, Name = "MockLlmServer" };
            _thread.Start();
        }

        public int Port { get; private set; }
        /// <summary>Base URL for AnthropicClient (it appends /v1/messages) or BifrostClient (it appends /v1/chat/completions).</summary>
        public string BaseUrl { get; private set; }
        public MockReply Default { get; set; }
        /// <summary>
        /// What a gateway's model list (GET /v1/models) holds. Null answers 404, as a gateway without one does. A request
        /// for the list is counted in <see cref="ListRequests"/> and is not in <see cref="Received"/>.
        /// </summary>
        public string[] Models { get; set; }
        /// <summary>The list starts to arrive and then the connection is dropped, or (true) goes on a byte at a time without an end.</summary>
        public bool? ListNeverEnds { get; set; }
        /// <summary>When set, a request for a gateway's list is answered with this reply, as any other request would be.</summary>
        public MockReply ListReply { get; set; }
        private int _listRequests;
        public int ListRequests { get { return Thread.VolatileRead(ref _listRequests); } }
        /// <summary>Bytes a stalled or trickled reply has sent so far.</summary>
        public volatile int TrickledBytes;
        /// <summary>The longest wait between two trickled bytes. A busy computer can stretch it past a client's timeout.</summary>
        public long TrickleLongestGapMs;

        public IList<MockRequest> Received { get { lock (_gate) return _received.ToArray(); } }

        public MockLlmServer Enqueue(params MockReply[] replies)
        {
            lock (_gate) foreach (var r in replies) _queue.Enqueue(r);
            return this;
        }

        public void Dispose()
        {
            _stopping.Set();
            try { _listener.Stop(); } catch (Exception) { }
            try { _listener.Close(); } catch (Exception) { }
            _thread.Join(2000);
        }

        private void Loop()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = _listener.GetContext(); }
                catch (Exception) { return; }
                new Thread(() => Serve(ctx)) { IsBackground = true, Name = "mock server request" }.Start();   // not the thread pool: a starved pool delayed answers past the client's timeout (#396)
            }
        }

        private void Serve(HttpListenerContext ctx)
        {
            try
            {
                var req = new MockRequest { Path = ctx.Request.Url.AbsolutePath, Method = ctx.Request.HttpMethod, Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
                foreach (string h in ctx.Request.Headers) req.Headers[h] = ctx.Request.Headers[h];
                using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) req.Body = r.ReadToEnd();
                var isList = req.Method == "GET" && req.Path == "/v1/models" && req.Headers.ContainsKey("x-bf-vk");
                if (isList) Interlocked.Increment(ref _listRequests);
                if (isList && ListReply == null)
                {
                    if (ListNeverEnds != null)
                    {
                        ctx.Response.SendChunked = true;
                        do { ctx.Response.OutputStream.WriteByte((byte)' '); ctx.Response.OutputStream.Flush(); } while (ListNeverEnds == true && !_stopping.WaitOne(100));
                        ctx.Response.Abort();
                        return;
                    }
                    var models = Models;
                    var list = Encoding.UTF8.GetBytes(models == null ? "{}" : new JObject { ["data"] = new JArray(Array.ConvertAll(models, m => (object)new JObject { ["id"] = m })) }.ToString(Formatting.None));
                    ctx.Response.StatusCode = models == null ? 404 : 200;
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = list.Length;
                    ctx.Response.OutputStream.Write(list, 0, list.Length);
                    ctx.Response.Close();
                    return;
                }
                MockReply reply;
                lock (_gate)
                {
                    if (!isList) _received.Add(req);
                    reply = isList ? ListReply : _queue.Count > 0 ? _queue.Dequeue() : Default;
                }
                if (reply.Kind == MockReply.Kinds.Hang) { _stopping.WaitOne(); ctx.Response.Abort(); return; }
                if (reply.DelayMs > 0 && _stopping.WaitOne(reply.DelayMs)) { ctx.Response.Abort(); return; }

                if (reply.Kind == MockReply.Kinds.Redirect)
                {
                    ctx.Response.StatusCode = reply.Status;
                    ctx.Response.RedirectLocation = reply.Location;
                    ctx.Response.Close();
                    return;
                }

                if (reply.Kind == MockReply.Kinds.Stall || reply.Kind == MockReply.Kinds.Trickle)
                {
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.SendChunked = true;
                    var sinceLast = System.Diagnostics.Stopwatch.StartNew();
                    do
                    {
                        ctx.Response.OutputStream.WriteByte((byte)' ');
                        ctx.Response.OutputStream.Flush();
                        if (TrickledBytes > 0) TrickleLongestGapMs = Math.Max(TrickleLongestGapMs, sinceLast.ElapsedMilliseconds);
                        sinceLast.Restart();
                        TrickledBytes++;
                    }
                    while (reply.Kind == MockReply.Kinds.Trickle && !_stopping.WaitOne(reply.IntervalMs));
                    _stopping.WaitOne();
                    ctx.Response.Abort();
                    return;
                }

                var model = ModelOf(req.Body);
                string body;
                switch (reply.Kind)
                {
                    case MockReply.Kinds.Raw: body = reply.Text; break;
                    case MockReply.Kinds.Error: body = ErrorBody(req.IsGateway, reply); break;
                    case MockReply.Kinds.Malformed: body = "<html><body>502 Bad Gateway</body></html>"; break;
                    default: body = OkBody(req.IsGateway, model, reply); break;
                }
                var bytes = Encoding.UTF8.GetBytes(body);
                ctx.Response.StatusCode = reply.Status;
                if (reply.RetryAfter != null) ctx.Response.AddHeader("Retry-After", reply.RetryAfter);
                ctx.Response.ContentType = reply.Kind == MockReply.Kinds.Malformed ? "text/html" : "application/json";
                ctx.Response.ContentLength64 = bytes.Length;
                if (reply.Kind == MockReply.Kinds.TruncatedBody)
                {
                    ctx.Response.OutputStream.Write(bytes, 0, bytes.Length / 2);
                    ctx.Response.OutputStream.Flush();
                    ctx.Response.Abort();
                    return;
                }
                ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
                ctx.Response.Close();
            }
            catch (Exception)
            {
                try { ctx.Response.Abort(); } catch (Exception) { }
            }
        }

        private static string ModelOf(string body)
        {
            try { return (string)JObject.Parse(body)["model"]; } catch (Exception) { return null; }
        }

        private static string OkBody(bool gateway, string model, MockReply reply)
        {
            if (gateway)
            {
                var finish = reply.StopReason == "max_tokens" ? "length" : reply.StopReason == "refusal" ? "content_filter" : "stop";
                return new JObject
                {
                    ["id"] = "chatcmpl-mock",
                    ["object"] = "chat.completion",
                    ["model"] = model,
                    ["choices"] = new JArray(new JObject { ["index"] = 0, ["message"] = new JObject { ["role"] = "assistant", ["content"] = reply.Text }, ["finish_reason"] = finish }),
                    ["usage"] = new JObject { ["prompt_tokens"] = 120, ["completion_tokens"] = 30, ["total_tokens"] = 150 }
                }.ToString(Formatting.None);
            }
            return new JObject
            {
                ["id"] = "msg_mock",
                ["type"] = "message",
                ["role"] = "assistant",
                ["model"] = model,
                ["content"] = new JArray(new JObject { ["type"] = "text", ["text"] = reply.Text }),
                ["stop_reason"] = reply.StopReason,
                ["usage"] = new JObject { ["input_tokens"] = 120, ["output_tokens"] = 30, ["cache_read_input_tokens"] = 0, ["cache_creation_input_tokens"] = 0 }
            }.ToString(Formatting.None);
        }

        private static string ErrorBody(bool gateway, MockReply reply)
        {
            var error = new JObject { ["type"] = reply.ErrorType, ["message"] = reply.Message };
            if (gateway) return new JObject { ["error"] = error, ["is_bifrost_error"] = true, ["status_code"] = reply.Status }.ToString(Formatting.None);
            return new JObject { ["type"] = "error", ["error"] = error }.ToString(Formatting.None);
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }
    }
}
