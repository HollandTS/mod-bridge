using System;
using System.Collections.Generic;
using System.Linq;

namespace ModBridge
{
    /// <summary>Everything needed to draw one thing: a picture with frames, a model, or a set of tiles.</summary>
    public class Preview
    {
        public string Title, FileName;
        public Shp Shp;
        public List<VoxelPart> Voxel;
        public Pic Still;         // tiles, PCX
        public Palette Palette;
        public string PaletteName;
        public int Frames => Shp != null ? Shp.Frames.Count : Voxel != null ? Math.Max(1, Voxel.Max(v => v.Hva?.Frames ?? 1)) : 1;
    }

    public static class Previews
    {
        static Palette Pal(Game g, string name) => g.GetPalette(name) ?? g.GetPalette("unittem.pal") ?? g.GetPalette("anim.pal") ?? Palette.Gray();

        /// <summary>
        /// The map climate a file is made for: by its extension (.sno), or by the second letter of a building (GAPOWR = snow, GTPOWR = temperate).
        /// </summary>
        public static Theater TheaterOf(Game g, Kind kind, IniSection rules, IniSection art, FileUse f, string name = null)
        {
            name = name ?? f?.Name ?? "";
            var t = g.Theaters.FirstOrDefault(x => name.EndsWith(x.Ext, StringComparison.OrdinalIgnoreCase));
            if (t == null && name.Length > 2 && (Text.Yes(art?["NewTheater"]) || Text.Yes(rules?["NewTheater"])) && (f == null || !f.What.Contains("icon"))) t = g.Theaters.FirstOrDefault(x => x.Letter == char.ToUpperInvariant(name[1]));
            return t ?? g.Theaters[0];
        }

        /// <summary>The palette for a file, its own one if the mod gave it one. theater: look at it in another climate.</summary>
        public static string PaletteName(Catalog c, Kind kind, string id, IniSection rules, IniSection art, FileUse f, Theater theater, out Palette p)
        {
            var g = c.Game; var th = theater ?? TheaterOf(g, kind, rules, art, f);
            if (!f.What.Contains("icon") && f.What != "Rank sign")
            {
                string own = art?["CustomPalette"] ?? art?["Palette"];
                if (!Text.IsNone(own)) foreach (var n in new[] { own.Replace("~~~", th.Suffix), own + th.Suffix + ".pal", own + ".pal" }) { p = g.GetPalette(n); if (p != null) return n; }
            }
            string pal = PaletteRules.For(g, kind, rules, art, f, th, c.IsBuildingAnim(kind, id));
            p = g.GetPalette(pal);
            return pal;
        }

        /// <summary>A picture for a list, cut to its content and scaled to fit.</summary>
        public static Pic Thumb(Catalog c, Item i, int w, int h)
        {
            try
            {
                var p = Main(c, i.Kind, i.Id, c.Section(i), c.ArtOf(i), i.Theater);
                return p == null ? null : Draw(p, w, h);
            }
            catch { return null; }
        }

        public static Pic Draw(Preview p, int w, int h)
        {
            if (p.Voxel != null) return VoxelRenderer.Render(p.Voxel, p.Palette, w, h, 135);
            Pic full = p.Still; Box b;
            if (p.Shp != null) { int f = p.Shp.ThumbFrame; full = p.Shp.Render(f, p.Palette); b = p.Shp.Bounds(f); } else b = full.Content();
            return b.IsEmpty ? null : Fit(full.Crop(b), w, h);
        }

        /// <summary>Scales to fit: sharp when bigger, smooth when smaller.</summary>
        public static Pic Fit(Pic src, int w, int h)
        {
            double k = Math.Min((double)w / src.W, (double)h / src.H);
            if (k >= 1) k = Math.Min(3, Math.Floor(k));
            int tw = Math.Max(1, (int)(src.W * k)), th = Math.Max(1, (int)(src.H * k)), ox = (w - tw) / 2, oy = (h - th) / 2;
            var r = new Pic(w, h);
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                {
                    int x0 = (int)(x / k), y0 = (int)(y / k), x1 = Math.Max(x0 + 1, Math.Min(src.W, (int)Math.Ceiling((x + 1) / k))), y1 = Math.Max(y0 + 1, Math.Min(src.H, (int)Math.Ceiling((y + 1) / k)));
                    if (k >= 1) { x1 = x0 + 1; y1 = y0 + 1; }
                    int a = 0, rr = 0, gg = 0, bb = 0, n = 0;
                    for (int v = y0; v < y1 && v < src.H; v++) for (int u = x0; u < x1 && u < src.W; u++) { int c = src.Px[v * src.W + u], al = (c >> 24) & 255; n++; a += al; rr += ((c >> 16) & 255) * al; gg += ((c >> 8) & 255) * al; bb += (c & 255) * al; }
                    if (a > 0) r.Px[(y + oy) * w + x + ox] = a / n << 24 | rr / a << 16 | gg / a << 8 | bb / a;
                }
            return r;
        }

        /// <summary>The main picture of an entry, or null (a warhead has none).</summary>
        public static Preview Main(Catalog c, Kind kind, string id, IniSection rules, IniSection art, string theater, Func<string, byte[]> read = null, Theater climate = null)
        {
            read = read ?? c.Game.Read;
            var g = c.Game;
            var files = c.FilesOf(kind, id, rules, art, theater);
            var th = g.Theaters.FirstOrDefault(t => Text.Same(t.Id, theater)) ?? g.Theaters[0];
            if (kind == Kind.TileSet)
            {
                var first = files.Where(f => f.Exists).Select(f => new { f, t = Tmp.Load(read(f.Name)) }).Where(x => x.t != null).Take(12).OrderByDescending(x => x.t.Cells.Count(q => q != null)).FirstOrDefault();
                return first == null ? null : new Preview { Title = first.f.What, FileName = first.f.Name, Still = first.t.Render(Pal(g, th.IsoPalette)), PaletteName = th.IsoPalette };
            }
            var model = files.FirstOrDefault(f => f.What == "Model" && f.Name.EndsWith(".vxl") && (f.Exists || read(f.Name) != null));
            if (model != null) return Voxel(c, files, model, rules, art, read, climate);
            var pic = files.FirstOrDefault(f => f.Key == null && f.Name.EndsWith(".hva") == false && (f.Exists || read(f.Name) != null)) ?? files.FirstOrDefault(f => f.What.Contains("icon") && (f.Exists || read(f.Name) != null));
            if (pic == null || kind == Kind.Sound || kind == Kind.Music || kind == Kind.Eva) return null;
            return Of(c, kind, id, rules, art, pic, read(pic.Name), climate);
        }

        /// <summary>All tiles of a set next to each other.</summary>
        public static Preview Sheet(Catalog c, IniSection set, string theater, int width)
        {
            var th = c.Game.Theaters.FirstOrDefault(t => Text.Same(t.Id, theater)) ?? c.Game.Theaters[0];
            var pal = Pal(c.Game, th.IsoPalette);
            var pics = c.FilesOf(Kind.TileSet, "", set, null, theater).Where(f => f.Exists && f.File != null).Take(80).Select(f => Tmp.Load(f.File.Read())?.Render(pal)).Where(x => x != null).ToList();
            if (pics.Count == 0) return null;
            int x0 = 0, y0 = 0, row = 0, w = 0; var at = new List<Box>();
            foreach (var q in pics) { if (x0 > 0 && x0 + q.W > width) { x0 = 0; y0 += row + 6; row = 0; } at.Add(new Box(x0, y0, q.W, q.H)); x0 += q.W + 6; row = Math.Max(row, q.H); w = Math.Max(w, x0); }
            var all = new Pic(w, y0 + row);
            for (int i = 0; i < pics.Count; i++) all.Draw(pics[i], at[i].X, at[i].Y);
            return new Preview { Title = "All tiles", FileName = pics.Count + " tiles", Still = all, PaletteName = th.IsoPalette };
        }

        public static Preview Voxel(Catalog c, List<FileUse> files, FileUse model, IniSection rules, IniSection art, Func<string, byte[]> read, Theater climate = null)
        {
            var parts = new List<VoxelPart>();
            Action<string, string, double> add = (stem, name, fwd) =>
            {
                var v = Vxl.Load(read(stem + ".vxl"));
                if (v != null) parts.Add(new VoxelPart { Vxl = v, Hva = Hva.Load(read(stem + ".hva")), Name = name, Forward = fwd });
            };
            string s = Text.Stem(model.Name);
            add(s, "Body", 0);
            if (model.What == "Model" && model.Key == null)
            {
                int off; int.TryParse(art?["TurretOffset"] ?? "0", out off);
                double f = off / 8.0;
                if (files.Any(x => x.Name == s + "tur.vxl")) add(s + "tur", "Turret", f);
                if (files.Any(x => x.Name == s + "barl.vxl")) add(s + "barl", "Barrel", f);
            }
            if (parts.Count == 0) return null;
            string pal = (climate ?? c.Game.Theaters[0]).UnitPalette;
            return new Preview { Title = model.What, FileName = model.Name, Voxel = parts, Palette = Pal(c.Game, pal), PaletteName = pal };
        }

        /// <summary>Any single file.</summary>
        public static Preview Of(Catalog c, Kind kind, string id, IniSection rules, IniSection art, FileUse f, byte[] data, Theater climate = null)
        {
            Palette p; string pal = PaletteName(c, kind, id, rules, art, f, climate, out p);
            p = p ?? Pal(c.Game, pal);
            if (data == null) return null;
            if (Vxl.LooksLike(data)) { var v = Vxl.Load(data); return v == null ? null : new Preview { Title = f.What, FileName = f.Name, Voxel = new List<VoxelPart> { new VoxelPart { Vxl = v, Hva = Hva.Load(c.Game.Read(Text.Stem(f.Name) + ".hva")), Name = f.What } }, Palette = p, PaletteName = pal }; }
            if (Tmp.LooksLike(data)) return new Preview { Title = f.What, FileName = f.Name, Still = Tmp.Load(data)?.Render(p), PaletteName = pal };
            if (f.Name.EndsWith(".pcx", StringComparison.OrdinalIgnoreCase)) { var x = Pcx.Load(data); return x == null ? null : new Preview { Title = f.What, FileName = f.Name, Still = x, PaletteName = "own colours" }; }
            var s = Shp.Load(data);
            return s == null ? null : new Preview { Title = f.What, FileName = f.Name, Shp = s, Palette = p, PaletteName = pal };
        }
    }
}
