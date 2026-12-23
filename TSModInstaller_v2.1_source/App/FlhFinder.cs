using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TSModInstaller
{
    /// <summary>
    /// Finds a FireFLH by clicking the muzzle on two pictures of the unit: facing North and facing West.
    /// F = forward, L = to the right side, H = up, in leptons (256 leptons = 1 cell).
    /// </summary>
    class FlhFinder : Form
    {
        readonly ArtSource source;
        readonly GameKind game;
        readonly Action<string> apply;
        readonly string key;

        readonly ComboBox shpCombo, palCombo, zoomCombo;
        readonly NumericUpDown northFrame, westFrame, fBox, lBox, hBox;
        readonly ShpCanvas north, west;
        readonly CheckBox northOnly;
        readonly Label resultLabel;
        readonly Button useButton;

        PointF? clickN, clickW;
        PointF originN, originW;
        int[] current; // FLH that the line has now
        bool busy;

        // screen pixels per lepton: a = half cell width / 256, b = half cell height / 256, c = height pixels per lepton
        double A => game == GameKind.TiberianSun ? 24.0 / 256 : 30.0 / 256;
        double B => game == GameKind.TiberianSun ? 12.0 / 256 : 15.0 / 256;
        double C => game == GameKind.TiberianSun ? 12.0 / 104 : 15.0 / 104;

        public FlhFinder(ArtSource source, GameKind game, IEnumerable<string> shpNames, string startShp, string key, string currentValue, Action<string> apply)
        {
            this.source = source; this.game = game; this.apply = apply; this.key = string.IsNullOrEmpty(key) ? "PrimaryFireFLH" : key;
            current = Parse(currentValue);
            Text = "FireFLH finder - " + this.key;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(1060, 700);
            MinimumSize = new Size(760, 520);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(8) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            top.Controls.Add(Lbl("SHP:"));
            shpCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 200 };
            foreach (var n in shpNames.Distinct(StringComparer.OrdinalIgnoreCase)) shpCombo.Items.Add(n);
            top.Controls.Add(shpCombo);
            top.Controls.Add(Lbl("Palette:"));
            palCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
            foreach (var p in source.PaletteNames()) palCombo.Items.Add(p);
            top.Controls.Add(palCombo);
            top.Controls.Add(Lbl("North frame:"));
            northFrame = new NumericUpDown { Minimum = 1, Maximum = 9999, Value = Opt.FlhNorth, Width = 64 };
            top.Controls.Add(northFrame);
            top.Controls.Add(Lbl("West frame:"));
            westFrame = new NumericUpDown { Minimum = 1, Maximum = 9999, Value = Opt.FlhWest, Width = 64 };
            top.Controls.Add(westFrame);
            top.Controls.Add(Lbl("Zoom:"));
            zoomCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
            zoomCombo.Items.AddRange(new object[] { "Auto", "2x", "3x", "4x", "5x", "6x", "8x" });
            zoomCombo.SelectedIndex = 0;
            top.Controls.Add(zoomCombo);
            root.Controls.Add(top, 0, 0);

            root.Controls.Add(new Label
            {
                AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(3, 4, 3, 6),
                Text = "Left-click the muzzle (where the shot comes out) in both pictures. Right-click to move the unit's centre point (the grey cross).\n" +
                       "Frame numbers start at 1: North is usually frame 1, West frame 3. The blue cross is the FLH the line has now, the green cross is the new one."
            }, 0, 1);

            var pics = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            pics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pics.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pics.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pics.Controls.Add(new Label { Text = "Facing North", AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, 0, 0);
            pics.Controls.Add(new Label { Text = "Facing West", AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, 1, 0);
            north = new ShpCanvas { Dock = DockStyle.Fill, Cursor = Cursors.Cross, Margin = new Padding(3) };
            west = new ShpCanvas { Dock = DockStyle.Fill, Cursor = Cursors.Cross, Margin = new Padding(3) };
            pics.Controls.Add(north, 0, 1);
            pics.Controls.Add(west, 1, 1);
            root.Controls.Add(pics, 0, 2);

            var bottom = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            bottom.Controls.Add(Lbl("F (forward):"));
            fBox = Num(); bottom.Controls.Add(fBox);
            bottom.Controls.Add(Lbl("L (right side):"));
            lBox = Num(); bottom.Controls.Add(lBox);
            bottom.Controls.Add(Lbl("H (up):"));
            hBox = Num(); bottom.Controls.Add(hBox);
            northOnly = new CheckBox { Text = "Only use the North picture (L = 0)", AutoSize = true, Margin = new Padding(12, 7, 3, 3) };
            bottom.Controls.Add(northOnly);
            resultLabel = new Label { AutoSize = true, Margin = new Padding(12, 7, 3, 3), Font = new Font(FontFamily.GenericMonospace, 10f, FontStyle.Bold), ForeColor = Theme.Accent };
            bottom.Controls.Add(resultLabel);
            bottom.Controls.Add(Theme.MakeButton("Copy", (s, e) => { try { Clipboard.SetText(Line()); } catch { } }));
            useButton = Theme.MakeButton("Use this FLH", (s, e) => { apply?.Invoke(Value()); Close(); }, true);
            useButton.Enabled = apply != null;
            bottom.Controls.Add(useButton);
            bottom.Controls.Add(Theme.MakeButton("Close", (s, e) => Close()));
            root.Controls.Add(bottom, 0, 3);

            if (current != null) { busy = true; fBox.Value = Clamp(current[0]); lBox.Value = Clamp(current[1]); hBox.Value = Clamp(current[2]); busy = false; }

            shpCombo.SelectedIndexChanged += (s, e) => LoadShp();
            shpCombo.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; LoadShp(); } };
            palCombo.SelectedIndexChanged += (s, e) => { if (busy) return; north.Pal = west.Pal = source.GetPalette(palCombo.SelectedItem as string); RefreshViews(); };
            northFrame.ValueChanged += (s, e) => RefreshViews();
            westFrame.ValueChanged += (s, e) => RefreshViews();
            zoomCombo.SelectedIndexChanged += (s, e) =>
            {
                bool auto = zoomCombo.SelectedIndex == 0;
                int z = auto ? 3 : int.Parse(((string)zoomCombo.SelectedItem).TrimEnd('x'));
                north.AutoZoom = west.AutoZoom = auto; north.Zoom = west.Zoom = z;
                RefreshViews();
            };
            north.MouseDown += (s, e) => Clicked(true, e);
            west.MouseDown += (s, e) => Clicked(false, e);
            fBox.ValueChanged += (s, e) => { if (!busy) Redraw(); };
            lBox.ValueChanged += (s, e) => { if (!busy) Redraw(); };
            hBox.ValueChanged += (s, e) => { if (!busy) Redraw(); };
            northOnly.CheckedChanged += (s, e) => Solve();

            Theme.Apply(this);
            Theme.DarkTitle(this);
            Shown += (s, e) =>
            {
                int i = startShp != null ? shpCombo.Items.IndexOf(startShp) : -1;
                if (i < 0 && shpCombo.Items.Count > 0) i = 0;
                if (i >= 0) shpCombo.SelectedIndex = i; else if (startShp != null) { shpCombo.Text = startShp; LoadShp(); }
            };
        }

        static Label Lbl(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(8, 7, 2, 0) };
        static NumericUpDown Num() => new NumericUpDown { Minimum = -2000, Maximum = 2000, Width = 70 };
        static decimal Clamp(int v) => Math.Max(-2000, Math.Min(2000, v));

        static int[] Parse(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            var parts = TSModInstaller.Text.StripComment(v).Split(',').Select(p => p.Trim()).ToArray();
            var res = new int[3];
            for (int i = 0; i < 3 && i < parts.Length; i++) int.TryParse(parts[i], out res[i]);
            return res;
        }

        string Value() => fBox.Value + "," + lBox.Value + "," + hBox.Value;
        string Line() => key + "=" + Value();

        void LoadShp()
        {
            string name = shpCombo.Text.Trim();
            var shp = source.GetShp(name);
            north.Shp = west.Shp = shp;
            var pal = source.Best(name, ItemKind.Infantry);
            north.Pal = west.Pal = pal;
            busy = true;
            palCombo.SelectedIndex = palCombo.Items.IndexOf(pal.Name);
            busy = false;
            if (shp != null)
            {
                originN = originW = new PointF(shp.Width / 2f, shp.Height / 2f);
                northFrame.Maximum = westFrame.Maximum = Math.Max(1, shp.Frames.Count);
            }
            clickN = clickW = null;
            RefreshViews();
        }

        void RefreshViews()
        {
            north.Frame = (int)northFrame.Value - 1;
            west.Frame = (int)westFrame.Value - 1;
            Redraw();
        }

        void Clicked(bool isNorth, MouseEventArgs e)
        {
            var c = (isNorth ? north : west);
            if (c.Shp == null) return;
            var p = c.ToCanvas(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                if (isNorth) originN = p; else originW = p;
                Redraw();
                return;
            }
            if (isNorth) clickN = p; else clickW = p;
            Solve();
        }

        /// <summary>Works out F, L and H from the clicked points.</summary>
        void Solve()
        {
            double f, l, h;
            bool useWest = clickW.HasValue && !northOnly.Checked;
            if (clickN.HasValue && useWest)
            {
                double dxn = clickN.Value.X - originN.X, dyn = clickN.Value.Y - originN.Y;
                double dxw = clickW.Value.X - originW.X, dyw = clickW.Value.Y - originW.Y;
                f = (dxn - dxw) / (2 * A);
                l = (dxn + dxw) / (2 * A);
                double h1 = ((l - f) * B - dyn) / C;
                double h2 = (-(f + l) * B - dyw) / C;
                h = (h1 + h2) / 2;
            }
            else if (clickN.HasValue)
            {
                double dxn = clickN.Value.X - originN.X, dyn = clickN.Value.Y - originN.Y;
                l = 0; f = dxn / A; h = (-dyn - f * B) / C;
            }
            else if (clickW.HasValue)
            {
                double dxw = clickW.Value.X - originW.X, dyw = clickW.Value.Y - originW.Y;
                l = 0; f = -dxw / A; h = (-dyw - f * B) / C;
            }
            else { Redraw(); return; }
            busy = true;
            fBox.Value = Clamp((int)Math.Round(f));
            lBox.Value = Clamp((int)Math.Round(l));
            hBox.Value = Clamp((int)Math.Round(h));
            busy = false;
            Redraw();
        }

        PointF Project(int[] flh, bool isNorth)
        {
            double f = flh[0], l = flh[1], h = flh[2];
            var o = isNorth ? originN : originW;
            double dx = isNorth ? (f + l) * A : (l - f) * A;
            double dy = isNorth ? (l - f) * B - h * C : -(f + l) * B - h * C;
            return new PointF((float)(o.X + dx), (float)(o.Y + dy));
        }

        void Redraw()
        {
            var now = new[] { (int)fBox.Value, (int)lBox.Value, (int)hBox.Value };
            foreach (var isNorth in new[] { true, false })
            {
                var c = isNorth ? north : west;
                c.Marks.Clear();
                if (c.Shp != null)
                {
                    c.Marks.Add(Tuple.Create(isNorth ? originN : originW, Color.Gray, "centre"));
                    if (current != null) c.Marks.Add(Tuple.Create(Project(current, isNorth), Theme.Info, "now"));
                    c.Marks.Add(Tuple.Create(Project(now, isNorth), Theme.Accent, "new"));
                }
                c.Invalidate();
            }
            resultLabel.Text = Line();
        }
    }
}
