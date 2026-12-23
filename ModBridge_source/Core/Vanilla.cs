using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace ModBridge
{
    public enum Origin { Vanilla, Changed, Unique }

    /// <summary>
    /// Knows every file and INI line of the original games, as fingerprints only (no game content is stored here).
    /// That is how the tool sees what a mod added or changed.
    /// </summary>
    public class Vanilla
    {
        public GameKind Kind;
        readonly Dictionary<uint, uint> files = new Dictionary<uint, uint>();   // file id -> crc
        readonly Dictionary<uint, uint> keys = new Dictionary<uint, uint>();    // role|section|key -> value

        // what the free TS client (CnCNet) changed: also counts as "not from a mod"
        readonly HashSet<uint> alsoFiles = new HashSet<uint>(), alsoKeys = new HashSet<uint>();
        static uint Pair(uint a, uint b) { uint h = a * 2654435761u ^ b; h ^= h >> 16; h *= 0x7FEB352D; return h ^ (h >> 15); }

        static Dictionary<GameKind, Vanilla> all;
        public static Vanilla For(GameKind k)
        {
            if (all == null)
            {
                all = new Dictionary<GameKind, Vanilla>();
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("vanilla.bin"))
                    if (s != null)
                        using (var r = new BinaryReader(new GZipStream(s, CompressionMode.Decompress)))
                        {
                            int n = r.ReadInt32();
                            for (int i = 0; i < n; i++)
                            {
                                var v = new Vanilla { Kind = (GameKind)r.ReadInt32() };
                                ReadMap(r, v.files); ReadMap(r, v.keys);
                                foreach (var set in new[] { v.alsoFiles, v.alsoKeys }) { int c = r.ReadInt32(); while (c-- > 0) set.Add(r.ReadUInt32()); }
                                all[v.Kind] = v;
                            }
                        }
            }
            Vanilla res;
            return all.TryGetValue(k, out res) ? res : new Vanilla { Kind = k };
        }

        static void ReadMap(BinaryReader r, Dictionary<uint, uint> d)
        {
            int n = r.ReadInt32();
            var a = r.ReadBytes(n * 4); var b = r.ReadBytes(n * 4);
            for (int i = 0; i < n; i++) d[BitConverter.ToUInt32(a, i * 4)] = BitConverter.ToUInt32(b, i * 4);
        }

        static uint Hash(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) { h ^= char.ToLowerInvariant(c); h *= 16777619; }
            h ^= h >> 15; h *= 0x85EBCA6B; h ^= h >> 13;
            return h;
        }

        static string Norm(string v) => v.IndexOf(',') < 0 ? v.Trim() : string.Join(",", v.Split(',').Select(x => x.Trim()));
        static string RoleKey(IniRole role, string theater) => role == IniRole.Theater ? "t" + theater : role.ToString();

        // ---------- questions ----------

        readonly Dictionary<GameFile, uint> crcs = new Dictionary<GameFile, uint>();

        public bool HasFile(string name) => files.ContainsKey(MixId.Of(name));
        public int FileCount => files.Count;

        public Origin FileOrigin(GameFile f)
        {
            uint crc, id = f.Id != 0 ? f.Id : MixId.Of(f.Name);
            bool known = files.TryGetValue(id, out crc);
            if (!known && alsoFiles.Count == 0) return Origin.Unique;
            uint now;
            lock (crcs) if (!crcs.TryGetValue(f, out now)) { try { now = Crc32.Compute(f.Read()); } catch { return Origin.Changed; } crcs[f] = now; }
            return known && now == crc || alsoFiles.Contains(Pair(id, now)) ? Origin.Vanilla : known ? Origin.Changed : Origin.Unique;
        }

        public bool HasSection(IniRole role, string theater, string section) => keys.ContainsKey(Hash(RoleKey(role, theater) + "|" + section));

        /// <summary>How an entry compares to the original game; the keys that differ go in the list.</summary>
        public Origin SectionOrigin(IniRole role, string theater, IniSection s, List<string> changed = null)
        {
            string at = RoleKey(role, theater) + "|" + s.Name;
            uint v, sec = Hash(at);
            if (!keys.TryGetValue(sec, out v))
            {
                if (!alsoKeys.Contains(Pair(sec, 0))) return Origin.Unique;
                v = uint.MaxValue;
            }
            bool same = true;
            int found = 0;
            foreach (var p in s.Pairs)
            {
                uint val, k = Hash(at + "|" + p.Key), x = Hash(Norm(p.Value));
                if (keys.TryGetValue(k, out val)) { found++; if (val == x) continue; }
                if (alsoKeys.Contains(Pair(k, x))) continue;
                same = false;
                changed?.Add(p.Key);
            }
            return same && (found == v || alsoKeys.Contains(Pair(sec, (uint)s.Count + 1))) ? Origin.Vanilla : Origin.Changed;
        }

        public bool KeyIsVanilla(IniRole role, string theater, string section, string key, string value)
        {
            uint v;
            return keys.TryGetValue(Hash(RoleKey(role, theater) + "|" + section + "|" + key), out v) && v == Hash(Norm(value));
        }

        // sounds in audio.bag have no file of their own
        static string BagName(string sound) => "bag:" + sound;
        public bool HasBagSound(string name) => files.ContainsKey(MixId.Of(BagName(name)));
        public Origin BagOrigin(string name, int size)
        {
            uint s;
            return !files.TryGetValue(MixId.Of(BagName(name)), out s) ? Origin.Unique : s == (uint)size ? Origin.Vanilla : Origin.Changed;
        }

        // ---------- making the data (only from original game files) ----------

        public static Vanilla Make(GameKind kind, IEnumerable<string> mixPaths)
        {
            return Make(Game.FromMixes(kind, mixPaths));
        }

        static Vanilla Make(Game g)
        {
            var v = new Vanilla { Kind = g.Kind };
            foreach (var f in g.AllFiles) if (f.Id != MixId.LocalMixDatabase && f.Size < 20000000 && f.Path == null) v.files[f.Id] = Crc32.Compute(f.Read());
            foreach (var e in new SoundBank(g).BagEntries) v.files[MixId.Of(BagName(e.Name))] = (uint)e.Size;
            foreach (IniRole role in new[] { IniRole.Rules, IniRole.Art, IniRole.Sound, IniRole.Eva, IniRole.Theme }) v.Add(g.Set(role), null);
            foreach (var t in g.Theaters) v.Add(g.TheaterIni(t.Id), t.Id);
            return v;
        }

        /// <summary>Adds what most copies of a freely shared client have in common.</summary>
        public void AddClient(IEnumerable<string> folders, int atLeast)
        {
            var f = new Dictionary<uint, int>(); var k = new Dictionary<uint, int>();
            foreach (var dir in folders)
            {
                var g = Game.Open(dir);
                var v = Make(g);
                foreach (var x in v.files) if (!files.ContainsKey(x.Key) || files[x.Key] != x.Value) Count(f, Pair(x.Key, x.Value));
                foreach (var x in v.keys) if (!keys.ContainsKey(x.Key) || keys[x.Key] != x.Value) Count(k, Pair(x.Key, x.Value));
                foreach (var x in v.sections) { Count(k, Pair(x.Key, x.Value + 1)); if (!keys.ContainsKey(x.Key)) Count(k, Pair(x.Key, 0)); }
            }
            alsoFiles.UnionWith(f.Where(x => x.Value >= atLeast).Select(x => x.Key));
            alsoKeys.UnionWith(k.Where(x => x.Value >= atLeast).Select(x => x.Key));
        }
        readonly Dictionary<uint, uint> sections = new Dictionary<uint, uint>();
        static void Count(Dictionary<uint, int> d, uint k) { int n; d.TryGetValue(k, out n); d[k] = n + 1; }

        void Add(IniSet s, string theater)
        {
            foreach (var n in s.View.Names)
            {
                var sec = s.View[n];
                string at = RoleKey(s.Role, theater) + "|" + n;
                keys[Hash(at)] = sections[Hash(at)] = (uint)sec.Count;
                foreach (var p in sec.Pairs) keys[Hash(at + "|" + p.Key)] = Hash(Norm(p.Value));
            }
        }

        public static void Save(string path, params Vanilla[] list)
        {
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(new GZipStream(fs, CompressionLevel.Optimal)))
            {
                w.Write(list.Length);
                foreach (var v in list)
                {
                    w.Write((int)v.Kind);
                    foreach (var d in new[] { v.files, v.keys })
                    {
                        var o = d.OrderBy(x => x.Key).ToList();
                        w.Write(o.Count);
                        foreach (var x in o) w.Write(x.Key);
                        foreach (var x in o) w.Write(x.Value);
                    }
                    foreach (var set in new[] { v.alsoFiles, v.alsoKeys }) { w.Write(set.Count); foreach (var x in set.OrderBy(x => x)) w.Write(x); }
                }
            }
        }

        public override string ToString() => Kind + ": " + files.Count + " files, " + keys.Count + " INI lines, client adds " + alsoFiles.Count + " / " + alsoKeys.Count;
    }
}
