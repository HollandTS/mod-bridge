using System;
using System.Collections.Generic;
using System.Linq;

namespace ModBridge
{
    /// <summary>Where the parts of a voxel are in every animation frame (.hva).</summary>
    public class Hva
    {
        public int Frames, Sections;
        public readonly List<string> Names = new List<string>();
        float[] m;

        public static Hva Load(byte[] b)
        {
            if (b == null || b.Length < 24) return null;
            int f = BitConverter.ToInt32(b, 16), s = BitConverter.ToInt32(b, 20);
            if (f <= 0 || s <= 0 || f > 10000 || s > 1000 || 24L + s * 16L + (long)f * s * 48 > b.Length) return null;
            var h = new Hva { Frames = f, Sections = s, m = new float[f * s * 12] };
            for (int i = 0; i < s; i++) h.Names.Add(Text.Fixed(b, 24 + i * 16, 16));
            Buffer.BlockCopy(b, 24 + s * 16, h.m, 0, h.m.Length * 4);
            return h;
        }

        public float[] Matrix(int frame, int section)
        {
            var r = new float[12];
            Array.Copy(m, (frame % Frames * Sections + section) * 12, r, 0, 12);
            return r;
        }
    }

    /// <summary>Voxel models (.vxl) of Tiberian Sun and Red Alert 2.</summary>
    public class Vxl
    {
        public class Section
        {
            public string Name;
            public float Scale;
            public float[] Min = new float[3], Max = new float[3], Transform = new float[12];
            public int SizeX, SizeY, SizeZ, NormalType;
            public byte[] Voxels; // x, y, z, colour, normal
            internal List<int> ValuePos = new List<int>(); // where colour+normal are in the file
        }
        public readonly List<Section> Sections = new List<Section>();
        byte[] data;

        public static bool LooksLike(byte[] b) => b != null && b.Length >= 16 && Text.Latin1.GetString(b, 0, 15) == "Voxel Animation";

        public static Vxl Load(byte[] b)
        {
            if (!LooksLike(b) || b.Length < 802) return null;
            int count = BitConverter.ToInt32(b, 20), bodySize = BitConverter.ToInt32(b, 28);
            if (count <= 0 || count > 1000) return null;
            int body = 802 + count * 28;
            var v = new Vxl { data = b };
            for (int i = 0; i < count; i++)
            {
                int t = body + bodySize + i * 92;
                if (t < 0 || t + 92 > b.Length) return null;
                var s = new Section { Name = Text.Fixed(b, 802 + i * 28, 16), Scale = BitConverter.ToSingle(b, t + 12), SizeX = b[t + 88], SizeY = b[t + 89], SizeZ = b[t + 90], NormalType = b[t + 91] };
                Buffer.BlockCopy(b, t + 16, s.Transform, 0, 48);
                Buffer.BlockCopy(b, t + 64, s.Min, 0, 12);
                Buffer.BlockCopy(b, t + 76, s.Max, 0, 12);
                int starts = body + BitConverter.ToInt32(b, t), spans = body + BitConverter.ToInt32(b, t + 8);
                var vox = new List<byte>();
                for (int y = 0; y < s.SizeY; y++)
                    for (int x = 0; x < s.SizeX; x++)
                    {
                        int at = starts + (y * s.SizeX + x) * 4;
                        if (at < 0 || at + 4 > b.Length) return null;
                        int o = BitConverter.ToInt32(b, at);
                        if (o < 0) continue;
                        int p = spans + o, z = 0;
                        while (z < s.SizeZ && p >= 0 && p + 1 < b.Length)
                        {
                            z += b[p++];
                            int n = b[p++];
                            for (int k = 0; k < n && p + 1 < b.Length; k++, z++, p += 2)
                            {
                                vox.Add((byte)x); vox.Add((byte)y); vox.Add((byte)z); vox.Add(b[p]); vox.Add(b[p + 1]);
                                s.ValuePos.Add(p);
                            }
                            p++; // the count again
                        }
                    }
                s.Voxels = vox.ToArray();
                v.Sections.Add(s);
            }
            return v;
        }

        /// <summary>The same model for another game: colours by table, and normals of that game's kind (2 = TS, 4 = RA2).</summary>
        public byte[] Convert(byte[] map, int normalType)
        {
            var r = (byte[])data.Clone();
            int tail = 802 + Sections.Count * 28 + BitConverter.ToInt32(data, 28);
            for (int i = 0; i < Sections.Count; i++)
            {
                var s = Sections[i];
                byte[] nm = null;
                if (normalType != 0 && s.NormalType != normalType) { nm = NormalMap(s.NormalType, normalType); r[tail + i * 92 + 91] = (byte)normalType; }
                foreach (int p in s.ValuePos)
                {
                    if (map != null) r[p] = map[data[p]];
                    if (nm != null) r[p + 1] = nm[data[p + 1]];
                }
            }
            return r;
        }

        /// <summary>The same model, drawn bigger or smaller. The voxels stay as they are; the box they fill changes, and the factor for moving parts with it.</summary>
        public static byte[] Resize(byte[] file, double k)
        {
            var v = Load(file); if (v == null) return file;
            var r = (byte[])file.Clone(); int tail = 802 + v.Sections.Count * 28 + BitConverter.ToInt32(file, 28);
            for (int i = 0; i < v.Sections.Count; i++)
                foreach (int at in new[] { 12, 64, 68, 72, 76, 80, 84 }) BitConverter.GetBytes((float)(BitConverter.ToSingle(file, tail + i * 92 + at) * k)).CopyTo(r, tail + i * 92 + at);
            return r;
        }

        static byte[] NormalMap(int from, int to)
        {
            float[] a = VoxelNormals.Table(from), b = VoxelNormals.Table(to);
            var r = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                int k = Math.Min(i, a.Length / 3 - 1) * 3;
                float best = -9;
                for (int j = 0; j < b.Length / 3; j++)
                {
                    float d = a[k] * b[j * 3] + a[k + 1] * b[j * 3 + 1] + a[k + 2] * b[j * 3 + 2];
                    if (d > best) { best = d; r[i] = (byte)j; }
                }
            }
            return r;
        }
    }

    /// <summary>One model of a drawing: a body, a turret or a barrel, with its own turn and place.</summary>
    public class VoxelPart
    {
        public Vxl Vxl;
        public Hva Hva;
        public double Turn;       // extra turn in degrees (turret)
        public double Forward;    // TurretOffset in voxel units
        public string Name;
    }

    /// <summary>Draws voxels the way the game looks at them: from above, turned by any angle.</summary>
    public static class VoxelRenderer
    {
        struct P { public float X, Y, Z; public int Color; }

        static List<P> Points(IList<VoxelPart> parts, double degrees, int frame, Palette pal, double tilt)
        {
            var list = new List<P>();
            // light from the upper left, a bit from the front
            double lx = -0.45, ly = -0.35, lz = 0.82;
            foreach (var part in parts)
            {
                double a = (degrees + part.Turn) * Math.PI / 180, ca = Math.Cos(a), sa = Math.Sin(a);
                double sb = Math.Sin(tilt), cb = Math.Cos(tilt);
                for (int si = 0; si < part.Vxl.Sections.Count; si++)
                {
                    var s = part.Vxl.Sections[si];
                    float[] m = part.Hva != null && si < part.Hva.Sections ? part.Hva.Matrix(frame, si) : new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };
                    float k = s.Scale == 0 ? 1 : s.Scale;
                    float ux = (s.Max[0] - s.Min[0]) / Math.Max(1, s.SizeX), uy = (s.Max[1] - s.Min[1]) / Math.Max(1, s.SizeY), uz = (s.Max[2] - s.Min[2]) / Math.Max(1, s.SizeZ);
                    var nt = VoxelNormals.Table(s.NormalType);
                    var v = s.Voxels;
                    for (int i = 0; i + 4 < v.Length; i += 5)
                    {
                        float x = s.Min[0] + (v[i] + .5f) * ux, y = s.Min[1] + (v[i + 1] + .5f) * uy, z = s.Min[2] + (v[i + 2] + .5f) * uz;
                        double wx = m[0] * x + m[1] * y + m[2] * z + m[3] * k + part.Forward, wy = m[4] * x + m[5] * y + m[6] * z + m[7] * k, wz = m[8] * x + m[9] * y + m[10] * z + m[11] * k;
                        double rx = wx * ca - wy * sa, ry = wx * sa + wy * ca;
                        int n = Math.Min(v[i + 4], (byte)(nt.Length / 3 - 1)) * 3;
                        double nx = m[0] * nt[n] + m[1] * nt[n + 1] + m[2] * nt[n + 2], ny = m[4] * nt[n] + m[5] * nt[n + 1] + m[6] * nt[n + 2], nz = m[8] * nt[n] + m[9] * nt[n + 1] + m[10] * nt[n + 2];
                        double tx = nx * ca - ny * sa, ty = -(nx * sa + ny * ca);
                        double light = 0.62 + 0.62 * Math.Max(0, tx * lx + ty * ly + nz * lz);
                        int c = pal.Colors[v[i + 3]];
                        int r = Math.Min(255, (int)(((c >> 16) & 255) * light)), g = Math.Min(255, (int)(((c >> 8) & 255) * light)), b = Math.Min(255, (int)((c & 255) * light));
                        list.Add(new P { X = (float)rx, Y = (float)(-ry * sb - wz * cb), Z = (float)(-ry * cb + wz * sb), Color = unchecked((int)0xFF000000) | r << 16 | g << 8 | b });
                    }
                }
            }
            return list;
        }

        /// <summary>How far any voxel gets from the middle, in any direction and any frame. Use it to keep the zoom still.</summary>
        public static double Radius(IList<VoxelPart> parts)
        {
            double r = 1;
            foreach (var part in parts)
                for (int si = 0; si < part.Vxl.Sections.Count; si++)
                {
                    var s = part.Vxl.Sections[si];
                    int frames = part.Hva != null && si < part.Hva.Sections ? part.Hva.Frames : 1;
                    for (int f = 0; f < frames; f++)
                    {
                        float[] m = part.Hva != null && si < part.Hva.Sections ? part.Hva.Matrix(f, si) : new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };
                        for (int c = 0; c < 8; c++)
                        {
                            float x = (c & 1) == 0 ? s.Min[0] : s.Max[0], y = (c & 2) == 0 ? s.Min[1] : s.Max[1], z = (c & 4) == 0 ? s.Min[2] : s.Max[2];
                            double wx = m[0] * x + m[1] * y + m[2] * z + m[3] * s.Scale + part.Forward, wy = m[4] * x + m[5] * y + m[6] * z + m[7] * s.Scale, wz = m[8] * x + m[9] * y + m[10] * z + m[11] * s.Scale;
                            double d = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                            if (d < 4000) r = Math.Max(r, d);
                        }
                    }
                }
            return r;
        }

        /// <param name="degrees">Turn around the up axis; 0 looks to the right.</param>
        /// <param name="scale">Pixels per voxel unit; 0 makes it fit.</param>
        public static Pic Render(IList<VoxelPart> parts, Palette pal, int width, int height, double degrees, int frame = 0, double scale = 0, double tilt = Math.PI / 6)
        {
            // drawn double size, then made smaller, for smooth edges
            const int ss = 2;
            int w = width * ss, h = height * ss;
            var pts = Points(parts, degrees, frame, pal, tilt);
            var pic = new Pic(width, height);
            if (pts.Count == 0) return pic;
            float minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
            double cx = 0, cy = 0;
            if (scale <= 0)
            {
                scale = Math.Min(width * 0.92 / (maxX - minX + 1), height * 0.92 / (maxY - minY + 1));
                cx = (minX + maxX) / 2; cy = (minY + maxY) / 2;
            }
            double sc = scale * ss;
            int dot = Math.Max(1, (int)Math.Ceiling(sc * 1.25));
            var big = new int[w * h];
            var depth = new float[w * h];
            for (int i = 0; i < depth.Length; i++) depth[i] = float.MinValue;
            foreach (var p in pts)
            {
                int px = (int)Math.Floor((p.X - cx) * sc + w / 2.0 - dot / 2.0), py = (int)Math.Floor((p.Y - cy) * sc + h / 2.0 - dot / 2.0);
                for (int y = Math.Max(0, py); y < py + dot && y < h; y++)
                    for (int x = Math.Max(0, px); x < px + dot && x < w; x++)
                        if (p.Z > depth[y * w + x]) { depth[y * w + x] = p.Z; big[y * w + x] = p.Color; }
            }
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int a = 0, r = 0, g = 0, b = 0;
                    for (int k = 0; k < ss * ss; k++)
                    {
                        int c = big[(y * ss + k / ss) * w + x * ss + k % ss];
                        if (c == 0) continue;
                        a++; r += (c >> 16) & 255; g += (c >> 8) & 255; b += c & 255;
                    }
                    if (a > 0) pic.Px[y * width + x] = (a * 255 / (ss * ss)) << 24 | (r / a) << 16 | (g / a) << 8 | (b / a);
                }
            return pic;
        }
    }
}
