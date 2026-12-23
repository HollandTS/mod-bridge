using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModBridge
{
    /// <summary>A plain 32-bit picture (premultiplied by nothing, 0xAARRGGBB). Keeps Core free of any UI library.</summary>
    public class Pic
    {
        public readonly int W, H;
        public readonly int[] Px;
        public Pic(int w, int h) { W = Math.Max(1, w); H = Math.Max(1, h); Px = new int[W * H]; }

        public void Draw(Pic src, int x, int y)
        {
            for (int sy = 0; sy < src.H; sy++)
            {
                int dy = y + sy;
                if (dy < 0 || dy >= H) continue;
                for (int sx = 0; sx < src.W; sx++)
                {
                    int dx = x + sx;
                    if (dx < 0 || dx >= W) continue;
                    int c = src.Px[sy * src.W + sx];
                    if (((c >> 24) & 255) != 0) Px[dy * W + dx] = c;
                }
            }
        }

        public Pic Crop(Box r)
        {
            var p = new Pic(r.W, r.H);
            for (int y = 0; y < p.H; y++)
                for (int x = 0; x < p.W; x++)
                {
                    int sx = r.X + x, sy = r.Y + y;
                    if (sx >= 0 && sy >= 0 && sx < W && sy < H) p.Px[y * p.W + x] = Px[sy * W + sx];
                }
            return p;
        }

        /// <summary>The part that is not see-through.</summary>
        public Box Content()
        {
            var b = Box.Empty;
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (((Px[y * W + x] >> 24) & 255) != 0) b = b.With(x, y);
            return b;
        }
    }

    public struct Box
    {
        public int X, Y, W, H;
        public Box(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
        public static Box Empty => new Box(0, 0, 0, 0);
        public bool IsEmpty => W <= 0 || H <= 0;
        public Box With(int x, int y)
        {
            if (IsEmpty) return new Box(x, y, 1, 1);
            int x0 = Math.Min(X, x), y0 = Math.Min(Y, y), x1 = Math.Max(X + W, x + 1), y1 = Math.Max(Y + H, y + 1);
            return new Box(x0, y0, x1 - x0, y1 - y0);
        }
        public Box Union(Box b)
        {
            if (b.IsEmpty) return this;
            return With(b.X, b.Y).With(b.X + b.W - 1, b.Y + b.H - 1);
        }
    }

    /// <summary>A 256-colour palette (.pal, 768 bytes, 6-bit or 8-bit).</summary>
    public class Palette
    {
        public string Name;
        public readonly int[] Colors = new int[256]; // 0xFFRRGGBB

        public static Palette FromBytes(string name, byte[] b, int pos = 0)
        {
            if (b == null || b.Length - pos < 768) return null;
            bool sixBit = true;
            for (int i = 0; i < 768; i++) if (b[pos + i] > 63) { sixBit = false; break; }
            var p = new Palette { Name = name };
            for (int i = 0; i < 256; i++)
            {
                int r = b[pos + i * 3], g = b[pos + i * 3 + 1], bl = b[pos + i * 3 + 2];
                if (sixBit) { r = r * 255 / 63; g = g * 255 / 63; bl = bl * 255 / 63; }
                p.Colors[i] = unchecked((int)0xFF000000) | r << 16 | g << 8 | bl;
            }
            return p;
        }

        public static Palette Gray()
        {
            var p = new Palette { Name = "grey (no palette found)" };
            for (int i = 0; i < 256; i++) p.Colors[i] = unchecked((int)0xFF000000) | i << 16 | i << 8 | i;
            for (int i = 16; i < 32; i++) p.Colors[i] = unchecked((int)0xFF000000) | (200 - (i - 16) * 8) << 16 | 40 << 8 | 40;
            return p;
        }

        /// <summary>The closest colour, without the player colours and the glowing ones at the end.</summary>
        public byte Closest(int rgb, bool notHouse, bool glow)
        {
            int r = (rgb >> 16) & 255, g = (rgb >> 8) & 255, b = rgb & 255, res = 2; long best = long.MaxValue;
            for (int k = 2; k < (glow ? 256 : 240); k++)
            {
                if (notHouse && k >= 16 && k < 32) continue;
                int cr = (Colors[k] >> 16) & 255, dr = r - cr, dg = g - ((Colors[k] >> 8) & 255), db = b - (Colors[k] & 255), mean = (r + cr) / 2;
                long d = ((512 + mean) * (long)dr * dr >> 8) + 4L * dg * dg + ((767 - mean) * (long)db * db >> 8);
                if (d < best) { best = d; res = k; }
            }
            return (byte)res;
        }

        public byte[] ToBytes() => Colors.SelectMany(c => new[] { (byte)(((c >> 16) & 255) / 4), (byte)(((c >> 8) & 255) / 4), (byte)((c & 255) / 4) }).ToArray();

        public byte Closest(int rgb)
        {
            int r = (rgb >> 16) & 255, g = (rgb >> 8) & 255, b = rgb & 255, res = 2; long best = long.MaxValue;
            for (int k = 2; k < 256; k++)
            {
                int cr = (Colors[k] >> 16) & 255, dr = r - cr, dg = g - ((Colors[k] >> 8) & 255), db = b - (Colors[k] & 255), mean = (r + cr) / 2;
                long d = ((512 + mean) * (long)dr * dr >> 8) + 4L * dg * dg + ((767 - mean) * (long)db * db >> 8);
                if (d < best) { best = d; res = k; }
            }
            return (byte)res;
        }

        public bool SameAs(Palette o) => o != null && Colors.SequenceEqual(o.Colors);

        /// <summary>For every colour here, the closest colour of another palette. See-through, shadow and (optionally) house colours stay.</summary>
        public byte[] MapTo(Palette to, bool keepHouseColours)
        {
            var map = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                if (i < 2 || (keepHouseColours && i >= 16 && i < 32) || Colors[i] == to.Colors[i]) { map[i] = (byte)i; continue; }
                int r = (Colors[i] >> 16) & 255, g = (Colors[i] >> 8) & 255, b = Colors[i] & 255;
                long best = long.MaxValue;
                for (int k = 2; k < 256; k++)
                {
                    if (keepHouseColours && k >= 16 && k < 32) continue;
                    int dr = r - ((to.Colors[k] >> 16) & 255), dg = g - ((to.Colors[k] >> 8) & 255), db = b - (to.Colors[k] & 255);
                    int mean = (r + ((to.Colors[k] >> 16) & 255)) / 2;
                    long d = ((512 + mean) * (long)dr * dr >> 8) + 4L * dg * dg + ((767 - mean) * (long)db * db >> 8);
                    if (d < best) { best = d; map[i] = (byte)k; }
                }
            }
            return map;
        }
    }

    public class ShpFrame
    {
        public int X, Y, W, H, Flags, DataPos;
        public uint RadarColor;
        internal byte[] pixels;
        internal Func<byte[]> Make; // resized frames are worked out when somebody looks
    }

    /// <summary>TS/RA2 SHP pictures (compression 1, 2 and 3). Frames are unpacked when they are first needed.</summary>
    public class Shp
    {
        public int Width, Height;
        public readonly List<ShpFrame> Frames = new List<ShpFrame>();
        byte[] data;

        public static bool TryRead(byte[] b, long fileSize, out int width, out int height, out int frames)
        {
            width = height = frames = 0;
            if (b == null || b.Length < 8 || BitConverter.ToUInt16(b, 0) != 0) return false;
            width = BitConverter.ToUInt16(b, 2);
            height = BitConverter.ToUInt16(b, 4);
            frames = BitConverter.ToUInt16(b, 6);
            return width > 0 && height > 0 && frames > 0 && width <= 4096 && height <= 4096 && 8 + frames * 24L <= fileSize;
        }

        public static Shp Load(byte[] b)
        {
            int w, h, n;
            if (b == null || !TryRead(b, b.Length, out w, out h, out n)) return null;
            var s = new Shp { Width = w, Height = h, data = b };
            for (int i = 0; i < n; i++)
            {
                int o = 8 + i * 24;
                var f = new ShpFrame
                {
                    X = BitConverter.ToInt16(b, o), Y = BitConverter.ToInt16(b, o + 2),
                    W = BitConverter.ToUInt16(b, o + 4), H = BitConverter.ToUInt16(b, o + 6),
                    Flags = BitConverter.ToInt32(b, o + 8), RadarColor = BitConverter.ToUInt32(b, o + 12),
                    DataPos = BitConverter.ToInt32(b, o + 20)
                };
                if (f.W > 4096 || f.H > 4096 || f.DataPos <= 0 || f.DataPos >= b.Length) f.W = f.H = 0;
                s.Frames.Add(f);
            }
            return s;
        }

        public byte[] Pixels(ShpFrame f)
        {
            if (f.W == 0 || f.H == 0) return null;
            if (f.pixels == null && f.Make != null) f.pixels = f.Make();
            return f.pixels ?? (f.pixels = Decode(data, f.DataPos, f.W, f.H, f.Flags & 3));
        }

        static byte[] Decode(byte[] b, int pos, int w, int h, int mode)
        {
            var o = new byte[w * h];
            if (mode < 2)
            {
                Array.Copy(b, pos, o, 0, Math.Min(w * h, b.Length - pos));
                return o;
            }
            for (int y = 0; y < h; y++)
            {
                if (pos + 2 > b.Length) break;
                int len = b[pos] | (b[pos + 1] << 8);
                if (len < 2) break;
                int p = pos + 2, end = Math.Min(pos + len, b.Length), x = 0;
                while (p < end && x < w)
                {
                    byte v = b[p++];
                    if (mode == 3 && v == 0) { if (p >= end) break; x += b[p++]; }
                    else o[y * w + x++] = v;
                }
                pos += len;
            }
            return o;
        }

        /// <summary>Infantry and vehicles have shadows in the second half of the frames.</summary>
        public bool HasShadowHalf
        {
            get
            {
                int n = Frames.Count;
                if (n < 2 || n % 2 != 0) return false;
                int looked = 0;
                for (int i = n / 2; i < n && looked < 3; i++)
                {
                    var p = Pixels(Frames[i]);
                    if (p == null) continue;
                    looked++;
                    foreach (byte v in p) if (v > 1) return false;
                }
                return looked > 0;
            }
        }

        /// <summary>
        /// The frame that tells most in a list: more than 10 frames is usually a walking unit, so take the 5th; else the 1st.
        /// If that frame is empty, the first one with something in it.
        /// </summary>
        public int ThumbFrame
        {
            get
            {
                int want = Frames.Count > 10 ? 4 : 0;
                if (Bounds(want).IsEmpty) for (int i = 0; i < Frames.Count; i++) if (!Bounds(i).IsEmpty) return i;
                return want;
            }
        }

        /// <summary>The whole canvas with one frame on it: every frame gives a picture of the same size.</summary>
        public Pic Render(int index, Palette pal, bool withShadow = false)
        {
            var pic = new Pic(Width, Height);
            if (withShadow && index < Frames.Count / 2 && HasShadowHalf) Put(pic, index + Frames.Count / 2, pal);
            Put(pic, index, pal);
            return pic;
        }

        void Put(Pic pic, int index, Palette pal)
        {
            if (index < 0 || index >= Frames.Count) return;
            var f = Frames[index];
            var px = Pixels(f);
            if (px == null) return;
            for (int y = 0; y < f.H; y++)
            {
                int cy = f.Y + y;
                if (cy < 0 || cy >= Height) continue;
                for (int x = 0; x < f.W; x++)
                {
                    int cx = f.X + x;
                    byte v = px[y * f.W + x];
                    if (v == 0 || cx < 0 || cx >= Width) continue;
                    pic.Px[cy * Width + cx] = v == 1 ? unchecked((int)0x80000000) : pal.Colors[v];
                }
            }
        }

        /// <summary>Where a frame has pixels (shadows not counted).</summary>
        public Box Bounds(int index)
        {
            var b = Box.Empty;
            if (index < 0 || index >= Frames.Count) return b;
            var f = Frames[index];
            var px = Pixels(f);
            if (px == null) return b;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = 0; y < f.H; y++)
                for (int x = 0; x < f.W; x++)
                    if (px[y * f.W + x] > 1) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            return x1 < 0 ? b : new Box(f.X + x0, f.Y + y0, x1 - x0 + 1, y1 - y0 + 1);
        }

        /// <summary>One box that holds every frame, so a viewer can keep still while the frames change.</summary>
        public Box AllBounds()
        {
            var b = Box.Empty;
            foreach (var f in Frames) if (f.W > 0 && f.H > 0) b = b.Union(new Box(f.X, f.Y, f.W, f.H));
            if (b.IsEmpty) return new Box(0, 0, Width, Height);
            int x0 = Math.Max(0, b.X), y0 = Math.Max(0, b.Y);
            return new Box(x0, y0, Math.Min(Width, b.X + b.W) - x0, Math.Min(Height, b.Y + b.H) - y0);
        }

        /// <summary>Makes a one-frame SHP out of any picture, like a PNG for a sidebar icon.</summary>
        public static byte[] FromPic(Pic pic, Palette pal, int width, int height)
        {
            var s = new Shp { Width = width, Height = height };
            var px = new byte[width * height];
            var known = new Dictionary<int, byte>();
            // fit: averaged when it gets smaller
            double sx = (double)pic.W / width, sy = (double)pic.H / height;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int x0 = (int)(x * sx), x1 = Math.Max(x0 + 1, (int)((x + 1) * sx)), y0 = (int)(y * sy), y1 = Math.Max(y0 + 1, (int)((y + 1) * sy));
                    int a = 0, r = 0, g = 0, b = 0, n = 0;
                    for (int v = y0; v < y1 && v < pic.H; v++) for (int u = x0; u < x1 && u < pic.W; u++) { int c = pic.Px[v * pic.W + u]; int al = (c >> 24) & 255; n++; a += al; if (al < 128) continue; r += (c >> 16) & 255; g += (c >> 8) & 255; b += c & 255; }
                    if (n == 0 || a / n < 128) continue;
                    int solid = Math.Max(1, a / 255), rgb = Math.Min(255, r / solid) << 16 | Math.Min(255, g / solid) << 8 | Math.Min(255, b / solid);
                    byte best;
                    if (!known.TryGetValue(rgb, out best)) known[rgb] = best = pal.Closest(rgb);
                    px[y * width + x] = best;
                }
            s.Frames.Add(new ShpFrame { W = width, H = height, Flags = 1, pixels = px });
            var id = new byte[256];
            for (int i = 0; i < 256; i++) id[i] = (byte)i;
            return s.Recolour(id);
        }

        /// <summary>One frame by itself, on the same canvas.</summary>
        public Shp Only(int frame)
        {
            var f = Frames[Math.Max(0, Math.Min(Frames.Count - 1, frame))]; var s = new Shp { Width = Width, Height = Height };
            s.Frames.Add(new ShpFrame { X = f.X, Y = f.Y, W = f.W, H = f.H, Flags = f.Flags, RadarColor = f.RadarColor, pixels = Pixels(f) }); return s;
        }

        /// <summary>Puts every frame in the middle of a canvas of another size (sidebar icons are 64x48 in TS, 60x48 in RA2).</summary>
        public void Recanvas(int width, int height)
        {
            foreach (var f in Frames)
            {
                var px = Pixels(f);
                if (px == null) continue;
                var n = new byte[width * height];
                int ox = (width - Width) / 2 + f.X, oy = (height - Height) / 2 + f.Y;
                for (int y = 0; y < f.H; y++) for (int x = 0; x < f.W; x++) { int nx = x + ox, ny = y + oy; if (nx >= 0 && ny >= 0 && nx < width && ny < height) n[ny * width + nx] = px[y * f.W + x]; }
                f.X = f.Y = 0; f.W = width; f.H = height; f.pixels = n;
            }
            Width = width; Height = height;
        }

        static readonly byte[] Identity = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        public byte[] ToBytes()
        {
            // resized frames: use all processors
            if (Frames.Any(f => f.Make != null && f.pixels == null)) try { System.Threading.Tasks.Parallel.ForEach(Frames, f => Pixels(f)); } catch (AggregateException e) { throw e.InnerException; }
            return Recolour(Identity);
        }

        /// <summary>The same picture with every colour number replaced, for use with another palette.</summary>
        public byte[] Recolour(byte[] map)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write((ushort)0); w.Write((ushort)Width); w.Write((ushort)Height); w.Write((ushort)Frames.Count);
            w.Write(new byte[Frames.Count * 24]);
            var at = new long[Frames.Count];
            for (int i = 0; i < Frames.Count; i++)
            {
                var f = Frames[i];
                var px = Pixels(f);
                if (px == null) continue;
                while (ms.Position % 8 != 0) w.Write((byte)0);
                at[i] = ms.Position;
                var row = new List<byte>();
                for (int y = 0; y < f.H; y++)
                {
                    row.Clear();
                    for (int x = 0; x < f.W;)
                    {
                        byte v = map[px[y * f.W + x]];
                        if (v != 0) { row.Add(v); x++; continue; }
                        int run = 0;
                        while (x < f.W && run < 255 && map[px[y * f.W + x]] == 0) { run++; x++; }
                        row.Add(0); row.Add((byte)run);
                    }
                    w.Write((ushort)(row.Count + 2));
                    w.Write(row.ToArray());
                }
            }
            for (int i = 0; i < Frames.Count; i++)
            {
                var f = Frames[i];
                ms.Position = 8 + i * 24;
                w.Write((short)f.X); w.Write((short)f.Y); w.Write((ushort)f.W); w.Write((ushort)f.H);
                w.Write(at[i] == 0 ? f.Flags : (f.Flags & ~3) | 3); w.Write(f.RadarColor); w.Write(0); w.Write((uint)at[i]);
            }
            return ms.ToArray();
        }
    }

    /// <summary>PCX pictures (8-bit and 24-bit), used by Ares and Phobos for cameos.</summary>
    public static class Pcx
    {
        public static Pic Load(byte[] b)
        {
            if (b == null || b.Length < 128 || b[0] != 10 || b[3] != 8) return null;
            int w = BitConverter.ToUInt16(b, 8) - BitConverter.ToUInt16(b, 4) + 1, h = BitConverter.ToUInt16(b, 10) - BitConverter.ToUInt16(b, 6) + 1;
            int planes = b[65], stride = BitConverter.ToUInt16(b, 66);
            if (w <= 0 || h <= 0 || w > 4096 || h > 4096 || (planes != 1 && planes != 3) || stride < w) return null;
            var raw = new byte[stride * planes * h];
            int p = 128, o = 0;
            while (o < raw.Length && p < b.Length)
            {
                int v = b[p++], run = 1;
                if (b[2] == 1 && v >= 0xC0) { run = v & 63; if (p >= b.Length) break; v = b[p++]; }
                while (run-- > 0 && o < raw.Length) raw[o++] = (byte)v;
            }
            var pal = planes == 1 && b.Length > 769 ? b.Skip(b.Length - 768).ToArray() : null;
            if (planes == 1 && pal == null) return null;
            var pic = new Pic(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int r, g, bl;
                    if (planes == 1) { int v = raw[y * stride + x] * 3; r = pal[v]; g = pal[v + 1]; bl = pal[v + 2]; }
                    else { int l = y * stride * 3; r = raw[l + x]; g = raw[l + stride + x]; bl = raw[l + 2 * stride + x]; }
                    if (r == 255 && g == 0 && bl == 255) continue; // the see-through colour
                    pic.Px[y * w + x] = unchecked((int)0xFF000000) | r << 16 | g << 8 | bl;
                }
            return pic;
        }
    }

    /// <summary>Isometric terrain tiles (.tem, .sno, .urb ...).</summary>
    public class Tmp
    {
        public int BlocksX, BlocksY, CellW, CellH;
        public class Cell
        {
            public int X, Y, Pos, ExtraPos, ExtraX, ExtraY, ExtraW, ExtraH;
            public bool HasExtra;
            public int Height, Terrain, Ramp;
        }
        public readonly List<Cell> Cells = new List<Cell>(); // null = no tile here
        byte[] data;

        public static bool LooksLike(byte[] b)
        {
            if (b == null || b.Length < 16) return false;
            int x = BitConverter.ToInt32(b, 0), y = BitConverter.ToInt32(b, 4), w = BitConverter.ToInt32(b, 8), h = BitConverter.ToInt32(b, 12);
            return x > 0 && y > 0 && x < 100 && y < 100 && ((w == 48 && h == 24) || (w == 60 && h == 30));
        }

        public static Tmp Load(byte[] b)
        {
            if (!LooksLike(b)) return null;
            var t = new Tmp { BlocksX = BitConverter.ToInt32(b, 0), BlocksY = BitConverter.ToInt32(b, 4), CellW = BitConverter.ToInt32(b, 8), CellH = BitConverter.ToInt32(b, 12), data = b };
            int n = t.BlocksX * t.BlocksY;
            if (16 + n * 4 > b.Length) return null;
            for (int i = 0; i < n; i++)
            {
                int o = BitConverter.ToInt32(b, 16 + i * 4);
                if (o <= 0 || o + 52 + t.CellW * t.CellH / 2 > b.Length) { t.Cells.Add(null); continue; }
                Func<int, int> v = k => BitConverter.ToInt32(b, o + k * 4);
                var c = new Cell { X = v(0), Y = v(1), ExtraX = v(5), ExtraY = v(6), ExtraW = v(7), ExtraH = v(8), Pos = o + 52, ExtraPos = o + v(2), HasExtra = (v(9) & 1) != 0, Height = b[o + 40], Terrain = b[o + 41], Ramp = b[o + 42] };
                if (c.HasExtra && (c.ExtraW <= 0 || c.ExtraH <= 0 || c.ExtraW > 2000 || c.ExtraH > 2000 || c.ExtraPos < 0 || c.ExtraPos + (long)c.ExtraW * c.ExtraH > b.Length)) c.HasExtra = false;
                t.Cells.Add(c);
            }
            return t;
        }

        public Pic Render(Palette pal)
        {
            var b = Box.Empty;
            foreach (var c in Cells.Where(c => c != null))
            {
                int lift = c.Height * CellH / 2;
                b = b.Union(new Box(c.X, c.Y - lift, CellW, CellH));
                if (c.HasExtra) b = b.Union(new Box(c.ExtraX, c.ExtraY - lift, c.ExtraW, c.ExtraH));
            }
            var pic = new Pic(b.W, b.H);
            foreach (var c in Cells.Where(c => c != null))
            {
                int lift = c.Height * CellH / 2, p = c.Pos;
                for (int y = 0; y < CellH - 1; y++)
                {
                    int w = y < CellH / 2 ? 4 * (y + 1) : 4 * (CellH - 1 - y);
                    int x0 = c.X - b.X + (CellW - w) / 2, dy = c.Y - lift - b.Y + y;
                    for (int x = 0; x < w; x++, p++) if (data[p] != 0) pic.Px[dy * pic.W + x0 + x] = pal.Colors[data[p]];
                }
            }
            foreach (var c in Cells.Where(c => c != null && c.HasExtra))
            {
                int dx = c.ExtraX - b.X, dy = c.ExtraY - c.Height * CellH / 2 - b.Y;
                for (int y = 0; y < c.ExtraH; y++)
                    for (int x = 0; x < c.ExtraW; x++)
                    {
                        byte v = data[c.ExtraPos + y * c.ExtraW + x];
                        if (v != 0) pic.Px[(dy + y) * pic.W + dx + x] = pal.Colors[v];
                    }
            }
            return pic;
        }

        public byte[] Recolour(byte[] map)
        {
            var r = (byte[])data.Clone();
            foreach (var c in Cells.Where(c => c != null))
            {
                for (int i = 0; i < CellW * CellH / 2; i++) r[c.Pos + i] = map[data[c.Pos + i]];
                if (c.HasExtra) for (int i = 0; i < c.ExtraW * c.ExtraH; i++) r[c.ExtraPos + i] = map[data[c.ExtraPos + i]];
            }
            return r;
        }
    }
}
