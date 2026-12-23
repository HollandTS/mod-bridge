using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace ModBridge
{
    /// <summary>One way to resize pictures.</summary>
    public class ResizeMethod
    {
        public string Id, Name, Hint;
        public double Support;              // reach of the filter in source pixels
        public Func<double, double> Filter; // null: nearest pixel, or made in steps
        public bool Edge;                   // follow pixel edges first (EPX), then filter down
        public Enlarger Tool;               // an extra program that enlarges
        public override string ToString() => Name;
    }

    /// <summary>
    /// Resizes palette pictures. Colour, house colour, shadow and shape are resized apart from each other and put together again after that,
    /// so house colours stay house colours, shadows stay shadows, and edges don't get a rim.
    /// The middle of the canvas stays the middle: that is the point the game places a picture by.
    /// </summary>
    public static class Resizer
    {
        public const string DefaultDown = "mks2021", DefaultUp = "mks2021";

        /// <summary>Extra programs the user downloaded. Filled by the app.</summary>
        public static Func<IEnumerable<ResizeMethod>> Extra = () => new ResizeMethod[0];

        // Magic Kernel with Sharp: John Costella, johncostella.com/magic. The same closed forms as the filters of ImageMagick.
        static double Mks2021(double x)
        {
            if (x < .5) return 577.0 / 576 - 239.0 / 144 * x * x;
            if (x < 1.5) return 35.0 / 36 * (x - 1) * (x - 239.0 / 140);
            if (x < 2.5) return 1.0 / 6 * (x - 2) * (65.0 / 24 - x);
            if (x < 3.5) return 1.0 / 36 * (x - 3) * (x - 3.75);
            if (x < 4.5) return -1.0 / 288 * (x - 4.5) * (x - 4.5);
            return 0;
        }
        static double Mks2013(double x) => x < .5 ? .625 + 1.75 * (.5 - x) * (.5 + x) : x < 1.5 ? (1 - x) * (1.75 - x) : x < 2.5 ? -.125 * (2.5 - x) * (2.5 - x) : 0;
        static double Sinc(double x) => x < 1e-9 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
        static double Lanczos(double x) => x < 3 ? Sinc(x) * Sinc(x / 3) : 0;
        static double Cubic(double x, double b, double c) => x < 1 ? ((12 - 9 * b - 6 * c) * x * x * x + (-18 + 12 * b + 6 * c) * x * x + 6 - 2 * b) / 6 : x < 2 ? ((-b - 6 * c) * x * x * x + (6 * b + 30 * c) * x * x + (-12 * b - 48 * c) * x + 8 * b + 24 * c) / 6 : 0;

        public static readonly ResizeMethod[] BuiltIn =
        {
            new ResizeMethod { Id = "mks2021", Name = "Magic Kernel Sharp 2021", Hint = "The sharpest natural result. Made for shrinking, and good for enlarging too.", Support = 4.5, Filter = Mks2021 },
            new ResizeMethod { Id = "mks2013", Name = "Magic Kernel Sharp 2013", Hint = "A little softer than 2021.", Support = 2.5, Filter = Mks2013 },
            new ResizeMethod { Id = "lanczos", Name = "Lanczos", Hint = "A well-known sharp filter.", Support = 3, Filter = Lanczos },
            new ResizeMethod { Id = "catrom", Name = "Catmull-Rom", Hint = "Sharp, with little ringing around edges.", Support = 2, Filter = x => Cubic(x, 0, .5) },
            new ResizeMethod { Id = "mitchell", Name = "Mitchell", Hint = "Soft and even.", Support = 2, Filter = x => Cubic(x, 1 / 3.0, 1 / 3.0) },
            new ResizeMethod { Id = "edge", Name = "Pixel edges + Magic Kernel", Hint = "Follows the edges of pixel art first, and then uses Magic Kernel Sharp. For enlarging.", Support = 4.5, Filter = Mks2021, Edge = true },
            new ResizeMethod { Id = "nearest", Name = "Nearest pixel", Hint = "No new colours, but blocky.", Support = .5 },
        };

        public static IEnumerable<ResizeMethod> All => BuiltIn.Concat(Extra());
        public static ResizeMethod Get(string id) => All.FirstOrDefault(m => m.Id == id) ?? BuiltIn[0];
        public static ResizeMethod For(double k, string down, string up) => Get(k < 1 ? down : up);

        // ---------- weights ----------

        struct Tap { public int From; public float[] W; }

        /// <summary>For each new pixel: which old pixels count, and how much. Outside the picture is empty, so those weights are kept in the sum.</summary>
        static Tap[] Taps(ResizeMethod m, double k, int count, double first, double shift, int limit)
        {
            var r = new Tap[count];
            double stretch = Math.Max(1, 1 / k), reach = m.Support * stretch;
            for (int i = 0; i < count; i++)
            {
                double c = (first + i + .5) / k + shift; // place in the source, in pixels
                if (m.Filter == null) { r[i] = new Tap { From = (int)Math.Floor(c), W = new[] { 1f } }; continue; }
                int a = (int)Math.Ceiling(c - reach - .5), b = (int)Math.Floor(c + reach - .5);
                var w = new float[Math.Max(1, b - a + 1)]; double sum = 0;
                for (int x = a; x <= b; x++) { double v = m.Filter(Math.Abs(x + .5 - c) / stretch); w[x - a] = (float)v; sum += v; }
                for (int x = 0; x < w.Length; x++) w[x] = (float)(w[x] / sum);
                r[i] = new Tap { From = a, W = w };
            }
            return r;
        }

        static float[] Run(float[] src, int w, int h, Tap[] tx, Tap[] ty)
        {
            int nw = tx.Length, nh = ty.Length;
            var mid = new float[nw * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < nw; x++)
                {
                    var t = tx[x]; float s = 0; int a = Math.Max(0, -t.From), b = Math.Min(t.W.Length, w - t.From);
                    for (int i = a; i < b; i++) s += t.W[i] * src[y * w + t.From + i];
                    mid[y * nw + x] = s;
                }
            var r = new float[nw * nh];
            for (int y = 0; y < nh; y++)
            {
                var t = ty[y]; int a = Math.Max(0, -t.From), b = Math.Min(t.W.Length, h - t.From);
                for (int i = a; i < b; i++) { float f = t.W[i]; int o = (t.From + i) * nw; for (int x = 0; x < nw; x++) r[y * nw + x] += f * mid[o + x]; }
            }
            return r;
        }

        /// <summary>Resizes a plain picture (PNG, PCX).</summary>
        public static Pic Picture(Pic p, int w, int h, ResizeMethod m)
        {
            if (m.Tool != null) m = BuiltIn[0];
            double kx = (double)w / p.W, ky = (double)h / p.H;
            var tx = Taps(m, kx, w, 0, 0, p.W); var ty = Taps(m, ky, h, 0, 0, p.H);
            var ch = new float[4][]; for (int c = 0; c < 4; c++) ch[c] = new float[p.W * p.H];
            for (int i = 0; i < p.Px.Length; i++) { int v = p.Px[i]; float a = ((v >> 24) & 255) / 255f; ch[3][i] = a; ch[0][i] = ((v >> 16) & 255) * a; ch[1][i] = ((v >> 8) & 255) * a; ch[2][i] = (v & 255) * a; }
            for (int c = 0; c < 4; c++) ch[c] = Run(ch[c], p.W, p.H, tx, ty);
            var r = new Pic(w, h);
            for (int i = 0; i < r.Px.Length; i++) { float a = ch[3][i]; if (a < .004f) continue; r.Px[i] = B(a * 255) << 24 | B(ch[0][i] / a) << 16 | B(ch[1][i] / a) << 8 | B(ch[2][i] / a); }
            return r;
        }

        static int B(float v) => v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + .5f);

        // ---------- SHP ----------

        public static int Size(int old, double k) => Math.Max(1, (int)Math.Round(old * k, MidpointRounding.AwayFromZero));

        /// <summary>
        /// The same SHP in another size, with the colours of another palette when asked. Frames are worked out when they are needed.
        /// keepHouse: colours 16-31 are the colour of the player.
        /// </summary>
        public static Shp Shp(Shp s, Palette from, Palette to, bool keepHouse, double k, ResizeMethod m)
        {
            to = to ?? from;
            if (from == null) { from = to = Palette.Gray(); m = Get("nearest"); }
            var r = new Shp { Width = Size(s.Width, k), Height = Size(s.Height, k) };
            var pick = new Picker(to, keepHouse, from == to || from.SameAs(to) ? null : from.MapTo(to, keepHouse));
            IList<Pic> big = null; var gate = new object();
            for (int i = 0; i < s.Frames.Count; i++)
            {
                var f = s.Frames[i]; int no = i;
                var n = new ShpFrame { Flags = 3, RadarColor = f.RadarColor };
                r.Frames.Add(n);
                if (f.W == 0 || f.H == 0) { n.Flags = f.Flags; continue; }
                // where this frame lands, one pixel wider on each side
                int x0 = Math.Max(0, (int)Math.Floor((f.X - s.Width / 2.0) * k + r.Width / 2.0) - 1), y0 = Math.Max(0, (int)Math.Floor((f.Y - s.Height / 2.0) * k + r.Height / 2.0) - 1);
                int x1 = Math.Min(r.Width, (int)Math.Ceiling((f.X + f.W - s.Width / 2.0) * k + r.Width / 2.0) + 1), y1 = Math.Min(r.Height, (int)Math.Ceiling((f.Y + f.H - s.Height / 2.0) * k + r.Height / 2.0) + 1);
                if (x1 <= x0 || y1 <= y0) continue;
                n.X = x0; n.Y = y0; n.W = x1 - x0; n.H = y1 - y0;
                n.Make = () =>
                {
                    Pic e = null; int es = 1;
                    if (m.Tool != null && k > 1)
                    {
                        lock (gate) if (big == null) big = m.Tool.Enlarge(s.Frames.Select(q => Flat(s, q, from, keepHouse)).ToList());
                        e = big[no]; es = m.Tool.Factor;
                    }
                    return Frame(s, f, n, r, from, k, m, pick, keepHouse, e, es);
                };
            }
            return r;
        }

        /// <summary>Colours of a frame with nothing see-through: empty places take the colour next to them, so enlargers don't smear in black.</summary>
        static Pic Flat(Shp s, ShpFrame f, Palette pal, bool house)
        {
            var px = s.Pixels(f);
            if (px == null || px.All(v => v < 2)) return null;
            var p = new Pic(f.W, f.H); var todo = new Queue<int>();
            for (int i = 0; i < px.Length; i++) if (px[i] > 1 && !(house && px[i] >= 16 && px[i] < 32)) { p.Px[i] = pal.Colors[px[i]]; todo.Enqueue(i); }
            if (todo.Count == 0) { for (int i = 0; i < px.Length; i++) p.Px[i] = unchecked((int)0xFF808080); return p; }
            while (todo.Count > 0)
            {
                int i = todo.Dequeue(), x = i % f.W, y = i / f.W;
                for (int d = 0; d < 4; d++)
                {
                    int u = x + (d == 0 ? 1 : d == 1 ? -1 : 0), v = y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (u < 0 || v < 0 || u >= f.W || v >= f.H || p.Px[v * f.W + u] != 0) continue;
                    p.Px[v * f.W + u] = p.Px[i]; todo.Enqueue(v * f.W + u);
                }
            }
            return p;
        }

        static byte[] Frame(Shp s, ShpFrame f, ShpFrame n, Shp r, Palette pal, double k, ResizeMethod m, Picker pick, bool house, Pic big, int bigK)
        {
            var px = s.Pixels(f); int w = f.W, h = f.H; double kk = k;
            double fx = f.X, fy = f.Y, cx = s.Width / 2.0, cy = s.Height / 2.0;
            var raw = px; int rw = w;
            int step = 1;
            if (m.Edge && k > 1) for (int e = 0; e < 2; e++) { px = Epx(px, w, h); w *= 2; h *= 2; step *= 2; }
            kk = k / step;
            var res = new byte[n.W * n.H];
            // new pixel -> source: ((x + .5) - newW/2) / k + oldW/2 - frameX, all in steps
            Tap[] tx = Taps(m, kk, n.W, n.X - r.Width / 2.0, (cx - fx) * step, w), ty = Taps(m, kk, n.H, n.Y - r.Height / 2.0, (cy - fy) * step, h);
            if (m.Filter == null)
            {
                for (int y = 0; y < n.H; y++) for (int x = 0; x < n.W; x++) { int u = tx[x].From, v = ty[y].From; if (u >= 0 && v >= 0 && u < w && v < h) res[y * n.W + x] = pick.Same(px[v * w + u]); }
                return res;
            }
            int len = w * h; bool anySolid = false, anyHouse = false, anyShadow = false;
            var solid = new float[len]; var shadow = new float[len]; var hc = new float[len]; var hs = new float[len]; var cr = new float[len]; var cg = new float[len]; var cb = new float[len];
            for (int i = 0; i < len; i++)
            {
                byte v = px[i];
                if (v == 0) continue;
                if (v == 1) { shadow[i] = 1; anyShadow = true; continue; }
                solid[i] = 1; anySolid = true;
                if (house && v >= 16 && v < 32) { hc[i] = 1; hs[i] = v - 16; anyHouse = true; continue; }
                int c = pal.Colors[v]; cr[i] = (c >> 16) & 255; cg[i] = (c >> 8) & 255; cb[i] = c & 255;
            }
            if (!anySolid && !anyShadow) return res;
            if (anyShadow) shadow = Run(shadow, w, h, tx, ty);
            if (anySolid)
            {
                solid = Run(solid, w, h, tx, ty); cr = Run(cr, w, h, tx, ty); cg = Run(cg, w, h, tx, ty); cb = Run(cb, w, h, tx, ty);
                if (anyHouse) { hc = Run(hc, w, h, tx, ty); hs = Run(hs, w, h, tx, ty); }
            }
            float[] er = null, eg = null, eb = null;
            if (big != null)
            {
                // colours come from the enlarged picture, the shape from the original
                var q = BuiltIn[0]; double kb = k / bigK;
                Tap[] bx = Taps(q, kb, n.W, n.X - r.Width / 2.0, (cx - fx) * bigK, big.W), by = Taps(q, kb, n.H, n.Y - r.Height / 2.0, (cy - fy) * bigK, big.H);
                var one = new float[big.Px.Length]; er = new float[one.Length]; eg = new float[one.Length]; eb = new float[one.Length];
                for (int i = 0; i < one.Length; i++) { int c = big.Px[i]; one[i] = 1; er[i] = (c >> 16) & 255; eg[i] = (c >> 8) & 255; eb[i] = c & 255; }
                one = Run(one, big.W, big.H, bx, by); er = Run(er, big.W, big.H, bx, by); eg = Run(eg, big.W, big.H, bx, by); eb = Run(eb, big.W, big.H, bx, by);
                for (int i = 0; i < er.Length; i++) { float o = Math.Max(.2f, one[i]); er[i] /= o; eg[i] /= o; eb[i] /= o; }
            }
            for (int i = 0; i < res.Length; i++)
            {
                float a = anySolid ? solid[i] : 0;
                if (a < .5f) { if ((anyShadow ? shadow[i] : 0) + Math.Max(0, a) >= .5f && anyShadow && shadow[i] > .15f) res[i] = 1; continue; }
                float ho = anyHouse ? hc[i] : 0;
                if (ho > a / 2) { res[i] = (byte)(16 + Math.Max(0, Math.Min(15, (int)Math.Round(hs[i] / ho)))); continue; }
                float rest = a - ho;
                int col = er != null ? B(er[i]) << 16 | B(eg[i]) << 8 | B(eb[i]) : B(cr[i] / rest) << 16 | B(cg[i] / rest) << 8 | B(cb[i] / rest);
                // the last colours of a palette can glow in the dark: only give them to pixels that had them
                int sx = (int)Math.Floor((n.X + i % n.W + .5 - r.Width / 2.0) / k + cx - fx), sy = (int)Math.Floor((n.Y + i / n.W + .5 - r.Height / 2.0) / k + cy - fy);
                bool glow = sx >= 0 && sy >= 0 && sx < rw && sy < f.H && raw[sy * rw + sx] >= 240;
                res[i] = pick.Get(col, glow);
            }
            return res;
        }

        /// <summary>EPX / Scale2x: twice as big, with corners rounded along the edges.</summary>
        static byte[] Epx(byte[] p, int w, int h)
        {
            var r = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte e = p[y * w + x], b = y > 0 ? p[(y - 1) * w + x] : (byte)0, d = x > 0 ? p[y * w + x - 1] : (byte)0, f = x < w - 1 ? p[y * w + x + 1] : (byte)0, g = y < h - 1 ? p[(y + 1) * w + x] : (byte)0;
                    int o = y * 2 * w * 2 + x * 2; bool go = b != g && d != f;
                    r[o] = go && d == b ? d : e; r[o + 1] = go && b == f ? f : e; r[o + w * 2] = go && d == g ? d : e; r[o + w * 2 + 1] = go && g == f ? f : e;
                }
            return r;
        }

        /// <summary>Finds palette colours, and remembers them.</summary>
        class Picker
        {
            readonly Palette pal; readonly byte[] map; readonly bool house; readonly byte[] known = new byte[1 << 19];
            public Picker(Palette p, bool keepHouse, byte[] sameMap) { pal = p; house = keepHouse; map = sameMap; }
            public byte Same(byte v) => map == null ? v : map[v];
            public byte Get(int rgb, bool glow)
            {
                int key = (rgb >> 18 & 63) << 12 | (rgb >> 10 & 63) << 6 | (rgb >> 2 & 63) | (glow ? 1 << 18 : 0);
                byte v = known[key];
                return v != 0 ? v : known[key] = pal.Closest(rgb & 0xFCFCFC | 0x020202, house, glow);
            }
        }

        // ---------- INI values that are places on the picture ----------

        static readonly System.Text.RegularExpressions.Regex Pixels = new System.Text.RegularExpressions.Regex(@"^(\w*Anim(One|Two|Three|Four)?[XY]|PowerUp\d+Loc(XX|YY)|DamageFireOffset\d+|MuzzleFlash\d+|(Primary|Secondary|DeployedPrimary|DeployedSecondary)FirePixelOffset|[XY]DrawOffset)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
        static readonly System.Text.RegularExpressions.Regex Leptons = new System.Text.RegularExpressions.Regex(@"^(\w*FLH\d*|TurretOffset|DamageSmokeOffset|NaturalParticleSystemLocation|RefinerySmokeOffset\w+|\w*BarrelOffset\w*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>
        /// Moves offsets along with the picture. Pixels follow the size. Leptons are parts of a cell, and a cell is 48 pixels wide in TS and 60 in RA2:
        /// from RA2 to TS at 80% they stay as they are.
        /// </summary>
        public static void Offsets(IniSection s, IniSection original, double k, bool fromTs, bool toTs)
        {
            if (s == null) return;
            double lep = k * (fromTs ? 48 : 60) / (toTs ? 48 : 60);
            foreach (var p in s.Pairs.ToList())
            {
                double q = Pixels.IsMatch(p.Key) ? k : Leptons.IsMatch(p.Key) ? lep : 1;
                if (Math.Abs(q - 1) < .001 || original != null && original[p.Key] != p.Value) continue; // what the user typed stays
                var t = p.Value.Split(',').Select(x => { double d; return double.TryParse(x.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? Math.Round(d * q).ToString(System.Globalization.CultureInfo.InvariantCulture) : null; }).ToList();
                if (t.All(x => x != null)) s.Set(p.Key, string.Join(",", t));
            }
        }
    }

    /// <summary>A program that enlarges PNG files in a folder. The pictures of one file go to it on a few big sheets, so it starts only once.</summary>
    public class Enlarger
    {
        public int Factor = 2;
        public string Exe, Arguments; // {in} {out}
        public int TimeoutSeconds = 600;

        public IList<Pic> Enlarge(IList<Pic> pics)
        {
            const int gap = 8, max = 1600;
            var res = new Pic[pics.Count]; var place = new int[pics.Count, 3];
            var sheets = new List<List<int>>(); var size = new List<int[]>();
            int x = 0, y = 0, row = 0, wide = 0; List<int> cur = null;
            Action close = () => { if (cur != null) size.Add(new[] { wide, y + row }); };
            for (int i = 0; i < pics.Count; i++)
            {
                var p = pics[i]; if (p == null) continue;
                int w = p.W + gap * 2, h = p.H + gap * 2;
                if (cur != null && x > 0 && x + w > max) { x = 0; y += row; row = 0; }
                if (cur == null || y > 0 && y + h > max) { close(); cur = new List<int>(); sheets.Add(cur); x = y = row = wide = 0; }
                place[i, 0] = sheets.Count - 1; place[i, 1] = x; place[i, 2] = y; cur.Add(i);
                x += w; row = Math.Max(row, h); wide = Math.Max(wide, x);
            }
            close();
            if (sheets.Count == 0) return res;
            string dir = Path.Combine(Path.GetTempPath(), "ModBridge_" + Guid.NewGuid().ToString("N")), a = Path.Combine(dir, "in"), b = Path.Combine(dir, "out");
            Directory.CreateDirectory(a); Directory.CreateDirectory(b);
            try
            {
                for (int n = 0; n < sheets.Count; n++)
                {
                    var sh = new Pic(size[n][0], size[n][1]); for (int i = 0; i < sh.Px.Length; i++) sh.Px[i] = unchecked((int)0xFF808080);
                    // the rim repeats the edge, so nothing of a neighbour gets in
                    foreach (int i in sheets[n]) { var p = pics[i]; for (int v = -gap; v < p.H + gap; v++) for (int u = -gap; u < p.W + gap; u++) sh.Px[(place[i, 2] + gap + v) * sh.W + place[i, 1] + gap + u] = p.Px[Math.Max(0, Math.Min(p.H - 1, v)) * p.W + Math.Max(0, Math.Min(p.W - 1, u))]; }
                    File.WriteAllBytes(Path.Combine(a, n.ToString("000") + ".png"), Png.Write(sh));
                }
                Start(a, b);
                for (int n = 0; n < sheets.Count; n++)
                {
                    string f = Path.Combine(b, n.ToString("000") + ".png");
                    var big = File.Exists(f) ? Png.Read(File.ReadAllBytes(f)) : null;
                    if (big == null || big.W != size[n][0] * Factor || big.H != size[n][1] * Factor) throw new InvalidOperationException("The extra resizer gave no usable picture. Pick another one in Settings.");
                    foreach (int i in sheets[n]) res[i] = KeepColours(pics[i], big.Crop(new Box((place[i, 1] + gap) * Factor, (place[i, 2] + gap) * Factor, pics[i].W * Factor, pics[i].H * Factor)), Factor);
                }
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
            return res;
        }

        /// <summary>
        /// These programs shift colours, mostly of small pictures (grey becomes yellow). Every block of pixels in the big picture gets
        /// the average of the pixel it was made from again; the new detail inside stays.
        /// </summary>
        static Pic KeepColours(Pic was, Pic big, int n)
        {
            var off = new float[was.W * was.H * 3];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < was.H; y++) for (int x = 0; x < was.W; x++) for (int c = 0; c < 3; c++)
                {
                    int sum = 0; for (int v = 0; v < n; v++) for (int u = 0; u < n; u++) sum += big.Px[(y * n + v) * big.W + x * n + u] >> c * 8 & 255;
                    off[(y * was.W + x) * 3 + c] = (was.Px[y * was.W + x] >> c * 8 & 255) - sum / (float)(n * n);
                }
                for (int y = 0; y < big.H; y++) for (int x = 0; x < big.W; x++)
                {
                    float sx = (x + .5f) / n - .5f, sy = (y + .5f) / n - .5f; int x0 = (int)Math.Floor(sx), y0 = (int)Math.Floor(sy); float fx = sx - x0, fy = sy - y0;
                    int xa = Math.Max(0, x0), xb = Math.Min(was.W - 1, x0 + 1), ya = Math.Max(0, y0), yb = Math.Min(was.H - 1, y0 + 1), p = big.Px[y * big.W + x], r = unchecked((int)0xFF000000);
                    for (int c = 0; c < 3; c++)
                    {
                        float d = (off[(ya * was.W + xa) * 3 + c] * (1 - fx) + off[(ya * was.W + xb) * 3 + c] * fx) * (1 - fy) + (off[(yb * was.W + xa) * 3 + c] * (1 - fx) + off[(yb * was.W + xb) * 3 + c] * fx) * fy;
                        r |= Math.Max(0, Math.Min(255, (int)Math.Round((p >> c * 8 & 255) + d))) << c * 8;
                    }
                    big.Px[y * big.W + x] = r;
                }
            }
            return big;
        }

        void Start(string a, string b)
        {
            var i = new System.Diagnostics.ProcessStartInfo(Exe, Arguments.Replace("{in}", "\"" + a + "\"").Replace("{out}", "\"" + b + "\"")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(Exe) };
            using (var p = System.Diagnostics.Process.Start(i))
            {
                var log = new System.Text.StringBuilder();
                System.Diagnostics.DataReceivedEventHandler got = (s, e) => { if (e.Data != null) lock (log) if (log.Length < 4000) log.AppendLine(e.Data); };
                p.ErrorDataReceived += got; p.OutputDataReceived += got; p.BeginErrorReadLine(); p.BeginOutputReadLine();
                if (!p.WaitForExit(TimeoutSeconds * 1000)) { try { p.Kill(); } catch { } throw new InvalidOperationException("The extra resizer took too long. Pick another one in Settings."); }
                if (p.ExitCode != 0) throw new InvalidOperationException("The extra resizer did not work (code " + p.ExitCode + "). It may need a newer graphics driver.\n\n" + string.Join("\n", log.ToString().Split('\n').Reverse().Take(4).Reverse()));
            }
        }
    }

    /// <summary>Just enough PNG to talk to other programs.</summary>
    public static class Png
    {
        static readonly byte[] Sign = { 137, 80, 78, 71, 13, 10, 26, 10 };

        public static byte[] Write(Pic p)
        {
            var raw = new MemoryStream();
            using (var z = new DeflateStream(raw, CompressionLevel.Fastest, true))
            {
                var row = new byte[p.W * 4 + 1];
                for (int y = 0; y < p.H; y++) { for (int x = 0; x < p.W; x++) { int c = p.Px[y * p.W + x]; row[x * 4 + 1] = (byte)(c >> 16); row[x * 4 + 2] = (byte)(c >> 8); row[x * 4 + 3] = (byte)c; row[x * 4 + 4] = (byte)(c >> 24); } z.Write(row, 0, row.Length); }
            }
            uint a = 1, b = 0; // adler of the rows
            for (int y = 0; y < p.H; y++) { b = (b + a) % 65521; for (int x = 0; x < p.W; x++) { int c = p.Px[y * p.W + x]; foreach (int sh in new[] { 16, 8, 0, 24 }) { a = (a + (uint)((c >> sh) & 255)) % 65521; b = (b + a) % 65521; } } }
            var o = new MemoryStream(); o.Write(Sign, 0, 8);
            Action<string, byte[]> chunk = (t, d) => { var all = Text.Latin1.GetBytes(t).Concat(d).ToArray(); Big(o, (uint)d.Length); o.Write(all, 0, all.Length); Big(o, Crc32.Compute(all)); };
            var head = new MemoryStream(); Big(head, (uint)p.W); Big(head, (uint)p.H); head.Write(new byte[] { 8, 6, 0, 0, 0 }, 0, 5);
            chunk("IHDR", head.ToArray());
            var id = new MemoryStream(); id.WriteByte(0x78); id.WriteByte(1); raw.WriteTo(id); Big(id, b << 16 | a); chunk("IDAT", id.ToArray());
            chunk("IEND", new byte[0]);
            return o.ToArray();
        }

        static void Big(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static int Int(byte[] b, int p) => b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3];

        /// <summary>8 bits per channel, not interlaced. Null for anything else.</summary>
        public static Pic Read(byte[] b)
        {
            if (b == null || b.Length < 40 || !b.Take(8).SequenceEqual(Sign)) return null;
            int w = 0, h = 0, n = 0; var data = new MemoryStream(); byte[] pal = null;
            for (int p = 8; p + 12 <= b.Length;)
            {
                int len = Int(b, p); string t = Text.Latin1.GetString(b, p + 4, 4); if (len < 0 || p + 12L + len > b.Length) break;
                if (t == "IHDR") { w = Int(b, p + 8); h = Int(b, p + 12); int type = b[p + 17]; n = type == 0 ? 1 : type == 2 ? 3 : type == 3 ? 1 : type == 4 ? 2 : type == 6 ? 4 : 0; if (b[p + 16] != 8 || n == 0 || b[p + 20] != 0 || w <= 0 || h <= 0 || w > 32768 || h > 32768) return null; if (type == 3) pal = new byte[0]; }
                else if (t == "PLTE") { if (pal != null) pal = b.Skip(p + 8).Take(len).ToArray(); }
                else if (t == "IDAT") data.Write(b, p + 8, len);
                p += 12 + len;
            }
            if (w == 0 || data.Length < 3) return null;
            data.Position = 2;
            int line = w * n; var pr = new byte[line]; var cur = new byte[line]; var pic = new Pic(w, h);
            using (var z = new DeflateStream(data, CompressionMode.Decompress))
                for (int y = 0; y < h; y++)
                {
                    int f = z.ReadByte(), got = 0, g; if (f < 0) return null;
                    while (got < line && (g = z.Read(cur, got, line - got)) > 0) got += g;
                    if (got < line) return null;
                    for (int i = 0; i < line; i++)
                    {
                        int l = i >= n ? cur[i - n] : 0, u = pr[i], c = i >= n ? pr[i - n] : 0, add = 0;
                        if (f == 1) add = l; else if (f == 2) add = u; else if (f == 3) add = (l + u) / 2;
                        else if (f == 4) { int q = l + u - c, da = Math.Abs(q - l), db = Math.Abs(q - u), dc = Math.Abs(q - c); add = da <= db && da <= dc ? l : db <= dc ? u : c; }
                        cur[i] = (byte)(cur[i] + add);
                    }
                    for (int x = 0; x < w; x++)
                    {
                        int o = x * n, r, gg, bb, a = 255;
                        if (pal != null) { int k = cur[o] * 3; if (k + 2 >= pal.Length) return null; r = pal[k]; gg = pal[k + 1]; bb = pal[k + 2]; }
                        else if (n < 3) { r = gg = bb = cur[o]; if (n == 2) a = cur[o + 1]; } else { r = cur[o]; gg = cur[o + 1]; bb = cur[o + 2]; if (n == 4) a = cur[o + 3]; }
                        pic.Px[y * w + x] = a << 24 | r << 16 | gg << 8 | bb;
                    }
                    var sw = pr; pr = cur; cur = sw;
                }
            return pic;
        }
    }
}
