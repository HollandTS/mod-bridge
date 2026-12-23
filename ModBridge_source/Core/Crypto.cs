using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace ModBridge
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
}
