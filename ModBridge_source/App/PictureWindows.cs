using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ModBridge.App
{
    /// <summary>Choosing a size: To TS, To RA2 or your own percentage.</summary>
    static class SizePick
    {
        static readonly double[] Sizes = { 1, .8, 1.25 };
        static readonly string[] Names = { "Original size", "To TS (80%)", "To RA2 (125%)" };
        public static string Pct(double k) => (k * 100).ToString("0.#") + "%";

        /// <summary>bridge: the size of the whole bridge, to offer "like the bridge"; null to leave that out.</summary>
        public static StackPanel Make(double? own, double? bridge, Action<double?> set, string like = "Like the bridge")
        {
            var names = new List<string>(); var vals = new List<double?>();
            if (bridge != null) { names.Add(like + " (" + Pct(bridge.Value) + ")"); vals.Add(null); }
            for (int i = 0; i < Sizes.Length; i++) { names.Add(Names[i]); vals.Add(Sizes[i]); }
            int at = vals.FindIndex(v => v == null ? own == null : own != null && Math.Abs(v.Value - own.Value) < .0005);
            bool other = at < 0; names.Add("Other…"); if (other) at = names.Count - 1;
            var row = Ui.Row(); 
            Func<double, TextBox> box = v => Ui.Box((v * 100).ToString("0.#"), t => { double d; if (!double.TryParse(t.Replace("%", "").Replace(",", ".").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) || d < 10 || d > 400) throw new InvalidOperationException("Type a size between 10 and 400 percent."); set(d / 100); }).W(58).Id("size");
            var c = Ui.Combo(names, at, i =>
            {
                if (i < vals.Count) { set(vals[i]); return; }
                if (row.Children.Count > 1) return;
                var b = box(own ?? bridge ?? 1); row.Children.Add(b.M(6)); row.Children.Add(Ui.Txt("%").M(4)); b.Focus(); b.SelectAll();
            }).W(178);
            row.Children.Add(c); if (other) { row.Children.Add(box(own ?? 1).M(6)); row.Children.Add(Ui.Txt("%").M(4)); }
            return row;
        }

        public static ComboBox Method(bool bigger, string id, Action<string> set)
        {
            var l = Resizer.All.Where(m => bigger || m.Tool == null && !m.Edge).ToList();
            var c = Ui.Combo(l.Select(m => m.Name), Math.Max(0, l.FindIndex(m => m.Id == id)), i => set(l[i].Id)).W(230);
            return c.Tip(string.Join("\n", l.Select(m => m.Name + ": " + m.Hint)));
        }
    }

    /// <summary>The same frame made by every resizer, next to each other.</summary>
    class CompareWindow : DockPanel
    {
        readonly WrapPanel cards = new WrapPanel(); readonly Shp one; readonly Palette a, b; readonly bool house; double k; int zoom; readonly Action<string, bool> use;

        public CompareWindow(Shp s, int frame, Palette from, Palette to, bool keepHouse, double scale, Action<string, bool> picked)
        {
            one = s.Only(frame); a = from; b = to ?? from; house = keepHouse; k = scale; use = picked;
            Children.Add(Ui.Docked(Ui.Row(Ui.Txt("Size", 13).M(0, 0, 8), SizePick.Make(k, null, v => { k = v ?? 1; Fill(); })).Dock(Dock.Right), Ui.Hint("The same frame, made by each resizer. Pick the one you like best; it counts for everything you make " + (k < 1 ? "smaller." : "bigger."))).M(0, 0, 0, 10).Dock(Dock.Top));
            Children.Add(Ui.Scroll(cards)); Fill();
        }

        public void Fill()
        {
            cards.Children.Clear();
            // every card the same zoom, so sizes can be compared too
            var o = one.AllBounds(); double big = Math.Max(1, k); zoom = Math.Max(1, Math.Min(6, (int)Math.Min(242.0 / Math.Max(1, o.W * big), 182.0 / Math.Max(1, o.H * big))));
            Card("Original", null, one, a, null);
            foreach (var m in Resizer.All.Where(m => k > 1 || m.Tool == null && !m.Edge)) Card(m.Name, m.Hint, null, b, m);
        }

        void Card(string name, string hint, Shp shp, Palette pal, ResizeMethod m)
        {
            var pic = new Grid { Width = 250, Height = 190, Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2B, 0x33, 0x3A)), ClipToBounds = true };
            Action<Shp> show = s => { pic.Children.Clear(); var box = s.AllBounds(); var p = s.Render(0, pal).Crop(box); int z = zoom; bool small = p.W > 250 || p.H > 190; var i = Ui.Img(p, small ? 246 : p.W * z, small ? 186 : p.H * z); if (small) System.Windows.Media.RenderOptions.SetBitmapScalingMode(i, System.Windows.Media.BitmapScalingMode.HighQuality); pic.Children.Add(i); };
            var btn = m == null ? null : Ui.Btn("Use this one", () => { use(m.Id, k > 1); Window.GetWindow(this)?.Close(); });
            if (shp != null) show(shp);
            else if (m.Tool == null) show(Resizer.Shp(one, a, b, house, k, m));
            else
            {
                pic.Children.Add(Ui.Txt("Working on it…\nThe first time can take a minute:\nWindows checks new programs first.", 12.5, Ui.Dim)); double kk = k; ((FrameworkElement)pic.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
                Task.Run(() => { var r = Resizer.Shp(one, a, b, house, kk, m); r.Pixels(r.Frames[0]); return r; }).ContinueWith(t => { if (t.IsFaulted) { pic.Children.Clear(); pic.Children.Add(Ui.Txt(t.Exception.GetBaseException().Message, 12, Ui.Bad, false, true).M(8)); btn.IsEnabled = false; } else show(t.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            var card = Ui.Card(Ui.Col(pic, Ui.Docked(btn?.Dock(Dock.Right), Ui.Txt(name, 13, null, true)).M(0, 8)), 10).M(0, 0, 10, 10); if (hint != null) card.Tip(hint);
            cards.Children.Add(card);
        }

        public static void Open(Session s, Plan plan, PlanItem p, PlanFile f, Shp shp, int frame, double k, Action changed)
        {
            string x, y; Palette a, b; plan.PalettesOf(p, f, out x, out y, out a, out b);
            var w = Ui.NewWindow("Compare resizers", 1130, 760);
            w.Content = new CompareWindow(shp, frame, a ?? Palette.Gray(), b, x.StartsWith("unit"), k == 1 ? s.Source.Game.IsTs ? 1.25 : .8 : k, (id, up) => { if (up) Options.Bigger = s.Cart.Bigger = id; else Options.Smaller = s.Cart.Smaller = id; Options.Save(); changed(); }).M(16);
            w.ShowDialog();
        }
    }

    /// <summary>Picks a palette: one of a game, or a file.</summary>
    static class PalettePicker
    {
        public static List<string> Names(Game g) => g == null ? new List<string>() : g.AllFiles.Where(f => f.Name != null && f.Name.EndsWith(".pal", StringComparison.OrdinalIgnoreCase) && f.Reachable && (f.Size == 768 || f.Size < 0)).Select(f => f.Name.ToLowerInvariant()).Distinct().OrderBy(n => n).ToList();

        /// <summary>The colours of a palette as a small picture.</summary>
        public static Image Swatch(Palette p)
        {
            var q = new Pic(32, 8); if (p != null) for (int i = 0; i < 256; i++) q.Px[i % 32 + i / 32 * 32] = p.Colors[i];
            return Ui.Img(q, 256, 64);
        }

        public static ComboBox Combo(IList<KeyValuePair<string, Game>> games, Palette now, string first, Action<Palette> set)
        {
            var c = new ComboBox { MaxDropDownHeight = 420, Width = 256 }; var vals = new List<Func<Palette>>();
            c.Items.Add(first); vals.Add(() => null); int at = 0;
            foreach (var g in games.Where(g => g.Value != null)) foreach (var n in Names(g.Value)) { var gg = g.Value; string nn = n; c.Items.Add(n + "   (" + g.Key + ")"); vals.Add(() => gg.GetPalette(nn)); if (now != null && at == 0 && Text.Same(now.Name, n) && ReferenceEquals(gg.GetPalette(n), now)) at = vals.Count - 1; }
            if (now != null && at == 0) { c.Items.Add(now.Name); vals.Add(() => now); at = vals.Count - 1; }
            c.Items.Add("A file…"); vals.Add(null);
            c.SelectedIndex = at;
            c.SelectionChanged += (s, e) => Ui.Guard(() =>
            {
                if (c.SelectedIndex < 0) return; var v = vals[c.SelectedIndex];
                if (v != null) { set(v()); return; }
                string f = Ui.PickFile("Pick a palette", "Palettes (*.pal)|*.pal"); if (f == null) { c.SelectedIndex = at; return; }
                var p = Palette.FromBytes(Path.GetFileName(f), File.ReadAllBytes(f)); if (p == null) throw new InvalidOperationException("This is not a TS or RA2 palette."); set(p);
            });
            return c;
        }
    }

    /// <summary>Which palette becomes which, for everything on the bridge.</summary>
    class PaletteWindow : Grid
    {
        readonly Session s; readonly ListBox list = new ListBox(); readonly ContentControl side = new ContentControl { Focusable = false }; readonly List<KeyValuePair<string, List<KeyValuePair<PlanItem, PlanFile>>>> pairs; int sample;

        public PaletteWindow(Session session)
        {
            s = session; pairs = s.Cart.PalettePairs();
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) }); ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var p in pairs) { var n = p.Key.Split('>'); list.Items.Add(new ListBoxItem { Content = Ui.Col(Ui.Txt(n[0] == n[1] ? n[0] : n[0] + "  →  " + n[1], 13), Ui.Txt(p.Value.Count + (p.Value.Count == 1 ? " picture" : " pictures") + (s.Cart.PalettePicks.ContainsKey(p.Key) ? "  ·  changed by you" : ""), 12, Ui.Dim)).M(2, 4) }); }
            list.SelectionChanged += (o, e) => { sample = 0; Show(); };
            Children.Add(Ui.Card(Ui.Docked(Ui.Head("Palettes in use").Dock(Dock.Top), list)).At(0, 0)); Children.Add(Ui.Card(side).At(0, 2));
            if (pairs.Count > 0) list.SelectedIndex = 0; else side.Content = Ui.Hint("There are no pictures on the bridge yet.");
        }

        void Show()
        {
            if (list.SelectedIndex < 0) return;
            var pair = pairs[list.SelectedIndex]; var it = pair.Value[sample % pair.Value.Count]; string from, to; Palette a, b; s.Cart.PalettesOf(it.Key, it.Value, out from, out to, out a, out b);
            PalettePick pick; s.Cart.PalettePicks.TryGetValue(pair.Key, out pick); pick = pick ?? new PalettePick();
            Action<Palette, Palette> set = (x, y) => { if (x == null && y == null) s.Cart.PalettePicks.Remove(pair.Key); else s.Cart.PalettePicks[pair.Key] = new PalettePick { From = x, To = y }; s.Changed(); Show(); };
            string own = s.Source.Game.Title, mine = s.Target?.Game.Title; var games = new[] { new KeyValuePair<string, Game>(own, s.Source.Game), new KeyValuePair<string, Game>(mine ?? "", s.Target?.Game) };
            var top = new Grid(); top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); top.ColumnDefinitions.Add(new ColumnDefinition());
            Func<string, Palette, UIElement, UIElement> half = (t, p, c) => { var im = PalettePicker.Swatch(p); im.HorizontalAlignment = HorizontalAlignment.Left; ((FrameworkElement)c).HorizontalAlignment = HorizontalAlignment.Left; return Ui.Col(Ui.Txt(t, 13, null, true).M(0, 0, 0, 6), c, im.M(0, 8)); };
            top.Children.Add(half("The pictures were made for", a, PalettePicker.Combo(games, pick.From, from + "   (automatic)", x => set(x, pick.To))).At(0, 0)); top.Children.Add(Ui.Txt("→", 24, Ui.Accent, true).M(14, 0, 14).At(0, 1));
            top.Children.Add(half("They will be shown with", b, PalettePicker.Combo(games.Reverse().ToArray(), pick.To, to + "   (automatic)", x => set(pick.From, x))).At(0, 2));
            var before = new PreviewView(); var after = new PreviewView(); var data = it.Value.Use.File?.Read();
            var pv = data == null ? null : Previews.Of(s.Source, it.Key.Kind, it.Key.Id, it.Key.Rules, it.Key.Art, it.Value.Use, data); if (pv != null && a != null) pv.Palette = a;
            Preview res = pv; try { res = s.Cart.Result(it.Key, it.Value, pv, true) ?? pv; } catch { }
            before.Show(pv); after.Show(res);
            var look = new Grid(); look.ColumnDefinitions.Add(new ColumnDefinition()); look.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); look.ColumnDefinitions.Add(new ColumnDefinition());
            look.Children.Add(Ui.Docked(Ui.Txt("Now", 13, Ui.Dim).M(0, 0, 0, 4).Dock(Dock.Top), before).At(0, 0)); look.Children.Add(Ui.Docked(Ui.Txt("After", 13, Ui.Dim).M(0, 0, 0, 4).Dock(Dock.Top), after).At(0, 2));
            var bottom = Ui.Docked(Ui.Btn("Close", () => Window.GetWindow(this)?.Close(), "Primary").Dock(Dock.Right), Ui.Row(pair.Value.Count > 1 ? Ui.Btn("Look at another picture", () => { sample++; Show(); }, "Link") : null, pick.From != null || pick.To != null ? Ui.Btn("Back to automatic", () => set(null, null), "Link").M(10) : null));
            side.Content = Ui.Docked(top.Dock(Dock.Top), bottom.M(0, 12).Dock(Dock.Bottom), Ui.Hint("Player colours (16-31) and shadows stay what they are. " + it.Value.Use.Name + " of " + it.Key.Title + ":").M(0, 14, 0, 8).Dock(Dock.Top), look);
        }

        public static void Open(Session s) { var w = Ui.NewWindow("Palettes", 1120, 760); w.Content = new PaletteWindow(s).M(16); w.ShowDialog(); }
    }

    /// <summary>Other colours or another size for single files, without a mod around them.</summary>
    class ConvertWindow : DockPanel
    {
        readonly Session s; readonly Catalog c; readonly List<GameFile> files; readonly PreviewView before = new PreviewView(), after = new PreviewView(); readonly ContentControl opts = new ContentControl { Focusable = false };
        Palette from, to; double k = 1; bool house = true; string method;

        public ConvertWindow(Session session, Catalog cat, List<GameFile> list)
        {
            s = session; c = cat; files = list; from = Guess(files[0]); house = from?.Name == null || from.Name.StartsWith("unit");
            var look = new Grid(); look.ColumnDefinitions.Add(new ColumnDefinition()); look.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); look.ColumnDefinitions.Add(new ColumnDefinition());
            look.Children.Add(Ui.Docked(Ui.Txt("Now", 13, Ui.Dim).M(0, 0, 0, 4).Dock(Dock.Top), before).At(0, 0)); look.Children.Add(Ui.Docked(Ui.Txt("After", 13, Ui.Dim).M(0, 0, 0, 4).Dock(Dock.Top), after).At(0, 2));
            Children.Add(opts.Dock(Dock.Top)); Children.Add(Ui.Docked(Ui.Btn("Save " + (files.Count == 1 ? files[0].Name.ToLowerInvariant() : files.Count + " files") + "…", Save, "Primary").Dock(Dock.Right), Ui.Hint("Your game files stay as they are: this saves new files in a folder you pick.")).M(0, 12).Dock(Dock.Bottom)); Children.Add(look);
            Build();
        }

        Palette Guess(GameFile f) { var d = f.Read(); var h = Shp.Load(d); string e = Text.Ext(f.Name); var t = c.Game.Theaters.FirstOrDefault(x => Text.Same(x.Ext, e)); return c.Game.GetPalette(h != null && h.Height == 48 && h.Frames.Count == 1 ? "cameo.pal" : t != null ? t.IsoPalette : c.Game.Theaters[0].UnitPalette) ?? c.Game.GetPalette("anim.pal"); }

        void Build()
        {
            var games = new[] { new KeyValuePair<string, Game>(s.Source?.Game.Title ?? "", s.Source?.Game), new KeyValuePair<string, Game>(s.Target?.Game.Title ?? "", s.Target?.Game) };
            if (c == s.Target) games = games.Reverse().ToArray();
            method = k < 1 ? Options.Smaller : Options.Bigger; bool tiles = files.Any(f => Tmp.LooksLike(f.Read()));
            opts.Content = Ui.Col(Ui.Wrap(Ui.Col(Ui.Txt("Made for", 12.5, Ui.Dim).M(0, 0, 0, 3), PalettePicker.Combo(games, from, "Pick a palette", v => { from = v ?? from; Build(); })), Ui.Txt("→", 20, Ui.Accent, true).M(12, 16, 12), Ui.Col(Ui.Txt("Shown with", 12.5, Ui.Dim).M(0, 0, 0, 3), PalettePicker.Combo(games.Reverse().ToArray(), to, "The same palette", v => { to = v; Build(); })),
                Ui.Col(Ui.Txt("Size", 12.5, Ui.Dim).M(0, 0, 0, 3), SizePick.Make(k, null, v => { k = v ?? 1; Build(); })).M(24), k == 1 ? null : Ui.Col(Ui.Txt("Resizer", 12.5, Ui.Dim).M(0, 0, 0, 3), SizePick.Method(k > 1, method, v => { if (k < 1) Options.Smaller = v; else Options.Bigger = v; Options.Save(); if (s.Cart != null) { s.Cart.Smaller = Options.Smaller; s.Cart.Bigger = Options.Bigger; } Build(); })).M(12)),
                Ui.Check("Keep the player colours (16-31)", house, v => { house = v; Build(); }).M(0, 10, 0, 4), tiles && k != 1 ? Ui.Txt("⚠ Terrain tiles keep their size: the game only takes 48x24 (TS) or 60x30 (RA2).", 12.5, Ui.Warn) : null).M(0, 0, 0, 10);
            var d = files[0].Read(); before.Show(See(d)); Preview r = null; try { r = See(Make(files[0], true), true); } catch (Exception e) { Ui.Tell(e.Message); } after.Show(r);
        }

        Preview See(byte[] d, bool done = false)
        {
            var p = done ? to ?? from : from; var f = files[0];
            if (Vxl.LooksLike(d)) return new Preview { Title = f.Name, FileName = f.Name, Voxel = new List<VoxelPart> { new VoxelPart { Vxl = Vxl.Load(d), Hva = Hva.Load(c.Game.Read(Text.Stem(f.Name) + ".hva")), Name = "Model" } }, Palette = p, PaletteName = p?.Name };
            if (Tmp.LooksLike(d)) return new Preview { Title = f.Name, FileName = f.Name, Still = Tmp.Load(d).Render(p ?? Palette.Gray()), PaletteName = p?.Name };
            var s = Shp.Load(d); return s == null ? null : new Preview { Title = f.Name, FileName = f.Name, Shp = s, Palette = p ?? Palette.Gray(), PaletteName = p?.Name };
        }

        byte[] Make(GameFile f, bool look = false)
        {
            var d = f.Read(); var map = from == null || to == null || from.SameAs(to) ? null : from.MapTo(to, house);
            if (Vxl.LooksLike(d)) { if (map != null) d = Vxl.Load(d).Convert(map, 0); return k == 1 ? d : Vxl.Resize(d, k); }
            if (Tmp.LooksLike(d)) return map == null ? d : Tmp.Load(d).Recolour(map);
            var h = Shp.Load(d); if (h == null) throw new InvalidOperationException(f.Name + " is not an SHP, VXL or terrain tile.");
            var m = Resizer.Get(method); if (look && m.Tool != null) m = Resizer.BuiltIn[0];
            return k != 1 ? Resizer.Shp(h, from, to, house, k, m).ToBytes() : map == null ? d : h.Recolour(map);
        }

        void Save()
        {
            string dir = Ui.PickFolder("Save in", Options.ExtractFolder); if (dir == null) return;
            var there = files.Where(f => File.Exists(Path.Combine(dir, f.Name))).ToList();
            if (there.Count > 0 && !Ui.Ask(string.Join(", ", there.Take(8).Select(f => f.Name)) + " already " + (there.Count == 1 ? "exists" : "exist") + " in that folder.", "Replace?", "Replace")) return;
            Options.ExtractFolder = dir; Options.Save(); IsEnabled = false; System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
            Task.Run(() => { var all = files.Select(f => new { f.Name, Data = Make(f) }).ToList(); foreach (var x in all) File.WriteAllBytes(Path.Combine(dir, x.Name), x.Data); }).ContinueWith(t => { IsEnabled = true; System.Windows.Input.Mouse.OverrideCursor = null; Ui.Guard(() => { if (t.IsFaulted) throw t.Exception.GetBaseException(); Window.GetWindow(this)?.Close(); Ui.ShowInExplorer(dir); }); }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        public static void Open(Session s, Catalog c, List<GameFile> l) { var w = Ui.NewWindow("Resize and recolour", 1080, 720); w.Content = new ConvertWindow(s, c, l).M(16); w.ShowDialog(); }
        public void ForShot(double size, string pal) { k = size; if (pal != null) to = (s.Target ?? c).Game.GetPalette(pal); Build(); }
    }
}
