using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TSModInstaller
{
    public enum ItemKind
    {
        Infantry, Vehicle, Aircraft, Building, Weapon, Projectile, Warhead, Animation, Particle, ParticleSystem,
        VoxelAnim, SuperWeapon, Terrain, Smudge, Overlay, Sequence, ArtImage, Other
    }

    public enum ItemAction { Add, Merge, Replace, Skip }

    public class DepInfo
    {
        public string Key;      // e.g. Primary
        public string Name;     // e.g. FalconRailCannon
        public ModItem Item;    // when the mod has it
        public string Where;    // "mod", "game" or "missing"
    }

    public class ModItem
    {
        public bool Selected;                   // the user picked it
        public bool UserEdited;                 // the user changed its Rules or Art lines
        public List<DepInfo> Deps = new List<DepInfo>();
        public string State = "New";            // New, Installed, Installed (different)
        public string Name;
        public ItemKind Kind;
        public string KindReason;
        public ModSection Rules, Art;           // what the mod brings
        public List<string> RulesEdited, ArtEdited; // user edits (null = use the mod's lines)
        public ItemAction RulesAction, ArtAction;
        public string RulesStatus = "", ArtStatus = "";
        public bool Register;                   // add to the list section, e.g. [InfantryTypes]
        public bool AlreadyListed;
        public bool Suggested;                  // made up by us, the mod had no INI for it
        public List<string> Files = new List<string>();   // files of the mod this uses
        public List<string> Problems = new List<string>();
        public List<string> Uses = new List<string>();    // "Primary -> FalconRailCannon (weapon)"
        public string ListName => ModAnalyzer.ListFor(Kind);

        public List<string> RulesLines => RulesEdited ?? Rules?.TrimmedBody();
        public List<string> ArtLines => ArtEdited ?? Art?.TrimmedBody();

        public string StatusText
        {
            get
            {
                var parts = new List<string>();
                if (Rules != null || RulesEdited != null) parts.Add("Rules: " + RulesStatus + " -> " + RulesAction);
                if (Art != null || ArtEdited != null) parts.Add("Art: " + ArtStatus + " -> " + ArtAction);
                if (ListName != null) parts.Add(AlreadyListed ? "already in [" + ListName + "]" : Register ? "add to [" + ListName + "]" : "not listed");
                return string.Join(" | ", parts);
            }
        }
    }

    /// <summary>Works out what a mod adds, how its parts are linked, and what is missing.</summary>
    public class ModAnalyzer
    {
        public ModPackage Mod;
        public GameInstall Game;
        public List<ModItem> Items = new List<ModItem>();
        public List<string> Problems = new List<string>();
        public Dictionary<string, ModItem> ByName = new Dictionary<string, ModItem>(StringComparer.OrdinalIgnoreCase);

        public static string ListFor(ItemKind k)
        {
            switch (k)
            {
                case ItemKind.Infantry: return "InfantryTypes";
                case ItemKind.Vehicle: return "VehicleTypes";
                case ItemKind.Aircraft: return "AircraftTypes";
                case ItemKind.Building: return "BuildingTypes";
                case ItemKind.Weapon: return "Weapons";
                case ItemKind.Projectile: return "Projectiles";
                case ItemKind.Warhead: return "Warheads";
                case ItemKind.Animation: return "Animations";
                case ItemKind.Particle: return "Particles";
                case ItemKind.ParticleSystem: return "ParticleSystems";
                case ItemKind.VoxelAnim: return "VoxelAnims";
                case ItemKind.SuperWeapon: return "SuperWeaponTypes";
                case ItemKind.Terrain: return "TerrainTypes";
                case ItemKind.Smudge: return "SmudgeTypes";
                case ItemKind.Overlay: return "OverlayTypes";
                default: return null;
            }
        }

        public static ItemKind? KindForList(string list)
        {
            foreach (ItemKind k in Enum.GetValues(typeof(ItemKind)))
                if (string.Equals(ListFor(k), list, StringComparison.OrdinalIgnoreCase)) return k;
            return null;
        }

        public static string KindLabel(ItemKind k)
        {
            switch (k)
            {
                case ItemKind.ParticleSystem: return "Particle systems";
                case ItemKind.VoxelAnim: return "Voxel animations";
                case ItemKind.SuperWeapon: return "Super weapons";
                case ItemKind.Sequence: return "Infantry sequences (Art)";
                case ItemKind.ArtImage: return "Images (Art only)";
                case ItemKind.Infantry: return "Infantry";
                case ItemKind.Other: return "Other";
                default: return k + "s";
            }
        }

        public static string KindWord(ItemKind k)
        {
            switch (k)
            {
                case ItemKind.ParticleSystem: return "particle system";
                case ItemKind.VoxelAnim: return "voxel animation";
                case ItemKind.SuperWeapon: return "super weapon";
                case ItemKind.Sequence: return "its infantry sequence";
                case ItemKind.ArtImage: return "an image";
                default: return k.ToString().ToLowerInvariant();
            }
        }

        // keys that point to other entries
        static readonly string[] WeaponKeys = { "Primary", "Secondary", "ElitePrimary", "EliteSecondary", "DeathWeapon", "OccupyWeapon", "EliteOccupyWeapon", "Weapon1", "Weapon2", "Weapon3", "Weapon4", "EliteWeapon1", "EliteWeapon2", "EliteWeapon3", "EliteWeapon4", "WeaponType" };
        static readonly string[] AnimKeys = { "AnimList", "Anim", "Explosion", "Next", "CellAnim", "Trailer", "DeadBodies", "ExpireAnim", "InfDeathAnim", "BounceAnim", "ActiveAnim", "ActiveAnimTwo", "ActiveAnimThree", "ActiveAnimFour", "IdleAnim", "SpecialAnim", "SpecialAnimTwo", "ProductionAnim", "DebrisAnims", "DestroyAnim", "MetallicDebris", "Spawns", "TrailerAnim", "OpenTopAnim", "DeployingAnim", "UnderDoorAnim" };
        static readonly string[] SystemKeys = { "AttachedParticleSystem", "ParticleSystem", "DamageParticleSystems", "DestroyParticleSystems", "NaturalParticleSystem", "RefinerySmokeParticleSystem", "Particles" };
        static readonly string[] ParticleKeys = { "HoldsWhat", "NextParticle", "Particle" };
        static readonly string[] VoxelAnimKeys = { "DebrisTypes", "Debris", "VoxelAnim" };

        const string LocoWalk = "{4A582744-9839-11d1-B709-00A024DDAFD1}";
        const string LocoFly = "{4A582746-9839-11d1-B709-00A024DDAFD1}";
        const string LocoJumpjet = "{92612C46-F71F-11d1-AC9F-006008055BB5}";

        static readonly string[] ViniferaKeys = { "CellSpread", "PercentAtMax", "IsElectricBolt", "ShakeXlo", "ShakeXhi", "ShakeYlo", "ShakeYhi", "CellAnim", "CellAnimChance", "Mechanic", "EBoltColor1", "EBoltColor2", "EBoltColor3", "ElectricBoltSegmentCount", "Armor=medium" };

        /// <summary>Lines that point to other entries: ((key, kind), target).</summary>
        static IEnumerable<KeyValuePair<KeyValuePair<string, ItemKind>, string>> Refs(IEnumerable<KeyValuePair<string, string>> pairs, ItemKind ownKind)
        {
            foreach (var p in pairs)
            {
                ItemKind? k = null;
                if (WeaponKeys.Contains(p.Key, StringComparer.OrdinalIgnoreCase)) k = ItemKind.Weapon;
                else if (p.Key.Equals("Projectile", StringComparison.OrdinalIgnoreCase)) k = ItemKind.Projectile;
                else if (p.Key.Equals("Warhead", StringComparison.OrdinalIgnoreCase)) k = ItemKind.Warhead;
                else if (AnimKeys.Contains(p.Key, StringComparer.OrdinalIgnoreCase)) k = ItemKind.Animation;
                else if (SystemKeys.Contains(p.Key, StringComparer.OrdinalIgnoreCase)) k = ItemKind.ParticleSystem;
                else if (ParticleKeys.Contains(p.Key, StringComparer.OrdinalIgnoreCase)) k = ItemKind.Particle;
                else if (VoxelAnimKeys.Contains(p.Key, StringComparer.OrdinalIgnoreCase)) k = ItemKind.VoxelAnim;
                else if (p.Key.Equals("Sequence", StringComparison.OrdinalIgnoreCase)) k = ItemKind.Sequence;
                else if (p.Key.Equals("Image", StringComparison.OrdinalIgnoreCase) && ownKind != ItemKind.Animation) k = ItemKind.ArtImage;
                if (k == null) continue;
                foreach (var target in Text.SplitList(p.Value))
                {
                    if (target.Equals("none", StringComparison.OrdinalIgnoreCase) || target.StartsWith("{")) continue;
                    yield return new KeyValuePair<KeyValuePair<string, ItemKind>, string>(new KeyValuePair<string, ItemKind>(p.Key, k.Value), target);
                }
            }
        }

        static IEnumerable<KeyValuePair<string, string>> PairsOf(List<string> lines)
        {
            if (lines == null) yield break;
            foreach (var l in lines) { var kv = IniDocument.ParseKey(l); if (kv != null) yield return kv.Value; }
        }

        /// <summary>After the user edits an entry: work out again what it uses and what everything needs.</summary>
        public void Refresh(ModItem it)
        {
            it.Uses.Clear();
            foreach (var r in Refs(PairsOf(it.RulesLines), it.Kind).Concat(Refs(PairsOf(it.ArtLines), it.Kind)))
                it.Uses.Add(r.Key.Key + " -> " + r.Value);
            BuildDeps();
        }

        /// <summary>Makes a new infantry sequence entry (a copy), for "New sequence".</summary>
        public ModItem AddSequence(string name, List<string> lines)
        {
            var it = Item(name);
            it.Kind = ItemKind.Sequence;
            it.KindReason = "you made it with New sequence";
            it.Art = new ModSection { Name = name, Role = IniRole.Art, SourceFile = "(new)" };
            it.ArtEdited = lines;
            it.ArtStatus = GArt.HasSection(name) ? "already in your Art, different" : "new";
            it.ArtAction = GArt.HasSection(name) ? ItemAction.Merge : ItemAction.Add;
            it.State = "New";
            return it;
        }

        /// <summary>All entries (game Art and the mod) that use this sequence, except one.</summary>
        public List<string> SequenceUsers(string sequence, ModItem except)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(sequence)) return res;
            foreach (var it in Items)
                if (it != except && string.Equals(PairsOf(it.ArtLines).FirstOrDefault(p => p.Key.Equals("Sequence", StringComparison.OrdinalIgnoreCase)).Value, sequence, StringComparison.OrdinalIgnoreCase))
                    res.Add(it.Name + " (mod)");
            foreach (var sec in GArt.SectionNames)
            {
                if (except != null && sec.Equals(except.Name, StringComparison.OrdinalIgnoreCase)) continue;
                if (ByName.ContainsKey(sec)) continue;
                if (string.Equals(GArt.Get(sec, "Sequence"), sequence, StringComparison.OrdinalIgnoreCase)) res.Add(sec);
            }
            return res;
        }

        public bool NameTaken(string name) => ByName.ContainsKey(name) || GArt.HasSection(name) || GRules.HasSection(name);

        public static bool CheckVinifera = true;

        public static ModAnalyzer Run(ModPackage mod, GameInstall game)
        {
            var a = new ModAnalyzer { Mod = mod, Game = game };
            a.Build();
            return a;
        }

        IniDocument GRules => Game?.Rules ?? new IniDocument();
        IniDocument GArt => Game?.Art ?? new IniDocument();

        ModItem Item(string name)
        {
            ModItem it;
            if (!ByName.TryGetValue(name, out it))
            {
                it = new ModItem { Name = name, Kind = ItemKind.Other };
                ByName[name] = it;
                Items.Add(it);
            }
            return it;
        }

        void Build()
        {
            // a mod can be analysed again (other INI choices, game folder ready): start clean
            foreach (var f in Mod.Files) f.UsedBy.Clear();

            // 1. collect sections (first copy wins, later different copies are reported)
            foreach (var ini in Mod.Inis.Where(i => i.Use))
                foreach (var s in ini.Sections)
                {
                    var it = Item(s.Name);
                    if (s.Role == IniRole.Rules)
                    {
                        if (it.Rules == null) it.Rules = s;
                        else if (!IsSubset(s.Pairs(), it.Rules.Pairs())) Problems.Add("[" + s.Name + "] is in two files with different values (" + it.Rules.SourceFile + " and " + s.SourceFile + "). I use the first one.");
                    }
                    else if (s.Role == IniRole.Art)
                    {
                        if (it.Art == null) it.Art = s;
                        else if (!IsSubset(s.Pairs(), it.Art.Pairs())) Problems.Add("[" + s.Name + "] (Art) is in two files with different values (" + it.Art.SourceFile + " and " + s.SourceFile + "). I use the first one.");
                    }
                }

            // 2. what the mod says about lists
            var listed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var looseNoList = new List<string>();
            foreach (var ini in Mod.Inis.Where(i => i.Use))
            {
                foreach (var e in ini.ListEntries)
                {
                    if (e.Key == "") looseNoList.Add(e.Value);
                    else listed[e.Value] = e.Key;
                }
                foreach (var d in ini.Declared) listed[d.Key] = d.Value;
            }
            foreach (var kv in listed)
            {
                var k = KindForList(kv.Value);
                if (k == null) continue;
                var it = Item(kv.Key);
                it.Kind = k.Value; it.KindReason = "the mod lists it in [" + kv.Value + "]";
            }

            // 3. references between sections
            var refKind = new Dictionary<string, ItemKind>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in Items.ToList())
            {
                foreach (var sec in new[] { it.Rules, it.Art })
                {
                    if (sec == null) continue;
                    foreach (var r in Refs(sec.Pairs(), it.Kind))
                    {
                        if (!refKind.ContainsKey(r.Value)) refKind[r.Value] = r.Key.Value;
                        it.Uses.Add(r.Key.Key + " -> " + r.Value);
                    }
                }
            }

            // 4. decide the kind of everything not decided yet
            foreach (var it in Items)
            {
                if (it.KindReason != null) continue;
                // already in a list in the game?
                foreach (var list in ModPackage.ListNames)
                    if (GRules.HasSection(list) && GRules.ListContains(list, it.Name))
                    {
                        var k = KindForList(list);
                        if (k != null) { it.Kind = k.Value; it.KindReason = "your game lists it in [" + list + "]"; break; }
                    }
                if (it.KindReason != null) continue;
                ItemKind rk;
                if (refKind.TryGetValue(it.Name, out rk) && !(rk == ItemKind.ArtImage && it.Rules != null))
                {
                    it.Kind = rk;
                    it.KindReason = "another entry uses it as " + KindWord(rk);
                    if (rk == ItemKind.ArtImage && it.Rules == null && it.Art != null && LooksLikeAnim(it.Art.Dict())) { it.Kind = ItemKind.ArtImage; }
                    continue;
                }
                var g = GuessByKeys(it);
                it.Kind = g.Key; it.KindReason = g.Value;
            }
            // loose "123=NAME" lines with no list named: use the kind we found
            foreach (var n in looseNoList)
            {
                ModItem it;
                if (ByName.TryGetValue(n, out it) && it.ListName != null && it.KindReason != null && !it.KindReason.StartsWith("the mod lists"))
                    it.KindReason += " (the mod has a number line for it)";
            }

            LinkFiles();
            SuggestForLooseFiles();
            foreach (var it in Items.Where(i => i.Suggested || i.RulesEdited != null || i.ArtEdited != null))
            {
                it.Uses.Clear();
                foreach (var r in Refs(PairsOf(it.RulesLines), it.Kind).Concat(Refs(PairsOf(it.ArtLines), it.Kind)))
                    it.Uses.Add(r.Key.Key + " -> " + r.Value);
            }
            CheckAgainstGame(refKind);
            BuildDeps();
            Items = Items.OrderBy(i => (int)i.Kind).ThenBy(i => Order(i)).ToList();

            // what is picked at the start: with units, the user picks them; without units (a patch), everything
            bool hasUnits = Items.Any(i => IsUnit(i.Kind));
            foreach (var it in Items) it.Selected = !hasUnits;
            if (!hasUnits) foreach (var f in Mod.Files.Where(f => f.Eligible && f.UsedBy.Count == 0)) f.ExtraTicked = true;
            PickOtherIniTargets();
        }

        void PickOtherIniTargets()
        {
            if (Game == null) return;
            var gameInis = Game.LooseIniFiles();
            foreach (var ini in Mod.Inis.Where(i => i.Role == IniRole.Other && i.TargetIni == null))
            {
                var m = System.Text.RegularExpressions.Regex.Match(Text.FileName(ini.RelPath).ToLowerInvariant(), "^[a-z]+");
                if (!m.Success) continue;
                var target = gameInis.FirstOrDefault(g => System.IO.Path.GetFileName(g).ToLowerInvariant().StartsWith(m.Value));
                if (target == null) { ini.RoleReason = "no " + m.Value + "*.ini in your game, so not used"; continue; }
                ini.TargetIni = target;
                ini.Use = true;
                ini.RoleReason = "file name, goes into " + Game.Rel(target);
            }
        }

        /// <summary>For each entry: what it needs, and if the mod or the game has it.</summary>
        public void BuildDeps()
        {
            foreach (var it in Items)
            {
                it.Deps.Clear();
                foreach (var u in it.Uses.Distinct())
                {
                    int arrow = u.IndexOf(" -> ");
                    var d = new DepInfo { Key = u.Substring(0, arrow), Name = u.Substring(arrow + 4) };
                    ModItem mi;
                    if (ByName.TryGetValue(d.Name, out mi) && mi != it) { d.Item = mi; d.Where = "mod"; }
                    else if (mi == it) continue;
                    else if (GRules.HasSection(d.Name) || GArt.HasSection(d.Name) || (Game != null && Game.GameHasFile(d.Name + ".shp"))) d.Where = "game";
                    else d.Where = "missing";
                    it.Deps.Add(d);
                }
                bool anyExists = (it.RulesLines != null && GRules.HasSection(it.Name)) || (it.ArtLines != null && GArt.HasSection(it.Name));
                bool allSame = (it.RulesLines == null || it.RulesStatus == "already the same") && (it.ArtLines == null || it.ArtStatus == "already the same")
                               && (it.ListName == null || it.AlreadyListed || !it.Register);
                it.State = !anyExists ? "New" : allSame ? "Installed" : "Installed (different)";
            }
        }

        /// <summary>The picked entries and everything they need from the mod.</summary>
        public HashSet<ModItem> Effective()
        {
            var set = new HashSet<ModItem>();
            var stack = new Stack<ModItem>(Items.Where(i => i.Selected));
            while (stack.Count > 0)
            {
                var it = stack.Pop();
                if (!set.Add(it)) continue;
                foreach (var d in it.Deps) if (d.Item != null) stack.Push(d.Item);
            }
            return set;
        }

        /// <summary>Who picked this entry: itself, or the picked entries that need it.</summary>
        public List<ModItem> NeededBy(ModItem target)
        {
            return Items.Where(i => i.Selected && i != target && Closure(i).Contains(target)).ToList();
        }

        HashSet<ModItem> Closure(ModItem start)
        {
            var set = new HashSet<ModItem>();
            var stack = new Stack<ModItem>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var it = stack.Pop();
                if (!set.Add(it)) continue;
                foreach (var d in it.Deps) if (d.Item != null) stack.Push(d.Item);
            }
            return set;
        }

        /// <summary>Files to copy: files of picked entries, plus files no entry uses that the user ticked.</summary>
        public List<ModFile> FilesToInstall()
        {
            var eff = Effective();
            var names = new HashSet<string>(eff.Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
            return Mod.Files.Where(f => f.Eligible && (f.UsedBy.Any(names.Contains) || (f.UsedBy.Count == 0 && f.ExtraTicked))).ToList();
        }

        int Order(ModItem it)
        {
            // keep the mod's own order inside each group
            int i = 0;
            foreach (var ini in Mod.Inis) foreach (var s in ini.Sections) { if (s.Name.Equals(it.Name, StringComparison.OrdinalIgnoreCase)) return i; i++; }
            return int.MaxValue;
        }

        static bool LooksLikeAnim(Dictionary<string, string> art)
        {
            return new[] { "Normalized", "Translucent", "AnimLow", "AnimHigh", "Rate", "Flat", "LoopEnd", "LoopCount", "Next", "Start", "End", "UseNormalLight", "AnimPalette", "Report" }
                .Any(art.ContainsKey);
        }

        KeyValuePair<ItemKind, string> GuessByKeys(ModItem it)
        {
            var r = it.Rules?.Dict() ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var art = it.Art?.Dict() ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Func<ItemKind, string, KeyValuePair<ItemKind, string>> res = (k, why) => new KeyValuePair<ItemKind, string>(k, why);

            if (it.Rules == null && it.Art != null)
            {
                if (art.ContainsKey("Ready") && (art.ContainsKey("Walk") || art.ContainsKey("Die1"))) return res(ItemKind.Sequence, "it has infantry frame lines (Ready, Walk...)");
                if (LooksLikeAnim(art)) return res(ItemKind.Animation, "its Art looks like an animation");
                if (art.ContainsKey("Sequence")) return res(ItemKind.Infantry, "its Art has a Sequence");
                if (art.ContainsKey("Voxel")) return res(ItemKind.Vehicle, "its Art is a voxel");
                return res(ItemKind.ArtImage, "it is only in Art");
            }
            if (r.ContainsKey("Verses")) return res(ItemKind.Warhead, "it has Verses=");
            if (r.ContainsKey("Projectile") || (r.ContainsKey("Damage") && r.ContainsKey("ROF"))) return res(ItemKind.Weapon, "it has Projectile/Damage/ROF");
            if (r.ContainsKey("HoldsWhat")) return res(ItemKind.ParticleSystem, "it has HoldsWhat=");
            if (r.ContainsKey("BehavesLike")) return res(ItemKind.Particle, "it has BehavesLike=");
            string loco = r.Get("Locomotor") ?? art.Get("Locomotor") ?? "";
            string cat = r.Get("Category") ?? "";
            bool infArt = art.ContainsKey("Sequence");
            if (cat.Equals("Soldier", StringComparison.OrdinalIgnoreCase) || cat.Equals("Civilian", StringComparison.OrdinalIgnoreCase) || cat.Equals("VIP", StringComparison.OrdinalIgnoreCase))
                return res(ItemKind.Infantry, "Category=" + cat);
            if (loco.Equals(LocoWalk, StringComparison.OrdinalIgnoreCase)) return res(ItemKind.Infantry, "it walks (infantry locomotor)");
            if (loco.Equals(LocoJumpjet, StringComparison.OrdinalIgnoreCase)) return res(infArt ? ItemKind.Infantry : ItemKind.Vehicle, "jumpjet locomotor");
            if (loco.Equals(LocoFly, StringComparison.OrdinalIgnoreCase) || cat.Equals("AirPower", StringComparison.OrdinalIgnoreCase)) return res(ItemKind.Aircraft, "it flies");
            if (r.ContainsKey("BuildCat") || r.ContainsKey("Power") || art.ContainsKey("Foundation") || r.ContainsKey("Factory")) return res(ItemKind.Building, "it has building keys");
            if (infArt) return res(ItemKind.Infantry, "its Art has a Sequence");
            if (art.ContainsKey("Voxel") || loco.Length > 0) return res(ItemKind.Vehicle, "voxel or vehicle locomotor");
            if (r.ContainsKey("Strength")) return res(ItemKind.Vehicle, "it has Strength (guess)");
            if (new[] { "ROT", "Arcing", "AA", "AG", "Inviso", "High", "Vertical", "Proximity", "Ranged", "Dropping", "Inaccurate", "Floater" }.Any(r.ContainsKey))
                return res(ItemKind.Projectile, "it has projectile keys");
            return res(ItemKind.Other, "I could not tell");
        }

        /// <summary>True when every key of a also has the same value in b (a helper file that repeats part of the main file).</summary>
        static bool IsSubset(List<KeyValuePair<string, string>> a, List<KeyValuePair<string, string>> b)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in b) if (!d.ContainsKey(kv.Key)) d[kv.Key] = kv.Value;
            return a.All(kv => d.ContainsKey(kv.Key) && string.Equals(d[kv.Key].Trim(), kv.Value.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        static bool SamePairs(List<KeyValuePair<string, string>> a, List<KeyValuePair<string, string>> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!a[i].Key.Equals(b[i].Key, StringComparison.OrdinalIgnoreCase) || a[i].Value != b[i].Value) return false;
            return true;
        }

        static bool SameDict(Dictionary<string, string> mod, Dictionary<string, string> game, bool modIsWhole)
        {
            foreach (var kv in mod)
            {
                string gv;
                if (!game.TryGetValue(kv.Key, out gv) || !string.Equals(gv.Trim(), kv.Value.Trim(), StringComparison.OrdinalIgnoreCase)) return false;
            }
            return !modIsWhole || game.Count == mod.Count;
        }

        public static bool IsUnit(ItemKind k) => k == ItemKind.Infantry || k == ItemKind.Vehicle || k == ItemKind.Aircraft || k == ItemKind.Building;

        public string ImageOf(ModItem it)
        {
            return it.Art?.Get("Image") ?? it.Rules?.Get("Image") ?? GArt.Get(it.Name, "Image") ?? GRules.Get(it.Name, "Image") ?? it.Name;
        }

        void Link(ModItem it, string fileName)
        {
            var f = Mod.FindFile(fileName);
            if (f == null) return;
            if (!it.Files.Contains(f.Name)) it.Files.Add(f.Name);
            if (!f.UsedBy.Contains(it.Name)) f.UsedBy.Add(it.Name);
        }

        /// <summary>Connects SHP, VXL and HVA files to the entries that use them.</summary>
        void LinkFiles()
        {
            foreach (var it in Items)
            {
                string img = ImageOf(it);
                switch (it.Kind)
                {
                    case ItemKind.Infantry:
                    case ItemKind.Building:
                    case ItemKind.Animation:
                    case ItemKind.ArtImage:
                    case ItemKind.Terrain:
                    case ItemKind.Smudge:
                    case ItemKind.Overlay:
                    case ItemKind.Particle:
                        foreach (var ext in new[] { ".shp", ".tem", ".sno", ".urb", ".des", ".lun", ".ubn" }) Link(it, img + ext);
                        if (it.Kind == ItemKind.Building) foreach (var suf in new[] { "make", "_a", "_b", "bib" }) Link(it, img + suf + ".shp");
                        break;
                    case ItemKind.Vehicle:
                    case ItemKind.Aircraft:
                    case ItemKind.VoxelAnim:
                    case ItemKind.Projectile:
                        foreach (var suf in new[] { "", "tur", "barl" }) { Link(it, img + suf + ".vxl"); Link(it, img + suf + ".hva"); }
                        Link(it, img + ".shp");
                        break;
                }
                foreach (var key in new[] { "Cameo", "AltCameo" })
                {
                    string c = it.Art?.Get(key) ?? it.Rules?.Get(key);
                    if (c != null) Link(it, c + ".shp");
                }
            }
        }

        /// <summary>SHP/VXL files that no entry uses: when the mod has no INI for them, suggest entries.</summary>
        void SuggestForLooseFiles()
        {
            var unused = Mod.Files.Where(f => f.Eligible && (f.Ext == ".shp" || f.Ext == ".vxl") && f.UsedBy.Count == 0).ToList();
            if (unused.Count == 0) return;

            // cameos first, so units made below can use them
            var cameos = unused.Where(f => f.IsShp && IsCameo(f)).ToList();
            foreach (var f in unused.Where(f => !cameos.Contains(f)))
            {
                string name = Text.Stem(f.Name).ToUpperInvariant();
                if (f.Ext == ".vxl")
                {
                    if (name.EndsWith("TUR") || name.EndsWith("BARL")) continue;
                    SuggestVehicle(name, f);
                    continue;
                }
                if (!f.IsShp) continue;
                if (f.ShpFrames >= 100 && f.ShpWidth >= 24) SuggestInfantry(name, f);
                else SuggestAnimation(name, f);
            }
            foreach (var f in cameos)
            {
                if (f.UsedBy.Count > 0) continue;
                // which unit is it for? the four letters before ICON often match the unit name
                string stem = Text.Stem(f.Name).ToUpperInvariant();
                string key = stem.Length > 4 ? stem.Substring(0, 4) : stem;
                var match = Items.Where(i => IsUnit(i.Kind) && (i.ArtLines == null || Dict(i.ArtLines).Get("Cameo") == null || i.Suggested) && i.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (match.Count == 1)
                {
                    var it = match[0];
                    var lines = it.ArtLines ?? new List<string>();
                    lines = lines.Where(l => IniDocument.ParseKey(l)?.Key.Equals("Cameo", StringComparison.OrdinalIgnoreCase) != true).ToList();
                    lines.Insert(0, "Cameo=" + stem);
                    it.ArtEdited = lines;
                    if (it.Art == null) it.Art = new ModSection { Name = it.Name, Role = IniRole.Art, SourceFile = "(suggested)" };
                    it.Problems.Add("Suggested: Cameo=" + stem + " (from the file name " + f.Name + ")");
                    Link(it, f.Name);
                }
                else Problems.Add(f.Name + " looks like a cameo but no unit uses it. Add Cameo=" + stem + " to a unit's Art.");
            }
        }

        static bool IsCameo(ModFile f)
        {
            string s = Text.Stem(f.Name).ToLowerInvariant();
            return (s.EndsWith("icon") || s.EndsWith("uico")) && f.ShpFrames <= 2 && f.ShpWidth <= 80 && f.ShpHeight <= 64;
        }

        ModItem NewSuggested(string name, ItemKind kind, string why)
        {
            var it = Item(name);
            it.Kind = kind; it.KindReason = why; it.Suggested = true;
            return it;
        }

        static List<string> CopyBody(IniDocument doc, string section, params string[] drop)
        {
            if (!doc.HasSection(section)) return null;
            return doc.GetBody(section).Where(l =>
            {
                var kv = IniDocument.ParseKey(l);
                return kv == null ? l.Trim().Length > 0 && !l.Trim().StartsWith(";") : !drop.Contains(kv.Value.Key, StringComparer.OrdinalIgnoreCase);
            }).ToList();
        }

        void SuggestInfantry(string name, ModFile f)
        {
            var it = NewSuggested(name, ItemKind.Infantry, "big SHP with " + f.ShpFrames + " frames and no INI: looks like infantry");
            var rules = CopyBody(GRules, "E1", "Name", "Image", "AllowedToStartInMultiplayer") ?? new List<string>
            {
                "Category=Soldier", "Primary=Minigun", "Strength=125", "Armor=none", "TechLevel=1", "Sight=4", "Speed=4", "Owner=GDI,Nod",
                "Cost=120", "Points=5", "Pip=white", "Locomotor=" + LocoWalk, "MovementZone=Infantry", "PhysicalSize=1"
            };
            rules.Insert(0, "Name=" + name);
            it.RulesEdited = rules;
            // a sequence file next to it?
            string seq = null;
            foreach (var ini in Mod.Inis)
                foreach (var s in ini.Sections)
                    if (s.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) && s.Name.EndsWith("Sequence", StringComparison.OrdinalIgnoreCase)) seq = s.Name;
            string cameo = Mod.Files.Where(x => x.IsShp && IsCameo(x) && name.IndexOf(Text.Stem(x.Name).Substring(0, Math.Min(4, Text.Stem(x.Name).Length)), StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(x => Text.Stem(x.Name).ToUpperInvariant()).FirstOrDefault();
            it.ArtEdited = new List<string> { "Cameo=" + (cameo ?? "E1ICON"), "Sequence=" + (seq ?? "E1Sequence"), "Crawls=yes", "Remapable=yes", "FireUp=2" };
            it.Rules = new ModSection { Name = name, Role = IniRole.Rules, SourceFile = "(suggested)" };
            it.Art = new ModSection { Name = name, Role = IniRole.Art, SourceFile = "(suggested)" };
            it.Problems.Add("Suggested: the mod had no Rules for " + name + ". I copied the values of E1 (Light Infantry). Please check them" + (seq == null ? ", and the Sequence: E1Sequence only fits if the frames are laid out like E1." : "."));
            Link(it, f.Name);
            if (cameo != null) Link(it, cameo + ".shp");
        }

        void SuggestAnimation(string name, ModFile f)
        {
            var it = NewSuggested(name, ItemKind.Animation, "small SHP (" + f.ShpFrames + " frames) and no INI: looks like an animation");
            it.ArtEdited = new List<string> { "Normalized=yes", "Translucent=yes" };
            it.Art = new ModSection { Name = name, Role = IniRole.Art, SourceFile = "(suggested)" };
            it.Problems.Add("Suggested: the mod had no Art for " + name + ". I added a simple animation entry.");
            Link(it, f.Name);
        }

        void SuggestVehicle(string name, ModFile f)
        {
            var it = NewSuggested(name, ItemKind.Vehicle, "voxel file and no INI: looks like a vehicle");
            string template = Game != null && Game.Kind != GameKind.TiberianSun ? "MTNK" : "BGGY";
            var rules = CopyBody(GRules, template, "Name", "Image") ?? new List<string> { "Strength=200", "Armor=light", "TechLevel=1", "Speed=6", "Owner=GDI,Nod", "Cost=500", "Locomotor={4A582741-9839-11d1-B709-00A024DDAFD1}", "MovementZone=Normal" };
            rules.Insert(0, "Name=" + name);
            it.RulesEdited = rules;
            it.ArtEdited = new List<string> { "Voxel=yes", "Remapable=yes" };
            if (Mod.FindFile(name + "tur.vxl") != null) it.ArtEdited.Add("Turret=yes");
            it.Rules = new ModSection { Name = name, Role = IniRole.Rules, SourceFile = "(suggested)" };
            it.Art = new ModSection { Name = name, Role = IniRole.Art, SourceFile = "(suggested)" };
            it.Problems.Add("Suggested: the mod had no Rules for " + name + ". I copied the values of " + template + ". Please check them.");
            Link(it, f.Name);
            Link(it, name + ".hva");
            Link(it, name + "tur.vxl"); Link(it, name + "tur.hva");
        }

        bool ExistsAnywhere(string name)
        {
            return ByName.ContainsKey(name) || GRules.HasSection(name) || GArt.HasSection(name);
        }

        /// <summary>Compares with the game: new or already there, missing parts, Vinifera keys.</summary>
        void CheckAgainstGame(Dictionary<string, ItemKind> refKind)
        {
            foreach (var it in Items)
            {
                if (it.RulesLines != null)
                {
                    if (!GRules.HasSection(it.Name)) { it.RulesStatus = "new"; it.RulesAction = ItemAction.Add; }
                    else if (SameDict(Dict(it.RulesLines), GRules.GetDict(it.Name), false)) { it.RulesStatus = "already the same"; it.RulesAction = ItemAction.Skip; }
                    else { it.RulesStatus = "already in your Rules, different"; it.RulesAction = ItemAction.Merge; }
                }
                if (it.ArtLines != null)
                {
                    if (!GArt.HasSection(it.Name)) { it.ArtStatus = "new"; it.ArtAction = ItemAction.Add; }
                    else if (SameDict(Dict(it.ArtLines), GArt.GetDict(it.Name), false)) { it.ArtStatus = "already the same"; it.ArtAction = ItemAction.Skip; }
                    else { it.ArtStatus = "already in your Art, different"; it.ArtAction = ItemAction.Merge; }
                }
                string list = it.ListName;
                if (list != null)
                {
                    it.AlreadyListed = GRules.HasSection(list) && GRules.ListContains(list, it.Name);
                    // Weapons and Projectiles lists are optional in TS: only use them if the game has them
                    bool optional = it.Kind == ItemKind.Weapon || it.Kind == ItemKind.Projectile;
                    it.Register = !it.AlreadyListed && (!optional || GRules.HasSection(list));
                }

                // things it uses that nobody has
                foreach (var u in it.Uses)
                {
                    int arrow = u.IndexOf(" -> ");
                    string key = u.Substring(0, arrow), target = u.Substring(arrow + 4);
                    if (key.Equals("Image", StringComparison.OrdinalIgnoreCase) || key.Equals("Sequence", StringComparison.OrdinalIgnoreCase) && GArt.HasSection(target)) continue;
                    if (AnimKeys.Contains(key, StringComparer.OrdinalIgnoreCase) && Game?.GameFileIds != null && Game.GameHasFile(target + ".shp")) continue;
                    if (!ExistsAnywhere(target) && !IsBuiltIn(key, target))
                        it.Problems.Add(target + " (used by " + key + "=) is not in this mod and not in your " + (Game?.RulesName ?? "Rules") + ".");
                }

                // files it needs
                if (Game?.GameFileIds != null && (IsUnit(it.Kind) || it.Kind == ItemKind.Animation))
                {
                    string img = ImageOf(it);
                    bool voxel = (it.ArtLines != null && Dict(it.ArtLines).Get("Voxel")?.StartsWith("y", StringComparison.OrdinalIgnoreCase) == true)
                                 || GArt.Get(it.Name, "Voxel")?.StartsWith("y", StringComparison.OrdinalIgnoreCase) == true;
                    if (it.Kind == ItemKind.Building) { }
                    else if (voxel) { if (Mod.FindFile(img + ".vxl") == null && !Game.GameHasFile(img + ".vxl")) it.Problems.Add("Missing file " + img.ToLowerInvariant() + ".vxl (not in the mod or the game)."); }
                    else if (Mod.FindFile(img + ".shp") == null && !Game.GameHasFile(img + ".shp")) it.Problems.Add("Missing file " + img.ToLowerInvariant() + ".shp (not in the mod or the game).");
                    string cam = it.ArtLines != null ? Dict(it.ArtLines).Get("Cameo") : null;
                    if (cam != null && Mod.FindFile(cam + ".shp") == null && !Game.GameHasFile(cam + ".shp")) it.Problems.Add("Missing cameo " + cam.ToLowerInvariant() + ".shp (not in the mod or the game).");
                }

                if (CheckVinifera && (Game == null || !Game.HasVinifera))
                {
                    var all = (it.RulesLines ?? new List<string>()).Concat(it.ArtLines ?? new List<string>()).Select(l => IniDocument.ParseKey(l)).Where(k => k != null).Select(k => k.Value).ToList();
                    var vk = all.Where(k => ViniferaKeys.Contains(k.Key, StringComparer.OrdinalIgnoreCase) || ViniferaKeys.Contains(k.Key + "=" + k.Value, StringComparer.OrdinalIgnoreCase)).Select(k => k.Key).Distinct().ToList();
                    if (vk.Count > 0 && Game?.Kind != GameKind.YurisRevenge && Game?.Kind != GameKind.RedAlert2)
                        it.Problems.Add("Uses " + string.Join(", ", vk) + ", which needs Vinifera (I don't see Vinifera.dll in your game folder).");
                }
                if (it.Kind == ItemKind.Other && (it.RulesLines != null))
                    it.Problems.Add("I could not tell what kind of entry this is. It is added to Rules but not to any list.");
            }
            foreach (var f in Mod.Files.Where(f => f.Eligible && f.UsedBy.Count == 0 && (f.Ext == ".shp" || f.Ext == ".vxl" || f.Ext == ".hva")))
                if ((f.Info ?? "").IndexOf("not used by any entry", StringComparison.Ordinal) < 0) f.Info = (f.Info ?? "") + " - not used by any entry";
        }

        static bool IsBuiltIn(string key, string target)
        {
            // weapon/warhead names that live in the game exe or are common placeholders
            return target.Length <= 2;
        }

        static Dictionary<string, string> Dict(List<string> lines)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in lines) { var kv = IniDocument.ParseKey(l); if (kv != null && !d.ContainsKey(kv.Value.Key)) d[kv.Value.Key] = kv.Value.Value; }
            return d;
        }

        public string Summary()
        {
            var sb = new StringBuilder();
            foreach (var g in Items.GroupBy(i => i.Kind))
                sb.AppendLine(KindLabel(g.Key) + ": " + g.Count());
            return sb.ToString();
        }
    }
}
