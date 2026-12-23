using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ModBridge.App
{
    /// <summary>
    /// Finds a FireFLH by clicking the muzzle in two pictures of the unit: facing north and facing west.
    /// F = forward, L = to the right side, H = up, in leptons (256 leptons = 1 cell).
    /// </summary>
    class FlhWindow : DockPanel
    {
        readonly PreviewView north = new PreviewView(true), west = new PreviewView(true);
        readonly TextBox[] box = new TextBox[3]; readonly TextBlock result = Ui.Txt("", 15, Ui.Accent, true);
        readonly CheckBox northOnly; readonly bool ts; readonly string key; readonly int[] now;
        Point? clickN, clickW; Point originN, originW; int[] flh = new int[3];
        double A => ts ? 24.0 / 256 : 30.0 / 256; double B => ts ? 12.0 / 256 : 15.0 / 256; double C => ts ? 12.0 / 104 : 15.0 / 104;

        public static void Open(Session s, PlanItem p, string key, string value, Action<string> use)
        {
            var f = p.Files.FirstOrDefault(x => x.Use.Key == null && x.Use.Name.EndsWith(".shp") && x.Use.Exists);
            if (f == null) { Ui.Tell("The finder works with SHP units. This one is a voxel model or has no picture: the muzzle of a voxel is easiest to measure in the voxel editor.", "FireFLH finder"); return; }
            Open(Previews.Of(s.Source, p.Kind, p.Id, p.Rules, p.Art, f.Use, p.CustomFiles.Get(f.Use.Name) ?? f.Use.File.Read()), s.Source.Game.IsTs, key, value, use);
        }

        public static void Open(Preview p, bool ts, string key, string value, Action<string> use)
        {
            var w = Ui.NewWindow("FireFLH finder", 1040, 700);
            w.Content = new FlhWindow(p, ts, key, value, use == null ? (Action<string>)null : v => { use(v); w.Close(); }).M(16);
            w.ShowDialog();
        }

        public FlhWindow(Preview p, bool ts, string key, string value, Action<string> use)
        {
            this.ts = ts; this.key = key;
            var parts = Text.SplitList(value ?? "").ToList(); int n;
            if (parts.Count == 3) now = parts.Select(x => int.TryParse(x, out n) ? n : 0).ToArray();
            if (now != null) flh = now.ToArray();
            originN = originW = new Point(p.Shp.Width / 2.0, p.Shp.Height / 2.0);
            northOnly = Ui.Check("Only use the north picture (L = 0)", false, v => Solve());
            var row = Ui.Wrap();
            for (int i = 0; i < 3; i++) { int k = i; box[i] = Ui.Box("0", v => { int x; if (int.TryParse(v, out x)) flh[k] = x; Redraw(); }).W(66); row.Children.Add(Ui.Txt(new[] { "F forward", "L right", "H up" }[i], 12.5, Ui.Dim).M(i == 0 ? 0 : 12, 0, 6)); row.Children.Add(box[i]); }
            row.Children.Add(northOnly.M(18)); row.Children.Add(result.M(18, 0, 14));
            row.Children.Add(Ui.Btn("Copy", () => Clipboard.SetText(key + "=" + string.Join(",", flh)))); if (use != null) row.Children.Add(Ui.Btn("Use this", () => use(string.Join(",", flh)), "Primary").M(8));
            Children.Add(Ui.Hint("Left-click the muzzle, where the shot comes out, in both pictures. Right-click to move the centre of the unit (grey cross). North is usually frame 1 and west frame 3; use the sliders if this unit is different.").M(0, 0, 0, 10).Dock(Dock.Top));
            Children.Add(row.M(0, 12).Dock(Dock.Bottom));
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(Ui.Docked(Ui.Txt("Facing north", 14, null, true).M(0, 0, 0, 6).Dock(Dock.Top), north).M(0, 0, 8).At(0, 0)); g.Children.Add(Ui.Docked(Ui.Txt("Facing west", 14, null, true).M(0, 0, 0, 6).Dock(Dock.Top), west).M(8).At(0, 1));
            Children.Add(g);
            foreach (var isN in new[] { true, false })
            {
                bool nn = isN; var v = nn ? north : west; v.Cursor = Cursors.Cross;
                v.Clicked = (pt, b) => { if (b == MouseButton.Right) { if (nn) originN = pt; else originW = pt; if (clickN == null && clickW == null) { Redraw(); return; } } else if (nn) clickN = pt; else clickW = pt; Solve(); };
                v.Extra = q => { var o = nn ? originN : originW; q.Cross(o, Ui.Dim, "centre"); if (now != null) q.Cross(Project(now, nn), Ui.Info, "now"); q.Cross(Project(flh, nn), Ui.Accent, "new"); };
                v.Show(p, Math.Min(p.Shp.Frames.Count, nn ? Options.FlhNorth : Options.FlhWest) - 1);
            }
            Redraw();
        }

        void Solve()
        {
            double f, l, h;
            if (clickN != null && clickW != null && northOnly.IsChecked != true)
            {
                double dxn = clickN.Value.X - originN.X, dyn = clickN.Value.Y - originN.Y, dxw = clickW.Value.X - originW.X, dyw = clickW.Value.Y - originW.Y;
                f = (dxn - dxw) / (2 * A); l = (dxn + dxw) / (2 * A); h = (((l - f) * B - dyn) / C + (-(f + l) * B - dyw) / C) / 2;
            }
            else if (clickN != null) { l = 0; f = (clickN.Value.X - originN.X) / A; h = (-(clickN.Value.Y - originN.Y) - f * B) / C; }
            else if (clickW != null) { l = 0; f = -(clickW.Value.X - originW.X) / A; h = (-(clickW.Value.Y - originW.Y) - f * B) / C; }
            else { Redraw(); return; }
            flh = new[] { (int)Math.Round(f), (int)Math.Round(l), (int)Math.Round(h) };
            Redraw();
        }

        Point Project(int[] v, bool isN)
        {
            var o = isN ? originN : originW;
            return new Point(o.X + (isN ? (v[0] + v[1]) * A : (v[1] - v[0]) * A), o.Y + (isN ? (v[1] - v[0]) * B - v[2] * C : -(v[0] + v[1]) * B - v[2] * C));
        }

        void Redraw() { for (int i = 0; i < 3; i++) box[i].Text = flh[i].ToString(); result.Text = key + "=" + string.Join(",", flh); north.Draw(); west.Draw(); }
    }
}
