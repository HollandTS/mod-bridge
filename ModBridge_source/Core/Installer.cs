using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModBridge
{
    public enum MixMode { Own, Existing, Loose }

    public class InstallOptions
    {
        public MixMode Mode = MixMode.Own;
        public string MixName;   // relative to the game folder; null = pick a free one
    }

    /// <summary>One thing an install does, for the review page.</summary>
    public class Change
    {
        public string Group;  // file it happens in
        public string Text;
        public string Before, After;
    }

    /// <summary>A mod that Mod Bridge installed in a game.</summary>
    public class InstalledMod
    {
        public string Folder, Title, Author, From, MixName;
        public DateTime When;
        public bool Enabled;
        public List<string> Main = new List<string>();
        public bool FromOldTool; // made by TS Mod Installer 2.x: can only be undone
        public string Id => Path.GetFileName(Folder);
    }

    /// <summary>Installs bundles, and takes them out again without touching anything else that changed since.</summary>
    public class Installer
    {
        public const string DirName = "ModBridge";
        public const string OldBackups = "ModInstaller_Backups";
        readonly Game game;
        public Installer(Game g) { game = g; }

        string Root => Path.Combine(game.Folder, DirName);

        // ---------- the work, in memory first ----------

        class Doc { public string Path, Rel; public IniDocument Ini; public bool Changed, IsNew; public byte[] Original; }

        class Work
        {
            public readonly Dictionary<string, Doc> Docs = new Dictionary<string, Doc>(StringComparer.OrdinalIgnoreCase);
            public readonly List<Change> Changes = new List<Change>();
            public readonly List<string> Ops = new List<string>();           // for taking it out again
            public readonly List<List<string>> Old = new List<List<string>>(); // replaced sections
            public readonly Dictionary<string, byte[]> Write = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase); // full path -> data
            public readonly List<string> Delete = new List<string>();
            public readonly List<string> Log = new List<string>();
            public string MixName;
        }

        Doc DocOf(Work w, IniLayer l, IniRole role, string theater)
        {
            string path = l?.File.Path;
            if (path == null)
            {
                string name = l?.Name ?? game.IniNames(role, theater).FirstOrDefault();
                if (name == null) throw new InvalidOperationException("This game has no INI for " + role + ".");
                path = Path.Combine(game.IniFolder, name);
            }
            Doc d;
            if (w.Docs.TryGetValue(path, out d)) return d;
            byte[] data = File.Exists(path) ? File.ReadAllBytes(path) : l?.File.Read() ?? new byte[0];
            d = new Doc { Path = path, Rel = game.Rel(path), Original = data, Ini = IniDocument.Parse(data), IsNew = !File.Exists(path) };
            w.Docs[path] = d;
            if (d.IsNew && l != null) w.Changes.Add(new Change { Group = d.Rel, Text = "Makes a loose copy of " + l.Name + " (it is inside " + l.File.Where + " now; the game reads the loose one first)" });
            return d;
        }

        Doc DocFor(Work w, IniRole role, string theater, string section, string key = null)
        {
            var set = game.Set(role, theater);
            if (!set.Exists && (role == IniRole.Rules || role == IniRole.Art)) throw new InvalidOperationException("I can't find the " + role.ToString().ToLowerInvariant() + " INI of your game. Pick it in the game settings first.");
            // a section written earlier in this install
            foreach (var l in Enumerable.Reverse(set.Layers)) { var d = w.Docs.Values.FirstOrDefault(x => x.Path == l.File.Path); if (d != null && section != null && d.Ini.HasSection(section) && (key == null || d.Ini.GetSection(section).Has(key))) return d; }
            return DocOf(w, (section == null ? null : set.Owner(section, key) ?? set.Owner(section)) ?? set.Main, role, theater);
        }

        static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "").Replace("\n", "\\n");
        static string UnEsc(string s) => s.Replace("\\\\", "\u0001").Replace("\\t", "\t").Replace("\\n", "\n").Replace("\u0001", "\\");
        static void Op(Work w, params string[] parts) => w.Ops.Add(string.Join("\t", parts.Select(Esc)));

        Work Prepare(Bundle b, InstallOptions o)
        {
            var w = new Work();
            foreach (var l in b.Lists)
            {
                var set = game.Set(l.Role);
                var view = set.View[l.List];
                if (view != null && view.Pairs.Any(p => Text.Same(p.Value, l.Name))) continue;
                var d = DocFor(w, l.Role, null, l.List);
                if (d.Ini.GetSection(l.List)?.Pairs.Any(p => Text.Same(p.Value, l.Name)) == true) continue;
                // numbers must be free in all files that are read together
                int max = -1, n;
                foreach (var s in new[] { view, d.Ini.GetSection(l.List) }) if (s != null) foreach (var p in s.Pairs) if (int.TryParse(p.Key, out n) && n > max) max = n;
                string key = (max + 1).ToString();
                if (!d.Ini.HasSection(l.List)) Op(w, "newlist", d.Rel, l.List);
                d.Ini.Set(l.List, key, l.Name); d.Changed = true;
                w.Changes.Add(new Change { Group = d.Rel, Text = "[" + l.List + "]  " + key + "=" + l.Name, After = key + "=" + l.Name });
                Op(w, "list", d.Rel, l.List, l.Name, l.Indexed ? "1" : "0");
            }
            foreach (var s in b.Sections) PutSection(w, s);
            foreach (var t in b.TileSets) PutTiles(w, t);
            PutFiles(w, b, o ?? new InstallOptions());
            PutStrings(w, b);
            foreach (var d in w.Docs.Values.Where(d => d.Changed))
            {
                w.Write[d.Path] = d.Ini.ToBytes();
                if (d.IsNew) Op(w, "newini", d.Rel);
            }
            return w;
        }

        void PutSection(Work w, SectionPut s)
        {
            var set = game.Set(s.Role, s.Theater);
            var have = set.View[s.Name];
            var d = DocFor(w, s.Role, s.Theater, s.Name);
            if (have == null)
            {
                d.Ini.AppendSection(s.Name, s.Lines); d.Changed = true;
                w.Changes.Add(new Change { Group = d.Rel, Text = "Adds [" + s.Name + "]" + (s.For != null && !Text.Same(s.For, s.Name) ? "  (" + s.For + ")" : ""), After = string.Join("\n", s.Lines) });
                Op(w, "section", d.Rel, s.Name, s.Role.ToString());
                return;
            }
            var now = IniSection.FromLines(s.Name, s.Lines);
            if (s.Mode == PutMode.Merge)
            {
                var before = new List<string>(); var after = new List<string>();
                foreach (var p in now.Pairs)
                {
                    if (have[p.Key] == p.Value) continue;
                    var kd = DocFor(w, s.Role, s.Theater, s.Name, p.Key);
                    kd.Ini.Set(s.Name, p.Key, p.Value); kd.Changed = true;
                    Op(w, "key", kd.Rel, s.Name, p.Key, have.Has(p.Key) ? "=" + have[p.Key] : "", p.Value);
                    if (have.Has(p.Key)) before.Add(p.Key + "=" + have[p.Key]);
                    after.Add(p.Key + "=" + p.Value);
                }
                if (after.Count > 0) w.Changes.Add(new Change { Group = d.Rel, Text = "Changes " + after.Count + (after.Count == 1 ? " line" : " lines") + " in [" + s.Name + "]", Before = string.Join("\n", before), After = string.Join("\n", after) });
                return;
            }
            if (have.Count == now.Count && now.Pairs.All(p => have[p.Key] == p.Value)) return; // nothing to do
            // replace it in every file that has a piece of it
            var owners = set.Layers.Where(l => l.Doc.HasSection(s.Name)).Select(l => DocOf(w, l, s.Role, s.Theater)).Distinct().ToList();
            if (owners.Count == 0) owners.Add(d);
            var last = owners.Last();
            foreach (var x in owners)
            {
                Op(w, "replaced", x.Rel, s.Name, w.Old.Count.ToString());
                w.Old.Add(x.Ini.GetBody(s.Name));
                if (x == last) x.Ini.ReplaceSection(s.Name, s.Lines); else x.Ini.RemoveSection(s.Name);
                x.Changed = true;
            }
            w.Changes.Add(new Change { Group = last.Rel, Text = "Replaces [" + s.Name + "]", Before = string.Join("\n", have.ToLines()), After = string.Join("\n", s.Lines) });
        }

        void PutTiles(Work w, TileSetPut t)
        {
            var set = game.TheaterIni(t.Theater);
            if (!set.Exists) throw new InvalidOperationException("Your game has no " + t.Theater + " theater, so its tiles can't be installed.");
            int n = 0;
            Func<int, bool> used = i => { string s = "TileSet" + i.ToString("0000"); return set.View.Get(s, "TilesInSet") != null || w.Docs.Values.Any(x => set.Layers.Any(l => l.File.Path == x.Path || Text.Same(l.Name, Path.GetFileName(x.Path))) && x.Ini.HasSection(s) && x.Ini.GetSection(s).Has("TilesInSet")); };
            while (used(n)) n++;
            string name = "TileSet" + n.ToString("0000");
            var d = DocOf(w, set.Owner("TileSet" + Math.Max(0, n - 1).ToString("0000")) ?? set.Main, IniRole.Theater, t.Theater);
            d.Ini.AppendSection(name, t.Set.ToLines()); d.Changed = true;
            Op(w, "tileset", d.Rel, name, t.Theater, t.Set["SetName"]);
            w.Changes.Add(new Change { Group = d.Rel, Text = "Adds [" + name + "]  (" + t.Set["SetName"] + ", " + t.Set["TilesInSet"] + " tiles)", After = string.Join("\n", t.Set.ToLines()) });
            if (t.Anims != null && !d.Ini.HasSection(t.Anims.Name))
            {
                d.Ini.AppendSection(t.Anims.Name, t.Anims.ToLines());
                Op(w, "section", d.Rel, t.Anims.Name, "Theater");
                w.Changes.Add(new Change { Group = d.Rel, Text = "Adds [" + t.Anims.Name + "]  (tile animations)", After = string.Join("\n", t.Anims.ToLines()) });
            }
        }

        void PutFiles(Work w, Bundle b, InstallOptions o)
        {
            var normal = b.Files.Where(f => !f.Sample).ToList();
            var samples = b.Files.Where(f => f.Sample).ToList();
            if (normal.Count > 0)
            {
                if (o.Mode == MixMode.Loose)
                    foreach (var f in normal)
                    {
                        string p = Path.Combine(game.Folder, f.Name);
                        if (File.Exists(p)) { Op(w, "overwrote", f.Name, w.Old.Count.ToString()); w.Old.Add(new List<string> { System.Convert.ToBase64String(File.ReadAllBytes(p)) }); }
                        else Op(w, "file", f.Name);
                        w.Write[p] = f.Data;
                        w.Changes.Add(new Change { Group = "Game folder", Text = (File.Exists(p) ? "Replaces " : "Adds ") + f.Name });
                    }
                else if (o.Mode == MixMode.Existing && o.MixName != null && File.Exists(game.FullPath(o.MixName)))
                {
                    string p = game.FullPath(o.MixName);
                    var m = MixFile.Open(p);
                    var named = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase); var rest = new List<KeyValuePair<uint, byte[]>>();
                    using (var s = m.OpenStream())
                        foreach (var e in m.Entries) if (e.Id == MixId.LocalMixDatabase) continue; else if (e.Name != null) named[e.Name] = m.Read(e, s); else rest.Add(new KeyValuePair<uint, byte[]>(e.Id, m.Read(e, s)));
                    foreach (var f in normal)
                    {
                        byte[] was; uint id = MixId.Of(f.Name);
                        if (!named.TryGetValue(f.Name, out was)) was = rest.Where(r => r.Key == id).Select(r => r.Value).FirstOrDefault();
                        if (was != null) { Op(w, "mixold", o.MixName, f.Name, w.Old.Count.ToString()); w.Old.Add(new List<string> { System.Convert.ToBase64String(was) }); }
                        else Op(w, "mixentry", o.MixName, f.Name);
                        rest.RemoveAll(r => r.Key == id);
                        named[f.Name] = f.Data;
                        w.Changes.Add(new Change { Group = o.MixName, Text = (was != null ? "Replaces " : "Adds ") + f.Name });
                    }
                    w.Write[p] = MixFile.Build(named, rest, game.Kind);
                    w.MixName = o.MixName;
                }
                else
                {
                    bool over = normal.Any(f => f.Overwrites);
                    string name = o.Mode == MixMode.Own && o.MixName != null && !File.Exists(game.FullPath(o.MixName)) ? o.MixName : game.NextMixName(over);
                    if (name == null) throw new InvalidOperationException("There is no free mix number left in your game. Pick an existing mix or loose files.");
                    var d = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                    foreach (var f in normal) { d[f.Name] = f.Data; w.Changes.Add(new Change { Group = name + " (new)", Text = (f.Overwrites ? "Used in place of the game's " : "Adds ") + f.Name }); }
                    w.Write[game.FullPath(name)] = MixFile.Build(d, null, game.Kind);
                    Op(w, "mix", name);
                    w.MixName = name;
                }
            }
            if (samples.Count > 0) PutSamples(w, samples);
        }

        static AudioBag.Entry EntryOf(string name, byte[] wav, int offset, out byte[] data)
        {
            var s = Snd.Load(wav);
            if (s == null) throw new InvalidDataException(name + " is not a sound I can read.");
            var pcm = s.ToPcm();
            data = new byte[pcm.Length * 2];
            Buffer.BlockCopy(pcm, 0, data, 0, data.Length);
            return new AudioBag.Entry { Name = Text.Stem(name).ToLowerInvariant(), Offset = offset, Size = data.Length, SampleRate = s.Rate, Flags = 6, ChunkSize = 0 };
        }

        void PutSamples(Work w, List<BundleFile> samples)
        {
            string idxName, bagName;
            var entries = new List<AudioBag.Entry>();
            var bag = new MemoryStream();
            string baseName = null;
            if (game.HasAres || game.HasPhobos)
            {
                // Ares reads audio01 ... audio99 next to the normal one: an own pair per mod
                int n = Enumerable.Range(1, 99).Where(i => !game.Has("audio" + i.ToString("00") + ".idx") && !File.Exists(game.FullPath("audio" + i.ToString("00") + ".idx"))).DefaultIfEmpty(0).Last();
                if (n == 0) throw new InvalidOperationException("All audio01 to audio99 bags are in use.");
                baseName = "audio" + n.ToString("00");
                idxName = baseName + ".idx"; bagName = baseName + ".bag";
                Op(w, "file", idxName); Op(w, "file", bagName);
            }
            else
            {
                baseName = new[] { "audio" + game.Suffix, "audio" }.FirstOrDefault(n => game.Has(n + ".idx") && game.Has(n + ".bag"));
                if (baseName == null) throw new InvalidOperationException("I can't find audio.idx and audio.bag of your game, so the sounds can't be added.");
                idxName = baseName + ".idx"; bagName = baseName + ".bag";
                entries = AudioBag.ReadIndex(game.Read(idxName));
                var data = game.Read(bagName);
                bag.Write(data, 0, data.Length);
                if (!File.Exists(game.FullPath(bagName))) { Op(w, "newbag", baseName); w.Changes.Add(new Change { Group = bagName, Text = "Makes a loose copy of the game's sound bag (" + data.Length / 1048576 + " MB) to add to" }); }
            }
            foreach (var s in samples)
            {
                byte[] data;
                var e = EntryOf(s.Name, s.Data, (int)bag.Length, out data);
                if (e.Name.Length > 15) throw new InvalidOperationException("The sound name " + e.Name + " is too long for this game (15 letters at most).");
                var was = entries.FirstOrDefault(x => Text.Same(x.Name, e.Name));
                if (was != null) entries.Remove(was);
                entries.Add(e);
                bag.Write(data, 0, data.Length);
                Op(w, "sample", baseName, e.Name, was == null ? "" : string.Join(",", was.Offset, was.Size, was.SampleRate, was.Flags, was.ChunkSize));
                w.Changes.Add(new Change { Group = bagName, Text = (was != null ? "Replaces the sound " : "Adds the sound ") + e.Name });
            }
            w.Write[game.FullPath(idxName)] = AudioBag.WriteIndex(entries);
            w.Write[game.FullPath(bagName)] = bag.ToArray();
        }

        void PutStrings(Work w, Bundle b)
        {
            if (b.Strings.Count == 0 || game.IsTs) return;
            string name = new[] { Csf.FileFor(game), "ra2md.csf", "ra2.csf" }.FirstOrDefault(n => game.Has(n)) ?? Csf.FileFor(game);
            string path = game.FullPath(name);
            var csf = Csf.Load(game.Read(name)) ?? new Csf();
            if (!File.Exists(path)) { Op(w, "newcsf", name); w.Changes.Add(new Change { Group = name, Text = "Makes a loose copy of the game's string table to add to" }); }
            foreach (var s in b.Strings)
            {
                Op(w, "string", name, s.Key, csf.Has(s.Key) ? "=" + csf[s.Key] : "", s.Value);
                w.Changes.Add(new Change { Group = name, Text = s.Key + " = " + s.Value, Before = csf[s.Key], After = s.Value });
                csf.Set(s.Key, s.Value);
            }
            w.Write[path] = csf.ToBytes();
        }

        public List<Change> Preview(Bundle b, InstallOptions o) => Prepare(b, o).Changes;

        // ---------- writing, all or nothing ----------

        void Commit(Work w, string backupDir)
        {
            var undo = new List<Action>();
            try
            {
                if (backupDir != null) Directory.CreateDirectory(backupDir);
                foreach (var x in w.Write)
                {
                    string p = x.Key;
                    Directory.CreateDirectory(Path.GetDirectoryName(p));
                    string tmp = p + ".mbtmp";
                    File.WriteAllBytes(tmp, x.Value);
                    if (File.Exists(p))
                    {
                        string bak = p + ".mbold";
                        if (File.Exists(bak)) File.Delete(bak);
                        if ((File.GetAttributes(p) & FileAttributes.ReadOnly) != 0) File.SetAttributes(p, File.GetAttributes(p) & ~FileAttributes.ReadOnly);
                        File.Move(p, bak);
                        undo.Add(() => { if (File.Exists(p)) File.Delete(p); File.Move(bak, p); });
                        if (backupDir != null && Text.Ext(p) == ".ini") File.Copy(bak, Path.Combine(backupDir, game.Rel(p).Replace('\\', '~')), true);
                    }
                    else undo.Add(() => { if (File.Exists(p)) File.Delete(p); });
                    File.Move(tmp, p);
                }
                foreach (var p in w.Delete.Where(File.Exists))
                {
                    string bak = p + ".mbold";
                    if (File.Exists(bak)) File.Delete(bak);
                    File.Move(p, bak);
                    undo.Add(() => File.Move(bak, p));
                }
            }
            catch
            {
                undo.Reverse();
                foreach (var u in undo) try { u(); } catch { }
                foreach (var x in w.Write.Keys) try { if (File.Exists(x + ".mbtmp")) File.Delete(x + ".mbtmp"); } catch { }
                throw;
            }
            foreach (var p in w.Write.Keys.Concat(w.Delete)) try { if (File.Exists(p + ".mbold")) File.Delete(p + ".mbold"); } catch { }
        }

        public InstalledMod Install(Bundle b, InstallOptions o)
        {
            var w = Prepare(b, o);
            string id = DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Text.SafeFileName(b.Title);
            string dir = Path.Combine(Root, id);
            for (int i = 2; Directory.Exists(dir); i++) dir = Path.Combine(Root, id + "_" + i);
            Directory.CreateDirectory(dir);
            try
            {
                b.SaveFolder(Path.Combine(dir, "mod"));
                Commit(w, Path.Combine(dir, "before"));
            }
            catch { try { Directory.Delete(dir, true); } catch { } throw; }
            SaveRecord(dir, w, true);
            game.Reload();
            return Read(dir);
        }

        void SaveRecord(string dir, Work w, bool enabled)
        {
            File.WriteAllLines(Path.Combine(dir, "changes.txt"), w.Ops, System.Text.Encoding.UTF8);
            string old = Path.Combine(dir, "old");
            if (Directory.Exists(old)) Directory.Delete(old, true);
            if (w.Old.Count > 0) Directory.CreateDirectory(old);
            for (int i = 0; i < w.Old.Count; i++) File.WriteAllBytes(Path.Combine(old, i + ".txt"), Text.Latin1.GetBytes(string.Join("\r\n", w.Old[i])));
            File.WriteAllText(Path.Combine(dir, "state.txt"), (enabled ? "on" : "off") + "\r\n" + (w.MixName ?? ""));
        }

        // ---------- the list ----------

        public List<InstalledMod> List()
        {
            var res = new List<InstalledMod>();
            if (Directory.Exists(Root)) foreach (var d in Directory.GetDirectories(Root)) { try { var m = Read(d); if (m != null) res.Add(m); } catch { } }
            string old = Path.Combine(game.Folder, OldBackups);
            if (Directory.Exists(old))
                foreach (var d in Directory.GetDirectories(old).Where(d => File.Exists(Path.Combine(d, "restore.txt"))))
                    res.Add(new InstalledMod { Folder = d, Title = "Install of " + Path.GetFileName(d).Replace('_', ' '), From = "TS Mod Installer 2", FromOldTool = true, Enabled = true, When = Directory.GetCreationTime(d) });
            return res.OrderByDescending(m => m.When).ToList();
        }

        static InstalledMod Read(string dir)
        {
            string mod = Path.Combine(dir, "mod", "modbridge.ini"), state = Path.Combine(dir, "state.txt");
            if (!File.Exists(mod) || !File.Exists(state)) return null;
            var d = IniDocument.Parse(File.ReadAllBytes(mod));
            var s = d.GetSection("Mod");
            var st = File.ReadAllLines(state);
            DateTime t;
            if (!DateTime.TryParseExact(Path.GetFileName(dir).Substring(0, 15), "yyyyMMdd_HHmmss", null, System.Globalization.DateTimeStyles.None, out t)) t = Directory.GetCreationTime(dir);
            return new InstalledMod { Folder = dir, Title = s["Title"], Author = s["Author"], From = s["From"], Enabled = st[0] == "on", MixName = st.Length > 1 && st[1].Length > 0 ? st[1] : null, When = t, Main = (d.GetSection("Main") ?? new IniSection("")).Pairs.Select(p => p.Value).ToList() };
        }

        // ---------- taking out ----------

        List<string[]> OpsOf(InstalledMod m) => File.ReadAllLines(Path.Combine(m.Folder, "changes.txt"), System.Text.Encoding.UTF8).Where(l => l.Length > 0).Select(l => l.Split('\t').Select(UnEsc).ToArray()).ToList();

        /// <summary>Takes the mod out of the game but keeps it in the list, to switch on again later.</summary>
        public List<string> Disable(InstalledMod m)
        {
            var log = TakeOut(m);
            File.WriteAllText(Path.Combine(m.Folder, "state.txt"), "off\r\n" + (m.MixName ?? ""));
            game.Reload();
            return log;
        }

        public void Enable(InstalledMod m)
        {
            var b = Bundle.LoadFolder(Path.Combine(m.Folder, "mod"));
            var o = new InstallOptions();
            if (m.MixName != null) { o.MixName = m.MixName; o.Mode = File.Exists(game.FullPath(m.MixName)) ? MixMode.Existing : MixMode.Own; if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(m.MixName), @"^(expand|ecache)\w*\d\d\.mix$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) && o.Mode == MixMode.Existing && !WasShared(m)) { o.Mode = MixMode.Own; o.MixName = null; } }
            else if (b.Files.Any(f => !f.Sample)) o.Mode = MixMode.Loose;
            var w = Prepare(b, o);
            Commit(w, Path.Combine(m.Folder, "before"));
            SaveRecord(m.Folder, w, true);
            game.Reload();
        }

        bool WasShared(InstalledMod m) => OpsOf(m).Any(o => o[0] == "mixentry" || o[0] == "mixold");

        /// <summary>Takes the mod out and forgets it.</summary>
        public List<string> Uninstall(InstalledMod m)
        {
            if (m.FromOldTool) return UndoOld(m);
            var log = m.Enabled ? TakeOut(m) : new List<string>();
            Directory.Delete(m.Folder, true);
            if (Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any()) Directory.Delete(Root);
            game.Reload();
            return log;
        }

        List<string> TakeOut(InstalledMod m)
        {
            var w = new Work();
            var ops = OpsOf(m);
            Func<string, List<string>> old = i => { var p = Path.Combine(m.Folder, "old", i + ".txt"); return Text.Latin1.GetString(File.ReadAllBytes(p)).Split(new[] { "\r\n" }, StringSplitOptions.None).ToList(); };
            Func<string, IniDocument> doc = rel =>
            {
                string p = game.FullPath(rel); Doc d;
                if (!w.Docs.TryGetValue(p, out d)) { if (!File.Exists(p)) return null; var data = File.ReadAllBytes(p); w.Docs[p] = d = new Doc { Path = p, Rel = rel, Original = data, Ini = IniDocument.Parse(data) }; }
                return d.Ini;
            };
            // what other mods that are on still use
            var others = List().Where(x => !x.FromOldTool && x.Enabled && x.Folder != m.Folder).ToList();
            var needs = new Dictionary<string, InstalledMod>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in others) { var n = IniDocument.Parse(File.ReadAllBytes(Path.Combine(x.Folder, "mod", "modbridge.ini"))).GetSection("Needs"); if (n != null) foreach (var p in n.Pairs) needs[p.Value] = x; }
            var give = new List<KeyValuePair<InstalledMod, string>>(); // ops that move to another mod
            bool keepMix = false;
            var mixGone = new Dictionary<string, List<string[]>>(StringComparer.OrdinalIgnoreCase);

            // lists we made come last, when their entries are out
            foreach (var o in Enumerable.Reverse(ops).OrderBy(x => x[0] == "newlist" ? 1 : 0))
            {
                InstalledMod user;
                switch (o[0])
                {
                    case "list":
                    {
                        var d = doc(o[1]); if (d == null) break;
                        user = needs.Where(x => !x.Key.StartsWith("file|") && x.Key.EndsWith("|" + o[3], StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).FirstOrDefault();
                        if (user != null) { give.Add(new KeyValuePair<InstalledMod, string>(user, string.Join("\t", o.Select(Esc)))); break; }
                        var s = d.GetSection(o[2]);
                        if (o[4] == "1" && s != null && s.Count > 0 && !Text.Same(s.Pairs.Last().Value, o[3])) { w.Log.Add(o[3] + " stays in [" + o[2] + "] as an empty line, because later entries would get other numbers on your maps."); break; }
                        if (d.RemoveFromList(o[2], o[3])) w.Log.Add("Took " + o[3] + " out of [" + o[2] + "]");
                        break;
                    }
                    case "newlist":
                    {
                        // a list we made goes when it is empty; else the last mod that uses it takes it out
                        var d = doc(o[1]); var s = d?.GetSection(o[2]); if (s == null) break;
                        if (s.Count == 0) { d.RemoveSection(o[2]); break; }
                        user = others.FirstOrDefault(x => OpsOf(x).Any(q => q[0] == "list" && Text.Same(q[2], o[2]))) ?? give.Where(g => g.Value.StartsWith("list\t")).Select(g => g.Key).FirstOrDefault();
                        if (user != null) give.Add(new KeyValuePair<InstalledMod, string>(user, string.Join("\t", o.Select(Esc))));
                        break;
                    }
                    case "section":
                    {
                        var d = doc(o[1]); if (d == null) break;
                        if (needs.TryGetValue(o[3] + "|" + o[2], out user)) { give.Add(new KeyValuePair<InstalledMod, string>(user, string.Join("\t", o.Select(Esc)))); w.Log.Add("[" + o[2] + "] stays: " + user.Title + " uses it too"); break; }
                        if (d.RemoveSection(o[2])) w.Log.Add("Removed [" + o[2] + "]");
                        break;
                    }
                    case "replaced":
                    {
                        var d = doc(o[1]); if (d == null) break;
                        d.ReplaceSection(o[2], old(o[3])); w.Log.Add("Put back the old [" + o[2] + "]");
                        break;
                    }
                    case "key":
                    {
                        var d = doc(o[1]); if (d == null) break;
                        if (d.GetSection(o[2])?[o[3]] != o[5]) { w.Log.Add("[" + o[2] + "] " + o[3] + " was changed after the install, so I left it"); break; }
                        if (o[4].StartsWith("=")) d.Set(o[2], o[3], o[4].Substring(1)); else d.RemoveKey(o[2], o[3]);
                        break;
                    }
                    case "tileset":
                    {
                        var d = doc(o[1]); if (d == null) break;
                        int n = int.Parse(o[2].Substring(7));
                        if (d.HasSection("TileSet" + (n + 1).ToString("0000")) && d.GetSection("TileSet" + (n + 1).ToString("0000")).Has("TilesInSet"))
                        { keepMix = true; w.Log.Add("The tile set " + o[4] + " stays: a later set comes after it, and removing it would mix up the tiles of your maps. Remove the later set first."); break; }
                        d.RemoveSection(o[2], true); w.Log.Add("Removed the tile set " + o[4]);
                        break;
                    }
                    case "mix": mixGone[o[1]] = null; break;
                    case "mixentry": case "mixold": { List<string[]> l; if (!mixGone.TryGetValue(o[1], out l) || l == null) mixGone[o[1]] = l = new List<string[]>(); l.Add(o); break; }
                    case "file" when Text.Ext(o[1]) == ".idx" || Text.Ext(o[1]) == ".bag":
                        // an own sound bag that another mod still plays from
                        user = ops.Where(x => x[0] == "sample" && Text.Same(x[1], Text.Stem(o[1]))).Select(x => needs.Get("file|" + x[2] + ".wav")).FirstOrDefault(x => x != null);
                        if (user != null) { give.Add(new KeyValuePair<InstalledMod, string>(user, string.Join("\t", o.Select(Esc)))); break; }
                        w.Delete.Add(game.FullPath(o[1])); w.Log.Add("Removed " + o[1]); break;
                    case "file": w.Delete.Add(game.FullPath(o[1])); w.Log.Add("Removed " + o[1]); break;
                    case "overwrote": w.Write[game.FullPath(o[1])] = System.Convert.FromBase64String(old(o[2])[0]); w.Log.Add("Put back the old " + o[1]); break;
                }
            }
            // INIs we made a loose copy of: when nothing is left in them that differs, the one in the mix can do its work again
            foreach (var o in ops.Where(x => x[0] == "newini"))
            {
                var d = doc(o[1]);
                if (d == null) continue;
                var orig = game.Copies(Path.GetFileName(o[1])).FirstOrDefault(f => f.Path == null && f.Reachable);
                if (orig != null && SameLines(IniDocument.Parse(orig.Read()), d)) { w.Docs.Remove(game.FullPath(o[1])); w.Delete.Add(game.FullPath(o[1])); w.Log.Add("Removed the loose " + o[1]); }
                else foreach (var x in others.Take(1)) give.Add(new KeyValuePair<InstalledMod, string>(x, string.Join("\t", o.Select(Esc)))); // the last mod to leave cleans up
            }
            foreach (var d in w.Docs.Values) { var now = d.Ini.ToBytes(); if (!now.SequenceEqual(d.Original)) w.Write[d.Path] = now; }
            // names and sounds another mod still uses go to that mod
            var rulesNow = w.Docs.Values.Where(d => Text.FileName(d.Path).StartsWith("rules", StringComparison.OrdinalIgnoreCase)).SelectMany(d => d.Ini.Lines).ToList();
            foreach (var o in ops.Where(o => o[0] == "sample" || o[0] == "string").ToList())
            {
                InstalledMod user = o[0] == "sample" ? needs.Get("file|" + o[2] + ".wav") : needs.Count > 0 && rulesNow.Any(l => { var k = IniDocument.ParseKey(l); return k != null && Text.Same(k.Value.Value, o[2]); }) ? needs.Values.First() : null;
                if (user == null) continue;
                give.Add(new KeyValuePair<InstalledMod, string>(user, string.Join("\t", o.Select(Esc)))); ops.Remove(o);
                foreach (var x in ops.Where(x => (x[0] == "newbag" || x[0] == "newcsf") && x[1] == o[1]).ToList()) { give.Add(new KeyValuePair<InstalledMod, string>(user, string.Join("\t", x.Select(Esc)))); ops.Remove(x); }
            }
            TakeOutStrings(w, ops, others, give); TakeOutSamples(w, ops, others, give);
            var handOver = new Dictionary<InstalledMod, Dictionary<string, byte[]>>();
            foreach (var g in mixGone)
            {
                string p = game.FullPath(g.Key);
                if (!File.Exists(p)) continue;
                var mix = MixFile.Open(p);
                if (g.Value == null)
                {
                    if (keepMix) { w.Log.Add(g.Key + " stays for those tiles"); continue; }
                    foreach (var e in mix.Entries.Where(e => e.Name != null))
                    {
                        InstalledMod user;
                        if (!needs.TryGetValue("file|" + e.Name, out user) || user.MixName == null) continue;
                        Dictionary<string, byte[]> l;
                        if (!handOver.TryGetValue(user, out l)) handOver[user] = l = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                        l[e.Name] = mix.Read(e);
                    }
                    w.Delete.Add(p); w.Log.Add("Removed " + g.Key);
                    continue;
                }
                var named = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase); var rest = new List<KeyValuePair<uint, byte[]>>();
                foreach (var e in mix.Entries) if (e.Id == MixId.LocalMixDatabase) continue; else if (e.Name != null) named[e.Name] = mix.Read(e); else rest.Add(new KeyValuePair<uint, byte[]>(e.Id, mix.Read(e)));
                foreach (var o in g.Value) { if (needs.ContainsKey("file|" + o[2])) continue; named.Remove(o[2]); if (o[0] == "mixold") named[o[2]] = System.Convert.FromBase64String(old(o[3])[0]); }
                w.Write[p] = MixFile.Build(named, rest, game.Kind); w.Log.Add("Took " + g.Value.Count + " files out of " + g.Key);
            }
            foreach (var h in handOver)
            {
                string p = game.FullPath(h.Key.MixName);
                if (!File.Exists(p)) continue;
                var mix = MixFile.Open(p);
                var named = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase); var rest = new List<KeyValuePair<uint, byte[]>>();
                foreach (var e in mix.Entries) if (e.Id == MixId.LocalMixDatabase) continue; else if (e.Name != null) named[e.Name] = mix.Read(e); else rest.Add(new KeyValuePair<uint, byte[]>(e.Id, mix.Read(e)));
                foreach (var f in h.Value) named[f.Key] = f.Value;
                w.Write[p] = MixFile.Build(named, rest, game.Kind);
                w.Log.Add("Moved " + h.Value.Count + " shared files to " + h.Key.MixName + " for " + h.Key.Title);
            }
            Commit(w, null);
            foreach (var g in give) File.AppendAllText(Path.Combine(g.Key.Folder, "changes.txt"), g.Value + "\r\n", System.Text.Encoding.UTF8);
            foreach (var h in handOver) foreach (var f in h.Value) { string dir = Path.Combine(h.Key.Folder, "mod", "files"); Directory.CreateDirectory(dir); File.WriteAllBytes(Path.Combine(dir, f.Key), f.Value); }
            return w.Log;
        }

        static bool SameLines(IniDocument a, IniDocument b) => a.Lines.Where(l => l.Trim().Length > 0).SequenceEqual(b.Lines.Where(l => l.Trim().Length > 0));

        void TakeOutStrings(Work w, List<string[]> ops, List<InstalledMod> others, List<KeyValuePair<InstalledMod, string>> give)
        {
            foreach (var g in ops.Where(o => o[0] == "string").GroupBy(o => o[1]))
            {
                string p = game.FullPath(g.Key);
                if (!File.Exists(p)) continue;
                var csf = Csf.Load(File.ReadAllBytes(p));
                if (csf == null) continue;
                foreach (var o in g.Reverse()) { if (csf[o[2]] != o[4]) continue; if (o[3].StartsWith("=")) csf.Set(o[2], o[3].Substring(1)); else csf.Remove(o[2]); }
                if (ops.Any(o => o[0] == "newcsf") && others.Count > 0 && others.Any(x => OpsOf(x).Any(o => o[0] == "string"))) { give.Add(new KeyValuePair<InstalledMod, string>(others.First(x => OpsOf(x).Any(o => o[0] == "string")), "newcsf\t" + Esc(g.Key))); }
                var orig = ops.Any(o => o[0] == "newcsf") ? game.Copies(g.Key).FirstOrDefault(f => f.Path == null && f.Reachable) : null;
                var now = csf.ToBytes();
                if (orig != null && Csf.Load(orig.Read()).ToBytes().SequenceEqual(now)) w.Delete.Add(p); else w.Write[p] = now;
                w.Log.Add("Took " + g.Count() + " names out of " + g.Key);
            }
        }

        void TakeOutSamples(Work w, List<string[]> ops, List<InstalledMod> others, List<KeyValuePair<InstalledMod, string>> give)
        {
            foreach (var g in ops.Where(o => o[0] == "sample").GroupBy(o => o[1]))
            {
                string idx = game.FullPath(g.Key + ".idx"), bag = game.FullPath(g.Key + ".bag");
                if (w.Delete.Contains(idx) || !File.Exists(idx)) continue;
                var list = AudioBag.ReadIndex(File.ReadAllBytes(idx));
                foreach (var o in g.Reverse())
                {
                    list.RemoveAll(e => Text.Same(e.Name, o[2]));
                    if (o[3].Length > 0) { var v = o[3].Split(',').Select(int.Parse).ToArray(); list.Add(new AudioBag.Entry { Name = o[2], Offset = v[0], Size = v[1], SampleRate = v[2], Flags = v[3], ChunkSize = v[4] }); }
                }
                if (ops.Any(o => o[0] == "newbag") && others.Any(x => OpsOf(x).Any(o => o[0] == "sample"))) { give.Add(new KeyValuePair<InstalledMod, string>(others.First(x => OpsOf(x).Any(o => o[0] == "sample")), "newbag\t" + Esc(g.Key))); }
                var orig = ops.Any(o => o[0] == "newbag") ? game.Copies(g.Key + ".idx").FirstOrDefault(f => f.Path == null && f.Reachable) : null;
                var now = AudioBag.WriteIndex(list);
                if (orig != null && AudioBag.WriteIndex(AudioBag.ReadIndex(orig.Read())).SequenceEqual(now)) { w.Delete.Add(idx); w.Delete.Add(bag); }
                else w.Write[idx] = now;
                w.Log.Add("Took " + g.Count() + " sounds out of " + g.Key + ".bag");
            }
        }

        /// <summary>Undo for installs made with TS Mod Installer 2.x: puts back its saved files.</summary>
        List<string> UndoOld(InstalledMod m)
        {
            var log = new List<string>();
            string file = Path.Combine(m.Folder, "restore.txt");
            // the old tool wrote full paths: after copying a game folder they point at the other game
            string home = Path.GetFullPath(game.Folder).TrimEnd('\\') + "\\";
            foreach (var line in File.ReadAllLines(file).Where(l => l.IndexOf(':') > 0))
            {
                string p = line.Substring(line.IndexOf(':') + 1); int bar = p.LastIndexOf('|'); if (bar >= 0) p = p.Substring(0, bar);
                if (Path.IsPathRooted(p) && !Path.GetFullPath(p).StartsWith(home, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("This backup was made for another folder:\n" + p + "\n\nI did not change anything. Open that game to undo it there.");
            }
            foreach (var line in File.ReadAllLines(file))
            {
                int c = line.IndexOf(':');
                if (c < 0) continue;
                string what = line.Substring(0, c), rest = line.Substring(c + 1);
                if (what == "restore")
                {
                    int bar = rest.LastIndexOf('|');
                    if (bar < 0) continue;
                    string dest = rest.Substring(0, bar), name = rest.Substring(bar + 1);
                    if (name.IndexOfAny(new[] { '/', '\\' }) >= 0) continue;
                    File.Copy(Path.Combine(m.Folder, name), dest, true);
                    log.Add("Put back " + Path.GetFileName(dest));
                }
                else if (what == "delete" && File.Exists(rest)) { File.Delete(rest); log.Add("Removed " + Path.GetFileName(rest)); }
            }
            File.Move(file, Path.Combine(m.Folder, "restore_done.txt"));
            game.Reload();
            return log;
        }
    }
}
