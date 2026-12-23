using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModBridge
{
    /// <summary>One thing in a game or mod: a unit, weapon, tree, tile set, sound...</summary>
    public class Item
    {
        public Kind Kind;
        public string Id;            // section name (for tile sets: TileSet0123)
        public string Title;
        public string ListName;      // the list it is in, null when it is not listed
        public string Theater;       // tile sets only
        public int SetNo = -1;
        public Origin Origin;
        public List<string> ChangedKeys = new List<string>();
        public List<Ref> Refs;       // filled when needed
        public string Key => MakeKey(Kind, Id, Theater);
        public static string MakeKey(Kind k, string id, string theater = null) => k + ":" + (theater == null ? "" : theater + ":") + id.ToLowerInvariant();
        public string Label => !string.IsNullOrWhiteSpace(Title) && !Text.Same(Title, Id) ? Title : Id;
        public override string ToString() => Kind + " " + Id;
    }

    /// <summary>An entry that names another entry.</summary>
    public class Ref
    {
        public IniRole Role;
        public string Key, Id, What;
        public Kind Kind;
        public bool Soft;
        public Item Target;     // null = the source does not have it (built into the engine, or missing)
    }

    /// <summary>A file an entry uses.</summary>
    public class FileUse
    {
        public string Name;     // file name with extension
        public string What;     // "Turret", "Sidebar icon"
        public IniRole Role;    // where the key is that names it
        public string Key;      // null: the name follows from the entry name or Image=
        public string Stem;     // the part of the name that comes from the INI
        public GameFile File;
        public SoundSample Sample;
        public bool Exists => File != null || Sample != null;
        public bool Main;       // the entry is not complete without it
    }

    /// <summary>Everything in a game or mod, how it hangs together, and what is new compared to the original game.</summary>
    public class Catalog
    {
        public readonly Game Game;
        public readonly Vanilla Vanilla;
        public readonly SoundBank Sounds;
        public readonly Csf Strings;
        public readonly List<Item> Items = new List<Item>();
        readonly Dictionary<string, Item> byKey = new Dictionary<string, Item>();
        readonly Dictionary<string, List<Item>> byId = new Dictionary<string, List<Item>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<Item, List<KeyValuePair<Item, Ref>>> usedBy = new Dictionary<Item, List<KeyValuePair<Item, Ref>>>();
        static readonly Regex GameFileExt = new Regex(@"\.(shp|vxl|hva|pal|pcx|aud|wav|tem|sno|urb|ubn|des|lun|tmp|fnt|vpl)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public Catalog(Game g)
        {
            Game = g;
            Vanilla = Vanilla.For(g.Kind);
            Sounds = new SoundBank(g);
            Strings = g.IsTs ? new Csf() : Csf.Of(g);
            Build();
        }

        HashSet<string> buildingAnims;
        /// <summary>True for the moving parts of buildings (ActiveAnim and the like): the game draws those with the palette of the building.</summary>
        public bool IsBuildingAnim(Kind k, string id)
        {
            if (k != Kind.Animation || id == null) return false;
            if (buildingAnims == null)
            {
                var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var b in Items.Where(i => i.Kind == Kind.Building)) { var a = ArtOf(b); if (a != null) foreach (var p in a.Pairs) if (Schema.IsBuildingAnim(p.Key)) r.Add(p.Value); }
                buildingAnims = r;
            }
            return buildingAnims.Contains(id);
        }

        public Item Find(Kind k, string id, string theater = null) => id == null ? null : byKey.Get(Item.MakeKey(k, id, theater));
        public List<Item> Named(string id) => byId.Get(id) ?? new List<Item>();
        public List<KeyValuePair<Item, Ref>> UsedBy(Item i) => usedBy.Get(i) ?? new List<KeyValuePair<Item, Ref>>();

        // ---------- building ----------

        Item Add(Kind k, string id, string list)
        {
            var have = Find(k, id);
            if (have != null) { if (have.ListName == null) have.ListName = list; return have; }
            var it = new Item { Kind = k, Id = id, ListName = list };
            Items.Add(it);
            byKey[it.Key] = it;
            List<Item> l;
            if (!byId.TryGetValue(id, out l)) byId[id] = l = new List<Item>(1);
            l.Add(it);
            return it;
        }

        void Build()
        {
            var rules = Game.Rules.View;
            foreach (var ki in KindInfo.All)
            {
                string list = KindInfo.ListOf(ki.Kind, Game.Kind);
                if (list == null) continue;
                var view = ki.Home == IniRole.Rules || ki.Home == IniRole.Art ? rules : Game.Set(ki.Home).View;
                if (ki.Kind == Kind.Side) { var s = view["Sides"]; if (s != null) foreach (var p in s.Pairs) Add(Kind.Side, p.Key, "Sides"); continue; }
                foreach (var n in view.ListNames(list))
                {
                    // "+=" lists, and sounds that are listed but have no section, are fine too
                    Add(ki.Kind, n, list);
                }
            }
            if (Game.IsTs) foreach (var n in rules.ListNames("Weapons")) if (rules.Has(n)) Add(Kind.Weapon, n, null);
            // lists of Ares, Phobos and Vinifera: [ShieldTypes], [AttachEffectTypes] ...
            var known = new HashSet<string>(KindInfo.All.Where(k => k.List != null).Select(k => k.List).Concat(new[] { "Countries", "Weapons", "Projectiles", "AITriggerTypes", "TeamTypes", "TaskForces", "ScriptTypes", "MultiplayerDialogSettings" }), StringComparer.OrdinalIgnoreCase);
            foreach (var n in rules.Names.Where(n => n.EndsWith("Types", StringComparison.OrdinalIgnoreCase) && !known.Contains(n)).ToList())
                foreach (var v in rules.ListNames(n)) if (rules.Has(v) && !byId.ContainsKey(v)) Add(Kind.Extension, v, n);
            AddTileSets();

            // follow the references; new weapons, projectiles and unlisted animations turn up here
            for (int i = 0; i < Items.Count; i++) Link(Items[i]);
            // sections nothing points at
            foreach (var n in rules.Names.ToList())
            {
                if (byId.ContainsKey(n) || (!Game.IsPackage && Vanilla.HasSection(IniRole.Rules, null, n))) continue;
                var sec = rules[n];
                if (sec.Count == 0) continue;
                var k = Schema.Guess(sec, Game.Art.View[sec["Image"] ?? n]);
                if (k == Kind.Other && !Game.IsPackage) continue;
                Link(Add(k, n, null));
            }
            for (int i = 0; i < Items.Count; i++) if (Items[i].Refs == null) Link(Items[i]);
            if (Game.IsPackage)
            {
                var used = new HashSet<string>(Items.Select(i => ArtNameOf(i)).Where(x => x != null), StringComparer.OrdinalIgnoreCase);
                foreach (var n in Game.Art.View.Names.ToList())
                    if (!used.Contains(n) && !byId.ContainsKey(n)) Link(Add(Schema.Guess(null, Game.Art.View[n]), n, null));
                foreach (var role in new[] { IniRole.Sound, IniRole.Eva, IniRole.Theme })
                    foreach (var n in Game.Set(role).View.Names.ToList())
                    {
                        var k = role == IniRole.Sound ? Kind.Sound : role == IniRole.Eva ? Kind.Eva : Kind.Music;
                        if (!Text.Same(n, KindInfo.Of(k).List) && !Text.Same(n, "Defaults")) Add(k, n, null);
                    }
                for (int i = 0; i < Items.Count; i++) if (Items[i].Refs == null) Link(Items[i]);
            }
            foreach (var it in Items) { it.Title = TitleOf(it); it.Origin = OriginOf(it); }
        }

        void Link(Item it)
        {
            if (it.Refs != null) return;
            it.Refs = RefsOf(it.Kind, it.Id, Section(it), ArtOf(it));
            foreach (var r in it.Refs)
            {
                if (r.Target == null || r.Target == it) continue;
                List<KeyValuePair<Item, Ref>> l;
                if (!usedBy.TryGetValue(r.Target, out l)) usedBy[r.Target] = l = new List<KeyValuePair<Item, Ref>>();
                l.Add(new KeyValuePair<Item, Ref>(it, r));
            }
        }

        void AddTileSets()
        {
            foreach (var t in Game.Theaters)
            {
                var v = Game.TheaterIni(t.Id).View;
                for (int i = 0; ; i++)
                {
                    var s = v["TileSet" + i.ToString("0000")];
                    if (s == null || s["TilesInSet"] == null) break; // the engine stops here too
                    int n;
                    if (!int.TryParse(s["TilesInSet"], out n) || n <= 0) continue; // empty place holder
                    var it = new Item { Kind = Kind.TileSet, Id = s.Name, Theater = t.Id, SetNo = i, ListName = t.Id };
                    Items.Add(it);
                    byKey[it.Key] = it;
                }
            }
        }

        // ---------- sections ----------

        /// <summary>The main section of an item (rules, or sound/eva/theme/theater INI).</summary>
        public IniSection Section(Item it)
        {
            switch (KindInfo.Of(it.Kind).Home)
            {
                case IniRole.Rules: return it.Kind == Kind.Side ? null : Game.Rules.View[it.Id];
                case IniRole.Art: return it.Kind == Kind.Animation ? Game.Rules.View[it.Id] : null;
                case IniRole.Theater: return Game.TheaterIni(it.Theater).View[it.Id];
                default: return Game.Set(KindInfo.Of(it.Kind).Home).View[it.Id];
            }
        }

        public IniSection ArtOf(Item it) => Game.Art.View[ArtName(it.Kind, it.Id, Section(it))];
        public string ArtNameOf(Item it) => ArtName(it.Kind, it.Id, Section(it));

        /// <summary>The Art section an entry uses: Image= in Rules, or its own name.</summary>
        public static string ArtName(Kind k, string id, IniSection rules)
        {
            switch (k)
            {
                case Kind.Animation: case Kind.Sequence: return id;
                case Kind.Infantry: case Kind.Vehicle: case Kind.Aircraft: case Kind.Building: case Kind.Projectile: case Kind.Particle:
                case Kind.VoxelAnim: case Kind.Terrain: case Kind.Overlay: case Kind.Smudge:
                    string img = rules?["Image"];
                    return Text.IsNone(img) ? id : img;
                default: return null;
            }
        }

        // ---------- references ----------

        /// <summary>Everything an entry names. Works on edited sections too.</summary>
        public List<Ref> RefsOf(Kind kind, string id, IniSection rules, IniSection art)
        {
            var res = new List<Ref>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (kind == Kind.Sound || kind == Kind.Eva || kind == Kind.Music || kind == Kind.Side) return res;
            if (kind == Kind.TileSet)
            {
                // animations on tiles: a section with the set's name holds Tile01Anim=...
                var s = rules == null ? null : TileAnims(rules);
                if (s != null) foreach (var p in s.Pairs) if (p.Key.EndsWith("Anim", StringComparison.OrdinalIgnoreCase)) AddRef(res, seen, IniRole.Theater, p.Key, p.Value, new KeyRule { To = new[] { Kind.Animation }, What = "Tile animation" }, id);
                return res;
            }
            if (rules != null) foreach (var p in rules.Pairs) AddRef(res, seen, IniRole.Rules, p.Key, p.Value, Schema.Rule(IniRole.Rules, p.Key), id);
            if (art != null && kind != Kind.Sequence) foreach (var p in art.Pairs) AddRef(res, seen, IniRole.Art, p.Key, p.Value, Schema.Rule(IniRole.Art, p.Key), id);
            return res;
        }

        public IniSection TileAnims(IniSection set)
        {
            string n = set["SetName"];
            foreach (var t in Game.Theaters) { var v = Game.TheaterIni(t.Id).View; if (v[set.Name] == set || Text.Same(v.Get(set.Name, "SetName"), n)) return Text.IsNone(n) ? null : v[n]; }
            return null;
        }

        void AddRef(List<Ref> res, HashSet<string> seen, IniRole role, string key, string value, KeyRule rule, string self)
        {
            if (rule == null || rule.FileExt != null || value.Length == 0) return;
            foreach (var t in Text.SplitList(value))
            {
                char c = t[0];
                if (t.Length < 2 || Text.IsNone(t) || (char.IsDigit(c) && t.All(x => char.IsDigit(x) || x == '.' || x == '%')) || c == '-' || t.IndexOf(' ') >= 0 && rule.To == null || Text.Same(t, "yes") || Text.Same(t, "no") || Text.Same(t, "true") || Text.Same(t, "false")) continue;
                Item target = null; Kind kind = Kind.Other;
                if (rule.To == null)
                {
                    // a key we don't know by name: only if the value is an entry of this mod for sure
                    if (t.Length < 3 || Text.Same(t, self)) continue;
                    var l = byId.Get(t);
                    if (l == null) continue;
                    target = l.FirstOrDefault(x => x.Kind != Kind.Side && x.Kind != Kind.Sound) ?? l[0];
                    if (target.Kind == Kind.House && !rule.Soft) continue;
                    kind = target.Kind;
                }
                else
                {
                    foreach (var k in rule.To) { target = Find(k, t); if (target != null) break; }
                    kind = target?.Kind ?? rule.To[0];
                    if (target == null) target = Discover(rule, t, ref kind);
                    // voxel turrets of buildings are a file, not an animation
                    if (target == null && role == IniRole.Art && rule.What == "Turret" && Game.Has(t + ".vxl")) continue;
                }
                if (Text.Same(t, self) && target != null && target.Id == self && target.Kind == kind && res.Count >= 0 && Find(kind, self) == target && role == IniRole.Rules && rule.To == null) continue;
                if (!seen.Add(role + key + "|" + kind + "|" + t)) continue;
                res.Add(new Ref { Role = role, Key = key, Id = t, Kind = kind, What = rule.What, Soft = rule.Soft, Target = target });
            }
        }

        /// <summary>Weapons and projectiles are in no list: they exist because something names them.</summary>
        Item Discover(KeyRule rule, string id, ref Kind kind)
        {
            foreach (var k in rule.To)
            {
                bool there = k == Kind.Animation || k == Kind.Sequence ? Game.Art.View.Has(id) : (k == Kind.Weapon || k == Kind.Projectile || k == Kind.Warhead || k == Kind.Particle || k == Kind.ParticleSystem || k == Kind.VoxelAnim) && Game.Rules.View.Has(id);
                if (k == Kind.Sound) there = Game.Sound.View.Has(id) || Sounds.Find(id) != null;
                if (k == Kind.Animation && !there) there = Game.Has(id + ".shp");
                if (!there) continue;
                kind = k;
                return Add(k, id, null); // the loop in Build links it later
            }
            return null;
        }

        // ---------- files ----------

        /// <summary>Every file an entry uses, with the ones that are missing marked.</summary>
        public List<FileUse> FilesOf(Item it) => FilesOf(it.Kind, it.Id, Section(it), ArtOf(it), it.Theater);

        public List<FileUse> FilesOf(Kind kind, string id, IniSection rules, IniSection art, string theater = null)
        {
            var res = new List<FileUse>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Func<string, string, IniRole, string, string, bool, bool> add = (name, what, role, key, stem, main) =>
            {
                var f = Game.Find(name);
                if ((f == null && !main) || !seen.Add(name)) return f != null;
                res.Add(new FileUse { Name = name.ToLowerInvariant(), What = what, Role = role, Key = key, Stem = stem, File = f, Main = main });
                return f != null;
            };
            // a picture that may have a version per theater
            Func<string, string, IniRole, string, bool, bool, bool> pic = (stem, what, role, key, newTheater, main) =>
            {
                bool any = false;
                foreach (var s in newTheater ? TheaterStems(stem) : new List<string> { stem }) any |= add(s + ".shp", what, role, key, stem, false);
                if (!any) foreach (var t in Game.Theaters) any |= add(stem + t.Ext, what + " (" + t.Title.ToLowerInvariant() + ")", role, key, stem, false);
                if (!any && main) add(stem + ".shp", what, role, key, stem, true);
                return any;
            };

            if (kind == Kind.Sound || kind == Kind.Eva || kind == Kind.Music)
            {
                var home = KindInfo.Of(kind).Home;
                var names = new List<string>();
                if (kind == Kind.Sound) names = rules == null ? new List<string> { id } : SoundBank.SamplesOf(rules, Game.IsTs);
                else if (rules != null)
                {
                    if (kind == Kind.Music) names.Add(rules["Sound"] ?? id);
                    else foreach (var p in rules.Pairs) if (!Text.Same(p.Key, "Text") && !Text.Same(p.Key, "Priority") && !Text.Same(p.Key, "Type")) names.Add(p.Value);
                }
                foreach (var n in names.Where(n => !Text.IsNone(n) && seen.Add(n)))
                {
                    var smp = Sounds.Find(n);
                    res.Add(new FileUse { Name = (smp?.FileName ?? n + (Game.IsTs ? ".aud" : ".wav")).ToLowerInvariant(), What = kind == Kind.Music ? "Music" : "Sound file", Role = home, Key = kind == Kind.Sound ? (rules?["Sounds"] != null ? "Sounds" : null) : "Sound", Stem = n, Sample = smp, Main = true });
                }
                return res;
            }
            if (kind == Kind.TileSet)
            {
                var th = Game.Theaters.FirstOrDefault(t => Text.Same(t.Id, theater));
                string fn = rules?["FileName"]; int n;
                if (th == null || Text.IsNone(fn) || !int.TryParse(rules["TilesInSet"], out n)) return res;
                for (int i = 1; i <= Math.Min(n, 999); i++)
                {
                    string b = fn + i.ToString("00");
                    // the "marble madness" sets of the map editor have their own extension
                    string x = !Game.Has(b + th.Ext) && Game.Has(b + "." + th.MMSuffix) ? "." + th.MMSuffix.ToLowerInvariant() : th.Ext;
                    if (!add(b + x, "Tile " + i, IniRole.Theater, "FileName", fn, true)) continue;
                    for (char c = 'a'; c <= 'z'; c++) if (!add(b + c + x, "Tile " + i + ", variation " + c, IniRole.Theater, "FileName", fn, false)) break;
                }
                return res;
            }

            string artName = ArtName(kind, id, rules);
            string image = art?["Image"];
            bool nt = Text.Yes(art?["NewTheater"]) || Text.Yes(rules?["NewTheater"]);
            string file = Text.IsNone(image) ? artName : image;
            if (file != null && kind != Kind.Sequence)
            {
                bool voxel = Text.Yes(art?["Voxel"]) || Text.Yes(rules?["Voxel"]) || kind == Kind.VoxelAnim;
                bool shared = kind == Kind.VoxelAnim && !Text.IsNone(rules?["ShareSource"]);
                var none = IniRole.Rules;
                if (voxel && kind != Kind.Building)
                {
                    foreach (var part in VoxelParts(kind))
                    {
                        bool main = part.Key == "" && !shared;
                        if (add(file + part.Key + ".vxl", part.Value, none, null, file, main)) add(file + part.Key + ".hva", part.Value + " movement", none, null, file, main);
                    }
                    pic(file, "Picture", none, null, nt, false);
                }
                else
                {
                    bool hidden = Text.Yes(rules?["Inviso"]) || (kind == Kind.Particle || kind == Kind.Projectile) && rules?["Image"] == null;
                    bool ok = pic(file, kind == Kind.Animation ? "Animation" : "Picture", none, null, nt, false);
                    // Some mods forget Voxel=yes or let the engine decide: look for a model too.
                    if (!ok || kind == Kind.Building || KindInfo.IsTechno(kind))
                        foreach (var part in VoxelParts(kind))
                            if (add(file + part.Key + ".vxl", part.Value, none, null, file, false)) { ok = true; add(file + part.Key + ".hva", part.Value + " movement", none, null, file, false); }
                    if (!ok && !hidden && kind != Kind.Particle && kind != Kind.Overlay && kind != Kind.Smudge) add(file + ".shp", "Picture", none, null, file, true);
                }
            }
            if (kind == Kind.Building && art != null)
            {
                string tur = art["TurretAnim"] ?? rules?["TurretAnim"];
                if (!Text.IsNone(tur) && (Text.Yes(rules?["TurretAnimIsVoxel"]) || Text.Yes(art["TurretAnimIsVoxel"])))
                {
                    if (add(tur + ".vxl", "Turret", IniRole.Art, "TurretAnim", tur, true)) add(tur + ".hva", "Turret movement", IniRole.Art, "TurretAnim", tur, true);
                    foreach (var b in new[] { tur + "barl", Regex.Replace(tur, "tur$", "barl", RegexOptions.IgnoreCase) }.Distinct())
                        if (add(b + ".vxl", "Barrel", IniRole.Art, "TurretAnim", tur, false)) add(b + ".hva", "Barrel movement", IniRole.Art, "TurretAnim", tur, false);
                }
                string bar = art["VoxelBarrelFile"] ?? rules?["VoxelBarrelFile"];
                if (!Text.IsNone(bar)) if (add(Text.Stem(bar) + ".vxl", "Barrel", IniRole.Art, "VoxelBarrelFile", Text.Stem(bar), true)) add(Text.Stem(bar) + ".hva", "Barrel movement", IniRole.Art, "VoxelBarrelFile", Text.Stem(bar), true);
            }
            foreach (var role in new[] { IniRole.Rules, IniRole.Art })
            {
                var s = role == IniRole.Rules ? rules : art;
                if (s == null) continue;
                foreach (var p in s.Pairs)
                {
                    if (p.Value.Length < 2) continue;
                    var rule = Schema.Rule(role, p.Key);
                    if (rule?.FileExt != null)
                    {
                        if (Text.IsNone(p.Value)) continue;
                        string stem = GameFileExt.IsMatch(p.Value) ? Text.Stem(p.Value) : p.Value;
                        bool cameo = p.Key.EndsWith("Cameo", StringComparison.OrdinalIgnoreCase) || Text.Same(p.Key, "SidebarImage");
                        if (p.Value.EndsWith(".pcx", StringComparison.OrdinalIgnoreCase)) add(p.Value, rule.What, role, p.Key, stem, true);
                        else if (Text.Same(p.Key, "AltImage")) { foreach (var x in new[] { "", "tur", "barl" }) if (add(stem + x + ".vxl", rule.What, role, p.Key, stem, false)) add(stem + x + ".hva", rule.What, role, p.Key, stem, false); add(stem + ".shp", rule.What, role, p.Key, stem, false); }
                        else if (rule.FileExt == ".aud") { if (Game.IsTs) add(stem + ".aud", rule.What, role, p.Key, stem, true); }
                        else if (rule.What == "Rank sign") add(stem + ".shp", rule.What, role, p.Key, stem, false);
                        else if (cameo) add(stem + ".shp", rule.What, role, p.Key, stem, true);
                        else pic(stem, rule.What, role, p.Key, nt, true);
                    }
                    else if (Text.Same(p.Key, "Palette") && role == IniRole.Art || p.Key.EndsWith(".Palette", StringComparison.OrdinalIgnoreCase) && !GameFileExt.IsMatch(p.Value))
                    {
                        foreach (var t in Game.Theaters) add(p.Value + t.Suffix + ".pal", "Palette (" + t.Title.ToLowerInvariant() + ")", role, p.Key, p.Value, false);
                        add(p.Value + ".pal", "Palette", role, p.Key, p.Value, false);
                    }
                    else if (GameFileExt.IsMatch(p.Value))
                    {
                        foreach (var v in Text.SplitList(p.Value).Where(v => GameFileExt.IsMatch(v)))
                        {
                            string what = v.EndsWith(".pal", StringComparison.OrdinalIgnoreCase) ? "Palette" : p.Key.IndexOf("cameo", StringComparison.OrdinalIgnoreCase) >= 0 ? "Sidebar icon" : "File for " + p.Key;
                            if (v.Contains("~~~")) foreach (var t in Game.Theaters) add(v.Replace("~~~", t.Suffix), what, role, p.Key, Text.Stem(v), false);
                            else add(v, what, role, p.Key, Text.Stem(v), true);
                        }
                    }
                }
            }
            return res;
        }

        static IEnumerable<KeyValuePair<string, string>> VoxelParts(Kind k)
        {
            yield return new KeyValuePair<string, string>("", "Model");
            if (k == Kind.VoxelAnim) yield break;
            yield return new KeyValuePair<string, string>("tur", "Turret");
            yield return new KeyValuePair<string, string>("barl", "Barrel");
            if (k == Kind.Vehicle || k == Kind.Aircraft)
            {
                yield return new KeyValuePair<string, string>("w", "Model on water");
                yield return new KeyValuePair<string, string>("wo", "Model without load");
                for (int i = 1; i <= 18; i++) { yield return new KeyValuePair<string, string>("tur" + i, "Turret " + (i + 1)); yield return new KeyValuePair<string, string>("barl" + i, "Barrel " + (i + 1)); }
            }
        }

        /// <summary>NewTheater=yes: the second letter tells the theater (GAPOWR, GTPOWR, and GGPOWR for "any" in YR).</summary>
        public List<string> TheaterStems(string stem)
        {
            var res = new List<string> { stem };
            if (stem.Length < 3) return res;
            var letters = Game.Theaters.Select(t => t.Letter).Distinct().ToList();
            if (!Game.IsTs) letters.Add('G');
            if (!letters.Contains(char.ToUpperInvariant(stem[1])) && Game.IsTs) return res;
            foreach (var l in letters) { string s = stem[0].ToString() + l + stem.Substring(2); if (!res.Contains(s, StringComparer.OrdinalIgnoreCase)) res.Add(s); }
            return res;
        }

        /// <summary>Names from the string table an entry shows (RA2 and YR).</summary>
        public List<string> LabelsOf(IniSection rules)
        {
            var res = new List<string>();
            if (Game.IsTs || rules == null) return res;
            foreach (var p in rules.Pairs) if (p.Value.IndexOf(':') > 0 && Strings.Has(p.Value)) res.Add(p.Value);
            return res;
        }

        // ---------- names and origin ----------

        string TitleOf(Item it)
        {
            var s = Section(it);
            if (it.Kind == Kind.TileSet) return s["SetName"] ?? it.Id;
            if (s == null) return it.Id;
            string ui = s["UIName"];
            if (ui != null) { if (Strings.Has(ui)) return Strings[ui].Replace("\n", " "); if (ui.StartsWith("NOSTR:", StringComparison.OrdinalIgnoreCase)) return ui.Substring(6); }
            string n = s["Name"];
            return string.IsNullOrWhiteSpace(n) ? it.Id : it.Kind == Kind.Music && Strings.Has(n) ? Strings[n] : n;
        }

        Origin OriginOf(Item it)
        {
            var s = Section(it); var a = ArtOf(it);
            var home = KindInfo.Of(it.Kind).Home;
            if (it.Kind == Kind.TileSet)
            {
                var o = Vanilla.SectionOrigin(IniRole.Theater, it.Theater, s, it.ChangedKeys);
                if (o == Origin.Vanilla) return o;
                var th = Game.Theaters.First(t => t.Id == it.Theater);
                bool files = Vanilla.HasFile(s["FileName"] + "01" + th.Ext);
                it.ChangedKeys.Clear();
                return files ? (Vanilla.KeyIsVanilla(IniRole.Theater, it.Theater, it.Id, "FileName", s["FileName"] ?? "") ? Origin.Changed : Origin.Vanilla) : Origin.Unique;
            }
            Origin r = Origin.Vanilla;
            bool judged = false;
            if (s != null)
            {
                r = Vanilla.SectionOrigin(home == IniRole.Art ? IniRole.Rules : home, null, s, it.ChangedKeys);
                judged = home != IniRole.Art;
                if (r == Origin.Unique) it.ChangedKeys.Clear();
            }
            if (a != null && (r != Origin.Unique || home == IniRole.Art))
            {
                var ch = new List<string>();
                var ao = Vanilla.SectionOrigin(IniRole.Art, null, a, ch);
                if (!judged) r = ao;
                else if (ao != Origin.Vanilla && r == Origin.Vanilla) r = Origin.Changed;
                if (ao == Origin.Changed) it.ChangedKeys.AddRange(ch.Except(it.ChangedKeys));
                judged = true;
            }
            if (!judged)
            {
                // only a name in a list: new if the original has no file with that name either
                if (it.Kind == Kind.Animation || it.Kind == Kind.VoxelAnim) return Vanilla.HasFile(it.Id + ".shp") || Vanilla.HasFile(it.Id + ".vxl") || !Game.Has(it.Id + ".shp") ? Origin.Vanilla : Origin.Unique;
                if (it.Kind == Kind.Sound) return Vanilla.HasFile(it.Id + ".aud") || Vanilla.HasBagSound(it.Id) || Sounds.Find(it.Id) == null ? Origin.Vanilla : Origin.Unique;
            }
            return r;
        }

        public Origin OriginOf(FileUse f) => f.Sample != null ? f.Sample.Origin(Vanilla) : f.File != null ? Vanilla.FileOrigin(f.File) : Origin.Vanilla;
    }
}
