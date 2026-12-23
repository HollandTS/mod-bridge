using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace TSModInstaller
{
    /// <summary>The user's choices, with their defaults.</summary>
    static class Opt
    {
        static bool B(string k, bool def) { var v = Settings.Get(k); return string.IsNullOrEmpty(v) ? def : v == "1"; }
        static int I(string k, int def) { int v; return int.TryParse(Settings.Get(k), out v) ? v : def; }
        static string S(string k, string def) { var v = Settings.Get(k); return string.IsNullOrEmpty(v) ? def : v; }

        public static bool Backup => B("Backup.Enabled", true);
        public static bool BackupMixes => B("Backup.Mixes", true);
        public static int KeepBackups => I("Backup.Keep", 0);
        public static string BackupFolder => S("Backup.Folder", "");
        public static string Place => S("Install.Place", "suggested"); // suggested, ecache, expand, loose
        public static string Existing => S("Install.Existing", "merge"); // merge, replace, skip
        public static bool Header => B("Install.Header", true);
        public static bool XccNames => B("Install.XccNames", true);
        public static bool Confirm => B("Install.Confirm", true);
        public static bool ViniferaCheck => B("Check.Vinifera", true);
        public static bool UnitsOnly => B("View.UnitsOnly", true);
        public static bool Thumbs => B("View.Thumbs", true);
        public static int AnimMs => Math.Max(20, Math.Min(1000, I("View.AnimMs", 90)));
        public static int FlhNorth => Math.Max(1, I("Flh.North", 1));
        public static int FlhWest => Math.Max(1, I("Flh.West", 3));
    }

    class SettingsForm : Form
    {
        readonly CheckBox backup, backupMixes, header, xcc, confirm, vinifera, thumbs;
        readonly NumericUpDown keep, animMs, flhN, flhW;
        readonly TextBox backupFolder;
        readonly ComboBox place, existing, startView;

        public SettingsForm(string gameFolder)
        {
            Text = "Settings";
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            var lay = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
            lay.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lay.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(lay);

            Action<string> head = t =>
            {
                var l = new Label { Text = t, AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = Theme.Accent, Margin = new Padding(0, 12, 0, 4) };
                lay.Controls.Add(l); lay.SetColumnSpan(l, 2);
            };
            Func<string, bool, string, CheckBox> check = (t, v, tip) =>
            {
                var c = new CheckBox { Text = t, Checked = v, AutoSize = true, Margin = new Padding(6, 3, 3, 3) };
                lay.Controls.Add(c); lay.SetColumnSpan(c, 2);
                if (tip != null) { var l = new Label { Text = tip, AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(26, 0, 3, 4), MaximumSize = new Size(560, 0) }; lay.Controls.Add(l); lay.SetColumnSpan(l, 2); }
                return c;
            };
            Func<string, Control, Control> row = (t, c) =>
            {
                lay.Controls.Add(new Label { Text = t, AutoSize = true, Margin = new Padding(6, 7, 8, 3) });
                lay.Controls.Add(c);
                return c;
            };

            head("Backups");
            backup = check("Make a backup before each install", Opt.Backup, "Without a backup, \"Undo an install\" can't put things back.");
            backupMixes = check("Back up mix files too", Opt.BackupMixes, "Mix files can be big. If this is off, Rules, Art and INI files are still backed up, but a mix that gets new files is not, so undo leaves the mix as it is.");
            keep = (NumericUpDown)row("Keep the newest backups (0 = keep all):", new NumericUpDown { Minimum = 0, Maximum = 999, Value = Opt.KeepBackups, Width = 70 });
            var folderRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            backupFolder = new TextBox { Width = 330, Text = Opt.BackupFolder };
            folderRow.Controls.Add(backupFolder);
            folderRow.Controls.Add(Theme.MakeButton("Browse...", (s, e) => { var p = FolderPicker.Pick(this, "Pick the backup folder", backupFolder.Text); if (p != null) backupFolder.Text = p; }));
            folderRow.Controls.Add(Theme.MakeButton("Open", (s, e) =>
            {
                string dir = Installer.BackupRootFor(gameFolder ?? "", backupFolder.Text.Trim());
                try { Directory.CreateDirectory(dir); System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\""); } catch { }
            }));
            row("Backup folder (empty = ModInstaller_Backups in the game folder):", folderRow);

            head("Installing");
            place = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            place.Items.AddRange(new object[] { "What the tool suggests", "Always a new ecache mix", "Always a new expand mix", "Loose files in the game folder" });
            place.SelectedIndex = Array.IndexOf(new[] { "suggested", "ecache", "expand", "loose" }, Opt.Place) is int pi && pi >= 0 ? pi : 0;
            row("Where files go at the start:", place);
            existing = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            existing.Items.AddRange(new object[] { "Update it (keep its other keys)", "Replace the whole entry", "Don't change it" });
            existing.SelectedIndex = Array.IndexOf(new[] { "merge", "replace", "skip" }, Opt.Existing) is int ei && ei >= 0 ? ei : 0;
            row("When an entry is already in your game, but different:", existing);
            header = check("Write a comment line with the mod name above new entries", Opt.Header, null);
            xcc = check("Add a name list to new mix files (so XCC Mixer shows the file names)", Opt.XccNames, null);
            confirm = check("Ask \"Install?\" before installing", Opt.Confirm, null);
            vinifera = check("Warn about keys that need Vinifera", Opt.ViniferaCheck, null);

            head("Looks");
            startView = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            startView.Items.AddRange(new object[] { "Units only", "Everything" });
            startView.SelectedIndex = Opt.UnitsOnly ? 0 : 1;
            row("The list shows at the start:", startView);
            thumbs = check("Show the cameo and first frame in the list", Opt.Thumbs, null);
            animMs = (NumericUpDown)row("Play speed (milliseconds per frame):", new NumericUpDown { Minimum = 20, Maximum = 1000, Value = Opt.AnimMs, Width = 70 });

            head("FireFLH finder");
            flhN = (NumericUpDown)row("North frame:", new NumericUpDown { Minimum = 1, Maximum = 9999, Value = Opt.FlhNorth, Width = 70 });
            flhW = (NumericUpDown)row("West frame:", new NumericUpDown { Minimum = 1, Maximum = 9999, Value = Opt.FlhWest, Width = 70 });

            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 0) };
            var ok = Theme.MakeButton("Save", (s, e) => { Save(); DialogResult = DialogResult.OK; Close(); }, true);
            var cancel = Theme.MakeButton("Cancel", (s, e) => { DialogResult = DialogResult.Cancel; Close(); });
            buttons.Controls.Add(ok);
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(Theme.MakeButton("Defaults", (s, e) => { Defaults(); }));
            lay.Controls.Add(buttons);
            lay.SetColumnSpan(buttons, 2);
            CancelButton = cancel;
            backup.CheckedChanged += (s, e) => backupMixes.Enabled = keep.Enabled = backup.Checked;
            backupMixes.Enabled = keep.Enabled = backup.Checked;
            Theme.Apply(this);
            Theme.DarkTitle(this);
        }

        void Defaults()
        {
            backup.Checked = true; backupMixes.Checked = true; keep.Value = 0; backupFolder.Text = "";
            place.SelectedIndex = 0; existing.SelectedIndex = 0; header.Checked = true; xcc.Checked = true;
            confirm.Checked = true; vinifera.Checked = true; startView.SelectedIndex = 0; thumbs.Checked = true;
            animMs.Value = 90; flhN.Value = 1; flhW.Value = 3;
        }

        void Save()
        {
            Func<bool, string> b = v => v ? "1" : "0";
            Settings.Set("Backup.Enabled", b(backup.Checked));
            Settings.Set("Backup.Mixes", b(backupMixes.Checked));
            Settings.Set("Backup.Keep", ((int)keep.Value).ToString());
            Settings.Set("Backup.Folder", backupFolder.Text.Trim());
            Settings.Set("Install.Place", new[] { "suggested", "ecache", "expand", "loose" }[Math.Max(0, place.SelectedIndex)]);
            Settings.Set("Install.Existing", new[] { "merge", "replace", "skip" }[Math.Max(0, existing.SelectedIndex)]);
            Settings.Set("Install.Header", b(header.Checked));
            Settings.Set("Install.XccNames", b(xcc.Checked));
            Settings.Set("Install.Confirm", b(confirm.Checked));
            Settings.Set("Check.Vinifera", b(vinifera.Checked));
            Settings.Set("View.UnitsOnly", b(startView.SelectedIndex == 0));
            Settings.Set("View.Thumbs", b(thumbs.Checked));
            Settings.Set("View.AnimMs", ((int)animMs.Value).ToString());
            Settings.Set("Flh.North", ((int)flhN.Value).ToString());
            Settings.Set("Flh.West", ((int)flhW.Value).ToString());
        }
    }
}
