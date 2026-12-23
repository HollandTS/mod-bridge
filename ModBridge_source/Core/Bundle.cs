using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace ModBridge
{
    public enum PutMode { New, Replace, Merge }

    /// <summary>One INI section to write.</summary>
    public class SectionPut
    {
        public IniRole Role;
        public string Theater, Name;
        public List<string> Lines = new List<string>();
        public PutMode Mode;
        public string For; // the entry it belongs to, in plain words
    }

    public class ListPut { public IniRole Role; public string List, Name; public bool Indexed; }

    /// <summary>A set of terrain tiles; the installer gives it the next free number.</summary>
    public class TileSetPut { public string Theater; public IniSection Set, Anims; }

    public class BundleFile
    {
        public string Name;
        public byte[] Data;
        public bool Sample;     // a sound for audio.bag (RA2/YR) - saved as wav
        public bool Overwrites; // takes the place of a file of the game
        public string For;
    }

    /// <summary>Everything that will be written, fully worked out. Can be saved as a folder or zip and read again.</summary>
    public class Bundle
    {
        public string Title = "My mod", Author = "", Notes = "", From = "";
        public GameKind Kind;
        public readonly List<ListPut> Lists = new List<ListPut>();
        public readonly List<SectionPut> Sections = new List<SectionPut>();
        public readonly List<TileSetPut> TileSets = new List<TileSetPut>();
        public readonly List<BundleFile> Files = new List<BundleFile>();
        public readonly Dictionary<string, string> Strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Main = new List<string>();      // "Infantry|TANGA|Tanga"
        public readonly List<string> Contents = new List<string>();  // one line per entry, for the reader

        public readonly List<string> Needs = new List<string>();     // things that were in the game already: "Rules|NAME", "file|name.shp"

        /// <summary>What an entry or file of the source became, so the next mod from the same source can use it again: "Weapon|Rifle" = "crc|RifleX|".</summary>
        public readonly Dictionary<string, string> Marks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool IsEmpty => Sections.Count + Files.Count + TileSets.Count + Lists.Count == 0;

        static readonly Dictionary<IniRole, string> FileOf = new Dictionary<IniRole, string>
            { { IniRole.Rules, "rules" }, { IniRole.Art, "art" }, { IniRole.Sound, "sound" }, { IniRole.Eva, "eva" }, { IniRole.Theme, "theme" }, { IniRole.Ai, "ai" } };

        // ---------- as files ----------

        public Dictionary<string, byte[]> ToFiles()
        {
            var res = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            string md = Kind == GameKind.YurisRevenge ? "md" : "";
            var info = new IniDocument();
            info.Lines.Add("; Made with Mod Bridge. Open this folder or zip in Mod Bridge to install it.");
            info.AppendSection("Mod", new[] { "Title=" + One(Title), "Author=" + One(Author), "Game=" + Kind, "From=" + One(From), "Notes=" + One(Notes) });
            info.AppendSection("Main", Main.Select((m, i) => i + "=" + m));
            var modes = Sections.Where(s => s.Mode != PutMode.New).Select(s => s.Role + "|" + s.Theater + "|" + s.Name + "=" + s.Mode).ToList();
            if (modes.Count > 0) info.AppendSection("Modes", modes);
            if (Files.Any(f => f.Overwrites)) info.AppendSection("Overwrites", Files.Where(f => f.Overwrites).Select((f, i) => i + "=" + f.Name));
            if (Files.Any(f => f.Sample)) info.AppendSection("Samples", Files.Where(f => f.Sample).Select((f, i) => i + "=" + f.Name));
            if (Needs.Count > 0) info.AppendSection("Needs", Needs.Select((f, i) => i + "=" + f));
            if (Marks.Count > 0) info.AppendSection("Marks", Marks.Select(m => m.Key + "=" + m.Value));
            if (Strings.Count > 0) info.AppendSection("Strings", Strings.Select(s => s.Key + "=" + s.Value.Replace("\r", "").Replace("\n", "\\n").Replace(";", ",")));
            res["modbridge.ini"] = info.ToBytes();

            foreach (var role in Sections.Select(s => s.Role).Concat(Lists.Select(l => l.Role)).Distinct())
            {
                var d = new IniDocument();
                string name = FileOf[role] + (role == IniRole.Sound && Kind == GameKind.TiberianSun ? "01" : md) + ".ini";
                d.Lines.Add("; Lines for your " + name + ". Mod Bridge adds them by itself; by hand, copy them into the file with the same name.");
                foreach (var g in Lists.Where(l => l.Role == role).GroupBy(l => l.List))
                {
                    int n = 1;
                    d.AppendSection(g.Key, new[] { "; use the next free numbers of your own list" }.Concat(g.Select(l => 9000 + n++ + "=" + l.Name)));
                }
                foreach (var s in Sections.Where(s => s.Role == role)) d.AppendSection(s.Name, s.Lines);
                res[name] = d.ToBytes();
            }
            foreach (var g in TileSets.GroupBy(t => t.Theater))
            {
                var d = new IniDocument();
                d.Lines.Add("; Terrain tiles for the " + g.Key + " theater. Give the sets the next free numbers of your theater INI.");
                int n = 9000;
                foreach (var t in g)
                {
                    d.AppendSection("TileSet" + n++, t.Set.ToLines());
                    if (t.Anims != null) d.AppendSection(t.Anims.Name, t.Anims.ToLines());
                }
                res["tiles_" + g.Key.ToLowerInvariant() + ".ini"] = d.ToBytes();
            }
            foreach (var f in Files) res["files/" + f.Name] = f.Data;
            res["README.txt"] = Text.Latin1.GetBytes(Readme().Replace("\n", "\r\n"));
            return res;
        }

        static string One(string s) => (s ?? "").Replace("\r", "").Replace("\n", " / ").Replace(";", ",");

        string Readme()
        {
            var l = new List<string> { Title, new string('=', Math.Max(4, Title.Length)), "" };
            if (Author.Length > 0) l.Add("By " + Author);
            l.Add("For " + Game.NameOf(Kind) + (From.Length > 0 ? ", taken from " + From : ""));
            if (Notes.Length > 0) { l.Add(""); l.Add(Notes); }
            l.Add(""); l.Add("What is inside"); l.Add("--------------"); l.AddRange(Contents.Select(c => "  " + c));
            l.Add(""); l.Add("How to install"); l.Add("--------------");
            l.Add("Easy: open this folder or zip in Mod Bridge and press Install.");
            l.Add("By hand: copy the lines of each .ini file into the file with the same name of your game");
            l.Add("(the numbered lists at the top go at the end of your lists), and put everything from");
            l.Add("the files folder in a mix the game loads, for example " + (Kind == GameKind.TiberianSun ? "ecache50.mix." : "ecachemd50.mix."));
            if (Files.Any(f => f.Sample)) l.Add("The .wav files belong in audio.bag.");
            return string.Join("\n", l) + "\n";
        }

        public void SaveFolder(string dir)
        {
            foreach (var f in ToFiles())
            {
                string p = Path.Combine(dir, f.Key.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                File.WriteAllBytes(p, f.Value);
            }
        }

        public void SaveZip(string path)
        {
            string tmp = path + ".tmp";
            using (var fs = File.Create(tmp))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
                foreach (var f in ToFiles())
                    using (var s = z.CreateEntry(f.Key, CompressionLevel.Optimal).Open()) s.Write(f.Value, 0, f.Value.Length);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Reads a folder saved by SaveFolder exactly as it was (for switching a mod back on).</summary>
        public static Bundle LoadFolder(string dir)
        {
            var b = new Bundle();
            var info = IniDocument.Parse(File.ReadAllBytes(Path.Combine(dir, "modbridge.ini")));
            var mod = info.GetSection("Mod");
            b.Title = mod["Title"]; b.Author = mod["Author"] ?? ""; b.Notes = mod["Notes"] ?? ""; b.From = mod["From"] ?? "";
            b.Kind = (GameKind)Enum.Parse(typeof(GameKind), mod["Game"]);
            var main = info.GetSection("Main"); if (main != null) b.Main.AddRange(main.Pairs.Select(p => p.Value));
            var marks = info.GetSection("Marks"); if (marks != null) foreach (var m in marks.Pairs) b.Marks[m.Key] = m.Value;
            var needs = info.GetSection("Needs"); if (needs != null) b.Needs.AddRange(needs.Pairs.Select(p => p.Value));
            var modes = info.GetSection("Modes") ?? new IniSection("");
            var over = new HashSet<string>((info.GetSection("Overwrites") ?? new IniSection("")).Pairs.Select(p => p.Value), StringComparer.OrdinalIgnoreCase);
            var smp = new HashSet<string>((info.GetSection("Samples") ?? new IniSection("")).Pairs.Select(p => p.Value), StringComparer.OrdinalIgnoreCase);
            var str = info.GetSection("Strings"); if (str != null) foreach (var p in str.Pairs) b.Strings[p.Key] = p.Value.Replace("\\n", "\n");
            var lists = new HashSet<string>(KindInfo.All.Where(k => k.List != null).Select(k => k.List).Concat(new[] { "Countries" }), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(dir, "*.ini"))
            {
                string n = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                if (n == "modbridge") continue;
                var d = IniDocument.Parse(File.ReadAllBytes(f));
                if (n.StartsWith("tiles_"))
                {
                    foreach (var s in d.SectionNames.Where(s => s.StartsWith("TileSet9")))
                    {
                        var set = d.GetSection(s);
                        b.TileSets.Add(new TileSetPut { Theater = n.Substring(6).ToUpperInvariant(), Set = set, Anims = set["SetName"] == null ? null : d.GetSection(set["SetName"]) });
                    }
                    continue;
                }
                var role = FileOf.FirstOrDefault(x => n == x.Value || n == x.Value + "md" || n == x.Value + "01");
                if (role.Value == null) continue;
                foreach (var s in d.SectionNames)
                {
                    var sec = d.GetSection(s);
                    if (lists.Contains(s) || (sec.Count > 0 && sec.Pairs.All(p => p.Key.StartsWith("9") && p.Key.Length == 4)))
                    {
                        var kind = KindInfo.All.FirstOrDefault(k => Text.Same(k.List, s))?.Kind ?? ModBridge.Kind.Other;
                        foreach (var p in sec.Pairs) b.Lists.Add(new ListPut { Role = role.Key, List = s, Name = p.Value, Indexed = KindInfo.ListIsIndexed(kind) });
                        continue;
                    }
                    string m = modes[role.Key + "||" + s];
                    b.Sections.Add(new SectionPut { Role = role.Key, Name = s, Lines = sec.ToLines(), Mode = m == null ? PutMode.New : (PutMode)Enum.Parse(typeof(PutMode), m), For = s });
                }
            }
            string files = Path.Combine(dir, "files");
            if (Directory.Exists(files))
                foreach (var f in Directory.GetFiles(files))
                {
                    string n = Path.GetFileName(f);
                    b.Files.Add(new BundleFile { Name = n, Data = File.ReadAllBytes(f), Overwrites = over.Contains(n), Sample = smp.Contains(n) });
                }
            return b;
        }
    }
}
