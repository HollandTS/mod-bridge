using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TSModInstaller
{
    public class MainForm : Form
    {
        GameInstall game;
        ModPackage mod;
        ModAnalyzer analysis;
        ArtSource art = new ArtSource();
        bool loading;
        ModItem current;
        readonly Dictionary<ModItem, Bitmap[]> thumbs = new Dictionary<ModItem, Bitmap[]>();

        // top
        TextBox gameBox;
        Label gameInfo, rulesLabel, artLabel, modLabel;
        // pages
        readonly List<Button> tabButtons = new List<Button>();
        readonly List<Control> pages = new List<Control>();
        Panel pageHost;
        // pick page
        TextBox searchBox;
        ComboBox showCombo;
        ListBox unitList;
        SplitContainer pickSplit, detailSplit;
        PictureBox cameoPic, framePic;
        Label nameLabel, stateLabel, kindReason, neededLabel;
        CheckBox pickCheck, registerCheck;
        ComboBox kindCombo, rulesAction, artAction;
        TreeView depTree;
        ShpViewer viewer;
        TextBox rulesText, artText;
        // other pages
        ListView filesList, iniList, problemList;
        ShpViewer filesViewer;
        SplitContainer filesSplit;
        TextBox iniPreview, previewText;
        // bottom
        ComboBox mixCombo;
        Label mixWhy, statusLabel;
        Button installButton;

        class MixChoice { public string Label, MixName; public override string ToString() => Label; }

        public MainForm(string startPath)
        {
            Text = "TS Mod Installer 2.1";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(1280, 820);
            MinimumSize = new Size(980, 640);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) OpenMod(files[0]);
            };
            BuildUi();
            Theme.Apply(this);
            Theme.DarkTitle(this);
            Shown += (s, e) =>
            {
                try { pickSplit.SplitterDistance = 430; detailSplit.SplitterDistance = Math.Max(150, detailSplit.Height * 3 / 5); filesSplit.SplitterDistance = Math.Max(300, filesSplit.Width - 420); } catch { }
                string folder = Settings.Get("GameFolder");
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) AskGameFolder(true);
                else LoadGame(folder);
                if (startPath != null) OpenMod(startPath);
            };
        }

        // ======================= layout =======================

        static Label L(string t, Color? c = null, bool bold = false) =>
            new Label { Text = t, AutoSize = true, Margin = new Padding(4, 8, 4, 2), ForeColor = c ?? Theme.Textc, Font = bold ? new Font("Segoe UI", 9f, FontStyle.Bold) : null };

        void BuildUi()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(8) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            // --- game folder
            var g = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 5, RowCount = 2, BackColor = Theme.Surface, Padding = new Padding(6, 4, 6, 4), Margin = new Padding(0, 0, 0, 6) };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.Controls.Add(L("Game folder:", null, true), 0, 0);
            gameBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 6, 4, 4) };
            gameBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; UseGameFolder(gameBox.Text.Trim().Trim('"')); } };
            g.Controls.Add(gameBox, 1, 0);
            g.Controls.Add(Theme.MakeButton("Browse...", (s, e) => AskGameFolder(false)), 2, 0);
            g.Controls.Add(Theme.MakeButton("Use this path", (s, e) => UseGameFolder(gameBox.Text.Trim().Trim('"'))), 3, 0);
            gameInfo = L("", Theme.Dim);
            g.Controls.Add(gameInfo, 4, 0);
            var iniRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0) };
            iniRow.Controls.Add(L("Rules:"));
            rulesLabel = L("-", Theme.Dim);
            iniRow.Controls.Add(rulesLabel);
            iniRow.Controls.Add(Theme.MakeButton("Rules file...", (s, e) => PickGameIni(true)));
            iniRow.Controls.Add(L("   Art:"));
            artLabel = L("-", Theme.Dim);
            iniRow.Controls.Add(artLabel);
            iniRow.Controls.Add(Theme.MakeButton("Art file...", (s, e) => PickGameIni(false)));
            iniRow.Controls.Add(Theme.MakeButton("Find again", (s, e) => { ClearIniOverrides(); if (game != null) LoadGame(game.Folder); }));
            g.Controls.Add(iniRow, 0, 1);
            g.SetColumnSpan(iniRow, 5);
            root.Controls.Add(g, 0, 0);

            // --- mod
            var m = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 0, 0, 4) };
            m.Controls.Add(Theme.MakeButton("Open mod zip...", (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "Zip files (*.zip)|*.zip|All files (*.*)|*.*", Title = "Open a mod zip" })
                    if (d.ShowDialog(this) == DialogResult.OK) OpenMod(d.FileName);
            }));
            m.Controls.Add(Theme.MakeButton("Open mod folder...", (s, e) =>
            {
                var p = FolderPicker.Pick(this, "Pick the folder of the mod", Settings.Get("LastModFolder"));
                if (p != null) { Settings.Set("LastModFolder", Path.GetDirectoryName(p.TrimEnd('\\'))); OpenMod(p); }
            }));
            m.Controls.Add(Theme.MakeButton("Add an INI file to the mod...", (s, e) => AddIniToMod()));
            modLabel = L("No mod open. You can also drag a zip or folder onto this window.", Theme.Dim);
            m.Controls.Add(modLabel);
            root.Controls.Add(m, 0, 1);

            // --- tab strip
            var strip = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            root.Controls.Add(strip, 0, 2);
            pageHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 0) };
            root.Controls.Add(pageHost, 0, 3);
            AddPage(strip, "Pick units", BuildPickPage());
            AddPage(strip, "Files", BuildFilesPage());
            AddPage(strip, "INI files", BuildIniPage());
            AddPage(strip, "Problems", BuildProblemsPage());
            AddPage(strip, "Preview", BuildPreviewPage());
            ShowPage(0);

            // --- bottom
            var b = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 7, RowCount = 3, BackColor = Theme.Surface, Padding = new Padding(6, 4, 6, 4), Margin = new Padding(0, 6, 0, 0) };
            b.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            b.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330));
            b.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            b.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            b.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            b.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            b.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            b.Controls.Add(L("Put the files in:", null, true), 0, 0);
            mixCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Dock = DockStyle.Fill, Margin = new Padding(4, 6, 4, 4) };
            b.Controls.Add(mixCombo, 1, 0);
            mixWhy = L("", Theme.Dim);
            mixWhy.Margin = new Padding(4, 0, 4, 0);
            b.Controls.Add(mixWhy, 0, 1);
            b.SetColumnSpan(mixWhy, 7);
            b.Controls.Add(Theme.MakeButton("Settings...", (s, e) => OpenSettings()), 3, 0);
            b.Controls.Add(Theme.MakeButton("FireFLH finder", (s, e) => OpenFlhFinder(null, null, null)), 4, 0);
            b.Controls.Add(Theme.MakeButton("Undo an install...", (s, e) => UndoInstall()), 5, 0);
            installButton = Theme.MakeButton("Install", (s, e) => DoInstall(), true);
            installButton.Enabled = false;
            b.Controls.Add(installButton, 6, 0);
            statusLabel = L("", Theme.Accent);
            b.Controls.Add(statusLabel, 0, 2);
            b.SetColumnSpan(statusLabel, 7);
            root.Controls.Add(b, 0, 4);
        }

        void AddPage(FlowLayoutPanel strip, string title, Control page)
        {
            int index = pages.Count;
            var btn = new Button { Text = title, AutoSize = true, FlatStyle = FlatStyle.Flat, Padding = new Padding(10, 3, 10, 3), Margin = new Padding(0, 0, 2, 0), Tag = "themed" };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (s, e) => ShowPage(index);
            strip.Controls.Add(btn);
            tabButtons.Add(btn);
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            pageHost.Controls.Add(page);
            pages.Add(page);
        }

        void ShowPage(int index)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                pages[i].Visible = i == index;
                tabButtons[i].BackColor = i == index ? Theme.Selected : Theme.Surface;
                tabButtons[i].ForeColor = i == index ? Color.White : Theme.Dim;
                tabButtons[i].FlatAppearance.MouseOverBackColor = Theme.ButtonHover;
            }
            if (index == 4) RefreshPreview();
            if (index == 1) FillFiles();
        }

        Control BuildPickPage()
        {
            pickSplit = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 5 };

            // left: the list
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var f1 = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            f1.Controls.Add(L("Search:"));
            searchBox = new TextBox { Width = 160, Margin = new Padding(4, 6, 4, 2) };
            searchBox.TextChanged += (s, e) => FillList(current);
            f1.Controls.Add(searchBox);
            showCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(4, 6, 4, 2) };
            showCombo.Items.AddRange(new object[] { "Units only", "Everything" });
            showCombo.SelectedIndex = Opt.UnitsOnly ? 0 : 1;
            showCombo.SelectedIndexChanged += (s, e) => FillList(current);
            f1.Controls.Add(showCombo);
            left.Controls.Add(f1, 0, 0);
            var f2 = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            f2.Controls.Add(Theme.MakeButton("Pick all shown", (s, e) => PickAllShown(true)));
            f2.Controls.Add(Theme.MakeButton("Pick none", (s, e) => PickAllShown(false)));
            f2.Controls.Add(Theme.MakeButton("Untick installed", (s, e) => UntickInstalled()));
            f2.Controls.Add(L("Tick a unit to install it. What it needs comes with it.", Theme.Dim));
            left.Controls.Add(f2, 0, 1);
            unitList = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawVariable, IntegralHeight = false, Tag = "themed", BackColor = Theme.Input, BorderStyle = BorderStyle.None };
            unitList.MeasureItem += (s, e) => e.ItemHeight = e.Index >= 0 && e.Index < unitList.Items.Count && unitList.Items[e.Index] is ModItem it ? (HasThumb(it) ? 58 : 34) : 30;
            unitList.DrawItem += DrawUnitRow;
            unitList.MouseDown += (s, e) =>
            {
                int i = unitList.IndexFromPoint(e.Location);
                if (i < 0 || i >= unitList.Items.Count) return; // clicked below the last row
                if (unitList.Items[i] is ModItem it && e.X < 30) TogglePick(it);
            };
            unitList.KeyDown += (s, e) => { if (e.KeyCode == Keys.Space && unitList.SelectedItem is ModItem it) { e.SuppressKeyPress = true; TogglePick(it); } };
            unitList.SelectedIndexChanged += (s, e) => { if (!loading) ShowItem(unitList.SelectedItem as ModItem); };
            unitList.HandleCreated += (s, e) => { };
            left.Controls.Add(unitList, 0, 2);
            pickSplit.Panel1.Controls.Add(left);

            // right: details
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(6, 0, 0, 0) };
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var head = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Theme.Surface, Padding = new Padding(6) };
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            cameoPic = new PictureBox { Size = new Size(128, 96), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Input, Margin = new Padding(2) };
            framePic = new PictureBox { Size = new Size(96, 96), SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Theme.Input, Margin = new Padding(2) };
            head.Controls.Add(cameoPic, 0, 0);
            head.Controls.Add(framePic, 1, 0);
            var info = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            nameLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 13f, FontStyle.Bold), Text = "Open a mod to see what it adds.", Margin = new Padding(4, 0, 4, 0) };
            info.Controls.Add(nameLabel);
            stateLabel = new Label { AutoSize = true, Margin = new Padding(5, 0, 4, 2) };
            info.Controls.Add(stateLabel);
            var r1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            pickCheck = new CheckBox { Text = "Install this", AutoSize = true, Margin = new Padding(5, 6, 10, 2), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            pickCheck.CheckedChanged += (s, e) => { if (!loading && current != null && current.Selected != pickCheck.Checked) TogglePick(current); };
            r1.Controls.Add(pickCheck);
            r1.Controls.Add(L("Kind:"));
            kindCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, FormattingEnabled = true, Margin = new Padding(4, 5, 4, 2) };
            foreach (ItemKind k in Enum.GetValues(typeof(ItemKind))) kindCombo.Items.Add(k);
            kindCombo.Format += (s, e) => { if (e.ListItem is ItemKind) e.Value = ModAnalyzer.KindLabel((ItemKind)e.ListItem); };
            kindCombo.SelectionChangeCommitted += (s, e) =>
            {
                if (current == null) return;
                current.Kind = (ItemKind)kindCombo.SelectedItem;
                current.KindReason = "you picked it";
                current.AlreadyListed = current.ListName != null && game?.Rules != null && game.Rules.ListContains(current.ListName, current.Name);
                current.Register = current.ListName != null && !current.AlreadyListed;
                FillList(current);
            };
            r1.Controls.Add(kindCombo);
            kindReason = L("", Theme.Dim);
            r1.Controls.Add(kindReason);
            info.Controls.Add(r1);
            var r2 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            r2.Controls.Add(L("Rules:"));
            rulesAction = ActionCombo();
            rulesAction.SelectionChangeCommitted += (s, e) => { if (current != null) { current.RulesAction = (ItemAction)rulesAction.SelectedItem; unitList.Invalidate(); } };
            r2.Controls.Add(rulesAction);
            r2.Controls.Add(L("Art:"));
            artAction = ActionCombo();
            artAction.SelectionChangeCommitted += (s, e) => { if (current != null) { current.ArtAction = (ItemAction)artAction.SelectedItem; unitList.Invalidate(); } };
            r2.Controls.Add(artAction);
            registerCheck = new CheckBox { AutoSize = true, Margin = new Padding(10, 7, 3, 2) };
            registerCheck.CheckedChanged += (s, e) => { if (!loading && current != null) current.Register = registerCheck.Checked; };
            r2.Controls.Add(registerCheck);
            info.Controls.Add(r2);
            neededLabel = L("", Theme.Info);
            info.Controls.Add(neededLabel);
            head.Controls.Add(info, 2, 0);
            right.Controls.Add(head, 0, 0);

            detailSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5 };
            var topPart = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            topPart.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            topPart.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            topPart.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topPart.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            topPart.Controls.Add(L("What it brings and needs (click to see the picture):", null, true), 0, 0);
            topPart.Controls.Add(L("Pictures (SHP):", null, true), 1, 0);
            depTree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, ShowNodeToolTips = true, FullRowSelect = true };
            depTree.AfterSelect += (s, e) => { var f = e.Node?.Tag as string; if (f != null) viewer.ShowFile(f); };
            topPart.Controls.Add(depTree, 0, 1);
            viewer = new ShpViewer { Dock = DockStyle.Fill, Source = art };
            topPart.Controls.Add(viewer, 1, 1);
            detailSplit.Panel1.Controls.Add(topPart);

            var texts = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            texts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            texts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            texts.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            texts.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            texts.Controls.Add(L("Rules lines (you can edit them):", null, true), 0, 0);
            var artHead = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            artHead.Controls.Add(L("Art lines (click a Sequence or ...FireFLH line):", null, true));
            texts.Controls.Add(artHead, 1, 0);
            rulesText = CodeBox();
            rulesText.TextChanged += (s, e) => { if (current != null && !loading) { current.RulesEdited = Lines(rulesText.Text); current.UserEdited = true; } };
            artText = CodeBox();
            artText.TextChanged += (s, e) => { if (current != null && !loading) { current.ArtEdited = Lines(artText.Text); current.UserEdited = true; } };
            artText.Leave += (s, e) => { if (current != null && analysis != null) { analysis.Refresh(current); FillDeps(current); unitList.Invalidate(); } };
            rulesText.Leave += (s, e) => { if (current != null && analysis != null) { analysis.Refresh(current); FillDeps(current); unitList.Invalidate(); } };
            foreach (var tb in new[] { rulesText, artText })
            {
                var box = tb;
                box.MouseUp += (s, e) => { int ci = box.GetCharIndexFromPosition(e.Location); BeginInvoke((Action)(() => FlhClick(box, ci))); };
            }
            texts.Controls.Add(rulesText, 0, 1);
            artSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, Panel2Collapsed = true, Orientation = Orientation.Horizontal };
            artSplit.Panel1.Controls.Add(artText);
            artSplit.Panel2.Controls.Add(BuildSequencePanel());
            artSplit.Panel2.Resize += (s, e) => seqUsers.MaximumSize = new Size(Math.Max(100, artSplit.Panel2.Width - 16), 0);
            texts.Controls.Add(artSplit, 1, 1);
            detailSplit.Panel2.Controls.Add(texts);
            right.Controls.Add(detailSplit, 0, 1);
            pickSplit.Panel2.Controls.Add(right);
            return pickSplit;
        }

        static List<string> Lines(string text) => text.Replace("\r", "").Split('\n').ToList();

        // ======================= infantry sequence box =======================

        SplitContainer artSplit;
        Label seqTitle, seqUsers, seqHint;
        TextBox seqText;
        Button seqNewButton;
        string seqName;
        ModItem seqItem; // the sequence entry when the mod has it (then it can be edited)

        Control BuildSequencePanel()
        {
            var lay = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Theme.Surface, Padding = new Padding(4, 2, 4, 2) };
            lay.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lay.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lay.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var top = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            seqTitle = L("Sequence", null, true);
            top.Controls.Add(seqTitle);
            seqNewButton = Theme.MakeButton("New sequence", (s, e) => NewSequence(), true);
            seqNewButton.Padding = new Padding(8, 1, 8, 1);
            top.Controls.Add(seqNewButton);
            top.Controls.Add(Theme.MakeButton("Close", (s, e) => artSplit.Panel2Collapsed = true));
            lay.Controls.Add(top, 0, 0);
            seqUsers = L("", Theme.Dim);
            seqUsers.MaximumSize = new Size(700, 0);
            seqUsers.Margin = new Padding(4, 0, 4, 2);
            lay.Controls.Add(seqUsers, 0, 1);
            seqHint = seqUsers; // one label for both
            seqText = CodeBox();
            seqText.TextChanged += (s, e) => { if (!loading && seqItem != null) { seqItem.ArtEdited = Lines(seqText.Text); seqItem.UserEdited = true; } };
            lay.Controls.Add(seqText, 0, 2);
            return lay;
        }

        /// <summary>Opens the box beside the Art lines with this infantry sequence.</summary>
        void ShowSequence(string name)
        {
            if (string.IsNullOrEmpty(name) || analysis == null) return;
            seqName = name;
            ModItem mi;
            seqItem = analysis.ByName.TryGetValue(name, out mi) && mi.ArtLines != null ? mi : null;
            List<string> lines = seqItem != null ? seqItem.ArtLines
                : game?.Art != null && game.Art.HasSection(name) ? game.Art.GetBody(name).Where(l => l.Trim().Length > 0).ToList() : null;
            loading = true;
            seqText.Text = lines != null ? string.Join("\r\n", lines) : "";
            loading = false;
            var users = analysis.SequenceUsers(name, current);
            seqTitle.Text = "Sequence [" + name + "]" + (seqItem != null ? "  (from the mod)" : lines != null ? "  (in your game)" : "  (not found!)");
            string usedText = users.Count == 0 ? "Only this unit uses it." :
                "Also used by " + users.Count + " other " + (users.Count == 1 ? "entry" : "entries") + ": " + string.Join(", ", users.Take(10)) + (users.Count > 10 ? " and " + (users.Count - 10) + " more" : "") + ".";
            bool editable = seqItem != null && users.Count == 0;
            seqText.ReadOnly = seqItem == null;
            string hint = seqItem == null ? " It is in your game, so click New sequence to make an own copy for " + current?.Name + "."
                : users.Count > 0 ? " Changes here change it for all of them. New sequence makes an own copy for " + current?.Name + "."
                : " You can edit it here.";
            seqUsers.Text = usedText + hint;
            seqUsers.ForeColor = users.Count == 0 ? Theme.Dim : Theme.Warn;
            seqNewButton.Visible = current != null && lines != null && !editable;
            artSplit.Panel2Collapsed = false;
            try
            {
                // make room: the text area grows a bit, then the art box and the sequence box share it
                if (detailSplit.Height - detailSplit.SplitterDistance < 380) detailSplit.SplitterDistance = Math.Max(120, detailSplit.Height - 380);
                artSplit.SplitterDistance = Math.Max(60, artSplit.Height / 3);
            }
            catch { }
        }

        /// <summary>Makes a copy of the sequence just for the current unit and points its Art to it.</summary>
        void NewSequence()
        {
            if (current == null || analysis == null || seqName == null) return;
            string oldName = seqName;
            var lines = Lines(seqText.Text).Where(l => l.Trim().Length > 0).ToList();
            string baseName = current.Name + "Sequence", name = baseName;
            for (int n = 2; analysis.NameTaken(name); n++) name = baseName + n;
            var seq = analysis.AddSequence(name, lines);
            // point the unit's Sequence= line to the new one
            var art = artText.Lines.ToList();
            int idx = art.FindIndex(l => IniDocument.ParseKey(l)?.Key.Equals("Sequence", StringComparison.OrdinalIgnoreCase) == true);
            if (idx >= 0) art[idx] = "Sequence=" + name; else art.Add("Sequence=" + name);
            artText.Lines = art.ToArray(); // also updates the unit's Art lines
            if (current.ArtAction == ItemAction.Skip) { current.ArtAction = ItemAction.Merge; artAction.SelectedItem = ItemAction.Merge; }
            analysis.Refresh(current);
            FillDeps(current);
            unitList.Invalidate();
            ShowSequence(name);
            statusLabel.Text = "Made " + name + ", a copy of " + oldName + " only for " + current.Name + ". It is installed with the unit.";
        }

        static TextBox CodeBox() => new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new Font("Consolas", 9.5f), AcceptsReturn = true
        };

        static ComboBox ActionCombo()
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, FormattingEnabled = true, Margin = new Padding(4, 5, 4, 2) };
            foreach (ItemAction a in Enum.GetValues(typeof(ItemAction))) c.Items.Add(a);
            c.Format += (s, e) =>
            {
                if (!(e.ListItem is ItemAction)) return;
                switch ((ItemAction)e.ListItem)
                {
                    case ItemAction.Add: e.Value = "Add as new"; break;
                    case ItemAction.Merge: e.Value = "Update (keep other keys)"; break;
                    case ItemAction.Replace: e.Value = "Replace the whole entry"; break;
                    case ItemAction.Skip: e.Value = "Don't change"; break;
                }
            };
            return c;
        }

        Control BuildFilesPage()
        {
            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5 };
            var lay = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            lay.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lay.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lay.Controls.Add(L("Files of picked units are copied. Tick a file that no unit uses to copy it too.", Theme.Dim), 0, 0);
            filesList = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false, BorderStyle = BorderStyle.None };
            filesList.Columns.Add("File", 170);
            filesList.Columns.Add("Will copy", 70);
            filesList.Columns.Add("What it is", 210);
            filesList.Columns.Add("Used by", 220);
            filesList.Columns.Add("Folder in the mod", 200);
            filesList.ItemCheck += (s, e) =>
            {
                if (loading) return;
                var f = filesList.Items[e.Index].Tag as ModFile;
                if (f == null) return;
                if (f.UsedBy.Count > 0)
                {
                    e.NewValue = e.CurrentValue;
                    statusLabel.Text = f.Name + " comes with " + string.Join(", ", f.UsedBy) + ". Pick or unpick that on the Pick units page.";
                    return;
                }
                f.ExtraTicked = e.NewValue == CheckState.Checked;
                BeginInvoke((Action)(() => { FillFiles(); UpdateMixChoices(); }));
            };
            filesList.SelectedIndexChanged += (s, e) =>
            {
                var f = filesList.SelectedItems.Count > 0 ? filesList.SelectedItems[0].Tag as ModFile : null;
                if (f != null && f.Ext == ".shp") filesViewer.SetFiles(new[] { new KeyValuePair<string, ItemKind?>(f.Name, KindOfFile(f)) });
            };
            lay.Controls.Add(filesList, 0, 1);
            split.Panel1.Controls.Add(lay);
            filesViewer = new ShpViewer { Dock = DockStyle.Fill, Source = art };
            split.Panel2.Controls.Add(filesViewer);
            filesSplit = split;
            return split;
        }

        ItemKind? KindOfFile(ModFile f)
        {
            if (analysis == null || f.UsedBy.Count == 0) return null;
            ModItem it;
            return analysis.ByName.TryGetValue(f.UsedBy[0], out it) ? it.Kind : (ItemKind?)null;
        }

        Control BuildIniPage()
        {
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5 };
            var lay = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            lay.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lay.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lay.Controls.Add(L("Untick a file to leave it out. Right-click a file to say where it goes (Rules, Art, or another game INI like sound.ini).", Theme.Dim), 0, 0);
            iniList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, CheckBoxes = true, BorderStyle = BorderStyle.None };
            iniList.Columns.Add("File", 320);
            iniList.Columns.Add("Goes into", 140);
            iniList.Columns.Add("Why", 320);
            iniList.Columns.Add("Entries", 200);
            iniList.SelectedIndexChanged += (s, e) =>
            {
                var ini = iniList.SelectedItems.Count > 0 ? iniList.SelectedItems[0].Tag as ModIniFile : null;
                iniPreview.Text = ini?.RawText?.Replace("\r\n", "\n").Replace("\n", "\r\n") ?? "";
            };
            iniList.ItemChecked += (s, e) =>
            {
                var ini = e.Item.Tag as ModIniFile;
                if (ini == null || loading) return;
                ini.Use = e.Item.Checked;
                BeginInvoke((Action)Reanalyze);
            };
            var menu = new ContextMenuStrip { BackColor = Theme.Surface, ForeColor = Theme.Textc, ShowImageMargin = false };
            menu.Items.Add("This file goes into Rules", null, (s, e) => SetIniRole(IniRole.Rules, null));
            menu.Items.Add("This file goes into Art", null, (s, e) => SetIniRole(IniRole.Art, null));
            menu.Items.Add("Merge it into another game INI...", null, (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "INI files (*.ini)|*.ini|All files (*.*)|*.*", InitialDirectory = game?.Folder ?? "", Title = "Pick the game INI to merge into" })
                    if (d.ShowDialog(this) == DialogResult.OK) SetIniRole(IniRole.Other, d.FileName);
            });
            iniList.ContextMenuStrip = menu;
            lay.Controls.Add(iniList, 0, 1);
            split.Panel1.Controls.Add(lay);
            iniPreview = CodeBox();
            iniPreview.ReadOnly = true;
            split.Panel2.Controls.Add(iniPreview);
            split.SplitterDistance = 260;
            return split;
        }

        Control BuildProblemsPage()
        {
            var lay = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            lay.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lay.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lay.Controls.Add(L("Double-click a line to see that entry.", Theme.Dim), 0, 0);
            problemList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None };
            problemList.Columns.Add("Entry", 180);
            problemList.Columns.Add("Note", 1000);
            problemList.DoubleClick += (s, e) =>
            {
                var it = problemList.SelectedItems.Count > 0 ? problemList.SelectedItems[0].Tag as ModItem : null;
                if (it == null) return;
                if (!ModAnalyzer.IsUnit(it.Kind)) showCombo.SelectedIndex = 1;
                ShowPage(0);
                FillList(it);
            };
            lay.Controls.Add(problemList, 0, 1);
            return lay;
        }

        Control BuildPreviewPage()
        {
            var lay = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            lay.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            lay.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lay.Controls.Add(L("This is what Install will change. Nothing is changed yet.", Theme.Dim), 0, 0);
            previewText = CodeBox();
            previewText.ReadOnly = true;
            lay.Controls.Add(previewText, 0, 1);
            return lay;
        }

        // ======================= the unit list =======================

        bool HasThumb(ModItem it) => Opt.Thumbs && ModAnalyzer.IsUnit(it.Kind) || it.Files.Any(f => f.EndsWith(".shp", StringComparison.OrdinalIgnoreCase));

        Bitmap[] Thumbs(ModItem it)
        {
            Bitmap[] t;
            if (thumbs.TryGetValue(it, out t)) return t;
            t = new Bitmap[2];
            try
            {
                string cam = Dict(it.ArtLines).Get("Cameo") ?? game?.Art?.Get(it.Name, "Cameo");
                if (cam != null)
                {
                    var s = art.GetShp(cam);
                    if (s != null) t[0] = s.Thumb(0, art.Best(cam + ".shp", null), 64, 48);
                }
                string img = analysis.ImageOf(it);
                var shp = art.GetShp(img);
                if (shp != null) t[1] = shp.Thumb(0, art.Best(img + ".shp", it.Kind), 48, 48);
            }
            catch { }
            thumbs[it] = t;
            return t;
        }

        static Dictionary<string, string> Dict(List<string> lines)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (lines == null) return d;
            foreach (var l in lines) { var kv = IniDocument.ParseKey(l); if (kv != null && !d.ContainsKey(kv.Value.Key)) d[kv.Value.Key] = kv.Value.Value; }
            return d;
        }

        HashSet<ModItem> effective = new HashSet<ModItem>();

        void DrawUnitRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= unitList.Items.Count) return;
            var g = e.Graphics;
            object o = unitList.Items[e.Index];
            var r = e.Bounds;
            if (o is string header)
            {
                using (var bg = new SolidBrush(Theme.Back)) g.FillRectangle(bg, r);
                TextRenderer.DrawText(g, header, new Font("Segoe UI", 9.5f, FontStyle.Bold), new Rectangle(r.X + 6, r.Y + 4, r.Width, r.Height - 4), Theme.Accent, TextFormatFlags.VerticalCenter);
                return;
            }
            var it = (ModItem)o;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(sel ? Theme.Selected : Theme.Input)) g.FillRectangle(bg, r);
            using (var line = new Pen(Color.FromArgb(40, 40, 44))) g.DrawLine(line, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);

            // tick box
            bool auto = !it.Selected && effective.Contains(it);
            var box = new Rectangle(r.X + 8, r.Y + (r.Height - 16) / 2, 16, 16);
            using (var p = new Pen(it.Selected ? Theme.Accent : Theme.Border, 1.5f)) g.DrawRectangle(p, box);
            if (it.Selected)
            {
                using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, Rectangle.Inflate(box, -3, -3));
            }
            else if (auto)
            {
                using (var b = new SolidBrush(Theme.Info)) g.FillRectangle(b, new Rectangle(box.X + 4, box.Y + 7, 9, 3));
            }

            int x = r.X + 32;
            if (HasThumb(it))
            {
                var t = Thumbs(it);
                var cr = new Rectangle(x, r.Y + 5, 64, 48);
                using (var b = new SolidBrush(Color.FromArgb(16, 16, 18))) g.FillRectangle(b, cr);
                if (t[0] != null) g.DrawImage(t[0], cr);
                x += 68;
                var fr = new Rectangle(x, r.Y + 5, 48, 48);
                if (t[1] != null) g.DrawImage(t[1], fr);
                x += 54;
            }
            string title = it.Name;
            string nice = Dict(it.RulesLines).Get("Name");
            if (!string.IsNullOrEmpty(nice)) title += "  " + nice;
            var titleRect = new Rectangle(x, r.Y + 4, r.Right - x - 4, 20);
            TextRenderer.DrawText(g, title, new Font("Segoe UI", 9.5f, FontStyle.Bold), titleRect, Theme.Textc, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            Color stateColor = it.State == "New" ? Theme.Accent : it.State == "Installed" ? Theme.Dim : Theme.Warn;
            string sub = it.State;
            int missing = it.Deps.Count(d => d.Where == "missing");
            if (missing > 0) { sub += "  |  " + missing + " missing"; stateColor = Theme.Bad; }
            if (auto) sub += "  |  comes with " + string.Join(", ", analysis.NeededBy(it).Select(n => n.Name).Take(3));
            else if (it.Problems.Count > 0) sub += "  |  " + it.Problems.Count + " note" + (it.Problems.Count > 1 ? "s" : "");
            if (r.Height > 40)
                TextRenderer.DrawText(g, ModAnalyzer.KindWord(it.Kind) + "  |  " + sub, Font, new Rectangle(x, r.Y + 26, r.Right - x - 4, 18), stateColor, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            else
            {
                int w = TextRenderer.MeasureText(title, new Font("Segoe UI", 9.5f, FontStyle.Bold)).Width;
                TextRenderer.DrawText(g, sub, Font, new Rectangle(x + w + 10, r.Y + 5, r.Right - x - w - 14, 20), stateColor, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        void FillList(ModItem select)
        {
            if (analysis == null) { unitList.Items.Clear(); return; }
            effective = analysis.Effective();
            loading = true;
            unitList.BeginUpdate();
            unitList.Items.Clear();
            bool unitsOnly = showCombo.SelectedIndex == 0 && analysis.Items.Any(i => ModAnalyzer.IsUnit(i.Kind));
            string q = searchBox.Text.Trim();
            foreach (var grp in analysis.Items.GroupBy(i => i.Kind).OrderBy(x => (int)x.Key))
            {
                if (unitsOnly && !ModAnalyzer.IsUnit(grp.Key)) continue;
                var list = grp.Where(i => q.Length == 0 || i.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                          (Dict(i.RulesLines).Get("Name") ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (list.Count == 0) continue;
                string lst = ModAnalyzer.ListFor(grp.Key);
                unitList.Items.Add(ModAnalyzer.KindLabel(grp.Key) + " (" + list.Count + ")" + (lst != null ? "   [" + lst + "]" : ""));
                foreach (var it in list) unitList.Items.Add(it);
            }
            unitList.EndUpdate();
            loading = false;
            int idx = select != null ? unitList.Items.IndexOf(select) : -1;
            if (idx < 0) for (int i = 0; i < unitList.Items.Count; i++) if (unitList.Items[i] is ModItem) { idx = i; break; }
            if (idx >= 0) unitList.SelectedIndex = idx; else ShowItem(null);
        }

        void TogglePick(ModItem it)
        {
            it.Selected = !it.Selected;
            AfterPickChange();
            if (it == current) ShowItem(it);
        }

        void PickAllShown(bool on)
        {
            foreach (var o in unitList.Items) if (o is ModItem it) it.Selected = on;
            AfterPickChange();
            ShowItem(current);
        }

        void UntickInstalled()
        {
            if (analysis == null) return;
            int n = 0;
            foreach (var it in analysis.Items)
                if (it.Selected && it.State.StartsWith("Installed")) { it.Selected = false; n++; }
            AfterPickChange();
            ShowItem(current);
            statusLabel.Text = n == 0 ? "None of the picked entries are installed already." : "Unticked " + n + (n == 1 ? " entry that is" : " entries that are") + " already installed. " + statusLabel.Text;
        }

        void AfterPickChange()
        {
            effective = analysis.Effective();
            unitList.Invalidate();
            UpdateMixChoices();
            UpdateStatus();
        }

        void UpdateStatus()
        {
            if (analysis == null) return;
            int picked = analysis.Items.Count(i => i.Selected);
            int units = effective.Count(i => ModAnalyzer.IsUnit(i.Kind));
            statusLabel.Text = picked == 0 ? "Nothing picked yet. Tick the units you want." :
                units + " unit(s) and " + (effective.Count - units) + " other entries will be installed, with " + analysis.FilesToInstall().Count + " files.";
            installButton.Enabled = game != null && (effective.Count > 0 || analysis.FilesToInstall().Count > 0 || mod.Inis.Any(i => i.Use && i.Role == IniRole.Other && i.TargetIni != null));
        }

        // ======================= details =======================

        void ShowItem(ModItem it)
        {
            if (it != current && artSplit != null) artSplit.Panel2Collapsed = true;
            current = null;
            loading = true;
            try
            {
                bool has = it != null;
                foreach (Control c in new Control[] { pickCheck, kindCombo, rulesAction, artAction, registerCheck, rulesText, artText }) c.Enabled = has;
                cameoPic.Image = null; framePic.Image = null;
                depTree.Nodes.Clear();
                if (!has)
                {
                    nameLabel.Text = mod == null ? "Open a mod to see what it adds." : "Pick an entry on the left.";
                    stateLabel.Text = kindReason.Text = neededLabel.Text = "";
                    rulesText.Text = artText.Text = "";
                    viewer.SetFiles(new KeyValuePair<string, ItemKind?>[0]);
                    return;
                }
                string nice = Dict(it.RulesLines).Get("Name");
                nameLabel.Text = it.Name + (nice != null ? "  -  " + nice : "");
                var t = HasThumb(it) ? Thumbs(it) : new Bitmap[2];
                if (t[0] != null) cameoPic.Image = t[0];
                var shp = art.GetShp(analysis.ImageOf(it));
                if (shp != null) framePic.Image = shp.Thumb(0, art.Best(analysis.ImageOf(it) + ".shp", it.Kind), 96, 96);
                int missing = it.Deps.Count(d => d.Where == "missing");
                stateLabel.Text = StateText(it) + (missing > 0 ? "   |   " + missing + " thing(s) it needs are missing!" : "");
                stateLabel.ForeColor = missing > 0 ? Theme.Bad : it.State == "New" ? Theme.Accent : it.State == "Installed" ? Theme.Dim : Theme.Warn;
                pickCheck.Checked = it.Selected;
                kindCombo.SelectedItem = it.Kind;
                kindReason.Text = "because " + it.KindReason;
                rulesAction.SelectedItem = it.RulesAction;
                artAction.SelectedItem = it.ArtAction;
                rulesAction.Enabled = it.RulesLines != null;
                artAction.Enabled = it.ArtLines != null;
                string list = it.ListName;
                registerCheck.Visible = list != null;
                registerCheck.Text = it.AlreadyListed ? "Already in [" + list + "]" : "Add to [" + list + "]";
                registerCheck.Checked = it.Register;
                registerCheck.Enabled = !it.AlreadyListed;
                var by = it.Selected ? new List<ModItem>() : analysis.NeededBy(it);
                neededLabel.Text = by.Count > 0 ? "Comes with: " + string.Join(", ", by.Select(b => b.Name).Take(8)) + (by.Count > 8 ? "..." : "") : "";
                rulesText.Text = it.RulesLines != null ? string.Join("\r\n", it.RulesLines) : "";
                artText.Text = it.ArtLines != null ? string.Join("\r\n", it.ArtLines) : "";
                FillDeps(it);
                current = it;
            }
            finally { loading = false; }
        }

        string StateText(ModItem it)
        {
            switch (it.State)
            {
                case "New": return "New: not in your game yet";
                case "Installed": return "Already installed (same as in your game)";
                default: return "Already in your game, but different: installing updates it";
            }
        }

        void FillDeps(ModItem it)
        {
            var files = new List<KeyValuePair<string, ItemKind?>>();
            depTree.BeginUpdate();
            depTree.Nodes.Clear();
            var root = new TreeNode(it.Name + " (" + ModAnalyzer.KindWord(it.Kind) + ")") { ForeColor = Theme.Textc };
            AddFileNodes(root, it, files);
            AddDepNodes(root, it, files, new HashSet<ModItem> { it }, 0);
            depTree.Nodes.Add(root);
            root.ExpandAll();
            depTree.EndUpdate();
            if (root.Nodes.Count > 0) root.EnsureVisible();
            viewer.SetFiles(files);
        }

        void AddFileNodes(TreeNode parent, ModItem it, List<KeyValuePair<string, ItemKind?>> files)
        {
            foreach (var f in it.Files)
            {
                var mf = mod.FindFile(f);
                parent.Nodes.Add(new TreeNode("file: " + f + (mf?.Info != null ? "  (" + mf.Info + ")" : "")) { Tag = f.EndsWith(".shp", StringComparison.OrdinalIgnoreCase) ? f : null, ForeColor = Theme.Dim });
                if (f.EndsWith(".shp", StringComparison.OrdinalIgnoreCase)) files.Add(new KeyValuePair<string, ItemKind?>(f, it.Kind));
            }
            // a cameo that only the game has
            string cam = Dict(it.ArtLines).Get("Cameo");
            if (cam != null && !it.Files.Contains(cam + ".shp", StringComparer.OrdinalIgnoreCase))
            {
                bool inGame = game?.GameHasFile(cam + ".shp") == true;
                parent.Nodes.Add(new TreeNode("cameo: " + cam.ToLowerInvariant() + ".shp" + (inGame ? "  (in your game)" : "  (MISSING)")) { Tag = inGame ? cam.ToLowerInvariant() + ".shp" : null, ForeColor = inGame ? Theme.Dim : Theme.Bad });
                if (inGame) files.Add(new KeyValuePair<string, ItemKind?>(cam.ToLowerInvariant() + ".shp", null));
            }
        }

        void AddDepNodes(TreeNode parent, ModItem it, List<KeyValuePair<string, ItemKind?>> files, HashSet<ModItem> seen, int depth)
        {
            foreach (var grp in it.Deps.GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                var d = grp.First();
                string keys = string.Join(", ", grp.Select(x => x.Key).Distinct());
                string where;
                Color col;
                if (d.Where == "mod")
                {
                    where = d.Item.State == "New" ? "new, from the mod" : d.Item.State == "Installed" ? "from the mod, already installed" : "from the mod, updates yours";
                    col = d.Item.State == "New" ? Theme.Accent : d.Item.State == "Installed" ? Theme.Dim : Theme.Warn;
                }
                else if (d.Where == "game") { where = "already in your game"; col = Theme.Dim; }
                else { where = "MISSING: not in the mod and not in your game"; col = Theme.Bad; }
                var n = new TreeNode(keys + " = " + d.Name + "   (" + where + ")") { ForeColor = col, ToolTipText = where };
                if (d.Item != null)
                {
                    var firstShp = d.Item.Files.FirstOrDefault(f => f.EndsWith(".shp", StringComparison.OrdinalIgnoreCase));
                    n.Tag = firstShp;
                    if (seen.Add(d.Item) && depth < 5)
                    {
                        AddFileNodes(n, d.Item, files);
                        AddDepNodes(n, d.Item, files, seen, depth + 1);
                    }
                }
                else if (d.Where == "game" && game?.GameHasFile(d.Name + ".shp") == true)
                {
                    n.Tag = d.Name.ToLowerInvariant() + ".shp";
                    files.Add(new KeyValuePair<string, ItemKind?>(d.Name.ToLowerInvariant() + ".shp", ItemKind.Animation));
                }
                parent.Nodes.Add(n);
            }
        }

        // ======================= FireFLH =======================

        DateTime lastFlh;

        void FlhClick(TextBox box, int charIndex)
        {
            if (current == null || box.SelectionLength > 0 || (DateTime.Now - lastFlh).TotalMilliseconds < 600) return;
            int ci = Math.Min(charIndex >= 0 ? charIndex : box.SelectionStart, box.Text.Length);
            int line = 0;
            for (int i = 0; i < ci; i++) if (box.Text[i] == '\n') line++;
            var lines = box.Lines;
            if (line < 0 || line >= lines.Length) return;
            var kv = IniDocument.ParseKey(lines[line]);
            if (kv == null) return;
            if (box == artText && kv.Value.Key.Equals("Sequence", StringComparison.OrdinalIgnoreCase)) { ShowSequence(kv.Value.Value); return; }
            if (kv.Value.Key.IndexOf("FLH", StringComparison.OrdinalIgnoreCase) < 0) return;
            lastFlh = DateTime.Now;
            OpenFlhFinder(kv.Value.Key, kv.Value.Value, v =>
            {
                var all = box.Lines;
                all[line] = kv.Value.Key + "=" + v;
                box.Lines = all;
                statusLabel.Text = kv.Value.Key + " set to " + v + " for " + current?.Name + ".";
            });
        }

        void OpenFlhFinder(string key, string value, Action<string> apply)
        {
            var names = new List<string>();
            string start = null;
            if (current != null && analysis != null)
            {
                start = analysis.ImageOf(current).ToLowerInvariant() + ".shp";
                names.Add(start);
                if (key == null)
                {
                    // from the button: use the unit's PrimaryFireFLH line if it has one
                    var d = Dict(current.ArtLines);
                    key = d.Keys.FirstOrDefault(k => k.EndsWith("FireFLH", StringComparison.OrdinalIgnoreCase));
                    if (key != null)
                    {
                        value = d[key];
                        var box = artText;
                        int idx = Array.FindIndex(box.Lines, l => IniDocument.ParseKey(l)?.Key.Equals(key, StringComparison.OrdinalIgnoreCase) == true);
                        apply = v =>
                        {
                            var all = box.Lines;
                            if (idx >= 0 && idx < all.Length) all[idx] = key + "=" + v; else all = all.Concat(new[] { key + "=" + v }).ToArray();
                            box.Lines = all;
                        };
                    }
                    else if (current.ArtLines != null)
                    {
                        key = "PrimaryFireFLH";
                        var box = artText;
                        apply = v => { box.Lines = box.Lines.Where(l => l.Trim().Length > 0).Concat(new[] { "PrimaryFireFLH=" + v }).ToArray(); };
                    }
                }
            }
            if (mod != null) names.AddRange(mod.Files.Where(f => f.IsShp && f.ShpFrames >= 8).Select(f => f.Name));
            if (names.Count == 0 && game?.GameFileIds != null) names.Add("e1.shp");
            using (var f = new FlhFinder(art, game?.Kind ?? GameKind.TiberianSun, names, start, key, value, apply)) f.ShowDialog(this);
            lastFlh = DateTime.Now;
        }

        // ======================= game folder =======================

        void AskGameFolder(bool firstTime)
        {
            if (firstTime)
                Msg.Show(this, "Welcome! First, show me where your game is.\n\nPick the folder with Game.exe (or gamemd.exe) in it. If your rules.ini is in an INI folder and your mixes in a MIX folder, that is fine, I look there too.\n\nTip: you can paste a path in the address bar of the next window.");
            var p = FolderPicker.Pick(this, "Pick your game folder", game?.Folder ?? Settings.Get("GameFolder"));
            if (p != null) UseGameFolder(p);
            else if (game == null) statusLabel.Text = "Pick your game folder at the top before you install.";
        }

        void UseGameFolder(string folder)
        {
            string why;
            if (!GameInstall.LooksLikeGame(folder, out why))
            {
                if (!Directory.Exists(folder)) { Msg.Show(this, why); return; }
                if (Msg.Show(this, why + "\n\nUse this folder anyway?", "TS Mod Installer", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            }
            Settings.Set("GameFolder", folder);
            LoadGame(folder);
        }

        void ClearIniOverrides()
        {
            if (game == null) return;
            Settings.Set("Rules|" + game.Folder, "");
            Settings.Set("Art|" + game.Folder, "");
        }

        void PickGameIni(bool rules)
        {
            if (game == null) { AskGameFolder(false); return; }
            using (var d = new OpenFileDialog { Filter = "INI files (*.ini)|*.ini|All files (*.*)|*.*", InitialDirectory = Path.GetDirectoryName(rules ? game.RulesPath : game.ArtPath), Title = rules ? "Pick your Rules INI" : "Pick your Art INI" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Settings.Set((rules ? "Rules|" : "Art|") + game.Folder, d.FileName);
                LoadGame(game.Folder);
            }
        }

        void LoadGame(string folder)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                game = GameInstall.Load(folder, Settings.Get("Rules|" + folder), Settings.Get("Art|" + folder));
                art = new ArtSource { Game = game, Mod = mod };
                viewer.Source = art; filesViewer.Source = art;
                thumbs.Clear();
                gameBox.Text = folder;
                gameInfo.Text = game.GameName + "   |   Vinifera: " + (game.HasVinifera ? "yes" : "no");
                rulesLabel.Text = game.Rules == null ? "not found" : game.Rel(game.RulesPath) + (game.RulesFromMix ? " (now only in the mix, a copy will be saved here)" : "") + (game.RulesOverride != null && game.RulesOverride.Length > 0 ? " (picked by you)" : "");
                rulesLabel.ForeColor = game.Rules == null ? Theme.Bad : Theme.Dim;
                artLabel.Text = game.Art == null ? "not found" : game.Rel(game.ArtPath) + (game.ArtFromMix ? " (now only in the mix)" : "") + (game.ArtOverride != null && game.ArtOverride.Length > 0 ? " (picked by you)" : "");
                artLabel.ForeColor = game.Art == null ? Theme.Bad : Theme.Dim;
                statusLabel.Text = "Reading the game's mix files...";
                var g = game;
                Task.Run(() => { try { g.IndexGameFiles(); } catch { } }).ContinueWith(t =>
                {
                    if (g != game) return;
                    art = new ArtSource { Game = g, Mod = mod };
                    viewer.Source = art; filesViewer.Source = art;
                    statusLabel.Text = "Game ready: " + g.GameFileIds?.Count + " files and " + g.MixPaths.Count + " mix files found." + (g.Notes.Count > 0 ? "  " + g.Notes[0] : "");
                    thumbs.Clear();
                    if (mod != null) Reanalyze(); else UpdateMixChoices();
                }, TaskScheduler.FromCurrentSynchronizationContext());
                if (mod != null) Reanalyze();
                UpdateMixChoices();
            }
            catch (Exception ex)
            {
                Msg.Show(this, "I could not read the game folder:\n" + ex.Message);
            }
            finally { Cursor = Cursors.Default; }
        }

        // ======================= mod =======================

        void OpenMod(string path)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                mod = ModPackage.Load(path);
                art = new ArtSource { Game = game, Mod = mod };
                viewer.Source = art; filesViewer.Source = art;
                thumbs.Clear();
                searchBox.Text = "";
                Reanalyze();
                ShowPage(0);
            }
            catch (Exception ex)
            {
                Msg.Show(this, "I could not open this mod:\n" + ex.Message);
            }
            finally { Cursor = Cursors.Default; }
        }

        void AddIniToMod()
        {
            if (mod == null) { Msg.Show(this, "Open a mod first."); return; }
            using (var d = new OpenFileDialog { Filter = "INI and TXT files (*.ini;*.txt)|*.ini;*.txt|All files (*.*)|*.*", Title = "Add an INI file to this mod" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var r = Msg.Show(this, "Is " + Path.GetFileName(d.FileName) + " a Rules file?\n\nYes = Rules,  No = Art", "Where does it go?", MessageBoxButtons.YesNo);
                mod.AddExternalIni(d.FileName, r == DialogResult.Yes ? IniRole.Rules : IniRole.Art);
                Reanalyze();
            }
        }

        void Reanalyze()
        {
            if (mod == null) return;
            // keep picks when we analyse again
            var picked = new HashSet<string>(analysis?.Items.Where(i => i.Selected).Select(i => i.Name) ?? new string[0], StringComparer.OrdinalIgnoreCase);
            bool hadAnalysis = analysis != null && analysis.Mod == mod;
            var old = hadAnalysis ? analysis : null;
            ModAnalyzer.CheckVinifera = Opt.ViniferaCheck;
            analysis = ModAnalyzer.Run(mod, game);
            // what to do with entries that are already in the game but different
            var defAction = Opt.Existing == "replace" ? ItemAction.Replace : Opt.Existing == "skip" ? ItemAction.Skip : ItemAction.Merge;
            foreach (var it in analysis.Items)
            {
                if (it.RulesStatus.StartsWith("already in your Rules, different")) it.RulesAction = defAction;
                if (it.ArtStatus.StartsWith("already in your Art, different")) it.ArtAction = defAction;
            }
            if (old != null)
            {
                // keep what the user did: new sequences, edited lines, picked kinds and actions
                foreach (var o in old.Items.Where(i => i.KindReason == "you made it with New sequence" && !analysis.ByName.ContainsKey(i.Name)))
                    analysis.AddSequence(o.Name, o.ArtEdited).UserEdited = o.UserEdited;
                foreach (var o in old.Items)
                {
                    ModItem n;
                    if (!analysis.ByName.TryGetValue(o.Name, out n)) continue;
                    bool changed = false;
                    if (o.UserEdited) { n.RulesEdited = o.RulesEdited; n.ArtEdited = o.ArtEdited; n.UserEdited = true; changed = true; }
                    if (o.KindReason == "you picked it") { n.Kind = o.Kind; n.KindReason = o.KindReason; n.Register = o.Register; changed = true; }
                    if (o.UserEdited || o.KindReason == "you picked it") { n.RulesAction = o.RulesAction; n.ArtAction = o.ArtAction; }
                    if (changed) analysis.Refresh(n);
                }
                foreach (var it in analysis.Items) it.Selected = picked.Contains(it.Name);
            }
            thumbs.Clear();
            int units = analysis.Items.Count(i => ModAnalyzer.IsUnit(i.Kind));
            modLabel.Text = "Mod: " + mod.Name + "   (" + units + " units, " + analysis.Items.Count + " entries, " + mod.Files.Count + " files, " + mod.Inis.Count(i => i.Use) + " INI files used)";
            modLabel.ForeColor = Theme.Textc;
            FillList(null);
            FillInis();
            FillProblems();
            UpdateMixChoices();
            AfterPickChange();
            if (pages[4].Visible) RefreshPreview();
            if (mod.Inis.Count(i => i.Use && (i.Role == IniRole.Rules || i.Role == IniRole.Art)) == 0)
                statusLabel.Text = "I found no Rules or Art INI in this mod. Use \"Add an INI file to the mod...\" if it has one somewhere else.";
        }

        void FillFiles()
        {
            if (mod == null || analysis == null) return;
            var copy = new HashSet<ModFile>(analysis.FilesToInstall());
            loading = true;
            filesList.BeginUpdate();
            filesList.Items.Clear();
            foreach (var f in mod.Files.OrderBy(f => copy.Contains(f) ? 0 : f.Eligible ? 1 : 2).ThenBy(f => f.RelPath))
            {
                string folder = f.RelPath.Length > f.Name.Length ? f.RelPath.Substring(0, f.RelPath.Length - f.Name.Length).TrimEnd('/') : "";
                bool will = copy.Contains(f);
                var li = new ListViewItem(new[] { f.Name, will ? "yes" : "no", f.Info ?? TSModInstaller.Text.Ext(f.Name).TrimStart('.'), string.Join(", ", f.UsedBy), folder })
                {
                    Tag = f, Checked = will, ForeColor = will ? Theme.Textc : Theme.Dim
                };
                filesList.Items.Add(li);
            }
            FillLastColumn(filesList);
            filesList.EndUpdate();
            loading = false;
        }

        static void FillLastColumn(ListView lv)
        {
            // so the dark header reaches the right edge
            if (lv.Columns.Count > 0) lv.Columns[lv.Columns.Count - 1].Width = -2;
        }

        void FillInis()
        {
            loading = true;
            iniList.BeginUpdate();
            iniList.Items.Clear();
            foreach (var ini in mod.Inis)
            {
                string role = ini.Role == IniRole.Info ? "(text only)" : ini.Role == IniRole.Other ? (ini.TargetIni != null ? Path.GetFileName(ini.TargetIni) : "(not used)") : ini.Role.ToString();
                string entries = ini.Sections.Count + " sections" + (ini.ListEntries.Count > 0 ? ", " + ini.ListEntries.Count + " list lines" : "");
                iniList.Items.Add(new ListViewItem(new[] { ini.RelPath, role, ini.RoleReason ?? "", entries }) { Tag = ini, Checked = ini.Use });
            }
            FillLastColumn(iniList);
            iniList.EndUpdate();
            loading = false;
        }

        void SetIniRole(IniRole role, string target)
        {
            if (iniList.SelectedItems.Count == 0) return;
            var ini = iniList.SelectedItems[0].Tag as ModIniFile;
            if (ini == null) return;
            ini.Role = role;
            ini.TargetIni = target;
            ini.RoleReason = "you picked it";
            ini.Use = true;
            foreach (var s in ini.Sections) s.Role = role;
            Reanalyze();
            ShowPage(2);
        }

        void FillProblems()
        {
            problemList.BeginUpdate();
            problemList.Items.Clear();
            foreach (var p in analysis.Problems.Concat(mod.Notes).Concat(game?.Notes ?? new List<string>()))
                problemList.Items.Add(new ListViewItem(new[] { "(mod)", p }) { ForeColor = Theme.Textc });
            foreach (var it in analysis.Items)
            {
                foreach (var d in it.Deps.Where(d => d.Where == "missing").GroupBy(d => d.Name))
                    problemList.Items.Add(new ListViewItem(new[] { it.Name, "MISSING: " + d.Key + " (" + string.Join(", ", d.Select(x => x.Key).Distinct()) + "=) is not in this mod and not in your game." }) { Tag = it, ForeColor = Theme.Bad });
                foreach (var p in it.Problems.Where(p => p.IndexOf("is not in this mod and not in your", StringComparison.Ordinal) < 0))
                    problemList.Items.Add(new ListViewItem(new[] { it.Name, p }) { Tag = it, ForeColor = p.StartsWith("Suggested") ? Theme.Info : Theme.Warn });
            }
            FillLastColumn(problemList);
            problemList.EndUpdate();
            tabButtons[3].Text = "Problems (" + problemList.Items.Count + ")";
        }

        // ======================= where files go =======================

        void UpdateMixChoices()
        {
            mixCombo.Items.Clear();
            mixWhy.Text = "";
            if (game == null) return;
            var choices = new List<MixChoice>();
            string newEcache = game.NextMixName("ecache");
            string newExpand = game.NextMixName(game.ExpandPrefix);
            var files = analysis?.FilesToInstall().Where(f => f.Ext != ".mix").ToList() ?? new List<ModFile>();
            var clash = game.GameFileIds == null ? new List<ModFile>() : files.Where(f => game.GameHasFile(f.Name)).ToList();
            string last = Settings.Get("LastMix|" + game.Folder);
            bool lastExists = !string.IsNullOrEmpty(last) && File.Exists(game.FullPath(last));

            MixChoice suggested;
            if (clash.Count > 0 && analysis != null && clash.Any(f => f.UsedBy.Any(u => analysis.ByName.ContainsKey(u) && analysis.ByName[u].State == "New")))
            {
                suggested = new MixChoice { Label = "New " + newExpand + " (suggested)", MixName = newExpand };
                mixWhy.Text = clash.Count + " file(s) have the same name as files the game has (like " + clash[0].Name + "). An expand mix wins over the game's files.";
            }
            else if (lastExists)
            {
                suggested = new MixChoice { Label = "Add to " + last + " (suggested, used last time)", MixName = last };
                mixWhy.Text = "The files are new to the game, so an ecache mix works.";
            }
            else
            {
                suggested = new MixChoice { Label = "New " + newEcache + " (suggested)", MixName = newEcache };
                mixWhy.Text = "The files are new to the game, so a new ecache mix keeps them together.";
            }
            choices.Add(suggested);
            if (!Same(suggested.MixName, newEcache)) choices.Add(new MixChoice { Label = "New " + newEcache, MixName = newEcache });
            foreach (var m in game.ExistingMixes("ecache").Concat(game.ExistingMixes(game.ExpandPrefix)))
                if (!Same(m, suggested.MixName)) choices.Add(new MixChoice { Label = "Add to " + m, MixName = m });
            if (!Same(suggested.MixName, newExpand)) choices.Add(new MixChoice { Label = "New " + newExpand, MixName = newExpand });
            choices.Add(new MixChoice { Label = "Loose files in the game folder (no mix)", MixName = null });
            foreach (var c in choices) mixCombo.Items.Add(c);
            int pick = 0;
            string place = Opt.Place;
            if (place == "ecache") pick = choices.FindIndex(c => Same(c.MixName, newEcache));
            else if (place == "expand") pick = choices.FindIndex(c => Same(c.MixName, newExpand));
            else if (place == "loose") pick = choices.FindIndex(c => c.MixName == null);
            mixCombo.SelectedIndex = Math.Max(0, pick);
            if (analysis != null && files.Count == 0) mixWhy.Text = "No files to copy yet (pick a unit first).";
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        string ChosenMix(out bool ok)
        {
            ok = true;
            var c = mixCombo.SelectedItem as MixChoice;
            if (c != null) return c.MixName;
            string t = mixCombo.Text.Trim();
            if (t.Length == 0) { ok = false; return null; }
            if (!t.EndsWith(".mix", StringComparison.OrdinalIgnoreCase)) t += ".mix";
            if (Path.GetFileName(t).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || t.Contains("..")) { ok = false; return null; }
            return t;
        }

        // ======================= install and undo =======================

        void RefreshPreview()
        {
            if (analysis == null || game == null) { previewText.Text = game == null ? "Pick your game folder first." : "Open a mod first."; return; }
            bool ok;
            string mix = ChosenMix(out ok);
            previewText.Text = Installer.Preview(analysis, Options(mix)).Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        void DoInstall()
        {
            if (game == null) { AskGameFolder(false); return; }
            if (analysis == null) return;
            bool ok;
            string mix = ChosenMix(out ok);
            if (!ok) { Msg.Show(this, "Please pick where to put the files."); return; }
            var eff = analysis.Effective();
            var missing = eff.SelectMany(i => i.Deps.Where(d => d.Where == "missing").Select(d => i.Name + " needs " + d.Name)).Distinct().ToList();
            int nUnits = eff.Count(i => ModAnalyzer.IsUnit(i.Kind));
            int nFiles = analysis.FilesToInstall().Count;
            string msg = "Install from " + mod.Name + ":\n\n" +
                         "  " + nUnits + " unit(s): " + string.Join(", ", eff.Where(i => ModAnalyzer.IsUnit(i.Kind)).Select(i => i.Name).Take(12)) + (nUnits > 12 ? "..." : "") + "\n" +
                         "  " + (eff.Count - nUnits) + " other entries (weapons, warheads, animations...)\n" +
                         "  " + nFiles + " files into " + (mix ?? "the game folder (loose)") + "\n\n" +
                         (missing.Count > 0 ? "Careful, these are missing:\n  " + string.Join("\n  ", missing.Take(8)) + "\n\n" : "") +
                         "A backup is made first, so you can undo it.";
            if (!Opt.Backup) msg = msg.Replace("A backup is made first, so you can undo it.", "Backups are off in Settings, so this can't be undone.");
            if ((Opt.Confirm || missing.Count > 0) && Msg.Show(this, msg, "Install?", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            try
            {
                Cursor = Cursors.WaitCursor;
                var res = Installer.Install(analysis, Options(mix));
                if (mix != null) Settings.Set("LastMix|" + game.Folder, mix);
                Cursor = Cursors.Default;
                Msg.Show(this,
                    "Done!\n\n" +
                    "Rules: " + res.RulesAdded + " added, " + res.RulesChanged + " updated, " + res.Listed + " list lines\n" +
                    "Art: " + res.ArtAdded + " added, " + res.ArtChanged + " updated\n" +
                    (res.OtherIni > 0 ? "Other INI files: " + res.OtherIni + "\n" : "") +
                    "Files copied: " + res.FilesCopied + "\n\n" +
                    (res.BackupFolder != null ? "Backup: " + game.Rel(res.BackupFolder) : "No backup (off in Settings)."));
                Reanalyze();
                statusLabel.Text = "Installed from " + mod.Name + "." + (res.BackupFolder != null ? " Backup in " + Path.GetFileName(res.BackupFolder) + "." : "");
            }
            catch (Exception ex)
            {
                Cursor = Cursors.Default;
                Msg.Show(this, "The install stopped with an error:\n" + ex.Message + "\n\nIf some files changed, use \"Undo an install\" to put them back.");
            }
        }

        InstallOptions Options(string mix) => new InstallOptions
        {
            ModName = mod.Name, MixName = mix, Backup = Opt.Backup, BackupMixes = Opt.BackupMixes,
            BackupRoot = Opt.BackupFolder, KeepBackups = Opt.KeepBackups, Header = Opt.Header, XccNames = Opt.XccNames
        };

        void OpenSettings()
        {
            using (var f = new SettingsForm(game?.Folder))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
            }
            viewer.AnimMs = filesViewer.AnimMs = Opt.AnimMs;
            showCombo.SelectedIndex = Opt.UnitsOnly ? 0 : 1;
            thumbs.Clear();
            if (mod != null) Reanalyze(); else UpdateMixChoices();
            statusLabel.Text = "Settings saved.";
        }

        void UndoInstall()
        {
            if (game == null) return;
            var list = Installer.ListBackups(Installer.BackupRootFor(game.Folder, Opt.BackupFolder));
            if (list.Count == 0) { Msg.Show(this, "There is nothing to undo yet."); return; }
            using (var d = new Form { Text = "Undo an install", ClientSize = new Size(560, 340), StartPosition = FormStartPosition.CenterParent, Font = Font, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false })
            {
                var lb = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
                foreach (var b in list) lb.Items.Add(b);
                lb.SelectedIndex = 0;
                var info = new Label { Dock = DockStyle.Top, Height = 52, Padding = new Padding(6), Text = "Pick an install to undo. Its Rules, Art, INI and mix files go back to how they were before it. Undo the newest one first." };
                var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
                var ok = Theme.MakeButton("Undo it", null, true);
                ok.DialogResult = DialogResult.OK;
                var cancel = Theme.MakeButton("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                row.Controls.Add(ok); row.Controls.Add(cancel);
                d.Controls.Add(lb); d.Controls.Add(info); d.Controls.Add(row);
                d.AcceptButton = ok; d.CancelButton = cancel;
                Theme.Apply(d); Theme.DarkTitle(d);
                if (d.ShowDialog(this) != DialogResult.OK || lb.SelectedItem == null) return;
                var chosen = (Installer.BackupInfo)lb.SelectedItem;
                if (list.IndexOf(chosen) > 0 && Msg.Show(this, "This is not the newest install. Undoing it also undoes newer installs for the files they share. Go on?", "Undo", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                var log = Installer.Restore(chosen);
                game.Reload();
                Msg.Show(this, "Undone:\n" + string.Join("\n", log));
                if (mod != null) Reanalyze();
                UpdateMixChoices();
            }
        }
    }
}
