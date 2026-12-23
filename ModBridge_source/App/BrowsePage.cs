using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ModBridge.App
{
    /// <summary>Pick what goes over the bridge: kinds on the left, entries in the middle, everything about one entry on the right.</summary>
    class BrowsePage : Grid
    {
        readonly Session s;
        readonly StackPanel kinds = new StackPanel(), filters = Ui.Row();
        readonly TextBox search = new TextBox { Tag = "Search by name, ID or icon…" };
        readonly ItemList list = new ItemList();
        readonly TextBlock count = Ui.Txt("", 12, Ui.Dim);
        readonly DetailView detail; readonly StackPanel links;
        readonly List<Item> back = new List<Item>();
        readonly DispatcherTimer wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        Kind? kind; Origin? origin = Origin.Unique; bool onlyPicked, quiet;

        public BrowsePage(Session session, Action review)
        {
            s = session;
            detail = new DetailView(s, Go, review);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(205) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390), MinWidth = 270 });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 380 });
            Children.Add(Ui.Scroll(kinds.M(0, 0, 8)).At(0, 0));

            var selectAll = Ui.Btn("Take all shown", () => { var l = Shown(); if (l.Count > 300 && !Ui.Ask("This takes " + l.Count + " entries and everything they need.", "Take all of them?", "Take all")) return; s.Add(l); }, "Link", "Put every entry in this list on the bridge");
            var none = Ui.Btn("Take none", () => s.Remove(Shown()), "Link", "Take the entries in this list off the bridge");
            var mid = Ui.Docked(search.M(0, 0, 0, 8).Dock(Dock.Top), filters.M(0, 0, 0, 6).Dock(Dock.Top), Ui.Docked((links = Ui.Row(selectAll, none)).Dock(Dock.Right), count).M(4, 6, 0, 0).Dock(Dock.Bottom), list);
            Children.Add(Ui.Card(mid, 10).At(0, 1));
            Children.Add(new GridSplitter { Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, Focusable = false }.At(0, 2));
            Children.Add(detail.At(0, 3));

            list.IsTicked = i => s.Cart != null && s.Cart.Has(i);
            list.Ticked = (i, on) => { if (on) s.Add(new[] { i }); else s.Remove(new[] { i }); };
            list.SelectionChanged += (o, e) => { if (!quiet && list.SelectedItem is Item i) Ui.Guard(() => detail.Show(i)); };
            list.KeyDown += (o, e) => { if (e.Key == Key.Space && list.SelectedItem is Item i) { list.Ticked(i, !list.IsTicked(i)); e.Handled = true; } };
            search.TextChanged += (o, e) => { wait.Stop(); wait.Start(); };
            wait.Tick += (o, e) => { wait.Stop(); Fill(); };
            s.SourceChanged += Reset; s.TargetChanged += () => { if (detail.Item != null) detail.Show(detail.Item); };
            s.CartChanged += () => { list.Refresh(); Kinds(); if (onlyPicked) Fill(); detail.Refresh(); };
            Reset();
        }

        void Reset()
        {
            back.Clear(); detail.Show(null);
            kind = null; onlyPicked = false; search.Text = "";
            if (s.Source != null)
            {
                bool any = s.Source.Items.Any(i => i.Origin == Origin.Unique);
                origin = any && !Options.ShowVanilla ? Origin.Unique : (Origin?)null;
                kind = KindInfo.All.Select(k => k.Kind).FirstOrDefault(k => s.Source.Items.Any(i => i.Kind == k && (origin == null || i.Origin == origin)));
            }
            Filters(); Kinds(); Fill();
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }

        void Filters()
        {
            filters.Children.Clear();
            Action<string, Origin?, string> add = (t, o, tip) => filters.Children.Add(Ui.TabBtn(t, "origin", origin == o, () => { origin = o; Kinds(); Fill(); }).Tip(tip));
            add("New", Origin.Unique, "Only what the original game does not have");
            add("Changed", Origin.Changed, "In the original game too, but different here");
            add("Original", Origin.Vanilla, "The same as in the original game");
            add("All", null, "Everything");
        }

        bool Fits(Item i) => origin == null || i.Origin == origin;

        void Kinds()
        {
            kinds.Children.Clear();
            if (s.Source == null) return;
            var by = s.Source.Items.GroupBy(i => i.Kind).ToDictionary(g => g.Key, g => g.ToList());
            Action<string, int, bool, Action> add = (t, n, on, go) =>
            {
                var c = Ui.Docked(Ui.Txt(n.ToString(), 12, Ui.Dim).M(8).Dock(Dock.Right), Ui.Txt(t));
                var b = Ui.TabBtn(c, "kind", on, go); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Opacity = n == 0 ? .45 : 1; b.M(0, 0, 0, 1);
                kinds.Children.Add(b);
            };
            int picked = s.Cart?.Items.Count(p => p.Include && p.Source != null) ?? 0;
            add("On the bridge", picked, onlyPicked, () => { onlyPicked = true; Fill(); });
            add("Everything", s.Source.Items.Count(Fits), !onlyPicked && kind == null, () => { onlyPicked = false; kind = null; Fill(); });
            string group = null;
            foreach (var k in KindInfo.All)
            {
                List<Item> l; if (!by.TryGetValue(k.Kind, out l)) continue;
                string g = k.Kind <= Kind.SuperWeapon ? "Units" : k.Kind <= Kind.ParticleSystem ? "Weapons and effects" : k.Kind <= Kind.TileSet ? "Map" : k.Kind <= Kind.Music ? "Sound" : "Behind the scenes";
                if (g != group) { kinds.Children.Add(Ui.Txt(g, 11.5, Ui.Dim, true).M(13, 12, 0, 3)); group = g; }
                add(k.Many, l.Count(Fits), !onlyPicked && kind == k.Kind, () => { onlyPicked = false; kind = k.Kind; Fill(); });
            }
        }

        List<Item> Shown() => (list.ItemsSource as List<Item>) ?? new List<Item>();

        void Fill()
        {
            if (s.Source == null) { list.Set(null, new List<Item>()); count.Text = ""; links.Visibility = filters.Visibility = Visibility.Hidden; return; }
            links.Visibility = filters.Visibility = Visibility.Visible;
            IEnumerable<Item> l = onlyPicked ? s.Cart.Items.Where(p => p.Include && p.Source != null).OrderBy(p => p.Main ? 0 : 1).Select(p => p.Source) : s.Source.Items.Where(i => (kind == null || i.Kind == kind) && Fits(i));
            foreach (var w in search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string q = w;
                l = l.Where(i => i.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (i.Title ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                    || KindInfo.IsTechno(i.Kind) && ((s.Source.ArtOf(i)?["Cameo"] ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (s.Source.ArtNameOf(i) ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            var r = l.ToList();
            quiet = true; list.Set(s.Source, r); quiet = false;
            count.Text = r.Count == 0 ? "Nothing here. Try All, or another kind." : r.Count + (r.Count == 1 ? " entry" : " entries");
        }

        /// <summary>Jumps to an entry, like the weapon of a unit. The list on the left does not change under your hands.</summary>
        void Go(Item i, bool isBack)
        {
            if (!isBack && detail.Item != null) back.Add(detail.Item);
            if (isBack) { if (back.Count == 0) return; i = back.Last(); back.RemoveAt(back.Count - 1); }
            quiet = true; list.SelectedItem = Shown().Contains(i) ? i : null; if (list.SelectedItem != null) list.Reveal(i); quiet = false;
            detail.CanGoBack = back.Count > 0;
            detail.Show(i);
        }

        public void Select(Item i) { kind = i.Kind; origin = null; onlyPicked = false; Filters(); Kinds(); Fill(); list.SelectedItem = i; list.Reveal(i); }
        public DetailView Detail => detail;
        /// <summary>After "Also view all vanilla assets" changed.</summary>
        public void Reopen() => Reset();
    }
}
