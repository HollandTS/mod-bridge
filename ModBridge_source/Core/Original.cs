using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModBridge
{
    /// <summary>The original games, read from the main mixes only: loose files and mixes of a mod don't count.</summary>
    public static class Original
    {
        static readonly string[] Ts = "tibsun expand01 multi patch scores maps01 gmenu sidec01 sidec02".Split(' '), Ra2 = "ra2 language multi theme maps01 maps02".Split(' '), Yr = "ra2md langmd expandmd01 multimd thememd mapsmd03".Split(' ');

        // clients for TS often have the content of tibsun.mix in separate mixes, with changed INI files: those are not the original
        const long Whole = 40000000;

        static List<string> MixesIn(string folder, GameKind k)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
            var have = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in Game.ReadFolders(folder)) try { foreach (var f in Directory.GetFiles(d, "*.mix")) if (!have.ContainsKey(Path.GetFileNameWithoutExtension(f))) have[Path.GetFileNameWithoutExtension(f)] = f; } catch { }
            string need = k == GameKind.TiberianSun ? "tibsun" : k == GameKind.RedAlert2 ? "ra2" : "ra2md";
            if (!have.ContainsKey(need) || k == GameKind.YurisRevenge && !have.ContainsKey("ra2") || k == GameKind.TiberianSun && new FileInfo(have[need]).Length < Whole) return null;
            return (k == GameKind.TiberianSun ? Ts : k == GameKind.RedAlert2 ? Ra2 : Ra2.Concat(Yr)).Where(have.ContainsKey).Select(n => have[n]).ToList();
        }

        public static bool IsIn(string folder, GameKind k) => MixesIn(folder, k) != null;

        /// <summary>The first of these folders that has the main mixes of this game.</summary>
        public static string FindFolder(GameKind k, IEnumerable<string> folders)
        {
            var l = folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(f => { try { return IsIn(f, k); } catch { return false; } }).ToList();
            // mods often come with a main mix that lost a part, or one with something added: the one like the real game comes first
            // and some copies have their rules moved out of it, so it only counts when it opens
            return l.OrderBy(f => IsComplete(f, k) ? 0 : 1).ThenBy(f => Math.Abs(Main(f, k) - Known(k))).Take(6).FirstOrDefault(f => { try { return Open(f, k) != null; } catch { return false; } });
        }

        static long Known(GameKind k) => k == GameKind.TiberianSun ? 51080948 : k == GameKind.RedAlert2 ? 281888480 : 281888480L + 204527696;
        static long Main(string folder, GameKind k) => MixesIn(folder, k).Where(m => Text.Same(Path.GetFileNameWithoutExtension(m), k == GameKind.TiberianSun ? "tibsun" : "ra2") || k == GameKind.YurisRevenge && Text.Same(Path.GetFileNameWithoutExtension(m), "ra2md")).Sum(m => new FileInfo(m).Length);
        /// <summary>False when the main mix is smaller than the one of the real game.</summary>
        public static bool IsComplete(string folder, GameKind k) => Main(folder, k) > Known(k) * 97 / 100;

        public static Game Open(string folder, GameKind k)
        {
            var m = MixesIn(folder, k); if (m == null) return null;
            var g = Game.FromMixes(k, m); if (!g.Rules.Exists || !g.Art.Exists) return null;
            g.Title = "Original " + Game.NameOf(k); return g;
        }
    }
}
