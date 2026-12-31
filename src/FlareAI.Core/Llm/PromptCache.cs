using System.Collections.Generic;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// Which parts of a request are worth keeping in the provider's prompt cache, and for how long. Every client that marks
    /// its cache itself reads this (<see cref="AnthropicClient"/>, <see cref="BifrostClient"/>, <see cref="OpenAiClient"/>)
    /// and only writes the marks in its provider's form, so no provider caches something the others don't.
    /// </summary>
    internal static class PromptCache
    {
        /// <summary>A run of prompt text. Everything up to the end of a part that is kept is cached.</summary>
        internal sealed class Part
        {
            public string Role, Text;
            /// <summary>"1h" or "5m", or null for no breakpoint after this part. A provider with one lifetime uses its own.</summary>
            public string Keep;
        }

        /// <summary>The system prompt, in the order it is sent. Empty without one.</summary>
        internal static List<Part> System(LlmRequest req)
        {
            var parts = new List<Part>();
            if (string.IsNullOrEmpty(req.System)) return parts;
            // The system prompt (instructions + the always-on rules) is identical across calls: cache it, so per-section
            // reviews and repeat checks pay for it once. The rule packs for the unit's content are a second cached part.
            // How long it lives is the task's choice (Routing.CacheFor): an hour for review and rewrite, which writers
            // use every few minutes all day (2x once, then 0.1x per read); five minutes or nothing for tasks used a few
            // times a week, where an hour-long write would rarely be read.
            var keep = Lifetime(req);
            parts.Add(new Part { Role = "system", Text = req.System, Keep = keep });
            // Always 5 minutes: shared by the units of one check (a shorter lifetime may follow a 1-hour one).
            if (!string.IsNullOrEmpty(req.SystemPacks)) parts.Add(new Part { Role = "system", Text = req.SystemPacks, Keep = keep == null ? null : "5m" });
            // Different for each text, so caching it would only cost. It has to stay after the last breakpoint.
            if (!string.IsNullOrEmpty(req.SystemTerms)) parts.Add(new Part { Role = "system", Text = req.SystemTerms });
            return parts;
        }

        /// <summary>
        /// The earlier turns of a conversation, kept for 5 minutes like the rule packs, so the next turn reads the conversation
        /// so far instead of paying for it again.
        /// </summary>
        /// <param name="atUserTurns">
        /// False marks the last turn, which is all Claude needs. True marks the writer's last two turns: OpenAI's models ignored
        /// a mark on an answer, and read an entry only where this request has a mark too (measured 2026-12-29). So the earlier
        /// one reads what the last message wrote, and the later one writes the entry the next message reads. With the two parts
        /// of the system prompt that is four, the most OpenAI writes for one request.
        /// </param>
        internal static List<Part> History(LlmRequest req, bool atUserTurns = false)
        {
            var parts = new List<Part>();
            var history = req.History ?? new List<LlmTurn>();
            var users = history.FindAll(t => t.Role == "user").Count;
            for (int i = 0, user = 0; i < history.Count; i++)
            {
                var text = history[i].Text ?? "";
                var mark = atUserTurns ? history[i].Role == "user" && ++user > users - 2 : i == history.Count - 1;
                parts.Add(new Part { Role = history[i].Role, Text = text, Keep = mark && text.Length > 0 && Lifetime(req) != null ? "5m" : null });
            }
            return parts;
        }

        private static string Lifetime(LlmRequest req) { return req.CacheTtl == "none" ? null : req.CacheTtl ?? "1h"; }
    }
}
