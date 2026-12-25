using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;
using Newtonsoft.Json;

namespace FlareAI.Core.Feedback
{
    /// <summary>What a report says about this install: the same for every report in a session.</summary>
    public sealed class ReportContext
    {
        public string ClientId { get; set; }
        public string PluginVersion { get; set; }
        public string FlareVersion { get; set; }
        public string Os { get; set; }
        /// <summary>The diagnostics log whose end is attached (null: none).</summary>
        public string DiagLogPath { get; set; }
        /// <summary>The settings in effect. Only the fields in <see cref="ReportBuilder.SafeSettings"/> are read.</summary>
        public PluginSettings Settings { get; set; }

        /// <summary>This install: its client id, the plugin and Flare versions, Windows, diag.log and the saved settings.</summary>
        public static ReportContext Current(string pluginVersion, string flareVersion)
        {
            return new ReportContext
            {
                ClientId = PluginSettings.EnsureClientId(),
                PluginVersion = pluginVersion,
                FlareVersion = flareVersion,
                Os = Environment.OSVersion.VersionString + (Environment.Is64BitProcess ? " (64-bit)" : " (32-bit)") + ", .NET " + Environment.Version,
                DiagLogPath = Diagnostics.LogPath,
                Settings = PluginSettings.Load()
            };
        }
    }

    /// <summary>An issue as a false positive report names it (<see cref="ReportBuilder.Flagged"/>).</summary>
    public sealed class FlaggedIn
    {
        public string Words { get; set; }
        /// <summary>Sent only when the writer ticks the box.</summary>
        public string Sentence { get; set; }
    }

    /// <summary>
    /// Builds the reports House Style sends (issue #124), exactly as the service accepts them: known fields only, every
    /// text cut to the service's limits, control characters removed. Nothing secret goes in: settings are copied field by
    /// field from a short list of harmless ones (never the key, the gateway address or folder paths), and every text is
    /// scrubbed of the API key and anything that looks like a key or token. Topic text is never added here; the writer's
    /// own words (what happened, a note) and the end of diag.log are.
    /// </summary>
    public static class ReportBuilder
    {
        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Newtonsoft.Json.Formatting.Indented,
            StringEscapeHandling = StringEscapeHandling.Default
        };

        /// <summary>An error report for an exception in House Style.</summary>
        /// <param name="whatFailed">The plain sentence the writer saw ("House Style couldn't lint the project.").</param>
        /// <param name="userNote">What the writer was doing, if they said; null otherwise.</param>
        public static ReportPayload ForError(ReportContext ctx, Exception ex, string whatFailed, string userNote, bool automatic)
        {
            var secrets = Secrets(ctx);
            ex = ErrorKinds.Unwrap(ex);
            var r = Base(ctx, ReportPayload.KindError, automatic);
            r.WhatHappened = Text(RedactNames(Anonymize(whatFailed, ctx.Settings)), FeedbackLimits.Text, true, secrets);
            r.UserNote = Text(userNote, FeedbackLimits.Text, true, secrets);
            r.Exception = new ExceptionInfo
            {
                Type = Text(ex == null ? "Unknown" : ex.GetType().FullName, FeedbackLimits.ExceptionType, false, secrets) ?? "Unknown",
                Message = Text(ex == null ? "" : RedactNames(Anonymize(Diagnostics.WithoutQuotedText(ex.Message), ctx.Settings)), FeedbackLimits.ExceptionMessage, true, secrets) ?? "",
                Stack = Text(ex == null ? "" : RedactNames(Anonymize(Diagnostics.WithoutQuotedText(ex.ToString()), ctx.Settings)), FeedbackLimits.Stack, true, secrets) ?? ""
            };
            r.DiagLogTail = DiagTail(ctx.DiagLogPath, secrets, ctx.Settings);
            r.Settings = SafeSettings(ctx.Settings);
            return r;
        }

        /// <summary>A report the writer wrote (Report a Problem). Diagnostic details (log end and settings) only when asked.</summary>
        public static ReportPayload ForProblem(ReportContext ctx, string whatHappened, string expected, bool includeDiagnostics)
        {
            var secrets = Secrets(ctx);
            var r = Base(ctx, ReportPayload.KindProblem, false);
            r.WhatHappened = Text(whatHappened, FeedbackLimits.Text, true, secrets);
            r.Expected = Text(expected, FeedbackLimits.Text, true, secrets);
            if (includeDiagnostics)
            {
                r.DiagLogTail = DiagTail(ctx.DiagLogPath, secrets, ctx.Settings);
                r.Settings = SafeSettings(ctx.Settings);
            }
            else
            {
                r.FlareVersion = null;
                r.Os = null;
            }
            return r;
        }

        /// <summary>A false positive: the rule, the flagged words, the reason, and the sentence around them only when the writer ticks it.</summary>
        public static FalsePositivePayload ForFalsePositive(ReportContext ctx, string ruleId, string ruleName, string reason, string flaggedText, string context, string note)
        {
            var secrets = Secrets(ctx);
            return new FalsePositivePayload
            {
                ClientId = ctx.ClientId,
                PluginVersion = Version(ctx.PluginVersion),
                RuleId = RuleIdOf(ruleId),
                RuleName = Text(ruleName, FeedbackLimits.RuleName, false, secrets) ?? RuleIdOf(ruleId),
                Reason = Array.IndexOf(FalsePositiveReason.All, reason) >= 0 ? reason : FalsePositiveReason.TextCorrect,
                FlaggedText = Text(flaggedText, FeedbackLimits.FlaggedText, true, secrets) ?? "(empty)",
                Context = Text(context, FeedbackLimits.FpContext, true, secrets),
                Note = Text(note, FeedbackLimits.FpNote, true, secrets)
            };
        }

        /// <summary>The exact JSON that is sent: shown in Details and Preview, posted by <see cref="FeedbackClient"/>, saved in a report zip.</summary>
        public static string ToJson(object payload) { return JsonConvert.SerializeObject(payload, Json); }

        private static ReportPayload Base(ReportContext ctx, string kind, bool automatic)
        {
            return new ReportPayload
            {
                Kind = kind,
                ClientId = ctx.ClientId,
                PluginVersion = Version(ctx.PluginVersion),
                FlareVersion = Text(ctx.FlareVersion, FeedbackLimits.FlareVersion, false, null),
                Os = Text(ctx.Os, FeedbackLimits.Os, false, null),
                Automatic = automatic
            };
        }

        // ---- settings: a whitelist, never a blacklist ---------------------------------------------------------------

        /// <summary>
        /// The settings a report carries, copied one by one from fields that can't hold a secret or a person's name: on/off
        /// choices, numbers and model names. The API key, the gateway address, folder paths and the email address are never
        /// read; where they matter only whether they are set is sent. A new setting is left out until it is added here.
        /// </summary>
        public static SortedDictionary<string, object> SafeSettings(PluginSettings s)
        {
            var d = new SortedDictionary<string, object>(StringComparer.Ordinal);
            if (s == null) return d;
            var def = s.Provider == LlmProvider.Compatible ? FlareAI.Core.Llm.Providers.Find(s.CurrentProvider) : null;
            d["provider"] = def != null ? def.Id : s.Provider.ToString();
            d["ai_off"] = s.AiOff;
            d["model"] = Text(s.Model, FeedbackLimits.SettingValue, false, null);
            d["fast_model"] = Text(s.FastModel, FeedbackLimits.SettingValue, false, null);
            d["deep_model"] = Text(s.DeepModel, FeedbackLimits.SettingValue, false, null);
            d["max_output"] = s.MaxTokens;   // not "max_tokens": the service blanks any setting named like a token
            d["timeout_seconds"] = s.TimeoutSeconds;
            d["parallelism"] = s.Parallelism;
            d["write_diagnostics"] = s.WriteDiagnostics;
            d["use_project_guide"] = s.UseProjectLayer;
            d["team_guide_count"] = CountLines(s.StyleLayers);
            d["team_feedback_folder_set"] = !string.IsNullOrEmpty(s.FeedbackFolder);
            var usual = def != null ? def.BaseUrl : PluginSettings.DefaultAnthropicBaseUrl;
            d["custom_address"] = s.Provider == LlmProvider.Bifrost || !string.Equals((s.BaseUrl ?? "").TrimEnd('/'), usual, StringComparison.OrdinalIgnoreCase);
            d["llm_export_after_build"] = s.LlmExportAfterBuild;
            d["show_markers"] = s.ShowMarkers;
            d["live_check"] = s.LiveCheck;
            d["check_on_save"] = s.CheckOnSave;
            d["report_before_build"] = s.ReportBeforeBuild;
            d["project_view_by_file"] = s.ProjectViewByFile;
            d["auto_update"] = s.AutoUpdate;
            d["role"] = s.Role.HasValue ? s.Role.Value.ToString() : null;
            d["send_error_reports_automatically"] = s.SendErrorReportsAutomatically;
            return d;
        }

        private static int CountLines(string s)
        {
            var n = 0;
            foreach (var line in (s ?? "").Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries)) if (line.Trim().Length > 0) n++;
            return n;
        }

        // ---- text: limits, control characters, secrets ----------------------------------------------------------------

        /// <summary>Every stored API key, which must never be sent even if it ended up in a log line or an exception.</summary>
        private static List<string> Secrets(ReportContext ctx)
        {
            var list = new List<string>();
            try
            {
                if (ctx.Settings != null)
                    foreach (var key in ctx.Settings.StoredKeys())
                        if (key.Length >= 8 && !list.Contains(key)) list.Add(key);
            }
            catch (Exception) { }
            var env = Environment.GetEnvironmentVariable(PluginSettings.EnvKeyName);
            if (!string.IsNullOrEmpty(env) && env.Length >= 8 && !list.Contains(env)) list.Add(env);
            var gateway = Environment.GetEnvironmentVariable(PluginSettings.GatewayEnvKeyName);
            if (!string.IsNullOrEmpty(gateway) && gateway.Length >= 8 && !list.Contains(gateway)) list.Add(gateway);
            return list;
        }

        /// <summary>Patterns of keys and tokens, with what each match becomes ($1 keeps a label, never the secret).</summary>
        private static readonly KeyValuePair<Regex, string>[] SecretPatterns =
        {
            Pattern(@"sk-ant-[A-Za-z0-9_\-]{8,}", "[removed]"),                                               // an Anthropic key
            Pattern(@"\bsk-[A-Za-z0-9_\-]{16,}", "[removed]"),                                                // other sk- keys
            Pattern(@"\b(?:AIza[A-Za-z0-9_\-]{20,}|xai-[A-Za-z0-9]{20,})", "[removed]"),                       // Google and xAI keys
            Pattern(@"(?i)\b(bearer|basic)\s+[A-Za-z0-9._~+/=\-]{12,}", "$1 [removed]"),
            Pattern(@"(?i)\b(x-api-key|api[_-]?key|key|authorization|token|secret|password|pwd)(\s*[:=]\s*""?)[^\s"",;&]{4,}", "$1$2[removed]"),
            Pattern(@"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}", "[removed]"),          // a JWT
            Pattern(@"\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[abprs]-[A-Za-z0-9\-]{10,}|AKIA[0-9A-Z]{16})\b", "[removed]"),
            Pattern(@"(?i)(https?://)[^/\s:@]+:[^/\s@]+@", "$1[removed]@"),                                   // user:password@ in an address
        };

        private static KeyValuePair<Regex, string> Pattern(string regex, string replacement)
        {
            return new KeyValuePair<Regex, string>(new Regex(regex, RegexOptions.Compiled | RegexOptions.CultureInvariant), replacement);
        }

        private static readonly Regex AuthScheme = new Regex(
            @"(?i)\b(authorization(?:""|')?\s*[:=]\s*[""']?(?:token|bearer|basic|apikey)\s+)[^\s"",;&']+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex NamedSecret = new Regex(
            @"(?i)((?:(?<![A-Za-z0-9])|(?<=(?-i:[a-z]))(?=(?-i:[A-Z])))(?:api[_\- ]?key|key|secret|token|password|passwd|pwd|vk))(?![A-Za-z0-9])([""']?\s*[:=]\s*[""']?)[^\s"",;&']+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// The text with the value after a secret-type name (key, secret, token, password, pwd, api key, virtual key, with
        /// or without a prefix such as client_secret) and the value of an Authorization header replaced by [removed].
        /// The name stays. Covers named secrets in text House Style adds (log lines, exception text), not text the writer
        /// types.
        /// </summary>
        public static string RedactNames(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            text = AuthScheme.Replace(text, "$1[removed]");
            return NamedSecret.Replace(text, "$1$2[removed]");
        }

        /// <summary>The text with the key and anything that looks like a key, token or password replaced by [removed].</summary>
        public static string Redact(string text, IList<string> secrets)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (secrets != null) foreach (var s in secrets) if (!string.IsNullOrEmpty(s)) text = text.Replace(s, "[removed]");
            foreach (var p in SecretPatterns) text = p.Key.Replace(text, p.Value);
            return text;
        }

        /// <summary>
        /// Text as the service accepts it: control characters (other than tab and line breaks) removed, line breaks only
        /// where allowed, cut to <paramref name="max"/> (never inside a surrogate pair), secrets removed. Null or blank
        /// gives null (left out).
        /// </summary>
        public static string Text(string s, int max, bool multiline, IList<string> secrets)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = Redact(Strip(s, multiline), secrets);
            if (s.Trim().Length == 0) return null;
            return Cut(s, max);
        }

        private static string Strip(string s, bool multiline)
        {
            var sb = new StringBuilder(s.Length);
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '\r' || c == '\n')
                {
                    if (multiline) sb.Append(c);
                    else if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                    continue;
                }
                if (c == '\t') { sb.Append(c); continue; }
                if (c < 0x20 || c == 0x7f) continue;
                sb.Append(c);
            }
            return multiline ? sb.ToString() : sb.ToString().Trim();
        }

        /// <summary>The first <paramref name="max"/> characters, without splitting a surrogate pair.</summary>
        public static string Cut(string s, int max)
        {
            if (s == null || s.Length <= max) return s;
            var n = max;
            if (n > 0 && char.IsHighSurrogate(s[n - 1])) n--;
            return s.Substring(0, n);
        }

        /// <summary>The last <paramref name="max"/> characters, starting at a line where possible, without splitting a surrogate pair.</summary>
        public static string Tail(string s, int max)
        {
            if (s == null || s.Length <= max) return s;
            var start = s.Length - max;
            var nl = s.IndexOf('\n', start);
            if (nl >= 0 && nl < s.Length - 1 && nl - start < 2000) start = nl + 1;
            if (start < s.Length && char.IsLowSurrogate(s[start])) start++;
            return s.Substring(start);
        }

        private static string Version(string v)
        {
            v = Text(v, FeedbackLimits.Version, false, null);
            if (v == null) return "0.0.0";
            var sb = new StringBuilder();
            foreach (var c in v) if (char.IsLetterOrDigit(c) && c < 128 || c == '.' || c == '+' || c == '-') sb.Append(c);
            var r = sb.ToString().TrimStart('.', '+', '-');
            return r.Length == 0 ? "0.0.0" : r;
        }

        /// <summary>A rule id as the service accepts it; findings not tied to a rule are sent as "ai:unlisted".</summary>
        public static string RuleIdOf(string ruleId)
        {
            var sb = new StringBuilder();
            foreach (var c in ruleId ?? "")
                if (c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == ':' || c == '/' || c == '-')) sb.Append(c);
            var r = sb.ToString().TrimStart('.', '_', ':', '/', '-');
            return r.Length == 0 ? "ai:unlisted" : Cut(r, FeedbackLimits.RuleId);
        }

        /// <summary>The end of diag.log (it is being written to, so it is read shared), cut to the service's limit and scrubbed.</summary>
        public static string DiagTail(string path, IList<string> secrets, PluginSettings settings = null)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                string text;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    var take = (int)Math.Min(fs.Length, FeedbackLimits.DiagLog * 3L);
                    fs.Seek(-take, SeekOrigin.End);
                    var buf = new byte[take];
                    var read = 0;
                    while (read < take) { var n = fs.Read(buf, read, take - read); if (n <= 0) break; read += n; }
                    // Skip a partial UTF-8 character at the cut.
                    var skip = 0;
                    while (skip < read && skip < 4 && (buf[skip] & 0xC0) == 0x80) skip++;
                    text = new UTF8Encoding(false, false).GetString(buf, skip, read - skip);
                }
                text = text.TrimStart((char)0xFEFF);   // the log file starts with a byte order mark
                text = Anonymize(Redact(RedactNames(WithoutContent(Strip(text, true))), secrets), settings);
                return Tail(text, FeedbackLimits.DiagLog);
            }
            catch (Exception) { return null; }
        }

        // ---- who and where: no names, addresses or folder paths ------------------------------------------------------

        private static readonly Regex Email = new Regex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex WriterValue = new Regex(@"(?i)\b(writer\s*[=:]\s*)[^\s,;)]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex UrlHost = new Regex(@"(?i)\b(https?://)([^/\s""'<>?#:@\\]+)(:\d+)?", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        // A drive or UNC path. Folders may hold a few words, the last part stops at white space. Never starts after a letter, so a scheme (https://) is not one.
        private static readonly Regex AnyPath = new Regex(
            @"(?<![A-Za-z0-9%\]])(?:[A-Za-z]:[\\/]|\\\\(?=[^\\\s]))(?:[^\\/\s:*?""<>|,;]+(?: [^\\/\s:*?""<>|,;]+){0,3}[\\/])*[^\\/\s:*?""<>|]*",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex AnyProfile = new Regex(@"(?i)\b[A-Z]:\\Users\\[^\\/\s""]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// The text without the writer's identity or folder paths: email addresses become [email], writer= values are
        /// removed, the configured team guide and feedback folders become [team guide] and [feedback folder], and the
        /// writer's own folders become %LOCALAPPDATA%, %APPDATA%, %DOCUMENTS% and %USERPROFILE% (any other C:\Users\name
        /// becomes C:\Users\[user]). Any other drive or network path is cut to [project]\ and its last part, and the host of an
        /// address becomes [host] (the Anthropic address stays). Applied to everything House Style adds to a report, not to what the writer types.
        /// </summary>
        public static string Anonymize(string text, PluginSettings settings)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var places = new List<KeyValuePair<string, string>>();
            if (settings != null)
            {
                foreach (var line in (settings.StyleLayers ?? "").Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    Place(places, line.Trim().TrimEnd('\\', '/'), "[team guide]");
                Place(places, (settings.FeedbackFolder ?? "").Trim().TrimEnd('\\', '/'), "[feedback folder]");
            }
            Place(places, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%");
            Place(places, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%");
            Place(places, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "%DOCUMENTS%");
            Place(places, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%");
            places.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));   // the longest (most specific) first
            foreach (var p in places)
                text = Regex.Replace(text, Regex.Escape(p.Key), p.Value.Replace("$", "$$"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            text = AnyProfile.Replace(text, m => m.Value.Substring(0, m.Value.IndexOf("\\Users\\", StringComparison.OrdinalIgnoreCase)) + "\\Users\\[user]");
            text = UrlHost.Replace(text, m => string.Equals(m.Groups[2].Value, "api.anthropic.com", StringComparison.OrdinalIgnoreCase) ? m.Value : m.Groups[1].Value + "[host]");
            text = AnyPath.Replace(text, PathTail);
            text = WriterValue.Replace(text, "$1[removed]");
            text = Email.Replace(text, "[email]");
            return text;
        }

        /// <summary>A drive or network path kept as its last part only, so an error stays readable: [project]\Transfers.htm.</summary>
        private static string PathTail(Match m)
        {
            var path = m.Value;
            if (Regex.IsMatch(path, @"^[A-Za-z]:[\\/]Users[\\/]\[user\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return path;   // already reduced above
            var last = path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);
            return last.Length == 0 ? "[project]" : "[project]\\" + last;
        }

        private static void Place(List<KeyValuePair<string, string>> places, string path, string placeholder)
        {
            if (string.IsNullOrEmpty(path) || path.Length < 4 || path.IndexOf('{') >= 0) return;
            places.Add(new KeyValuePair<string, string>(path, placeholder));
            var forward = path.Replace('\\', '/');
            if (forward != path) places.Add(new KeyValuePair<string, string>(forward, placeholder));
        }

        private static readonly Regex EntryStart = new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}  ", RegexOptions.CultureInvariant);

        /// <summary>
        /// A diag.log tail without document text. diag.log no longer gets any (it goes to diag-content.log), but a log
        /// written by an earlier version can still hold Diagnostics output (DIAG entries, with their continuation lines)
        /// and AI contract breaches that quote the text: those entries are dropped, and anything in quotation marks is
        /// replaced by "…".
        /// </summary>
        public static string WithoutContent(string log)
        {
            if (string.IsNullOrEmpty(log)) return log;
            var kept = new List<string>();
            var lines = log.Split('\n');
            // A tail starts mid-entry: lines before its first dated entry are dropped (they may continue a DIAG entry).
            var skipping = false;
            foreach (var l in lines) if (EntryStart.IsMatch(l)) { skipping = true; break; }
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var m = EntryStart.Match(line);
                if (m.Success)
                {
                    var message = line.Substring(m.Length);
                    skipping = message.StartsWith("DIAG", StringComparison.Ordinal) || message.Contains("contract breaches, retrying:");
                }
                if (skipping && !(i == lines.Length - 1 && line.Length == 0)) continue;
                kept.Add(Diagnostics.WithoutQuotedText(line));
            }
            return string.Join("\n", kept.ToArray());
        }

        /// <summary>
        /// What a false positive report says about an issue: the flagged words, and the sentence that holds them for the
        /// writer to include. Both are found from the issue's own place in the topic. An issue about spaces is described
        /// ("(two spaces)") with no text from the topic, because its flagged text is blank or the letter after the spaces.
        /// The sentence is null when the issue's text is gone.
        /// </summary>
        public static FlaggedIn Flagged(StyleFinding f, Func<string, string> variableValue)
        {
            var excerpt = f.Excerpt ?? "";
            var spacing = excerpt.Trim().Length == 0 || (f.Suggestion ?? "").StartsWith(Composition.ExtraSpace, StringComparison.Ordinal);
            var found = new FlaggedIn { Words = spacing ? "(spaces)" : f.Excerpt };
            XmlText run; int start;
            if (f.Block == null || !FindingLocator.TryLocate(f.Block.OwnerDocument, f, out run, out start)) return found;

            var paragraph = ParagraphOf(run);
            var before = new StringBuilder();
            TextBefore(paragraph, run, before);
            var text = TextLines.InnerTextOf(paragraph);
            var at = before.Length + start;
            if (spacing) while (at > 0 && char.IsWhiteSpace(text[at - 1])) at--;   // the spaces end the sentence before them
            found.Sentence = SentenceAt(text, at);
            if (spacing) found.Words = Spacing(TextRuns.BlockOf(run), run, start, variableValue) ?? found.Words;
            return found;
        }

        /// <summary>The spaces at this place and what sits between them: "(two spaces)", "(two spaces, image, space)".</summary>
        private static string Spacing(XmlNode block, XmlText run, int start, Func<string, string> variableValue)
        {
            foreach (var line in TextLines.Of(new List<XmlNode> { block }, variableValue))
            {
                var segment = line.Segments.Find(s => s.Run == run);
                if (segment == null) continue;
                var text = line.Text;
                int from = segment.Offset + start, to = from;
                while (from > 0 && IsSpace(text[from - 1])) from--;
                while (to < text.Length && IsSpace(text[to])) to++;
                if (to == from) return null;
                var parts = new List<string>();
                var last = from;
                foreach (var s in line.Segments)
                {
                    if (s.Dropped == null || s.Offset <= from || s.Offset >= to) continue;
                    if (s.Offset > last) parts.Add(Spaces(s.Offset - last));
                    parts.Add(s.Dropped);
                    last = s.Offset;
                }
                parts.Add(Spaces(to - last));
                return "(" + string.Join(", ", parts.ToArray()) + ")";
            }
            return null;
        }

        private static bool IsSpace(char c) { return c == ' ' || c == '\u00A0' || c == '\t'; }

        private static string Spaces(int n) { return n == 1 ? "space" : n == 2 ? "two spaces" : n + " spaces"; }

        /// <summary>The paragraph, list item, cell or heading that holds the node.</summary>
        private static XmlNode ParagraphOf(XmlNode n)
        {
            var at = n.ParentNode;
            while (at.ParentNode != null && at.ParentNode.LocalName != "body" && !Paragraphs.IsMatch(at.LocalName)) at = at.ParentNode;
            return at;
        }

        private static readonly Regex Paragraphs = new Regex(@"^(?:p|li|h[1-6]|td|th|dt|dd|caption|figcaption|blockquote|div)$", RegexOptions.Compiled);

        /// <summary>Adds the text of <paramref name="n"/> up to <paramref name="stop"/>, as InnerTextOf reads it.</summary>
        private static bool TextBefore(XmlNode n, XmlNode stop, StringBuilder sb)
        {
            if (n == stop) return true;
            if (!n.HasChildNodes) { sb.Append(TextLines.InnerTextOf(n)); return false; }
            foreach (XmlNode c in n.ChildNodes)
                if (TextBefore(c, stop, sb)) return true;
            return false;
        }

        private static readonly Regex SentenceBreak = new Regex("[.!?][\"'\u201D\u2019)]*\\s+", RegexOptions.Compiled);

        /// <summary>The sentence that holds the character at <paramref name="at"/>. Spaces after a sentence belong to it.</summary>
        private static string SentenceAt(string text, int at)
        {
            int from = 0, to = text.Length;
            foreach (Match m in SentenceBreak.Matches(text))
            {
                var next = m.Index + m.Length;
                if (next <= at) from = next;
                else { to = next; break; }
            }
            return Cut(Regex.Replace(text.Substring(from, to - from), @"\s+", " ").Trim(), FeedbackLimits.FpContext);
        }

        /// <summary>The plugin's own version, for tests and tools: the informational version without "+commit".</summary>
        public static string VersionOf(Assembly a)
        {
            var attr = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(a, typeof(AssemblyInformationalVersionAttribute));
            var v = attr != null ? attr.InformationalVersion : a.GetName().Version.ToString();
            var plus = v.IndexOf('+');
            return plus > 0 ? v.Substring(0, plus) : v;
        }
    }
}
