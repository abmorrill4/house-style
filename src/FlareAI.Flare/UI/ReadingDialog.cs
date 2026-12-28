using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace FlareAI.Flare.UI
{
    /// <summary>A few passages to read, in the window's own font, in a window no bigger than they need.</summary>
    internal sealed class ReadingDialog : Form
    {
        public ReadingDialog(string title, IList<string> passages)
        {
            Text = Notify.Caption(title);
            Font = SystemFonts.MessageBoxFont;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;

            var scale = DeviceDpi / 96f;
            var width = (int)(460 * scale);
            var text = string.Join("\r\n\r\n", new List<string>(passages).ToArray()).Replace("\r\n", "\n").Replace("\n", "\r\n");
            var box = new TextBox { Multiline = true, ReadOnly = true, Text = text, Dock = DockStyle.Fill, BackColor = SystemColors.Window, BorderStyle = BorderStyle.None };
            var needed = TextRenderer.MeasureText(text, Font, new Size(width - 24, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + Font.Height;
            var most = (int)(360 * scale);
            box.ScrollBars = needed > most ? ScrollBars.Vertical : ScrollBars.None;
            box.Select(0, 0);

            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = SystemColors.Window };
            page.Controls.Add(box);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8) };
            var close = new Button { Text = "Close", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(80, 26) };
            var copy = new Button { Text = "Copy", AutoSize = true, MinimumSize = new Size(80, 26) };
            copy.Click += (s, e) => { Notify.CopyToClipboard(text); copy.Text = "Copied"; };
            bar.Controls.Add(close); bar.Controls.Add(copy);
            Controls.Add(page); Controls.Add(bar);
            AcceptButton = close; CancelButton = close;

            ClientSize = new Size(width, Math.Min(needed, most) + 24 + bar.PreferredSize.Height);
            MinimumSize = new Size((int)(320 * scale), (int)(160 * scale));
        }
    }
}
