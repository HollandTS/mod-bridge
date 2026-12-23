using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ModBridge.App
{
    /// <summary>The mods in your game: switch off, switch on, take out.</summary>
    class ModsPage : DockPanel
    {
        readonly Session s; readonly MainWindow main;
        public ModsPage(Session session, MainWindow w) { s = session; main = w; }

        public void Build()
        {
            Children.Clear();
            if (s.Target == null) { var x = Ui.Col(Ui.Txt("Open your game first", 18, null, true), Ui.Hint("Then you see the mods that Mod Bridge put in it.").M(0, 6, 0, 14), Ui.Btn("Open your game…", () => main.PickTarget(), "Primary")); x.HorizontalAlignment = HorizontalAlignment.Center; x.VerticalAlignment = VerticalAlignment.Center; Children.Add(x); return; }
            var ins = new Installer(s.Target.Game); var mods = ins.List();
            var c = new StackPanel { MaxWidth = 980 };
            c.Children.Add(Ui.Head("Mods in " + s.Target.Game.Title));
            if (mods.Count == 0) c.Children.Add(Ui.Hint("None yet. Mods you install with Mod Bridge show up here, so you can switch them off or take them out again."));
            foreach (var m in mods)
            {
                var on = m.FromOldTool ? null : Ui.Check(m.Enabled ? "On" : "Off", m.Enabled, v => main.Work((v ? "Switching on " : "Switching off ") + m.Title + "…", () => { if (v) { ins.Enable(m); return new List<string>(); } return ins.Disable(m); }, log => Done(m.Title + (v ? " is on." : " is off."), log)), "Off takes it out of the game files, but keeps it here");
                var names = m.Main.Select(x => x.Split('|')).Where(x => x.Length > 1).Select(x => x.Last()).ToList();
                var card = Ui.Card(Ui.Docked(on?.M(0, 0, 18).W(64).Dock(Dock.Left),
                    Ui.Row(m.FromOldTool ? null : Ui.Btn("Save as zip…", () => { string z = Ui.SaveFile("Save the mod", Text.SafeFileName(m.Title) + ".zip", "Zip (*.zip)|*.zip"); if (z != null) { Bundle.LoadFolder(Path.Combine(m.Folder, "mod")).SaveZip(z); main.Toast("Saved: " + z); } }, "Link"),
                        Ui.Btn("Open folder", () => Ui.ShowInExplorer(m.Folder), "Link"),
                        Ui.Btn(m.FromOldTool ? "Undo" : "Uninstall", () =>
                        {
                            string q = m.FromOldTool ? "This puts back the files as they were before TS Mod Installer installed it. Changes made to those files after that are lost." : "Takes it out of your game and out of this list. Other changes in your INI files stay as they are. To get it back you need the original mod; save it as a zip first if you are not sure.";
                            if (Ui.Ask(q, (m.FromOldTool ? "Undo " : "Uninstall ") + m.Title + "?", m.FromOldTool ? "Undo" : "Uninstall")) main.Work("Taking out " + m.Title + "…", () => ins.Uninstall(m), log => Done(m.Title + " is gone.", log));
                        })).Dock(Dock.Right),
                    Ui.Col(Ui.Row(Ui.Txt(m.Title, 15, null, true), m.FromOldTool ? Ui.Badge("TS Mod Installer", Ui.Dim).M(10) : null), Ui.Txt((m.Author?.Length > 0 ? "by " + m.Author + "  ·  " : "") + m.When.ToString("d MMM yyyy HH:mm") + (m.From?.Length > 0 ? "  ·  from " + m.From : "") + (m.MixName != null ? "  ·  " + m.MixName : ""), 12, Ui.Dim), names.Count == 0 ? null : Ui.Txt(string.Join(", ", names.Take(12)) + (names.Count > 12 ? " and " + (names.Count - 12) + " more" : ""), 12.5, null, false, true).M(0, 3))));
                card.Opacity = m.Enabled || m.FromOldTool ? 1 : .7;
                c.Children.Add(card.M(0, 0, 0, 8));
            }
            Children.Add(Ui.Scroll(c));
        }

        void Done(string text, List<string> log)
        {
            main.Work("Reading your game…", () => Session.OpenTarget(s.Target.Game.Folder), c => { s.SetTarget(c, s.TargetPath); Build(); main.Toast(text); var note = log.Where(l => l.Contains("stays") || l.Contains("left it") || l.Contains("Moved")).ToList(); if (note.Count > 0) Ui.Tell(string.Join("\n", note), "Good to know"); });
        }
    }

    /// <summary>Loose files: look inside any game and take out single files. And the FireFLH finder.</summary>
    class ToolsPage : Grid
    {
        readonly Session s; readonly MainWindow main; readonly ListBox list = new ListBox { FontFamily = Ui.Mono, SelectionMode = SelectionMode.Extended }; readonly TextBox search = new TextBox { Tag = "Search files, like .vxl or gapowr" };
        readonly PreviewView view = new PreviewView(); readonly ContentControl side = new ContentControl { Focusable = false }; readonly TextBlock count = Ui.Txt("", 12, Ui.Dim); bool target; Preview shown;

        public ToolsPage(Session session, MainWindow w)
        {
            s = session; main = w;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(430) }); ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); ColumnDefinitions.Add(new ColumnDefinition());
            search.TextChanged += (o, e) => Fill(); list.SelectionChanged += (o, e) => Ui.Guard(ShowFile);
        }

        Catalog C => target ? s.Target : s.Source;

        public void Build()
        {
            Children.Clear();
            if (C == null) target = !target; if (C == null) { Children.Add(Ui.Hint("Open a game or mod first.").At(0, 0, 3)); return; }
            var from = Ui.Row(); if (s.Source != null) from.Children.Add(Ui.TabBtn(s.Source.Game.Title, "toolfrom", !target, () => { target = false; Fill(); })); if (s.Target != null) from.Children.Add(Ui.TabBtn(s.Target.Game.Title + " (yours)", "toolfrom", target, () => { target = true; Fill(); }));
            foreach (var x in new FrameworkElement[] { list, search, count, side }) { (x.Parent as Panel)?.Children.Remove(x); if (x.Parent is Border bo) bo.Child = null; }
            Children.Add(Ui.Card(Ui.Docked(Ui.Head("All files").Dock(Dock.Top), Ui.Hint("Every file in the game and its mixes that has a known name.").M(0, 0, 0, 8).Dock(Dock.Top), from.M(0, 0, 0, 8).Dock(Dock.Top), search.M(0, 0, 0, 8).Dock(Dock.Top), Ui.Docked(Ui.Row(Ui.Btn("Resize and recolour…", Change, null, "Make another size, or change to another palette, and save as new files"), Ui.Btn("Save selected…", Save).M(8)).Dock(Dock.Right), count).M(0, 8).Dock(Dock.Bottom), list)).At(0, 0));
            Children.Add(Ui.Card(side).At(0, 2));
            Fill();
        }

        void Fill()
        {
            var q = search.Text.Trim(); var l = C.Game.AllFiles.Where(f => f.Name != null && (q.Length == 0 || f.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            list.Items.Clear(); foreach (var f in l.Take(3000)) list.Items.Add(new ListBoxItem { Content = f.Name.ToLowerInvariant(), Tag = f, ToolTip = f.Where + "  ·  " + (f.Size < 0 ? f.Read().Length : f.Size).ToString("N0") + " bytes" });
            count.Text = l.Count.ToString("N0") + " files" + (l.Count > 3000 ? ", showing 3000" : "");
        }

        void ShowFile()
        {
            var f = (list.SelectedItem as ListBoxItem)?.Tag as GameFile; if (f == null) return;
            string ext = Text.Ext(f.Name); shown = null;
            var c = new DockPanel(); c.Children.Add(Ui.Txt(f.Name.ToLowerInvariant(), 17, null, true).Dock(Dock.Top)); c.Children.Add(Ui.Txt(f.Where, 12, Ui.Dim).M(0, 2, 0, 10).Dock(Dock.Top));
            var data = f.Read();
            if (ext == ".aud" || ext == ".wav") { c.Children.Add(new SoundView("", () => Snd.Load(data)).Dock(Dock.Top)); c.Children.Add(new Border()); }
            else if (ext == ".ini" || ext == ".txt") c.Children.Add(new TextBox { Text = Text.Latin1.GetString(data, 0, Math.Min(data.Length, 200000)), IsReadOnly = true, FontFamily = Ui.Mono, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top });
            else
            {
                try { var g = Shp.Load(data); bool icon = g != null && g.Height == 48 && g.Frames.Count == 1; shown = Previews.Of(C, Kind.Vehicle, null, null, null, new FileUse { Name = f.Name, What = icon ? "Sidebar icon" : ext == ".vxl" ? "Model" : "Picture" }, data); } catch { }
                if (shown == null) c.Children.Add(Ui.Hint("There is no picture to show for this file."));
                else
                {
                    if (view.Parent is Panel old) old.Children.Remove(view);
                    view.Show(shown);
                    var row = Ui.Row(Ui.Btn("Save this frame as PNG…", () => { string to = Ui.SaveFile("Save the picture", Text.Stem(f.Name) + ".png", "PNG (*.png)|*.png"); if (to == null) return; var p = shown.Shp != null ? shown.Shp.Render(view.Frame, shown.Palette) : shown.Still ?? VoxelRenderer.Render(shown.Voxel, shown.Palette, 512, 512, 135); Ui.SavePng(Ui.Bmp(p), to); main.Toast("Saved: " + to); }), shown.Shp != null ? Ui.Btn("Find a FireFLH…", () => FlhWindow.Open(shown, C.Game.IsTs, "PrimaryFireFLH", "", null)).M(8) : null);
                    c.Children.Add(row.M(0, 10).Dock(Dock.Bottom)); c.Children.Add(view);
                }
            }
            side.Content = c;
        }

        void Save()
        {
            var l = list.SelectedItems.OfType<ListBoxItem>().Select(i => (GameFile)i.Tag).ToList(); if (l.Count == 0) { Ui.Tell("Select one or more files first."); return; }
            string dir = Ui.PickFolder("Save " + l.Count + (l.Count == 1 ? " file" : " files") + " in", Options.ExtractFolder); if (dir == null) return;
            var there = l.Where(f => File.Exists(Path.Combine(dir, f.Name))).ToList();
            if (there.Count > 0 && !Ui.Ask(string.Join(", ", there.Take(8).Select(f => f.Name)) + " already " + (there.Count == 1 ? "exists" : "exist") + " in that folder.", "Replace?", "Replace")) return;
            foreach (var f in l) File.WriteAllBytes(Path.Combine(dir, f.Name), f.Read());
            Options.ExtractFolder = dir; Options.Save(); main.Toast("Saved " + l.Count + (l.Count == 1 ? " file." : " files."));
        }

        void Change()
        {
            var l = list.SelectedItems.OfType<ListBoxItem>().Select(i => (GameFile)i.Tag).Where(f => { var d = f.Read(); return Vxl.LooksLike(d) || Tmp.LooksLike(d) || Shp.Load(d) != null; }).ToList();
            if (l.Count == 0) { Ui.Tell("Select one or more pictures first: .shp, .vxl or terrain tiles."); return; }
            ConvertWindow.Open(s, C, l);
        }

        public GameFile Picked => (list.SelectedItem as ListBoxItem)?.Tag as GameFile;
        public void ForShot(string q) { search.Text = q; if (list.Items.Count > 0) list.SelectedIndex = 0; }
    }

    class SettingsPage : DockPanel
    {
        readonly Session s; readonly MainWindow main;
        public SettingsPage(Session session, MainWindow w) { s = session; main = w; }

        public void Build()
        {
            Children.Clear();
            var c = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
            Func<string, bool, Action<bool>, UIElement> yes = (t, v, set) => Ui.Check(t, v, x => { set(x); Options.Save(); }).M(0, 4, 0, 4);
            Func<string, int, Action<int>, UIElement> num = (t, v, set) => Ui.Row(Ui.Box(v.ToString(), x => { int n; if (int.TryParse(x, out n) && n > 0) { set(n); Options.Save(); } }).W(60), Ui.Txt(t).M(10)).M(0, 4, 0, 4);
            c.Children.Add(Ui.Head("General"));
            c.Children.Add(yes("Open my game when Mod Bridge starts", Options.OpenTargetAtStart, v => Options.OpenTargetAtStart = v));
            c.Children.Add(yes("Ask before installing", Options.AskBeforeInstall, v => Options.AskBeforeInstall = v));
            c.Children.Add(yes("Show small pictures in lists", Options.Thumbnails, v => Options.Thumbnails = v));
            c.Children.Add(num("frames per second when playing pictures", Options.PlaySpeed, v => Options.PlaySpeed = Math.Min(60, v)));
            c.Children.Add(Ui.Row(Ui.Box(Options.Author, v => { Options.Author = v.Trim(); Options.Save(); }, "Your name").W(220), Ui.Txt("goes on mods you make").M(10)).M(0, 4, 0, 4));
            c.Children.Add(Ui.Head("The original games").M(0, 20, 0, 6));
            c.Children.Add(yes("Also view all vanilla assets", Options.ShowVanilla, v => { Options.ShowVanilla = v; Options.Save(); if (s.Package != null) main.OpenSource(s.SourcePath); else main.Browse.Reopen(); }));
            c.Children.Add(Ui.Hint("Lists show everything, not only what a mod added, and small mods get the original game under them. You can also open an original game by itself: Change…, on the left side of the bridge.").M(24, 0, 0, 6));
            foreach (GameKind k in new[] { GameKind.TiberianSun, GameKind.RedAlert2, GameKind.YurisRevenge })
            {
                var kk = k; string f = Session.OriginalFolder(k);
                c.Children.Add(Ui.Row(Ui.Txt(Game.NameOf(k), 13, null, true).W(130), Ui.Txt(f ?? "not found", 13, f != null ? Ui.Fg : Ui.Dim), f != null && !Original.IsComplete(f, k) ? Ui.Txt("not complete", 12.5, Ui.Warn).M(8).Tip("The main mix in this folder is smaller than the one of the real game, so some pictures or sounds can be missing. Pick another folder if you have one.") : null, Ui.Btn("Pick…", () =>
                {
                    string d = Ui.PickFolder("Pick a folder with the original " + Game.NameOf(kk), f); if (d == null) return;
                    if (!Original.IsIn(d, kk)) throw new InvalidOperationException("I don't see " + (kk == GameKind.TiberianSun ? "a full tibsun.mix" : kk == GameKind.RedAlert2 ? "ra2.mix" : "ra2.mix and ra2md.mix") + " in that folder.");
                    if (Original.Open(d, kk) == null) throw new InvalidOperationException("The main mix in that folder has no rules or art in it, so I can't read the game from it.");
                    Options.Originals[kk] = d; Options.Save(); Build();
                }, "Link").M(8)).M(0, 3, 0, 3));
            }
            c.Children.Add(Ui.Head("Resizers").M(0, 20, 0, 6));
            c.Children.Add(Ui.Row(Ui.Txt("To make smaller").W(130), SizePick.Method(false, Options.Smaller, id => { Options.Smaller = id; Options.Save(); if (s.Cart != null) { s.Cart.Smaller = id; s.Changed(); } })).M(0, 3, 0, 3));
            c.Children.Add(Ui.Row(Ui.Txt("To make bigger").W(130), SizePick.Method(true, Options.Bigger, id => { Options.Bigger = id; Options.Save(); if (s.Cart != null) { s.Cart.Bigger = id; s.Changed(); } })).M(0, 3, 0, 3));
            c.Children.Add(Ui.Txt("Special ones to download", 13, null, true).M(0, 12, 0, 2));
            c.Children.Add(Ui.Hint("These draw new detail when they make something bigger. They run on your graphics card and are free, but not made by me."));
            foreach (var x in ExtraResizer.All)
            {
                var t = x; bool have = x.Installed; string mb = (x.Size / 1000000.0).ToString("0") + " MB";
                c.Children.Add(Ui.Docked(have ? Ui.Btn("Remove", () => { if (Ui.Ask("Deletes " + t.Folder + ". You can download it again later.", "Remove " + t.Name + "?", "Remove")) { t.Remove(); Fix(); } }).Dock(Dock.Right)
                    : Ui.Btn("Download (" + mb + ")", () => { if (Ui.Ask("Downloads " + mb + " from " + t.Home + " and unpacks it in\n" + t.Folder + "\n\nLicence: " + t.Licence + (t.Sha256 == null ? "\n\nIts maker does not publish a checksum, so I can only check the size." : ""), "Download " + t.Name + "?", "Download")) main.Work("Downloading " + t.Name + "…", () => { t.Download(main.WorkText); return true; }, ok => { main.Toast(t.Name + " is ready. Pick it under To make bigger."); Build(); }); }).Dock(Dock.Right),
                    Ui.Col(Ui.Row(Ui.Txt(x.Name, 13, null, true), have ? Ui.Badge("Installed", Ui.Accent).M(8) : null), Ui.Txt(x.Hint, 12, Ui.Dim, false, true), Ui.Txt(x.Licence + "  ·  " + x.Home, 12, Ui.Dim))).M(0, 8, 0, 0));
            }
            c.Children.Add(Ui.Head("FireFLH finder").M(0, 20, 0, 6));
            c.Children.Add(num("frame that faces north", Options.FlhNorth, v => Options.FlhNorth = v)); c.Children.Add(num("frame that faces west", Options.FlhWest, v => Options.FlhWest = v));
            if (s.Target != null)
            {
                var g = s.Target.Game;
                c.Children.Add(Ui.Head("INI files of " + g.Title).M(0, 20, 0, 6));
                c.Children.Add(Ui.Hint("Mod Bridge finds these by itself. Pick them by hand if your game uses files with other names."));
                foreach (var role in new[] { IniRole.Rules, IniRole.Art })
                {
                    var set = g.Set(role); var rr = role;
                    c.Children.Add(Ui.Row(Ui.Txt(role + ": ", 13, null, true).W(60), Ui.Txt(set.Exists ? string.Join(", ", set.Layers.Select(l => l.File.Path != null ? g.Rel(l.File.Path) : l.Name + " (in " + l.File.Where + ")")) : "not found", 13, set.Exists ? Ui.Fg : Ui.Bad), Ui.Btn("Pick…", () =>
                    {
                        string f = Ui.PickFile("Pick the " + rr + " INI", "INI files (*.ini)|*.ini"); if (f == null) return;
                        string old; Options.IniChoice.TryGetValue(g.Folder, out old); var p = (old ?? "|").Split('|'); if (rr == IniRole.Rules) p[0] = f; else p[1] = f;
                        Options.IniChoice[g.Folder] = p[0] + "|" + p[1]; Options.Save(); main.OpenTarget(g.Folder);
                    }, "Link").M(8)).M(0, 3, 0, 3));
                }
                if (Options.IniChoice.ContainsKey(g.Folder)) c.Children.Add(Ui.Btn("Find them by itself again", () => { Options.IniChoice.Remove(g.Folder); Options.Save(); main.OpenTarget(g.Folder); }, "Link"));
                foreach (var n in g.Notes) c.Children.Add(Ui.Hint(n).M(0, 4));
            }
            c.Children.Add(Ui.Head("About").M(0, 20, 0, 6));
            c.Children.Add(Ui.Hint("Mod Bridge 3.1. Knows " + Vanilla.For(GameKind.TiberianSun).FileCount.ToString("N0") + " files of Tiberian Sun, " + Vanilla.For(GameKind.RedAlert2).FileCount.ToString("N0") + " of Red Alert 2 and " + Vanilla.For(GameKind.YurisRevenge).FileCount.ToString("N0") + " of Yuri's Revenge, so it can tell what a mod added.\nSettings are kept in " + Options.Folder + "."));
            Children.Add(Ui.Scroll(Ui.Card(c, 20)));
        }

        /// <summary>A resizer that is gone can't be the chosen one.</summary>
        void Fix()
        {
            if (Resizer.All.All(m => m.Id != Options.Bigger)) { Options.Bigger = Resizer.DefaultUp; Options.Save(); if (s.Cart != null) { s.Cart.Bigger = Options.Bigger; s.Changed(); } }
            Build();
        }
    }
}
