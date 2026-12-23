using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
namespace ModBridge.Tests
{
    static class Program
    {
        static int Main(string[] a)
        {
            if (a[0] == "vanilla")
            {
                string t = @"C:\Westwood\SUN\", r = @"D:\ionshock\IonShock\", o = @"D:\Origin\Command and Conquer Red Alert II\"; // retail files, checked by date and against other installs
                var ra2 = new[] { "ra2.mix", "language.mix" }.Select(x => r + x).Concat(new[] { "multi.mix", "theme.mix", "maps01.mix", "maps02.mix" }.Select(x => o + x)).ToList();
                var ts = new[] { "TIBSUN.MIX", "expand01.mix", "multi.mix", "patch.mix", "scores.mix", "MAPS01.MIX", "gmenu.mix" }.Select(x => t + x).ToList();
                foreach (var s in new[] { @"MIX\sidec01.mix", @"MIX\sidec02.mix" }) ts.Add(t + s);
                var yr = ra2.Concat(new[] { "ra2md.mix", "langmd.mix", "expandmd01.mix" }.Select(x => r + x)).Concat(new[] { "multimd.mix", "thememd.mix", "mapsmd03.mix" }.Select(x => o + x)).ToList();
                var jobs = new[] { new { k = GameKind.TiberianSun, l = ts }, new { k = GameKind.RedAlert2, l = ra2 }, new { k = GameKind.YurisRevenge, l = yr } }
                    .AsParallel().AsOrdered().Select(j => { foreach (var x in j.l.Where(x => !System.IO.File.Exists(x))) Console.WriteLine("missing " + x); var v = Vanilla.Make(j.k, j.l.Where(System.IO.File.Exists)); if (j.k == GameKind.TiberianSun) v.AddClient(new[] { "TS_Client_6.05k1", "TS_Client_pvp", "TS_Client_ra2_theater", "TS_Client_37710b0_mars", "Tibranium_Apex", "TS_Client_6.05k_no_vin_desert", "TS_Creature_faction_vinifera" }.Select(x => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games", x)), 5); Console.WriteLine(v); return v; }).ToArray();
                Vanilla.Save(a[1], jobs);
                Console.WriteLine(new System.IO.FileInfo(a[1]).Length + " bytes");
            }
            if (a[0] == "catalog")
            {
                var sw = Stopwatch.StartNew();
                var g = Game.Open(a[1]);
                var _ = g.Rules; long t0 = sw.ElapsedMilliseconds;
                var c = new Catalog(g);
                Console.WriteLine("== " + g.Title + "  open " + t0 + " ms, catalog " + (sw.ElapsedMilliseconds - t0) + " ms, " + c.Items.Count + " items");
                foreach (var k in c.Items.GroupBy(i => i.Kind).OrderBy(k => k.Key))
                    Console.WriteLine("  " + k.Key + " " + k.Count() + "  unique " + k.Count(i => i.Origin == Origin.Unique) + "  changed " + k.Count(i => i.Origin == Origin.Changed) + "   " + string.Join(", ", k.Where(i => i.Origin != Origin.Vanilla).Take(5).Select(i => i.Id + (i.Origin == Origin.Changed ? "(" + string.Join("/", i.ChangedKeys.Take(3)) + ")" : ""))));
                var miss = c.Items.Where(i => i.Origin != Origin.Vanilla).SelectMany(i => i.Refs.Where(r => r.Target == null && !r.Soft).Select(r => i.Id + "." + r.Key + "=" + r.Id)).ToList();
                Console.WriteLine("  refs to nothing: " + miss.Count + "  " + string.Join("; ", miss.Take(12)));
                var fm = c.Items.Where(i => i.Origin == Origin.Unique && KindInfo.IsTechno(i.Kind)).SelectMany(i => c.FilesOf(i).Where(f => !f.Exists).Select(f => i.Id + ":" + f.Name)).ToList();
                Console.WriteLine("  missing files of unique units: " + fm.Count + "  " + string.Join("; ", fm.Take(12)));
                foreach (var q in a.Skip(2)) foreach (var i in c.Named(q))
                {
                    Console.WriteLine("  -- " + i + " '" + i.Title + "' " + i.Origin + " list " + i.ListName);
                    foreach (var r in i.Refs) Console.WriteLine("     " + r.Role + "." + r.Key + " -> " + r.Kind + " " + r.Id + (r.Soft ? " (soft)" : "") + (r.Target == null ? " NOT FOUND" : " " + r.Target.Origin));
                    foreach (var f in c.FilesOf(i)) Console.WriteLine("     file " + f.Name + " [" + f.What + "] " + (f.File?.Where ?? f.Sample?.Where ?? "MISSING") + " " + c.OriginOf(f));
                }
            }
            if (a[0] == "e2e") return E2E(a[1], a[2], a.Skip(3).ToArray());
            if (a[0] == "pics") return Pics(a[1], a[2], a.Skip(3).ToArray());
            if (a[0] == "share") return Share(a[1], a[2]);
            if (a[0] == "copies") { var gg = Game.Open(a[1]); int k = 0; foreach (var f in gg.Copies(a[2])) { System.IO.File.WriteAllBytes(a[3] + (k++), f.Read()); Console.WriteLine(f.Where + " " + f.Size); } return 0; }
            if (a[0] == "pkg")
            {
                var tg = a.Length > 2 ? Game.Open(a[2]) : null; var p = ModPackage.Open(a[1]);
                Console.WriteLine("== " + p.Title + " kind " + p.Kind + "/" + p.GuessKind(tg?.Kind) + ", " + p.Files.Count + " files, main " + string.Join(";", p.Main));
                foreach (var i in p.Inis) Console.WriteLine("   ini " + i.Path + " -> " + i.Role + " " + i.Theater + " (" + i.Why + ")");
                foreach (var m in p.Messages) Console.WriteLine("   msg " + m);
                var c = new Catalog(p.ToGame(tg));
                foreach (var g in c.Items.GroupBy(i => i.Kind)) Console.WriteLine("   " + g.Key + " " + g.Count() + ": " + string.Join(", ", g.OrderBy(i => i.Origin == Origin.Unique ? 0 : 1).Take(12).Select(i => i.Id + "(" + i.Origin.ToString()[0] + ")")));
                return 0;
            }
            if (a[0] == "enlarger")
            {
                var g = Game.Open(a[2]); var s0 = Shp.Load(g.Read(a[3])); var pal = g.GetPalette("unittem.pal"); var clock = System.Diagnostics.Stopwatch.StartNew();
                foreach (double k in new[] { 1.25, 1.6 })
                {
                    var r = Shp.Load(Resizer.Shp(s0, pal, pal, true, k, new ResizeMethod { Id = "x", Name = "x", Support = 4.5, Filter = Resizer.BuiltIn[0].Filter, Tool = new Enlarger { Exe = a[1], Arguments = a[1].Contains("magick") ? "mogrify -path {out} -filter point -resize 200% {in}\\*.png" : "-i {in} -o {out} -s 2", Factor = 2, TimeoutSeconds = 20 } }).ToBytes());
                    var n = Resizer.Shp(s0, pal, pal, true, k, Resizer.Get("nearest")); int same = 0, all = 0; for (int f = 0; f < r.Frames.Count; f++) { var p1 = r.Render(f, pal); var p2 = n.Render(f, pal); for (int i = 0; i < p1.Px.Length; i++) { bool u = p1.Px[i] != 0, v = p2.Px[i] != 0; if (u || v) { all++; if (u == v) same++; } } }
                    Console.WriteLine(a[3] + " x" + k + ": " + r.Frames.Count + " frames " + s0.Width + ">" + r.Width + ", shape like the built-in " + 100 * same / Math.Max(1, all) + "%, " + clock.ElapsedMilliseconds + " ms");
                }
                return 0;
            }
            if (a[0] == "png") { var q = Png.Read(System.IO.File.ReadAllBytes(a[1])); double k = double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture); System.IO.File.WriteAllBytes(a[2], Png.Write(Resizer.Picture(q, Resizer.Size(q.W, k), Resizer.Size(q.H, k), Resizer.Get(a[4])))); return 0; }
            if (a[0] == "resizers") return Resizers(a[1], a[2], a.Skip(3).ToArray());
            if (a[0] == "original")
            {
                var kd = (GameKind)Enum.Parse(typeof(GameKind), a[2]); var o = new Catalog(Original.Open(a[1], kd)); Console.WriteLine(o.Game.Title + ": " + o.Items.Count + " entries, changed " + o.Items.Count(i => i.Origin != Origin.Vanilla) + "  " + string.Join(" ", o.Items.Where(i => i.Origin != Origin.Vanilla).Take(12)));
                Console.WriteLine("  infantry: " + string.Join(" ", o.Items.Where(i => i.Kind == Kind.Infantry).Select(i => i.Id)) + "\n  list: " + string.Join(" ", o.Game.Rules.View["InfantryTypes"].Pairs.Select(q => q.Key + "=" + q.Value)) + "\n  layers " + string.Join(", ", o.Game.Rules.Layers.Select(l => l.Name + " " + l.File.Where + " " + l.File.Read().Length)) + " E1 section " + (o.Game.Rules.View["E1"] != null));
                foreach (var z in a.Skip(3)) { var pk = ModPackage.Open(z); Func<int[], string> show = null; foreach (bool under in new[] { false, true }) { var c = new Catalog(pk.ToGame(null, k => under && k == kd ? o.Game : null)); Console.WriteLine("  " + pk.Title + (under ? " with the original: " : ": ") + string.Join(", ", c.Items.GroupBy(i => i.Origin).Select(g => g.Key + " " + g.Count())) + "  " + (c.Find(Kind.Infantry, "E1") != null ? "E1 there, picture " + (Previews.Thumb(c, c.Find(Kind.Infantry, "E1"), 60, 48) != null) : "no E1")); } }
                return 0;
            }
            if (a[0] == "findoriginal") { foreach (GameKind k in Enum.GetValues(typeof(GameKind))) Console.WriteLine(k + ": " + Original.FindFolder(k, a.Skip(1)) + "  complete: " + string.Join(", ", a.Skip(1).Where(f => Original.IsIn(f, k)).Select(f => System.IO.Path.GetFileName(f) + "=" + Original.IsComplete(f, k)))); return 0; }
            if (a[0] == "new") return New(a[1], a[2], a[3], a[4]);
            if (a[0] == "sprites")
            {
                // sprites <folder> <kind of game> <out folder> <player colour rrggbb> Kind:Id:frame or degrees ...   pictures for a banner
                var c = new Catalog(Original.Open(a[1], (GameKind)Enum.Parse(typeof(GameKind), a[2]))); int rgb = Convert.ToInt32(a[4], 16); System.IO.Directory.CreateDirectory(a[3]);
                foreach (var w in a.Skip(5))
                {
                    var q = w.Split(':'); var i = c.Find((Kind)Enum.Parse(typeof(Kind), q[0]), q[1]); if (i == null) { Console.WriteLine("no " + w); continue; }
                    var pv = Previews.Main(c, i.Kind, i.Id, c.Section(i), c.ArtOf(i), null); if (pv == null) { Console.WriteLine("no picture " + w); continue; }
                    var pal = new Palette(); for (int k = 0; k < 256; k++) pal.Colors[k] = pv.Palette.Colors[k];
                    for (int k = 0; k < 16; k++) { double f = 1.15 - k * .062; Func<int, int> ch = sh => Math.Min(255, (int)((rgb >> sh & 255) * f)); pal.Colors[16 + k] = unchecked((int)0xFF000000) | ch(16) << 16 | ch(8) << 8 | ch(0); }
                    foreach (var at in q[2].Split(',')) { int v = int.Parse(at); var p = pv.Shp != null ? pv.Shp.Render(v, pal) : VoxelRenderer.Render(pv.Voxel, pal, 240, 240, v); p = p.Crop(p.Content()); System.IO.File.WriteAllBytes(System.IO.Path.Combine(a[3], q[1] + "_" + v + ".png"), Png.Write(p)); }
                    Console.WriteLine(w + " " + (pv.Shp != null ? pv.Shp.Frames.Count + " frames" : "model"));
                }
                return 0;
            }
            if (a[0] == "olduo") return OldUndo(a[1]);
            if (a[0] == "unit") return Unit();
            if (a[0] == "where")
            {
                // where <kind> <file> mix mix ...
                var g = Game.FromMixes((GameKind)int.Parse(a[1]), a.Skip(3));
                foreach (var m in g.Mixes) Console.WriteLine("  " + m.Label + "  " + m.Entries.Count);
                foreach (var n in a[2].Split(',')) foreach (var f in g.Copies(n)) Console.WriteLine(n + ": " + f.Where + " " + f.Size + " crc " + Crc32.Compute(f.Read()).ToString("X8") + (f.Reachable ? "" : " (not loaded)"));
            }
            if (a[0] == "games")
                foreach (var d in a.Skip(1))
                {
                    var sw = Stopwatch.StartNew();
                    var g = Game.Open(d);
                    Console.WriteLine("== " + g.Title + "  " + g.Kind + " sfx=" + g.Suffix + " " + g.Engine + "  files " + g.AllFiles.Count() + " mixes " + g.Mixes.Count + "  " + sw.ElapsedMilliseconds + " ms");
                    foreach (var s in new[] { g.Rules, g.Art, g.Sound, g.Eva, g.Theme })
                        Console.WriteLine("   " + s.Role + ": " + string.Join(" + ", s.Layers.Select(l => l.File.Where)) + "  sections " + s.View.Count);
                    foreach (var t in g.Theaters) { var s = g.TheaterIni(t.Id); Console.WriteLine("   " + t.Id + ": " + string.Join(" + ", s.Layers.Select(l => l.File.Where)) + " sections " + s.View.Count + " pal " + (g.GetPalette(t.IsoPalette) != null)); }
                    Console.WriteLine("   unnamed nested: " + g.Mixes.Count(m => m.Label.Contains("#")) + "  " + string.Join(", ", g.Mixes.Where(m => m.Label.Contains("#")).Select(m => m.Label).Take(6)));
                    foreach (var n in g.Notes.Take(8)) Console.WriteLine("   ! " + n);
                    Console.WriteLine("   " + sw.ElapsedMilliseconds + " ms, next mix " + g.NextMixName());
                }
            return 0;
        }

        static System.Collections.Generic.Dictionary<string, uint> Snap(string dir) => System.IO.Directory.GetFiles(dir, "*", System.IO.SearchOption.AllDirectories).ToDictionary(f => f.Substring(dir.Length), f => Crc32.Compute(System.IO.File.ReadAllBytes(f)));

        static Game OpenAny(string p, Game target)
        {
            string found, why;
            if (System.IO.Directory.Exists(p) && Game.FindGameFolder(p, out found, out why)) return Game.Open(found);
            var m = ModPackage.Open(p);
            foreach (var i in m.Inis) Console.WriteLine("   ini " + i.Path + " -> " + i.Role + " " + i.Theater + " (" + i.Why + ")");
            foreach (var x in m.Messages) Console.WriteLine("   msg " + x);
            return m.ToGame(target);
        }

        static void Show(Plan plan)
        {
            foreach (var p in plan.Items.Where(p => p.Include || p.TargetHas && p.Clash != Clash.Same))
            {
                Console.WriteLine("   " + (p.Include ? "+" : "-") + " " + p + (p.NewId != null ? " => " + p.NewId : "") + (p.NewArt != null ? " art " + p.NewArt : "") + " " + p.Origin + " " + p.Clash + (p.Clash != Clash.None && p.Clash != Clash.Same ? " [" + string.Join(",", p.Changed.Take(5)) + "]" : ""));
                if (p.Include) Console.WriteLine("        " + string.Join(", ", p.Files.GroupBy(f => f.State + (f.Include ? "" : "/skip")).Select(g => g.Key + ": " + string.Join(" ", g.Take(8).Select(f => f.Use.Name + (f.NewName != f.Use.Name ? ">" + f.NewName : ""))) + (g.Count() > 8 ? " +" + (g.Count() - 8) : ""))));
            }
            foreach (var n in plan.Notes) Console.WriteLine("   note " + n.Weight + " " + n.Item?.Id + ": " + n.Text);
        }

        static int E2E(string src, string dst, string[] ids)
        {
            int bad = 0;
            Action<bool, string> check = (ok, what) => { if (!ok) bad++; if (!ok) Console.WriteLine("   FAIL " + what); };
            var before = Snap(dst);
            var tg = Game.Open(dst); var tc = new Catalog(tg);
            var sg = OpenAny(src, tg); var sc = new Catalog(sg);
            Console.WriteLine("=== " + sg.Title + " (" + sg.Kind + ") -> " + tg.Kind);
            var plan = new Plan(sc, tc);
            double sk; if (double.TryParse(Environment.GetEnvironmentVariable("SCALE") ?? "", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sk)) plan.Scale = sk;
            foreach (var id in ids)
            {
                var i = id.Contains(":") ? sc.Items.First(x => x.Kind.ToString() == id.Split(':')[0] && (Text.Same(x.Id, id.Split(':')[1]) || Text.Same(x.Title, id.Split(':')[1]))) : sc.Named(id).First();
                plan.AddMain(i);
            }
            if (ids.Length == 0) foreach (var i in sc.Items.Where(x => KindInfo.IsTechno(x.Kind) || x.Kind == Kind.TileSet || x.Kind == Kind.Terrain || x.Kind == Kind.Overlay)) plan.AddMain(i);
            plan.Recompute();
            Show(plan);
            var clock = System.Diagnostics.Stopwatch.StartNew(); var b = plan.Build(); Console.WriteLine("   built in " + clock.ElapsedMilliseconds + " ms");
            if (plan.Scale != 1)
            {
                int n = 0, vx = 0;
                foreach (var p in plan.Items.Where(p => p.Include && Plan.CanScale(p.Kind))) foreach (var f in p.Files.Where(f => f.Include && !f.Use.What.Contains("icon") && f.Use.What != "Rank sign"))
                {
                    var bf = b.Files.FirstOrDefault(x => Text.Same(x.Name, f.NewName)); if (bf == null || bf.For != p.Title) continue; var was = f.Use.File.Read();
                    if (Vxl.LooksLike(was)) { vx++; var v0 = Vxl.Load(was); var v1 = Vxl.Load(bf.Data); check(Math.Abs(v1.Sections[0].Max[0] - v1.Sections[0].Min[0] - (v0.Sections[0].Max[0] - v0.Sections[0].Min[0]) * p.Scale) < .01, "voxel size " + f.NewName); continue; }
                    var s0 = Shp.Load(was); var s1 = Shp.Load(bf.Data); if (s0 == null || Tmp.LooksLike(was)) continue; n++;
                    check(s1.Width == Resizer.Size(s0.Width, p.Scale) && s1.Frames.Count == s0.Frames.Count, "size of " + f.NewName + " " + s0.Width + ">" + s1.Width);
                }
                Console.WriteLine("   resized pictures " + n + ", models " + vx); check(n + vx > 0, "nothing was resized");
                foreach (var p in plan.Mains) foreach (var se in b.Sections.Where(x => Text.Same(x.Name, p.OutArt) || Text.Same(x.Name, p.OutId))) foreach (var li in se.Lines.Where(q => System.Text.RegularExpressions.Regex.IsMatch(q, "FLH|Offset|Anim[XY]=|AnimTwo[XY]="))) { var kv = IniDocument.ParseKey(li); Console.WriteLine("      " + p.Id + " " + li + "   (was " + (p.Art?[kv.Value.Key] ?? p.Rules?[kv.Value.Key]) + ")"); }
            }
            // as a zip and back, must give the same content
            string zip = System.IO.Path.GetTempFileName() + ".zip";
            b.SaveZip(zip);
            var pk = ModPackage.Open(zip); var pc = new Catalog(pk.ToGame(tg));
            foreach (var m in b.Main) { var x = m.Split('|'); if (x[0] != "TileSet") check(pc.Find((Kind)Enum.Parse(typeof(Kind), x[0]), x[1]) != null, "zip lost " + m); }
            foreach (var f in b.Files) check(pc.Game.Has(f.Name), "zip lost file " + f.Name);
            Console.WriteLine("   zip " + new System.IO.FileInfo(zip).Length + " bytes, " + b.Files.Count + " files, " + b.Sections.Count + " sections"); System.IO.File.Delete(zip);
            var ins = new Installer(tg);
            var ch = ins.Preview(b, null);
            foreach (var g in ch.GroupBy(c => c.Group)) Console.WriteLine("   * " + g.Key + ": " + string.Join(" | ", g.Take(5).Select(c => c.Text)) + (g.Count() > 5 ? " | +" + (g.Count() - 5) : ""));
            var mod = ins.Install(b, null);
            // look again with fresh eyes
            var ng = Game.Open(dst); var nc = new Catalog(ng);
            foreach (var p in plan.Items.Where(p => p.Include && p.Kind != Kind.TileSet))
            {
                var i = nc.Find(p.Kind, p.OutId);
                check(i != null, "not found after install: " + p + " as " + p.OutId);
                if (i == null) continue;
                foreach (var r in i.Refs.Where(r => r.Target == null && !r.Soft)) if (p.Uses.Any(u => u.Item != null && u.Ref.Key == r.Key && (Text.Same(u.Item.OutId, r.Id)))) check(false, i.Id + "." + r.Key + "=" + r.Id + " leads nowhere");
                foreach (var f in nc.FilesOf(i).Where(f => !f.Exists)) if (!(p.Kind == Kind.Sound && p.Files.Count == 0) && !p.Files.Any(x => x.State == FileState.Missing) && !(f.Name.EndsWith(".pcx") && ng.IsTs)) check(false, i.Id + " misses " + f.Name);
            }
            foreach (var f in b.Files.Where(f => !f.Sample)) check(ng.Read(f.Name)?.SequenceEqual(f.Data) == true, "file not readable: " + f.Name);
            foreach (var f in b.Files.Where(f => f.Sample)) check(nc.Sounds.Find(Text.Stem(f.Name)) != null, "sound not in bag: " + f.Name);
            foreach (var t in b.TileSets) check(nc.Items.Any(i => i.Kind == Kind.TileSet && i.Title == t.Set["SetName"] && (nc.FilesOf(i).All(f => f.Exists) || plan.Items.Any(p => p.Kind == Kind.TileSet && p.Files.Any(f => f.State == FileState.Missing)))), "tile set not complete: " + t.Set["SetName"]);
            // off, on, out
            ins = new Installer(ng);
            var l = ins.List(); check(l.Count == 1 && l[0].Enabled, "not in the list");
            ins.Disable(l[0]);
            var off = Snap(dst); foreach (var f in before) check(off.ContainsKey(f.Key) && off[f.Key] == f.Value, "off: differs " + f.Key);
            ins.Enable(ins.List()[0]);
            check(new Catalog(Game.Open(dst)).Items.Count == nc.Items.Count, "on again: other number of entries");
            foreach (var x in ins.Uninstall(ins.List()[0]).Take(6)) Console.WriteLine("   out: " + x);
            var after = Snap(dst);
            foreach (var f in before) check(after.ContainsKey(f.Key) && after[f.Key] == f.Value, "after uninstall: differs " + f.Key);
            foreach (var f in after.Keys.Except(before.Keys)) check(false, "left behind: " + f);
            Console.WriteLine(bad == 0 ? "   ALL GOOD" : "   " + bad + " PROBLEMS");
            return bad;
        }

        /// <summary>Two mods with a shared part, taken out in the "wrong" order; and everything a user can change.</summary>
        static int Share(string src, string dst)
        {
            int bad = 0;
            Action<bool, string> check = (ok, what) => { Console.WriteLine((ok ? "   ok   " : "   FAIL ") + what); if (!ok) bad++; };
            var before = Snap(dst);
            var sc = new Catalog(Game.Open(src));
            Func<Catalog> tc = () => new Catalog(Game.Open(dst));
            // two units that use the same unique weapon / sound
            var c0 = tc(); var units = sc.Items.Where(i => KindInfo.IsTechno(i.Kind) && i.Origin == Origin.Unique && c0.Named(i.Id).Count == 0 && !c0.Game.Has(i.Id + ".vxl")).ToList();
            var shared = sc.Items.Where(i => i.Origin == Origin.Unique && (i.Kind == Kind.Weapon || i.Kind == Kind.Sound)).First(w => sc.UsedBy(w).Select(u => u.Key).Distinct().Count(u => units.Contains(u)) >= 2);
            var pair = sc.UsedBy(shared).Select(u => u.Key).Distinct().Where(units.Contains).Take(2).ToList();
            Console.WriteLine("   " + pair[0] + " and " + pair[1] + " share " + shared);
            bool dbg = false; Action<Item, InstallOptions> put = (it, o) => { var t = tc(); var pl = new Plan(sc, t); pl.AddMain(it); pl.Recompute(); if (dbg) { Show(pl); foreach (var q in pl.Items.Where(q => !q.Include && q.Origin == Origin.Unique)) Console.WriteLine("   = " + q + " " + q.Clash + " has " + q.TargetHas + " " + string.Join(",", q.Files.Select(f => f.NewName + ":" + f.State))); foreach (var q in pl.Build().Needs) Console.WriteLine("   need " + q); } new Installer(t.Game).Install(pl.Build(), o); };
            put(pair[0], null); dbg = Environment.GetEnvironmentVariable("DBG") != null; put(pair[1], null); if (dbg) return 0;
            var ins = new Installer(Game.Open(dst));
            var first = ins.List().First(m => m.Main[0].Contains("|" + pair[0].Id + "|"));
            foreach (var l in ins.Uninstall(first).Where(l => l.Contains("stays") || l.Contains("Moved"))) Console.WriteLine("        " + l);
            var c = tc();
            var left = c.Find(pair[1].Kind, pair[1].Id);
            check(left != null && c.Find(pair[0].Kind, pair[0].Id) == null, "first one gone, second one still there");
            check(c.Find(shared.Kind, shared.Id) != null && (shared.Kind != Kind.Weapon || c.Game.Rules.View.Has(shared.Id)), "shared part still there");
            var all = new System.Collections.Generic.HashSet<Item>(); Action<Item> walk = null;
            walk = i => { if (!all.Add(i)) return; foreach (var r in i.Refs) if (r.Target != null && !r.Soft) walk(r.Target); };
            walk(left);
            var lost = all.Where(i => i.Origin != Origin.Vanilla).SelectMany(i => c.FilesOf(i).Where(f => !f.Exists)).Select(f => f.Name).Where(n => sc.Game.Has(n)).ToList();
            check(lost.Count == 0, "its files are all there " + string.Join(",", lost.Take(5)));
            foreach (var l in lost) foreach (var i in all.Where(i => c.FilesOf(i).Any(f => f.Name == l))) Console.WriteLine("        " + l + " of " + i + " " + i.Origin + " source " + sc.Find(i.Kind, i.Id)?.Origin + ", used by " + string.Join(", ", c.UsedBy(i).Select(u => u.Key.ToString()).Take(6)));
            ins = new Installer(Game.Open(dst)); ins.Uninstall(ins.List()[0]);
            var after = Snap(dst);
            check(before.All(f => after.ContainsKey(f.Key) && after[f.Key] == f.Value) && after.Count == before.Count, "all clean after both are out: " + string.Join(",", after.Where(f => !before.ContainsKey(f.Key) || before[f.Key] != f.Value).Select(f => f.Key)));

            // loose files, and an existing mix
            string some = c.Game.MixPaths.OrderBy(p => p.IndexOf("sidec01", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : p.IndexOf("language", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2).First();
            foreach (var o in new[] { new InstallOptions { Mode = MixMode.Loose }, new InstallOptions { Mode = MixMode.Existing, MixName = c.Game.Rel(some) } })
            {
                put(pair[0], o);
                c = tc(); check(c.FilesOf(c.Find(pair[0].Kind, pair[0].Id)).All(f => f.Exists || !sc.Game.Has(f.Name)), o.Mode + ": files found");
                ins = new Installer(Game.Open(dst)); ins.Disable(ins.List()[0]); ins.Enable(ins.List()[0]);
                c = tc(); check(c.FilesOf(c.Find(pair[0].Kind, pair[0].Id)).All(f => f.Exists || !sc.Game.Has(f.Name)), o.Mode + ": off and on again");
                ins = new Installer(Game.Open(dst)); ins.Uninstall(ins.List()[0]);
                after = Snap(dst);
                var diff = after.Where(f => !before.ContainsKey(f.Key) || before[f.Key] != f.Value).Select(f => f.Key).ToList();
                if (o.Mode == MixMode.Existing)
                {
                    // rewritten mix: the content must be the same
                    var m = MixFile.Open(some); check(diff.Count <= 1, "only the mix was rewritten: " + string.Join(",", diff));
                }
                else check(diff.Count == 0 && after.Count == before.Count, o.Mode + ": clean " + string.Join(",", diff));
            }

            // the user changes everything
            var tg = tc(); var plan = new Plan(sc, tg) { Title = "My version" };
            var p1 = plan.AddMain(pair[0]);
            plan.Recompute();
            p1.UserNewId = "MYUNIT"; p1.Title = "My own unit";
            plan.SetKey(p1, IniRole.Rules, "Name", "My own unit"); plan.SetKey(p1, IniRole.Rules, "Cost", "1234");
            var tw = tg.Items.First(i => i.Kind == Kind.Weapon && i.Id != "None");
            plan.PickEntry(p1, IniRole.Rules, "Primary", Kind.Weapon, tw.Id, true);
            var tone = new Snd { Rate = 44100, Samples = Enumerable.Range(0, 44100).Select(i => (float)Math.Sin(i * 0.06) * .5f).ToArray() };
            string voice = plan.AddOwnSound(p1, IniRole.Rules, "VoiceSelect", "my voice line!", tone.ToWav(), false);
            var red = new Pic(300, 200); for (int i = 0; i < red.Px.Length; i++) red.Px[i] = unchecked((int)0xFFD02010);
            plan.SetCameo(p1, Shp.FromPic(red, tg.Game.GetPalette("cameo.pal"), 64, 48), "red.png");
            plan.Recompute();
            new Installer(tg.Game).Install(plan.Build(), null);
            c = tc(); var u1 = c.Find(pair[0].Kind, "MYUNIT");
            check(u1 != null && u1.Title == "My own unit", "own name");
            if (u1 != null)
            {
                var s = c.Section(u1); var a = c.ArtOf(u1);
                check(s["Cost"] == "1234", "own cost"); check(s["Primary"] == tw.Id, "weapon of the game: " + tw.Id);
                var smp = c.Sounds.Find(s["VoiceSelect"]); check(smp != null && Math.Abs(smp.Decode().Seconds - 1) < .1, "own voice " + s["VoiceSelect"] + " " + smp?.Decode().Seconds.ToString("0.00") + " s");
                var icon = Shp.Load(c.Game.Read(a["Cameo"] + ".shp")); check(icon != null && icon.Width == 64, "own icon " + a["Cameo"]);
                if (icon != null) { int px = icon.Render(0, c.Game.GetPalette("cameo.pal")).Px[500]; check(((px >> 16) & 255) > 150 && ((px >> 8) & 255) < 90, "icon is red: " + px.ToString("X8")); }
                check(c.FilesOf(u1).All(f => f.Exists || !sc.Game.Has(f.Name)), "files under its name: " + string.Join(" ", c.FilesOf(u1).Select(f => f.Name)));
            }
            ins = new Installer(Game.Open(dst)); ins.Uninstall(ins.List()[0]);
            Console.WriteLine(bad == 0 ? "   ALL GOOD" : "   " + bad + " PROBLEMS");
            return bad;
        }

        static int Unit()
        {
            int bad = 0;
            Action<bool, string> check = (ok, what) => { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) bad++; };
            var d = IniDocument.Parse("[A]\r\nx=1\r\n[B]\r\ny=2 ; two\r\n[A]\r\nx=3\r\nz=4\r\n");
            check(d.GetSection("A")["x"] == "3" && d.GetSection("a").Count == 2, "ini: repeated section is one, last value wins");
            d.Set("B", "Y", "5"); check(d.Lines.Contains("y=5 ; two"), "ini: comment stays");
            foreach (var t in new[] { "[A]\r\nx=1\r\n", "[A]\nx=1\n", "[A]\r\nx=1", "", "; hi\r\n\r\n[A]\r\nx=1\r\n\r\n\r\n" })
            {
                var e = IniDocument.Parse(t); e.AppendSection("N", new[] { "a=1", "b=2" }); e.AddToList("L", "N"); e.RemoveFromList("L", "N"); e.RemoveSection("L"); e.RemoveSection("N");
                check(Text.Latin1.GetString(e.ToBytes()) == t, "ini: add and remove leaves no trace (" + t.Length + ")");
            }
            var pal = new Palette(); for (int i = 0; i < 256; i++) pal.Colors[i] = unchecked((int)0xFF000000) | i * 0x010101;
            var rnd = new Random(5); var pic = new Pic(33, 21); for (int i = 0; i < pic.Px.Length; i++) pic.Px[i] = rnd.Next(3) == 0 ? 0 : unchecked((int)0xFF000000) | rnd.Next(2, 256) * 0x010101;
            var shp = Shp.Load(Shp.FromPic(pic, pal, 33, 21)); check(shp.Render(0, pal).Px.SequenceEqual(pic.Px), "shp: write and read is the same");
            var files = Enumerable.Range(0, 40).ToDictionary(i => "file" + i + ".shp", i => new byte[i * 7]);
            var mix = MixFile.FromBytes(MixFile.Build(files, null, GameKind.TiberianSun), "t"); check(files.All(f => mix.Read(mix.Find(f.Key)).SequenceEqual(f.Value)) && mix.Entries.Count(e => e.Name != null) == 41, "mix: write and read, with names");
            var s0 = new Snd { Rate = 22050, Samples = Enumerable.Range(0, 22050).Select(i => (float)Math.Sin(i * 0.1) * .6f).ToArray() };
            var s1 = Snd.Load(s0.ToAud()); check(Math.Abs(s1.Samples.Length - 22050) < 3 && s0.Samples.Zip(s1.Samples, (x, y) => Math.Abs(x - y)).Skip(200).Max() < .08, "aud: write and read");
            check(Snd.Load(s0.ToWav()).Samples.Zip(s0.Samples, (x, y) => Math.Abs(x - y)).Max() < .001, "wav: write and read");
            var csf = new Csf(); csf.Set("Name:A", "H\u00e9llo"); csf = Csf.Load(csf.ToBytes()); check(csf["name:a"] == "H\u00e9llo", "csf: write and read");
            check(Blowfish.SelfTest(), "mix encryption self test");
            foreach (GameKind k in Enum.GetValues(typeof(GameKind))) check(Vanilla.For(k).HasSection(IniRole.Rules, null, "E1") && !Vanilla.For(k).HasSection(IniRole.Rules, null, "TANGA"), "vanilla data: " + Vanilla.For(k));
            return bad;
        }

        static int Pics(string src, string png, string[] what)
        {
            var c = new Catalog(Game.Open(src)); var g = c.Game;
            using (var bmp = new System.Drawing.Bitmap(1200, 160 * ((what.Length + 5) / 6)))
            {
                using (var gr = System.Drawing.Graphics.FromImage(bmp)) gr.Clear(System.Drawing.Color.FromArgb(40, 46, 52));
                int n = 0;
                foreach (var w in what)
                {
                    var i = w.Contains(":") ? c.Items.FirstOrDefault(x => x.Kind.ToString() == w.Split(':')[0] && Text.Same(x.Id, w.Split(':')[1])) : c.Named(w).FirstOrDefault(); if (i == null) { Console.WriteLine("no " + w); continue; }
                    var pic = Previews.Thumb(c, i, 190, 150);
                    if (pic != null) for (int y = 0; y < pic.H; y++) for (int x = 0; x < pic.W; x++) { int v = pic.Px[y * pic.W + x]; int al = (v >> 24) & 255; if (al == 0) continue; var bg = 44; bmp.SetPixel(n % 6 * 200 + x, n / 6 * 160 + y, System.Drawing.Color.FromArgb((((v >> 16) & 255) * al + bg * (255 - al)) / 255, (((v >> 8) & 255) * al + bg * (255 - al)) / 255, ((v & 255) * al + bg * (255 - al)) / 255)); }
                    else Console.WriteLine("no picture for " + w);
                    n++;
                }
                bmp.Save(png);
            }
            return 0;
        }

        /// <summary>Undo of the old tool, with made-up backups that only name files in the given scratch game and a neighbour made here.</summary>
        static int OldUndo(string game)
        {
            int bad = 0; Action<bool, string> check = (ok, what) => { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) bad++; };
            string ini = System.IO.Path.Combine(game, "INI", "mbtest.ini"), other = game.TrimEnd('\\') + "_neighbour", oini = System.IO.Path.Combine(other, "x.ini");
            System.IO.Directory.CreateDirectory(other); System.IO.File.WriteAllText(oini, "neighbour"); System.IO.File.WriteAllText(ini, "new");
            Action<string, string> make = (name, dest) => { var d = System.IO.Path.Combine(game, Installer.OldBackups, name); System.IO.Directory.CreateDirectory(d); System.IO.File.WriteAllText(System.IO.Path.Combine(d, "001_mbtest.ini"), "old"); System.IO.File.WriteAllText(System.IO.Path.Combine(d, "restore.txt"), "restore:" + dest + "|001_mbtest.ini\r\n"); };
            make("20260101_100000_good", ini); make("20260101_110000_other", oini);
            var ins = new Installer(Game.Open(game)); var l = ins.List().Where(m => m.FromOldTool).ToList();
            check(l.Count == 2, "both old backups are listed");
            string why = null; try { ins.Uninstall(l.First(m => m.Folder.EndsWith("other"))); } catch (InvalidOperationException e) { why = e.Message; }
            check(why != null && System.IO.File.ReadAllText(oini) == "neighbour", "a backup of another folder is refused, nothing written");
            ins.Uninstall(l.First(m => m.Folder.EndsWith("good"))); check(System.IO.File.ReadAllText(ini) == "old", "a good backup is put back");
            check(ins.List().Count(m => m.FromOldTool) == 1, "and leaves the list");
            return bad;
        }

        /// <summary>Shrinks to 80% and enlarges back with every method; how close does it get? And a picture to look at.</summary>
        static int Resizers(string game, string png, string[] files)
        {
            var g = Game.Open(game); var tools = Environment.GetEnvironmentVariable("TOOLS"); // a file with lines: name|exe|arguments|factor
            if (tools != null) Resizer.Extra = () => System.IO.File.ReadAllLines(tools).Select(l => l.Split('|')).Select(l => new ResizeMethod { Id = l[0], Name = l[0], Support = 4.5, Filter = Resizer.BuiltIn[0].Filter, Tool = new Enlarger { Exe = l[1], Arguments = l[2], Factor = int.Parse(l[3]), TimeoutSeconds = 80 } });
            var ups = Resizer.All.Where(m => tools == null || m.Tool != null || m.Id == "mks2021").ToList(); var sum = new double[ups.Count]; var shape = new double[ups.Count]; int n = 0; var rows = new List<List<Pic>>();
            foreach (var fn in files)
            {
                var s = Shp.Load(g.Read(fn)); if (s == null) { Console.WriteLine("no " + fn); continue; }
                var pal = g.GetPalette("unittem.pal"); var small = Resizer.Shp(s, pal, pal, true, .8, Resizer.Get("mks2021")); int fr = s.ThumbFrame; var o = s.Render(fr, pal); n++;
                var row = new List<Pic> { o, small.Render(fr, pal) };
                for (int m = 0; m < ups.Count; m++)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew(); if (tools != null) { Resizer.Shp(s, pal, pal, true, 1.25, ups[m]).ToBytes(); Console.WriteLine(fn + " " + s.Frames.Count + " frames, " + ups[m].Name + ": " + clock.ElapsedMilliseconds + " ms"); }
                    var b = Resizer.Shp(small, pal, pal, true, 1.25, ups[m]).Render(fr, pal); double e = 0, sh = 0; int c = 0;
                    for (int y = 0; y < o.H; y++) for (int x = 0; x < o.W; x++)
                    {
                        int p = o.Px[y * o.W + x], q = x < b.W && y < b.H ? b.Px[y * b.W + x] : 0; bool po = (p >> 24 & 255) > 200, qo = (q >> 24 & 255) > 200;
                        if (po != qo) { sh++; continue; } if (!po) continue; c++;
                        foreach (int k in new[] { 0, 8, 16 }) { double d = (p >> k & 255) - (q >> k & 255); e += d * d / 3; }
                    }
                    sum[m] += Math.Sqrt(e / Math.Max(1, c)); shape[m] += 100 * sh / Math.Max(1, c); row.Add(Resizer.Shp(s, pal, pal, true, 1.25, ups[m]).Render(fr, pal));
                }
                rows.Add(row);
            }
            for (int m = 0; m < ups.Count; m++) Console.WriteLine(ups[m].Name.PadRight(28) + " colour error " + (sum[m] / n).ToString("0.00").PadLeft(6) + "   edge pixels wrong " + (shape[m] / n).ToString("0.0") + "%");
            int cw = 210, ch = 190; var all = new Pic(cw * (ups.Count + 2), ch * rows.Count); for (int i = 0; i < all.Px.Length; i++) all.Px[i] = unchecked((int)0xFF2B333A);
            for (int r = 0; r < rows.Count; r++) for (int c = 0; c < rows[r].Count; c++)
            {
                var p = rows[r][c]; var box = p.Content(); p = p.Crop(box); int z = Math.Max(1, Math.Min(cw / Math.Max(1, p.W), ch / Math.Max(1, p.H)));
                var t = new Pic(Math.Min(cw, p.W * z), Math.Min(ch, p.H * z)); for (int y = 0; y < t.H; y++) for (int x = 0; x < t.W; x++) t.Px[y * t.W + x] = p.Px[y / z * p.W + x / z]; all.Draw(t, c * cw, r * ch);
            }
            System.IO.File.WriteAllBytes(png, Png.Write(all)); return 0;
        }

        /// <summary>Sizes, palettes and original games: new <yr folder> <ts mixes folder> <ts target> <yr target></summary>
        static int New(string yrFolder, string tsFolder, string tsTarget, string yrTarget)
        {
            int bad = 0; Action<bool, string> check = (ok, t) => { Console.WriteLine((ok ? "ok   " : "FAIL ") + t); if (!ok) bad++; };
            var yr = new Catalog(Original.Open(yrFolder, GameKind.YurisRevenge)); var ts = new Catalog(Original.Open(tsFolder, GameKind.TiberianSun));
            check(ts.Find(Kind.Infantry, "E1") != null && ts.Find(Kind.Infantry, "HUEY") != null, "rules.ini and firestrm.ini lists add up");
            check(Original.Open(tsTarget, GameKind.RedAlert2) == null, "no original RA2 in a TS folder");
            // the picture itself
            foreach (var c in new[] { yr, ts }) Console.WriteLine("       palettes: " + string.Join(" ", new[] { "unittem.pal", "unitsno.pal", "cameo.pal", "anim.pal" }.Select(n => n + "=" + (c.Game.GetPalette(n) != null ? c.Game.Find(n)?.Where : "none"))) + "  gi " + yr.Game.Has("gi.shp") + " ggpowr " + yr.Game.Has("ggpowr.shp"));
            var pal = yr.Game.GetPalette("unittem.pal"); var tpal = ts.Game.GetPalette("unittem.pal");
            foreach (var x in new[] { new { G = yr, F = "gi.shp", K = .8, P = pal, Q = tpal }, new { G = yr, F = "ggpowr.shp", K = .8, P = pal, Q = tpal }, new { G = ts, F = "e1.shp", K = 1.25, P = tpal, Q = pal }, new { G = ts, F = "gapowr.shp", K = 1.25, P = tpal, Q = pal } })
            {
                var s0 = Shp.Load(x.G.Game.Read(x.F)); var s1 = Shp.Load(Resizer.Shp(s0, x.P, x.Q, true, x.K, Resizer.Get("mks2021")).ToBytes());
                double h0 = 0, h1 = 0, n0 = 0, n1 = 0, cx0 = 0, cx1 = 0; bool shadowsOk = true; int half = s0.Frames.Count / 2;
                for (int f = 0; f < s0.Frames.Count; f++)
                {
                    int only = 0; Action<Shp, bool> count = (s, first) => { var fr = s.Frames[f]; var px = s.Pixels(fr); if (px == null) return; for (int i = 0; i < px.Length; i++) { int c = px[i]; if (c == 0) continue; double at = fr.X + i % fr.W + .5 - s.Width / 2.0; if (first) { n0++; cx0 += at; if (c >= 16 && c < 32) h0++; } else { n1++; cx1 += at; if (c >= 16 && c < 32) h1++; if (f >= half && c != 1) only++; } } };
                    count(s0, true); count(s1, false); if (only > 0 && s0.Pixels(s0.Frames[f])?.All(c => c < 2) == true) shadowsOk = false;
                }
                double area = n1 / n0 / (x.K * x.K);
                check(s1.Frames.Count == s0.Frames.Count && Math.Abs(area - 1) < .06, x.F + " area as it should be (" + area.ToString("0.000") + ")");
                check(h0 == 0 ? h1 == 0 : Math.Abs(h1 / n1 / (h0 / n0) - 1) < .12, x.F + " player colours stay (" + (100 * h0 / n0).ToString("0.0") + "% > " + (100 * h1 / n1).ToString("0.0") + "%)");
                check(shadowsOk, x.F + " shadow frames only have shadow"); check(Math.Abs(cx1 / n1 - cx0 / n0 * x.K) < .5, x.F + " stays in its place (" + (cx1 / n1 - cx0 / n0 * x.K).ToString("0.00") + " pixel)");
            }
            var pic = new Pic(37, 11); for (int i = 0; i < pic.Px.Length; i++) pic.Px[i] = unchecked((int)0xFF000000) | i * 7919 & 0xFFFFFF; check(Png.Read(Png.Write(pic)).Px.SequenceEqual(pic.Px), "PNG there and back");
            // which palette
            Palette dummy; Func<Catalog, Kind, string, string, string> name = (c, k, id, file) => { var i = c.Find(k, id); var f = c.FilesOf(i).First(q => file == null || Text.Same(q.Name, file)); return Previews.PaletteName(c, k, id, c.Section(i), c.ArtOf(i), f, null, out dummy); };
            check(name(ts, Kind.Building, "GAPOWR", "gapowr.shp") == "unitsno.pal", "gapowr.shp (snow) uses unitsno.pal"); check(name(ts, Kind.Building, "GAPOWR", "gtpowr.shp") == "unittem.pal", "gtpowr.shp uses unittem.pal"); check(name(ts, Kind.Building, "GAPOWR", "powricon.shp") == "cameo.pal", "icon uses cameo.pal");
            var part = ts.Items.First(i => i.Kind == Kind.Animation && ts.IsBuildingAnim(i.Kind, i.Id) && ts.FilesOf(i).Any(f => f.Exists)); check(name(ts, Kind.Animation, part.Id, null).StartsWith("unit"), part.Id + ", a moving part of a building, uses the unit palette");
            check(name(yr, Kind.Animation, "TWLT070", null) == "anim.pal", "an explosion uses anim.pal");
            // sizes over the bridge, and knowing them again
            foreach (var way in new[] { new { S = yr, T = tsTarget, K = .8, Id = "HTNK" }, new { S = ts, T = yrTarget, K = 1.25, Id = "MMCH" } })
            {
                var plan = new Plan(way.S, new Catalog(Game.Open(way.T))) { Scale = way.K }; plan.AddMain(way.S.Find(Kind.Vehicle, way.Id)); plan.Recompute(); var b = plan.Build(); new Installer(plan.Target.Game).Install(b, new InstallOptions());
                Func<double, Plan> again = k => { var q = new Plan(way.S, new Catalog(Game.Open(way.T))) { Scale = k }; q.AddMain(way.S.Find(Kind.Vehicle, way.Id)); q.Recompute(); return q; };
                var same = again(way.K); check(same.Mains.First().Clash == Clash.Same && same.Build(true).IsEmpty, way.Id + ": the same size again is known, nothing to do" + (same.Build(true).IsEmpty ? "" : "  " + string.Join(", ", same.Build(true).Contents.Take(5))));
                var other = again(1); check(!other.Build(true).IsEmpty, way.Id + ": another size is something new"); Console.WriteLine("       as " + other.Mains.First().OutId);
                var ins = new Installer(new Catalog(Game.Open(way.T)).Game); foreach (var m in ins.List().Where(m => m.Title == b.Title)) ins.Uninstall(m);
                // own palettes
                var pp = new Plan(way.S, new Catalog(Game.Open(way.T))); pp.AddMain(way.S.Find(Kind.Building, "GAPOWR")); pp.Recompute(); var pair = pp.PalettePairs().First(z => z.Key.StartsWith("unittem")); Func<List<byte>> pics = () => pp.Build().Files.Where(f => f.Name.EndsWith(".shp")).SelectMany(f => f.Data).ToList(); var before = pics();
                var odd = new Palette { Name = "odd.pal" }; for (int i = 0; i < 256; i++) odd.Colors[i] = pal.Colors[255 - i]; pp.PalettePicks[pair.Key] = new PalettePick { To = odd }; var after = pics(); check(!before.SequenceEqual(after), "a palette you pick is used (" + pair.Key + ")");
            }
            Console.WriteLine(bad == 0 ? "   ALL GOOD" : "   " + bad + " PROBLEMS"); return bad;
        }
    }
}
