using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace TSModInstaller
{
    public enum IniRole { Rules, Art, Other, Info }

    public class ModFile
    {
        public string RelPath;
        public string Name => Text.FileName(RelPath);
        public string Ext => Text.Ext(RelPath);
        public byte[] Data;
        public bool Eligible = true;     // a file the game uses (SHP, VXL, ...), not a duplicate
        public bool ExtraTicked;         // for files no entry uses: copy it anyway?
        public List<string> UsedBy = new List<string>();
        public string Info;              // e.g. "SHP 50x48, 325 frames"
        public int ShpWidth, ShpHeight, ShpFrames;
        public bool IsShp => ShpFrames > 0;
    }

    public class ModSection
    {
        public string Name;
        public IniRole Role;
        public string SourceFile;
        public List<string> Body = new List<string>(); // raw lines, comments kept

        public List<KeyValuePair<string, string>> Pairs()
        {
            var res = new List<KeyValuePair<string, string>>();
            foreach (var l in Body) { var kv = IniDocument.ParseKey(l); if (kv != null) res.Add(kv.Value); }
            return res;
        }

        public Dictionary<string, string> Dict()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in Pairs()) if (!d.ContainsKey(kv.Key)) d[kv.Key] = kv.Value;
            return d;
        }

        public string Get(string key) => Dict().Get(key);

        public List<string> TrimmedBody()
        {
            var b = new List<string>(Body);
            while (b.Count > 0 && b[b.Count - 1].Trim().Length == 0) b.RemoveAt(b.Count - 1);
            while (b.Count > 0 && b[0].Trim().Length == 0) b.RemoveAt(0);
            return b;
        }
    }

    public class ModIniFile
    {
        public string RelPath;
        public IniRole Role;
        public string RoleReason;
        public bool Use = true;
        public string TargetIni;   // for other INI files (like sound.ini): full path of the game file to merge into
        public List<ModSection> Sections = new List<ModSection>();
        public List<KeyValuePair<string, string>> ListEntries = new List<KeyValuePair<string, string>>(); // list name -> unit name
        public Dictionary<string, string> Declared = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // name -> list from "; add to [X]: a, b"
        public string RawText;
    }

    /// <summary>A mod, read from a zip file or a folder.</summary>
    public class ModPackage
    {
        public string Source;
        public string Name;
        public List<ModFile> Files = new List<ModFile>();
        public List<ModIniFile> Inis = new List<ModIniFile>();
        public List<string> Notes = new List<string>();

        // files the game uses directly
        public static readonly string[] GameExts = { ".shp", ".vxl", ".hva", ".pal", ".tem", ".sno", ".urb", ".des", ".lun", ".ubn", ".tmp", ".mix", ".csf", ".aud", ".fnt" };
        static readonly string[] IgnoreExts = { ".blend", ".blend1", ".json", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".md", ".py", ".zip", ".7z", ".rar", ".psd", ".xcf", ".db" };

        public static ModPackage Load(string path)
        {
            var p = new ModPackage { Source = path };
            if (Directory.Exists(path))
            {
                p.Name = Path.GetFileName(path.TrimEnd('\\', '/'));
                foreach (var f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(path.TrimEnd('\\', '/').Length).TrimStart('\\', '/').Replace('\\', '/');
                    p.Files.Add(new ModFile { RelPath = rel, Data = File.ReadAllBytes(f) });
                }
            }
            else
            {
                p.Name = Path.GetFileNameWithoutExtension(path);
                using (var z = ZipFile.OpenRead(path))
                    foreach (var e in z.Entries)
                    {
                        if (e.FullName.EndsWith("/") || e.FullName.StartsWith("__MACOSX")) continue;
                        using (var s = e.Open())
                        using (var ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            p.Files.Add(new ModFile { RelPath = e.FullName.Replace('\\', '/'), Data = ms.ToArray() });
                        }
                    }
            }
            p.Prepare();
            return p;
        }

        void Prepare()
        {
            foreach (var f in Files)
            {
                int w, h, n;
                if (f.Ext == ".shp" && ShpInfo.TryRead(f.Data, out w, out h, out n))
                {
                    f.ShpWidth = w; f.ShpHeight = h; f.ShpFrames = n;
                    f.Info = "SHP " + w + "x" + h + ", " + n + (n == 1 ? " frame" : " frames");
                }
                else if (f.Ext == ".shp") f.Info = "SHP (could not read the header)";
                f.Eligible = GameExts.Contains(f.Ext);
                f.ExtraTicked = f.Ext == ".mix" || f.Ext == ".pal";
                if (f.Ext == ".wav" || f.Ext == ".aud")
                {
                    f.Eligible = false;
                    f.Info = "sound (sounds must go in audio.bag, this tool can't do that yet)";
                }
                if (f.Ext == ".mix") f.Info = "mix file (copied to the game folder as it is)";
            }
            // Same file name twice: keep the first one.
            foreach (var g in Files.Where(f => f.Eligible).GroupBy(f => f.Name.ToLowerInvariant()).Where(g => g.Count() > 1))
            {
                foreach (var dup in g.Skip(1)) { dup.Eligible = false; dup.Info = (dup.Info ?? "") + " (same name as " + g.First().RelPath + ", not used)"; }
                Notes.Add("Two files are called " + g.Key + ". I use " + g.First().RelPath + ".");
            }

            var textFiles = Files.Where(f => f.Ext == ".ini" || f.Ext == ".txt").ToList();
            // Main files first: files named rules/art win over helper files like *_sequence.ini.
            textFiles = textFiles.OrderBy(f => NameRole(f.Name) == null ? 1 : 0).ThenBy(f => f.RelPath.Count(c => c == '/')).ToList();
            foreach (var f in textFiles) Inis.Add(ParseIni(f));
        }

        // ---------- reading INI and TXT files ----------

        static readonly Regex ArtName = new Regex(@"(^|[^a-z])art", RegexOptions.IgnoreCase);
        static readonly Regex RoleMarker = new Regex(@"^;+\s*(rules|art)(md)?\.ini\b\s*:?\s*$", RegexOptions.IgnoreCase);
        static readonly Regex AddTo = new Regex(@"add\b.*?\bto\s+\[([^\]]+)\]\s*:?\s*(.*)$", RegexOptions.IgnoreCase);
        static readonly Regex Ident = new Regex(@"^[A-Za-z0-9_\-\.]+$");

        public static readonly string[] ListNames =
        {
            "InfantryTypes", "VehicleTypes", "AircraftTypes", "BuildingTypes", "Weapons", "Projectiles", "Warheads",
            "Animations", "Particles", "ParticleSystems", "VoxelAnims", "SuperWeaponTypes", "TerrainTypes", "SmudgeTypes",
            "OverlayTypes", "Tiberiums", "Houses", "Countries", "Sides"
        };

        public static string CanonicalList(string name)
        {
            return ListNames.FirstOrDefault(l => string.Equals(l, name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        static string NameRole(string fileName)
        {
            string n = fileName.ToLowerInvariant();
            bool rules = n.Contains("rules");
            bool art = ArtName.IsMatch(n) || n.Contains("sequence");
            if (rules && !art) return "rules";
            if (art && !rules) return "art";
            if (Regex.IsMatch(n, @"sound|audio|eva|theme|^ai|_ai|ui\.ini|keyboard|battle|mission|map")) return "other";
            return null;
        }

        static readonly HashSet<string> ArtKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Sequence","Cameo","AltCameo","Voxel","Remapable","Crawls","FireUp","Ready","Guard","Walk","Idle1","Idle2","Die1","Die2",
            "Prone","Crawl","Down","Up","FireProne","Fly","Hover","FireFly","Tumble","Normalized","Translucent","AnimLow","AnimHigh",
            "Rate","Flat","Foundation","Buildup","ActiveAnim","Theater","NewTheater","UseNormalLight","AnimPalette","Shadow",
            "PrimaryFireFLH","SecondaryFireFLH","ElitePrimaryFireFLH","Start","End","LoopEnd","LoopStart","LoopCount","Report","Next","Damage"
        };
        static readonly HashSet<string> RulesKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Strength","Cost","Primary","Secondary","Verses","ROF","Range","Projectile","Warhead","Owner","TechLevel","Prerequisite",
            "Armor","Speed","Sight","Points","BehavesLike","HoldsWhat","Name","Category","Locomotor","Spread","InfDeath","ROT","AA","AG"
        };

        static int Score(IEnumerable<KeyValuePair<string, string>> pairs, HashSet<string> keys) => pairs.Count(p => keys.Contains(p.Key));

        static bool IsSequenceSection(ModSection s)
        {
            var d = s.Dict();
            return d.ContainsKey("Ready") && (d.ContainsKey("Walk") || d.ContainsKey("Die1") || d.ContainsKey("Guard"));
        }

        /// <summary>Adds an INI file from somewhere else (picked by hand) to the mod.</summary>
        public ModIniFile AddExternalIni(string path, IniRole role)
        {
            var f = new ModFile { RelPath = "(added) " + Path.GetFileName(path), Data = File.ReadAllBytes(path), Eligible = false };
            Files.Add(f);
            var ini = ParseIni(f);
            ini.Role = role;
            ini.RoleReason = "you added it";
            ini.Use = true;
            foreach (var s in ini.Sections) s.Role = role;
            Inis.Insert(0, ini);
            return ini;
        }

        public ModIniFile ParseIni(ModFile f)
        {
            var ini = new ModIniFile { RelPath = f.RelPath, RawText = Text.Decode(f.Data) };
            var lines = IniDocument.Parse(ini.RawText).Lines;

            string byName = NameRole(f.Name);
            IniRole role;
            if (byName == "rules") { role = IniRole.Rules; ini.RoleReason = "file name"; }
            else if (byName == "art") { role = IniRole.Art; ini.RoleReason = "file name"; }
            else if (byName == "other") { role = IniRole.Other; ini.RoleReason = "file name"; }
            else role = IniRole.Info; // decided after reading

            ModSection cur = null;
            string curList = null;   // inside [InfantryTypes] etc.
            string pendingList = null; // after "; add to [Warheads]"
            IniRole curRole = role;
            bool sawMarker = false;

            foreach (var line in lines)
            {
                string t = line.Trim();
                if (t.StartsWith(";") || t.StartsWith("//"))
                {
                    var mk = RoleMarker.Match(t);
                    if (mk.Success)
                    {
                        curRole = mk.Groups[1].Value.ToLowerInvariant() == "art" ? IniRole.Art : IniRole.Rules;
                        sawMarker = true; cur = null; curList = null;
                        continue;
                    }
                    var add = AddTo.Match(t);
                    if (add.Success)
                    {
                        string list = CanonicalList(add.Groups[1].Value);
                        if (list != null)
                        {
                            string rest = add.Groups[2].Value.Trim().TrimEnd('.');
                            var parts = rest.Split(',').Select(x => x.Trim()).ToList();
                            // "add to [X]: a, b" names things; "add to [X]" alone means the number lines below
                            if (rest.Length > 0 && parts.All(x => Ident.IsMatch(x)))
                                foreach (var n in parts) ini.Declared[n] = list;
                            else if (rest.Length == 0) { pendingList = list; cur = null; }
                            continue;
                        }
                    }
                    if (cur != null) cur.Body.Add(line);
                    continue;
                }
                string header = IniDocument.HeaderName(line);
                if (header != null)
                {
                    string list = CanonicalList(header);
                    if (list != null) { curList = list; cur = null; continue; }
                    curList = null; pendingList = null;
                    cur = new ModSection { Name = header, Role = curRole, SourceFile = f.RelPath };
                    ini.Sections.Add(cur);
                    continue;
                }
                var kv = IniDocument.ParseKey(line);
                if (curList != null)
                {
                    if (kv != null && kv.Value.Value.Length > 0) ini.ListEntries.Add(new KeyValuePair<string, string>(curList, kv.Value.Value));
                    continue;
                }
                if (cur == null)
                {
                    int num;
                    if (kv != null && int.TryParse(kv.Value.Key, out num) && Ident.IsMatch(kv.Value.Value))
                        ini.ListEntries.Add(new KeyValuePair<string, string>(pendingList ?? "", kv.Value.Value));
                    continue;
                }
                cur.Body.Add(line);
            }

            if (ini.Sections.Count == 0 && ini.ListEntries.Count == 0)
            {
                ini.Role = IniRole.Info;
                ini.RoleReason = "no INI sections, only text";
                ini.Use = false;
                return ini;
            }
            if (role == IniRole.Info)
            {
                // decide by the keys inside
                var all = ini.Sections.Where(s => s.Role == IniRole.Info).ToList();
                int a = all.Sum(s => Score(s.Pairs(), ArtKeys));
                int r = all.Sum(s => Score(s.Pairs(), RulesKeys));
                role = a > r ? IniRole.Art : IniRole.Rules;
                ini.RoleReason = "what is inside";
                foreach (var s in all)
                {
                    int sa = Score(s.Pairs(), ArtKeys), sr = Score(s.Pairs(), RulesKeys);
                    s.Role = IsSequenceSection(s) ? IniRole.Art : sa > sr ? IniRole.Art : sr > sa ? IniRole.Rules : role;
                }
            }
            if (sawMarker) ini.RoleReason += ", with rules/art marks inside";
            // a sequence section always belongs in Art
            foreach (var s in ini.Sections) if (s.Role == IniRole.Rules && IsSequenceSection(s)) s.Role = IniRole.Art;
            ini.Role = role;
            if (role == IniRole.Other) ini.Use = false;
            return ini;
        }

        public ModFile FindFile(string name)
        {
            return Files.FirstOrDefault(f => f.Eligible && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? Files.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }
}
