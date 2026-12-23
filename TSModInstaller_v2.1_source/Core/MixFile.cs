using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace TSModInstaller
{
    public static class Crc32
    {
        static readonly uint[] Table = MakeTable();
        static uint[] MakeTable()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }
        public static uint Compute(byte[] data)
        {
            uint c = 0xFFFFFFFFu;
            foreach (byte b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }
    }

    public static class MixId
    {
        /// <summary>File id used by Tiberian Sun and Red Alert 2 mix files.</summary>
        public static uint Of(string name)
        {
            var s = new StringBuilder(name.ToUpperInvariant());
            int l = s.Length;
            int a = l >> 2;
            if ((l & 3) != 0)
            {
                s.Append((char)(l - (a << 2)));
                int i = 3 - (l & 3);
                while (i-- > 0) s.Append(s[a << 2]);
            }
            return Crc32.Compute(Text.Latin1.GetBytes(s.ToString()));
        }

        public const uint LocalMixDatabase = 0x366E051F;
    }

    /// <summary>Standard Blowfish. The tables are the hex digits of pi, worked out at start-up.</summary>
    class Blowfish
    {
        static uint[] piWords;
        readonly uint[] P = new uint[18];
        readonly uint[,] S = new uint[4, 256];

        static uint[] PiWords()
        {
            if (piWords != null) return piWords;
            int words = 18 + 1024;
            int bits = words * 32 + 64;
            BigInteger one = BigInteger.One << bits;
            BigInteger pi = 16 * Atan(5, one) - 4 * Atan(239, one);
            BigInteger frac = pi - (3 * one);
            frac >>= 64; // drop guard bits
            var res = new uint[words];
            for (int i = 0; i < words; i++)
                res[i] = (uint)((frac >> ((words - 1 - i) * 32)) & 0xFFFFFFFF);
            piWords = res;
            return res;
        }

        static BigInteger Atan(int x, BigInteger one)
        {
            BigInteger x2 = x * x;
            BigInteger term = one / x;
            BigInteger sum = term;
            int n = 1;
            bool neg = true;
            while (!term.IsZero)
            {
                term /= x2;
                n += 2;
                BigInteger t = term / n;
                sum = neg ? sum - t : sum + t;
                neg = !neg;
            }
            return sum;
        }

        public Blowfish(byte[] key)
        {
            var w = PiWords();
            for (int i = 0; i < 18; i++) P[i] = w[i];
            for (int b = 0; b < 4; b++) for (int i = 0; i < 256; i++) S[b, i] = w[18 + b * 256 + i];
            int j = 0;
            for (int i = 0; i < 18; i++)
            {
                uint d = 0;
                for (int k = 0; k < 4; k++) { d = (d << 8) | key[j]; j = (j + 1) % key.Length; }
                P[i] ^= d;
            }
            uint l = 0, r = 0;
            for (int i = 0; i < 18; i += 2) { Enc(ref l, ref r); P[i] = l; P[i + 1] = r; }
            for (int b = 0; b < 4; b++)
                for (int i = 0; i < 256; i += 2) { Enc(ref l, ref r); S[b, i] = l; S[b, i + 1] = r; }
        }

        uint F(uint x) => ((S[0, x >> 24] + S[1, (x >> 16) & 0xFF]) ^ S[2, (x >> 8) & 0xFF]) + S[3, x & 0xFF];

        void Enc(ref uint l, ref uint r)
        {
            for (int i = 0; i < 16; i++) { l ^= P[i]; r ^= F(l); uint t = l; l = r; r = t; }
            { uint t = l; l = r; r = t; }
            r ^= P[16]; l ^= P[17];
        }

        void Dec(ref uint l, ref uint r)
        {
            for (int i = 17; i > 1; i--) { l ^= P[i]; r ^= F(l); uint t = l; l = r; r = t; }
            { uint t = l; l = r; r = t; }
            r ^= P[1]; l ^= P[0];
        }

        public void Decrypt(byte[] data, int offset, int length)
        {
            for (int i = offset; i + 8 <= offset + length; i += 8)
            {
                uint l = (uint)(data[i] << 24 | data[i + 1] << 16 | data[i + 2] << 8 | data[i + 3]);
                uint r = (uint)(data[i + 4] << 24 | data[i + 5] << 16 | data[i + 6] << 8 | data[i + 7]);
                Dec(ref l, ref r);
                data[i] = (byte)(l >> 24); data[i + 1] = (byte)(l >> 16); data[i + 2] = (byte)(l >> 8); data[i + 3] = (byte)l;
                data[i + 4] = (byte)(r >> 24); data[i + 5] = (byte)(r >> 16); data[i + 6] = (byte)(r >> 8); data[i + 7] = (byte)r;
            }
        }

        public static bool SelfTest()
        {
            // pi starts 3.243F6A88 85A308D3 ...
            var w = PiWords();
            return w[0] == 0x243F6A88 && w[1] == 0x85A308D3 && w[1041] == 0x3AC372E6;
        }
    }

    /// <summary>Westwood's public key, used to unlock the Blowfish key of encrypted mix files.</summary>
    static class WestwoodKey
    {
        const string PublicKey = "AihRvNoIbTn85FZRYNZRcT+i6KpU+maCsEqr3Q5q+LDB5tH7Tz2qQ38V";

        public static byte[] DecryptKey(byte[] keySource80)
        {
            byte[] der = Convert.FromBase64String(PublicKey);
            int len = der[1];
            var be = new byte[len];
            Array.Copy(der, 2, be, 0, len);
            Array.Reverse(be);
            var modBytes = new byte[len + 1];
            Array.Copy(be, modBytes, len);
            var n = new BigInteger(modBytes);
            var e = new BigInteger(65537);
            int bitLen = 0;
            for (var t = n; !t.IsZero; t >>= 1) bitLen++;
            int a = (bitLen - 1) / 8;
            var output = new List<byte>();
            int pos = 0;
            while (pos + a + 1 <= keySource80.Length)
            {
                var block = new byte[a + 2];
                Array.Copy(keySource80, pos, block, 0, a + 1);
                var m = BigInteger.ModPow(new BigInteger(block), e, n);
                var mb = m.ToByteArray();
                for (int i = 0; i < a; i++) output.Add(i < mb.Length ? mb[i] : (byte)0);
                pos += a + 1;
            }
            return output.Take(56).ToArray();
        }
    }

    public class MixEntry
    {
        public uint Id;
        public long Offset; // from start of the mix data
        public uint Size;
        public string Name; // known name, if any
    }

    /// <summary>Reads a Tiberian Sun / Red Alert 2 mix file (plain, encrypted or with checksum).</summary>
    public class MixFile
    {
        public readonly List<MixEntry> Entries = new List<MixEntry>();
        public bool Encrypted;
        public string Path;
        readonly byte[] data;     // when the mix sits in memory (a mix inside a mix)

        MixFile(byte[] data, string path) { this.data = data; Path = path; }

        public static MixFile Open(string path)
        {
            return Parse(File.ReadAllBytes(path), path);
        }

        public static MixFile TryParse(byte[] bytes, string label)
        {
            try { return Parse(bytes, label); } catch { return null; }
        }

        public static MixFile Parse(byte[] bytes, string label)
        {
            var mix = new MixFile(bytes, label);
            mix.ReadIndex();
            return mix;
        }

        long bodyStart;

        void ReadIndex()
        {
            if (data.Length < 10) throw new InvalidDataException("Too small to be a mix file");
            ushort first = BitConverter.ToUInt16(data, 0);
            int pos;
            int count;
            uint bodySize;
            byte[] index;
            if (first != 0)
            {
                // old Tiberian Dawn style
                count = first;
                bodySize = BitConverter.ToUInt32(data, 2);
                pos = 6;
                index = new byte[count * 12];
                Array.Copy(data, pos, index, 0, index.Length);
                bodyStart = pos + index.Length;
            }
            else
            {
                uint flags = BitConverter.ToUInt32(data, 0);
                if ((flags & ~0x30000u) != 0) throw new InvalidDataException("Unknown mix flags");
                Encrypted = (flags & 0x20000) != 0;
                if (!Encrypted)
                {
                    count = BitConverter.ToUInt16(data, 4);
                    bodySize = BitConverter.ToUInt32(data, 6);
                    index = new byte[count * 12];
                    if (10 + index.Length > data.Length) throw new InvalidDataException("Bad mix index");
                    Array.Copy(data, 10, index, 0, index.Length);
                    bodyStart = 10 + index.Length;
                }
                else
                {
                    var keySrc = new byte[80];
                    Array.Copy(data, 4, keySrc, 0, 80);
                    var bf = new Blowfish(WestwoodKey.DecryptKey(keySrc));
                    var head = new byte[8];
                    Array.Copy(data, 84, head, 0, 8);
                    bf.Decrypt(head, 0, 8);
                    count = BitConverter.ToUInt16(head, 0);
                    bodySize = BitConverter.ToUInt32(head, 2);
                    int encLen = (6 + count * 12 + 7) & ~7;
                    if (84 + encLen > data.Length) throw new InvalidDataException("Bad mix index");
                    var enc = new byte[encLen];
                    Array.Copy(data, 84, enc, 0, encLen);
                    bf.Decrypt(enc, 0, encLen);
                    index = new byte[count * 12];
                    Array.Copy(enc, 6, index, 0, index.Length);
                    bodyStart = 84 + encLen;
                }
            }
            if (bodyStart + bodySize > data.Length + 64) throw new InvalidDataException("Mix body too short");
            for (int i = 0; i < count; i++)
            {
                var e = new MixEntry
                {
                    Id = BitConverter.ToUInt32(index, i * 12),
                    Offset = BitConverter.ToUInt32(index, i * 12 + 4),
                    Size = BitConverter.ToUInt32(index, i * 12 + 8)
                };
                if (e.Offset + e.Size > bodySize || bodyStart + e.Offset + e.Size > data.Length)
                    throw new InvalidDataException("Mix entry out of range");
                Entries.Add(e);
            }
            ReadNames();
        }

        public byte[] Read(MixEntry e)
        {
            var b = new byte[e.Size];
            Array.Copy(data, bodyStart + e.Offset, b, 0, e.Size);
            return b;
        }

        public MixEntry Find(string name)
        {
            uint id = MixId.Of(name);
            return Entries.FirstOrDefault(e => e.Id == id);
        }

        public byte[] Read(string name)
        {
            var e = Find(name);
            return e == null ? null : Read(e);
        }

        /// <summary>Reads the names from XCC's "local mix database.dat", if the mix has one.</summary>
        void ReadNames()
        {
            var lmd = Entries.FirstOrDefault(e => e.Id == MixId.LocalMixDatabase);
            if (lmd == null) return;
            var names = ParseLmd(Read(lmd));
            if (names == null) return;
            var byId = new Dictionary<uint, string>();
            foreach (var n in names) byId[MixId.Of(n)] = n;
            foreach (var e in Entries) { string n; if (byId.TryGetValue(e.Id, out n)) e.Name = n; }
            lmd.Name = "local mix database.dat";
        }

        static List<string> ParseLmd(byte[] b)
        {
            if (b.Length < 52 || !Text.Latin1.GetString(b, 0, 24).StartsWith("XCC by Olaf")) return null;
            foreach (int start in new[] { 52, 48 })
            {
                int count = BitConverter.ToInt32(b, start - 4);
                if (count < 0 || count > 100000) continue;
                var list = new List<string>();
                int p = start;
                bool ok = true;
                for (int i = 0; i < count; i++)
                {
                    int z = Array.IndexOf(b, (byte)0, p);
                    if (z < 0) { ok = false; break; }
                    list.Add(Text.Latin1.GetString(b, p, z - p));
                    p = z + 1;
                }
                if (ok && list.All(n => n.Length > 0 && n.Length < 260)) return list;
            }
            return null;
        }

        /// <summary>Writes a plain (not encrypted) mix the game can read, with an XCC name list so tools show the names.</summary>
        public static byte[] Build(IDictionary<string, byte[]> files, IEnumerable<KeyValuePair<uint, byte[]>> unnamed = null, int xccGame = 2, bool names = true)
        {
            bool withNames = names;
            var items = new List<KeyValuePair<uint, byte[]>>();
            var nameList = new List<string>();
            foreach (var f in files)
            {
                items.Add(new KeyValuePair<uint, byte[]>(MixId.Of(f.Key), f.Value));
                nameList.Add(f.Key);
            }
            if (unnamed != null)
                foreach (var u in unnamed)
                    if (u.Key != MixId.LocalMixDatabase && !items.Any(i => i.Key == u.Key)) items.Add(u);
            if (withNames)
            {
                nameList.Add("local mix database.dat");
                items.Add(new KeyValuePair<uint, byte[]>(MixId.LocalMixDatabase, BuildLmd(nameList, xccGame)));
            }

            // the game looks entries up by id, sorted as signed numbers
            items.Sort((x, y) => ((int)x.Key).CompareTo((int)y.Key));
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            uint body = (uint)items.Sum(i => (long)i.Value.Length);
            w.Write(0u);
            w.Write((ushort)items.Count);
            w.Write(body);
            uint off = 0;
            foreach (var i in items) { w.Write(i.Key); w.Write(off); w.Write((uint)i.Value.Length); off += (uint)i.Value.Length; }
            foreach (var i in items) w.Write(i.Value);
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
            w.Write(0);    // size, set below
            w.Write(0);    // type: lmd
            w.Write(0);    // version
            w.Write(game); // 2 = Tiberian Sun
            w.Write(names.Count);
            foreach (var n in names) { w.Write(Text.Latin1.GetBytes(n)); w.Write((byte)0); }
            w.Flush();
            var b = ms.ToArray();
            BitConverter.GetBytes(b.Length).CopyTo(b, 32);
            return b;
        }

        public static bool SelfTest() => Blowfish.SelfTest() && MixId.Of("local mix database.dat") == MixId.LocalMixDatabase;
    }
}
