using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ModBridge.App
{
    static class Program
    {
        [STAThread]
        static int Main(string[] a)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/ModBridge;component/theme.xaml", UriKind.Relative)));
            app.DispatcherUnhandledException += (s, e) => { e.Handled = true; Ui.Tell(e.Exception.Message, "Something went wrong"); };
            if (a.Length > 1 && a[0] == "--shot") return Shots.Run(app, a);
            Options.Load(); Resizer.Extra = ExtraResizer.Methods;
            var w = new MainWindow(); app.MainWindow = w;
            w.Loaded += (s, e) =>
            {
                Action src = () => { if (a.Length > 0 && (File.Exists(a[0]) || Directory.Exists(a[0]))) w.OpenSource(a[0]); };
                if (Options.OpenTargetAtStart && Directory.Exists(Options.LastTarget)) w.Work("Opening your game…", () => Session.OpenTarget(Options.LastTarget), c => { w.S.SetTarget(c, c.Game.Folder); src(); });
                else src();
            };
            return app.Run(w);
        }
    }

    /// <summary>Makes pictures of the screens without showing them, to check how they look: --shot out source target [steps...]</summary>
    static class Shots
    {
        static MainWindow w; static string dir;

        public static int Run(Application app, string[] a)
        {
            if (Environment.GetEnvironmentVariable("MODBRIDGE_SETTINGS") != null) Options.Load();
            Resizer.Extra = ExtraResizer.Methods; Options.Frozen = true; dir = a[1]; Directory.CreateDirectory(dir);
            Ui.TellHook = (t, title) => Console.WriteLine("MESSAGE " + title + ": " + t);
            w = new MainWindow { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, Width = 1420, Height = 900 };
            app.MainWindow = w; w.Show(); System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            try
            {
                if (a[3] != "-") w.S.SetTarget(Session.OpenTarget(a[3]), a[3]);
                ModPackage pk = null;
                if (a[2] != "-") { var c = Session.OpenSource(a[2], w.S.Target?.Game, out pk); w.S.SetSource(c, pk, a[2]); }
                Take("start");
                foreach (var step in a.Skip(4))
                {
                    var p = step.Split(new[] { '=' }, 2); string v = p.Length > 1 ? p[1] : "";
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    switch (p[0])
                    {
                        case "select": { var x = v.Split(':'); var i = w.S.Source.Items.First(q => q.Kind.ToString() == x[0] && Text.Same(q.Id, x[1])); w.Go(0); w.Browse.Select(i); break; }
                        case "add": w.S.Add(new[] { w.Browse.Detail.Item }); break;
                        case "tab": w.Browse.Detail.OpenTab(v); break;
                        case "set": { var x = v.Split(':'); w.Browse.Detail.TestEdit(x[0], x[1]); break; }
                        case "original": { foreach (GameKind k in Enum.GetValues(typeof(GameKind))) Console.WriteLine("   " + k + " " + Session.OriginalFolder(k)); break; }
                        case "scale": w.S.Cart.Scale = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); w.S.Changed(); break;
                        case "size": w.Browse.Detail.TestSize(double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)); break;
                        case "show": w.Browse.Detail.TestShow(v); break;
                        case "scroll": Idle(); Bottom((DependencyObject)w.Content); break;
                        case "compare": Dialog("compare", w.Browse.Detail.TestCompare(), null); continue;
                        case "palettes": Dialog("palettes", new PaletteWindow(w.S), null); continue;
                        case "convert": { var x = v.Split(':'); w.Go(3); w.Tools.ForShot(x[0]); Dialog("convert", new ConvertWindow(w.S, w.S.Source, new List<GameFile> { w.Tools.Picked }), q => ((ConvertWindow)q).ForShot(double.Parse(x[1], System.Globalization.CultureInfo.InvariantCulture), x.Length > 2 ? x[2] : null)); continue; }
                        case "download": { var t = ExtraResizer.All.First(q => q.Id == v.Split('|')[0]); var x = v.Split('|'); if (x.Length > 3) { t.Url = x[1]; t.Size = long.Parse(x[2]); t.Sha256 = x[3]; } try { t.Download(m => { }); Console.WriteLine("   downloaded, installed=" + t.Installed); } catch (Exception e) { Console.WriteLine("   refused: " + e.Message + " installed=" + t.Installed); } w.Go(4); break; }
                        case "page": w.Go(int.Parse(v)); break;
                        case "files": w.Tools.ForShot(v); break;
                        case "undo": { var ins = new Installer(w.S.Target.Game); foreach (var m in ins.List().Where(m => m.FromOldTool)) foreach (var l in ins.Uninstall(m)) Console.WriteLine("   " + l); w.Go(2); break; }
                        case "install": new Installer(w.S.Target.Game).Install(w.S.Cart.Build(), null); w.S.Clear(); w.S.SetTarget(Session.OpenTarget(a[3]), a[3]); w.Go(2); break;
                        case "pick": Dialog("pick", new EntryPicker(w.S, new[] { (Kind)Enum.Parse(typeof(Kind), v) }), x => ((EntryPicker)x).ForShot(1)); continue;
                        case "icons": Dialog("icons", new FilePicker(w.S, "icon"), null); continue;
                        case "flh": { var i = w.Browse.Detail.Item; Dialog("flh", new FlhWindow(Previews.Main(w.S.Source, i.Kind, i.Id, w.S.Source.Section(i), w.S.Source.ArtOf(i), null), w.S.Source.Game.IsTs, "PrimaryFireFLH", "120,20,90", null), null); continue; }
                    }
                    Console.WriteLine(step + " " + watch.ElapsedMilliseconds + " ms");
                    Take(p[0] + "_" + string.Concat(v.Where(char.IsLetterOrDigit)));
                }
            }
            catch (Exception e) { Console.WriteLine("ERROR " + e); return 1; }
            return 0;
        }

        static void Bottom(DependencyObject o)
        {
            if (o is System.Windows.Controls.ScrollViewer sv && sv.ScrollableHeight > 0) sv.ScrollToVerticalOffset(sv.ScrollableHeight / 2);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Bottom(VisualTreeHelper.GetChild(o, i));
        }

        static void Idle() { for (int i = 0; i < 3; i++) Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); }

        static int n;
        static void Take(string name) { Idle(); Save((FrameworkElement)w.Content, w.Background, name); }
        static void Save(FrameworkElement e, Brush back, string name)
        {
            var b = new RenderTargetBitmap((int)e.ActualWidth + (int)(e.Margin.Left * 2), (int)e.ActualHeight + (int)(e.Margin.Top * 2), 96, 96, PixelFormats.Pbgra32);
            var d = new DrawingVisual(); using (var c = d.RenderOpen()) c.DrawRectangle(back, null, new Rect(0, 0, b.PixelWidth, b.PixelHeight));
            b.Render(d); b.Render(e);
            Ui.SavePng(b, Path.Combine(dir, (n++).ToString("00") + "_" + name + ".png"));
        }

        static void Dialog(string name, FrameworkElement c, Action<FrameworkElement> then)
        {
            var d = new Window { Width = 1130, Height = 760, Left = -20000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Background = Ui.B("Bg"), Foreground = Ui.Fg, FontFamily = new FontFamily("Segoe UI"), FontSize = 13, UseLayoutRounding = true, Content = c.M(16) };
            d.Show(); Idle(); then?.Invoke(c); Idle(); if (name == "compare") for (int i = 0; i < 25; i++) { System.Threading.Thread.Sleep(100); Idle(); } Save(c, d.Background, name); d.Close();
        }
    }
}
