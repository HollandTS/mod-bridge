using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModBridge
{
    /// <summary>One INI or text file of a small mod, and what the tool thinks it is.</summary>
    public class PackageIni
    {
        public string Path;
        public IniRole Role;
        public string Theater;
        public string Why;
        public byte[] Data;
        public bool Use => Role != IniRole.Info && Role != IniRole.Other;
    }

    /// <summary>
    /// A small mod as people share them: a zip or folder with pictures and some INI or TXT files, in any shape.
    /// Works out which text is for Rules, Art, Sound or a theater, and turns it into a Game the rest can read.
    /// </summary>
    public class ModPackage
    {
        public string SourcePath, Title, Author = "", Notes = "";
        public GameKind? Kind;
        public readonly List<PackageIni> Inis = new List<PackageIni>();
        public readonly List<GameFile> Files = new List<GameFile>();
        public readonly List<string> Messages = new List<string>();
        public readonly List<string> Main = new List<string>();

        static readonly Regex RoleMark = new Regex(@"^;+\s*[-=]*\s*(?:lines for |put in |add to |for )?(rules|art|sound|sound01|temperat|snow)(md)?\.ini\b\s*[:\-=]*\s*$", RegexOptions.IgnoreCase);
        static readonly Regex AddTo = new Regex(@"add\b.*?\bto\s+\[([^\]]+)\]\s*:?\s*(.*)$", RegexOptions.IgnoreCase);
        static readonly Regex Ident = new Regex(@"^[A-Za-z0-9_\-\.]+$");
        static readonly HashSet<string> GameExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".shp", ".vxl", ".hva", ".pal", ".pcx", ".tem", ".sno", ".urb", ".des", ".lun", ".ubn", ".tmp", ".csf", ".aud", ".wav", ".fnt", ".idx", ".bag" };
        static readonly HashSet<string> ArtKeys = new HashSet<string>("Sequence Cameo AltCameo Voxel Remapable Crawls FireUp Ready Guard Walk Idle1 Idle2 Die1 Die2 Prone Crawl Down Up FireProne Fly Hover FireFly Tumble Normalized Translucent AnimLow AnimHigh Rate Flat Foundation Buildup ActiveAnim Theater NewTheater UseNormalLight AnimPalette Shadow PrimaryFireFLH SecondaryFireFLH Start End LoopEnd LoopStart LoopCount Report Next Damage Height BibShape".Split(' '), StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> RulesKeys = new HashSet<string>("Strength Cost Primary Secondary Verses ROF Range Projectile Warhead Owner TechLevel Prerequisite Armor Speed Sight Points BehavesLike HoldsWhat Name UIName Category Locomotor Spread InfDeath ROT AA AG Image Damage VoiceSelect VoiceMove".Split(' '), StringComparer.OrdinalIgnoreCase);

        public static ModPackage Open(string path)
        {
            var p = new ModPackage { SourcePath = path, Title = Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/')) };
            var raw = new List<KeyValuePair<string, byte[]>>();
            if (Directory.Exists(path))
            {
                p.Title = Path.GetFileName(path.TrimEnd('\\', '/'));
                long total = 0;
                foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    string ext = Text.Ext(f);
                    if (!GameExts.Contains(ext) && ext != ".ini" && ext != ".txt" && ext != ".mix") continue;
                    total += new FileInfo(f).Length;
                    if (total > 1500000000) throw new InvalidDataException("This folder is too big for a small mod. If it is a whole game, pick the folder with the game's exe.");
                    raw.Add(new KeyValuePair<string, byte[]>(f.Substring(path.TrimEnd('\\', '/').Length).TrimStart('\\', '/').Replace('\\', '/'), File.ReadAllBytes(f)));
                }
            }
            else if (Text.Ext(path) == ".zip")
            {
                using (var z = ZipFile.OpenRead(path))
                    foreach (var e in z.Entries)
                    {
                        if (e.FullName.EndsWith("/") || e.FullName.StartsWith("__MACOSX")) continue;
                        using (var s = e.Open()) using (var ms = new MemoryStream()) { s.CopyTo(ms); raw.Add(new KeyValuePair<string, byte[]>(e.FullName.Replace('\\', '/'), ms.ToArray())); }
                    }
            }
            else raw.Add(new KeyValuePair<string, byte[]>(Path.GetFileName(path), File.ReadAllBytes(path)));
            p.Read(raw);
            return p;
        }

        void Read(List<KeyValuePair<string, byte[]>> raw)
        {
            var seen = new Dictionary<uint, string>();
            Action<string, byte[], string> addFile = (name, data, where) =>
            {
                uint id = MixId.Of(name);
                string first;
                if (seen.TryGetValue(id, out first)) { if (where != first) Messages.Add("Two files are called " + name + ". I use " + first + "."); return; }
                seen[id] = where;
                Files.Add(new GameFile { Id = id, Name = name, Memory = data, Size = data.Length, Where = where });
            };
            foreach (var f in raw)
            {
                string n = Text.FileName(f.Key), ext = Text.Ext(n);
                if (Text.Same(n, "modbridge.ini"))
                {
                    var d = IniDocument.Parse(f.Value); var m = d.GetSection("Mod");
                    if (m != null) { Title = m["Title"] ?? Title; Author = m["Author"] ?? ""; Notes = m["Notes"] ?? ""; GameKind k; if (Enum.TryParse(m["Game"], out k)) Kind = k; }
                    var main = d.GetSection("Main"); if (main != null) Main.AddRange(main.Pairs.Select(x => x.Value));
                    var st = d.GetSection("Strings"); if (st != null) strings = st;
                }
                else if (ext == ".ini" || ext == ".txt") { if (!Text.Same(n, "readme.txt")) Inis.Add(new PackageIni { Path = f.Key, Data = f.Value }); }
                else if (ext == ".mix")
                {
                    try
                    {
                        var mix = MixFile.FromBytes(f.Value, n);
                        using (var s = mix.OpenStream()) AddMix(mix, s, addFile, n, 0);
                    }
                    catch (Exception ex) { Messages.Add("I can't read " + n + ": " + ex.Message); }
                }
                else if (GameExts.Contains(ext)) addFile(n, f.Value, f.Key);
            }
            // files with a clear name first: rules.ini before some_helper.txt
            foreach (var i in Inis) Decide(i);
        }

        void AddMix(MixFile mix, Stream s, Action<string, byte[], string> addFile, string where, int depth)
        {
            foreach (var e in mix.Entries)
            {
                if (e.Id == MixId.LocalMixDatabase) continue;
                if (e.Name != null && (Text.Ext(e.Name) == ".ini" || Text.Ext(e.Name) == ".txt")) { Inis.Add(new PackageIni { Path = where + "/" + e.Name, Data = mix.Read(e, s) }); continue; }
                var sub = depth < 3 && (e.Name == null || Text.Ext(e.Name) == ".mix") ? mix.OpenNested(e, s) : null;
                if (sub != null) { AddMix(sub, s, addFile, where + "/" + (e.Name ?? "mix"), depth + 1); continue; }
                if (e.Name != null) addFile(e.Name, mix.Read(e, s), where);
                else if (!Files.Any(f => f.Id == e.Id)) Files.Add(new GameFile { Id = e.Id, Memory = mix.Read(e, s), Size = e.Size, Where = where });
            }
        }

        IniSection strings;

        /// <summary>What an INI is for: by its name first, then by what is in it.</summary>
        void Decide(PackageIni f)
        {
            string n = Text.Stem(f.Path).ToLowerInvariant();
            Action<IniRole, string> set = (r, why) => { f.Role = r; f.Why = why; };
            var tiles = Regex.Match(n, @"^tiles_(\w+)$");
            if (tiles.Success) { set(IniRole.Theater, "its name"); f.Theater = tiles.Groups[1].Value.ToUpperInvariant(); return; }
            var th = Regex.Match(n, @"^(temperat|temperate|tem|snow|sno|urban|urbann|desert|lunar)(md)?$");
            if (th.Success) { set(IniRole.Theater, "its name"); string t = th.Groups[1].Value; f.Theater = t.StartsWith("tem") ? "TEMPERATE" : t.StartsWith("sno") ? "SNOW" : t == "urbann" ? "NEWURBAN" : t.ToUpperInvariant(); return; }
            bool rules = n.Contains("rules") || n == "firestrm", art = Regex.IsMatch(n, @"(^|[^a-z])art") || n.Contains("sequence");
            if (rules && !art) { set(IniRole.Rules, "its name"); return; }
            if (art && !rules) { set(IniRole.Art, "its name"); return; }
            if (Regex.IsMatch(n, @"^sounds?(01|md)?$|soundlist")) { set(IniRole.Sound, "its name"); return; }
            if (Regex.IsMatch(n, @"^eva")) { set(IniRole.Eva, "its name"); return; }
            if (Regex.IsMatch(n, @"^theme")) { set(IniRole.Theme, "its name"); return; }
            var d = IniDocument.Parse(f.Data);
            var names = d.SectionNames.ToList();
            if (names.Count == 0) { set(IniRole.Info, "only text"); return; }
            if (names.Any(x => Regex.IsMatch(x, @"^TileSet\d{4}$"))) { set(IniRole.Theater, "it has tile sets"); f.Theater = "TEMPERATE"; return; }
            if (names.Any(x => Text.Same(x, "SoundList"))) { set(IniRole.Sound, "it has a sound list"); return; }
            if (Regex.IsMatch(n, @"^ai(md)?$|battle|mission|^map|keyboard|spawn")) { set(IniRole.Other, "not something this tool installs"); return; }
            int a = 0, r = 0;
            foreach (var s in names) foreach (var p in d.GetSection(s).Pairs) { if (ArtKeys.Contains(p.Key)) a++; if (RulesKeys.Contains(p.Key)) r++; }
            if (a + r == 0 && !names.Any(IsList)) { set(IniRole.Info, "no game settings in it"); return; }
            set(a > r ? IniRole.Art : IniRole.Rules, "what is inside");
            f.Theater = "mixed"; // may hold both: look at each section
        }

        static readonly Dictionary<string, string> lists = KindInfo.All.Where(k => k.List != null).Select(k => k.List).Concat(new[] { "Countries", "Weapons", "Projectiles" }).ToDictionary(x => x, x => x, StringComparer.OrdinalIgnoreCase);
        static bool IsList(string s) => lists.ContainsKey(s.Trim());

        public GameKind GuessKind(GameKind? target)
        {
            if (Kind != null) return Kind.Value;
            if (Inis.Any(i => Regex.IsMatch(Text.Stem(i.Path), "md$", RegexOptions.IgnoreCase))) return GameKind.YurisRevenge;
            if (Files.Any(f => f.Memory != null && Tmp.LooksLike(f.Memory) && f.Memory[8] == 60)) return target == GameKind.RedAlert2 ? GameKind.RedAlert2 : GameKind.YurisRevenge;
            if (Files.Any(f => f.Memory != null && Tmp.LooksLike(f.Memory) && f.Memory[8] == 48)) return GameKind.TiberianSun;
            // models carry the game's kind of normals
            var v = Files.FirstOrDefault(f => Text.Ext(f.Name ?? "") == ".vxl");
            if (v != null) { try { var x = Vxl.Load(v.Memory); if (x != null) return x.Sections[0].NormalType == 4 ? target == GameKind.RedAlert2 ? GameKind.RedAlert2 : GameKind.YurisRevenge : GameKind.TiberianSun; } catch { } }
            return target ?? GameKind.TiberianSun;
        }

        /// <summary>Makes a source out of it. The target helps with guessing and lends its palettes.</summary>
        public Game ToGame(Game target, Func<GameKind, Game> original = null)
        {
            var kind = GuessKind(target?.Kind);
            var g = Game.FromFiles(Title, kind, Files);
            var docs = new Dictionary<string, IniDocument>();
            Func<IniRole, string, IniDocument> doc = (r, t) => { IniDocument d; string k = r + "|" + t; if (!docs.TryGetValue(k, out d)) docs[k] = d = new IniDocument(); return d; };
            var ordered = Inis.Where(i => i.Use).OrderBy(i => i.Why == "its name" ? 0 : 1).ThenBy(i => i.Path.Count(c => c == '/')).ToList();
            foreach (var f in ordered) Split(f, doc);
            foreach (var d in docs)
            {
                var p = d.Key.Split('|');
                g.SetIni((IniRole)Enum.Parse(typeof(IniRole), p[0]), p[1].Length == 0 ? null : p[1], p[0], d.Value);
            }
            if (strings != null) { var c = new Csf(); foreach (var s in strings.Pairs) c.Set(s.Key, s.Value.Replace("\\n", "\n")); g.AddMemoryFile(Csf.FileFor(g), c.ToBytes()); }
            // palettes of the game it is for, so pictures show the right colours
            if (target != null && target.IsTs == g.IsTs) g.PaletteFallback = target;
            AddStarters(g, doc, docs, target);
            AddLoosePictures(g, doc, docs);
            var o = original?.Invoke(g.Kind); if (o != null) g.Under(o);
            return g;
        }

        /// <summary>Reads one text file line by line: headers, lists without a header, "; add to [X]: a, b", "; art.ini" marks.</summary>
        void Split(PackageIni f, Func<IniRole, string, IniDocument> doc)
        {
            bool mixed = f.Theater == "mixed";
            string theater = f.Role == IniRole.Theater ? f.Theater : null;
            IniRole role = f.Role; bool marked = false;
            string cur = null, list = null, pending = null;
            var body = new List<string>();
            Action flush = () =>
            {
                if (cur == null) return;
                var s = IniSection.FromLines(cur, body);
                var r = role;
                if (r == IniRole.Rules || r == IniRole.Art)
                {
                    int a = s.Pairs.Count(p => ArtKeys.Contains(p.Key)), ru = s.Pairs.Count(p => RulesKeys.Contains(p.Key));
                    if (s.Has("Ready") && (s.Has("Walk") || s.Has("Die1") || s.Has("Guard"))) r = IniRole.Art;
                    else if (mixed && !marked) r = a > ru ? IniRole.Art : ru > a ? IniRole.Rules : r;
                }
                var d = doc(r, r == IniRole.Theater ? theater : null);
                var trimmed = IniDocument.Trim(body);
                if (d.HasSection(cur)) { foreach (var p in s.Pairs) if (!d.GetSection(cur).Has(p.Key)) d.Set(cur, p.Key, p.Value); }
                else d.AppendSection(cur, trimmed);
                cur = null; body.Clear();
            };
            Action<string, string> addList = (l, v) =>
            {
                var k = KindInfo.All.FirstOrDefault(x => Text.Same(x.List, l));
                var r = k == null || k.Home == IniRole.Art ? IniRole.Rules : k.Home;
                if (v.Length > 0) doc(r, null).AddToList(l, v);
            };
            foreach (var line in IniDocument.Parse(f.Data).Lines)
            {
                string t = line.Trim();
                if (t.StartsWith(";") || t.StartsWith("//"))
                {
                    var mk = RoleMark.Match(t);
                    if (mk.Success)
                    {
                        flush(); list = null; marked = true;
                        string w = mk.Groups[1].Value.ToLowerInvariant();
                        role = w == "art" ? IniRole.Art : w == "rules" ? IniRole.Rules : w.StartsWith("sound") ? IniRole.Sound : IniRole.Theater;
                        if (role == IniRole.Theater) theater = w == "snow" ? "SNOW" : "TEMPERATE";
                        continue;
                    }
                    var add = AddTo.Match(t);
                    if (add.Success && IsList(add.Groups[1].Value))
                    {
                        string l = lists[add.Groups[1].Value.Trim()], rest = add.Groups[2].Value.Trim().TrimEnd('.');
                        var parts = rest.Split(',').Select(x => x.Trim()).ToList();
                        if (rest.Length > 0 && parts.All(x => Ident.IsMatch(x))) foreach (var x in parts) addList(l, x);
                        else if (rest.Length == 0) { flush(); pending = l; }
                        continue;
                    }
                    if (cur != null) body.Add(line);
                    continue;
                }
                string h = IniDocument.HeaderName(line);
                if (h != null)
                {
                    flush(); list = null; pending = null;
                    if (IsList(h) && role != IniRole.Theater) list = lists[h.Trim()]; else cur = h;
                    continue;
                }
                var kv = IniDocument.ParseKey(line);
                if (list != null) { if (kv != null) addList(list, kv.Value.Value); continue; }
                if (cur == null) { int num; if (kv != null && pending != null && int.TryParse(kv.Value.Key, out num) && Ident.IsMatch(kv.Value.Value)) addList(pending, kv.Value.Value); continue; }
                body.Add(line);
            }
            flush();
            // tile sets of a package can have any number; the reader wants them from 0
            if (f.Role == IniRole.Theater)
            {
                var d = doc(IniRole.Theater, theater);
                int n = 0;
                foreach (var s in d.SectionNames.Where(x => Regex.IsMatch(x, @"^TileSet\d+$")).ToList())
                {
                    string want = "TileSet" + (n++).ToString("0000");
                    if (want == s) continue;
                    int at = d.Lines.FindIndex(l => IniDocument.HeaderName(l) == s);
                    d.Lines[at] = "[" + want + "]"; d.Touch();
                }
            }
        }

        /// <summary>Pictures without any INI: offer a sensible start, so they can be installed as well.</summary>
        /// <summary>Enough rules lines for a unit that works in the game.</summary>
        static string[] Starter(Game g, ModBridge.Kind k, string name)
        {
            var l = new List<string> { "Name=" + name, "Strength=" + (k == ModBridge.Kind.Building ? 600 : k == ModBridge.Kind.Infantry ? 125 : 300), "Armor=" + (k == ModBridge.Kind.Infantry ? "none" : k == ModBridge.Kind.Building ? "wood" : "heavy"), "TechLevel=1", "Sight=6",
                "Owner=" + (g.IsTs ? "GDI,Nod" : "British,French,Germans,Americans,Alliance,Russians,Confederation,Africans,Arabs" + (g.Kind == GameKind.YurisRevenge ? ",YuriCountry" : "")), "Cost=" + (k == ModBridge.Kind.Infantry ? 200 : 900), "Points=20" };
            if (k == ModBridge.Kind.Building) l.AddRange(new[] { "Power=0", "Adjacent=2", "BuildCat=" + (g.IsTs ? "DontCare" : "Combat"), "Capturable=true", "Crewed=yes" });
            else
            {
                string id = k == ModBridge.Kind.Infantry ? "4" : k == ModBridge.Kind.Aircraft ? "6" : "1";
                l.AddRange(new[] { "Speed=5", "Prerequisite=" + (k == ModBridge.Kind.Infantry ? "BARRACKS" : k == ModBridge.Kind.Aircraft ? (g.IsTs ? "GAHPAD" : "GAAIRC") : "FACTORY"), "Locomotor={4A58274" + id + "-9839-11d1-B709-00A024DDAFD1}", "ThreatPosed=10", "Category=" + (k == ModBridge.Kind.Infantry ? "Soldier" : k == ModBridge.Kind.Aircraft ? "AirPower" : "AFV") });
                if (k == ModBridge.Kind.Vehicle) l.AddRange(new[] { "ROT=5", "Crusher=yes", "SpeedType=Track", "MovementZone=Normal", "MaxDebris=2" });
                if (k == ModBridge.Kind.Infantry) l.AddRange(new[] { "Crushable=yes", "SpeedType=Foot", "MovementZone=Infantry", "PhysicalSize=1" });
                if (k == ModBridge.Kind.Aircraft) l.AddRange(new[] { "ROT=3", "Landable=yes", "MovementZone=Fly", "Crewed=yes" });
            }
            return l.ToArray();
        }

        /// <summary>Units with only art lines would be listed without a section of their own, and the game can't use that.</summary>
        void AddStarters(Game g, Func<IniRole, string, IniDocument> doc, Dictionary<string, IniDocument> docs, Game target)
        {
            IniDocument art;
            if (!docs.TryGetValue("Art|", out art)) return;
            var made = new List<string>(); var rules = doc(IniRole.Rules, null);
            foreach (var n in art.SectionNames.ToList())
            {
                var a = art.GetSection(n); var k = Schema.Guess(null, a);
                if (!KindInfo.IsTechno(k) || rules.HasSection(n) || target != null && target.Rules.View.Has(n) || Vanilla.For(g.Kind).HasSection(IniRole.Rules, null, n)) continue;
                if (rules.SectionNames.Any(r => Text.Same(rules.GetSection(r)["Image"], n))) continue; // the pictures of another unit
                var l = Starter(g, k, n).ToList();
                if (k == ModBridge.Kind.Vehicle && Files.Any(f => Text.Same(f.Name, n + "tur.vxl"))) l.Add("Turret=yes");
                rules.AddToList(KindInfo.ListOf(k, g.Kind), n); rules.AppendSection(n, l); made.Add(n);
            }
            if (made.Count == 0) return;
            g.SetIni(IniRole.Rules, null, "Rules", rules);
            Messages.Add(string.Join(", ", made) + (made.Count == 1 ? " has" : " have") + " art lines but no rules lines in this mod. I made simple ones so the game can use " + (made.Count == 1 ? "it" : "them") + ". Under \"Change it\" you can set the cost, weapon and voices.");
        }

        /// <summary>Isotiles without a theater INI: name01.tem, name02.tem ... become a tile set.</summary>
        void AddLooseTiles(Game g)
        {
            foreach (var th in g.Theaters)
            {
                var ini = new IniDocument(); int no = 0;
                var tiles = Files.Where(f => f.Name != null && Text.Same(Text.Ext(f.Name), th.Ext) && f.Memory != null && Tmp.LooksLike(f.Memory)).Select(f => Regex.Match(Text.Stem(f.Name), @"^(.*?)(\d\d)$")).Where(m => m.Success && m.Groups[1].Length > 0);
                foreach (var set in tiles.GroupBy(m => m.Groups[1].Value.ToLowerInvariant()))
                {
                    var have = new HashSet<int>(set.Select(m => int.Parse(m.Groups[2].Value)));
                    int n = 0; while (have.Contains(n + 1)) n++;
                    if (n == 0) { Messages.Add(set.Key + "??" + th.Ext + ": a tile set must start with number 01, so I can't use these."); continue; }
                    if (have.Any(x => x > n)) Messages.Add(set.Key + (n + 1).ToString("00") + th.Ext + " is missing, so the tile set stops at " + n + ".");
                    ini.AppendSection("TileSet" + (no++).ToString("0000"), new[] { "SetName=" + char.ToUpper(set.Key[0]) + set.Key.Substring(1), "FileName=" + set.Key, "TilesInSet=" + n, "Morphable=false", "ShadowCaster=false", "AllowTiberium=false", "AllowToPlace=yes", "NonMarbleMadness=65535" });
                    Messages.Add("Made a tile set of " + n + " tiles from " + set.Key + "01" + th.Ext + " and up. You can change its settings.");
                }
                if (no > 0) g.SetIni(IniRole.Theater, th.Id, "suggested", ini);
            }
        }

        void AddLoosePictures(Game g, Func<IniRole, string, IniDocument> doc, Dictionary<string, IniDocument> docs)
        {
            if (!docs.Keys.Any(k => k.StartsWith("Theater|"))) AddLooseTiles(g);
            if (docs.Values.Any(d => d.SectionNames.Any())) return;
            var rules = new IniDocument(); var art = new IniDocument();
            foreach (var f in Files.Where(f => f.Name != null))
            {
                string stem = Text.Stem(f.Name).ToUpperInvariant(), ext = Text.Ext(f.Name);
                if (Regex.IsMatch(stem, "(TUR|BARL|ICON|UICO)$") || rules.HasSection(stem)) continue;
                string icon = Files.Select(x => Text.Stem(x.Name ?? "").ToUpperInvariant()).FirstOrDefault(x => x == stem + "ICON" || x == stem + "UICO" || x == (stem.Length > 4 ? stem.Substring(0, 4) : stem) + "ICON");
                if (ext == ".vxl" || ext == ".shp" && (Shp.Load(f.Memory)?.Frames.Count ?? 0) > 90)
                {
                    bool vox = ext == ".vxl";
                    string list = vox ? "VehicleTypes" : "InfantryTypes";
                    rules.AddToList(list, stem);
                    rules.AppendSection(stem, Starter(g, vox ? ModBridge.Kind.Vehicle : ModBridge.Kind.Infantry, stem).Concat(Files.Any(x => Text.Same(x.Name, stem + "TUR.VXL")) ? new[] { "Turret=yes" } : new string[0]));
                    var a = new List<string>();
                    if (vox) a.Add("Voxel=yes"); else a.Add("Sequence=E1Sequence");
                    a.Add("Remapable=yes"); a.Add("Cameo=" + (icon ?? "XXICON"));
                    art.AppendSection(stem, a);
                    Messages.Add(f.Name + " has no INI. I made a simple " + (vox ? "vehicle" : "soldier") + " for it; change what you like.");
                }
                else if (ext == ".shp")
                {
                    rules.AddToList("Animations", stem);
                    art.AppendSection(stem, new[] { "Rate=600", "Normalized=yes" });
                    Messages.Add(f.Name + " has no INI. I treat it as an animation.");
                }
                else if (ext == ".aud" || ext == ".wav")
                {
                    var s = doc(IniRole.Sound, null);
                    s.AddToList("SoundList", stem);
                    s.AppendSection(stem, g.IsTs ? new[] { "Priority=10" } : new[] { "Sounds=" + stem, "Volume=80" });
                }
            }
            if (rules.SectionNames.Any()) { g.SetIni(IniRole.Rules, null, "suggested", rules); g.SetIni(IniRole.Art, null, "suggested", art); }
            IniDocument snd;
            if (docs.TryGetValue("Sound|", out snd) && snd.SectionNames.Any()) g.SetIni(IniRole.Sound, null, "suggested", snd);
        }
    }
}
