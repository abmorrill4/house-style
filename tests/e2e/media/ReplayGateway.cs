// A recorded-answer gateway for screenshots and clips that use AI. House Style's Bifrost transport POSTs
// {base}/v1/chat/completions with its virtual key in x-bf-vk. With the plugin's gateway setting at http://127.0.0.1:<port>:
//   record: a request not yet recorded is forwarded to the real gateway (Upstream) and its answer saved with how long it took;
//           one already recorded is replayed, so a recording is made once and kept;
//   replay: the saved answer for the same request body comes back after the same wait, so two takes show the same AI output.
//           No key is needed. A request with no recording gets a 502 and counts as a miss.
//   script: the answers script.<n>.body in Dir come back in order, whatever was asked, for a test about what House Style
//           does with an answer in a conversation, where every request holds the ones before it.
// Recordings are files in Dir: <hash of the body>.<n>.body and .<n>.meta ("status ms"), and <hash>.request.json.
// They go into a public repo, so an answer keeps only what replay needs (Clean) and only a 200 is kept: a gateway's
// answer also carries the account's ids, rate limits and response headers, and its errors carry details of their own.
// index.jsonl logs every request, and <hash>.missed.json keeps one that had no recording. Neither is committed. Keys and
// headers are never written.
// Windows PowerShell 5.1 compiles this with Add-Type. A TcpListener needs no admin, unlike HttpListener.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

public static class ReplayGateway
{
    public static string Mode, Dir, Upstream;
    static TcpListener listener;
    static readonly object gate = new object();
    static readonly Dictionary<string, int> served = new Dictionary<string, int>();
    public static int Requests, Misses;
    // The longest a replay waits before answering. Docs clips keep the recorded wait; live tests cap it.
    public static int MaxDelayMs = int.MaxValue;
    public static bool Instant;   // a test doesn't wait as long as the recorded answer took

    public static void Start(int port, string mode, string dir, string upstream)
    {
        Mode = mode; Dir = dir; Upstream = (upstream ?? "").TrimEnd('/');
        Directory.CreateDirectory(dir);
        listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        new Thread(() => { while (true) { TcpClient c; try { c = listener.AcceptTcpClient(); } catch { return; } ThreadPool.QueueUserWorkItem(_ => Handle(c)); } }) { IsBackground = true }.Start();
    }

    public static void Stop() { try { if (listener != null) listener.Stop(); } catch { } listener = null; lock (gate) { served.Clear(); Requests = 0; Misses = 0; } }

    /// <summary>The requests asked for since Start.</summary>
    public static string[] Asked() { lock (gate) { var keys = new string[served.Count]; served.Keys.CopyTo(keys, 0); return keys; } }

    static string Hash(byte[] body)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(body)).Replace("-", "").ToLowerInvariant().Substring(0, 32);
    }

    static string Esc(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }

    static void Handle(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            try
            {
                // Request line and headers, then the body by Content-Length.
                var head = new MemoryStream();
                while (true)   // up to the blank line that ends the headers
                {
                    int b = stream.ReadByte(); if (b < 0) return; head.WriteByte((byte)b);
                    var a = head.GetBuffer(); long n = head.Length;
                    if (n >= 4 && a[n - 4] == 13 && a[n - 3] == 10 && a[n - 2] == 13 && a[n - 1] == 10) break;
                }
                var lines = Encoding.ASCII.GetString(head.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);
                var reqLine = lines[0].Split(' ');
                // House Style asks which models the gateway allows. Answer as a gateway without a list, so it asks for its default model.
                if (reqLine[0] == "GET") { Respond(stream, 404, "{\"error\":{\"message\":\"replay gateway: no model list\"}}"); return; }
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++) { int k = lines[i].IndexOf(':'); if (k > 0) headers[lines[i].Substring(0, k).Trim()] = lines[i].Substring(k + 1).Trim(); }
                int len = headers.ContainsKey("Content-Length") ? int.Parse(headers["Content-Length"]) : 0;
                var body = new byte[len]; int got = 0;
                while (got < len) { int n = stream.Read(body, got, len - got); if (n <= 0) break; got += n; }
                string path = reqLine.Length > 1 ? reqLine[1] : "/";
                string key = Mode == "script" ? "script" : Hash(body);
                int status; string text; long ms;
                // Record mode keeps what it has: a request already recorded is replayed, so the AI output stays the one first recorded.
                bool have = File.Exists(Path.Combine(Dir, key + ".0.body"));
                bool forwarded = Mode == "record" && !have;
                if (forwarded)
                {
                    Forward(path, headers, body, out status, out text, out ms);
                    if (status == 200) text = Clean(text);   // the recording run sees what a replay will
                }
                else Replay(key, out status, out text, out ms);
                // What a miss asked for, to compare with the saved *.request.json files.
                if (status == 502 && Mode != "record") File.WriteAllBytes(Path.Combine(Dir, key + ".missed.json"), body);
                lock (gate)
                {
                    Requests++;
                    if (status == 502 && Mode != "record") Misses++;
                    File.AppendAllText(Path.Combine(Dir, "index.jsonl"), "{\"t\":\"" + DateTime.UtcNow.ToString("o") + "\",\"mode\":\"" + Mode + "\",\"path\":\"" + Esc(path) + "\",\"key\":\"" + key + "\",\"status\":" + status + ",\"ms\":" + ms + ",\"bytes\":" + len + "}\n");
                    if (forwarded) Save(Dir, key, status, text, ms, body);
                }
                Respond(stream, status, text);
            }
            catch (Exception ex) { try { Respond(stream, 500, "{\"error\":{\"message\":\"replay gateway: " + Esc(ex.Message) + "\"}}"); } catch { } }
        }
    }

    /// <summary>The parts of a chat completion that House Style reads. Everything else is left out.</summary>
    public static string Clean(string answer)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        var from = (Dictionary<string, object>)json.DeserializeObject(answer);
        var kept = Only(from, "object", "model", "usage");
        object choices;
        if (from.TryGetValue("choices", out choices))
        {
            var list = new List<object>();
            foreach (Dictionary<string, object> choice in (object[])choices)
            {
                var c = Only(choice, "index", "finish_reason");
                object message;
                if (choice.TryGetValue("message", out message)) c["message"] = Only((Dictionary<string, object>)message, "role", "content", "refusal");
                list.Add(c);
            }
            kept["choices"] = list;
        }
        return json.Serialize(kept);
    }

    static Dictionary<string, object> Only(Dictionary<string, object> from, params string[] names)
    {
        var kept = new Dictionary<string, object>();
        foreach (var name in names) { object value; if (from.TryGetValue(name, out value)) kept[name] = value; }
        return kept;
    }

    /// <summary>Records one answer, cleaned. An answer that isn't a 200 is not recorded.</summary>
    public static bool Save(string dir, string key, int status, string answer, long ms, byte[] request)
    {
        if (status != 200) return false;
        var text = Clean(answer);
        int n = 0; while (File.Exists(Path.Combine(dir, key + "." + n + ".body"))) n++;
        File.WriteAllText(Path.Combine(dir, key + "." + n + ".body"), text, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, key + "." + n + ".meta"), status + " " + ms);
        if (n == 0) File.WriteAllBytes(Path.Combine(dir, key + ".request.json"), request);
        return true;
    }

    static void Forward(string path, Dictionary<string, string> headers, byte[] body, out int status, out string text, out long ms)
    {
        var sw = Stopwatch.StartNew();
        var http = (HttpWebRequest)WebRequest.Create(Upstream + path);
        http.Method = "POST"; http.ContentType = "application/json"; http.Timeout = 300000; http.ReadWriteTimeout = 300000;
        foreach (var h in new[] { "x-bf-vk", "x-api-key", "anthropic-version" }) if (headers.ContainsKey(h)) http.Headers[h] = headers[h];
        http.ContentLength = body.Length;
        using (var s = http.GetRequestStream()) s.Write(body, 0, body.Length);
        try
        {
            using (var resp = (HttpWebResponse)http.GetResponse()) { status = (int)resp.StatusCode; text = new StreamReader(resp.GetResponseStream(), Encoding.UTF8).ReadToEnd(); }
        }
        catch (WebException wex)
        {
            var resp = wex.Response as HttpWebResponse; if (resp == null) throw;
            status = (int)resp.StatusCode; text = new StreamReader(resp.GetResponseStream(), Encoding.UTF8).ReadToEnd();
        }
        ms = sw.ElapsedMilliseconds;
    }

    static void Replay(string key, out int status, out string text, out long ms)
    {
        int i;
        lock (gate) { served.TryGetValue(key, out i); served[key] = i + 1; }
        int last = -1; while (File.Exists(Path.Combine(Dir, key + "." + (last + 1) + ".body"))) last++;
        if (last < 0) { status = 502; text = "{\"error\":{\"message\":\"replay gateway: no recording for this request\"}}"; ms = 0; return; }
        int n = Math.Min(i, last);
        var meta = File.ReadAllText(Path.Combine(Dir, key + "." + n + ".meta")).Split(' ');
        status = int.Parse(meta[0]); ms = long.Parse(meta[1]);
        text = File.ReadAllText(Path.Combine(Dir, key + "." + n + ".body"), Encoding.UTF8);
        if (!Instant) Thread.Sleep((int)Math.Min(ms, MaxDelayMs));
    }

    static void Respond(Stream stream, int status, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var head = "HTTP/1.1 " + status + " " + (status == 200 ? "OK" : "Error") + "\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n";
        var h = Encoding.ASCII.GetBytes(head);
        stream.Write(h, 0, h.Length); stream.Write(bytes, 0, bytes.Length); stream.Flush();
    }
}
