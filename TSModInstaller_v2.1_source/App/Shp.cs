using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;

namespace TSModInstaller
{
    /// <summary>A 256-colour palette (.pal, 768 bytes, 6-bit or 8-bit).</summary>
    class Palette
    {
        public string Name;
        public Color[] Colors = new Color[256];

        public static Palette FromBytes(string name, byte[] b)
        {
            if (b == null || b.Length < 768) return null;
            bool sixBit = true;
            for (int i = 0; i < 768; i++) if (b[i] > 63) { sixBit = false; break; }
            var p = new Palette { Name = name };
            for (int i = 0; i < 256; i++)
            {
                int r = b[i * 3], g = b[i * 3 + 1], bl = b[i * 3 + 2];
                if (sixBit) { r = r * 255 / 63; g = g * 255 / 63; bl = bl * 255 / 63; }
                p.Colors[i] = Color.FromArgb(r, g, bl);
            }
            return p;
        }

        public static Palette Gray()
        {
            var p = new Palette { Name = "grey (no palette found)" };
            for (int i = 0; i < 256; i++) p.Colors[i] = Color.FromArgb(i, i, i);
            // make low indexes a bit visible
            for (int i = 16; i < 32; i++) p.Colors[i] = Color.FromArgb(200 - (i - 16) * 8, 40, 40); // remap colours
            return p;
        }
    }

    class ShpFrame
    {
        public int X, Y, W, H;
        public byte[] Pixels; // W*H palette indexes, may be null for an empty frame
    }

    /// <summary>Reads TS/RA2 SHP files (compression 1, 2 and 3) and draws frames.</summary>
    class Shp
    {
        public int Width, Height;
        public List<ShpFrame> Frames = new List<ShpFrame>();

        public static Shp Load(byte[] b)
        {
            int w, h, n;
            if (!ShpInfo.TryRead(b, out w, out h, out n)) return null;
            var s = new Shp { Width = w, Height = h };
            for (int i = 0; i < n; i++)
            {
                int o = 8 + i * 24;
                var f = new ShpFrame
                {
                    X = BitConverter.ToUInt16(b, o), Y = BitConverter.ToUInt16(b, o + 2),
                    W = BitConverter.ToUInt16(b, o + 4), H = BitConverter.ToUInt16(b, o + 6)
                };
                uint flags = BitConverter.ToUInt32(b, o + 8);
                int data = (int)BitConverter.ToUInt32(b, o + 20);
                if (f.W > 0 && f.H > 0 && data > 0 && data < b.Length)
                {
                    try { f.Pixels = Decode(b, data, f.W, f.H, (int)(flags & 3)); } catch { f.Pixels = null; }
                }
                s.Frames.Add(f);
            }
            return s;
        }

        static byte[] Decode(byte[] b, int pos, int w, int h, int mode)
        {
            var o = new byte[w * h];
            if (mode == 3 || mode == 2)
            {
                for (int y = 0; y < h; y++)
                {
                    if (pos + 2 > b.Length) break;
                    int len = b[pos] | (b[pos + 1] << 8);
                    if (len < 2 || pos + len > b.Length) break;
                    int p = pos + 2, end = pos + len, x = 0;
                    while (p < end && x < w)
                    {
                        byte v = b[p];
                        if (mode == 3 && v == 0)
                        {
                            if (p + 1 >= end) break;
                            x += b[p + 1];
                            p += 2;
                        }
                        else { o[y * w + x] = v; x++; p++; }
                    }
                    pos += len;
                }
            }
            else
            {
                int count = Math.Min(w * h, b.Length - pos);
                Array.Copy(b, pos, o, 0, count);
            }
            return o;
        }

        /// <summary>The frame on the full canvas. Index 0 is see-through, index 1 (shadow) is half black.</summary>
        public Bitmap Render(int index, Palette pal)
        {
            var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            if (index < 0 || index >= Frames.Count) return bmp;
            var f = Frames[index];
            if (f.Pixels == null) return bmp;
            var data = bmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var px = new int[Width * Height];
            for (int y = 0; y < f.H; y++)
            {
                int cy = f.Y + y;
                if (cy < 0 || cy >= Height) continue;
                for (int x = 0; x < f.W; x++)
                {
                    int cx = f.X + x;
                    if (cx < 0 || cx >= Width) continue;
                    byte v = f.Pixels[y * f.W + x];
                    if (v == 0) continue;
                    px[cy * Width + cx] = v == 1 ? unchecked((int)0x80000000) : pal.Colors[v].ToArgb() | unchecked((int)0xFF000000);
                }
            }
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            bmp.UnlockBits(data);
            return bmp;
        }

        /// <summary>The part of the canvas that has pixels in a frame.</summary>
        public Rectangle Bounds(int index)
        {
            if (index < 0 || index >= Frames.Count || Frames[index].Pixels == null) return Rectangle.Empty;
            var f = Frames[index];
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (int y = 0; y < f.H; y++)
                for (int x = 0; x < f.W; x++)
                    if (f.Pixels[y * f.W + x] > 1)
                    {
                        if (x < minX) minX = x; if (y < minY) minY = y;
                        if (x > maxX) maxX = x; if (y > maxY) maxY = y;
                    }
            if (maxX < 0) return Rectangle.Empty;
            return new Rectangle(f.X + minX, f.Y + minY, maxX - minX + 1, maxY - minY + 1);
        }

        /// <summary>A small picture of a frame, cut to its pixels and scaled to fit the box (sharp pixels).</summary>
        public Bitmap Thumb(int index, Palette pal, int boxW, int boxH)
        {
            var full = Render(index, pal);
            var r = Bounds(index);
            var res = new Bitmap(boxW, boxH, PixelFormat.Format32bppArgb);
            if (r.IsEmpty) { full.Dispose(); return res; }
            float scale = Math.Min((float)boxW / r.Width, (float)boxH / r.Height);
            if (scale >= 1) scale = Math.Max(1, (float)Math.Floor(scale));
            int w = (int)(r.Width * scale), h = (int)(r.Height * scale);
            using (var g = Graphics.FromImage(res))
            {
                g.InterpolationMode = scale >= 1 ? System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor : System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(full, new Rectangle((boxW - w) / 2, (boxH - h) / 2, w, h), r, GraphicsUnit.Pixel);
            }
            full.Dispose();
            return res;
        }
    }

    /// <summary>Finds SHP files and palettes in the mod first, then in the game.</summary>
    class ArtSource
    {
        public ModPackage Mod;
        public GameInstall Game;
        readonly Dictionary<string, Palette> pals = new Dictionary<string, Palette>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Shp> shps = new Dictionary<string, Shp>(StringComparer.OrdinalIgnoreCase);

        public byte[] Read(string name)
        {
            var f = Mod?.Files.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (f != null) return f.Data;
            return Game?.ReadGameFile(name);
        }

        public bool FromMod(string name) => Mod?.Files.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) == true;

        public Shp GetShp(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (!name.EndsWith(".shp", StringComparison.OrdinalIgnoreCase)) name += ".shp";
            Shp s;
            if (shps.TryGetValue(name, out s)) return s;
            s = Shp.Load(Read(name));
            shps[name] = s;
            return s;
        }

        public Palette GetPalette(string name)
        {
            Palette p;
            if (pals.TryGetValue(name, out p)) return p;
            p = Palette.FromBytes(name, Read(name));
            pals[name] = p;
            return p;
        }

        public static readonly string[] KnownPalettes = { "unittem.pal", "unitsno.pal", "unittem.pal", "anim.pal", "cameo.pal", "isotem.pal", "temperat.pal", "unitdes.pal", "unitmd.pal" };

        public List<string> PaletteNames()
        {
            var res = new List<string>();
            foreach (var n in KnownPalettes.Distinct()) if (GetPalette(n) != null) res.Add(n);
            if (Mod != null) foreach (var f in Mod.Files.Where(f => f.Ext == ".pal")) if (!res.Contains(f.Name, StringComparer.OrdinalIgnoreCase)) res.Add(f.Name);
            return res;
        }

        /// <summary>The usual palette: cameo.pal for cameos, anim.pal for animations, unittem.pal for units.</summary>
        public Palette Best(string shpName, ItemKind? kind)
        {
            string n = (shpName ?? "").ToLowerInvariant();
            var order = new List<string>();
            if (n.EndsWith("icon.shp") || n.EndsWith("uico.shp")) order.Add("cameo.pal");
            else if (kind == ItemKind.Animation || kind == ItemKind.ArtImage || kind == ItemKind.Particle || kind == ItemKind.Projectile || kind == ItemKind.Warhead || kind == ItemKind.Weapon) order.Add("anim.pal");
            order.AddRange(new[] { "unittem.pal", "unitmd.pal", "anim.pal", "unitsno.pal" });
            if (Mod != null) order.AddRange(Mod.Files.Where(f => f.Ext == ".pal").Select(f => f.Name));
            foreach (var p in order) { var pal = GetPalette(p); if (pal != null) return pal; }
            return Palette.Gray();
        }
    }
}
