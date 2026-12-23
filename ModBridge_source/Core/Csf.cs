using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ModBridge
{
    /// <summary>The string table of RA2 and YR (ra2.csf, ra2md.csf): the names shown in the game.</summary>
    public class Csf
    {
        class Entry { public string Label, Text, Extra; public List<string> More; }
        readonly Dictionary<string, Entry> map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        readonly List<Entry> list = new List<Entry>();
        int version = 3, language;

        public int Count => list.Count;
        public bool Has(string label) => label != null && map.ContainsKey(label);
        public string this[string label] => label == null ? null : map.Get(label)?.Text;

        public static Csf Load(byte[] b)
        {
            if (b == null || b.Length < 24 || BitConverter.ToUInt32(b, 0) != 0x43534620) return null;
            var c = new Csf { version = BitConverter.ToInt32(b, 4), language = BitConverter.ToInt32(b, 20) };
            int p = 24, labels = BitConverter.ToInt32(b, 8);
            try
            {
                for (int i = 0; i < labels && p + 12 <= b.Length; i++)
                {
                    if (BitConverter.ToUInt32(b, p) != 0x4C424C20) { p++; i--; continue; }
                    int n = BitConverter.ToInt32(b, p + 4), len = BitConverter.ToInt32(b, p + 8);
                    p += 12;
                    var e = new Entry { Label = Text.Latin1.GetString(b, p, len), Text = "" };
                    p += len;
                    for (int k = 0; k < n; k++)
                    {
                        bool extra = BitConverter.ToUInt32(b, p) == 0x53545257;
                        int chars = BitConverter.ToInt32(b, p + 4);
                        p += 8;
                        var u = new byte[chars * 2];
                        for (int j = 0; j < u.Length; j++) u[j] = (byte)~b[p + j];
                        p += u.Length;
                        string s = Encoding.Unicode.GetString(u), ex = null;
                        if (extra) { int el = BitConverter.ToInt32(b, p); ex = Text.Latin1.GetString(b, p + 4, el); p += 4 + el; }
                        if (k == 0) { e.Text = s; e.Extra = ex; } else (e.More ?? (e.More = new List<string>())).Add(s);
                    }
                    if (!map_Add(c, e)) c.map[e.Label] = e;
                }
            }
            catch (ArgumentException) { } // cut off file: keep what was read
            return c;
        }

        static bool map_Add(Csf c, Entry e)
        {
            if (c.map.ContainsKey(e.Label)) { c.list.Remove(c.map[e.Label]); c.list.Add(e); return false; }
            c.map[e.Label] = e; c.list.Add(e);
            return true;
        }

        public void Set(string label, string text)
        {
            var e = map.Get(label);
            if (e != null) e.Text = text;
            else map_Add(this, new Entry { Label = label, Text = text });
        }

        public void Remove(string label) { var e = map.Get(label); if (e != null) { map.Remove(label); list.Remove(e); } }

        public byte[] ToBytes()
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(0x43534620); w.Write(version); w.Write(list.Count); w.Write(list.Sum(e => 1 + (e.More?.Count ?? 0))); w.Write(0); w.Write(language);
            foreach (var e in list)
            {
                w.Write(0x4C424C20); w.Write(1 + (e.More?.Count ?? 0)); w.Write(e.Label.Length); w.Write(Text.Latin1.GetBytes(e.Label));
                Put(w, e.Text, e.Extra);
                if (e.More != null) foreach (var m in e.More) Put(w, m, null);
            }
            return ms.ToArray();
        }

        static void Put(BinaryWriter w, string s, string extra)
        {
            w.Write(extra != null ? 0x53545257 : 0x53545220);
            var u = Encoding.Unicode.GetBytes(s ?? "");
            w.Write(u.Length / 2);
            for (int i = 0; i < u.Length; i++) u[i] = (byte)~u[i];
            w.Write(u);
            if (extra != null) { w.Write(extra.Length); w.Write(Text.Latin1.GetBytes(extra)); }
        }

        /// <summary>The name of the string table file of a game.</summary>
        public static string FileFor(Game g) => "ra2" + (g.Kind == GameKind.YurisRevenge ? g.Suffix : "") + ".csf";

        /// <summary>All strings of a game, with the extra tables of Ares (stringtable00.csf ...) on top.</summary>
        public static Csf Of(Game g)
        {
            var c = Load(g.Read(FileFor(g))) ?? Load(g.Read("ra2md.csf")) ?? Load(g.Read("ra2.csf")) ?? new Csf();
            for (int i = 0; i < 100; i++)
            {
                var x = Load(g.Read("stringtable" + i.ToString("00") + ".csf"));
                if (x != null) foreach (var e in x.list) c.Set(e.Label, e.Text);
            }
            return c;
        }
    }
}
