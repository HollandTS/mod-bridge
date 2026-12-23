using System;
using System.Collections.Generic;
using System.Linq;

namespace ModBridge
{
    /// <summary>What to do when the target game already has an entry with this name.</summary>
    public enum Clash { None, Same, KeepGame, AsCopy, Replace, Merge }

    public enum FileState { New, SameInGame, DifferentInGame, Missing }

    public class PlanFile
    {
        public FileUse Use;
        public FileState State;
        public Origin Origin;
        public bool Include;
        public bool? UserInclude;
        public bool Reused;         // brought by an earlier mod
        public bool Overwrite;      // the user wants it to replace the file of the game
        public string NewName;      // name in the target
        public byte[] Custom;       // picked by the user
        public string CustomFrom;
        public byte[] Read(Catalog src) => Custom ?? (Use.Sample != null ? Use.Sample.AsFile() : Use.File?.Read());
    }

    public class PalettePick { public Palette From, To; }

    public class PlanUse { public Ref Ref; public PlanItem Item; }

    /// <summary>One entry on its way from the source to the target, with everything the user changed.</summary>
    public class PlanItem
    {
        public Kind Kind;
        public string Id, Theater, ArtName;
        public Item Source;           // null when the user made it (own sound, copy)
        public IniSection Rules, Art; // copies: edits never touch the source
        public bool Main, Include, Edited;
        public double? UserScale;             // picked for this entry; null = like the entry that needs it, or like the whole bridge
        public double Scale = 1;              // what it will be
        public bool? UserInclude;
        public Clash Clash;
        public Clash? UserClash;
        public string NewId, UserNewId, NewArt;
        public string TargetTheater;
        public bool TargetHas, ArtSame;
        public Origin Origin;
        public List<string> Changed = new List<string>(); // keys that differ from what the target has
        public readonly List<PlanFile> Files = new List<PlanFile>();
        public readonly List<PlanUse> Uses = new List<PlanUse>();
        public readonly Dictionary<string, byte[]> CustomFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, PlanFile> fileMemory = new Dictionary<string, PlanFile>(StringComparer.OrdinalIgnoreCase);
        internal string title;
        public string Key => Item.MakeKey(Kind, Id, Theater);
        /// <summary>An earlier mod already brought this very entry, maybe under another name: use that one.</summary>
        public string Reuse, ReuseArt;
        public string OutId => Reuse ?? NewId ?? Id;
        public string OutArt => ReuseArt ?? NewArt ?? ArtName;
        public string Title
        {
            get
            {
                if (Kind == Kind.TileSet) return Rules["SetName"] ?? Id;
                if (Rules != null && KindInfo.IsTechno(Kind) && Rules["UIName"] == null && !string.IsNullOrWhiteSpace(Rules["Name"])) return Rules["Name"];
                return string.IsNullOrWhiteSpace(title) ? Id : title;
            }
            set { title = value; }
        }
        public override string ToString() => Kind + " " + Id;
    }

    /// <summary>Something the user should know or decide before installing.</summary>
    public class PlanNote
    {
        public enum Level { Info, Warning, Problem }
        public Level Weight;
        public PlanItem Item;
        public string Text;
    }

    /// <summary>
    /// The list of things to take out of the source: what the user picked, and everything those need.
    /// Follows the references, compares with the target game (or the original game), and solves name clashes.
    /// </summary>
    public class Plan
    {
        public readonly Catalog Source;
        public Catalog Target;              // null: only extract
        public GameKind TargetKind;
        public string Title = "", Author = "", Description = "";
        public bool Recolour = true;        // adapt colours when the palettes differ
        public double Scale = 1;            // size of everything on the bridge; 0.8 fits RA2 pictures to TS
        public string Smaller = Resizer.DefaultDown, Bigger = Resizer.DefaultUp;
        public Action<string> Progress;     // told what is being worked on
        /// <summary>Palettes the user picked: "unittem.pal>unittem.pal" (what would be used) -> which ones instead.</summary>
        public readonly Dictionary<string, PalettePick> PalettePicks = new Dictionary<string, PalettePick>(StringComparer.OrdinalIgnoreCase);
        public bool FixNames = true;        // drop houses and prerequisites the target does not have
        public HashSet<string> OwnedByThisMod = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // installed before by the same mod
        readonly Dictionary<string, PlanItem> all = new Dictionary<string, PlanItem>();
        readonly List<PlanItem> main = new List<PlanItem>();
        public readonly List<PlanItem> Items = new List<PlanItem>();   // reached now, in reading order
        public readonly List<PlanNote> Notes = new List<PlanNote>();

        // Words that stand for "any building of this sort"
        static readonly HashSet<string> Generic = new HashSet<string>("POWER PROC BARRACKS FACTORY RADAR TECH GDIFACTORY NODFACTORY YURIFACTORY ALLIEDFACTORY SOVIETFACTORY GDIPOWER NAVAL CONYARD SHIPYARD".Split(' '), StringComparer.OrdinalIgnoreCase);

        public Plan(Catalog source, Catalog target, GameKind? kind = null)
        {
            Source = source; Target = target;
            if (target?.Game.Folder != null) ReadMarks(System.IO.Path.Combine(target.Game.Folder, "ModBridge"));
            TargetKind = target?.Game.Kind ?? kind ?? source.Game.Kind;
        }

        readonly Dictionary<string, string[]> marks = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        void ReadMarks(string root)
        {
            if (!System.IO.Directory.Exists(root)) return;
            foreach (var d in System.IO.Directory.GetDirectories(root))
            {
                string f = System.IO.Path.Combine(d, "mod", "modbridge.ini"), st = System.IO.Path.Combine(d, "state.txt");
                if (!System.IO.File.Exists(f) || System.IO.File.Exists(st) && System.IO.File.ReadAllText(st).StartsWith("off")) continue;
                var m = IniDocument.Parse(System.IO.File.ReadAllBytes(f)).GetSection("Marks");
                if (m != null) foreach (var x in m.Pairs) { var v = x.Value.Split('|'); if (v.Length == 3) marks[x.Key] = v; }
            }
        }

        uint SourceCrc(Item i) => Crc32.Compute(Text.Latin1.GetBytes(string.Join("\n", (Source.Section(i)?.ToLines() ?? Enumerable.Empty<string>()).Concat(new[] { "--" }).Concat(Source.ArtOf(i)?.ToLines() ?? Enumerable.Empty<string>()))));

        /// <summary>A mark only counts for the same size.</summary>
        string Sized(uint crc, PlanItem p) => p == null || p.Scale == 1 ? crc.ToString("X8") : crc.ToString("X8") + "@" + p.Scale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + (p.Scale < 1 ? Smaller : Bigger);

        /// <summary>The user wants this very entry in another size: then the one in the game is not good enough.</summary>
        static bool Resized(PlanItem p) => p.Scale != 1 && (p.Main || p.UserScale != null) && CanScale(p.Kind);
        public static bool CanScale(Kind k) => KindInfo.IsTechno(k) || k == Kind.Animation || k == Kind.VoxelAnim || k == Kind.Projectile || k == Kind.Particle || k == Kind.Terrain || k == Kind.Overlay || k == Kind.Smudge;
        static bool IsIcon(FileUse f) => f.What.IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0 || f.What == "Rank sign";
        static bool CanScale(PlanItem p, FileUse f) => p.Scale != 1 && CanScale(p.Kind) && !IsIcon(f) && f.Sample == null && System.Text.RegularExpressions.Regex.IsMatch(f.Name, @"\.(shp|vxl|tem|sno|urb|des|lun|ubn|[a-z0-9]{3})$") && !System.Text.RegularExpressions.Regex.IsMatch(f.Name, @"\.(hva|pal|pcx|aud|wav|ini)$");

        /// <summary>The name this file has in the target when an earlier mod brought exactly this one, else null.</summary>
        string MarkOf(FileUse f, PlanItem p)
        {
            string[] m;
            if (f.File == null || f.Sample != null || Target == null || !marks.TryGetValue("file|" + f.Name, out m)) return null;
            return Target.Game.Has(m[1]) && m[0] == Sized(Crc(f.File), p) ? m[1] : null;
        }

        public bool CrossGame => (TargetKind == GameKind.TiberianSun) != Source.Game.IsTs;
        public IEnumerable<PlanItem> Mains => main;
        public bool Has(Item i) => main.Any(m => m.Source == i);
        public PlanItem Get(Kind k, string id, string theater = null) => all.Get(Item.MakeKey(k, id, theater));

        public PlanItem AddMain(Item i)
        {
            var p = GetOrMake(i);
            if (!main.Contains(p)) { main.Add(p); p.Main = true; }
            return p;
        }

        public void RemoveMain(Item i)
        {
            var p = all.Get(i.Key);
            if (p == null) return;
            main.Remove(p); p.Main = false;
        }

        /// <summary>Continues with the picks and edits of another plan (the target changed).</summary>
        public void TakeOver(Plan o)
        {
            foreach (var x in o.all) { if (!all.ContainsKey(x.Key)) all[x.Key] = x.Value; x.Value.TargetTheater = null; }
            main.AddRange(o.main.Where(m => !main.Contains(m)));
        }

        public void Clear() { main.Clear(); all.Clear(); Items.Clear(); Notes.Clear(); }

        PlanItem GetOrMake(Item i)
        {
            PlanItem p;
            if (all.TryGetValue(i.Key, out p)) return p;
            var s = Source.Section(i); var a = Source.ArtOf(i);
            p = new PlanItem { Kind = i.Kind, Id = i.Id, Theater = i.Theater, Source = i, Rules = s?.Clone(), Art = a?.Clone(), ArtName = Source.ArtNameOf(i), Origin = i.Origin, title = i.Title };
            all[i.Key] = p;
            return p;
        }

        /// <summary>A new entry made by the user, like a sound from their own file.</summary>
        public PlanItem AddOwn(Kind k, string id, IniSection rules, IDictionary<string, byte[]> files)
        {
            var p = new PlanItem { Kind = k, Id = id, Rules = rules, Origin = Origin.Unique, ArtName = Catalog.ArtName(k, id, rules), Edited = true };
            if (files != null) foreach (var f in files) p.CustomFiles[f.Key] = f.Value;
            all[p.Key] = p;
            return p;
        }

        // ---------- changes by the user ----------

        public void SetKey(PlanItem p, IniRole role, string key, string value)
        {
            bool art = role == IniRole.Art;
            var s = art ? p.Art : p.Rules;
            if (s == null) { s = new IniSection(art ? p.ArtName ?? p.Id : p.Id); if (art) p.Art = s; else p.Rules = s; }
            if (value == null) s.Remove(key); else s.Set(key, value.Trim());
            p.Edited = true;
        }

        /// <summary>Uses an entry of the target game (nothing is copied) or of the source (comes along when needed).</summary>
        public void PickEntry(PlanItem p, IniRole role, string key, Kind kind, string id, bool fromTarget, bool add = false)
        {
            var s = role == IniRole.Art ? p.Art : p.Rules;
            string old = s?[key];
            SetKey(p, role, key, add && !Text.IsNone(old) ? old + "," + id : id);
            var src = Source.Find(kind, id);
            if (src != null) { var c = GetOrMake(src); c.UserInclude = fromTarget ? false : (bool?)null; }
        }

        /// <summary>Takes a sound file of the user as a new voice or sound. Returns the name it got.</summary>
        public string AddOwnSound(PlanItem p, IniRole role, string key, string name, byte[] file, bool add)
        {
            var snd = Snd.Load(file);
            if (snd == null) throw new System.IO.InvalidDataException("This is not a WAV or AUD file I can read.");
            string id = new string(name.Where(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_' || c == '-')).ToArray()).ToUpperInvariant();
            if (id.Length == 0) id = "MYSOUND";
            if (id.Length > 14) id = id.Substring(0, 14);
            if (!NameFree(id, Kind.Sound) || all.ContainsKey(Item.MakeKey(Kind.Sound, id))) id = FreeName(id.Length > 12 ? id.Substring(0, 12) : id, Kind.Sound);
            bool ts = Source.Game.IsTs;
            var s = new IniSection(id);
            if (ts) s.Set("Priority", "10"); else { s.Set("Sounds", id); s.Set("Volume", "80"); }
            AddOwn(Kind.Sound, id, s, new Dictionary<string, byte[]> { { id.ToLowerInvariant() + (ts ? ".aud" : ".wav"), ts && file[0] == 'R' ? snd.ToAud() : !ts && file[0] != 'R' ? snd.ToWav() : file } });
            PickEntry(p, role, key, Kind.Sound, id, false, add);
            return id;
        }

        /// <summary>Puts a file of the user in place of one of the entry's files.</summary>
        public void ReplaceFile(PlanItem p, string fileName, byte[] data, string from)
        {
            p.CustomFiles[fileName] = data;
            PlanFile m;
            if (!p.fileMemory.TryGetValue(fileName, out m)) p.fileMemory[fileName] = m = new PlanFile();
            m.CustomFrom = from; m.UserInclude = null;
            p.Edited = true;
        }

        /// <summary>A sidebar icon of the user; works for entries that had none.</summary>
        public void SetCameo(PlanItem p, byte[] shp, string from)
        {
            bool sw = p.Kind == Kind.SuperWeapon;
            string key = sw ? "SidebarImage" : "Cameo";
            var s = sw ? p.Rules : p.Art;
            string stem = s?[key];
            if (Text.IsNone(stem) || Text.Same(stem, "XXICON") || p.CustomFiles.ContainsKey(stem + ".shp") == false)
            {
                stem = (p.OutId.Length > 18 ? p.OutId.Substring(0, 18) : p.OutId) + "ICON";
                if (!NameFree(stem, p.Kind)) stem = FreeName(stem, p.Kind);
                SetKey(p, sw ? IniRole.Rules : IniRole.Art, key, stem);
                if (!sw) p.Art.Remove("CameoPCX");
            }
            ReplaceFile(p, stem.ToLowerInvariant() + ".shp", shp, from);
        }

        public void Reset(PlanItem p)
        {
            if (p.Source == null) return;
            p.Rules = Source.Section(p.Source)?.Clone(); p.ArtName = Source.ArtNameOf(p.Source); p.Art = Source.ArtOf(p.Source)?.Clone();
            p.CustomFiles.Clear(); p.fileMemory.Clear(); p.Edited = false; p.UserNewId = null; p.UserClash = null; p.UserInclude = null; p.UserScale = null; p.title = p.Source.Title;
        }

        // ---------- working it out ----------

        public void Recompute()
        {
            Items.Clear(); Notes.Clear();
            var seen = new HashSet<PlanItem>();
            var queue = new Queue<PlanItem>(main);
            foreach (var m in main) { seen.Add(m); m.Scale = m.UserScale ?? Scale; }
            taken.Clear(); planStems.Clear();
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                Items.Add(p);
                p.Uses.Clear();
                Judge(p);
                if (p.Rules != null && Catalog.ArtName(p.Kind, p.Id, p.Rules) != p.ArtName) FollowImage(p);
                foreach (var r in Source.RefsOf(p.Kind, p.Id, p.Rules, p.Art))
                {
                    var c = all.Get(Item.MakeKey(r.Kind, r.Id));
                    if (c == null && r.Target != null) c = GetOrMake(r.Target);
                    if (c == p) continue;
                    p.Uses.Add(new PlanUse { Ref = r, Item = c });
                    if (c == null) { if (p.Include && !r.Soft && !Known(r)) Note(p, p.Main ? PlanNote.Level.Warning : PlanNote.Level.Info, r.Key + "=" + r.Id + " names something that is not in the source" + (Target != null ? " and not in your game." : ".")); continue; }
                    bool wanted = !r.Soft;
                    if (seen.Contains(c)) { if (wanted && !c.Main && p.Include && !c.Include && c.UserInclude == null && Wants(c)) c.Include = true; continue; }
                    seen.Add(c);
                    c.Scale = c.UserScale ?? p.Scale;
                    c.Include = p.Include && (c.UserInclude ?? (wanted && Wants(c)));
                    queue.Enqueue(c);
                }
            }
            // something first met through an entry that stays home can be switched on later: then its own parts come along too
            var on = new Queue<PlanItem>(Items.Where(p => p.Include));
            while (on.Count > 0)
                foreach (var u in on.Dequeue().Uses)
                {
                    var c = u.Item;
                    if (c == null || c.Main || c.Include || !(c.UserInclude ?? (!u.Ref.Soft && Wants(c)))) continue;
                    c.Include = true; on.Enqueue(c);
                    foreach (var x in c.Uses.Where(x => x.Item == null && !x.Ref.Soft && !Known(x.Ref)))
                        Note(c, PlanNote.Level.Info, x.Ref.Key + "=" + x.Ref.Id + " names something that is not in the source" + (Target != null ? " and not in your game." : "."));
                }
            // an entry that was switched off can't pull others in
            Prune();
            foreach (var p in Items.Where(p => p.Include)) SolveNames(p);
            foreach (var p in Items) Files(p);
            foreach (var p in Items.Where(p => p.Include)) CheckNames(p);
            AddNotes();
        }

        bool Known(Ref r)
        {
            if (Generic.Contains(r.Id)) return true;
            if (Target != null && Target.Find(r.Kind, r.Id) != null) return true;
            return Vanilla.For(TargetKind).HasSection(KindInfo.Of(r.Kind).Home, null, r.Id) || r.Kind == Kind.Sound && Vanilla.For(TargetKind).HasFile(r.Id + ".aud");
        }

        void Prune()
        {
            var ok = new HashSet<PlanItem>(main);
            var q = new Queue<PlanItem>(main);
            while (q.Count > 0)
            {
                var p = q.Dequeue();
                if (!p.Include) continue;
                foreach (var u in p.Uses) if (u.Item != null && ok.Add(u.Item)) q.Enqueue(u.Item);
            }
            foreach (var p in Items) if (!ok.Contains(p)) p.Include = false;
            Items.RemoveAll(p => !ok.Contains(p));
        }

        /// <summary>By default: take it along when the target does not have it.</summary>
        bool Wants(PlanItem c)
        {
            Judge(c);
            if (c.Clash == Clash.Same) return false;
            if (!c.TargetHas) return true;
            return c.Clash != Clash.KeepGame;
        }

        void Judge(PlanItem p)
        {
            var role = KindInfo.Of(p.Kind).Home;
            p.Changed.Clear();
            p.ArtSame = false;
            p.Reuse = p.ReuseArt = null;
            bool same = true;
            string[] mk;
            if (Target != null && p.Source != null && !p.Edited && p.CustomFiles.Count == 0 && p.UserClash == null && p.UserNewId == null && !(p.Main && p.UserInclude == true) && p.Kind != Kind.TileSet
                && marks.TryGetValue(p.Kind + "|" + p.Id, out mk) && (Target.Find(p.Kind, mk[1]) != null || Target.Game.Art.View.Has(mk[1])) && mk[0] == Sized(SourceCrc(p.Source), p))
            {
                p.TargetHas = p.ArtSame = true; p.Clash = Clash.Same; p.Reuse = mk[1]; p.ReuseArt = mk[2].Length > 0 ? mk[2] : null;
                if (p.Main) p.Include = false;
                return;
            }
            if (p.Kind == Kind.TileSet)
            {
                if (p.TargetTheater == null) p.TargetTheater = DefaultTheater(p.Theater);
                p.TargetHas = false;
                if (Target != null) p.TargetHas = same = Target.Items.Any(i => i.Kind == Kind.TileSet && Text.Same(i.Theater, p.TargetTheater) && Text.Same(Target.Section(i)["FileName"], p.Rules["FileName"]) && Text.Same(i.Title, p.Rules["SetName"]));
                else if (!CrossGame) p.TargetHas = same = p.Origin == Origin.Vanilla;
            }
            else if (Target != null)
            {
                var g = Target.Game;
                var view = role == IniRole.Art ? g.Art.View : g.Set(role).View;
                bool listed = Target.Find(p.Kind, p.Id) != null;
                p.TargetHas = view.Has(p.Id) || listed;
                if (role == IniRole.Art) p.TargetHas = g.Art.View.Has(p.Id) || listed && g.Has(p.Id + ".shp");
                if (p.Kind == Kind.Sound && !p.TargetHas) p.TargetHas = Target.Sounds.Find(p.Id) != null && p.Source != null && p.Origin == Origin.Vanilla;
                if (p.TargetHas)
                {
                    if (p.Rules != null) same &= Compare(p.Rules, g.Set(role == IniRole.Art ? IniRole.Rules : role).View[p.Id], p.Changed);
                }
                if (p.ArtName != null && p.Art != null)
                {
                    var a = g.Art.View[p.ArtName];
                    p.ArtSame = a != null && Compare(p.Art, a, p.Changed);
                    if (p.TargetHas) same &= p.ArtSame;
                }
            }
            else
            {
                var v = Vanilla.For(TargetKind);
                var o = Origin.Vanilla;
                if (p.Rules != null && role != IniRole.Art) o = v.SectionOrigin(role, null, p.Rules, p.Changed);
                else if (p.Art != null) o = v.SectionOrigin(IniRole.Art, null, p.Art, p.Changed);
                else o = CrossGame ? Origin.Unique : p.Origin;
                p.TargetHas = o != Origin.Unique;
                if (p.Art != null && p.ArtName != null) { var ao = v.SectionOrigin(IniRole.Art, null, p.Art, role == IniRole.Art || !p.TargetHas ? null : p.Changed); p.ArtSame = ao == Origin.Vanilla; if (p.TargetHas && ao != Origin.Vanilla) o = Origin.Changed; }
                same = o == Origin.Vanilla;
            }
            if (Resized(p)) same = p.ArtSame = false;
            if (p.TargetHas && same && p.Kind != Kind.TileSet && !SameFiles(p)) same = false;
            if (!p.TargetHas) p.Clash = Clash.None;
            else if (same && !p.Edited) p.Clash = Clash.Same;
            else if (p.UserClash != null) p.Clash = p.UserClash.Value;
            else if (OwnedByThisMod.Contains(p.Id)) p.Clash = Clash.Replace;
            else if (p.Edited || Resized(p)) p.Clash = Clash.AsCopy; // never lose what the user changed
            else p.Clash = p.Main && !(Target == null && p.Origin == Origin.Changed) || p.Origin == Origin.Unique ? Clash.AsCopy : p.Main ? Clash.Replace : Clash.KeepGame;
            if (p.Main) p.Include = p.UserInclude ?? (p.Clash != Clash.Same && p.Clash != Clash.KeepGame || Target == null);
        }

        static bool Compare(IniSection a, IniSection b, List<string> changed)
        {
            if (b == null) return a.Count == 0;
            bool same = true;
            foreach (var x in a.Pairs) if (!Text.Same(x.Value.Replace(" ", ""), (b[x.Key] ?? "\0").Replace(" ", ""))) { same = false; if (!changed.Contains(x.Key)) changed.Add(x.Key); }
            foreach (var x in b.Pairs) if (!a.Has(x.Key)) { same = false; if (!changed.Contains(x.Key)) changed.Add(x.Key); }
            return same;
        }

        /// <summary>The entry can be the same while its picture is not.</summary>
        bool SameFiles(PlanItem p)
        {
            if (p.CustomFiles.Count > 0) return false;
            if (p.Origin == Origin.Vanilla && Target == null) return Source.FilesOf(p.Kind, p.Id, p.Rules, p.Art, p.Theater).All(f => !f.Exists || Source.OriginOf(f) == Origin.Vanilla);
            foreach (var f in Source.FilesOf(p.Kind, p.Id, p.Rules, p.Art, p.Theater))
            {
                var s = StateOf(p, f, f.Name, null);
                if (s == FileState.DifferentInGame || (s == FileState.New && f.Main)) return false;
            }
            return true;
        }

        readonly Dictionary<GameFile, uint> crc = new Dictionary<GameFile, uint>();
        uint Crc(GameFile f) { uint c; if (!crc.TryGetValue(f, out c)) crc[f] = c = Crc32.Compute(f.Read()); return c; }

        FileState StateOf(PlanItem p, FileUse f, string name, byte[] custom)
        {
            var st = StateAsIs(p, f, name, custom);
            return st == FileState.SameInGame && f.Exists && custom == null && Resized(p) && CanScale(p, f) && !Text.Same(MarkOf(f, p), name) ? FileState.DifferentInGame : st;
        }

        FileState StateAsIs(PlanItem p, FileUse f, string name, byte[] custom)
        {
            if (!f.Exists && custom == null) return Target != null && (Target.Game.Has(name) || Target.Sounds.Find(Text.Stem(name)) != null && Text.Ext(name) != ".shp") ? FileState.SameInGame : FileState.Missing;
            if (custom == null && Text.Same(MarkOf(f, p), name)) return FileState.SameInGame;
            if (f.Sample != null)
            {
                string n = Text.Stem(name);
                if (Target == null) return custom == null && !CrossGame && f.Sample.Origin(Source.Vanilla) == Origin.Vanilla ? FileState.SameInGame : FileState.New;
                var t = Target.Sounds.Find(n);
                if (t == null) return FileState.New;
                if (custom == null && t.Entry != null && f.Sample.Entry != null && t.Entry.Size == f.Sample.Entry.Size) return FileState.SameInGame;
                if (custom == null && t.File != null && f.Sample.File != null && Crc(t.File) == Crc(f.Sample.File)) return FileState.SameInGame;
                return SameSound(custom != null ? Snd.Load(custom) : f.Sample.Decode(), t.Decode()) ? FileState.SameInGame : FileState.DifferentInGame;
            }
            var file = f.File ?? f.Sample?.File;
            if (Target != null)
            {
                var t = Target.Game.Find(name);
                if (t == null) return FileState.New;
                if (custom != null) return Crc32.Compute(custom) == Crc(t) ? FileState.SameInGame : FileState.DifferentInGame;
                return (t.Size < 0 || file.Size < 0 || t.Size == file.Size) && Crc(t) == Crc(file) ? FileState.SameInGame : FileState.DifferentInGame;
            }
            var v = Vanilla.For(TargetKind);
            if (!v.HasFile(name)) return custom == null && v.FileOrigin(file) == Origin.Vanilla ? FileState.SameInGame : FileState.New;
            return custom == null && v.FileOrigin(file) == Origin.Vanilla ? FileState.SameInGame : FileState.DifferentInGame;
        }

        /// <summary>Sounds can be stored in different ways and still be the same.</summary>
        static bool SameSound(Snd a, Snd b)
        {
            if (a == null || b == null || a.Rate != b.Rate || Math.Abs(a.Samples.Length - b.Samples.Length) > 2) return false;
            for (int i = 0; i < Math.Min(a.Samples.Length, b.Samples.Length); i++) if (Math.Abs(a.Samples[i] - b.Samples[i]) > .01f) return false;
            return true;
        }

        // ---------- names ----------

        readonly HashSet<string> taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool NameFree(string n, Kind k)
        {
            if (taken.Contains(n)) return false;
            if (Target != null)
            {
                var g = Target.Game;
                if (g.Rules.View.Has(n) || g.Art.View.Has(n) || Target.Named(n).Count > 0 || g.Has(n + ".shp") || g.Has(n + ".vxl")) return false;
                if (k == Kind.Sound && (g.Sound.View.Has(n) || Target.Sounds.Find(n) != null)) return false;
            }
            else
            {
                var v = Vanilla.For(TargetKind);
                if (v.HasSection(IniRole.Rules, null, n) || v.HasSection(IniRole.Art, null, n) || v.HasFile(n + ".shp") || v.HasFile(n + ".vxl")) return false;
            }
            return Source.Named(n).Count == 0 && !Source.Game.Art.View.Has(n) && !Source.Game.Has(n + ".shp") && !Source.Game.Has(n + ".vxl");
        }

        /// <summary>A free name close to the old one. The first two letters stay: they can stand for the theater.</summary>
        public string FreeName(string old, Kind k)
        {
            int max = k == Kind.Sound ? 14 : 22;
            string b = old.Length > max - 2 ? old.Substring(0, max - 2) : old;
            foreach (var add in new[] { "X", "MB" }.Concat(Enumerable.Range(2, 97).Select(i => i.ToString())))
                if (NameFree(b + add, k)) { taken.Add(b + add); return b + add; }
            return b + "Z";
        }

        public string CheckNewName(PlanItem p, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Type a name.";
            if (name.Length > 24) return "At most 24 characters.";
            if (name.Any(c => !(c < 128 && (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.')))) return "Use only letters, numbers, - and _.";
            if (!Text.Same(name, p.Id) && !Text.Same(name, p.NewId) && !NameFree(name, p.Kind)) return "This name is taken already.";
            return null;
        }

        void SolveNames(PlanItem p)
        {
            p.NewId = null; p.NewArt = null;
            if (p.Kind == Kind.TileSet) return;
            if (p.UserNewId != null && !Text.Same(p.UserNewId, p.Id)) { p.NewId = p.UserNewId; taken.Add(p.NewId); }
            else if (p.Clash == Clash.AsCopy) p.NewId = FreeName(p.Id, p.Kind);
            if (p.ArtName == null) return;
            if (KindInfo.Of(p.Kind).Home == IniRole.Art) { p.NewArt = p.NewId; return; }
            // The art name follows when the entry gets a new name, or when the target has other art or files under it.
            bool own = Text.Same(p.ArtName, p.Id);
            bool clash = false;
            if (p.Clash != Clash.Replace && p.Clash != Clash.Merge)
            {
                clash = p.Art != null && !p.ArtSame && (Target != null ? Target.Game.Art.View.Has(p.ArtName) : Vanilla.For(TargetKind).HasSection(IniRole.Art, null, p.ArtName));
                if (!clash) clash = Source.FilesOf(p.Kind, p.Id, p.Rules, p.Art).Any(f => f.Key == null && !Memory(p, f).Overwrite && Memory(p, f).UserInclude != false && StateOf(p, f, f.Name, p.CustomFiles.Get(f.Name)) == FileState.DifferentInGame);
            }
            if (p.NewId != null && own && (p.Art != null || Source.FilesOf(p.Kind, p.Id, p.Rules, p.Art).Any(f => f.Key == null)) && (!p.ArtSame || clash)) p.NewArt = p.NewId;
            else if (p.NewId != null && own && p.ArtSame) p.NewArt = null; // same picture: point at it with Image=
            else if (clash) p.NewArt = !own && NameFree(p.OutId, p.Kind) ? p.OutId : FreeName(p.ArtName, p.Kind);
        }

        /// <summary>The user picked another Image=: use that art section from now on.</summary>
        void FollowImage(PlanItem p)
        {
            p.ArtName = Catalog.ArtName(p.Kind, p.Id, p.Rules);
            var a = Source.Game.Art.View[p.ArtName] ?? Target?.Game.Art.View[p.ArtName];
            p.Art = a?.Clone();
            p.fileMemory.Clear();
            Judge(p);
        }

        // ---------- files ----------

        PlanFile Memory(PlanItem p, FileUse f)
        {
            PlanFile m;
            if (!p.fileMemory.TryGetValue(f.Name, out m)) p.fileMemory[f.Name] = m = new PlanFile();
            m.Use = f;
            return m;
        }

        void Files(PlanItem p)
        {
            p.Files.Clear();
            string ext = null;
            Theater tt = p.Kind == Kind.TileSet ? TargetTheaterOf(p) : null, st = p.Kind == Kind.TileSet ? Source.Game.Theaters.FirstOrDefault(t => Text.Same(t.Id, p.Theater)) : null;
            var stems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Source.FilesOf(p.Kind, p.Id, p.Rules, p.Art, p.Theater).Concat(ExtraFiles(p)))
            {
                var m = Memory(p, f);
                byte[] own;
                if (p.CustomFiles.TryGetValue(f.Name, out own)) m.Custom = own; else { m.Custom = null; m.CustomFrom = null; }
                if (tt != null) ext = st != null && !f.Name.EndsWith(st.Ext, StringComparison.OrdinalIgnoreCase) ? "." + tt.MMSuffix.ToLowerInvariant() : tt.Ext;
                m.Origin = m.Custom != null ? Origin.Unique : Source.OriginOf(f);
                m.NewName = f.Name;
                if (ext != null) m.NewName = Text.Stem(f.Name) + ext;
                if (f.Key == null && p.NewArt != null && p.Kind != Kind.Sound) m.NewName = Swap(f.Name, f.Stem, p.Art?["Image"] != null && !Text.IsNone(p.Art["Image"]) ? NewStem(stems, p, f) : p.NewArt);
                else if (f.Key == null && p.Kind == Kind.Sound && p.NewId != null) m.NewName = Swap(f.Name, f.Stem, p.NewId);
                string was = m.Custom == null && m.UserInclude != true ? MarkOf(f, p) : null;
                m.Reused = was != null && (f.Key != null || p.Reuse != null || Text.Same(was, m.NewName));
                if (m.Reused) m.NewName = was;
                m.State = StateOf(p, f, m.NewName, m.Custom);
                // a file named by a key can simply get another name
                if (m.State == FileState.DifferentInGame && !m.Overwrite && m.UserInclude != false && p.Include && f.Key != null && f.Role != IniRole.Info && p.Clash != Clash.Replace && p.Clash != Clash.Merge)
                {
                    m.NewName = Swap(ext != null ? Text.Stem(f.Name) + ext : f.Name, f.Stem, NewStem(stems, p, f));
                    m.State = StateOf(p, f, m.NewName, m.Custom);
                }
                m.Include = p.Include && m.State != FileState.Missing && (m.UserInclude ?? (m.State == FileState.New || m.State == FileState.DifferentInGame));
                p.Files.Add(m);
            }
            // files that belong together must all come from the earlier mod, or none
            foreach (var g in p.Files.Where(m => m.Use.Key != null).GroupBy(m => m.Use.Key + "|" + m.Use.Stem).Where(g => g.Any(m => m.Reused) && g.Any(m => !m.Reused && m.State != FileState.Missing)).ToList())
            {
                string ns = NewStem(stems, p, g.First().Use);
                foreach (var m in g) { m.Reused = false; m.State = StateOf(p, m.Use, Swap(m.Use.Name, m.Use.Stem, ns), m.Custom); m.Include = p.Include && m.State == FileState.New && m.UserInclude != false; }
            }
            // every file with one stem must follow it
            foreach (var m in p.Files.Where(m => !m.Reused))
            {
                string ns;
                if (tt != null) ext = st != null && !m.Use.Name.EndsWith(st.Ext, StringComparison.OrdinalIgnoreCase) ? "." + tt.MMSuffix.ToLowerInvariant() : tt.Ext;
                if (m.Use.Key != null && stems.TryGetValue(m.Use.Key + "|" + m.Use.Stem, out ns))
                {
                    m.NewName = Swap(ext != null ? Text.Stem(m.Use.Name) + ext : m.Use.Name, m.Use.Stem, ns);
                    if (m.State == FileState.SameInGame || m.State == FileState.DifferentInGame) { m.State = StateOf(p, m.Use, m.NewName, m.Custom); if (m.UserInclude == null) m.Include = p.Include && m.State == FileState.New; }
                }
            }
        }

        IEnumerable<FileUse> ExtraFiles(PlanItem p)
        {
            var have = new HashSet<string>(Source.FilesOf(p.Kind, p.Id, p.Rules, p.Art, p.Theater).Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var c in p.CustomFiles.Where(c => !have.Contains(c.Key)).ToList())
                yield return new FileUse { Name = c.Key.ToLowerInvariant(), What = "Added file", Role = IniRole.Info, Key = "", Stem = Text.Stem(c.Key), File = new GameFile { Name = c.Key, Memory = c.Value, Size = c.Value.Length, Where = "your file" } };
        }

        readonly Dictionary<string, string> planStems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string NewStem(Dictionary<string, string> stems, PlanItem p, FileUse f)
        {
            string k = f.Key + "|" + f.Stem, s;
            if (stems.TryGetValue(k, out s)) return s;
            // the same file used by several entries gets one new name
            bool own = p.CustomFiles.ContainsKey(f.Name);
            if (own || !planStems.TryGetValue(f.Stem, out s)) { s = FreeName(f.Stem, p.Kind); if (!own) planStems[f.Stem] = s; }
            return stems[k] = s;
        }

        /// <summary>GTPOWR.shp with GAPOWR becoming GAPOWRX gives GTPOWRX.shp.</summary>
        static string Swap(string name, string stem, string newStem)
        {
            if (name.Length < stem.Length) return name;
            string head = name.Substring(0, stem.Length), tail = name.Substring(stem.Length);
            if (stem.Length > 1 && newStem.Length > 1 && char.ToLowerInvariant(head[1]) != char.ToLowerInvariant(stem[1])) newStem = newStem[0].ToString() + head[1] + newStem.Substring(2);
            return (newStem + tail).ToLowerInvariant();
        }

        // ---------- theaters ----------

        public List<Theater> TargetTheaters => Target != null ? Target.Game.Theaters : Game.FromFiles("", TargetKind, new GameFile[0]).Theaters.Concat(CrossGame ? new List<Theater>() : Source.Game.Theaters).GroupBy(t => t.Id).Select(g => g.First()).ToList();
        public Theater TargetTheaterOf(PlanItem p) => TargetTheaters.FirstOrDefault(t => Text.Same(t.Id, p.TargetTheater));
        string DefaultTheater(string id) => (TargetTheaters.FirstOrDefault(t => Text.Same(t.Id, id)) ?? TargetTheaters.First()).Id;

        // ---------- notes ----------

        void Note(PlanItem p, PlanNote.Level l, string text) { if (!Notes.Any(n => n.Item == p && n.Text == text)) Notes.Add(new PlanNote { Item = p, Weight = l, Text = text }); }

        readonly Dictionary<PlanItem, Dictionary<string, string>> fixes = new Dictionary<PlanItem, Dictionary<string, string>>();

        /// <summary>Houses and buildings the entry mentions but the target does not have.</summary>
        void CheckNames(PlanItem p)
        {
            fixes.Remove(p);
            if (Target == null || p.Rules == null) return;
            foreach (var g in p.Uses.Where(u => u.Ref.Soft && u.Ref.Role == IniRole.Rules && (u.Ref.Kind == Kind.House || u.Ref.Kind == Kind.Building)).GroupBy(u => u.Ref.Key))
            {
                var gone = g.Where(u => !(u.Item != null && u.Item.Include) && !Generic.Contains(u.Ref.Id) && Target.Find(u.Ref.Kind, u.Ref.Id) == null && !(u.Ref.Kind == Kind.House && Target.Game.Rules.View.Has(u.Ref.Id))).Select(u => u.Ref.Id).ToList();
                if (gone.Count == 0) continue;
                var left = Text.SplitList(p.Rules[g.Key]).Where(t => !gone.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();
                string now = string.Join(",", left);
                if (left.Count == 0 && Text.Same(g.Key, "Owner")) now = string.Join(",", Target.Items.Where(i => i.Kind == Kind.House && !Text.Same(i.Id, "Neutral") && !Text.Same(i.Id, "Special") && !Text.Same(i.Id, "Civilian")).Select(i => i.Id));
                if (!FixNames) { Note(p, PlanNote.Level.Warning, g.Key + ": your game does not have " + string.Join(", ", gone) + "."); continue; }
                Dictionary<string, string> d;
                if (!fixes.TryGetValue(p, out d)) fixes[p] = d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                d[g.Key] = now;
                Note(p, PlanNote.Level.Warning, "Your game does not have " + string.Join(", ", gone) + ", so " + g.Key + (now.Length == 0 ? " is left out." : " becomes " + now + ".") + (Text.Same(g.Key, "Prerequisite") && now.Length == 0 ? " Pick another building if it should need one." : ""));
            }
        }

        void AddNotes()
        {
            if (CrossGame) Note(null, PlanNote.Level.Warning, "The source is for " + Source.Game.KindName + " and goes to " + Game.NameOf(TargetKind) + ". Pictures, models and sounds are converted, but balance, sizes and some INI keys may need your own touch.");
            foreach (var p in Items.Where(p => p.Include))
            {
                var miss = p.Files.Where(f => f.State == FileState.Missing).Select(f => f.Use.Name).ToList();
                if (miss.Count > 0) Note(p, p.Main ? PlanNote.Level.Warning : PlanNote.Level.Info, "The source itself does not have " + string.Join(", ", miss.Take(4)) + (miss.Count > 4 ? " and " + (miss.Count - 4) + " more" : "") + ".");
                if (p.NewId != null && p.UserNewId == null) Note(p, PlanNote.Level.Info, (Target != null ? "Your game" : Game.NameOf(TargetKind)) + " already has another " + p.Id + ", so this one gets the name " + p.NewId + ".");
                if (Target != null && p.Clash == Clash.Replace && p.TargetHas) Note(p, PlanNote.Level.Info, "Replaces the " + p.Id + " that is there now.");
                if (KindInfo.ListIsIndexed(p.Kind) && p.Kind == Kind.Overlay && Target != null)
                {
                    int n = Target.Game.Rules.View.ListNames("OverlayTypes").Count + Items.Count(i => i.Include && i.Kind == Kind.Overlay && !i.TargetHas);
                    if (n > 255) Note(null, PlanNote.Level.Warning, "Your game would have " + n + " overlays. Maps can only hold the first 255" + (Target.Game.HasVinifera || Target.Game.HasPhobos ? " unless your engine extension raises that limit." : "."));
                }
                if (p.Kind == Kind.TileSet && CrossGame) Note(p, PlanNote.Level.Problem, "Tiles of TS are 48x24 and of RA2 60x30, so they can't be used in the other game.");
            }
        }

        // ---------- result ----------

        /// <summary>draft: everything but the resizing, to show what would change without the wait.</summary>
        public Bundle Build(bool draft = false)
        {
            this.draft = draft; worked = 0;
            var b = new Bundle { Title = Title.Length > 0 ? Title : main.Count > 0 ? main[0].Title : "My mod", Author = Author, Notes = Description, Kind = TargetKind, From = Source.Game.Title };
            var inc = Items.Where(p => p.Include).ToList();
            foreach (var m in main.Where(m => m.Include)) b.Main.Add(m.Kind + "|" + m.OutId + "|" + m.Title.Replace("|", "/"));
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Target != null)
            {
                // Other mods may have brought these before: remember that this mod uses them too.
                foreach (var p in Items.Where(p => !p.Include && p.TargetHas && (p.Origin != Origin.Vanilla || p.Reuse != null) && p.Kind != Kind.TileSet && Items.Any(o => o.Include && o.Uses.Any(u => u.Item == p))))
                {
                    b.Needs.Add((KindInfo.Of(p.Kind).Home == IniRole.Art ? IniRole.Art : KindInfo.Of(p.Kind).Home) + "|" + p.OutId);
                    if (p.ArtName != null && KindInfo.Of(p.Kind).Home != IniRole.Art) b.Needs.Add("Art|" + p.OutArt);
                    foreach (var f in p.Files.Where(f => f.State == FileState.SameInGame && (f.Origin != Origin.Vanilla || f.Reused))) b.Needs.Add("file|" + f.NewName);
                }
                foreach (var p in inc) foreach (var f in p.Files.Where(f => !f.Include && f.State == FileState.SameInGame && (f.Origin != Origin.Vanilla || f.Reused))) b.Needs.Add("file|" + f.NewName);
            }
            foreach (var p in inc)
            {
                var ki = KindInfo.Of(p.Kind);
                b.Contents.Add(ki.One + ": " + p.OutId + (Text.Same(p.Title, p.OutId) ? "" : " (" + p.Title + ")"));
                var r = p.Rules?.Clone(); var a = p.Art?.Clone();
                // 1. names of other entries that changed
                foreach (var u in p.Uses.Where(u => u.Item != null && (u.Item.Include && u.Item.NewId != null || u.Item.Reuse != null && !Text.Same(u.Item.Reuse, u.Ref.Id))))
                {
                    var s = u.Ref.Role == IniRole.Art ? a : r;
                    if (s == null || s[u.Ref.Key] == null) continue;
                    s.Set(u.Ref.Key, string.Join(",", s[u.Ref.Key].Split(',').Select(t => Text.Same(t.Trim(), u.Ref.Id) ? u.Item.OutId : t.Trim())));
                }
                // 2. files that got another name through a key
                foreach (var f in p.Files.Where(f => !string.IsNullOrEmpty(f.Use.Key) && (f.Include || f.Reused) && !Text.Same(f.NewName, f.Use.Name)))
                {
                    var s = f.Use.Role == IniRole.Art ? a : r;
                    if (s == null || p.Kind == Kind.TileSet && Text.Same(Text.Stem(f.NewName), Text.Stem(f.Use.Name))) continue;
                    string suffix = f.Use.Name.Substring(Math.Min(f.Use.Stem.Length, f.Use.Name.Length)), stem = f.NewName.Length > suffix.Length ? f.NewName.Substring(0, f.NewName.Length - Text.Ext(f.NewName).Length - (suffix.Length - Text.Ext(f.Use.Name).Length)) : f.NewName;
                    string v = s[f.Use.Key] ?? "";
                    // keep the theater letter of the INI name
                    if (f.Use.Stem.Length > 1 && stem.Length > 1) stem = f.Use.Stem.Substring(0, 2) + stem.Substring(2);
                    s.Set(f.Use.Key, System.Text.RegularExpressions.Regex.Replace(v, "(?<![A-Za-z0-9_])" + System.Text.RegularExpressions.Regex.Escape(f.Use.Stem) + "(?![A-Za-z0-9_])", stem, System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                }
                // 3. houses and buildings the target does not know
                Dictionary<string, string> fix;
                if (r != null && fixes.TryGetValue(p, out fix)) foreach (var x in fix) if (x.Value.Length == 0) r.Remove(x.Key); else r.Set(x.Key, x.Value);
                if (p.Scale != 1 || CrossGame) { Resizer.Offsets(r, p.Source == null ? null : Source.Section(p.Source), CanScale(p.Kind) ? p.Scale : 1, Source.Game.IsTs, TargetKind == GameKind.TiberianSun); Resizer.Offsets(a, p.Source == null ? null : Source.ArtOf(p.Source), CanScale(p.Kind) ? p.Scale : 1, Source.Game.IsTs, TargetKind == GameKind.TiberianSun); }
                // 4. shown names
                if (r != null) Names(b, p, r);

                if (p.Kind == Kind.TileSet) { AddTiles(b, p, r); AddFiles(b, p, done); continue; }

                // 5. own art name
                if (p.ArtName != null && ki.Home != IniRole.Art && r != null)
                {
                    if (Text.Same(p.OutArt, p.OutId)) { if (r["Image"] != null && !Text.IsNone(r["Image"])) r.Set("Image", p.OutArt); }
                    else if (p.Art != null || p.Files.Any(f => f.Use.Key == null)) r.Set("Image", p.OutArt);
                }
                if (a != null && p.NewArt != null && a["Image"] != null && !Text.IsNone(a["Image"]))
                {
                    var der = p.Files.FirstOrDefault(f => f.Use.Key == null && Text.Same(f.Use.Stem, a["Image"]));
                    if (der != null) a.Set("Image", Text.Stem(der.NewName).Substring(0, Math.Max(1, Text.Stem(der.NewName).Length - (Text.Stem(der.Use.Name).Length - der.Use.Stem.Length))));
                }

                string list = p.Kind == Kind.Extension ? p.Source?.ListName : KindInfo.ListOf(p.Kind, TargetKind);
                var home = ki.Home == IniRole.Art ? IniRole.Rules : ki.Home;
                if (list != null && p.Kind != Kind.Side) b.Lists.Add(new ListPut { Role = home, List = list, Name = p.OutId, Indexed = KindInfo.ListIsIndexed(p.Kind) });
                var mode = p.TargetHas && p.NewId == null ? p.Clash == Clash.Merge ? PutMode.Merge : PutMode.Replace : PutMode.New;
                if (p.Kind == Kind.Sound && r == null) r = NewSound(p);
                if (p.Kind == Kind.Sound && r != null) FixSound(p, r);
                if (r != null && (r.Count > 0 || KindInfo.IsTechno(p.Kind) || p.Kind == Kind.Sound)) b.Sections.Add(new SectionPut { Role = home, Name = p.OutId, Lines = r.ToLines(), Mode = mode, For = p.Title });
                if (a != null && a.Count > 0 && !(p.ArtSame && p.NewArt == null) && done.Add("art:" + p.OutArt))
                {
                    bool there = p.NewArt == null && (Target != null ? Target.Game.Art.View.Has(p.OutArt) : Vanilla.For(TargetKind).HasSection(IniRole.Art, null, p.OutArt));
                    b.Sections.Add(new SectionPut { Role = IniRole.Art, Name = p.OutArt, Lines = a.ToLines(), Mode = there ? p.Clash == Clash.Merge ? PutMode.Merge : PutMode.Replace : PutMode.New, For = p.Title });
                }
                AddFiles(b, p, done);
                if (Target != null && p.Source != null && !p.Edited && p.CustomFiles.Count == 0 && p.Files.All(f => f.UserInclude == null || f.State == FileState.Missing))
                    b.Marks[p.Kind + "|" + p.Id] = Sized(SourceCrc(p.Source), p) + "|" + p.OutId + "|" + p.OutArt;
            }
            if (TargetKind == GameKind.TiberianSun) PcxToShp(b);
            return b;
        }

        /// <summary>TS can't show PCX icons: make normal ones of them.</summary>
        void PcxToShp(Bundle b)
        {
            var pal = Target?.Game.GetPalette("cameo.pal");
            if (pal == null) return;
            foreach (var s in b.Sections.Where(s => s.Role == IniRole.Art || s.Role == IniRole.Rules))
                for (int i = 0; i < s.Lines.Count; i++)
                {
                    var kv = IniDocument.ParseKey(s.Lines[i]);
                    if (kv == null || !kv.Value.Value.EndsWith(".pcx", StringComparison.OrdinalIgnoreCase)) continue;
                    string to = Text.Same(kv.Value.Key, "CameoPCX") ? "Cameo" : Text.Same(kv.Value.Key, "SidebarPCX") ? "SidebarImage" : null;
                    var f = b.Files.FirstOrDefault(x => Text.Same(x.Name, kv.Value.Value));
                    var pic = f == null || to == null ? null : Pcx.Load(f.Data);
                    if (pic == null) continue;
                    f.Data = Shp.FromPic(pic, pal, 64, 48);
                    f.Name = Text.Stem(f.Name) + ".shp";
                    s.Lines.RemoveAll(l => { var k = IniDocument.ParseKey(l); return k != null && (Text.Same(k.Value.Key, to) || Text.Same(k.Value.Key, kv.Value.Key)); });
                    s.Lines.Add(to + "=" + Text.Stem(f.Name));
                    break;
                }
        }

        void Names(Bundle b, PlanItem p, IniSection r)
        {
            bool toTs = TargetKind == GameKind.TiberianSun;
            if (toTs)
            {
                if (!Source.Game.IsTs && r["UIName"] != null) { string t = Source.Strings[r["UIName"]]; if (t != null) r.Set("Name", t.Replace("\n", " ")); r.Remove("UIName"); }
                return;
            }
            foreach (var l in Source.LabelsOf(p.Rules))
            {
                string have = Target?.Strings[l], text = Source.Strings[l];
                if (have == text || Target == null && p.Origin == Origin.Vanilla) continue;
                if (have == null) { b.Strings[l] = text; continue; }
                // the label exists with another text: make an own label
                string own = "Name:" + p.OutId + (l.StartsWith("Name:", StringComparison.OrdinalIgnoreCase) ? "" : l.Substring(0, l.IndexOf(':')));
                foreach (var kv in r.Pairs.Where(x => Text.Same(x.Value, l)).ToList()) r.Set(kv.Key, own);
                b.Strings[own] = text;
            }
            if ((KindInfo.IsTechno(p.Kind) || p.Kind == Kind.SuperWeapon) && (r["UIName"] == null || p.title != null && p.Edited && p.Source != null && p.title != p.Source.Title))
            {
                string label = "Name:" + p.OutId;
                r.Set("UIName", label);
                b.Strings[label] = p.title ?? r["Name"] ?? p.Id;
            }
        }

        IniSection NewSound(PlanItem p)
        {
            var s = new IniSection(p.Id);
            if (TargetKind != GameKind.TiberianSun) { s.Set("Sounds", string.Join(" ", p.Files.Select(f => Text.Stem(f.NewName)))); s.Set("Volume", "80"); }
            else s.Set("Priority", "10");
            return s;
        }

        void FixSound(PlanItem p, IniSection r)
        {
            if (TargetKind == GameKind.TiberianSun)
            {
                // TS plays the file with the name of the entry; Sounds= is for the extensions
                if (!Source.Game.IsTs)
                {
                    var first = p.Files.FirstOrDefault(f => f.Include);
                    foreach (var k in r.Pairs.Select(x => x.Key).ToList()) if (!Text.Same(k, "Volume") && !Text.Same(k, "Priority")) r.Remove(k);
                    if (r["Volume"] != null) r.Remove("Volume");
                    if (first != null) first.NewName = p.OutId.ToLowerInvariant() + ".aud";
                    foreach (var f in p.Files.Skip(1)) f.Include = false;
                    r.Set("Priority", "10");
                }
            }
            else if (r["Sounds"] == null) r.Set("Sounds", string.Join(" ", p.Files.Select(f => Text.Stem(f.NewName))));
        }

        void AddTiles(Bundle b, PlanItem p, IniSection r)
        {
            var t = new TileSetPut { Theater = p.TargetTheater };
            // these name other sets by number, and numbers differ per game
            foreach (var k in new[] { "MarbleMadness", "NonMarbleMadness", "ToSnowTheater", "ToTemperateTheater", "LastTilesInSet" }) r.Remove(k);
            var anims = p.Source == null ? null : Source.TileAnims(p.Source == null ? null : Source.Section(p.Source));
            string name = r["SetName"] ?? p.Id;
            if (Target != null)
            {
                var used = new HashSet<string>(Target.Items.Where(i => i.Kind == Kind.TileSet && Text.Same(i.Theater, p.TargetTheater)).Select(i => i.Title), StringComparer.OrdinalIgnoreCase);
                string n = name; for (int i = 2; used.Contains(n); i++) n = name + " " + i;
                r.Set("SetName", n); name = n;
            }
            t.Set = r;
            if (anims != null)
            {
                t.Anims = new IniSection(name);
                foreach (var x in anims.Pairs) { var u = p.Uses.FirstOrDefault(q => q.Ref.Key == x.Key && q.Item != null && q.Item.Include && q.Item.NewId != null); t.Anims.Set(x.Key, u?.Item.NewId ?? x.Value); }
            }
            b.TileSets.Add(t);
        }

        List<string> ForEachClimate(PlanItem p, PlanFile f)
        {
            if (TargetKind != GameKind.TiberianSun || Source.Game.IsTs || !IsPicture(f) || IsIcon(f.Use) || f.NewName.Length < 6 || char.ToLowerInvariant(f.NewName[1]) != 'g' || !f.NewName.EndsWith(".shp")) return null;
            if (!Text.Yes(p.Art?["NewTheater"]) && !Text.Yes(p.Rules?["NewTheater"])) return null;
            var r = TargetTheaters.Select(t => f.NewName[0].ToString() + char.ToLowerInvariant(t.Letter) + f.NewName.Substring(2)).Distinct().Where(n => !p.Files.Any(o => o.Include && Text.Same(o.NewName, n)) && NameOk(n)).ToList();
            return r.Count == 0 ? null : r;
        }
        bool NameOk(string file) => Target == null || !Target.Game.Has(file);

        void AddFiles(Bundle b, PlanItem p, HashSet<string> done)
        {
            foreach (var f in p.Files.Where(f => f.Include))
            {
                string name = f.NewName;
                bool sound = f.Use.Sample != null || Text.Ext(name) == ".wav" || Text.Ext(name) == ".aud";
                byte[] data = f.Read(Source);
                if (data == null) continue;
                if (sound)
                {
                    bool wantAud = TargetKind == GameKind.TiberianSun, isWav = data.Length > 4 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F';
                    if (wantAud && isWav) { var s = Snd.Load(data); if (s != null) data = s.ToAud(); name = Text.Stem(name) + ".aud"; }
                    else if (!wantAud && !isWav) { var s = Snd.Load(data); if (s != null) data = s.ToWav(); name = Text.Stem(name) + ".wav"; }
                }
                else
                {
                    // RA2 buildings can have one picture for every climate (GGPOWR). TS only looks for its own letters (GT, GA): give it one for each.
                    var each = ForEachClimate(p, f);
                    if (each != null)
                    {
                        string keep = f.NewName;
                        foreach (var n in each)
                        {
                            f.NewName = n;
                            try { if (done.Add("file:" + n)) b.Files.Add(new BundleFile { Name = n, Data = Convert(p, f, data), Overwrites = Target != null && Target.Game.Has(n), For = p.Title }); }
                            finally { f.NewName = keep; }
                        }
                        continue;
                    }
                    data = Convert(p, f, data);
                }
                if (!done.Add("file:" + name)) continue;
                if (Target != null && f.Custom == null && f.Use.Sample == null && f.Use.File != null && (!Text.Same(name, f.Use.Name) || Recolour || p.Scale != 1)) b.Marks["file|" + f.Use.Name] = Sized(Crc(f.Use.File), p) + "|" + name + "|";
                b.Files.Add(new BundleFile { Name = name, Data = data, Sample = sound && TargetKind != GameKind.TiberianSun && p.Kind != Kind.Music, Overwrites = f.State == FileState.DifferentInGame, For = p.Title });
            }
        }

        // ---------- colours and size ----------

        bool draft; int worked;
        readonly Dictionary<string, byte[]> maps = new Dictionary<string, byte[]>();

        /// <summary>The palettes for one file: what the source draws it with, and what the target will.</summary>
        public void PalettesOf(PlanItem p, PlanFile f, out string from, out string to, out Palette a, out Palette b, bool picked = true)
        {
            from = Previews.PaletteName(Source, p.Kind, p.Id, p.Rules, p.Art, f.Use, null, out a);
            bool own = a != null && !Text.Same(from, PaletteRules.For(Source.Game, p.Kind, p.Rules, p.Art, f.Use, Previews.TheaterOf(Source.Game, p.Kind, p.Rules, p.Art, f.Use), Source.IsBuildingAnim(p.Kind, p.Id)));
            to = from; b = a;
            // own palettes come along, so nothing to change
            if (own) return;
            if (Target != null)
            {
                to = PaletteRules.For(Target.Game, p.Kind, p.Rules, p.Art, f.Use, Previews.TheaterOf(Target.Game, p.Kind, p.Rules, p.Art, f.Use, f.NewName), Source.IsBuildingAnim(p.Kind, p.Id));
                b = Recolour ? Target.Game.GetPalette(to) ?? a : a;
            }
            PalettePick x;
            if (picked && PalettePicks.TryGetValue(from + ">" + to, out x)) { a = x.From ?? a; b = x.To ?? b; }
        }

        static bool IsPicture(PlanFile f) => f.Use.Sample == null && !System.Text.RegularExpressions.Regex.IsMatch(f.Use.Name, @"\.(hva|pal|pcx|aud|wav|ini)$");

        /// <summary>Every pair of palettes that the pictures on the bridge need, with some files to look at.</summary>
        public List<KeyValuePair<string, List<KeyValuePair<PlanItem, PlanFile>>>> PalettePairs()
        {
            var r = new Dictionary<string, List<KeyValuePair<PlanItem, PlanFile>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Items.Where(p => p.Include)) foreach (var f in p.Files.Where(f => f.Include && f.Custom == null && IsPicture(f)))
            {
                string from, to; Palette a, b; PalettesOf(p, f, out from, out to, out a, out b, false);
                List<KeyValuePair<PlanItem, PlanFile>> l; if (!r.TryGetValue(from + ">" + to, out l)) r[from + ">" + to] = l = new List<KeyValuePair<PlanItem, PlanFile>>();
                l.Add(new KeyValuePair<PlanItem, PlanFile>(p, f));
            }
            return r.OrderByDescending(x => x.Value.Count).ToList();
        }

        byte[] MapOf(string key, Palette a, Palette b, bool house)
        {
            if (a == null || b == null || a.SameAs(b)) return null;
            byte[] map; key += "|" + house + "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a) + "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(b);
            if (!maps.TryGetValue(key, out map)) maps[key] = map = a.MapTo(b, house);
            return map;
        }

        byte[] Convert(PlanItem p, PlanFile f, byte[] data)
        {
            if (f.Custom != null || !IsPicture(f)) return data;
            bool scale = CanScale(p, f.Use);
            string from, to; Palette a, b;
            PalettesOf(p, f, out from, out to, out a, out b);
            bool house = from.StartsWith("unit", StringComparison.OrdinalIgnoreCase);
            var map = MapOf(from + ">" + to, a, b, house);
            if (Vxl.LooksLike(data))
            {
                int nt = CrossGame ? TargetKind == GameKind.TiberianSun ? 2 : 4 : 0;
                if (map != null || nt != 0) try { data = Vxl.Load(data)?.Convert(map, nt) ?? data; } catch { }
                return scale ? Vxl.Resize(data, p.Scale) : data;
            }
            if (Tmp.LooksLike(data)) return map == null ? data : Tmp.Load(data)?.Recolour(map) ?? data;
            var shp = Shp.Load(data);
            if (shp == null) return data;
            if (scale)
            {
                if (draft) return data;
                Progress?.Invoke("Resizing " + f.Use.Name + (++worked > 1 ? "  (" + worked + ")" : ""));
                try { return Resizer.Shp(shp, a, b, house, p.Scale, Resizer.For(p.Scale, Smaller, Bigger)).ToBytes(); }
                catch (Exception e) { throw new InvalidOperationException("I could not resize " + f.Use.Name + ", so nothing is done yet.\n\n" + e.Message, e); }
            }
            bool canvas = CrossGame && to == "cameo.pal" && shp.Height == 48 && shp.Width != (TargetKind == GameKind.TiberianSun ? 64 : 60) && Recolour;
            if (map == null && !canvas) return data;
            try { if (canvas) shp.Recanvas(TargetKind == GameKind.TiberianSun ? 64 : 60, 48); return map == null ? shp.ToBytes() : shp.Recolour(map); }
            catch { return data; }
        }

        /// <summary>One picture as it will be in the target, for a look before you go.</summary>
        public Preview Result(PlanItem p, PlanFile f, Preview now, bool quick = false)
        {
            if (now?.Shp == null && now?.Voxel == null) return null;
            string from, to; Palette a, b; PalettesOf(p, f, out from, out to, out a, out b);
            bool house = from.StartsWith("unit", StringComparison.OrdinalIgnoreCase); double k = CanScale(p, f.Use) && f.Custom == null ? p.Scale : 1;
            if (now.Voxel != null) return null;
            a = a ?? now.Palette; b = b ?? a;
            if (k != 1) return new Preview { Title = now.Title, FileName = f.NewName, Shp = Resizer.Shp(now.Shp, a, b, house, k, quick && Resizer.For(k, Smaller, Bigger).Tool != null ? Resizer.BuiltIn[0] : Resizer.For(k, Smaller, Bigger)), Palette = b, PaletteName = to };
            var map = f.Custom != null ? null : MapOf(from + ">" + to, a, b, house);
            return map == null ? null : new Preview { Title = now.Title, FileName = f.NewName, Shp = Shp.Load(now.Shp.Recolour(map)), Palette = b, PaletteName = to };
        }
    }

    /// <summary>Which palette the engine uses to draw something.</summary>
    public static class PaletteRules
    {
        public static string For(Game g, Kind kind, IniSection rules, IniSection art, FileUse f, Theater t, bool buildingAnim = false)
        {
            t = t ?? g.Theaters[0];
            if (f != null && (f.What.IndexOf("icon", StringComparison.OrdinalIgnoreCase) >= 0 || f.What == "Rank sign")) return "cameo.pal";
            string e = f == null ? "" : Text.Ext(f.Name);
            if (e == ".vxl") return t.UnitPalette;
            switch (kind)
            {
                case Kind.TileSet: case Kind.Smudge: return t.IsoPalette;
                case Kind.Terrain: return Text.Yes(rules?["SpawnsTiberium"]) ? t.UnitPalette : t.IsoPalette;
                case Kind.Overlay: return Text.Yes(rules?["Wall"]) || Text.Yes(rules?["Tiberium"]) ? t.UnitPalette : t.IsoPalette;
                // the moving parts of a building have the colours of that building
                case Kind.Animation: return buildingAnim || Text.Yes(art?["AltPalette"]) ? t.UnitPalette : "anim.pal";
                case Kind.Particle: case Kind.Projectile: return "anim.pal";
                case Kind.SuperWeapon: return "cameo.pal";
                case Kind.Building: return Text.Yes(art?["TerrainPalette"]) ? t.IsoPalette : t.UnitPalette;
                default: return t.UnitPalette;
            }
        }
    }
}
