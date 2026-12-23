using System;
using System.Collections.Generic;
using System.Linq;

namespace ModBridge
{
    /// <summary>A sound file as the game would find it: an .aud, a .wav, or an entry of audio.bag.</summary>
    public class SoundSample
    {
        public string Name;           // without extension
        public GameFile File;         // aud / wav
        public AudioBag.Entry Entry;  // in a bag
        public GameFile Bag;
        public string Where => File != null ? File.Where : Bag.Where + " > " + Entry.Name;
        public string FileName => File != null ? File.Name : Name + ".wav";

        public Snd Decode()
        {
            if (File != null) return Snd.Load(File.Read());
            var s = AudioBag.Decode(Entry, Bag.ReadPart(Entry.Offset, Entry.Size));
            return new Snd { Samples = s, Rate = Entry.SampleRate };
        }

        public Origin Origin(Vanilla v) => File != null ? v.FileOrigin(File) : v.BagOrigin(Name, Entry.Size);

        /// <summary>The sound as a normal file: aud stays aud, bag entries become wav.</summary>
        public byte[] AsFile() => File != null ? File.Read() : Decode().ToWav();
    }

    /// <summary>All sound samples of a game.</summary>
    public class SoundBank
    {
        readonly Game game;
        readonly Dictionary<string, SoundSample> bag = new Dictionary<string, SoundSample>(StringComparer.OrdinalIgnoreCase);

        public SoundBank(Game g)
        {
            game = g;
            if (g.IsTs) return;
            // later ones win, so go from the last to the first: audio99 (Ares) ... audio00, then audio
            var names = Enumerable.Range(0, 100).Reverse().Select(i => "audio" + i.ToString("00")).ToList();
            names.Add("audio" + g.Suffix); names.Add("audio");
            foreach (var n in names.Distinct())
            {
                var idx = g.Find(n + ".idx"); var b = g.Find(n + ".bag");
                if (idx == null || b == null) continue;
                List<AudioBag.Entry> list;
                try { list = AudioBag.ReadIndex(idx.Read()); } catch { continue; }
                foreach (var e in list) if (!bag.ContainsKey(e.Name)) bag[e.Name] = new SoundSample { Name = e.Name, Entry = e, Bag = b };
            }
        }

        public IEnumerable<AudioBag.Entry> BagEntries => bag.Values.Select(s => s.Entry);
        public IEnumerable<SoundSample> BagSamples => bag.Values;

        /// <summary>Takes off the marks that can be in front of a name in Sounds= lines.</summary>
        public static string Clean(string token) => Text.Stem(token.Trim().TrimStart('$', '#', '@', '*', '%', '!'));

        public SoundSample Find(string token)
        {
            string n = Clean(token);
            if (n.Length == 0) return null;
            var exts = game.IsTs ? new[] { ".aud", ".wav", ".ogg", ".mp3", ".flac" } : new[] { ".wav", ".aud" };
            if (!game.IsTs) { SoundSample b; if (bag.TryGetValue(n, out b)) return b; }
            foreach (var x in exts) { var f = game.Find(n + x); if (f != null) return new SoundSample { Name = n, File = f }; }
            return null;
        }

        /// <summary>The sample names of a [Sound] section.</summary>
        public static List<string> SamplesOf(IniSection s, bool ts)
        {
            string v = s["Sounds"] ?? s["Sound"];
            if (v == null) return ts ? new List<string> { s.Name } : new List<string>();
            return v.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(Clean).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
