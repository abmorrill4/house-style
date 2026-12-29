using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using FlareAI.Core.Llm;
using FlareAI.Core.Settings;

namespace FlareAI.Flare.UI
{
    /// <summary>The provider list, its notes and the model boxes, the same in Settings and setup.</summary>
    internal static class ModelCombo
    {
        private sealed class Item
        {
            public string Value, Text;
            public override string ToString() { return Text; }
        }

        public static ComboBox NewProvider()
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var p in Providers.All) c.Items.Add(p);
            return c;
        }

        public static string ProviderId(ComboBox providers)
        {
            var def = providers.SelectedItem as ProviderDef;
            return def == null ? Providers.Preferred : def.Id;
        }

        public static void SelectProvider(ComboBox providers, string id)
        {
            var def = Providers.Find(id) ?? Providers.Find(Providers.Preferred);
            providers.SelectedItem = def;
        }

        /// <summary>The entry whose models the boxes offer: the provider's, or the gateway's.</summary>
        /// <param name="gatewayDefault">The gateway's default model, once its list has been read.</param>
        public static ProviderDef Models(string id, string gatewayDefault = null)
        {
            return id == Providers.Gateway ? Providers.GatewayModels(gatewayDefault ?? GatewayDefault.Preferred) : Providers.Find(id);
        }

        public static ComboBox New() { return new ComboBox { DropDownWidth = 480 }; }

        /// <summary>
        /// Fills one model box. Anthropic's is a pick list; another provider's can also be typed in, as their names change
        /// more often than the plugin does. Every tier with a default offers "Default (name)".
        /// </summary>
        /// <param name="listed">The models the key can use, when loaded; null uses the names in providers.json.</param>
        public static void Fill(ComboBox c, ProviderDef def, string tier, string value, IList<ModelInfo> listed)
        {
            var anthropic = def.Id == Providers.Anthropic;
            var preset = def.DefaultModel(tier);
            value = (value ?? "").Trim();
            c.DropDownStyle = anthropic ? ComboBoxStyle.DropDownList : ComboBoxStyle.DropDown;
            var items = new List<Item>();
            if (preset != null) items.Add(new Item { Value = "", Text = "Default (" + preset + ")" });
            if (listed != null) foreach (var m in listed) items.Add(new Item { Value = m.Id, Text = m.ToString() });
            else foreach (var name in def.ModelNames) items.Add(new Item { Value = name, Text = name });
            var pick = items.FirstOrDefault(i => string.Equals(i.Value, value, StringComparison.OrdinalIgnoreCase));
            if (pick == null && value.Length > 0) { pick = new Item { Value = value, Text = value }; items.Add(pick); }
            c.BeginUpdate();
            c.Items.Clear();
            c.Items.AddRange(items.ToArray());   // one at a time, a gateway with thousands of models held up the window for seconds
            c.EndUpdate();
            c.SelectedItem = pick;
            if (pick == null) c.Text = "";
        }

        /// <summary>The model chosen or typed; blank for the default.</summary>
        public static string Value(ComboBox c)
        {
            var item = c.SelectedItem as Item;
            // Text set over a selected item leaves the item selected: what the box shows is what counts.
            return item != null && c.Text == item.Text ? item.Value : c.Text.Trim();
        }

        /// <summary>The note under the Base URL or provider list: where the address comes from.</summary>
        public static string UrlHint(ProviderDef def) { return def == null || def.UrlHint == null ? "" : def.UrlHint; }

        /// <summary>Which provider receives the writer's text, and what it can't do.</summary>
        public static string ProviderNote(ProviderDef def)
        {
            var note = def.SendsNote;
            if (!def.TakesPdf) note += " Import Rules can't read PDF files with this choice.";
            return note;
        }

        /// <summary>The note under the model boxes.</summary>
        public static string ModelNote(ProviderDef def)
        {
            if (def.Id == Providers.Anthropic)
                return "The lists come from your key. Default means the plugin's built-in model. A style guide's FlareAI\\models.json overrides these for the team.";
            return def.ModelHint ?? "Default means House Style's model for this provider. You can also type a model name.";
        }
    }
}
