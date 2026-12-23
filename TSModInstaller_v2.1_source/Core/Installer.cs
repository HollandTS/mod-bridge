using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TSModInstaller
{
    public class InstallOptions
    {
        public string MixName;   // e.g. "MIX\ecache05.mix" (relative to the game folder); null = loose files
        public string ModName;
        public bool Backup = true;          // make a backup so the install can be undone
        public bool BackupMixes = true;     // also back up mix files (they can be big)
        public string BackupRoot;           // null = <game>\ModInstaller_Backups
        public int KeepBackups = 0;         // 0 = keep all
        public bool Header = true;          // "; ===== mod (added by ...) =====" line
        public bool XccNames = true;        // name list in new mix files, for XCC Mixer
    }

    public class InstallResult
    {
        public string BackupFolder;
        public List<string> Log = new List<string>();
        public int RulesAdded, RulesChanged, ArtAdded, ArtChanged, Listed, FilesCopied, OtherIni;
    }

    /// <summary>Puts a mod into the game: Rules, Art, lists, other INI files and files. Makes a backup first so it can be undone.</summary>
    public static class Installer
    {
        public const string BackupDirName = "ModInstaller_Backups";

        /// <summary>Shows what will change, without changing anything.</summary>
        public static string Preview(ModAnalyzer a, InstallOptions o)
        {
            var rules = a.Game.Rules != null ? IniDocument.Parse(a.Game.Rules.ToText()) : new IniDocument();
            var art = a.Game.Art != null ? IniDocument.Parse(a.Game.Art.ToText()) : new IniDocument();
            int r0 = rules.Lines.Count, a0 = art.Lines.Count;
            var res = new InstallResult();
            ApplyIni(a, rules, art, o, res);
            var sb = new StringBuilder();
            if (res.Log.Count == 0) sb.AppendLine("Nothing to change in Rules or Art. Pick the units you want on the left.");
            sb.AppendLine("=== " + a.Game.RulesName + " ===");
            foreach (var l in res.Log.Where(l => l.StartsWith("Rules") || l.StartsWith("List"))) sb.AppendLine(l);
            sb.AppendLine();
            sb.AppendLine("=== " + a.Game.ArtName + " ===");
            foreach (var l in res.Log.Where(l => l.StartsWith("Art"))) sb.AppendLine(l);
            sb.AppendLine();
            foreach (var ini in OtherInis(a)) sb.AppendLine("=== " + a.Game.Rel(ini.TargetIni) + " ===\r\nmerge " + ini.RelPath + " (" + ini.Sections.Count + " sections)\r\n");
            var files = a.FilesToInstall();
            sb.AppendLine("=== Files (" + files.Count + ") -> " + (o.MixName ?? "game folder (loose files)") + " ===");
            foreach (var f in files) sb.AppendLine(f.Name.ToLowerInvariant() + (f.Info != null ? "   " + f.Info : ""));
            sb.AppendLine();
            if (rules.Lines.Count > r0)
            {
                sb.AppendLine("=== New text at the end of " + a.Game.RulesName + " (list lines go into the lists) ===");
                foreach (var l in rules.Lines.Skip(r0 + res.Listed)) sb.AppendLine(l);
                sb.AppendLine();
            }
            if (art.Lines.Count > a0)
            {
                sb.AppendLine("=== New text at the end of " + a.Game.ArtName + " ===");
                foreach (var l in art.Lines.Skip(a0)) sb.AppendLine(l);
            }
            return sb.ToString();
        }

        static IEnumerable<ModIniFile> OtherInis(ModAnalyzer a) =>
            a.Mod.Inis.Where(i => i.Use && i.Role == IniRole.Other && !string.IsNullOrEmpty(i.TargetIni));

        static void ApplyIni(ModAnalyzer a, IniDocument rules, IniDocument art, InstallOptions o, InstallResult res)
        {
            string stamp = !o.Header ? null : "; ===== " + o.ModName + " (added by TS Mod Installer, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + ") =====";
            bool rulesHeader = false, artHeader = false;
            var eff = a.Effective();

            foreach (var it in a.Items.Where(eff.Contains))
            {
                var rl = it.RulesLines;
                if (rl != null && it.RulesAction != ItemAction.Skip)
                {
                    bool existed = rules.HasSection(it.Name);
                    if (!existed && !rulesHeader && stamp != null) { rules.AppendLines(new[] { "", "", stamp }); rulesHeader = true; }
                    Apply(rules, it.Name, rl, existed ? it.RulesAction : ItemAction.Add);
                    if (existed) res.RulesChanged++; else res.RulesAdded++;
                    res.Log.Add("Rules: " + (existed ? (it.RulesAction == ItemAction.Replace ? "replaced" : "updated") : "added") + " [" + it.Name + "]");
                }
                var al = it.ArtLines;
                if (al != null && it.ArtAction != ItemAction.Skip)
                {
                    bool existed = art.HasSection(it.Name);
                    if (!existed && !artHeader && stamp != null) { art.AppendLines(new[] { "", "", stamp }); artHeader = true; }
                    Apply(art, it.Name, al, existed ? it.ArtAction : ItemAction.Add);
                    if (existed) res.ArtChanged++; else res.ArtAdded++;
                    res.Log.Add("Art: " + (existed ? (it.ArtAction == ItemAction.Replace ? "replaced" : "updated") : "added") + " [" + it.Name + "]");
                }
                if (it.Register && it.ListName != null)
                {
                    string key = rules.AddToList(it.ListName, it.Name);
                    if (key != null) { res.Listed++; res.Log.Add("List: [" + it.ListName + "] " + key + "=" + it.Name); }
                }
            }
        }

        static void Apply(IniDocument doc, string name, List<string> lines, ItemAction action)
        {
            switch (action)
            {
                case ItemAction.Add:
                    doc.AppendSection(name, lines);
                    break;
                case ItemAction.Replace:
                    doc.ReplaceSection(name, lines);
                    break;
                case ItemAction.Merge:
                    var pairs = new List<KeyValuePair<string, string>>();
                    foreach (var l in lines) { var kv = IniDocument.ParseKey(l); if (kv != null) pairs.Add(kv.Value); }
                    doc.MergeKeys(name, pairs);
                    break;
            }
        }

        /// <summary>Merges a mod INI (like sound.ini) into a game INI: number lists get new lines, other sections get their keys.</summary>
        static int MergeOther(ModIniFile ini, IniDocument doc)
        {
            int n = 0;
            foreach (var s in ini.Sections)
            {
                var pairs = s.Pairs();
                int dummy;
                bool isList = pairs.Count > 0 && pairs.All(p => int.TryParse(p.Key, out dummy));
                if (isList) { foreach (var p in pairs) if (doc.AddToList(s.Name, p.Value) != null) n++; }
                else { doc.MergeKeys(s.Name, pairs); n++; }
            }
            foreach (var e in ini.ListEntries.Where(e => e.Key != ""))
                if (doc.AddToList(e.Key, e.Value) != null) n++;
            return n;
        }

        public static InstallResult Install(ModAnalyzer a, InstallOptions o)
        {
            var g = a.Game;
            g.Reload(); // start from what is on disk now
            var res = new InstallResult();
            string safe = new string(o.ModName.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_').ToArray());
            string root = BackupRootFor(g.Folder, o.BackupRoot);
            string backup = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + safe);
            Directory.CreateDirectory(backup);
            res.BackupFolder = o.Backup ? backup : null;
            var manifest = new List<string>();
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> keep = path =>
            {
                if (!kept.Add(path)) return;
                if (!o.Backup) return;
                if (!o.BackupMixes && path.EndsWith(".mix", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                {
                    manifest.Add("nobackup:" + path);
                    return;
                }
                if (File.Exists(path))
                {
                    string bname = kept.Count.ToString("000") + "_" + Path.GetFileName(path);
                    File.Copy(path, Path.Combine(backup, bname), true);
                    manifest.Add("restore:" + path + "|" + bname);
                }
                else manifest.Add("delete:" + path);
            };
            Action<string, byte[]> write = (path, data) =>
            {
                keep(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, data);
            };

            try
            {
                // 1. Rules and Art
                var rules = g.Rules ?? new IniDocument();
                var art = g.Art ?? new IniDocument();
                ApplyIni(a, rules, art, o, res);
                if (res.RulesAdded + res.RulesChanged + res.Listed > 0) write(g.RulesPath, Text.Latin1.GetBytes(rules.ToText()));
                if (res.ArtAdded + res.ArtChanged > 0) write(g.ArtPath, Text.Latin1.GetBytes(art.ToText()));

                // 2. other INI files (sound.ini, ai.ini, ...)
                foreach (var ini in OtherInis(a))
                {
                    var doc = File.Exists(ini.TargetIni) ? IniDocument.Parse(Text.Decode(File.ReadAllBytes(ini.TargetIni))) : new IniDocument();
                    int n = MergeOther(ini, doc);
                    if (n == 0) continue;
                    write(ini.TargetIni, Text.Latin1.GetBytes(doc.ToText()));
                    res.OtherIni++;
                    res.Log.Add("INI: merged " + ini.RelPath + " into " + g.Rel(ini.TargetIni) + " (" + n + " changes)");
                }

                // 3. files
                var files = a.FilesToInstall();
                var mixFiles = files.Where(f => f.Ext != ".mix").ToList();
                foreach (var f in files.Where(f => f.Ext == ".mix"))
                {
                    write(Path.Combine(g.MixFolder, f.Name), f.Data);
                    res.FilesCopied++;
                    res.Log.Add("File: copied " + f.Name + " to " + g.Rel(g.MixFolder));
                }
                if (mixFiles.Count > 0)
                {
                    if (o.MixName == null)
                    {
                        foreach (var f in mixFiles)
                        {
                            string dest = GameInstall.FindFile(g.Folder, f.Name) ?? Path.Combine(g.Folder, f.Name.ToLowerInvariant());
                            write(dest, f.Data);
                            res.FilesCopied++;
                        }
                        res.Log.Add("Files: copied " + mixFiles.Count + " files into the game folder");
                    }
                    else
                    {
                        string mixPath = g.FullPath(o.MixName);
                        var named = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                        var unnamed = new List<KeyValuePair<uint, byte[]>>();
                        if (File.Exists(mixPath))
                        {
                            var old = MixFile.Open(mixPath);
                            foreach (var e in old.Entries)
                            {
                                if (e.Id == MixId.LocalMixDatabase) continue;
                                if (e.Name != null) named[e.Name] = old.Read(e);
                                else unnamed.Add(new KeyValuePair<uint, byte[]>(e.Id, old.Read(e)));
                            }
                        }
                        foreach (var f in mixFiles)
                        {
                            string n = f.Name.ToLowerInvariant();
                            uint id = MixId.Of(n);
                            unnamed.RemoveAll(u => u.Key == id);
                            named[n] = f.Data;
                            res.FilesCopied++;
                        }
                        int game = g.Kind == GameKind.TiberianSun ? 2 : g.Kind == GameKind.RedAlert2 ? 5 : 6;
                        write(mixPath, MixFile.Build(named, unnamed, game, o.XccNames));
                        res.Log.Add("Files: put " + mixFiles.Count + " files into " + g.Rel(mixPath) + " (it now holds " + (named.Count + unnamed.Count) + " files)");
                    }
                }
            }
            finally
            {
                if (o.Backup) File.WriteAllLines(Path.Combine(backup, "restore.txt"), manifest);
            }
            if (!o.Backup)
            {
                try { Directory.Delete(backup, true); } catch { }
                g.Reload();
                return res;
            }
            var log = new List<string>
            {
                "Mod: " + o.ModName,
                "From: " + a.Mod.Source,
                "Date: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                ""
            };
            log.AddRange(res.Log);
            File.WriteAllLines(Path.Combine(backup, "what_was_installed.txt"), log);
            if (o.KeepBackups > 0) Prune(root, o.KeepBackups);
            g.Reload();
            return res;
        }

        public class BackupInfo
        {
            public string Folder;
            public string Title;
            public override string ToString() => Title;
        }

        public static string BackupRootFor(string gameFolder, string custom) =>
            string.IsNullOrWhiteSpace(custom) ? Path.Combine(gameFolder, BackupDirName) : custom;

        /// <summary>Deletes the oldest backups so only the newest "keep" stay. Only folders this tool made.</summary>
        static void Prune(string root, int keep)
        {
            var dirs = Directory.GetDirectories(root)
                .Where(d => File.Exists(Path.Combine(d, "what_was_installed.txt")))
                .OrderByDescending(d => d).ToList();
            foreach (var d in dirs.Skip(keep)) { try { Directory.Delete(d, true); } catch { } }
        }

        public static List<BackupInfo> ListBackups(string backupRoot)
        {
            var dir = backupRoot;
            if (!Directory.Exists(dir)) return new List<BackupInfo>();
            return Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "restore.txt")))
                .OrderByDescending(d => d)
                .Select(d =>
                {
                    string t = Path.GetFileName(d);
                    var log = Path.Combine(d, "what_was_installed.txt");
                    if (File.Exists(log)) t += "   (" + File.ReadAllLines(log).Skip(4).Count() + " changes)";
                    return new BackupInfo { Folder = d, Title = t };
                }).ToList();
        }

        /// <summary>Puts the game files back the way they were before that install.</summary>
        public static List<string> Restore(BackupInfo b)
        {
            var log = new List<string>();
            foreach (var line in File.ReadAllLines(Path.Combine(b.Folder, "restore.txt")))
            {
                int c = line.IndexOf(':');
                if (c < 0) continue;
                string what = line.Substring(0, c), rest = line.Substring(c + 1);
                if (what == "restore")
                {
                    int bar = rest.LastIndexOf('|');
                    if (bar < 0) continue;
                    string dest = rest.Substring(0, bar), bname = rest.Substring(bar + 1);
                    if (bname.IndexOfAny(new[] { '/', '\\' }) >= 0) continue;
                    File.Copy(Path.Combine(b.Folder, bname), dest, true);
                    log.Add("Put back " + Path.GetFileName(dest));
                }
                else if (what == "nobackup") log.Add("No backup of " + Path.GetFileName(rest) + " (mix backups were off), so it stays as it is");
                else if (what == "delete" && File.Exists(rest))
                {
                    File.Delete(rest);
                    log.Add("Removed " + Path.GetFileName(rest) + " (the install made it)");
                }
            }
            File.Move(Path.Combine(b.Folder, "restore.txt"), Path.Combine(b.Folder, "restore_done.txt"));
            return log;
        }
    }
}
