using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModBridge
{
    public enum Kind
    {
        Infantry, Vehicle, Aircraft, Building, SuperWeapon, Weapon, Projectile, Warhead, Animation, VoxelAnim, Particle, ParticleSystem,
        Terrain, Overlay, Smudge, Tiberium, TileSet, Sound, Eva, Music, Sequence, House, Side, Extension, Other
    }

    /// <summary>What the tool knows about each kind of entry.</summary>
    public class KindInfo
    {
        public Kind Kind;
        public string One, Many, List; // List = the rules section that lists them
        public IniRole Home;           // where the main section is

        static KindInfo K(Kind k, string one, string many, string list, IniRole home = IniRole.Rules) => new KindInfo { Kind = k, One = one, Many = many, List = list, Home = home };
        public static readonly KindInfo[] All =
        {
            K(Kind.Infantry, "Infantry", "Infantry", "InfantryTypes"),
            K(Kind.Vehicle, "Vehicle", "Vehicles", "VehicleTypes"),
            K(Kind.Aircraft, "Aircraft", "Aircraft", "AircraftTypes"),
            K(Kind.Building, "Building", "Buildings", "BuildingTypes"),
            K(Kind.SuperWeapon, "Superweapon", "Superweapons", "SuperWeaponTypes"),
            K(Kind.Weapon, "Weapon", "Weapons", null),
            K(Kind.Projectile, "Projectile", "Projectiles", null),
            K(Kind.Warhead, "Warhead", "Warheads", "Warheads"),
            K(Kind.Animation, "Animation", "Animations", "Animations", IniRole.Art),
            K(Kind.VoxelAnim, "Voxel debris", "Voxel debris", "VoxelAnims"),
            K(Kind.Particle, "Particle", "Particles", "Particles"),
            K(Kind.ParticleSystem, "Particle system", "Particle systems", "ParticleSystems"),
            K(Kind.Terrain, "Tree or prop", "Trees and props", "TerrainTypes"),
            K(Kind.Overlay, "Overlay", "Overlays", "OverlayTypes"),
            K(Kind.Smudge, "Smudge", "Smudges", "SmudgeTypes"),
            K(Kind.Tiberium, "Tiberium / ore", "Tiberium and ore", "Tiberiums"),
            K(Kind.TileSet, "Tile set", "Terrain tiles", null, IniRole.Theater),
            K(Kind.Sound, "Sound", "Sounds and voices", "SoundList", IniRole.Sound),
            K(Kind.Eva, "EVA message", "EVA messages", "DialogList", IniRole.Eva),
            K(Kind.Music, "Music track", "Music", "Themes", IniRole.Theme),
            K(Kind.Sequence, "Infantry sequence", "Infantry sequences", null, IniRole.Art),
            K(Kind.House, "House / country", "Houses and countries", "Houses"),
            K(Kind.Side, "Side", "Sides", "Sides"),
            K(Kind.Extension, "Engine extra", "Engine extras", null),
            K(Kind.Other, "Other", "Other", null)
        };
        static readonly Dictionary<Kind, KindInfo> by = All.ToDictionary(k => k.Kind);
        public static KindInfo Of(Kind k) => by[k];

        public static bool IsTechno(Kind k) => k == Kind.Infantry || k == Kind.Vehicle || k == Kind.Aircraft || k == Kind.Building;
        public static string ListOf(Kind k, GameKind g) => k == Kind.House && g != GameKind.TiberianSun ? "Countries" : by[k].List;

        /// <summary>Order in lists matters on the map or in the game, so new ones may only go at the end.</summary>
        public static bool ListIsIndexed(Kind k) => k == Kind.Overlay || k == Kind.Tiberium || k == Kind.House || k == Kind.Side;
    }

    /// <summary>What the value of a key points at.</summary>
    public class KeyRule
    {
        public Kind[] To;      // kinds it can name, in order of likelihood
        public bool Soft;      // it only mentions the other entry (Prerequisite, Owner): not part of the mod by itself
        public string FileExt; // it names a file directly
        public string What;    // plain words for the user
    }

    /// <summary>Which INI keys point at other entries or files, from the engine sources of TS, RA2/YR and their extensions.</summary>
    public static class Schema
    {
        static readonly Dictionary<string, KeyRule> rules = new Dictionary<string, KeyRule>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, KeyRule> art = new Dictionary<string, KeyRule>(StringComparer.OrdinalIgnoreCase);

        static void R(Dictionary<string, KeyRule> d, string keys, string what, bool soft, params Kind[] to)
        {
            foreach (var k in keys.Split(' ')) d[k] = new KeyRule { To = to, Soft = soft, What = what };
        }
        static void F(Dictionary<string, KeyRule> d, string keys, string what, string ext) { foreach (var k in keys.Split(' ')) d[k] = new KeyRule { FileExt = ext, What = what }; }

        static Schema()
        {
            // --- rules ---
            R(rules, "Primary", "First weapon", false, Kind.Weapon);
            R(rules, "Secondary", "Second weapon", false, Kind.Weapon);
            R(rules, "Elite ElitePrimary EliteSecondary", "Elite weapon", false, Kind.Weapon);
            R(rules, "OccupyWeapon EliteOccupyWeapon", "Garrison weapon", false, Kind.Weapon);
            R(rules, "DeathWeapon AirburstWeapon ShrapnelWeapon WeaponType", "Weapon", false, Kind.Weapon);
            R(rules, "Projectile", "Projectile", false, Kind.Projectile);
            R(rules, "Warhead", "Warhead", false, Kind.Warhead);
            R(rules, "DebrisTypes", "Debris", false, Kind.VoxelAnim, Kind.Animation);
            R(rules, "DebrisAnims", "Debris", false, Kind.Animation);
            R(rules, "Debris", "Debris", false, Kind.Animation, Kind.VoxelAnim);
            R(rules, "Explosion ScrapExplosion DestroyAnim", "Explosion", false, Kind.Animation);
            R(rules, "Anim AnimList OccupantAnim AssaultAnim OpenToppedAnim BounceAnim ExpireAnim TrailerAnim CellAnim DeployAnim WakeAnim IdleWakeAnim TakeoffAnim TrailAnim Anims", "Animation", false, Kind.Animation);
            R(rules, "Spawns", "Spawned unit", false, Kind.Aircraft, Kind.VoxelAnim, Kind.Vehicle);
            R(rules, "Enslaves", "Slave unit", false, Kind.Infantry);
            R(rules, "AttachedParticleSystem AttachedSystem DamageParticleSystems DestroyParticleSystems NaturalParticleSystem RefinerySmokeParticleSystem", "Smoke, fire or sparks", false, Kind.ParticleSystem);
            R(rules, "Particle", "Smoke, fire or sparks", false, Kind.ParticleSystem, Kind.Particle);
            R(rules, "HoldsWhat NextParticle", "Particle", false, Kind.Particle);
            R(rules, "SpawnsParticle", "Particle", false, Kind.Particle, Kind.ParticleSystem);
            R(rules, "ShareSource", "Shared model", false, Kind.Vehicle, Kind.Aircraft, Kind.Building, Kind.Infantry);
            R(rules, "DeploysInto", "Deploys into", false, Kind.Building);
            R(rules, "UndeploysInto UnloadingClass TransformsInto", "Turns into", false, Kind.Vehicle, Kind.Building, Kind.Infantry, Kind.Aircraft);
            R(rules, "FreeUnit", "Free unit", false, Kind.Vehicle);
            R(rules, "SuperWeapon SuperWeapon2", "Superweapon", false, Kind.SuperWeapon);
            R(rules, "PowersUpBuilding", "Upgrade of", true, Kind.Building);
            R(rules, "Dock Prerequisite PrerequisiteOverride AuxBuilding BuiltAt Prerequisite.RequiredTheaters", "Needs building", true, Kind.Building);
            R(rules, "Owner RequiredHouses ForbiddenHouses SecretHouses ParentCountry House", "House or country", true, Kind.House);
            R(rules, "ToOverlay", "Becomes overlay", false, Kind.Overlay);
            R(rules, "WaterImage", "Water model", false, Kind.Vehicle);
            F(rules, "ChargingVoice ImpatientVoice RechargeVoice SuspendVoice", "EVA voice", ".aud");
            F(rules, "SidebarImage", "Sidebar icon", ".shp");
            F(rules, "AltImage", "Second model", ".shp");
            // --- art ---
            R(art, "Next BounceAnim ExpireAnim TrailerAnim Trailer", "Animation", false, Kind.Animation);
            R(art, "Spawns", "Spawned animation", false, Kind.Animation);
            R(art, "Warhead", "Warhead", false, Kind.Warhead);
            R(art, "TiberiumSpawnType", "Leaves tiberium", false, Kind.Overlay);
            R(art, "Sequence", "Movements", false, Kind.Sequence);
            R(art, "ToOverlay", "Becomes overlay", false, Kind.Overlay);
            R(art, "SpawnsParticle", "Particle", false, Kind.Particle, Kind.ParticleSystem);
            R(art, "AttachedSystem", "Smoke, fire or sparks", false, Kind.ParticleSystem);
            F(art, "Cameo", "Sidebar icon", ".shp");
            F(art, "AltCameo", "Veteran sidebar icon", ".shp");
            F(art, "Buildup", "Build-up", ".shp");
            F(art, "DeployingAnim DoorAnim UnderDoorAnim RoofDeployingAnim UnderRoofDoorAnim SpecialZOverlay BibShape DeployingAnimGlobal", "Building part", ".shp");
            F(art, "AlphaImage", "Light glow", ".shp");
        }

        static readonly Regex WeaponN = new Regex(@"^(Elite)?Weapon\d+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex Soundy = new Regex(@"^Voice|Sound\d*$|^(Down)?Report$|Voice$|\.(Voice|Sound)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BuildingAnim = new Regex(@"^(ActiveAnim|IdleAnim|SpecialAnim|ProductionAnim|PreProductionAnim|SuperAnim|TurretAnim|PowerUp\d+Anim|PowerUp\d+LoopAnim|RoofDeployingAnim|FlashAnim|LowPowerAnim)(Two|Three|Four)?(Damaged|Garrisoned)?$|^PowerUp\d+DamagedAnim$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        public static bool IsBuildingAnim(string key) => BuildingAnim.IsMatch(key);
        static readonly Regex TailWarhead = new Regex(@"(^|\.)\w*Warheads?\d*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TailWeapon = new Regex(@"(^|\.)\w*Weapons?\d*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TailAnim = new Regex(@"(^|\.)\w*(Anims?|Animations?|AnimList)\d*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TailSystem = new Regex(@"ParticleSystems?\d*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex SoftKey = new Regex(@"Prerequisite|Allow|Disallow|Exclude|Require|Forbid|Owner|House|Countr|Affect|Ignore|Negative|Inhibitor|Designator|Target|Only|BuiltAt|Dock|Upgrade", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // Values of these are words of the engine, names or numbers, never other entries.
        static readonly HashSet<string> Plain = new HashSet<string>(("Name UIName Category Armor Locomotor MovementZone SpeedType BuildCat Factory Foundation Image Type Action Layer Side Ammo Prefix Suffix Color SecondaryColor " +
            "Land BehavesLike Group Tooltip UIBriefing UIDescription Verses Description Class Mode Theater Pip PipScale Priority Control Comment MainEVA").Split(' '), StringComparer.OrdinalIgnoreCase);

        static readonly KeyRule WeaponRule = new KeyRule { To = new[] { Kind.Weapon }, What = "Weapon" };
        static readonly KeyRule SoundRule = new KeyRule { To = new[] { Kind.Sound }, What = "Sound" };
        static readonly KeyRule VoiceRule = new KeyRule { To = new[] { Kind.Sound }, What = "Voice" };
        static readonly KeyRule AnimRule = new KeyRule { To = new[] { Kind.Animation }, What = "Animation" };
        static readonly KeyRule WarheadRule = new KeyRule { To = new[] { Kind.Warhead }, What = "Warhead" };
        static readonly KeyRule SystemRule = new KeyRule { To = new[] { Kind.ParticleSystem }, What = "Smoke, fire or sparks" };
        static readonly KeyRule AnySoft = new KeyRule { To = null, Soft = true, What = "Mentions" };
        static readonly KeyRule AnyHard = new KeyRule { To = null, What = "Uses" };

        static readonly Dictionary<string, KeyRule> cache = new Dictionary<string, KeyRule>();

        /// <summary>What a key means, or null when its value is never a name. Rules with To == null mean: only if the value is a known entry.</summary>
        public static KeyRule Rule(IniRole role, string key)
        {
            KeyRule r;
            string c = (role == IniRole.Art ? "a|" : "r|") + key;
            lock (cache) if (cache.TryGetValue(c, out r)) return r;
            r = Find(role == IniRole.Art, key);
            lock (cache) cache[c] = r;
            return r;
        }

        static KeyRule Find(bool inArt, string key)
        {
            KeyRule r;
            if ((inArt ? art : rules).TryGetValue(key, out r)) return r;
            if (Plain.Contains(key)) return null;
            if (key.StartsWith("Insignia", StringComparison.OrdinalIgnoreCase)) return new KeyRule { FileExt = ".shp", What = "Rank sign" };
            if (inArt && BuildingAnim.IsMatch(key)) return new KeyRule { To = new[] { Kind.Animation }, What = key.StartsWith("Turret", StringComparison.OrdinalIgnoreCase) ? "Turret" : "Building animation" };
            if (WeaponN.IsMatch(key)) return WeaponRule;
            if (Soundy.IsMatch(key)) return key.StartsWith("Voice", StringComparison.OrdinalIgnoreCase) ? VoiceRule : SoundRule;
            if (!inArt && rules.TryGetValue(key.Contains(".") ? key.Substring(key.LastIndexOf('.') + 1) : "", out r) && r.FileExt == null) return SoftKey.IsMatch(key) ? new KeyRule { To = r.To, Soft = true, What = r.What } : r;
            if (TailWarhead.IsMatch(key)) return SoftKey.IsMatch(key) ? AnySoft : WarheadRule;
            if (TailWeapon.IsMatch(key)) return SoftKey.IsMatch(key) ? AnySoft : WeaponRule;
            if (TailSystem.IsMatch(key)) return SystemRule;
            if (TailAnim.IsMatch(key)) return AnimRule;
            return SoftKey.IsMatch(key) ? AnySoft : AnyHard;
        }

        /// <summary>Guesses what a section is from its keys (for small mods that don't list their entries).</summary>
        public static Kind Guess(IniSection r, IniSection a)
        {
            Func<string, bool> R = k => r != null && r.Has(k), A = k => a != null && a.Has(k);
            if (r == null || r.Count == 0)
            {
                if (a == null) return Kind.Other;
                if (A("Ready") && (A("Walk") || A("Die1") || A("Guard"))) return Kind.Sequence;
                if (A("Sequence")) return Kind.Infantry;
                if (A("Foundation") || A("Buildup")) return Kind.Building;
                if (new[] { "Rate", "LoopEnd", "LoopCount", "LoopStart", "Next", "Report", "End", "TrailerAnim", "Translucent" }.Any(A)) return Kind.Animation;
                if (A("Voxel") || A("PrimaryFireFLH")) return Kind.Vehicle;
                return A("Trailer") || A("AnimHigh") ? Kind.Projectile : Kind.Animation;
            }
            if (R("Verses") || R("InfDeath")) return Kind.Warhead;
            if (R("Projectile") || (R("Damage") && R("ROF"))) return Kind.Weapon;
            if (R("HoldsWhat")) return Kind.ParticleSystem;
            if (R("BehavesLike")) return Kind.Particle;
            if (R("RechargeTime") || (R("SidebarImage") && R("Action"))) return Kind.SuperWeapon;
            if (R("MinAngularVelocity") || R("ShareSource") || (R("Elasticity") && R("Voxel"))) return Kind.VoxelAnim;
            if (R("TemperateOccupationBits") || R("SpawnsTiberium") || R("IsAnimated") || R("SnowOccupationBits")) return Kind.Terrain;
            if (R("Crater") || R("Burn")) return Kind.Smudge;
            if (R("Growth") && R("Spread")) return Kind.Tiberium;
            if (R("Land") || R("Tiberium") || R("RadarInvisible") && !R("Strength")) return Kind.Overlay;
            string cat = r["Category"] ?? "", loco = (r["Locomotor"] ?? "").ToUpperInvariant();
            if (Text.Same(cat, "Soldier") || Text.Same(cat, "VIP") || loco.StartsWith("{4A582744") || A("Sequence") || R("Fearless")) return Kind.Infantry;
            if (loco.StartsWith("{4A582746") || Text.Same(cat, "AirPower") || R("Landable") || R("FlightLevel") && R("Fighter")) return Kind.Aircraft;
            if (R("BuildCat") || R("Power") || A("Foundation") || R("Factory") || R("Adjacent") || R("Capturable") || R("BaseNormal")) return Kind.Building;
            if (loco.Length > 0 || A("Voxel") || R("Crusher") || R("Turret") || R("MovementZone")) return Kind.Vehicle;
            if (R("Strength") && (R("Cost") || R("Speed") || R("Sight"))) return Kind.Vehicle;
            if (new[] { "ROT", "Arcing", "AA", "AG", "Inviso", "High", "Vertical", "Proximity", "Ranged", "Dropping", "Inaccurate", "Floater", "SubjectToCliffs", "SubjectToWalls" }.Any(R)) return Kind.Projectile;
            return Kind.Other;
        }
    }
}
