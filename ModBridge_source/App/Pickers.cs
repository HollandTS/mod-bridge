using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ModBridge.App
{
    class EntryChoice { public Item Item; public bool FromTarget; public byte[] File; public string FileName; }

    /// <summary>Pick another weapon, sound, animation... from the source, from your game, or (sounds) from a file.</summary>
    class EntryPicker : DockPanel
    {
        public EntryChoice Result; public Action Done;
        readonly Session s; readonly Kind[] kinds; readonly ItemList list = new ItemList(); readonly TextBox search = new TextBox { Tag = "Search…" };
        readonly PreviewView view = new PreviewView(true); readonly ContentControl side = new ContentControl { Focusable = false };
        bool target; readonly Button use;

        public static EntryChoice Pick(Session s, Kind[] kinds, string title)
        {
            var w = Ui.NewWindow(title, 900, 640); var p = new EntryPicker(s, kinds);
            p.Done = () => { w.DialogResult = true; }; w.Content = p.M(16);
            w.PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) w.Close(); };
            bool ok = w.ShowDialog() == true; Ui.Stop();
            return ok ? p.Result : null;
        }

        public EntryPicker(Session session, Kind[] kinds)
        {
            s = session; this.kinds = kinds;
            bool sound = kinds.Contains(Kind.Sound);
            var tabs = Ui.Row(Ui.TabBtn("From " + s.Source.Game.Title, "pickfrom", true, () => { target = false; Fill(); }));
            if (s.Target != null) tabs.Children.Add(Ui.TabBtn("From your game", "pickfrom", false, () => { target = true; Fill(); }));
            if (sound) tabs.Children.Add(Ui.Btn("From a WAV or AUD file…", FromFile, "Link").M(8));
            use = Ui.Btn("Use this one", Take, "Primary"); use.IsEnabled = false;
            var bottom = Ui.Docked(Ui.Btn("None", () => { Result = new EntryChoice(); Done(); }, null, "Leave this line empty").Dock(Dock.Left), use.Dock(Dock.Right), new Border());
            Children.Add(tabs.M(0, 0, 0, 10).Dock(Dock.Top)); Children.Add(bottom.M(0, 12).Dock(Dock.Bottom)); Children.Add(search.M(0, 0, 0, 8).Dock(Dock.Top));
            side.Width = 380; Children.Add(side.M(12).Dock(Dock.Right)); Children.Add(Ui.Card(list, 6));
            search.TextChanged += (o, e) => Fill();
            list.SelectionChanged += (o, e) => Ui.Guard(ShowSide);
            list.MouseDoubleClick += (o, e) => Take();
            Fill();
            Loaded += (o, e) => search.Focus();
        }

        Catalog C => target ? s.Target : s.Source;
        void Fill()
        {
            string q = search.Text.Trim();
            list.Set(C, C.Items.Where(i => kinds.Contains(i.Kind) && (q.Length == 0 || i.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (i.Title ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).OrderBy(i => i.Origin == Origin.Unique ? 0 : i.Origin == Origin.Changed ? 1 : 2).ToList());
        }

        void ShowSide()
        {
            var i = list.SelectedItem as Item; use.IsEnabled = i != null;
            if (i == null) { side.Content = null; return; }
            var c = new DockPanel(); c.Children.Add(Ui.Txt(i.Label, 16, null, true).M(0, 0, 0, 8).Dock(Dock.Top));
            var files = C.FilesOf(i).Where(f => f.Sample != null).ToList();
            var text = new TextBox { IsReadOnly = true, FontFamily = Ui.Mono, Text = string.Join("\r\n", ((KindInfo.Of(i.Kind).Home == IniRole.Art ? C.ArtOf(i) : C.Section(i))?.ToLines() ?? new List<string>()).Take(200)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
            if (files.Count > 0)
            {
                var l = new StackPanel(); foreach (var f in files.Take(12)) { var ff = f; l.Children.Add(new SoundView(f.Name, () => ff.Sample.Decode())); }
                c.Children.Add(l.M(0, 0, 0, 8).Dock(Dock.Top)); c.Children.Add(text); side.Content = c;
                Ui.Play(files[0].Sample.Decode());
                return;
            }
            Preview p = null; try { p = Previews.Main(C, i.Kind, i.Id, C.Section(i), C.ArtOf(i), i.Theater); } catch { }
            if (view.Parent is Panel old) old.Children.Remove(view);
            if (p != null) { view.Height = 280; view.Show(p); c.Children.Add(view.M(0, 0, 0, 8).Dock(Dock.Top)); }
            c.Children.Add(text); side.Content = c;
        }

        void Take() { var i = list.SelectedItem as Item; if (i == null) return; Result = new EntryChoice { Item = i, FromTarget = target }; Done(); }
        void FromFile()
        {
            string f = Ui.PickFile("Pick a sound", "Sounds (*.wav;*.aud)|*.wav;*.aud"); if (f == null) return;
            var d = File.ReadAllBytes(f); if (Snd.Load(d) == null) throw new InvalidDataException("This is not a WAV or AUD file I can read.");
            Result = new EntryChoice { File = d, FileName = f }; Done();
        }
        public void ForShot(int n) { list.SelectedIndex = n; }
    }

    class FileChoice
    {
        public string Name, From; public byte[] Data; public bool FromTarget, FromSource;

        /// <summary>As a sidebar icon in the colours and size of the target.</summary>
        public byte[] AsIcon(Session s)
        {
            bool ts = (s.Target?.Game.Kind ?? s.Cart.TargetKind) == GameKind.TiberianSun;
            var to = s.Target?.Game.GetPalette("cameo.pal") ?? s.Source.Game.GetPalette("cameo.pal");
            string ext = Text.Ext(Name); Pic pic;
            if (ext == ".shp")
            {
                var h = Shp.Load(Data); if (h == null) throw new InvalidDataException("This is not an SHP picture.");
                var from = s.Source.Game.GetPalette("cameo.pal");
                if (!FromSource || from == null || to == null || from.SameAs(to) && h.Width == (ts ? 64 : 60)) return Data;
                pic = h.Render(0, from);
            }
            else pic = ext == ".pcx" ? Pcx.Load(Data) : Ui.ReadPicture(Data);
            if (pic == null) throw new InvalidDataException("I can't read this picture.");
            if (to == null) throw new InvalidOperationException("I need the cameo.pal of a game to make an icon. Open your game on the right first.");
            return Shp.FromPic(pic, to, ts ? 64 : 60, 48);
        }
    }

    /// <summary>Pick a file: an icon, picture, model or sound, from either game or from disk.</summary>
    class FilePicker : DockPanel
    {
        class Entry { public string Name, What; public Catalog C; public Func<byte[]> Read; }
        public FileChoice Result; public Action Done;
        readonly Session s; readonly string type; bool target;
        readonly WrapPanel icons = new WrapPanel(); readonly ListBox names = new ListBox { FontFamily = Ui.Mono }; readonly TextBox search = new TextBox { Tag = "Search…" };
        readonly PreviewView view = new PreviewView(true); readonly ContentControl side = new ContentControl { Focusable = false }; readonly Button use; Entry cur; readonly TextBlock count = Ui.Txt("", 12, Ui.Dim);
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Catalog, List<Entry>> iconCache = new System.Runtime.CompilerServices.ConditionalWeakTable<Catalog, List<Entry>>();

        public static FileChoice Pick(Session s, string type, string title)
        {
            var w = Ui.NewWindow(title, 940, 660); var p = new FilePicker(s, type);
            p.Done = () => w.DialogResult = true; w.Content = p.M(16);
            w.PreviewKeyDown += (o, e) => { if (e.Key == Key.Escape) w.Close(); };
            bool ok = w.ShowDialog() == true; Ui.Stop();
            return ok ? p.Result : null;
        }

        public FilePicker(Session session, string type)
        {
            s = session; this.type = type; bool icon = type == "icon";
            var tabs = Ui.Row(Ui.TabBtn("From " + s.Source.Game.Title, "filefrom", true, () => { target = false; Fill(); }));
            if (s.Target != null) tabs.Children.Add(Ui.TabBtn("From your game", "filefrom", false, () => { target = true; Fill(); }));
            tabs.Children.Add(Ui.Btn("From a file on your PC…", FromDisk, "Link").M(8));
            use = Ui.Btn("Use this one", Take, "Primary"); use.IsEnabled = false;
            Children.Add(tabs.M(0, 0, 0, 10).Dock(Dock.Top)); Children.Add(Ui.Docked(use.Dock(Dock.Right), count).M(0, 12).Dock(Dock.Bottom)); Children.Add(search.M(0, 0, 0, 8).Dock(Dock.Top));
            if (!icon) { side.Width = 440; Children.Add(side.M(12).Dock(Dock.Right)); }
            Children.Add(Ui.Card(icon ? (UIElement)Ui.Scroll(icons) : names, 8));
            search.TextChanged += (o, e) => Fill();
            names.SelectionChanged += (o, e) => { cur = (names.SelectedItem as ListBoxItem)?.Tag as Entry; if (cur != null) Ui.Guard(() => ShowFile(cur)); };
            Fill();
        }

        List<Entry> All(Catalog c)
        {
            if (type != "icon")
                return c.Game.AllFiles.Where(f => f.Name != null && Text.Same(Text.Ext(f.Name), type)).Select(f => new Entry { Name = f.Name.ToLowerInvariant(), What = f.Where, C = c, Read = f.Read })
                    .Concat(c.Items.Where(i => Thumbs.HasPicture(i.Kind) && i.Kind != Kind.TileSet && c.Items.Count < 30000).SelectMany(i => c.FilesOf(i)).Where(f => f.File != null && Text.Same(Text.Ext(f.Name), type)).Select(f => new Entry { Name = f.Name, What = f.File.Where, C = c, Read = f.File.Read }))
                    .GroupBy(e => e.Name).Select(g => g.First()).OrderBy(e => e.Name).ToList();
            return iconCache.GetValue(c, x => x.Items.Where(i => KindInfo.IsTechno(i.Kind) || i.Kind == Kind.SuperWeapon).SelectMany(i => x.FilesOf(i).Where(f => f.File != null && f.What.Contains("icon")).Select(f => new Entry { Name = f.Name, What = i.Label, C = x, Read = f.File.Read })).GroupBy(e => e.Name).Select(g => g.First()).ToList());
        }

        void Fill()
        {
            cur = null; use.IsEnabled = false;
            string q = search.Text.Trim();
            var l = All(target ? s.Target : s.Source).Where(e => q.Length == 0 || e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || e.What.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            count.Text = l.Count + (type == "icon" ? " icons" : " files") + (l.Count > 1200 ? ", showing the first 1200; search to find more" : "");
            if (type != "icon") { names.Items.Clear(); foreach (var e in l.Take(1200)) names.Items.Add(new ListBoxItem { Content = e.Name, Tag = e, ToolTip = e.What }); return; }
            icons.Children.Clear();
            foreach (var e in l.Take(1200))
            {
                var img = new Image { Width = 64, Height = 48 }; var ee = e;
                var b = new RadioButton { GroupName = "icon", Style = (Style)Application.Current.FindResource("Tab"), Padding = new Thickness(5), ToolTip = e.What + "  ·  " + e.Name, Content = Ui.Col(img, new TextBlock { Text = e.What, FontSize = 11, Width = 72, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }) };
                b.Click += (o, a) => { cur = ee; use.IsEnabled = true; };
                b.MouseDoubleClick += (o, a) => Ui.Guard(() => { cur = ee; Take(); });
                icons.Children.Add(b);
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => { try { var d = ee.Read(); img.Source = Ui.Bmp(ee.Name.EndsWith(".pcx") ? Pcx.Load(d) : Shp.Load(d)?.Render(0, ee.C.Game.GetPalette("cameo.pal") ?? Palette.Gray())); } catch { } }));
            }
        }

        void ShowFile(Entry e)
        {
            use.IsEnabled = true;
            if (type == ".aud" || type == ".wav") { side.Content = new SoundView(e.Name, () => Snd.Load(e.Read())); return; }
            view.Show(Previews.Of(e.C, Kind.Vehicle, null, null, null, new FileUse { Name = e.Name, What = type == ".vxl" ? "Model" : "Picture" }, e.Read()));
            side.Content = view;
        }

        void Take() { if (cur == null) return; Result = new FileChoice { Name = cur.Name, From = cur.C.Game.Title, Data = cur.Read(), FromTarget = target, FromSource = !target }; Done(); }

        void FromDisk()
        {
            string f = Ui.PickFile("Pick a file", type == "icon" ? "Pictures (*.png;*.shp;*.pcx;*.bmp;*.jpg;*.gif)|*.png;*.shp;*.pcx;*.bmp;*.jpg;*.gif" : type == ".aud" || type == ".wav" ? "Sounds (*.wav;*.aud)|*.wav;*.aud" : "Files (*" + type + ")|*" + type + "|All files|*.*");
            if (f == null) return;
            Result = new FileChoice { Name = Path.GetFileName(f), From = Path.GetFileName(f), Data = File.ReadAllBytes(f) }; Done();
        }
    }
}
