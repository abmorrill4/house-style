using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Bench.Grammar
{
    /// <summary>One reply, as it is kept in tests/grammar/replies: the model's text and what it cost. Never the request.</summary>
    internal sealed class Reply
    {
        [JsonIgnore]
        public string Prompt;
        public string Key, Text, Model, Stop;
        public int Input, Output, CacheRead, CacheWrite, CacheWrite1h, Ms;

        public LlmResponse Response()
        {
            return new LlmResponse
            {
                Text = Text, Model = Model, StopReason = Stop, InputTokens = Input, OutputTokens = Output,
                CacheReadTokens = CacheRead, CacheWriteTokens = CacheWrite, CacheWrite1hTokens = CacheWrite1h
            };
        }
    }

    /// <summary>
    /// Replies by request. A request's key covers the model, the built-in instructions, the user message, the schema and the
    /// settings sent with them, and leaves out the style guide's rules, so an edit to a rule keeps the recording good.
    /// </summary>
    internal sealed class Recording
    {
        private readonly string _file;
        private readonly Dictionary<string, Reply> _replies = new Dictionary<string, Reply>(StringComparer.Ordinal);
        private readonly HashSet<string> _used = new HashSet<string>(StringComparer.Ordinal);
        private readonly object _gate = new object();

        public Recording(string file)
        {
            _file = file;
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8).Where(l => l.Length > 0))
            {
                var r = JsonConvert.DeserializeObject<Reply>(line);
                _replies[r.Key] = r;
            }
        }

        /// <summary>The request without the passage: the model, effort, instructions, schema and temperature.</summary>
        public static string PromptOf(LlmRequest request)
        {
            var system = request.System ?? "";
            var guide = system.IndexOf("Style guide:", StringComparison.Ordinal);
            return Stamp.Hash(request.Model + "\n" + request.Effort + "\n" + Lines(guide < 0 ? system : system.Substring(0, guide)) + "\n" +
                              (request.Schema == null ? "" : request.Schema.ToString()) + "\n" + request.Temperature);
        }

        public static string KeyOf(LlmRequest request)
        {
            var system = request.System ?? "";
            var guide = system.IndexOf("Style guide:", StringComparison.Ordinal);
            var o = new JObject
            {
                ["model"] = request.Model,
                ["effort"] = request.Effort,
                ["system"] = Lines(guide < 0 ? system : system.Substring(0, guide)),
                ["user"] = Lines(request.User),
                ["schema"] = request.Schema
            };
            if (request.Temperature != null) o["temperature"] = request.Temperature;
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(o.ToString(Formatting.None))).Take(16).Select(b => b.ToString("x2")).ToArray());
        }

        private static string Lines(string s) { return (s ?? "").Replace("\r\n", "\n"); }

        private readonly Dictionary<string, object> _asking = new Dictionary<string, object>(StringComparer.Ordinal);

        public object Asking(string key)
        {
            lock (_gate)
            {
                object o;
                if (!_asking.TryGetValue(key, out o)) _asking[key] = o = new object();
                return o;
            }
        }

        public Reply Find(string key)
        {
            lock (_gate)
            {
                Reply r;
                if (_replies.TryGetValue(key, out r)) _used.Add(key);
                return r;
            }
        }

        /// <summary>Replies recorded by this run: the live calls it made, and what their tokens cost at list price.</summary>
        public int Added;
        public double Usd;

        /// <summary>Requests with no recorded reply and no live client to ask. The pipeline goes on without them.</summary>
        public int Missing;

        /// <summary>Calls tried again after a failure, and calls that never succeeded.</summary>
        public int Retries, Unresolved;

        public void Add(Reply r)
        {
            lock (_gate)
            {
                Added++;
                bool priced;
                Usd += Usage.Usd(r.Model, r.Response(), out priced);
                _replies[r.Key] = r;
                _used.Add(r.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(_file));
                File.AppendAllText(_file, JsonConvert.SerializeObject(r, Formatting.None) + "\n");
            }
        }

        /// <summary>Rewrites the file in key order without the replies no request asked for.</summary>
        public void Prune()
        {
            lock (_gate)
                File.WriteAllText(_file, string.Concat(_used.OrderBy(k => k, StringComparer.Ordinal).Select(k => JsonConvert.SerializeObject(_replies[k], Formatting.None) + "\n").ToArray()));
        }
    }

    /// <summary>Answers from the recording; calls the model for what isn't recorded, when a live client is given.</summary>
    internal sealed class RecordedClient : ILlmClient
    {
        private readonly Recording _recording;
        private readonly ILlmClient _live;
        private readonly ILlmClient _wire;

        /// <param name="wire">Builds the request bodies when there is no live client; it is never called.</param>
        public RecordedClient(Recording recording, ILlmClient live, ILlmClient wire)
        {
            _recording = recording;
            _live = live;
            _wire = live ?? wire;
        }

        /// <summary>Which recording this client reads, where one run has several.</summary>
        public string Name;

        /// <summary>Every reply this client gave, recorded or live, in order.</summary>
        public readonly List<Reply> Calls = new List<Reply>();

        public string Wire(LlmRequest request) { return _wire.Wire(request); }

        public LlmResponse Complete(LlmRequest request)
        {
            var key = Recording.KeyOf(request);
            Reply reply;
            // Two variants asking the same at once share the one answer.
            lock (_recording.Asking(key))
            if ((reply = _recording.Find(key)) == null)
            {
                if (_live == null) Interlocked.Increment(ref _recording.Missing);
                if (_live == null) throw new LlmException("No recorded reply for this request. Run the grammar bench with --live.", 0, null, LlmFailure.Contract);
                var watch = Stopwatch.StartNew();
                var r = Send(request);
                reply = new Reply
                {
                    Key = key, Text = r.Text, Model = r.Model, Stop = r.StopReason, Input = r.InputTokens, Output = r.OutputTokens,
                    CacheRead = r.CacheReadTokens, CacheWrite = r.CacheWriteTokens, CacheWrite1h = r.CacheWrite1hTokens, Ms = (int)watch.ElapsedMilliseconds
                };
                _recording.Add(reply);
            }
            reply.Prompt = Recording.PromptOf(request);
            lock (Calls) Calls.Add(reply);
            return reply.Response();
        }

        /// <summary>How long one call is tried before it counts as never answered.</summary>
        private static readonly TimeSpan GiveUp = TimeSpan.FromMinutes(30);

        // A call that fails would score as a passage the model left alone, which lowers recall and raises the clean share. So
        // one that the gateway turns away, cuts off or answers with nothing is tried again until it answers.
        // The gateway is shared, so live calls leave no faster than this, retries included. HS_BENCH_PER_MINUTE sets it.
        private static readonly double Spacing = 60000.0 / Math.Max(1, int.TryParse(Environment.GetEnvironmentVariable("HS_BENCH_PER_MINUTE"), out var rate) ? rate : 100);
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static double _next;

        private static void Pace()
        {
            double wait;
            lock (Clock)
            {
                var now = Clock.Elapsed.TotalMilliseconds;
                _next = Math.Max(_next, now);
                wait = _next - now;
                _next += Spacing;
            }
            if (wait > 0) Thread.Sleep((int)wait);
        }

        private LlmResponse Send(LlmRequest request)
        {
            var since = Stopwatch.StartNew();
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Pace();
                    var response = _live.Complete(request);
                    if (string.IsNullOrWhiteSpace(response.Text)) throw new LlmException("The reply was empty.", 0, null, LlmFailure.Network);
                    return response;
                }
                catch (LlmException ex) when ((ex.Failure == LlmFailure.Network || ex.StatusCode == 429 || ex.StatusCode >= 500) && since.Elapsed < GiveUp)
                {
                    Interlocked.Increment(ref _recording.Retries);
                    // Longer each time, and spread out so that the waiting calls don't come back together.
                    var wait = Math.Min(30000, 1000 << Math.Min(attempt, 5));
                    Thread.Sleep(wait + Math.Abs(Guid.NewGuid().GetHashCode() % wait));
                }
                catch (LlmException)
                {
                    Interlocked.Increment(ref _recording.Unresolved);
                    throw;
                }
            }
        }
    }

    /// <summary>The spell checker's answers, kept in a file so that a replay scores the same on every computer.</summary>
    internal sealed class RecordedSpelling : ISpelling
    {
        private readonly string _file;
        private readonly SortedDictionary<string, string> _answers = new SortedDictionary<string, string>(StringComparer.Ordinal);
        private bool _changed;
        private readonly bool _ask;

        /// <summary>Words asked about that the file has no answer for, when this computer's spell checker isn't asked.</summary>
        public int Missing;

        public RecordedSpelling(string file, bool ask = true)
        {
            _file = file;
            _ask = ask;
            if (File.Exists(file)) _answers = new SortedDictionary<string, string>(JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(file, Encoding.UTF8)), StringComparer.Ordinal);
        }

        public bool? IsWord(string word, string language)
        {
            var a = Get("w|" + language + "|" + word, () => { var x = WindowsSpelling.Instance.IsWord(word, language); return x == null ? "?" : x == true ? "y" : "n"; });
            return a == "?" ? (bool?)null : a == "y";
        }

        public IList<string> Suggest(string word, string language)
        {
            var a = Get("s|" + language + "|" + word, () => string.Join("\t", WindowsSpelling.Instance.Suggest(word, language).Take(5).ToArray()));
            return a.Length == 0 ? new string[0] : a.Split('\t');
        }

        private string Get(string key, Func<string> ask)
        {
            lock (_answers)
            {
                string a;
                if (_answers.TryGetValue(key, out a)) return a;
                if (!_ask)
                {
                    Missing++;
                    return key.StartsWith("w|", StringComparison.Ordinal) ? "?" : "";
                }
                _changed = true;
                return _answers[key] = ask();
            }
        }

        public void Save()
        {
            if (!_changed) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            File.WriteAllText(_file, JsonConvert.SerializeObject(_answers, Formatting.Indented).Replace("\r\n", "\n") + "\n");
        }
    }
}
