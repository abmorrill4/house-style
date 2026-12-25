using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using FlareAI.Core;
using FlareAI.Core.Actions;
using FlareAI.Core.Settings;
using FlareAI.Core.Style;

namespace FlareAI.Flare.UI
{
    /// <summary>
    /// New Style Guide and Share with My Team: a name and an empty folder, then the guide is made there. What is valid and
    /// what is written is <see cref="GuideProject"/> (Core). The caller makes House Style use <see cref="Folder"/>.
    /// </summary>
    internal sealed class NewGuideForm : Form
    {
        private readonly TextBox _name, _folder;
        private readonly Label _status;
        private readonly string _pluginDir;
        private readonly bool _share;

        /// <summary>The folder the guide was made in, after OK.</summary>
        public string Folder { get; private set; }
        /// <summary>The guide's name, after OK.</summary>
        public string GuideName { get; private set; }

        /// <param name="share">Share with My Team: the writer's own rules and changes go into the new guide.</param>
        /// <param name="replaces">The team guide in use now, which the new one takes the place of, or null.</param>
        public NewGuideForm(string pluginDir, bool share, string replaces = null)
        {
            _pluginDir = pluginDir;
            _share = share;
            var command = share ? Commands.ShareGuide.Label : Commands.NewGuide.Label;
            Text = "House Style — " + command;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.None;   // sizes below are measured at the real DPI and font
            var p = new StackLayout(this, DeviceDpi / 96f);
            p.Note(share ? "Your team gets your rules and changes, and the rules that come with House Style. You then use the shared guide."
                         : "Start an empty style guide for your team. House Style then uses it.", true, false);
            if (!string.IsNullOrEmpty(replaces)) p.Note("The new guide takes the place of " + replaces + ".", true, false);
            _name = p.Row("Name", new TextBox { MaxLength = GuideSettings.MaxNameLength });
            _folder = p.Row("Folder", new TextBox(), p.FieldWidth - p.S(92));
            var browse = p.Add(new Button { Text = "Browse…", Left = p.FieldLeft + p.FieldWidth - p.S(86), Top = _folder.Top - 1, Width = p.S(86), Height = Math.Max(p.S(26), _folder.Height + 2) });
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { Description = "Choose an empty folder for your style guide", SelectedPath = _folder.Text.Trim() })
                    if (d.ShowDialog(this) == DialogResult.OK) _folder.Text = d.SelectedPath;
            };
            p.Y = Math.Max(p.Y, browse.Bottom + p.S(4));
            p.Note("Choose an empty folder your team can open, for example on OneDrive, SharePoint, Google Drive or a network drive.");
            _status = p.Status(2);
            _status.ForeColor = Color.FromArgb(160, 0, 0);

            var ok = new Button { Text = share ? "Share" : "Create", AutoSize = true, MinimumSize = new Size(p.S(80), p.S(26)) };
            var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(p.S(80), p.S(26)), DialogResult = DialogResult.Cancel };
            Controls.Add(ok); Controls.Add(cancel);
            ClientSize = new Size(p.Width, p.Y + Math.Max(p.S(26), cancel.PreferredSize.Height) + p.S(12));
            cancel.Location = new Point(ClientSize.Width - p.S(16) - Math.Max(p.S(80), cancel.PreferredSize.Width), p.Y);
            ok.Location = new Point(cancel.Left - p.S(8) - Math.Max(p.S(80), ok.PreferredSize.Width), p.Y);
            ok.Click += (s, e) => Make();
            AcceptButton = ok; CancelButton = cancel;
            A11y.Name(_name, "Name");
            A11y.Name(_folder, "Folder");
            A11y.Name(browse, "Browse for a folder");
            A11y.Name(_status, "Problem");
            A11y.Apply(this);
        }

        private void Make()
        {
            var name = _name.Text.Trim();
            var folder = _folder.Text.Trim();
            var problem = GuideProject.Problem(name, folder, _pluginDir, PluginSettings.SettingsDirectory);
            if (problem != null) { _status.Text = problem; return; }
            try
            {
                if (_share)
                {
                    PluginSettings.Load().GuideRoots(_pluginDir);   // brings an old personal guide up to date first
                    GuideProject.Share(GuideProject.Template(_pluginDir), PluginSettings.BundledGuide(_pluginDir), PluginSettings.UserGuidePath, folder, name);
                }
                else GuideProject.Create(GuideProject.Template(_pluginDir), folder, name);
            }
            catch (Exception ex)
            {
                Diagnostics.Log(Text, ex);
                Notify.Error(this, "House Style couldn't create the style guide.", "Check that you can save files in the folder, then try again.", ex, _share ? Commands.ShareGuide.Label : Commands.NewGuide.Label);
                return;
            }
            Folder = Path.GetFullPath(folder).TrimEnd('\\');
            GuideName = GuideSettings.CleanName(name);
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>
    /// Style Guide Settings for the guide in use: its name, whether Google's rules are used too, and who can change it.
    /// Anyone can open it. Only those who may change the guide (the existing owner rules) can save.
    /// </summary>
    internal sealed class GuideSettingsForm : Form
    {
        private readonly Team _team;
        private readonly TextBox _name, _owners;
        private readonly CheckBox _google;
        private readonly RadioButton[] _who;
        private readonly Label _status;
        private readonly StackLayout _page;
        private readonly Button _save, _cancel;

        public GuideSettingsForm(Team team)
        {
            _team = team;
            Text = "House Style — " + Commands.GuideSettings.Label;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.None;

            var personal = team.IsPersonal;
            var missing = !personal && !Directory.Exists(team.GuideRoot);
            var cantWrite = team.Recheck();
            var settings = GuideSettings.Read(team.GuideRoot);

            var p = _page = new StackLayout(this, DeviceDpi / 96f);
            _name = p.Row("Name", new TextBox { MaxLength = GuideSettings.MaxNameLength, Text = personal ? GuideSettings.PersonalName : GuideSettings.DisplayName(team.GuideRoot) });
            _google = p.Check("Use Google's rules too", settings.UseGoogle != false);
            p.Note(personal ? "When this box is cleared, only your own rules are used." : "When this box is cleared, only your team's rules are used. This applies to everyone on the team.");

            var whoBlock = p.Begin();
            p.Heading("Who can change this guide");
            _who = p.Choices("Who can change this guide", new[] { "Anyone on the team", "Owners approve changes" }, p.S(8));
            var ownersBlock = p.Begin();
            _owners = p.Row("Owners", new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Height = p.S(72), Text = string.Join("\r\n", team.Owners.ToArray()) });
            p.Note("One email address or Windows user name on each line. Other people send their changes to the owners as requests.");
            p.Begin();
            _status = p.Status(1, true);

            _save = new Button { Text = "Save", AutoSize = true, MinimumSize = new Size(p.S(80), p.S(26)) };
            _cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(p.S(80), p.S(26)), DialogResult = DialogResult.Cancel };
            Controls.Add(_save); Controls.Add(_cancel);
            ClientSize = new Size(p.Width, p.S(100));

            _who[team.IsStrict ? 1 : 0].Checked = true;
            whoBlock.Visible = !personal;
            ownersBlock.Visible = !personal && team.IsStrict;
            foreach (var r in _who)
                r.CheckedChanged += (s, e) =>
                {
                    if (!((RadioButton)s).Checked) return;
                    ownersBlock.Visible = _who[1].Checked;
                    if (_who[1].Checked && _owners.Text.Trim().Length == 0) _owners.Text = _team.Writer;
                    Arrange();
                };

            string locked = null;
            if (missing) locked = GuideWriteException.UnreachableMessage;
            else if (!team.IsOwner) locked = "Only the owners (" + team.OwnerNames + ") can change these settings.";
            else if (!personal && cantWrite != null) locked = "You can't save files in this guide's folder, so you can't change these settings.";
            _name.ReadOnly = personal || locked != null;
            _owners.ReadOnly = locked != null;
            _google.Enabled = locked == null;
            foreach (var r in _who) r.Enabled = locked == null;
            _save.Enabled = locked == null;
            _status.Text = locked ?? "";

            _save.Click += (s, e) => Save();
            AcceptButton = _save; CancelButton = _cancel;
            A11y.Name(_name, "Name");
            A11y.Name(_owners, "Owners");
            A11y.Name(_status, "Status");
            A11y.Apply(this);
            p.FitHeight(_status);
            Arrange();
        }

        private void Arrange()
        {
            _page.Reflow();
            var y = _page.VisibleHeight() + _page.S(4);
            ClientSize = new Size(_page.Width, y + Math.Max(_page.S(26), _cancel.PreferredSize.Height) + _page.S(12));
            _cancel.Location = new Point(ClientSize.Width - _page.S(16) - Math.Max(_page.S(80), _cancel.PreferredSize.Width), y);
            _save.Location = new Point(_cancel.Left - _page.S(8) - Math.Max(_page.S(80), _save.PreferredSize.Width), y);
        }

        private void Save()
        {
            if (!_team.IsPersonal && GuideSettings.CleanName(_name.Text) == null) { Problem("Enter a name for your style guide."); return; }
            var approve = !_team.IsPersonal && _who[1].Checked;
            var owners = approve ? GuideProject.ParseOwners(_owners.Text) : null;
            var problem = approve ? GuideProject.OwnersProblem(_team, true, owners) : null;
            if (problem != null) { Problem(problem); return; }
            try { GuideProject.SaveSettings(_team, _name.Text, _google.Checked, owners); }
            catch (Exception ex)
            {
                Diagnostics.Log(Text, ex);
                Notify.Error(this, "House Style couldn't save the style guide settings.", ex.Message, ex, Commands.GuideSettings.Label);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        private void Problem(string text)
        {
            _status.ForeColor = Color.FromArgb(160, 0, 0);
            _status.Text = text;
            _page.FitHeight(_status);
            Arrange();
        }
    }
}
