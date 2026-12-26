namespace FlareAI.Core.Settings
{
    /// <summary>How the writer uses AI, as Settings and first-run setup offer it.</summary>
    public enum AiChoice
    {
        /// <summary>No AI: style rules only. No key is stored.</summary>
        None = 0,
        /// <summary>The writer's own API key, at Anthropic or another provider in providers.json.</summary>
        OwnKey = 1,
        /// <summary>The company's AI gateway (<see cref="LlmProvider.Bifrost"/>): an address and a gateway key.</summary>
        Gateway = 2
    }

    /// <summary>
    /// Which fields each <see cref="AiChoice"/> needs, its wording, and how it maps onto <see cref="PluginSettings"/>.
    /// The one place Settings and the setup steps agree on what to show.
    /// </summary>
    public static class AiChoices
    {
        /// <summary>The choices in display order.</summary>
        public static readonly AiChoice[] All = { AiChoice.None, AiChoice.OwnKey, AiChoice.Gateway };

        /// <summary>The choice as a writer sees it.</summary>
        public static string Label(AiChoice c)
        {
            switch (c)
            {
                case AiChoice.None: return "No AI (rules only)";
                case AiChoice.Gateway: return "My company's AI service (gateway)";
                default: return "My own API key";
            }
        }

        /// <summary>The choice the settings describe.</summary>
        public static AiChoice Of(PluginSettings s)
        {
            if (s == null) return AiChoice.OwnKey;
            if (s.AiOff) return AiChoice.None;
            return s.Provider == LlmProvider.Bifrost ? AiChoice.Gateway : AiChoice.OwnKey;
        }

        /// <summary>A key field (and Test connection) applies.</summary>
        public static bool UsesKey(AiChoice c) { return c != AiChoice.None; }

        /// <summary>The provider list applies.</summary>
        public static bool UsesProvider(AiChoice c) { return c == AiChoice.OwnKey; }

        /// <summary>The Base URL field applies: the gateway, and providers whose address the writer types.</summary>
        public static bool UsesBaseUrl(AiChoice c, string providerId = null)
        {
            if (c == AiChoice.Gateway) return true;
            var def = c == AiChoice.OwnKey && providerId != null ? Llm.Providers.Find(providerId) : null;
            return def != null && def.EditableUrl;
        }

        /// <summary>The model pickers can be changed (the gateway's models are fixed; no AI has none).</summary>
        public static bool UsesModelPickers(AiChoice c) { return c == AiChoice.OwnKey; }

        /// <summary>The key field's label: "API key" or "Gateway key".</summary>
        public static string KeyLabel(AiChoice c) { return c == AiChoice.Gateway ? "Gateway key" : "API key"; }

        /// <summary>The provider id a choice means: the one asked for, else the chosen one, else Anthropic.</summary>
        public static string ProviderFor(PluginSettings s, AiChoice c, string providerId)
        {
            if (c == AiChoice.Gateway) return Llm.Providers.Gateway;
            if (!string.IsNullOrEmpty(providerId) && providerId != Llm.Providers.Gateway) return providerId;
            var current = s == null ? null : s.CurrentProvider;
            return string.IsNullOrEmpty(current) || current == Llm.Providers.Gateway ? Llm.Providers.Anthropic : current;
        }

        /// <summary>
        /// Sets the provider and the AI switch. <see cref="AiChoice.None"/> also removes every stored key, so nothing
        /// secret stays behind; the provider and address are kept so choosing AI again restores them.
        /// Each provider keeps its own key, address and models, and a key is only sent to its own provider.
        /// </summary>
        public static void Apply(PluginSettings s, AiChoice c, string providerId = null)
        {
            s.AiOff = c == AiChoice.None;
            if (c == AiChoice.None) { s.ClearKeys(); return; }
            s.SelectProvider(ProviderFor(s, c, providerId));
            // The Anthropic address is fixed.
            if (s.Provider == LlmProvider.AnthropicDirect && (string.IsNullOrEmpty(s.BaseUrl) || s.BaseUrl.Contains("/v1")))
                s.BaseUrl = PluginSettings.DefaultAnthropicBaseUrl;
        }
    }
}
