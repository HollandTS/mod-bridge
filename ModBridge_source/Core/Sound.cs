using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModBridge
{


    /// <summary>
    /// Westwood .AUD (Tiberian Sun / RA). Writes 16-bit mono IMA ADPCM (codec 99),
    /// 1024 samples per chunk, the layout of the game's own voice files.
    /// Reads codec 99 (IMA ADPCM), codec 1 (Westwood ADPCM) and PCM.
    /// </summary>
    public static class AudFile
    {
        const uint ChunkMagic = 0x0000DEAF;
        public const int SamplesPerChunk = 1024;

        static readonly int[] IndexAdjust = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
        internal static readonly int[] StepTable =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66,
            73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449,
            494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272,
            2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442,
            11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
        };
        static readonly int[] Ws2Bit = { -2, -1, 0, 1 };
        static readonly int[] Ws4Bit = { -9, -8, -6, -5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 8 };

        public class Info
        {
            public int Rate, Channels, Bits, Compression, Samples;
            public double Seconds => Rate == 0 ? 0 : (double)Samples / Rate;
        }

        public static Info ReadInfo(byte[] data)
        {
            if (data == null || data.Length < 12) return null;
            int rate = BitConverter.ToUInt16(data, 0);
            int uncomp = BitConverter.ToInt32(data, 6);
            int flags = data[10], comp = data[11];
            if (rate == 0 || (comp != 0 && comp != 1 && comp != 99)) return null;
            int ch = (flags & 1) != 0 ? 2 : 1, bits = (flags & 2) != 0 ? 16 : 8;
            return new Info { Rate = rate, Channels = ch, Bits = bits, Compression = comp, Samples = uncomp / (ch * bits / 8) };
        }

        /// <summary>Encodes mono 16-bit PCM into a complete AUD file.</summary>
        public static byte[] Encode(short[] pcm, int sampleRate)
        {
            // Keep every chunk a whole number of bytes (two samples per byte).
            if ((pcm.Length & 1) != 0) { Array.Resize(ref pcm, pcm.Length + 1); }
            using var body = new MemoryStream();
            var bw = new BinaryWriter(body);
            int predicted = 0, index = 0;
            for (int start = 0; start < pcm.Length; start += SamplesPerChunk)
            {
                int n = Math.Min(SamplesPerChunk, pcm.Length - start);
                var comp = new byte[(n + 1) / 2];
                for (int i = 0; i < n; i++)
                {
                    int code = EncodeSample(pcm[start + i], ref predicted, ref index);
                    if ((i & 1) == 0) comp[i >> 1] = (byte)code;
                    else comp[i >> 1] |= (byte)(code << 4);
                }
                bw.Write((ushort)comp.Length);
                bw.Write((ushort)(n * 2));
                bw.Write(ChunkMagic);
                bw.Write(comp);
            }
            bw.Flush();
            using var outMs = new MemoryStream();
            var ow = new BinaryWriter(outMs);
            ow.Write((ushort)sampleRate);
            ow.Write((int)body.Length);
            ow.Write(pcm.Length * 2);
            ow.Write((byte)2);    // 16-bit, mono
            ow.Write((byte)99);   // IMA ADPCM
            ow.Write(body.ToArray());
            ow.Flush();
            return outMs.ToArray();
        }

        static int EncodeSample(short sample, ref int predicted, ref int index)
        {
            int step = StepTable[index];
            int diff = sample - predicted;
            int code = 0;
            if (diff < 0) { code = 8; diff = -diff; }
            int delta = step >> 3;
            if (diff >= step) { code |= 4; diff -= step; delta += step; }
            if (diff >= step >> 1) { code |= 2; diff -= step >> 1; delta += step >> 1; }
            if (diff >= step >> 2) { code |= 1; delta += step >> 2; }
            // Mirror the decoder exactly so encoder and decoder never drift apart.
            predicted += (code & 8) != 0 ? -delta : delta;
            predicted = Snd.Clamp(predicted, -32768, 32767);
            index = Snd.Clamp(index + IndexAdjust[code], 0, 88);
            return code;
        }

        /// <summary>Decodes an AUD file to mono float samples (-1..1). Stereo files are mixed down.</summary>
        public static float[] Decode(byte[] data, out int sampleRate)
        {
            var info = ReadInfo(data) ?? throw new InvalidDataException("Not an AUD file");
            sampleRate = info.Rate > 20000 && info.Rate < 24000 ? 22050 : info.Rate;
            int size = BitConverter.ToInt32(data, 2);
            var samples = new List<short>(Math.Max(info.Samples, 1024));
            int p = 12, end = Math.Min(data.Length, 12 + size);

            if (info.Compression == 0)
            {
                AppendRaw(data, p, end - p, info, samples);
            }
            else
            {
                int[] pred = new int[2], idx = new int[2];
                while (p + 8 <= end)
                {
                    int cs = BitConverter.ToUInt16(data, p), us = BitConverter.ToUInt16(data, p + 2);
                    uint magic = BitConverter.ToUInt32(data, p + 4);
                    p += 8;
                    if (magic != ChunkMagic || p + cs > end) break;
                    if (cs == us) AppendRaw(data, p, cs, info, samples);
                    else if (info.Compression == 99) DecodeIma(data, p, cs, us, info, samples, pred, idx);
                    else DecodeWs(data, p, cs, us, samples);
                    p += cs;
                }
            }

            var result = new float[info.Channels == 2 ? samples.Count / 2 : samples.Count];
            if (info.Channels == 2)
                for (int i = 0; i < result.Length; i++) result[i] = (samples[2 * i] + samples[2 * i + 1]) / 65536f;
            else
                for (int i = 0; i < result.Length; i++) result[i] = samples[i] / 32768f;
            return result;
        }

        static void AppendRaw(byte[] d, int p, int len, Info info, List<short> outS)
        {
            if (info.Bits == 16) for (int i = 0; i + 1 < len; i += 2) outS.Add(BitConverter.ToInt16(d, p + i));
            else for (int i = 0; i < len; i++) outS.Add((short)((d[p + i] - 128) << 8));
        }

        static void DecodeIma(byte[] d, int p, int compBytes, int uncompBytes, Info info, List<short> outS, int[] pred, int[] idx)
        {
            int bytesPerSample = info.Bits / 8;
            int total = uncompBytes / bytesPerSample; // samples across all channels
            for (int i = 0; i < total; i++)
            {
                int ch = info.Channels == 2 ? (i & 1) : 0;
                // Stereo streams interleave per byte (one byte = two nibbles of one channel).
                int nibbleIndex = info.Channels == 2 ? ((i >> 2) * 2 + (i & 1)) * 2 + ((i >> 1) & 1) : i;
                if ((nibbleIndex >> 1) >= compBytes) break; // Westwood's last chunk may drop the odd sample
                int b = d[p + (nibbleIndex >> 1)];
                int code = (nibbleIndex & 1) == 0 ? b & 0xF : b >> 4;
                int step = StepTable[idx[ch]];
                int diff = step >> 3;
                if ((code & 4) != 0) diff += step;
                if ((code & 2) != 0) diff += step >> 1;
                if ((code & 1) != 0) diff += step >> 2;
                if ((code & 8) != 0) diff = -diff;
                pred[ch] = Snd.Clamp(pred[ch] + diff, -32768, 32767);
                idx[ch] = Snd.Clamp(idx[ch] + IndexAdjust[code], 0, 88);
                outS.Add(info.Bits == 16 ? (short)pred[ch] : (short)(pred[ch] & 0xFF00));
            }
        }

        static void DecodeWs(byte[] d, int p, int cs, int us, List<short> outS)
        {
            int prev = 0x80, end = p + cs, produced = 0;
            void Put(int v) { prev = Snd.Clamp(v, 0, 255); outS.Add((short)((prev - 128) << 8)); produced++; }
            while (produced < us && p < end)
            {
                int code = (sbyte)d[p++];
                int count = (code & 0x3F) + 1;
                switch ((code >> 6) & 3)
                {
                    case 2:
                        if (((count - 1) & 0x20) != 0)
                        {
                            int delta = (count - 1) & 0x1F;
                            if ((delta & 0x10) != 0) delta -= 32;
                            Put(prev + delta);
                        }
                        else for (int i = 0; i < count && p < end; i++) Put(d[p++]);
                        break;
                    case 1:
                        for (int i = 0; i < count && p < end; i++)
                        {
                            int b = d[p++];
                            Put(prev + Ws4Bit[b & 0xF]);
                            Put(prev + Ws4Bit[b >> 4]);
                        }
                        break;
                    case 0:
                        for (int i = 0; i < count && p < end; i++)
                        {
                            int b = d[p++];
                            for (int s = 0; s < 8; s += 2) Put(prev + Ws2Bit[(b >> s) & 3]);
                        }
                        break;
                    default:
                        for (int i = 0; i < count; i++) Put(prev);
                        break;
                }
            }
        }
    }




    /// <summary>Red Alert 2 / Yuri's Revenge audio.idx + audio.bag.</summary>
    public static class AudioBag
    {
        public class Entry
        {
            public string Name = "";
            public int Offset, Size, SampleRate, Flags, ChunkSize;
        }

        public static List<Entry> ReadIndex(byte[] idx)
        {
            var list = new List<Entry>();
            if (idx.Length < 12 || System.Text.Encoding.ASCII.GetString(idx, 0, 4) != "GABA") return list;
            int count = BitConverter.ToInt32(idx, 8);
            int recSize = BitConverter.ToInt32(idx, 4) == 1 ? 32 : 36;
            for (int i = 0; i < count; i++)
            {
                int p = 12 + i * recSize;
                if (p + recSize > idx.Length) break;
                string name = System.Text.Encoding.ASCII.GetString(idx, p, 16).TrimEnd('\0');
                int z = name.IndexOf('\0'); if (z >= 0) name = name.Substring(0, z);
                list.Add(new Entry
                {
                    Name = name,
                    Offset = BitConverter.ToInt32(idx, p + 16),
                    Size = BitConverter.ToInt32(idx, p + 20),
                    SampleRate = BitConverter.ToInt32(idx, p + 24),
                    Flags = BitConverter.ToInt32(idx, p + 28),
                    ChunkSize = recSize == 36 ? BitConverter.ToInt32(idx, p + 32) : 0
                });
            }
            return list;
        }

        /// <summary>Decodes one bag entry (PCM or IMA ADPCM, as XCC defines the flags).</summary>
        public static float[] Decode(Entry e, byte[] data)
        {
            int ch = (e.Flags & 1) != 0 ? 2 : 1;
            var outS = new List<float>();
            if ((e.Flags & 2) != 0)
            {
                for (int i = 0; i + 2 * ch <= data.Length; i += 2 * ch)
                {
                    float s = 0;
                    for (int c = 0; c < ch; c++) s += BitConverter.ToInt16(data, i + 2 * c) / 32768f;
                    outS.Add(s / ch);
                }
                return outS.ToArray();
            }
            // IMA ADPCM WAV blocks (Microsoft layout): per channel 4-byte header, then nibbles.
            int block = e.ChunkSize > 0 ? e.ChunkSize : 512 * ch;
            int[] steps = AudFile.StepTable;
            int[] adj = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
            for (int b = 0; b + 4 * ch <= data.Length; b += block)
            {
                int len = Math.Min(block, data.Length - b);
                var pred = new int[ch]; var idx = new int[ch];
                var chanSamples = new List<int>[ch];
                for (int c = 0; c < ch; c++)
                {
                    pred[c] = BitConverter.ToInt16(data, b + 4 * c);
                    idx[c] = Snd.Clamp((int)data[b + 4 * c + 2], 0, 88);
                    chanSamples[c] = new List<int> { pred[c] };
                }
                int p = b + 4 * ch;
                while (p + 4 * ch <= b + len)
                {
                    for (int c = 0; c < ch; c++)
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            int bt = data[p + c * 4 + k];
                            for (int nib = 0; nib < 2; nib++)
                            {
                                int code = nib == 0 ? bt & 0xF : bt >> 4;
                                int step = steps[idx[c]];
                                int diff = step >> 3;
                                if ((code & 4) != 0) diff += step;
                                if ((code & 2) != 0) diff += step >> 1;
                                if ((code & 1) != 0) diff += step >> 2;
                                if ((code & 8) != 0) diff = -diff;
                                pred[c] = Snd.Clamp(pred[c] + diff, -32768, 32767);
                                idx[c] = Snd.Clamp(idx[c] + adj[code], 0, 88);
                                chanSamples[c].Add(pred[c]);
                            }
                        }
                    }
                    p += 4 * ch;
                }
                int n = chanSamples.Min(l => l.Count);
                for (int i = 0; i < n; i++)
                {
                    float s = 0;
                    for (int c = 0; c < ch; c++) s += chanSamples[c][i] / 32768f;
                    outS.Add(s / ch);
                }
            }
            return outS.ToArray();
        }

        /// <summary>Writes an index and a bag. Data comes as stored bytes, so nothing is encoded twice.</summary>
        public static byte[] WriteIndex(IEnumerable<Entry> entries)
        {
            var list = entries.OrderBy(e => e.Name.ToLowerInvariant(), StringComparer.Ordinal).ToList();
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Text.Latin1.GetBytes("GABA"));
            w.Write(2);
            w.Write(list.Count);
            foreach (var e in list)
            {
                var n = new byte[16];
                var s = Text.Latin1.GetBytes(e.Name);
                Array.Copy(s, n, Math.Min(15, s.Length));
                w.Write(n);
                w.Write(e.Offset); w.Write(e.Size); w.Write(e.SampleRate); w.Write(e.Flags); w.Write(e.ChunkSize);
            }
            return ms.ToArray();
        }
    }

    /// <summary>Any sound the games use, as plain samples.</summary>
    public class Snd
    {
        public float[] Samples;
        public int Rate;
        public double Seconds => Rate == 0 ? 0 : (double)Samples.Length / Rate;

        public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>Reads AUD or WAV, whatever the bytes are. Null if it is neither.</summary>
        public static Snd Load(byte[] b)
        {
            try
            {
                if (b == null || b.Length < 12) return null;
                if (Text.Latin1.GetString(b, 0, 4) == "RIFF") return FromWav(b);
                if (AudFile.ReadInfo(b) == null) return null;
                int rate;
                var s = AudFile.Decode(b, out rate);
                return s.Length == 0 ? null : new Snd { Samples = s, Rate = rate };
            }
            catch { return null; }
        }

        static Snd FromWav(byte[] b)
        {
            int fmt = 0, ch = 1, rate = 22050, bits = 16, block = 0;
            for (int p = 12; p + 8 <= b.Length;)
            {
                string id = Text.Latin1.GetString(b, p, 4);
                int len = BitConverter.ToInt32(b, p + 4), at = p + 8;
                if (len < 0 || at + (long)len > b.Length) len = b.Length - at;
                if (id == "fmt ")
                {
                    fmt = BitConverter.ToUInt16(b, at); ch = Math.Max(1, (int)BitConverter.ToUInt16(b, at + 2)); rate = BitConverter.ToInt32(b, at + 4);
                    block = BitConverter.ToUInt16(b, at + 12); bits = BitConverter.ToUInt16(b, at + 14);
                    if (fmt == 0xFFFE && len >= 26) fmt = BitConverter.ToUInt16(b, at + 24);
                }
                else if (id == "data")
                {
                    var d = new byte[len];
                    Array.Copy(b, at, d, 0, len);
                    if (fmt == 0x11) return new Snd { Rate = rate, Samples = AudioBag.Decode(new AudioBag.Entry { Flags = 8 | (ch == 2 ? 1 : 0), ChunkSize = block }, d) };
                    if (fmt != 1 && fmt != 3) return null;
                    int bytes = bits / 8, n = len / Math.Max(1, bytes * ch);
                    var s = new float[n];
                    for (int i = 0; i < n; i++)
                    {
                        float v = 0;
                        for (int c = 0; c < ch; c++)
                        {
                            int o = (i * ch + c) * bytes;
                            v += fmt == 3 && bits == 32 ? BitConverter.ToSingle(d, o) : bits == 8 ? (d[o] - 128) / 128f : bits == 16 ? BitConverter.ToInt16(d, o) / 32768f
                                : bits == 24 ? ((d[o] << 8 | d[o + 1] << 16 | d[o + 2] << 24) >> 8) / 8388608f : BitConverter.ToInt32(d, o) / 2147483648f;
                        }
                        s[i] = v / ch;
                    }
                    return new Snd { Samples = s, Rate = rate };
                }
                p = at + len + (len & 1);
            }
            return null;
        }

        public short[] ToPcm() => Samples.Select(v => (short)Clamp((int)Math.Round(v * 32767), -32768, 32767)).ToArray();

        public Snd Resample(int rate)
        {
            if (rate == Rate || Samples.Length == 0) return this;
            int n = Math.Max(1, (int)((long)Samples.Length * rate / Rate));
            var r = new float[n];
            double step = (double)Rate / rate;
            for (int i = 0; i < n; i++)
            {
                double at = i * step, end = at + Math.Max(1, step);
                if (step > 1)
                {
                    // going down: average what one new sample covers
                    double sum = 0; int cnt = 0;
                    for (int k = (int)at; k < end && k < Samples.Length; k++) { sum += Samples[k]; cnt++; }
                    r[i] = cnt == 0 ? 0 : (float)(sum / cnt);
                }
                else
                {
                    int k = (int)at;
                    float a = Samples[Math.Min(k, Samples.Length - 1)], b = Samples[Math.Min(k + 1, Samples.Length - 1)];
                    r[i] = (float)(a + (b - a) * (at - k));
                }
            }
            return new Snd { Samples = r, Rate = rate };
        }

        public byte[] ToAud() => AudFile.Encode(Resample(22050).ToPcm(), 22050);

        public byte[] ToWav()
        {
            var pcm = ToPcm();
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Text.Latin1.GetBytes("RIFF")); w.Write(36 + pcm.Length * 2); w.Write(Text.Latin1.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((ushort)1); w.Write((ushort)1); w.Write(Rate); w.Write(Rate * 2); w.Write((ushort)2); w.Write((ushort)16);
            w.Write(Text.Latin1.GetBytes("data")); w.Write(pcm.Length * 2);
            foreach (short s in pcm) w.Write(s);
            return ms.ToArray();
        }

        /// <summary>How loud it is along its length, for drawing a wave.</summary>
        public float[] Peaks(int count)
        {
            var r = new float[count];
            for (int i = 0; i < Samples.Length; i++) { int k = (int)((long)i * count / Samples.Length); r[k] = Math.Max(r[k], Math.Abs(Samples[i])); }
            return r;
        }
    }
}
