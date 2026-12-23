using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ModBridge.App
{
    /// <summary>The last look before it goes over the bridge: what, how, and exactly what changes in which file.</summary>
    class ReviewPage : Grid
    {
        readonly Session s; readonly MainWindow main;
        int where = -1; string mix;

        public ReviewPage(Session session, MainWindow w)
        {
            s = session; main = w;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.8, GridUnitType.Star) }); ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); ColumnDefinitions.Add(new ColumnDefinition());
        }

        InstallOptions Opt => new InstallOptions { Mode = Options.Mix, MixName = Options.Mix == MixMode.Existing ? mix : null };

        public void Build()
        {
            Children.Clear();
            if (s.Cart == null || !s.Cart.Mains.Any())
            {
                var e = Ui.Col(Ui.Txt("Nothing is on the bridge yet", 18, null, true), Ui.Hint("Go to Pick, and tick what you want to take.").M(0, 6, 0, 14), Ui.Btn("Go to Pick", () => main.Go(0), "Primary")); e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center;
                Children.Add(e.At(0, 0, 3)); return;
            }
            if (where < 0 || where == 0 && s.Target == null) where = s.Target != null ? 0 : 2;
            var c = s.Cart; var inc = c.Items.Where(p => p.Include).ToList();

            var left = new StackPanel();
            left.Children.Add(Ui.Head("On the bridge"));
            foreach (var p in c.Mains.Take(120).ToList())
                left.Children.Add(Ui.Docked(Ui.Btn("✕", () => { if (p.Source != null) s.Remove(new[] { p.Source }); }, "Link", "Take it off").Dock(Dock.Right), Thumbs.Box(s.Source, p.Source, p.Kind, 48, 36).Dock(Dock.Left), Ui.Col(Ui.Btn(p.Title, () => { main.Go(0); main.Browse.Select(p.Source); }, "Link"), Ui.Txt(KindInfo.Of(p.Kind).One + "  ·  " + p.OutId + (p.Include ? "" : p.Clash == Clash.Same ? "  ·  already in your game" : "  ·  yours is kept"), 12, p.Include ? Ui.Dim : Ui.Warn).M(4)).M(6)).M(0, 2, 0, 2));
            if (c.Mains.Count() > 120) left.Children.Add(Ui.Hint("… and " + (c.Mains.Count() - 120) + " more"));
            var parts = inc.Where(p => !p.Main).GroupBy(p => p.Kind).Select(g => g.Count() + " " + (g.Count() == 1 ? KindInfo.Of(g.Key).One : KindInfo.Of(g.Key).Many).ToLowerInvariant()).ToList();
            left.Children.Add(Ui.Hint((parts.Count > 0 ? "Comes along: " + string.Join(", ", parts) + ". " : "") + Files(inc.Sum(p => p.Files.Count(f => f.Include))) + ".").M(0, 10, 0, 4));
            left.Children.Add(Ui.Btn("Empty the bridge", () => { if (Ui.Ask("Everything you picked and changed goes off the bridge. Nothing in any game changes.", "Empty the bridge?", "Empty it")) s.Clear(); }, "Link"));

            left.Children.Add(Ui.Head("About this mod").M(0, 20, 0, 8));
            left.Children.Add(Ui.Txt("Name", 12.5, Ui.Dim).M(0, 0, 0, 3)); left.Children.Add(Ui.Box(c.Title.Length > 0 ? c.Title : c.Mains.First().Title, v => c.Title = v));
            left.Children.Add(Ui.Txt("Made by", 12.5, Ui.Dim).M(0, 8, 0, 3)); left.Children.Add(Ui.Box(c.Author, v => { c.Author = v; }));
            left.Children.Add(Ui.Txt("Notes", 12.5, Ui.Dim).M(0, 8, 0, 3)); var nb = Ui.Box(c.Description, v => c.Description = v); nb.AcceptsReturn = true; nb.MinHeight = 54; nb.TextWrapping = TextWrapping.Wrap; nb.VerticalContentAlignment = VerticalAlignment.Top; left.Children.Add(nb);
            Children.Add(Ui.Card(Ui.Scroll(left.M(0, 0, 8))).At(0, 0));

            var right = new DockPanel(); var top = new StackPanel();
            top.Children.Add(Ui.Head("Where should it go?"));
            var opts = Ui.Row();
            Action<int, string, string> dest = (i, t, tip) => { var r = Ui.TabBtn(t, "dest", where == i, () => { where = i; Build(); }).Tip(tip); r.IsEnabled = i != 0 || s.Target != null; opts.Children.Add(r); };
            dest(0, "Into your game", s.Target == null ? "Open your game on the right side of the bridge first" : "Installs it in " + s.Target.Game.Title); dest(1, "To a folder", "A tidy folder with INI lines and files, to share or edit"); dest(2, "To a zip", "One file to share; Mod Bridge can install it again");
            top.Children.Add(opts.M(0, 0, 0, 8));
            if (where == 0)
            {
                var mixes = s.Target.Game.MixPaths.Select(s.Target.Game.Rel).Where(m => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(m), "^(tibsun|ra2|ra2md|language|langmd|multi|multimd|theme|thememd|movies|maps)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
                if (Options.Mix == MixMode.Existing && (mix == null || !mixes.Contains(mix))) mix = mixes.FirstOrDefault();
                var mode = Ui.Combo(new[] { "In a new mix file", "In a mix you have", "As loose files" }, (int)Options.Mix, i => { Options.Mix = (MixMode)i; Options.Save(); Build(); }); mode.Width = 170;
                top.Children.Add(Ui.Wrap(Ui.Txt("Put the files", 13).M(0, 0, 10), mode, Options.Mix == MixMode.Existing && mixes.Count > 0 ? Ui.Combo(mixes, mixes.IndexOf(mix), i => { mix = mixes[i]; Build(); }).M(8) : null).M(0, 0, 0, 6));
            }
            if (s.Target != null)
            {
                top.Children.Add(Ui.Check("Adapt colours when the games use different palettes", c.Recolour, v => { Options.Recolour = c.Recolour = v; Options.Save(); s.Changed(); }).M(0, 3, 0, 3));
                top.Children.Add(Ui.Check("Leave out houses and buildings your game does not have", c.FixNames, v => { Options.FixNames = c.FixNames = v; Options.Save(); s.Changed(); }).M(0, 3, 0, 8));
            }
            var sized = inc.Where(p => p.Scale != 1 && Plan.CanScale(p.Kind)).ToList(); int own = c.Items.Count(p => p.UserScale != null);
            Action<bool, string> method = (up, id) => { if (up) Options.Bigger = c.Bigger = id; else Options.Smaller = c.Smaller = id; Options.Save(); s.Changed(); };
            top.Children.Add(Ui.Wrap(Ui.Txt("Size of everything", 13).M(0, 0, 10), SizePick.Make(c.Scale, null, v => { c.Scale = v ?? 1; s.Changed(); }),
                sized.Any(p => p.Scale < 1) ? Ui.Row(Ui.Txt(sized.Any(p => p.Scale > 1) ? "smaller with" : "with", 13, Ui.Dim).M(10, 0, 8), SizePick.Method(false, c.Smaller, id => method(false, id))) : null,
                sized.Any(p => p.Scale > 1) ? Ui.Row(Ui.Txt(sized.Any(p => p.Scale < 1) ? "bigger with" : "with", 13, Ui.Dim).M(10, 0, 8), SizePick.Method(true, c.Bigger, id => method(true, id))) : null).M(0, 2, 0, 2));
            if (own == 0 && c.Scale == 1 && s.Target != null && s.Source.Game.IsTs != s.Target.Game.IsTs && inc.Any(p => Plan.CanScale(p.Kind)))
            {
                double fit = s.Source.Game.IsTs ? 1.25 : .8;
                top.Children.Add(Ui.Row(Ui.Hint(s.Source.Game.IsTs ? "TS things look small in RA2." : "RA2 things look big in TS."), Ui.Btn("Make everything " + SizePick.Pct(fit), () => { c.Scale = fit; s.Changed(); }, "Link")));
            }
            if (own > 0) top.Children.Add(Ui.Row(Ui.Hint(own == 1 ? "1 entry has its own size." : own + " entries have their own size."), Ui.Btn("Apply " + SizePick.Pct(c.Scale) + " to all", () => { foreach (var p in c.Items) p.UserScale = null; s.Changed(); }, "Link")));
            top.Children.Add(Ui.Row(Ui.Btn("Palettes…", () => PaletteWindow.Open(s), null, "See which palette becomes which, and pick other ones"), c.PalettePicks.Count > 0 ? Ui.Hint(c.PalettePicks.Count + " picked by you").M(10) : null).M(0, 4, 0, 8));
            foreach (var g in c.Notes.OrderByDescending(n => n.Weight).GroupBy(n => n.Weight))
            {
                var col = g.Key == PlanNote.Level.Info ? Ui.Dim : g.Key == PlanNote.Level.Warning ? Ui.Warn : Ui.Bad; int max = g.Key == PlanNote.Level.Info ? 4 : 8;
                foreach (var n in g.Take(max)) top.Children.Add(Ui.Txt((g.Key == PlanNote.Level.Info ? "" : "⚠ ") + (n.Item != null ? n.Item.Title + ": " : "") + n.Text, 12.5, col, false, true).M(0, 1, 0, 1));
                if (g.Count() > max) { var rest = g.Skip(max).ToList(); top.Children.Add(Ui.Btn("and " + rest.Count + " more", () => Ui.Tell(string.Join("\n", rest.Select(n => (n.Item != null ? n.Item.Title + ": " : "") + n.Text)), "Notes"), "Link")); }
            }
            var b = c.Build(true);
            var act = where == 0 ? Ui.Btn("Install in " + s.Target.Game.Title, Install, "Primary") : Ui.Btn(where == 1 ? "Save to a folder…" : "Save as zip…", Save, "Primary");
            act.IsEnabled = !b.IsEmpty; act.HorizontalAlignment = HorizontalAlignment.Right; act.FontSize = 14;
            right.Children.Add(Ui.Docked(act.Dock(Dock.Right), Ui.Hint(b.IsEmpty ? "Your game already has all of this." : where == 0 ? "You can switch it off or take it out again in My mods." : "")).M(0, 12).Dock(Dock.Bottom));

            var list = new StackPanel();
            list.Children.Add(Ui.Txt(where == 0 ? "Exactly what changes" : "What will be in it", 14.5, null, true).M(0, 12, 0, 6));
            if (where == 0)
            {
                try
                {
                    foreach (var g in new Installer(s.Target.Game).Preview(b, Opt).GroupBy(x => x.Group))
                    {
                        list.Children.Add(Ui.Txt(g.Key + "  (" + g.Count() + ")", 13, Ui.Accent, true).M(0, 8, 0, 2));
                        foreach (var x in g.Take(60)) list.Children.Add(Ui.Txt(x.Text, 12.5).M(10, 1).Tip(x.After ?? x.Text));
                        if (g.Count() > 60) list.Children.Add(Ui.Hint("… and " + (g.Count() - 60) + " more").M(10));
                    }
                }
                catch (Exception e) { list.Children.Add(Ui.Txt("⚠ " + e.Message, 13, Ui.Bad, false, true)); act.IsEnabled = false; }
            }
            else
            {
                foreach (var x in b.Contents.Take(200)) list.Children.Add(Ui.Txt(x, 12.5).M(0, 1));
                list.Children.Add(Ui.Txt(Files(b.Files.Count) + ", " + (sized.Count > 0 ? "about " : "") + (b.Files.Sum(f => (long)f.Data.Length) / 1024.0 / 1024).ToString("0.0") + " MB", 13, Ui.Accent, true).M(0, 8, 0, 2));
                foreach (var f in b.Files.Take(200)) list.Children.Add(Ui.Txt(f.Name + "   for " + f.For, 12.5, Ui.Dim).M(0, 1));
            }
            right.Children.Add(Ui.Scroll(Ui.Col(top, list).M(0, 0, 8)));
            Children.Add(Ui.Card(right).At(0, 2));
        }

        static string Files(int n) => n + (n == 1 ? " file" : " files");

        void Install()
        {
            var cart = s.Cart; var t = s.Target; string title = cart.Build(true).Title; var opt = Opt;
            if (Options.AskBeforeInstall && !Ui.Ask("Mod Bridge puts \"" + title + "\" in\n" + t.Game.Folder + "\n\nClose the game first. You can take the mod out again at any time in My mods.", "Install it?", "Install")) return;
            main.Work("Installing " + title + "…", () => { new Installer(t.Game).Install(Make(cart), opt); return Session.OpenTarget(t.Game.Folder); }, c =>
            {
                s.Clear(); s.SetTarget(c, s.TargetPath);
                main.Go(2); main.Toast(title + " is installed.");
            });
        }

        /// <summary>The real thing, resizing and all. Runs beside the window, so it says what it is doing.</summary>
        Bundle Make(Plan cart) { cart.Progress = main.WorkText; try { return cart.Build(); } finally { cart.Progress = null; } }

        void Save()
        {
            var cart = s.Cart; string title = cart.Build(true).Title, name = Text.SafeFileName(title), to;
            if (where == 2) { to = Ui.SaveFile("Save the mod", name + ".zip", "Zip (*.zip)|*.zip"); if (to == null) return; }
            else
            {
                string dir = Ui.PickFolder("Where should the folder \"" + name + "\" come?", Options.ExtractFolder); if (dir == null) return;
                Options.ExtractFolder = dir; Options.Save(); to = Path.Combine(dir, name); int n = 2;
                while (Directory.Exists(to)) to = Path.Combine(dir, name + " " + n++);
            }
            main.Work("Saving " + title + "…", () => { var b = Make(cart); if (where == 2) b.SaveZip(to); else b.SaveFolder(to); return true; }, x => { main.Toast("Saved: " + to); Ui.ShowInExplorer(to); });
        }
    }
}
