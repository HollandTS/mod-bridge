using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ModBridge.App
{
    /// <summary>Small helpers to build the screens in code.</summary>
    static class Ui
    {
        public static Brush B(string key) => (Brush)Application.Current.FindResource(key);
        public static Brush Fg => B("Fg"); public static Brush Dim => B("Dim"); public static Brush Accent => B("Accent"); public static Brush Info => B("Info"); public static Brush Warn => B("Warn"); public static Brush Bad => B("Bad");
        public static readonly FontFamily Mono = new FontFamily("Consolas");

        public static TextBlock Txt(string t, double size = 13, Brush color = null, bool bold = false, bool wrap = false)
        {
            var b = new TextBlock { Text = t, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            if (color != null) b.Foreground = color;
            if (bold) b.FontWeight = FontWeights.SemiBold;
            if (wrap) b.TextWrapping = TextWrapping.Wrap; else b.TextTrimming = TextTrimming.CharacterEllipsis;
            return b;
        }
        public static TextBlock Head(string t) => Txt(t, 17, null, true).M(0, 0, 0, 8);
        public static TextBlock Hint(string t) => Txt(t, 12.5, Dim, false, true);

        public static T M<T>(this T e, double l, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
        public static T Id<T>(this T e, string id) where T : UIElement { e.Uid = id; return e; }
        public static T W<T>(this T e, double w) where T : FrameworkElement { e.Width = w; return e; }
        public static T Tip<T>(this T e, string tip) where T : FrameworkElement { e.ToolTip = tip; ToolTipService.SetShowOnDisabled(e, true); return e; }
        public static T Dock<T>(this T e, Dock d) where T : UIElement { DockPanel.SetDock(e, d); return e; }
        public static T At<T>(this T e, int row, int col, int colSpan = 1) where T : UIElement { Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetColumnSpan(e, colSpan); return e; }

        public static Button Btn(string t, Action click, string style = null, string tip = null)
        {
            var b = new Button { Content = t, VerticalAlignment = VerticalAlignment.Center };
            if (style != null) b.Style = (Style)Application.Current.FindResource(style);
            b.Click += (s, e) => Guard(click);
            if (tip != null) b.Tip(tip);
            return b;
        }

        public static RadioButton TabBtn(object content, string group, bool on, Action click)
        {
            var r = new RadioButton { Content = content, GroupName = group, IsChecked = on, Style = (Style)Application.Current.FindResource("Tab") };
            // arrow keys and screen readers check it without a click
            bool ran = false; r.Checked += (s, e) => { ran = true; Guard(click); }; r.Click += (s, e) => { if (!ran) Guard(click); ran = false; };
            return r;
        }

        public static CheckBox Check(string t, bool on, Action<bool> set, string tip = null)
        {
            var c = new CheckBox { Content = t == null ? null : Txt(t, 13, null, false, true), IsChecked = on };
            c.Click += (s, e) => Guard(() => set(c.IsChecked == true));
            if (tip != null) c.Tip(tip);
            return c;
        }

        public static StackPanel Row(params UIElement[] c) { var p = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in c) if (x != null) p.Children.Add(x); return p; }
        public static StackPanel Col(params UIElement[] c) { var p = new StackPanel(); foreach (var x in c) if (x != null) p.Children.Add(x); return p; }
        public static WrapPanel Wrap(params UIElement[] c) { var p = new WrapPanel(); foreach (var x in c) if (x != null) p.Children.Add(x); return p; }
        public static DockPanel Docked(params UIElement[] c) { var p = new DockPanel(); foreach (var x in c) if (x != null) p.Children.Add(x); return p; }
        public static Border Card(UIElement c, double pad = 14) => new Border { Background = B("Panel"), CornerRadius = new CornerRadius(8), Padding = new Thickness(pad), Child = c };
        public static ScrollViewer Scroll(UIElement c) => new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = c, Focusable = false };

        public static Border Badge(string t, Brush color, string tip = null)
        {
            var b = new Border { BorderBrush = color, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 0, 7, 1), VerticalAlignment = VerticalAlignment.Center, Child = Txt(t, 11, color) };
            if (tip != null) b.Tip(tip);
            return b;
        }

        public static Border OriginBadge(Origin o) => o == Origin.Unique ? Badge("New", Accent, "Not in the original game: this comes from the mod.")
            : o == Origin.Changed ? Badge("Changed", Warn, "In the original game too, but this mod changed it.") : Badge("Original", Dim, "The same as in the original game.");

        public static ComboBox Combo(IEnumerable<string> items, int selected, Action<int> changed)
        {
            var c = new ComboBox();
            foreach (var i in items) c.Items.Add(i);
            c.SelectedIndex = selected;
            c.SelectionChanged += (s, e) => { if (c.SelectedIndex >= 0) Guard(() => changed(c.SelectedIndex)); };
            return c;
        }

        /// <summary>A text box that tells when the user is done with it.</summary>
        public static TextBox Box(string value, Action<string> done, string hint = null)
        {
            var t = new TextBox { Text = value ?? "", Tag = hint };
            string was = t.Text;
            Action end = () => { if (t.Text == was) return; was = t.Text; Guard(() => done(t.Text)); };
            t.LostKeyboardFocus += (s, e) => end();
            t.KeyDown += (s, e) => { if (e.Key == Key.Enter && !t.AcceptsReturn) { end(); e.Handled = true; } };
            return t;
        }

        // ---------- pictures ----------

        public static BitmapSource Bmp(Pic p)
        {
            if (p == null) return null;
            var b = BitmapSource.Create(p.W, p.H, 96, 96, PixelFormats.Bgra32, null, p.Px, p.W * 4);
            b.Freeze();
            return b;
        }

        public static Image Img(Pic p, double w = double.NaN, double h = double.NaN)
        {
            var i = new Image { Source = Bmp(p), Width = w, Height = h, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.NearestNeighbor);
            return i;
        }

        /// <summary>Reads a PNG, BMP, JPG or GIF.</summary>
        public static Pic ReadPicture(byte[] data)
        {
            using (var ms = new MemoryStream(data))
            {
                var f = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                var c = new FormatConvertedBitmap(f, PixelFormats.Bgra32, null, 0);
                var p = new Pic(c.PixelWidth, c.PixelHeight);
                c.CopyPixels(p.Px, p.W * 4, 0);
                return p;
            }
        }

        public static void SavePng(BitmapSource b, string path)
        {
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
            using (var s = File.Create(path)) e.Save(s);
        }

        // ---------- messages ----------

        /// <summary>Runs something the user asked for; a problem becomes a message, never a crash.</summary>
        public static void Guard(Action a)
        {
            try { a(); }
            catch (Exception ex) { Tell(ex is IOException || ex is UnauthorizedAccessException ? "Windows did not allow that. Is the game or another program using the file?\n\n" + ex.Message : ex.Message, "That did not work"); }
        }

        public static Action<string, string> TellHook;

        public static void Tell(string text, string title = "Mod Bridge")
        {
            if (TellHook != null) { TellHook(text, title); return; }
            Dialog(title, text, "OK", null);
        }
        public static bool Ask(string text, string title, string yes) => Dialog(title, text, yes, "Cancel");

        static bool Dialog(string title, string text, string yes, string no)
        {
            var w = NewWindow(title, 480, double.NaN);
            w.SizeToContent = SizeToContent.Height; w.ResizeMode = ResizeMode.NoResize;
            bool ok = false;
            var y = Btn(yes, () => { ok = true; w.Close(); }, "Primary"); y.IsDefault = true;
            var row = Row(no == null ? null : Btn(no, () => w.Close()).M(0, 0, 8), y); row.HorizontalAlignment = HorizontalAlignment.Right;
            w.Content = Col(Txt(title, 17, null, true, true), Scroll(Txt(text, 13, null, false, true)).M(0, 10, 0, 18), row).M(20, 18, 20, 18);
            ((ScrollViewer)((StackPanel)w.Content).Children[1]).MaxHeight = 420;
            w.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) w.Close(); };
            w.ShowDialog();
            return ok;
        }

        public static Window NewWindow(string title, double width, double height)
        {
            var w = new Window { Title = title, Width = width, Background = B("Bg"), Foreground = Fg, FontFamily = new FontFamily("Segoe UI"), FontSize = 13, UseLayoutRounding = true, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            if (!double.IsNaN(height)) w.Height = height;
            var o = Application.Current.Windows.OfType<Window>().Where(x => x != w && x.IsVisible).ToList();
            w.Owner = o.FirstOrDefault(x => x.IsActive) ?? o.LastOrDefault();
            if (w.Owner == null) w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
            DarkTitle(w);
            return w;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        public static void DarkTitle(Window w) => w.SourceInitialized += (s, e) => { try { int on = 1; DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 20, ref on, 4); } catch { } };

        // ---------- files and folders ----------

        public static string PickFolder(string title, string start = null)
        {
            var d = (IFileDialog)new FileOpenDialog();
            uint o; d.GetOptions(out o); d.SetOptions(o | 0x20 | 0x40); // folders, real ones
            d.SetTitle(title);
            if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) { IShellItem it; var g = typeof(IShellItem).GUID; if (SHCreateItemFromParsingName(start, IntPtr.Zero, ref g, out it) == 0) d.SetFolder(it); }
            var own = Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive);
            if (d.Show(own == null ? IntPtr.Zero : new WindowInteropHelper(own).Handle) != 0) return null;
            IShellItem r; d.GetResult(out r); string p; r.GetDisplayName(0x80058000, out p);
            return p;
        }

        public static string PickFile(string title, string filter)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
            return d.ShowDialog() == true ? d.FileName : null;
        }

        public static string SaveFile(string title, string name, string filter)
        {
            var d = new Microsoft.Win32.SaveFileDialog { Title = title, FileName = name, Filter = filter };
            return d.ShowDialog() == true ? d.FileName : null;
        }

        public static void ShowInExplorer(string path) => System.Diagnostics.Process.Start("explorer.exe", File.Exists(path) ? "/select,\"" + path + "\"" : "\"" + path + "\"");

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string p, IntPtr c, ref Guid g, out IShellItem i);
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialog { }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { void BindToHandler(IntPtr a, ref Guid b, ref Guid c, out IntPtr d); void GetParent(out IShellItem p); void GetDisplayName(uint n, [MarshalAs(UnmanagedType.LPWStr)] out string s); void GetAttributes(uint m, out uint a); void Compare(IShellItem i, uint h, out int o); }
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr h); void SetFileTypes(uint c, IntPtr f); void SetFileTypeIndex(uint i); void GetFileTypeIndex(out uint i); void Advise(IntPtr e, out uint c); void Unadvise(uint c);
            void SetOptions(uint o); void GetOptions(out uint o); void SetDefaultFolder(IShellItem i); void SetFolder(IShellItem i); void GetFolder(out IShellItem i); void GetCurrentSelection(out IShellItem i);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string n); void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string n); void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string t);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string t); void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string t); void GetResult(out IShellItem i);
        }

        // ---------- sound ----------

        static System.Media.SoundPlayer player;
        public static void Play(Snd s)
        {
            if (s == null) { Tell("I can't play this sound file."); return; }
            Stop();
            player = new System.Media.SoundPlayer(new MemoryStream(s.ToWav()));
            player.Play();
        }
        public static void Stop() { player?.Stop(); }

        /// <summary>Plays one of the sounds of an entry, another one each time.</summary>
        static int turn;
        public static void PlayItem(Catalog c, Item i)
        {
            var f = c.FilesOf(i).Where(x => x.Sample != null).ToList();
            if (f.Count == 0) Tell("There is no sound file for " + i.Id + ".");
            else Play(f[turn++ % f.Count].Sample.Decode());
        }
    }
}
