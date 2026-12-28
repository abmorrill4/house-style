using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace FlareAI.Core.Llm
{
    /// <summary>One model the plugin knows about: its list price and the effort values it accepts.</summary>
    public sealed class ProviderModel
    {
        /// <summary>US dollars per million tokens: input, output, cached input. Null when unknown.</summary>
        public double[] Price { get; set; }
        /// <summary>Effort values the model accepts, lowest first. Null or empty: none is sent.</summary>
        public string[] Efforts { get; set; }
        /// <summary>The model's context window in tokens; 0 when unknown.</summary>
        public int Context { get; set; }
    }

    public sealed class ProviderModels
    {
        public string Fast { get; set; }
        public string Standard { get; set; }
        public string Deep { get; set; }
    }

    /// <summary>One AI provider, as providers.json describes it.</summary>
    public sealed class ProviderDef
    {
        public string Id { get; set; }
        public string Name { get; set; }
        /// <summary>The request shape: "anthropic", "openai" or "gemini".</summary>
        public string Api { get; set; }
        public string BaseUrl { get; set; }
        /// <summary>The writer can type the address (Azure, Bedrock, custom).</summary>
        public bool EditableUrl { get; set; }
        public string UrlHint { get; set; }
        /// <summary>Added to a typed address that has no path of its own.</summary>
        public string DefaultPath { get; set; }
        /// <summary>How an OpenAI-shaped API takes the key: "bearer" or "api-key".</summary>
        public string Auth { get; set; }
        public bool KeyOptional { get; set; }
        public string MaxTokensField { get; set; }
        /// <summary>Send prompt_cache_key so requests with the same style guide reach the same cache.</summary>
        public bool CacheKey { get; set; }
        /// <summary>How a PDF is attached: "native", "file", "document_url" or "none".</summary>
        public string Pdf { get; set; }
        public string ModelHint { get; set; }
        /// <summary>Take effort values from another provider's catalog, by model name (Azure deployments).</summary>
        public string EffortsFrom { get; set; }
        public ProviderModels Models { get; set; }
        public Dictionary<string, ProviderModel> Catalog { get; set; }

        public override string ToString() { return Name; }

        /// <summary>Where the writer's text goes, as Settings and setup say it.</summary>
        public string SendsNote
        {
            get { return "When you use AI, House Style sends your text to " + (Id == Providers.Custom ? "the server at this address" : Name) + "."; }
        }

        /// <summary>
        /// The first line of a request's wire form. Where the address can be typed it names the server too, so two servers
        /// never share saved reviews.
        /// </summary>
        public string Route(string baseUrl)
        {
            return EditableUrl ? Id + " " + Providers.Server(string.IsNullOrWhiteSpace(baseUrl) ? BaseUrl : baseUrl) : Id;
        }

        public bool TakesPdf { get { return !string.IsNullOrEmpty(Pdf) && Pdf != "none"; } }

        /// <summary>The model the plugin uses for a tier when the writer left it blank, or null when there is none.</summary>
        public string DefaultModel(string tier)
        {
            if (Models == null) return null;
            return tier == Routing.Fast ? Models.Fast : tier == Routing.Deep ? Models.Deep : Models.Standard;
        }

        public IList<string> ModelNames { get { return Catalog == null ? new List<string>() : Catalog.Keys.ToList(); } }
    }

    /// <summary>The providers shipped in the plugin folder's providers.json.</summary>
    public static class Providers
    {
        public const string FileName = "providers.json";
        public const string Anthropic = "anthropic", Gateway = "gateway", Custom = "custom";

        private sealed class File_ { public List<ProviderDef> Providers { get; set; } }

        private static readonly object Gate = new object();
        private static List<ProviderDef> _all;

        public static IList<ProviderDef> All
        {
            get
            {
                lock (Gate)
                {
                    if (_all == null) _all = Load();
                    return _all;
                }
            }
        }

        /// <summary>The host and port an address names, in lower case; null when it is blank.</summary>
        public static string Server(string address)
        {
            var s = (address ?? "").Trim();
            if (s.Length == 0) return null;
            Uri uri;
            if (!Uri.TryCreate(s.IndexOf("://", StringComparison.Ordinal) < 0 ? "https://" + s : s, UriKind.Absolute, out uri)) return s.ToLowerInvariant();
            return uri.Authority.ToLowerInvariant();
        }

        /// <summary>The provider with this id, or null.</summary>
        public static ProviderDef Find(string id)
        {
            return All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The provider with this id. A missing one is reported in words a writer can act on.</summary>
        public static ProviderDef Get(string id)
        {
            var p = Find(id);
            if (p == null) throw new LlmException("House Style doesn't know this AI provider. Choose one in Settings.", 0, null, LlmFailure.Auth);
            return p;
        }

        /// <summary>
        /// The provider a gateway model belongs to, and the model's name there: "openai/gpt-6-luna" says it, and a bare name
        /// belongs to the provider whose catalog lists it. Null when providers.json doesn't know.
        /// </summary>
        public static ProviderDef GatewayOwner(string model, out string name)
        {
            var slash = model.IndexOf('/');
            if (slash > 0) { name = model.Substring(slash + 1); return Find(model.Substring(0, slash)); }
            name = model;
            return All.FirstOrDefault(p => Entry(p, model) != null);
        }

        /// <summary>
        /// A provider as the gateway takes it: the gateway's request is OpenAI-shaped with PDFs as files, keeping the
        /// provider's effort values, output ceiling field, cache key and lack of PDF input. A provider the file doesn't list
        /// gets no effort, and the gateway says if it can't take a PDF.
        /// </summary>
        public static ProviderDef ThroughGateway(ProviderDef p)
        {
            if (p == null) return new ProviderDef { Id = Gateway, Pdf = "file" };
            return new ProviderDef
            {
                Id = p.Id, Name = p.Name, Api = "openai", MaxTokensField = p.MaxTokensField, CacheKey = p.CacheKey,
                Pdf = p.Pdf == "none" ? "none" : "file", EffortsFrom = p.EffortsFrom, Catalog = p.Catalog
            };
        }

        /// <summary>
        /// What the gateway's model boxes offer. Not in <see cref="All"/>: the gateway is not a provider a writer picks. The
        /// defaults are Anthropic's models, and the list is every model providers.json names, in the gateway's form.
        /// </summary>
        public static ProviderDef GatewayModels
        {
            get
            {
                var claude = Find(Anthropic);
                Func<string, string> named = m => m == null ? null : Anthropic + "/" + m;
                return new ProviderDef
                {
                    Id = Gateway, Name = "Gateway",
                    Models = new ProviderModels { Fast = named(claude.DefaultModel(Routing.Fast)), Standard = named(claude.DefaultModel(Routing.Standard)), Deep = named(claude.DefaultModel(Routing.Deep)) },
                    Catalog = All.Where(p => p.Catalog != null).SelectMany(p => p.Catalog.Select(m => new { Name = p.Id + "/" + m.Key, m.Value }))
                                 .ToDictionary(m => m.Name, m => m.Value),
                    ModelHint = "Type model names as your gateway lists them, for example openai/gpt-6-luna. Default is a Claude model."
                };
            }
        }

        /// <summary>The list price of a model at a provider (null provider: Anthropic or the gateway), or null when it isn't known.</summary>
        public static double[] Price(string provider, string model)
        {
            if (model == null) return null;
            var name = model;
            var p = string.IsNullOrEmpty(provider) || provider == Gateway ? GatewayOwner(model, out name) : Find(provider);
            var m = Entry(p, name);
            return m == null || m.Price == null || m.Price.Length < 3 ? null : m.Price;
        }

        /// <summary>How many tokens a model can read, or 0 when providers.json doesn't say.</summary>
        public static int Context(string provider, string model)
        {
            if (model == null) return 0;
            var name = model;
            var p = string.IsNullOrEmpty(provider) || provider == Gateway ? GatewayOwner(model, out name) : Find(provider);
            var m = Entry(p, name);
            return m == null ? 0 : m.Context;
        }

        /// <summary>
        /// The effort to send for a model: the one asked for, or the nearest the model accepts. Null when the model
        /// takes none or isn't known, so nothing is sent that the server might reject.
        /// </summary>
        public static string Effort(ProviderDef provider, string model, string asked)
        {
            if (provider == null || string.IsNullOrEmpty(asked) || string.IsNullOrEmpty(model)) return null;
            var m = Entry(string.IsNullOrEmpty(provider.EffortsFrom) ? provider : Find(provider.EffortsFrom), model);
            if (m == null || m.Efforts == null || m.Efforts.Length == 0) return null;
            if (m.Efforts.Contains(asked)) return asked;
            var order = Routing.Efforts.ToList();
            var want = order.IndexOf(asked);
            var lower = m.Efforts.Where(e => order.IndexOf(e) < want).OrderBy(e => order.IndexOf(e)).LastOrDefault();
            return lower ?? m.Efforts.OrderBy(e => order.IndexOf(e)).First();
        }

        private static ProviderModel Entry(ProviderDef p, string model)
        {
            if (p == null || p.Catalog == null) return null;
            foreach (var kv in p.Catalog)
                if (string.Equals(kv.Key, model, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return null;
        }

        /// <summary>Parses a providers file. Exposed for tests.</summary>
        public static List<ProviderDef> Parse(string json)
        {
            var f = JsonConvert.DeserializeObject<File_>(json);
            return (f == null || f.Providers == null ? new List<ProviderDef>() : f.Providers)
                .Where(p => p != null && !string.IsNullOrEmpty(p.Id) && !string.IsNullOrEmpty(p.Name) && !string.IsNullOrEmpty(p.Api))
                .ToList();
        }

        private static List<ProviderDef> Load()
        {
            try
            {
                // CodeBase is where the DLL came from; Location can be a shadow copy that has only the DLL.
                var path = Path.Combine(Path.GetDirectoryName(new Uri(typeof(Providers).Assembly.CodeBase).LocalPath), FileName);
                var list = Parse(File.ReadAllText(path, Encoding.UTF8));
                if (list.Any(p => p.Id == Anthropic)) return list;
                Diagnostics.Log(FileName + ": no Anthropic entry");
            }
            catch (Exception ex) { Diagnostics.Log(FileName, ex); }
            // The file ships with the plugin. Without it, the writer's Anthropic key still works.
            return new List<ProviderDef>
            {
                new ProviderDef { Id = Anthropic, Name = "Anthropic", Api = "anthropic", BaseUrl = Settings.PluginSettings.DefaultAnthropicBaseUrl, Pdf = "native" }
            };
        }
    }
}
