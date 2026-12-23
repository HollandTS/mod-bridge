using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModBridge
{
    public class MixEntry
    {
        public uint Id;
        public long Offset; // from the start of the mix body
        public uint Size;
        public string Name; // known name, if any
    }

    /// <summary>
    /// Reads Tiberian Sun / Red Alert 2 mix files (plain, encrypted, with checksum, or inside another mix).
    /// Only the index is kept in memory, so archives of many hundreds of MB are fine. The file is not kept open.
    /// </summary>
    public class MixFile
    {
        public readonly List<MixEntry> Entries = new List<MixEntry>();
        public readonly Dictionary<uint, MixEntry> ById = new Dictionary<uint, MixEntry>();
        public bool Encrypted;
        public string Path;          // file on disk (null when it is in memory)
        public string Label;         // "MIX\expand01.mix" or "tibsun.mix > conquer.mix"
        byte[] memory;
        long start, length, body;    // where this mix sits in the file

        public static MixFile Open(string path, string label = null)
        {
            using (var fs = OpenRead(path))
            {
                var m = new MixFile { Path = path, Label = label ?? System.IO.Path.GetFileName(path), start = 0, length = fs.Length };
                m.ReadIndex(fs);
                return m;
            }
        }

        public static MixFile FromBytes(byte[] data, string label)
        {
            var m = new MixFile { memory = data, Label = label, length = data.Length };
            using (var ms = new MemoryStream(data)) m.ReadIndex(ms);
            return m;
        }

        /// <summary>Opens an entry as a mix, or null if it is not one. Give the open stream when looking at many entries.</summary>
        public MixFile OpenNested(MixEntry e, Stream s)
        {
            if (e.Size < 10) return null;
            var m = new MixFile { Path = Path, memory = memory, start = start + body + e.Offset, length = e.Size };
            try
            {
                if (!m.CouldBeMix(s)) return null;
                m.ReadIndex(s);
                m.Label = Label + " > " + (e.Name ?? "#" + e.Id.ToString("X8"));
                return m;
            }
            catch { return null; }
        }

        static FileStream OpenRead(string p) => new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);

        public Stream OpenStream() => memory != null ? new MemoryStream(memory, false) : (Stream)OpenRead(Path);

        static byte[] ReadAt(Stream s, long pos, int count)
        {
            var b = new byte[count];
            s.Position = pos;
            int got = 0;
            while (got < count)
            {
                int n = s.Read(b, got, count - got);
                if (n <= 0) throw new InvalidDataException("Unexpected end of file");
                got += n;
            }
            return b;
        }

        bool CouldBeMix(Stream s)
        {
            var h = ReadAt(s, start, 10);
            uint flags = BitConverter.ToUInt32(h, 0);
            if (h[0] == 0 && h[1] == 0)
            {
                if ((flags & ~0x30000u) != 0) return false;
                if ((flags & 0x20000) != 0) return length > 92;
                int count = BitConverter.ToUInt16(h, 4);
                long size = BitConverter.ToUInt32(h, 6);
                long total = 10L + count * 12L + size;
                return count > 0 && (total == length || total + 20 == length);
            }
            int c = BitConverter.ToUInt16(h, 0);
            return 6L + c * 12L + BitConverter.ToUInt32(h, 2) == length;
        }

        void ReadIndex(Stream s)
        {
            if (length < 10) throw new InvalidDataException("Too small to be a mix file");
            var h = ReadAt(s, start, 10);
            int count; uint bodySize; byte[] index;
            if (h[0] != 0 || h[1] != 0)
            {
                count = BitConverter.ToUInt16(h, 0);
                bodySize = BitConverter.ToUInt32(h, 2);
                body = 6 + count * 12L;
                if (body > length) throw new InvalidDataException("Bad mix index");
                index = ReadAt(s, start + 6, count * 12);
            }
            else
            {
                uint flags = BitConverter.ToUInt32(h, 0);
                if ((flags & ~0x30000u) != 0) throw new InvalidDataException("Not a mix file");
                Encrypted = (flags & 0x20000) != 0;
                if (!Encrypted)
                {
                    count = BitConverter.ToUInt16(h, 4);
                    bodySize = BitConverter.ToUInt32(h, 6);
                    body = 10 + count * 12L;
                    if (body > length) throw new InvalidDataException("Bad mix index");
                    index = ReadAt(s, start + 10, count * 12);
                }
                else
                {
                    var bf = new Blowfish(WestwoodKey.DecryptKey(ReadAt(s, start + 4, 80)));
                    var head = ReadAt(s, start + 84, 8);
                    bf.Decrypt(head, 0, 8);
                    count = BitConverter.ToUInt16(head, 0);
                    bodySize = BitConverter.ToUInt32(head, 2);
                    int enc = (6 + count * 12 + 7) & ~7;
                    body = 84 + enc;
                    if (body > length) throw new InvalidDataException("Bad mix index");
                    var all = ReadAt(s, start + 84, enc);
                    bf.Decrypt(all, 0, enc);
                    index = new byte[count * 12];
                    Array.Copy(all, 6, index, 0, index.Length);
                }
            }
            for (int i = 0; i < count; i++)
            {
                var e = new MixEntry { Id = BitConverter.ToUInt32(index, i * 12), Offset = BitConverter.ToUInt32(index, i * 12 + 4), Size = BitConverter.ToUInt32(index, i * 12 + 8) };
                // Protected mods sometimes have broken entries; skip those, keep the rest.
                if (body + e.Offset + e.Size > length) continue;
                Entries.Add(e);
                ById[e.Id] = e;
            }
            if (Entries.Count == 0 && count > 0) throw new InvalidDataException("Every entry of this mix is out of range");
            ReadNames(s);
        }

        public byte[] Read(MixEntry e) { using (var s = OpenStream()) return Read(e, s); }
        public byte[] Read(MixEntry e, Stream s) => ReadAt(s, start + body + e.Offset, (int)e.Size);
        /// <summary>The first bytes of an entry, for looking at its header.</summary>
        public byte[] Peek(MixEntry e, int count, Stream s) => ReadAt(s, start + body + e.Offset, (int)Math.Min(count, e.Size));

        /// <summary>A piece of an entry, for big ones like audio.bag.</summary>
        public byte[] ReadPart(MixEntry e, long from, int count)
        {
            if (from < 0 || from + count > e.Size) throw new InvalidDataException("Outside the file");
            using (var s = OpenStream()) return ReadAt(s, start + body + e.Offset + from, count);
        }

        public MixEntry Find(string name) => ById.Get(MixId.Of(name));

        void ReadNames(Stream s)
        {
            var lmd = ById.Get(MixId.LocalMixDatabase);
            if (lmd == null) return;
            lmd.Name = "local mix database.dat";
            List<string> names = null;
            try { names = ParseLmd(Read(lmd, s)); } catch { }
            if (names == null) return;
            foreach (var n in names) { var e = ById.Get(MixId.Of(n)); if (e != null) e.Name = n; }
        }

        static List<string> ParseLmd(byte[] b)
        {
            if (b.Length < 52 || !Text.Latin1.GetString(b, 0, 24).StartsWith("XCC by Olaf")) return null;
            foreach (int at in new[] { 52, 48 })
            {
                int count = BitConverter.ToInt32(b, at - 4);
                if (count < 0 || count > 100000) continue;
                var list = new List<string>();
                int p = at;
                while (list.Count < count)
                {
                    int z = p < b.Length ? Array.IndexOf(b, (byte)0, p) : -1;
                    if (z <= p) break;
                    list.Add(Text.Latin1.GetString(b, p, z - p));
                    p = z + 1;
                }
                if (list.Count == count) return list;
            }
            return null;
        }

        /// <summary>Writes a plain mix the game can read, with an XCC name list so other tools show the names.</summary>
        public static byte[] Build(IDictionary<string, byte[]> files, IEnumerable<KeyValuePair<uint, byte[]>> unnamed, GameKind game, bool names = true)
        {
            var items = new Dictionary<uint, byte[]>();
            if (unnamed != null) foreach (var u in unnamed) if (u.Key != MixId.LocalMixDatabase) items[u.Key] = u.Value;
            foreach (var f in files) items[MixId.Of(f.Key)] = f.Value;
            if (items.Count > 65000) throw new InvalidDataException("Too many files for one mix");
            if (names)
            {
                var list = files.Keys.ToList();
                list.Add("local mix database.dat");
                items[MixId.LocalMixDatabase] = BuildLmd(list, game == GameKind.TiberianSun ? 2 : game == GameKind.RedAlert2 ? 5 : 6);
            }
            // the game looks entries up by id, sorted as signed numbers
            var sorted = items.OrderBy(i => (int)i.Key).ToList();
            long size = sorted.Sum(i => (long)i.Value.Length);
            if (size > uint.MaxValue) throw new InvalidDataException("The files are too big for one mix");
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(0u);
            w.Write((ushort)sorted.Count);
            w.Write((uint)size);
            uint off = 0;
            foreach (var i in sorted) { w.Write(i.Key); w.Write(off); w.Write((uint)i.Value.Length); off += (uint)i.Value.Length; }
            foreach (var i in sorted) w.Write(i.Value);
            w.Flush();
            return ms.ToArray();
        }

        static byte[] BuildLmd(List<string> names, int game)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            var id = new byte[32];
            var sig = Text.Latin1.GetBytes("XCC by Olaf van der Spek\x1a\x04\x17\x27\x10\x19\x80");
            Array.Copy(sig, id, sig.Length);
            w.Write(id);
            w.Write(0); w.Write(0); w.Write(0); // size (set below), type, version
            w.Write(game);
            w.Write(names.Count);
            foreach (var n in names) { w.Write(Text.Latin1.GetBytes(n)); w.Write((byte)0); }
            w.Flush();
            var b = ms.ToArray();
            BitConverter.GetBytes(b.Length).CopyTo(b, 32);
            return b;
        }
    }
}
