using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModBridge
{
    public enum GameKind { TiberianSun, RedAlert2, YurisRevenge }

    /// <summary>One file somewhere in a game or mod: loose on disk, in a mix, or in memory.</summary>
    public class GameFile
    {
        public uint Id;
        public string Name;       // may be null for a file in a mix without a name list
        public string Where;      // "MIX\ecache01.mix", "loose" ...
        public long Size;
        public string Path;       // when it is loose
        public MixFile Mix;
        public MixEntry Entry;
        public byte[] Memory;
        public bool Reachable = true; // false: it is there, but the game would not load it

        public byte[] Read()
        {
            if (Memory != null) return Memory;
            return Path != null ? File.ReadAllBytes(Path) : Mix.Read(Entry);
        }

        public byte[] ReadPart(long from, int count)
        {
            if (Mix != null) return Mix.ReadPart(Entry, from, count);
            if (Memory != null) return Memory.Skip((int)from).Take(count).ToArray();
            using (var fs = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                fs.Position = from;
                var b = new byte[count];
                int got = 0, n;
                while (got < count && (n = fs.Read(b, got, count - got)) > 0) got += n;
                return b;
            }
        }
    }

    /// <summary>A map climate with its own graphics: temperate, snow, urban...</summary>
    public class Theater
    {
        public string Id, Root, IsoRoot, Suffix, MMSuffix;
        public char Letter;
        public List<string> IniNames = new List<string>();
        public string Title => char.ToUpper(Id[0]) + Id.Substring(1).ToLowerInvariant();
        public string Ext => "." + Suffix.ToLowerInvariant();
        public string IsoPalette => "iso" + Suffix.ToLowerInvariant() + ".pal";
        public string UnitPalette => "unit" + Suffix.ToLowerInvariant() + ".pal";

        public Theater(string id, string root, string iso, string suffix, string mm, char letter, params string[] inis)
        {
            Id = id; Root = root; IsoRoot = iso; Suffix = suffix; MMSuffix = mm; Letter = letter;
            IniNames.AddRange(inis);
        }
    }

    /// <summary>What an INI file is for.</summary>
    public enum IniRole { Rules, Art, Sound, Eva, Theme, Ai, Theater, Other, Info }

    /// <summary>One INI file that takes part in a role (rules.ini, then firestrm.ini, then included files).</summary>
    public class IniLayer
    {
        public string Name;
        public GameFile File;
        public IniDocument Doc;
        public bool Loose => File.Path != null;
    }

    /// <summary>All files of one role, read together like the game does.</summary>
    public class IniSet
    {
        public IniRole Role;
        public string TheaterId;
        public List<IniLayer> Layers = new List<IniLayer>();
        public IniView View = new IniView();
        public bool Exists => Layers.Count > 0;
        public IniLayer Main => Layers.FirstOrDefault();

        /// <summary>The last file that sets this section (or key): changes must go there, or they would be overruled.</summary>
        public IniLayer Owner(string section, string key = null)
        {
            for (int i = Layers.Count - 1; i >= 0; i--)
            {
                var s = Layers[i].Doc.GetSection(section);
                if (s != null && (key == null || s.Has(key))) return Layers[i];
            }
            return null;
        }
    }

    /// <summary>
    /// A game or a mod: the original TS / RA2 / YR, a full mod with its own client, or a small mod package (folder or zip).
    /// Finds files and INI entries in the same order as the game itself.
    /// </summary>
    public class Game
    {
        public string Folder;
        public string Title;
        public GameKind Kind;
        public string Suffix = "";          // "md" for Yuri's Revenge, "mo" for Mental Omega, "" for TS and RA2
        public bool HasVinifera, HasAres, HasPhobos;
        public bool IsPackage;              // a small mod, not a whole game
        public readonly List<string> Notes = new List<string>();
        public readonly List<Theater> Theaters = new List<Theater>();
        public readonly List<MixFile> Mixes = new List<MixFile>();
        public readonly List<string> MixPaths = new List<string>();
        public string RulesOverride, ArtOverride;

        readonly Dictionary<uint, List<GameFile>> files = new Dictionary<uint, List<GameFile>>();
        readonly Dictionary<string, IniSet> inis = new Dictionary<string, IniSet>(StringComparer.OrdinalIgnoreCase);

        public bool IsTs => Kind == GameKind.TiberianSun;
        public string KindName => NameOf(Kind);
        public static string NameOf(GameKind k) => k == GameKind.YurisRevenge ? "Yuri's Revenge" : k == GameKind.RedAlert2 ? "Red Alert 2" : "Tiberian Sun";
        public static string ShortName(GameKind k) => k == GameKind.YurisRevenge ? "YR" : k == GameKind.RedAlert2 ? "RA2" : "TS";
        public string Engine => HasPhobos ? "Phobos" : HasAres ? "Ares" : HasVinifera ? "Vinifera" : null;

        // ---------- opening ----------

        static readonly string[] Marks = { "tibsun.mix", "ra2.mix", "ra2md.mix", "game.exe", "tibsun.exe", "gamemd.exe", "ra2.exe", "rules.ini", "rulesmd.ini", "expand01.mix", "sun.ini" };

        /// <summary>The folders the game itself reads loose files from.</summary>
        public static List<string> ReadFolders(string root)
        {
            var res = new List<string> { root };
            foreach (var n in new[] { "INI", "MIX" }) { var d = Path.Combine(root, n); if (Directory.Exists(d)) res.Add(d); }
            return res;
        }

        /// <summary>True for a whole game or a full mod. Also finds it one folder deeper (common with unpacked downloads).</summary>
        public static bool FindGameFolder(string folder, out string found, out string why)
        {
            found = null; why = null;
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) { why = "This folder does not exist."; return false; }
            var tries = new List<string> { folder };
            try { tries.AddRange(Directory.GetDirectories(folder).Take(60)); } catch { }
            foreach (var f in tries)
                if (IsGameFolder(f)) { found = f; return true; }
            why = "I can't find a Tiberian Sun, Red Alert 2 or Yuri's Revenge game here (no game exe, main mix file or rules INI).";
            return false;
        }

        static bool IsGameFolder(string f)
        {
            int score = 0;
            foreach (var d in ReadFolders(f))
            {
                IEnumerable<string> names;
                try { names = Directory.EnumerateFiles(d).Select(x => Path.GetFileName(x).ToLowerInvariant()).ToList(); } catch { continue; }
                foreach (var n in names)
                {
                    if (n == "tibsun.mix" || n == "ra2.mix" || n == "ra2md.mix" || n == "gamemd.exe") score += 3;
                    else if (n == "conquer.mix" || n == "local.mix" || n == "cache.mix" || n == "vinifera.dll" || n == "ares.dll" || n == "language.dll" || n == "language.mix") score += 2;
                    else if (Marks.Contains(n)) score += 1;
                    if (score >= 3) return true;
                }
            }
            return false;
        }

        public static Game Open(string folder, string rulesOverride = null, string artOverride = null)
        {
            folder = Path.GetFullPath(folder).TrimEnd('\\', '/');
            var g = new Game { Folder = folder, Title = Path.GetFileName(folder), RulesOverride = rulesOverride, ArtOverride = artOverride };
            g.Reload();
            return g;
        }

        /// <summary>A small mod: only these files. Used by ModPackage.</summary>
        public static Game FromFiles(string title, GameKind kind, IEnumerable<GameFile> list)
        {
            var g = new Game { Title = title, Kind = kind, IsPackage = true, Suffix = kind == GameKind.YurisRevenge ? "md" : "" };
            foreach (var f in list) g.AddFile(f);
            g.AddBuiltInTheaters();
            return g;
        }

        /// <summary>Only these mixes, nothing else. Used to look at the original game.</summary>
        public static Game FromMixes(GameKind kind, IEnumerable<string> mixes)
        {
            var g = new Game { Title = NameOf(kind), Kind = kind, Suffix = kind == GameKind.YurisRevenge ? "md" : "" };
            g.MixPaths.AddRange(mixes);
            g.Mount(null);
            g.LoadTheaters();
            return g;
        }

        public void Reload()
        {
            if (IsPackage) return;
            files.Clear(); inis.Clear(); lock (pals) pals.Clear(); Mixes.Clear(); MixPaths.Clear(); Theaters.Clear(); Notes.Clear();
            var loose = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in ReadFolders(Folder))
                foreach (var f in SafeFiles(dir))
                {
                    string n = Path.GetFileName(f);
                    loose.Add(n);
                    if (n.EndsWith(".mix", StringComparison.OrdinalIgnoreCase)) MixPaths.Add(f);
                    AddFile(new GameFile { Id = MixId.Of(n), Name = n, Path = f, Where = Rel(f), Size = -1 });
                }
            HasVinifera = loose.Contains("Vinifera.dll");
            HasAres = loose.Contains("Ares.dll");
            HasPhobos = loose.Contains("Phobos.dll");
            // Ion Shock and others keep Ares under another name, but ship its data mix
            if (!HasAres && loose.Contains("ares.mix")) HasAres = true;
            if (loose.Contains("gamemd.exe") || loose.Contains("ra2md.mix") || loose.Contains("rulesmd.ini") || HasAres || HasPhobos) Kind = GameKind.YurisRevenge;
            else if (!loose.Contains("tibsun.mix") && !HasVinifera && (loose.Contains("ra2.mix") || (loose.Contains("ra2.exe") && !loose.Contains("isotemp.mix")))) Kind = GameKind.RedAlert2;
            else Kind = GameKind.TiberianSun;
            Suffix = Kind == GameKind.YurisRevenge ? "md" : "";
            var own = MixPaths.Select(p => Regex.Match(Path.GetFileName(p), @"^expand([a-z]{2})\d\d\.mix$", RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => m.Groups[1].Value.ToLowerInvariant()).Where(s => s != "md").GroupBy(s => s).OrderByDescending(x => x.Count()).Select(x => x.Key).ToList();
            string trySuffix = Kind == GameKind.YurisRevenge ? own.FirstOrDefault() : null;
            Mount(trySuffix);
            if (trySuffix != null && Find("rules" + trySuffix + ".ini") != null) { Suffix = trySuffix; Notes.Add("This mod uses its own file names (rules" + trySuffix + ".ini)."); }
            LoadTheaters();
            if (!Rules.Exists) Notes.Add("I could not find the rules INI of this game. Pick it by hand in the game settings.");
            if (!Art.Exists) Notes.Add("I could not find the art INI of this game. Pick it by hand in the game settings.");
        }

        static string[] SafeFiles(string dir) { try { return Directory.GetFiles(dir); } catch { return new string[0]; } }

        void AddFile(GameFile f)
        {
            List<GameFile> l;
            if (!files.TryGetValue(f.Id, out l)) files[f.Id] = l = new List<GameFile>(1);
            l.Add(f);
        }

        // ---------- mix files in the order of the game ----------

        class Mount_ { public MixFile Mix; public string Name; public int Rank, Depth, Seq; public bool Reachable = true; }

        /// <summary>Smaller = the game looks there first. 100000 = a name the game does not know.</summary>
        int Rank(string name, string modSuffix)
        {
            string n = name.ToLowerInvariant();
            if (n.EndsWith(".mix")) n = n.Substring(0, n.Length - 4);
            Match m;
            if (IsTs)
            {
                if (n == "patch") return 1;
                if (n == "pcache") return 2;
                if ((m = Regex.Match(n, @"^expand(\d\d)$")).Success) return 200 - int.Parse(m.Groups[1].Value);
                if ((m = Regex.Match(n, @"^ecache(\d\d)$")).Success) return 400 - int.Parse(m.Groups[1].Value);
                if (Regex.IsMatch(n, "^(expand|ecache)")) return 100000;
                var order = new[] { "tibsun", "cache", "local", "conquer", "maps", "multi", "sounds01", "sounds", "scores01", "scores", "movies", "side", "e01", "speech", "gmenu" };
                for (int i = 0; i < order.Length; i++) if (n.StartsWith(order[i])) return 500 + i;
            }
            else
            {
                if (n == "ares" || n == "phobos") return 1;
                string sfx = modSuffix ?? (Kind == GameKind.YurisRevenge ? "md" : "");
                if ((m = Regex.Match(n, @"^expand([a-z]*)(\d\d)$")).Success)
                {
                    int no = int.Parse(m.Groups[2].Value);
                    if (m.Groups[1].Value == sfx) return 200 - no;
                    if (m.Groups[1].Value == "md") return 300 - no;
                    return m.Groups[1].Value == "" && Kind == GameKind.RedAlert2 ? 400 - no : m.Groups[1].Value == "spawn" ? 100000 : 460 - no / 2;
                }
                if (n.StartsWith("ecache") || n.StartsWith("elocal")) return Kind == GameKind.RedAlert2 || n.StartsWith("ecache" + sfx) || n.StartsWith("elocal" + sfx) || n.StartsWith("ecachemd") || n.StartsWith("elocalmd") ? 600 : 100000;
                var order = new[] { "lang", "ra2", "cache", "local", "conq", "gener", "isogen", "cameo", "multi", "maps", "audio", "sidec", "load", "neutral", "theme", "movies", "movmd" };
                for (int i = 0; i < order.Length; i++)
                    if (n.StartsWith(order[i])) return 700 + i * 3 + (sfx.Length > 0 && n.EndsWith(sfx) ? 0 : n.EndsWith("md") ? 1 : 2);
            }
            // theater mixes; unknown names (own mixes of a mod) come last but are used
            if (Regex.IsMatch(n, "^(iso|temp|snow|urb|des|lun|ubn|tem|sno)")) return 1000 + (n.EndsWith("md") ? 0 : 1);
            return 2000;
        }

        void Mount(string modSuffix)
        {
            var all = new List<Mount_>();
            int seq = 0;
            foreach (var p in MixPaths)
            {
                try
                {
                    if (new FileInfo(p).Length < 10) continue; // some mods put empty mixes there on purpose
                    var mix = MixFile.Open(p, Rel(p));
                    var top = new Mount_ { Mix = mix, Name = Path.GetFileName(p), Rank = Rank(Path.GetFileName(p), modSuffix), Seq = seq++ };
                    all.Add(top);
                    using (var s = mix.OpenStream()) AddNested(top, s, all, ref seq, modSuffix);
                }
                catch (Exception ex) { Notes.Add("Could not read " + Rel(p) + ": " + ex.Message); }
            }
            // Of two mixes with one name the game only opens the first it finds: loose, then by rank of the mix around it.
            foreach (var same in all.Where(m => m.Name != null).GroupBy(m => m.Name.ToLowerInvariant()))
                foreach (var m in same.OrderBy(m => m.Depth).ThenBy(m => m.Rank).ThenBy(m => m.Seq).Skip(1)) m.Reachable = false;
            foreach (var m in all.OrderBy(m => m.Reachable && m.Rank < 100000 ? 0 : 1).ThenBy(m => m.Rank).ThenBy(m => m.Seq))
            {
                Mixes.Add(m.Mix);
                foreach (var e in m.Mix.Entries)
                    AddFile(new GameFile { Id = e.Id, Name = e.Name, Mix = m.Mix, Entry = e, Size = e.Size, Where = m.Mix.Label, Reachable = m.Reachable && m.Rank < 100000 });
            }
        }

        void AddNested(Mount_ outer, Stream s, List<Mount_> all, ref int seq, string modSuffix)
        {
            if (outer.Depth > 3) return;
            // in file order: much faster on a hard disk
            foreach (var e in outer.Mix.Entries.OrderBy(x => x.Offset))
            {
                if (e.Id == MixId.LocalMixDatabase || e.Size < 100) continue;
                if (e.Name == null) e.Name = MixNames.Of(e.Id);
                if (e.Name != null && !e.Name.EndsWith(".mix", StringComparison.OrdinalIgnoreCase)) continue;
                var sub = outer.Mix.OpenNested(e, s);
                if (sub == null) continue;
                var m = new Mount_ { Mix = sub, Name = e.Name, Depth = outer.Depth + 1, Seq = seq++, Rank = e.Name == null ? 3000 : Rank(e.Name, modSuffix), Reachable = outer.Reachable };
                if (outer.Rank >= 100000) m.Rank = 100000;
                all.Add(m);
                AddNested(m, s, all, ref seq, modSuffix);
            }
        }

        // ---------- files ----------

        public GameFile Find(uint id)
        {
            var l = files.Get(id);
            return l == null ? null : l.FirstOrDefault(f => f.Reachable);
        }

        public GameFile Find(string name) => string.IsNullOrEmpty(name) ? null : Named(Find(MixId.Of(name)), name);

        /// <summary>Also finds files the game would not load (in a mix with a wrong name).</summary>
        public GameFile FindAny(string name)
        {
            var l = files.Get(MixId.Of(name));
            return l == null ? null : Named(l.FirstOrDefault(f => f.Reachable) ?? l[0], name);
        }

        static GameFile Named(GameFile f, string name) { if (f != null && f.Name == null) f.Name = name; return f; }

        public bool Has(string name) => Find(name) != null;
        public byte[] Read(string name) { var f = Find(name); try { return f?.Read(); } catch { return null; } }
        public IEnumerable<GameFile> AllFiles => files.Values.Select(l => l.FirstOrDefault(f => f.Reachable) ?? l[0]);
        public IEnumerable<GameFile> Copies(string name) => files.Get(MixId.Of(name)) ?? new List<GameFile>();

        // ---------- INI files ----------

        public IniSet Rules => Set(IniRole.Rules);
        public IniSet Art => Set(IniRole.Art);
        public IniSet Sound => Set(IniRole.Sound);
        public IniSet Eva => Set(IniRole.Eva);
        public IniSet Theme => Set(IniRole.Theme);
        public IniSet TheaterIni(string id) => Set(IniRole.Theater, id);

        /// <summary>File names of a role; the first one that exists is the main file.</summary>
        public List<string> IniNames(IniRole role, string theater = null)
        {
            var r = new List<string>();
            Action<string> add = b => { if (Suffix.Length > 0) r.Add(b + Suffix + ".ini"); if (Suffix != "md" && Kind == GameKind.YurisRevenge) r.Add(b + "md.ini"); r.Add(b + ".ini"); };
            switch (role)
            {
                case IniRole.Rules: add("rules"); break;
                case IniRole.Art: add("art"); break;
                case IniRole.Sound: if (IsTs) r.AddRange(new[] { "sound01.ini", "sound.ini", "sounds.ini" }); else add("sound"); break;
                case IniRole.Eva: if (!IsTs) add("eva"); break;
                case IniRole.Theme: if (IsTs) r.Add("theme01.ini"); add("theme"); break;
                case IniRole.Ai: add("ai"); break;
                case IniRole.Theater: { var t = Theaters.FirstOrDefault(x => Text.Same(x.Id, theater)); if (t != null) r.AddRange(t.IniNames); break; }
            }
            return r;
        }

        public IniSet Set(IniRole role, string theater = null)
        {
            string key = role + ":" + theater;
            IniSet s;
            if (inis.TryGetValue(key, out s)) return s;
            inis[key] = s = new IniSet { Role = role, TheaterId = theater };
            if (IsPackage) return s;
            string over = role == IniRole.Rules ? RulesOverride : role == IniRole.Art ? ArtOverride : null;
            GameFile main = null;
            if (!string.IsNullOrEmpty(over) && File.Exists(over)) main = new GameFile { Name = Path.GetFileName(over), Path = over, Where = Rel(over) };
            else foreach (var n in IniNames(role, theater)) if ((main = Find(n)) != null) break;
            if (main == null) return s;
            AddLayer(s, main, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            // Firestorm (and every client game) reads these on top
            if (IsTs)
            {
                string extra = role == IniRole.Rules ? "firestrm.ini" : role == IniRole.Art ? "artfs.ini" : role == IniRole.Ai ? "aifs.ini" : null;
                var x = extra == null ? null : Find(extra);
                if (x != null) AddLayer(s, x, new HashSet<string>(StringComparer.OrdinalIgnoreCase), true);
            }
            s.View.ResolveInherits();
            return s;
        }

        void AddLayer(IniSet s, GameFile f, HashSet<string> seen, bool listsGrow = false)
        {
            if (!seen.Add(f.Name ?? f.Id.ToString())) return;
            IniDocument doc;
            try { doc = IniDocument.Parse(f.Read()); } catch { return; }
            foreach (var n in Listed(doc, "$Inherit")) { var x = Find(n); if (x != null) AddLayer(s, x, seen); }
            s.Layers.Add(new IniLayer { Name = f.Name, File = f, Doc = doc });
            s.View.Add(doc, listsGrow);
            foreach (var n in Listed(doc, "$Include").Concat(Listed(doc, "#include")))
            {
                var x = Find(Text.FileName(n));
                if (x == null && Folder != null && File.Exists(Path.Combine(Folder, n))) x = new GameFile { Name = Text.FileName(n), Path = Path.Combine(Folder, n), Where = n };
                if (x != null) AddLayer(s, x, seen);
                else Notes.Add((f.Name ?? "An INI") + " includes " + n + ", but that file is missing.");
            }
        }

        static IEnumerable<string> Listed(IniDocument d, string section)
        {
            var s = d.GetSection(section);
            return s == null ? new List<string>() : s.Pairs.Select(p => p.Value).Where(v => v.Length > 0).ToList();
        }

        /// <summary>For packages: gives a role its content.</summary>
        public void SetIni(IniRole role, string theater, string fileName, IniDocument doc)
        {
            var s = Set(role, theater);
            s.Layers.Add(new IniLayer { Name = fileName, File = new GameFile { Name = fileName, Where = fileName, Memory = new byte[0] }, Doc = doc });
            s.View.Add(doc);
        }

        /// <summary>
        /// Puts the original game under a small mod, so everything in it can be used and shown too. What the mod brings wins.
        /// </summary>
        public void Under(Game original)
        {
            var own = inis.ToDictionary(x => x.Key, x => x.Value);
            foreach (var role in new[] { IniRole.Rules, IniRole.Art, IniRole.Sound, IniRole.Eva, IniRole.Theme }) Under(original, own, role, null);
            foreach (var t in original.Theaters) { IniSet s; if (!own.TryGetValue(IniRole.Theater + ":" + t.Id, out s) || !s.Exists) Under(original, own, IniRole.Theater, t.Id); }
            foreach (var f in original.AllFiles.Where(f => f.Reachable).ToList()) if (Find(f.Id) == null) AddFile(f);
            PaletteFallback = original;
            lock (pals) pals.Clear();
        }

        void Under(Game original, Dictionary<string, IniSet> own, IniRole role, string theater)
        {
            var o = original.Set(role, theater); if (!o.Exists) return;
            var mine = Set(role, theater); var v = new IniView();
            foreach (var n in o.View.Names) v.Put(o.View[n].Clone());
            foreach (var n in mine.View.Names)
            {
                var s = mine.View[n]; var have = v[n];
                // a list gets longer, an entry gets replaced
                if (have != null && s.IsList) v.Append(s);
                else v.Put(s);
            }
            if (mine.Layers.Count == 0) mine.Layers.AddRange(o.Layers);
            mine.View = v;
        }

        // ---------- theaters ----------

        void AddBuiltInTheaters()
        {
            if (IsTs)
            {
                Theaters.Add(new Theater("TEMPERATE", "TEMPERAT", "ISOTEMP", "TEM", "MMT", 'T', "temperat.ini", "tem.ini"));
                Theaters.Add(new Theater("SNOW", "SNOW", "ISOSNOW", "SNO", "MMS", 'A', "snow.ini", "sno.ini"));
                return;
            }
            Action<string, string, string, string, string, char> add = (id, root, iso, sfx, mm, l) =>
            {
                var t = new Theater(id, root, iso, sfx, mm, l);
                string b = root.ToLowerInvariant();
                if (Suffix.Length > 0) t.IniNames.Add(b + Suffix + ".ini");
                if (Kind == GameKind.YurisRevenge && Suffix != "md") t.IniNames.Add(b + "md.ini");
                t.IniNames.Add(b + ".ini");
                Theaters.Add(t);
            };
            add("TEMPERATE", "TEMPERAT", "ISOTEMP", "TEM", "MMT", 'T');
            add("SNOW", "SNOW", "ISOSNOW", "SNO", "MMS", 'A');
            add("URBAN", "URBAN", "ISOURB", "URB", "MMU", 'U');
            if (Kind != GameKind.YurisRevenge) return;
            add("NEWURBAN", "URBANN", "ISOUBN", "UBN", "MMT", 'N');
            add("DESERT", "DESERT", "ISODES", "DES", "MMD", 'D');
            add("LUNAR", "LUNAR", "ISOLUN", "LUN", "MML", 'L');
        }

        void LoadTheaters()
        {
            AddBuiltInTheaters();
            var data = IsTs ? Read("theaters.ini") : null;
            if (data == null) return;
            var doc = IniDocument.Parse(data);
            foreach (var id in Listed(doc, "TheaterTypes"))
            {
                var s = doc.GetSection(id);
                string root = s?["Root"], sfx = s?["Suffix"];
                if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(sfx)) continue;
                Theaters.RemoveAll(t => Text.Same(t.Id, id));
                string letter = s["ImageLetter"];
                Theaters.Add(new Theater(id.ToUpperInvariant(), root, s["IsoRoot"] ?? root, sfx, s["MMSuffix"] ?? "MMT", string.IsNullOrEmpty(letter) ? 'T' : char.ToUpperInvariant(letter[0]), root.ToLowerInvariant() + ".ini", sfx.ToLowerInvariant() + ".ini"));
            }
        }

        // ---------- palettes and pictures ----------

        public Game PaletteFallback; // small mods have no palettes of their own

        public void AddMemoryFile(string name, byte[] data) => AddFile(new GameFile { Id = MixId.Of(name), Name = name, Memory = data, Size = data.Length, Where = "mod" });

        readonly Dictionary<string, Palette> pals = new Dictionary<string, Palette>(StringComparer.OrdinalIgnoreCase);
        public Palette GetPalette(string name)
        {
            Palette p;
            lock (pals) if (pals.TryGetValue(name, out p)) return p;
            p = Palette.FromBytes(name, Read(name)) ?? PaletteFallback?.GetPalette(name);
            lock (pals) pals[name] = p;
            return p;
        }

        // ---------- where new things go ----------

        public string Rel(string path)
        {
            if (path == null || Folder == null) return path ?? "";
            string root = Folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length) : path;
        }

        public string IniFolder { get { var d = Path.Combine(Folder, "INI"); return IsTs && Directory.Exists(d) && Directory.GetFiles(d, "*.ini").Length > 0 ? d : Folder; } }

        public string MixFolder
        {
            get
            {
                var rx = new Regex(@"^(ecache|expand)\w*\.mix$", RegexOptions.IgnoreCase);
                var used = MixPaths.FirstOrDefault(p => rx.IsMatch(Path.GetFileName(p)));
                if (used != null) return Path.GetDirectoryName(used);
                var d = Path.Combine(Folder, "MIX");
                return IsTs && Directory.Exists(d) ? d : Folder;
            }
        }

        /// <summary>A free mix name the game will load by itself, before its own files if possible.</summary>
        public string NextMixName(bool overrideGameFiles = false)
        {
            string prefix = IsTs || overrideGameFiles ? "expand" : "ecache";
            if (IsTs && !overrideGameFiles) prefix = "ecache";
            // mods with their own file names only load their own expand mixes for sure
            if (Kind == GameKind.YurisRevenge && Suffix != "md") prefix = "expand" + Suffix;
            else if (Kind == GameKind.YurisRevenge) prefix += "md";
            var used = new HashSet<int>();
            foreach (var p in SafeFiles(MixFolder).Concat(SafeFiles(Folder)))
            {
                var m = Regex.Match(Path.GetFileName(p), "^" + prefix + @"(\d\d)\.mix$", RegexOptions.IgnoreCase);
                if (m.Success) used.Add(int.Parse(m.Groups[1].Value));
            }
            int top = used.Count == 0 ? 0 : used.Max();
            int no = top < 99 ? top + 1 : Enumerable.Range(1, 99).Where(i => !used.Contains(i)).DefaultIfEmpty(-1).Last();
            if (no < 0) return null;
            return Rel(Path.Combine(MixFolder, prefix + no.ToString("00") + ".mix"));
        }

        public string FullPath(string rel) => Path.IsPathRooted(rel) ? rel : Path.Combine(Folder, rel);
    }

    /// <summary>Names of the mixes inside the big ones; those have no name list of their own.</summary>
    static class MixNames
    {
        static readonly Dictionary<uint, string> names = Make();

        static Dictionary<uint, string> Make()
        {
            var d = new Dictionary<uint, string>();
            Action<string> add = n => { d[MixId.Of(n + ".mix")] = n + ".mix"; };
            foreach (var n in ("cache local conquer maps maps01 maps02 maps03 multi sounds sounds01 scores scores01 speech01 speech02 speech03 gmenu movies01 movies02 temperat isotemp tem snow isosnow sno urban isourb urb " +
                "urbann isoubn ubn desert isodes des lunar isolun lun e01scd01 e01scd02 e01vox01 e01vox02 patch pcache tibsun generic gener isogen cameo load neutral audio theme language " +
                "conqmd genermd isogenmd cameomd loadmd ntrlmd audiomd thememd langmd cachemd localmd multimd mapsmd01 mapsmd02 mapsmd03 movmd01 movmd02 movmd03 ra2 ra2md " +
                "temperatmd isotemmd temmd tempmd snowmd isosnomd snomd urbanmd isourbmd urbmd urbannmd isoubnmd ubnmd desertmd isodesmd desmd lunarmd isolunmd lunmd bridge bridgemd conquermd").Split(' ')) add(n);
            for (int i = 0; i < 10; i++)
                foreach (var p in new[] { "side", "sidec", "sidecd", "sidenc", "sidect" }) foreach (var s in new[] { "", "md", "mo" }) add(p + i.ToString("00") + s);
            for (int i = 0; i < 100; i++) foreach (var p in new[] { "expand", "ecache", "expandmd", "ecachemd" }) add(p + i.ToString("00"));
            return d;
        }

        public static string Of(uint id) => names.Get(id);
    }
}
