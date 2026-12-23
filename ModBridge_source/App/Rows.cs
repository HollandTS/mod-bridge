using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace ModBridge.App
{
    /// <summary>Makes the small pictures one by one when the program has nothing better to do.</summary>
    static class Thumbs
    {
        static readonly ConditionalWeakTable<Catalog, Dictionary<string, ImageSource>> cache = new ConditionalWeakTable<Catalog, Dictionary<string, ImageSource>>();
        static readonly LinkedList<Tuple<Catalog, Item, Image>> todo = new LinkedList<Tuple<Catalog, Item, Image>>();
        static bool busy;

        public static bool HasPicture(Kind k) => k != Kind.Sound && k != Kind.Eva && k != Kind.Music && k != Kind.Weapon && k != Kind.Warhead && k != Kind.House && k != Kind.Side && k != Kind.Sequence && k != Kind.ParticleSystem && k != Kind.Extension && k != Kind.Other;

        public static void Load(Catalog c, Item i, Image into)
        {
            into.Source = null;
            if (!Options.Thumbnails || c == null || i == null || !HasPicture(i.Kind)) return;
            ImageSource s;
            into.Tag = i;
            if (cache.GetOrCreateValue(c).TryGetValue(i.Key, out s)) { into.Source = s; return; }
            todo.AddFirst(Tuple.Create(c, i, into));
            if (todo.Count > 60) todo.RemoveLast();
            Kick();
        }

        static void Kick()
        {
            if (busy || todo.Count == 0) return;
            busy = true;
            Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Next));
        }

        static void Next()
        {
            busy = false;
            if (todo.Count == 0) return;
            var t = todo.First.Value; todo.RemoveFirst();
            if (t.Item3.Tag == t.Item2)
            {
                var d = cache.GetOrCreateValue(t.Item1); ImageSource s;
                if (!d.TryGetValue(t.Item2.Key, out s)) d[t.Item2.Key] = s = Ui.Bmp(Previews.Thumb(t.Item1, t.Item2, 60, 48));
                t.Item3.Source = s;
            }
            Kick();
        }

        public static string Glyph(Kind k) => k == Kind.Sound || k == Kind.Eva || k == Kind.Music ? "♪" : k == Kind.Weapon ? "⌖" : k == Kind.Warhead ? "✹" : k == Kind.House || k == Kind.Side ? "⚑" : k == Kind.Sequence ? "⋯" : k == Kind.ParticleSystem ? "∴" : k == Kind.Other || k == Kind.Extension ? "≡" : "";

        /// <summary>The picture of an entry, or a sign for entries without one.</summary>
        public static FrameworkElement Box(Catalog c, Item i, Kind k, double w = 60, double h = 48)
        {
            var img = new Image { Width = w, Height = h, Stretch = Stretch.Uniform };
            var g = new Grid { Width = w, Height = h };
            string s = Glyph(k);
            if (s.Length > 0) { var t = Ui.Txt(s, h * .5, Ui.Dim); t.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(t); }
            g.Children.Add(img);
            Load(c, i, img);
            return g;
        }
    }

    /// <summary>One line in a list of entries.</summary>
    class ItemRow : Grid
    {
        public static readonly DependencyProperty OwnerProperty = DependencyProperty.Register("Owner", typeof(ItemList), typeof(ItemRow));
        readonly CheckBox check = new CheckBox { Focusable = false, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0) };
        readonly ContentControl pic = new ContentControl { Focusable = false }, badge = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock title = Ui.Txt("", 13.5, null, true), sub = Ui.Txt("", 12, Ui.Dim);
        ItemList owner;

        public ItemRow()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition()); ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Children.Add(check.At(0, 0)); Children.Add(pic.At(0, 1)); Children.Add(Ui.Col(title, sub).M(10, 0, 6).At(0, 2)); Children.Add(badge.At(0, 3));
            ((FrameworkElement)Children[2]).VerticalAlignment = VerticalAlignment.Center;
            check.Click += (s, e) => { var i = DataContext as Item; if (i != null) Ui.Guard(() => owner.Ticked?.Invoke(i, check.IsChecked == true)); };
            DataContextChanged += (s, e) => Fill();
            Loaded += (s, e) => { DependencyObject p = this; while (p != null && !(p is ItemList)) p = VisualTreeHelper.GetParent(p); if (owner != p) { owner = (ItemList)p; Fill(); } if (owner != null) owner.Refreshed += Mark; Mark(); };
            Unloaded += (s, e) => { if (owner != null) owner.Refreshed -= Mark; };
        }

        void Fill()
        {
            var i = DataContext as Item;
            if (i == null || owner == null) return;
            title.Text = i.Label; sub.Text = (Text.Same(i.Label, i.Id) ? "" : i.Id + "  ·  ") + (i.Kind == Kind.TileSet ? KindInfo.Of(i.Kind).One + ", " + i.Theater.ToLowerInvariant() : KindInfo.Of(i.Kind).One);
            pic.Content = Thumbs.Box(owner.Catalog, i, i.Kind);
            badge.Content = Ui.OriginBadge(i.Origin);
            if (i.Origin == Origin.Changed && i.ChangedKeys.Count > 0) ((FrameworkElement)badge.Content).ToolTip = "Changed by this mod: " + string.Join(", ", i.ChangedKeys.Take(12)) + (i.ChangedKeys.Count > 12 ? " …" : "");
            Mark();
        }

        void Mark()
        {
            var i = DataContext as Item;
            if (i == null || owner == null) return;
            check.Visibility = owner.IsTicked == null ? Visibility.Collapsed : Visibility.Visible;
            check.Margin = new Thickness(0, 0, owner.IsTicked == null ? 0 : 10, 0);
            if (owner.IsTicked != null) check.IsChecked = owner.IsTicked(i);
        }
    }

    /// <summary>A fast list of entries with pictures. The list has its own scroll bar.</summary>
    class ItemList : ListBox
    {
        public Catalog Catalog;
        public Func<Item, bool> IsTicked;
        public Action<Item, bool> Ticked;
        public event Action Refreshed;

        public ItemList()
        {
            Style = (Style)Application.Current.FindResource(typeof(ListBox));
            ItemContainerStyle = (Style)Application.Current.FindResource(typeof(ListBoxItem));
            ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(ItemRow)) };
            ScrollViewer.SetVerticalScrollBarVisibility(this, ScrollBarVisibility.Visible);
        }

        /// <summary>Other content, same place: the selected entry stays selected, and nothing else gets picked by itself.</summary>
        public void Set(Catalog c, List<Item> items)
        {
            Catalog = c;
            var was = SelectedItem;
            ItemsSource = items;
            if (was != null && items.Contains(was)) { SelectedItem = was; Reveal(was); }
        }

        public void Reveal(object i)
        {
            if (i == null) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { UpdateLayout(); ScrollIntoView(i); }));
        }

        public void Refresh() => Refreshed?.Invoke();
    }
}
