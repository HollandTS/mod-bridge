using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ModBridge.App
{
    class MainWindow : Window
    {
        public readonly Session S = new Session();
        public readonly BrowsePage Browse; public readonly ReviewPage Review; public readonly ModsPage Mods; public readonly ToolsPage Tools; public readonly SettingsPage Settings;
        readonly ContentControl page = new ContentControl { Focusable = false }, from = new ContentControl { Focusable = false }, to = new ContentControl { Focusable = false };
        readonly StackPanel nav = Ui.Row();
        readonly Grid busy = new Grid { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0xB4, 0x0C, 0x0F, 0x12)) };
        readonly TextBlock busyText = Ui.Txt("", 15, null, true), toast = Ui.Txt("", 13); readonly Border toastBox;
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        int at;
        public bool IsBusy => busy.Visibility == Visibility.Visible;

        public MainWindow()
        {
            Title = "Mod Bridge"; Width = 1420; Height = 900; MinWidth = 1080; MinHeight = 640; Background = Ui.B("Bg"); Foreground = Ui.Fg; FontFamily = new FontFamily("Segoe UI"); FontSize = 13; UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; AllowDrop = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display); Ui.DarkTitle(this);
            try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }
            Browse = new BrowsePage(S, () => Go(1)); Review = new ReviewPage(S, this); Mods = new ModsPage(S, this); Tools = new ToolsPage(S, this); Settings = new SettingsPage(S, this);

            var bridge = new Grid(); bridge.ColumnDefinitions.Add(new ColumnDefinition()); bridge.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); bridge.ColumnDefinitions.Add(new ColumnDefinition());
            bridge.Children.Add(from.At(0, 0)); bridge.Children.Add(Ui.Txt("→", 26, Ui.Accent, true).M(14, 0, 14).At(0, 1)); bridge.Children.Add(to.At(0, 2));
            toastBox = new Border { Background = Ui.B("AccentDark"), BorderBrush = Ui.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 10, 16, 10), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24), Child = toast, Visibility = Visibility.Collapsed, MaxWidth = 900 };
            toastTimer.Tick += (s, e) => { toastTimer.Stop(); toastBox.Visibility = Visibility.Collapsed; };
            var bar = new ProgressBar { IsIndeterminate = true, Width = 260 }; var bc = Ui.Col(busyText, bar.M(0, 14)); bc.HorizontalAlignment = HorizontalAlignment.Center; bc.VerticalAlignment = VerticalAlignment.Center; busyText.HorizontalAlignment = HorizontalAlignment.Center; busy.Children.Add(bc);
            var g = new Grid(); g.Children.Add(Ui.Docked(bridge.M(0, 0, 0, 10).Dock(Dock.Top), nav.M(0, 0, 0, 10).Dock(Dock.Top), page).M(16, 14, 16, 14)); g.Children.Add(toastBox); g.Children.Add(busy);
            Content = g;

            S.SourceChanged += Heads; S.TargetChanged += Heads;
            S.CartChanged += () => { Nav(); if (at == 1) Review.Build(); };
            DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Drop += (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && f.Length > 0) Dropped(f[0], e.GetPosition(this).X > ActualWidth / 2 && e.GetPosition(this).Y < 90); };
            PreviewKeyDown += (s, e) => { if (IsBusy) e.Handled = true; };
            Heads(); Go(0);
        }

        void Dropped(string path, bool onTarget) { if (onTarget) OpenTarget(path); else OpenSource(path); }

        // ---------- the bridge at the top ----------

        void Heads()
        {
            from.Content = Side("From", S.Source?.Game, S.SourcePath, "Open a game, a mod folder, a zip or a file to take things out of", false);
            to.Content = Side("To", S.Target?.Game, S.TargetPath, "Open your own game or mod to install things in", true);
        }

        FrameworkElement Side(string label, Game g, string path, string hint, bool target)
        {
            var open = Ui.Btn(g == null ? (target ? "Open your game…" : "Open…") : "Change…", () => { }, g == null ? "Primary" : null);
            var m = new ContextMenu();
            Action<string, Action> add = (t, a) => { var i = new MenuItem { Header = t }; i.Click += (s, e) => Ui.Guard(a); m.Items.Add(i); };
            open.Click += (s, e) =>
            {
                m.Items.Clear();
                add(target ? "Pick your game folder…" : "Pick a game or mod folder…", () => { if (target) PickTarget(); else { var d = Ui.PickFolder("Pick a game or mod folder", S.SourcePath != null && Directory.Exists(S.SourcePath) ? S.SourcePath : null); if (d != null) OpenSource(d); } });
                if (!target) add("Pick a zip, mix or single file…", () => { var f = Ui.PickFile("Pick a mod or file", "Mods and files|*.zip;*.mix;*.shp;*.vxl;*.aud;*.wav;*.ini;*.txt;*.tem;*.sno;*.urb|All files|*.*"); if (f != null) OpenSource(f); });
                if (!target) foreach (GameKind k in new[] { GameKind.TiberianSun, GameKind.RedAlert2, GameKind.YurisRevenge }) { var kk = k; if (Session.OriginalFolder(k) != null) add("The original " + Game.NameOf(k), () => OpenSource(Session.OriginalPrefix + kk)); }
                if (!target && S.Target != null) add("My own game", () => OpenSource(S.Target.Game.Folder));
                if (target && S.Target != null) add("None, I only want to take things out", () => S.SetTarget(null, null));
                foreach (var r in Options.Recent.Where(r => Directory.Exists(r) || !target && File.Exists(r)).Take(9)) add(r, () => { if (target) OpenTarget(r); else OpenSource(r); });
                m.PlacementTarget = open; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.IsOpen = true;
            };
            var info = g == null ? Ui.Col(Ui.Txt(target ? "Your game" : "Nothing open", 15, null, true), Ui.Hint(hint))
                : Ui.Col(Ui.Row(Ui.Txt(g.Title, 15, null, true), Ui.Badge(Game.ShortName(g.Kind) + (g.Engine != null ? " + " + g.Engine : ""), Ui.Info, g.KindName).M(10)), Ui.Txt(path != null && path.StartsWith(Session.OriginalPrefix) ? Session.OriginalFolder(g.Kind) ?? "" : path, 12, Ui.Dim).Tip(path));
            return Ui.Card(Ui.Docked(Ui.Txt(label, 12.5, Ui.Dim).W(38).Dock(Dock.Left), open.M(10).Dock(Dock.Right), info), 11);
        }

        public void PickTarget() { var d = Ui.PickFolder("Pick your game folder", S.TargetPath); if (d != null) OpenTarget(d); }

        public void OpenSource(string path)
        {
            if (S.Cart != null && S.Cart.Mains.Any(m => m.Edited) && !Ui.Ask("What you changed on the bridge is not installed or saved yet. Opening something else empties the bridge.", "Open something else?", "Open it")) return;
            ModPackage pk = null; var tg = S.Target?.Game;
            Work("Opening " + (path.StartsWith(Session.OriginalPrefix) ? "the original game" : Path.GetFileName(path.TrimEnd('\\'))) + "…", () => Session.OpenSource(path, tg, out pk), c =>
            {
                S.SetSource(c, pk, path); Go(0);
                if (pk != null && pk.Messages.Count > 0) Ui.Tell(string.Join("\n", pk.Messages.Take(25)), "About this mod");
                else if (c.Items.Count == 0) Ui.Tell("I found files here, but no units or INI lines. See All files.", "Only files");
            });
        }

        public void OpenTarget(string path) => Work("Opening your game…", () => Session.OpenTarget(path), c => { S.SetTarget(c, c.Game.Folder); if (at != 0) Go(at); });

        // ---------- pages ----------

        void Nav()
        {
            nav.Children.Clear();
            int n = S.Cart?.Items.Count(p => p.Include) ?? 0;
            var names = new[] { "Pick", n > 0 ? "Review and go (" + n + ")" : "Review and go", "My mods", "All files", "Settings" };
            for (int i = 0; i < names.Length; i++) { int k = i; var b = Ui.TabBtn(names[i], "nav", at == i, () => Go(k)); b.FontSize = 14; b.FontWeight = FontWeights.SemiBold; b.Padding = new Thickness(16, 8, 16, 8); nav.Children.Add(b.M(0, 0, 4)); }
        }

        public void Go(int i)
        {
            at = i; Nav();
            if (i == 1) Review.Build(); if (i == 2) Mods.Build(); if (i == 3) Tools.Build(); if (i == 4) Settings.Build();
            page.Content = new UIElement[] { Browse, Review, Mods, Tools, Settings }[i];
        }

        // ---------- work ----------

        public void Work<T>(string text, Func<T> job, Action<T> done)
        {
            if (IsBusy) return;
            busyText.Text = text; busy.Visibility = Visibility.Visible;
            Task.Run(job).ContinueWith(t =>
            {
                busy.Visibility = Visibility.Collapsed;
                Ui.Guard(() => { if (t.IsFaulted) throw t.Exception.InnerException; done(t.Result); });
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>Can be called from the work itself.</summary>
        public void WorkText(string t) => Dispatcher.BeginInvoke(new Action(() => busyText.Text = t));

        public void Toast(string text) { toast.Text = text; toastBox.Visibility = Visibility.Visible; toastTimer.Stop(); toastTimer.Start(); }
    }
}
