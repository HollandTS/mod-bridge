using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ModBridge.App
{
    /// <summary>Everything about one entry: picture, what comes with it, and all you can change.</summary>
    class DetailView : Border
    {
        readonly Session s;
        readonly Action<Item, bool> go;
        readonly Action review;
        readonly DockPanel root = new DockPanel();
        readonly ContentControl body = new ContentControl { Focusable = false };
        readonly PreviewView view = new PreviewView();
        readonly HashSet<string> open = new HashSet<string>();
        ScrollViewer scroll;
        Plan scratch;
        string shownFile, tab = "with";
        bool showSame, asIs;
        string climate;
        public Item Item { get; private set; }
        public bool CanGoBack;

        public DetailView(Session session, Action<Item, bool> navigate, Action openReview)
        {
            s = session; go = navigate; review = openReview;
            Background = Ui.B("Panel"); CornerRadius = new CornerRadius(8); Padding = new Thickness(16, 12, 16, 12);
            Child = root;
        }

        // ---------- which plan ----------

        PlanItem InCart => s.Cart?.Items.FirstOrDefault(p => p.Source == Item);
        Plan ThePlan => InCart != null ? s.Cart : scratch;
        PlanItem Cur => InCart ?? scratch?.Items.FirstOrDefault(p => p.Source == Item);

        /// <summary>Every change goes to the bridge: an entry you change is an entry you want.</summary>
        void Edit(Action<Plan, PlanItem> a)
        {
            var i = Item;
            if (InCart == null) { s.Cart.AddMain(i); s.Cart.Recompute(); }
            var p = s.Cart.Get(i.Kind, i.Id, i.Theater);
            // changing a needed part means it must come along
            if (!p.Main && !p.Include) p.UserInclude = true;
            a(s.Cart, p);
            s.Changed();
        }

        void EditOther(PlanItem other, Action<Plan, PlanItem> a)
        {
            if (InCart == null) { s.Cart.AddMain(Item); s.Cart.Recompute(); }
            var p = s.Cart.Get(other.Kind, other.Id, other.Theater);
            if (p != null) a(s.Cart, p);
            s.Changed();
        }

        // ---------- show ----------

        public void Show(Item i)
        {
            if (i != Item) { shownFile = null; open.Clear(); showSame = false; asIs = false; climate = null; scroll = null; }
            Item = i; scratch = null;
            Build(true);
        }

        public void Refresh() { if (Item != null) Build(false); }

        void Build(bool newPicture)
        {
            double at = scroll?.VerticalOffset ?? 0;
            var had = System.Windows.Input.Keyboard.FocusedElement as TextBox; string hadId = had != null && IsAncestorOf(had) ? had.Uid : "";
            root.Children.Clear();
            if (Item == null || s.Cart == null) { root.Children.Add(Center(s.Source == null ? "Open a game or mod on the left side of the bridge to begin." : "Pick an entry to see everything about it.")); return; }
            if (InCart == null) { scratch = s.Scratch(); scratch.AddMain(Item); scratch.Recompute(); }
            var p = Cur;
            root.Children.Add(Header(p).Dock(Dock.Top));

            var grid = new Grid(); grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(.8, GridUnitType.Star), MinHeight = 120 }); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.2, GridUnitType.Star) });
            var pic = Picture(p, newPicture);
            if (pic == null) { grid.RowDefinitions[0].Height = GridLength.Auto; grid.RowDefinitions[0].MinHeight = 0; } else grid.Children.Add(pic.At(0, 0));
            int with = ThePlan.Items.Count(x => x.Include && x != p && Below(p).Contains(x));
            var tabs = Ui.Row(
                T("with", "Comes with it" + (with > 0 ? " (" + with + ")" : "")), T("change", "Change it"), T("lines", "INI lines"), T("used", "Used by"));
            grid.Children.Add(tabs.M(0, 10, 0, 6).At(1, 0));
            scroll = Ui.Scroll(tab == "with" ? With(p) : tab == "change" ? new Editor(s, ThePlan, p, Edit, EditOther, x => go(x, false)).Build() : tab == "lines" ? Lines(p) : Used());
            if (Item != null && at > 0 && !newPicture) scroll.Loaded += (o, e) => ((ScrollViewer)o).ScrollToVerticalOffset(at);
            // typing goes on where it was
            if (hadId.Length > 0 && !newPicture) scroll.Loaded += (o, e) => { var t = FindId((UIElement)((ScrollViewer)o).Content, hadId) as TextBox; if (t != null) { t.Focus(); t.SelectAll(); } };
            grid.Children.Add(scroll.At(2, 0));
            root.Children.Add(grid);
        }

        static UIElement FindId(UIElement e, string id)
        {
            if (e == null || e.Uid == id) return e;
            var kids = e is Panel p ? p.Children.OfType<UIElement>() : e is Decorator d ? new[] { d.Child } : e is ContentControl c && c.Content is UIElement x ? new[] { x } : new UIElement[0];
            return kids.Select(k => k == null ? null : FindId(k, id)).FirstOrDefault(k => k != null);
        }

        public void TestEdit(string key, string value) => Edit((pl, q) => pl.SetKey(q, IniRole.Rules, key, value));

        public void TestSize(double k) => Edit((pl, q) => q.UserScale = k);
        public void TestShow(string file) { shownFile = file; Build(false); }
        public FrameworkElement TestCompare()
        {
            var p = Cur; var f = p.Files.First(x => x.Use.Name == shownFile); string x1, y1; Palette a, b; ThePlan.PalettesOf(p, f, out x1, out y1, out a, out b);
            return new CompareWindow(Shp.Load(Read(p, shownFile)), view.Frame, a, b, x1.StartsWith("unit"), p.Scale == 1 ? 1.25 : p.Scale, (i, u) => { });
        }

        public void OpenTab(string t) { tab = t; Build(false); }
        RadioButton T(string id, string text) => Ui.TabBtn(text, "detail", tab == id, () => { tab = id; scroll = null; Build(false); });
        static UIElement Center(string t) { var x = Ui.Txt(t, 14, Ui.Dim, false, true); x.HorizontalAlignment = HorizontalAlignment.Center; x.TextAlignment = TextAlignment.Center; x.MaxWidth = 360; return x; }

        UIElement Header(PlanItem p)
        {
            bool main = s.Cart.Has(Item), part = InCart != null && InCart.Include && !main;
            var act = main ? Ui.Btn("✓ On the bridge", () => s.Remove(new[] { Item }), null, "Click to take it off") : Ui.Btn(part ? "Take it by itself too" : "Take it", () => s.Add(new[] { Item }), part ? null : "Primary", part ? "It comes along already, because another entry needs it" : "Puts this entry and everything it needs on the bridge");
            var name = Ui.Txt(p.Title, 20, null, true);
            string id = p.OutId != p.Id ? p.Id + " → " + p.OutId : p.Id;
            var sub = Ui.Wrap(Ui.Txt(KindInfo.Of(Item.Kind).One + "  ·  " + id, 12.5, Ui.Dim).M(0, 0, 8), Ui.OriginBadge(Item.Origin), Status(p)?.M(8), p.Edited ? Ui.Badge("Edited", Ui.Info).M(8) : null, p.Edited ? Ui.Btn("Undo my changes", () => { ThePlan.Reset(p); s.Changed(); view.Show(null); Build(true); }, "Link").M(4) : null);
            return Ui.Docked(CanGoBack ? Ui.Btn("←", () => go(null, true), "Link", "Back to the entry before").M(0, 0, 6).Dock(Dock.Left) : null, act.M(10).Dock(Dock.Right), Ui.Col(name, sub.M(0, 3))).M(0, 0, 0, 10);
        }

        TextBlock Status(PlanItem p)
        {
            if (s.Target == null) return null;
            if (p.Clash == Clash.Same) return Ui.Txt(p.Reuse != null && p.Reuse != p.Id ? "Already in your game as " + p.Reuse : "Already in your game", 12.5, Ui.Accent);
            if (!p.TargetHas) return Ui.Txt("Not in your game yet", 12.5, Ui.Dim);
            return Ui.Txt("Your game has a different " + p.Id, 12.5, Ui.Warn).Tip(p.Changed.Count > 0 ? "Different: " + string.Join(", ", p.Changed.Take(20)) : "The files are different");
        }

        // ---------- picture ----------

        byte[] Read(PlanItem p, string name) => p.CustomFiles.Get(name) ?? s.Source.Game.Read(name) ?? s.Target?.Game.Read(name);

        FrameworkElement Picture(PlanItem p, bool fresh)
        {
            var snd = p.Files.Where(f => f.Use.Sample != null || f.Custom != null && (f.NewName.EndsWith(".aud") || f.NewName.EndsWith(".wav"))).ToList();
            if (snd.Count > 0)
            {
                var c = new StackPanel();
                foreach (var f in snd.Take(40)) { var ff = f; c.Children.Add(new SoundView(f.Use.Name, () => ff.Custom != null ? Snd.Load(ff.Custom) : ff.Use.Sample.Decode())); }
                return Ui.Scroll(c);
            }
            var files = p.Files.Where(f => (f.Use.Exists || f.Custom != null || f.State == FileState.SameInGame) && Regex.IsMatch(f.Use.Name, @"\.(shp|vxl|pcx|tem|sno|urb|des|lun|ubn|mmt|mms)$")).GroupBy(f => f.Use.Name).Select(g => g.First()).ToList();
            if (files.Count == 0) return null;
            if (view.Parent is Panel old) old.Children.Remove(view);
            var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            bool model = files.Any(f => f.Use.What == "Model" && f.Use.Name.EndsWith(".vxl"));
            Action<string> show = n =>
            {
                shownFile = n; Preview pv = null;
                var th = s.Source.Game.Theaters.FirstOrDefault(t => t.Id == climate);
                try
                {
                    pv = n == null ? p.Kind == Kind.TileSet ? Previews.Sheet(s.Source, p.Rules, p.Theater, (int)Math.Max(300, view.ActualWidth)) : Previews.Main(s.Source, p.Kind, p.Id, p.Rules, p.Art, p.Theater, x => Read(p, x), th) : Previews.Of(s.Source, p.Kind, p.Id, p.Rules, p.Art, files.First(f => f.Use.Name == n).Use, Read(p, n), th);
                    if (!asIs && n != null && pv != null) pv = ThePlan.Result(p, files.First(f => f.Use.Name == n), pv, true) ?? pv;
                }
                catch (Exception) { }
                int keep = view.Shown != null && pv != null && view.Shown.FileName == pv.FileName ? view.Frame : -1;
                view.Show(pv, keep);
            };
            if (shownFile != null && files.All(f => f.Use.Name != shownFile)) shownFile = null;
            if (files.Count > 1)
            {
                bool whole = model || p.Kind == Kind.TileSet;
                if (!whole && shownFile == null) shownFile = files[0].Use.Name;
                if (whole) chips.Children.Add(Ui.TabBtn(model ? "Whole model" : "All tiles", "file", shownFile == null, () => show(null)));
                foreach (var f in files.Take(60)) { string n = f.Use.Name; chips.Children.Add(Ui.TabBtn(f.Use.What == "Model" ? "Body" : Climate(p, f, files) ?? f.Use.What, "file", shownFile == n, () => show(n)).Tip(n)); }
            }
            foreach (RadioButton r in chips.Children) { r.Padding = new Thickness(9, 3, 9, 3); r.FontSize = 12; }
            var sc = Ui.Scroll(chips); sc.MaxHeight = 64;
            show(shownFile);
            return Ui.Docked(sc.Dock(Dock.Bottom), PictureTools(p, files).Dock(Dock.Bottom), view);
        }

        /// <summary>"Picture, snow" when there is one for each climate.</summary>
        string Climate(PlanItem p, PlanFile f, List<PlanFile> files)
        {
            if (f.Use.What.Contains("icon") || files.Count(o => o.Use.What == f.Use.What) < 2) return null;
            var t = Previews.TheaterOf(s.Source.Game, p.Kind, p.Rules, p.Art, f.Use);
            return files.Any(o => o != f && o.Use.What == f.Use.What && Previews.TheaterOf(s.Source.Game, p.Kind, p.Rules, p.Art, o.Use) == t) ? null : f.Use.What + ", " + t.Id.ToLowerInvariant();
        }

        /// <summary>Under the picture: the climate to look at it in, and how big it goes over the bridge.</summary>
        FrameworkElement PictureTools(PlanItem p, List<PlanFile> files)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            var shown = files.FirstOrDefault(f => f.Use.Name == shownFile); var th = s.Source.Game.Theaters;
            bool climates = p.Kind == Kind.Building || p.Kind == Kind.Terrain || p.Kind == Kind.Overlay || p.Kind == Kind.Smudge;
            if (climates && th.Count > 1 && (shown == null || !shown.Use.What.Contains("icon")))
            {
                var now = climate != null ? th.First(t => t.Id == climate) : shown != null ? Previews.TheaterOf(s.Source.Game, p.Kind, p.Rules, p.Art, shown.Use) : th[0];
                var c = Ui.Combo(th.Select(t => char.ToUpperInvariant(t.Id[0]) + t.Id.Substring(1).ToLowerInvariant()), th.IndexOf(now), i =>
                {
                    climate = th[i].Id;
                    // the file made for this climate, when there is one
                    if (shown != null)
                    {
                        string n = shown.Use.Name; bool letters = Text.Yes(p.Art?["NewTheater"]) || Text.Yes(p.Rules?["NewTheater"]);
                        var alike = files.Where(f => f.Use.What == shown.Use.What && f.Use.Name.Length > 2).ToList();
                        var m = alike.FirstOrDefault(f => f.Use.Name.EndsWith(th[i].Ext, StringComparison.OrdinalIgnoreCase)) ?? (letters ? alike.FirstOrDefault(f => char.ToUpperInvariant(f.Use.Name[1]) == th[i].Letter) ?? alike.FirstOrDefault(f => char.ToUpperInvariant(f.Use.Name[1]) == 'G') : null);
                        if (m != null) shownFile = m.Use.Name;
                    }
                    Build(false);
                });
                c.Width = 112; c.Tip("Look at it in another climate, with the palette the game uses there"); row.Children.Add(Ui.Row(Ui.Txt("In", 12.5, Ui.Dim).M(0, 0, 6), c).M(0, 0, 16));
            }
            if (Plan.CanScale(p.Kind) && files.Any(f => f.Use.Name.EndsWith(".vxl") || !f.Use.What.Contains("icon")))
            {
                bool part = InCart != null && !p.Main;
                row.Children.Add(Ui.Row(Ui.Txt("Size", 12.5, Ui.Dim).M(0, 0, 6), SizePick.Make(p.UserScale, p.UserScale == null ? p.Scale : part ? 1 : ThePlan.Scale, v => Edit((pl, q) => q.UserScale = v), part ? "Like what uses it" : "Like the bridge").Tip("How big it goes over the bridge. RA2 pictures are 125% of TS pictures.")));
                if (shown != null && !shown.Use.What.Contains("icon") && view.Shown?.Shp != null)
                {
                    row.Children.Add(Ui.Btn("Compare resizers…", () => { var raw = Shp.Load(Read(p, shown.Use.Name)); if (raw != null) CompareWindow.Open(s, ThePlan, p, shown, raw, view.Frame, p.Scale, () => s.Changed()); }, "Link", "See what each resizer makes of this frame").M(8));
                    if (p.Scale != 1) row.Children.Add(Ui.Check("Show the new size", !asIs, v => { asIs = !v; Build(false); }).M(8));
                }
            }
            return row;
        }

        // ---------- what comes with it ----------

        HashSet<PlanItem> Below(PlanItem p)
        {
            var r = new HashSet<PlanItem>(); var q = new Queue<PlanItem>(); q.Enqueue(p);
            while (q.Count > 0) foreach (var u in q.Dequeue().Uses) if (u.Item != null && u.Item != p && (u.Item.Include || !u.Ref.Soft) && r.Add(u.Item)) q.Enqueue(u.Item);
            return r;
        }

        UIElement With(PlanItem p)
        {
            var c = new StackPanel();
            var clash = ClashBox(p); if (clash != null) c.Children.Add(clash);
            foreach (var n in ThePlan.Notes.Where(n => n.Item == p && n.Weight != PlanNote.Level.Info)) c.Children.Add(Ui.Txt("⚠ " + n.Text, 12.5, Ui.Warn, false, true).M(0, 0, 0, 6));
            if (p.Files.Count > 0) { c.Children.Add(Ui.Txt("Its own files", 13, null, true).M(0, 2, 0, 4)); FileRows(c, p, 0); }
            var done = new HashSet<PlanItem> { p }; int same = 0;
            var tree = new StackPanel();
            Tree(tree, p, 0, done, ref same);
            if (tree.Children.Count > 0) { c.Children.Add(Ui.Txt("What it uses", 13, null, true).M(0, 12, 0, 4)); c.Children.Add(tree); }
            else if (p.Files.Count == 0) c.Children.Add(Ui.Hint("It needs nothing else."));
            if (same > 0) c.Children.Add(Ui.Btn(showSame ? "Hide what " + Have + " already has" : "Show " + same + (same == 1 ? " thing " : " things ") + Have + " already has", () => { showSame = !showSame; Build(false); }, "Link").M(0, 8));
            var soft = p.Uses.Where(u => u.Item != null && u.Ref.Soft && !done.Contains(u.Item) && u.Item.Source != null).GroupBy(u => u.Item).ToList();
            if (soft.Count > 0)
            {
                c.Children.Add(Ui.Txt("Also mentioned", 13, null, true).M(0, 14, 0, 2));
                c.Children.Add(Ui.Hint("Like the building you need first, or the house that owns it. These stay out unless you tick them.").M(0, 0, 0, 4));
                foreach (var g in soft) c.Children.Add(Row(g.Key, string.Join(", ", g.Select(u => u.Ref.What).Distinct()), 0));
            }
            return c.M(0, 0, 10);
        }

        string Have => s.Target != null ? "your game" : "the original game";

        void Tree(Panel c, PlanItem p, int depth, HashSet<PlanItem> done, ref int same)
        {
            foreach (var g in p.Uses.Where(u => u.Item != null && (!u.Ref.Soft || u.Item.Include)).GroupBy(u => u.Item))
            {
                var x = g.Key;
                if (!done.Add(x)) continue;
                bool dull = !x.Include && x.Clash == Clash.Same;
                if (dull) same++;
                if (dull && !showSame) continue;
                c.Children.Add(Row(x, string.Join(", ", g.Select(u => u.Ref.What).Distinct().Take(3)), depth));
                bool isOpen = open.Contains(x.Key);
                if (isOpen) FileRows(c, x, depth + 1);
                Tree(c, x, depth + 1, done, ref same);
            }
        }

        UIElement Row(PlanItem x, string what, int depth)
        {
            var ch = Ui.Check(null, x.Include, on => EditOther(x, (pl, q) => { q.UserInclude = on; if (on && q.TargetHas && q.UserClash == Clash.KeepGame) q.UserClash = null; if (on && q.Clash == Clash.KeepGame) q.UserClash = Clash.AsCopy; }), "Tick to take it along");
            string st = x.Include ? x.NewId != null ? "as " + x.NewId : x.Clash == Clash.Replace ? "replaces yours" : "" : x.Clash == Clash.Same ? "in " + Have + (x.Reuse != null && x.Reuse != x.Id ? " as " + x.Reuse : "") : x.TargetHas ? "uses the one in " + Have : "left out";
            var status = Ui.Txt(st, 12, x.Include ? Ui.Dim : x.Clash == Clash.Same ? Ui.Dim : x.TargetHas ? Ui.Warn : Ui.Bad);
            var name = x.Source != null ? (UIElement)Ui.Btn(x.Title, () => go(x.Source, false), "Link", "Open " + x.Id) : Ui.Txt(x.Title, 13, Ui.Accent).M(4);
            int nf = x.Files.Count(f => f.Include);
            var more = x.Files.Count > 0 ? Ui.Btn((nf > 0 ? nf + (nf == 1 ? " file " : " files ") : "files ") + (open.Contains(x.Key) ? "▴" : "▾"), () => { if (!open.Remove(x.Key)) open.Add(x.Key); Build(false); }, "Link") : null;
            if (more != null) { more.Foreground = Ui.Dim; more.FontSize = 12; }
            var play = x.Kind == Kind.Sound && x.Source != null ? Ui.Btn("▶", () => Ui.PlayItem(s.Source, x.Source), "Link", "Play") : null;
            var clash = x.TargetHas && x.Clash != Clash.Same && x.Kind != Kind.TileSet ? ClashCombo(x) : null;
            var line = Ui.Docked(ch.M(depth * 22, 0, 6).Dock(Dock.Left), Thumbs.Box(s.Source, x.Source, x.Kind, 40, 30).M(0, 0, 4).Dock(Dock.Left), clash?.Dock(Dock.Right), more?.Dock(Dock.Right), play?.Dock(Dock.Left),
                Ui.Docked(Ui.Row(name, Ui.Txt((Text.Same(x.Title, x.Id) || x.Kind == Kind.TileSet ? "" : x.Id + "  ·  ") + what, 12, Ui.Dim).M(4, 0, 8)).Dock(Dock.Left), status));
            line.MinHeight = 34; line.Opacity = x.Include ? 1 : .8;
            return line;
        }

        static readonly Clash[] Choices = { Clash.KeepGame, Clash.AsCopy, Clash.Merge, Clash.Replace };

        ComboBox ClashCombo(PlanItem x)
        {
            var c = Ui.Combo(new[] { "Use " + (s.Target != null ? "mine" : "the original"), "Take as a copy", "Mix into mine", "Replace mine" }, Array.IndexOf(Choices, x.Include ? x.Clash : Clash.KeepGame), i => EditOther(x, (pl, q) => { q.UserClash = Choices[i]; q.UserInclude = i == 0 ? (bool?)false : true; }));
            c.Width = 138; c.FontSize = 12;
            c.Tip("Both games have " + x.Id + ", but not the same one.\nUse mine: nothing is copied.\nTake as a copy: comes along under a new name.\nMix into mine: adds these lines to yours, and they win.\nReplace mine: yours goes (and comes back when you uninstall)." + (x.Changed.Count > 0 ? "\n\nDifferent: " + string.Join(", ", x.Changed.Take(15)) : ""));
            return c;
        }

        UIElement ClashBox(PlanItem p)
        {
            if (s.Target == null || p.Kind == Kind.TileSet) return null;
            if (p.Clash == Clash.Same) return Ui.Docked(Ui.Btn("Take a copy anyway", () => Edit((pl, q) => { q.UserClash = Clash.AsCopy; q.UserInclude = true; q.Edited = true; }), "Link").Dock(Dock.Right), Ui.Hint("Your game already has exactly this, so there is nothing to install.")).M(0, 0, 0, 8);
            if (!p.TargetHas) return null;
            return Ui.Docked(ClashCombo(p).Dock(Dock.Right), Ui.Hint("Your game has another " + p.Id + ". What should happen?")).M(0, 0, 0, 10);
        }

        void FileRows(Panel c, PlanItem p, int depth)
        {
            foreach (var f in p.Files.Take(200))
            {
                var ff = f;
                bool miss = f.State == FileState.Missing;
                var ch = Ui.Check(null, f.Include, on => EditOther(p, (pl, q) => { foreach (var m in q.Files.Where(m => m.Use.Name == ff.Use.Name)) m.UserInclude = on; }), "Tick to take this file along");
                ch.IsEnabled = !miss && p.Include;
                string st = miss ? "missing in the source" : f.Custom != null ? "your file" + (f.CustomFrom != null ? ": " + f.CustomFrom : "") : f.State == FileState.SameInGame ? "in " + Have + " already" : f.State == FileState.DifferentInGame ? f.Include ? "replaces the file in " + Have : "different in " + Have : "";
                var line = Ui.Docked(ch.M(depth * 22, 0, 8).Dock(Dock.Left), Ui.Btn("Replace…", () => ReplaceFile(p, ff), "Link", "Use another file instead").Dock(Dock.Right),
                    Ui.Row(Ui.Txt(f.NewName != f.Use.Name ? f.Use.Name + " → " + f.NewName : f.Use.Name, 12.5), Ui.Txt(f.Use.What, 12, Ui.Dim).M(10), Ui.Txt(st, 12, miss ? Ui.Bad : f.Custom != null ? Ui.Info : f.State == FileState.DifferentInGame ? Ui.Warn : Ui.Dim).M(10)));
                c.Children.Add(line);
            }
            if (p.Files.Count > 200) c.Children.Add(Ui.Hint("… and " + (p.Files.Count - 200) + " more"));
        }

        void ReplaceFile(PlanItem p, PlanFile f)
        {
            string ext = Text.Ext(f.Use.Name);
            var r = FilePicker.Pick(s, f.Use.What.Contains("icon") ? "icon" : ext, "Replace " + f.Use.Name);
            if (r == null) return;
            var data = f.Use.What.Contains("icon") && ext == ".shp" ? r.AsIcon(s) : r.Data;
            if (ext == ".shp" && Shp.Load(data) == null) throw new InvalidOperationException("This is not an SHP picture.");
            if (ext == ".vxl" && Vxl.Load(data) == null) throw new InvalidOperationException("This is not a VXL model.");
            if (ext == ".aud" && data.Length > 3 && data[0] == 'R') data = Snd.Load(data).ToAud();
            EditOther(p, (pl, q) => pl.ReplaceFile(q, f.Use.Name, data, r.From));
        }

        // ---------- INI lines ----------

        UIElement Lines(PlanItem p)
        {
            var c = new StackPanel();
            Action<IniRole, string, IniSection> add = (role, title, sec) =>
            {
                c.Children.Add(Ui.Txt(title, 13, null, true).M(0, 4, 0, 4));
                var t = Ui.Box(string.Join("\r\n", sec?.ToLines() ?? new List<string>()), v => Edit((pl, q) =>
                {
                    var n = IniSection.FromLines(sec?.Name ?? (role == IniRole.Art ? q.ArtName ?? q.Id : q.Id), v.Replace("\r", "").Split('\n'));
                    if (role == IniRole.Art) q.Art = n; else q.Rules = n;
                    q.Edited = true;
                }));
                t.AcceptsReturn = true; t.FontFamily = Ui.Mono; t.FontSize = 13; t.VerticalContentAlignment = VerticalAlignment.Top; t.TextWrapping = TextWrapping.NoWrap; t.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto; t.MinHeight = 60;
                c.Children.Add(t.M(0, 0, 0, 8));
            };
            var home = KindInfo.Of(p.Kind).Home;
            if (home != IniRole.Art) add(IniRole.Rules, "[" + p.OutId + "] in " + (home == IniRole.Theater ? "the " + p.Theater.ToLowerInvariant() + " INI" : home.ToString().ToLowerInvariant() + ".ini"), p.Rules);
            if (p.ArtName != null) add(IniRole.Art, "[" + p.OutArt + "] in art.ini", p.Art);
            c.Children.Add(Ui.Hint("Type or paste what you like. Changes count when you click somewhere else. New names of copied parts are filled in when you install."));
            return c.M(0, 0, 10);
        }

        UIElement Used()
        {
            var c = new StackPanel();
            var u = s.Source.UsedBy(Item).GroupBy(x => x.Key).ToList();
            if (u.Count == 0) c.Children.Add(Ui.Hint("Nothing else in the source uses it."));
            foreach (var g in u.Take(300)) c.Children.Add(Ui.Row(Thumbs.Box(s.Source, g.Key, g.Key.Kind, 40, 30).M(0, 0, 4), Ui.Btn(g.Key.Label, () => go(g.Key, false), "Link"), Ui.Txt(KindInfo.Of(g.Key.Kind).One + "  ·  " + string.Join(", ", g.Select(x => x.Value.Key).Distinct()), 12, Ui.Dim).M(6)));
            return c;
        }
    }
}
