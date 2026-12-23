using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TSModInstaller
{
    public static class ShpInfo
    {
        /// <summary>Reads width, height and frame count of a TS/RA2 SHP. Returns false if it is not one.</summary>
        public static bool TryRead(byte[] b, out int width, out int height, out int frames)
        {
            width = height = frames = 0;
            if (b == null || b.Length < 8) return false;
            if (BitConverter.ToUInt16(b, 0) != 0) return false;
            width = BitConverter.ToUInt16(b, 2);
            height = BitConverter.ToUInt16(b, 4);
            frames = BitConverter.ToUInt16(b, 6);
            if (width == 0 || height == 0 || frames == 0) return false;
            return 8 + frames * 24 <= b.Length;
        }
    }

    public enum GameKind { TiberianSun, RedAlert2, YurisRevenge }

    /// <summary>The user's game folder: where Rules and Art are, which mix files exist, and every file the game can see.</summary>
    public class GameInstall
    {
        public string Folder;
        public GameKind Kind;
        public bool HasVinifera;
        public string RulesName => Kind == GameKind.YurisRevenge ? "rulesmd.ini" : "rules.ini";
        public string ArtName => Kind == GameKind.YurisRevenge ? "artmd.ini" : "art.ini";
        public string ExpandPrefix => Kind == GameKind.YurisRevenge ? "expandmd" : "expand";

        public IniDocument Rules, Art;
        public bool RulesFromMix, ArtFromMix;
        public string RulesPath, ArtPath;         // where we will write them
        public string RulesOverride, ArtOverride; // picked by hand
        public HashSet<uint> GameFileIds;         // every file the game has; null until indexed
        public List<string> Notes = new List<string>();

        // file lookup
        readonly Dictionary<uint, string> looseFiles = new Dictionary<uint, string>();
        readonly Dictionary<uint, KeyValuePair<MixFile, MixEntry>> mixFiles = new Dictionary<uint, KeyValuePair<MixFile, MixEntry>>();
        public List<string> MixPaths = new List<string>(); // every mix in the folder and its sub folders

        public string GameName =>
            Kind == GameKind.YurisRevenge ? "Yuri's Revenge" : Kind == GameKind.RedAlert2 ? "Red Alert 2" : "Tiberian Sun";

        public static string FindFile(string folder, string name)
        {
            if (!Directory.Exists(folder)) return null;
            foreach (var f in Directory.GetFiles(folder))
                if (string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        /// <summary>Sub folders to look in, like INI and MIX. Not too deep, and not our own backups.</summary>
        public static List<string> SearchFolders(string root, int depth = 2)
        {
            var res = new List<string> { root };
            if (!Directory.Exists(root)) return res;
            var level = new List<string> { root };
            for (int d = 0; d < depth; d++)
            {
                var next = new List<string>();
                foreach (var dir in level)
                {
                    string[] subs;
                    try { subs = Directory.GetDirectories(dir); } catch { continue; }
                    foreach (var s in subs)
                    {
                        string n = Path.GetFileName(s);
                        if (n.Equals(Installer.BackupDirName, StringComparison.OrdinalIgnoreCase) || n.StartsWith(".")) continue;
                        next.Add(s);
                    }
                }
                // INI and MIX folders first
                next = next.OrderBy(s => Regex.IsMatch(Path.GetFileName(s), "^(ini|mix|mixes|data)$", RegexOptions.IgnoreCase) ? 0 : 1).ThenBy(s => s).ToList();
                res.AddRange(next);
                level = next;
            }
            return res;
        }

        /// <summary>Finds a file in the game folder or its sub folders (INI folder first).</summary>
        public string FindLoose(string name)
        {
            foreach (var dir in SearchFolders(Folder))
            {
                var f = FindFile(dir, name);
                if (f != null) return f;
            }
            return null;
        }

        public static bool LooksLikeGame(string folder, out string why)
        {
            why = null;
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) { why = "This folder does not exist."; return false; }
            foreach (var dir in SearchFolders(folder, 1))
                foreach (var n in new[] { "TIBSUN.MIX", "RA2.MIX", "RA2MD.MIX", "Game.exe", "TibSun.exe", "gamemd.exe", "ra2.exe", "rules.ini", "rulesmd.ini" })
                    if (FindFile(dir, n) != null) return true;
            why = "I can't find TIBSUN.MIX, Game.exe or rules.ini in this folder or its INI and MIX folders.";
            return false;
        }

        public static GameInstall Load(string folder, string rulesOverride = null, string artOverride = null)
        {
            var g = new GameInstall { Folder = folder, RulesOverride = rulesOverride, ArtOverride = artOverride };
            Func<string, bool> has = n => g.FindLoose(n) != null;
            if (has("gamemd.exe") || has("RA2MD.MIX") || has("rulesmd.ini")) g.Kind = GameKind.YurisRevenge;
            else if (!has("TIBSUN.MIX") && (has("ra2.exe") || has("RA2.MIX"))) g.Kind = GameKind.RedAlert2;
            else g.Kind = GameKind.TiberianSun;
            g.HasVinifera = has("Vinifera.dll");
            g.Reload();
            return g;
        }

        public void Reload()
        {
            Notes.Clear();
            RulesPath = Pick(RulesOverride, RulesName);
            ArtPath = Pick(ArtOverride, ArtName);
            Rules = LoadIni(RulesOverride, RulesName, out RulesFromMix);
            Art = LoadIni(ArtOverride, ArtName, out ArtFromMix);
            if (RulesFromMix) Notes.Add(RulesName + " is only inside the game's mix files. When you install, I will save a copy at " + Rel(RulesPath) + " (the game uses a loose copy first).");
            if (Rules == null) Notes.Add("I could not find " + RulesName + ". Use \"Rules file...\" at the top to pick it.");
            if (Art == null) Notes.Add("I could not find " + ArtName + ". Use \"Art file...\" at the top to pick it.");
        }

        public string Rel(string path)
        {
            if (path == null) return "";
            string root = Folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length) : path;
        }

        string Pick(string over, string name)
        {
            if (!string.IsNullOrEmpty(over) && File.Exists(over)) return over;
            var loose = FindLoose(name);
            if (loose != null) return loose;
            // not loose: put the new copy where other INI files are
            var iniDir = SearchFolders(Folder, 1).FirstOrDefault(d => Path.GetFileName(d).Equals("INI", StringComparison.OrdinalIgnoreCase));
            return Path.Combine(iniDir ?? Folder, name.ToUpperInvariant());
        }

        IniDocument LoadIni(string over, string name, out bool fromMix)
        {
            fromMix = false;
            if (!string.IsNullOrEmpty(over) && File.Exists(over)) return IniDocument.Parse(Text.Decode(File.ReadAllBytes(over)));
            var loose = FindLoose(name);
            if (loose != null) return IniDocument.Parse(Text.Decode(File.ReadAllBytes(loose)));
            foreach (var mixName in MainMixNames())
            {
                var path = FindLoose(mixName);
                if (path == null) continue;
                try
                {
                    var data = FindInMix(MixFile.Open(path), MixId.Of(name), 0);
                    if (data != null) { fromMix = true; return IniDocument.Parse(Text.Decode(data)); }
                }
                catch { }
            }
            return null;
        }

        IEnumerable<string> MainMixNames()
        {
            if (Kind == GameKind.YurisRevenge) return new[] { "RA2MD.MIX", "RA2.MIX" };
            if (Kind == GameKind.RedAlert2) return new[] { "RA2.MIX" };
            return new[] { "TIBSUN.MIX" };
        }

        static byte[] FindInMix(MixFile mix, uint id, int depth)
        {
            var e = mix.Entries.FirstOrDefault(x => x.Id == id);
            if (e != null) return mix.Read(e);
            if (depth > 2) return null;
            foreach (var x in mix.Entries)
            {
                if (x.Size < 16) continue;
                var sub = MixFile.TryParse(mix.Read(x), "");
                if (sub == null) continue;
                var r = FindInMix(sub, id, depth + 1);
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>Lists every file the game can see (loose files and files in all mixes, also mixes inside mixes). Takes a few seconds.</summary>
        public void IndexGameFiles()
        {
            var ids = new HashSet<uint>();
            looseFiles.Clear(); mixFiles.Clear(); MixPaths.Clear();
            foreach (var dir in SearchFolders(Folder))
            {
                string[] files;
                try { files = Directory.GetFiles(dir); } catch { continue; }
                foreach (var f in files)
                {
                    uint id = MixId.Of(Path.GetFileName(f));
                    ids.Add(id);
                    if (!looseFiles.ContainsKey(id)) looseFiles[id] = f;
                    if (!f.EndsWith(".mix", StringComparison.OrdinalIgnoreCase)) continue;
                    MixPaths.Add(f);
                    try { AddMix(MixFile.Open(f), ids, 0); } catch { }
                }
            }
            GameFileIds = ids;
        }

        void AddMix(MixFile mix, HashSet<uint> ids, int depth)
        {
            foreach (var e in mix.Entries)
            {
                ids.Add(e.Id);
                if (!mixFiles.ContainsKey(e.Id)) mixFiles[e.Id] = new KeyValuePair<MixFile, MixEntry>(mix, e);
                if (depth < 2 && e.Size > 16)
                {
                    var sub = MixFile.TryParse(mix.Read(e), "");
                    if (sub != null) AddMix(sub, ids, depth + 1);
                }
            }
        }

        public bool GameHasFile(string name) => GameFileIds != null && GameFileIds.Contains(MixId.Of(name));

        /// <summary>Reads a file the game has: loose first, then from the mixes. Null if not found or not indexed yet.</summary>
        public byte[] ReadGameFile(string name)
        {
            uint id = MixId.Of(name);
            string p;
            if (looseFiles.TryGetValue(id, out p)) { try { return File.ReadAllBytes(p); } catch { } }
            KeyValuePair<MixFile, MixEntry> m;
            if (mixFiles.TryGetValue(id, out m)) return m.Key.Read(m.Value);
            return null;
        }

        /// <summary>INI files of the game (loose), for mods that bring other INI files like sound.ini.</summary>
        public List<string> LooseIniFiles()
        {
            var res = new List<string>();
            foreach (var dir in SearchFolders(Folder, 1))
            {
                try { res.AddRange(Directory.GetFiles(dir, "*.ini")); } catch { }
            }
            return res;
        }

        // ---------- where to put the files ----------

        /// <summary>The folder where new mix files go: where the game's ecache/expand mixes are, else a MIX folder, else the game folder.</summary>
        public string MixFolder
        {
            get
            {
                var rx = new Regex(@"^(ecache|expand)\w*\.mix$", RegexOptions.IgnoreCase);
                foreach (var dir in SearchFolders(Folder, 1))
                {
                    try { if (Directory.GetFiles(dir, "*.mix").Any(f => rx.IsMatch(Path.GetFileName(f)))) return dir; } catch { }
                }
                var mixDir = SearchFolders(Folder, 1).FirstOrDefault(d => d != Folder && Regex.IsMatch(Path.GetFileName(d), "^mix(es)?$", RegexOptions.IgnoreCase));
                return mixDir ?? Folder;
            }
        }

        /// <summary>Existing mixes with this prefix, as paths relative to the game folder.</summary>
        public List<string> ExistingMixes(string prefix)
        {
            var rx = new Regex("^" + prefix + @"\w*\.mix$", RegexOptions.IgnoreCase);
            var res = new List<string>();
            foreach (var dir in SearchFolders(Folder, 1))
            {
                try { res.AddRange(Directory.GetFiles(dir, "*.mix").Where(f => rx.IsMatch(Path.GetFileName(f))).Select(Rel)); } catch { }
            }
            return res.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A free name like ecache05.mix, as a path relative to the game folder (in the mix folder).</summary>
        public string NextMixName(string prefix)
        {
            var rx = new Regex("^" + prefix + @"(\d+)\.mix$", RegexOptions.IgnoreCase);
            int max = 0;
            foreach (var n in ExistingMixes(prefix))
            {
                var m = rx.Match(Path.GetFileName(n));
                int v;
                if (m.Success && int.TryParse(m.Groups[1].Value, out v)) max = Math.Max(max, v);
            }
            return Rel(Path.Combine(MixFolder, prefix + (max + 1).ToString("00") + ".mix"));
        }

        public string FullPath(string rel) => Path.IsPathRooted(rel) ? rel : Path.Combine(Folder, rel);
    }
}
