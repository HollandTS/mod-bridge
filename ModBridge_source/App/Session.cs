using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModBridge.App
{
    /// <summary>The two sides of the bridge and what goes over it.</summary>
    class Session
    {
        public Catalog Source, Target;
        public ModPackage Package;      // when the source is a small mod
        public string SourcePath, TargetPath;
        public Plan Cart;
        public event Action SourceChanged, TargetChanged, CartChanged;

        /// <summary>Opens anything: a game folder, a mod folder, a zip, a mix or a single file.</summary>
        public static Catalog OpenSource(string path, Game target, out ModPackage pack)
        {
            pack = null;
            GameKind ok;
            if (path.StartsWith(OriginalPrefix) && Enum.TryParse(path.Substring(OriginalPrefix.Length), out ok))
            {
                var o = OriginalGame(ok); if (o == null) throw new FileNotFoundException("I can't find the original " + Game.NameOf(ok) + ". Tell me where it is in Settings.");
                return new Catalog(o);
            }
            if (Directory.Exists(path))
            {
                string found, why;
                if (!File.Exists(Path.Combine(path, "modbridge.ini")) && Game.FindGameFolder(path, out found, out why)) return new Catalog(OpenGame(found));
            }
            else if (!File.Exists(path)) throw new FileNotFoundException("I can't find " + path);
            if (Text.Ext(path) == ".rar" || Text.Ext(path) == ".7z") throw new InvalidDataException("I can't open " + Text.Ext(path) + " files. Unpack it first and open the folder.");
            pack = ModPackage.Open(path);
            var c = new Catalog(pack.ToGame(target, Options.ShowVanilla ? OriginalGame : (Func<GameKind, Game>)null));
            if (c.Items.Count == 0 && pack.Files.Count == 0) throw new InvalidDataException("I found nothing here that a TS, RA2 or YR game can use.");
            return c;
        }

        public const string OriginalPrefix = "original:";
        static readonly Dictionary<string, Game> originals = new Dictionary<string, Game>();

        static readonly Dictionary<string, string> found = new Dictionary<string, string>();

        /// <summary>Where an original game is: picked in Settings, or found next to the games that were opened and in the usual places.</summary>
        public static string OriginalFolder(GameKind k)
        {
            string f; if (Options.Originals.TryGetValue(k, out f) && Original.IsIn(f, k)) return f;
            var open = new[] { Options.LastTarget, Options.LastSource }.Concat(Options.Recent).Where(r => !string.IsNullOrEmpty(r) && Path.IsPathRooted(r) && Directory.Exists(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string key = k + "|" + string.Join("|", open);
            lock (found) if (found.TryGetValue(key, out f)) return f;
            var l = Registered(); var around = new List<string>();
            foreach (var r in open) { l.Add(r); try { var up = Path.GetDirectoryName(r.TrimEnd('\\')); if (up != null && Path.GetDirectoryName(up) != null) around.Add(up); } catch { } }
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed)) foreach (var n in new[] { "Games", "Westwood", "Origin", "Origin Games", "EA Games", "GOG Games", @"Program Files (x86)\EA Games", @"Program Files (x86)\Origin Games", @"Program Files\EA Games", @"Program Files (x86)\Steam\steamapps\common", @"SteamLibrary\steamapps\common" }) around.Add(Path.Combine(d.Name, n));
            foreach (var u in around.Distinct(StringComparer.OrdinalIgnoreCase)) try { if (Directory.Exists(u)) l.AddRange(Directory.GetDirectories(u).Take(120)); } catch { }
            f = Original.FindFolder(k, l);
            lock (found) found[key] = f;
            return f;
        }

        /// <summary>Folders that the games themselves noted in Windows when they were installed.</summary>
        static List<string> Registered()
        {
            var l = new List<string>();
            foreach (var hive in new[] { Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryHive.CurrentUser }) foreach (var n in new[] { "Red Alert 2", "Yuri's Revenge", "Tiberian Sun" })
                try
                {
                    using (var b = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, Microsoft.Win32.RegistryView.Registry32)) using (var key = b.OpenSubKey(@"SOFTWARE\Westwood\" + n))
                    {
                        string p = key?.GetValue("InstallPath") as string; if (string.IsNullOrEmpty(p)) continue;
                        if (File.Exists(p)) p = Path.GetDirectoryName(p); if (Directory.Exists(p)) l.Add(p);
                    }
                }
                catch { }
            return l;
        }

        public static Game OriginalGame(GameKind k)
        {
            string f = OriginalFolder(k); if (f == null) return null;
            lock (originals) { Game g; string key = k + "|" + f; if (!originals.TryGetValue(key, out g)) originals[key] = g = Original.Open(f, k); return g; }
        }

        public static Game OpenGame(string folder)
        {
            string ch; string r = null, a = null;
            if (Options.IniChoice.TryGetValue(folder, out ch)) { var p = ch.Split('|'); if (p[0].Length > 0 && File.Exists(p[0])) r = p[0]; if (p.Length > 1 && p[1].Length > 0 && File.Exists(p[1])) a = p[1]; }
            return Game.Open(folder, r, a);
        }

        public static Catalog OpenTarget(string path)
        {
            string found, why;
            if (!Game.FindGameFolder(path, out found, out why)) throw new InvalidDataException(why ?? "This is not a Tiberian Sun, Red Alert 2 or Yuri's Revenge folder.");
            return new Catalog(OpenGame(found));
        }

        public void SetSource(Catalog c, ModPackage p, string path)
        {
            Source = c; Package = p; SourcePath = path;
            if (path != null && !path.StartsWith(OriginalPrefix)) { Options.LastSource = path; Options.Remember(path); Options.Save(); }
            NewCart();
            // a small mod is taken whole, as its maker meant it
            if (p != null && c != null)
            {
                var main = new List<Item>();
                foreach (var m in p.Main) { var x = m.Split('|'); Kind k; if (x.Length > 1 && Enum.TryParse(x[0], out k)) { var i = c.Find(k, x[1]) ?? c.Items.FirstOrDefault(q => q.Kind == k && Text.Same(q.Title, x.Last())); if (i != null) main.Add(i); } }
                if (main.Count == 0)
                {
                    var uniq = c.Items.Where(i => i.Origin == Origin.Unique && i.Kind != Kind.Other).ToList();
                    main = uniq.Where(i => c.UsedBy(i).All(u => !uniq.Contains(u.Key) || u.Value.Soft)).ToList();
                    if (main.Count == 0) main = uniq;
                }
                foreach (var i in main) Cart.AddMain(i);
                if (p.Title.Length > 0) Cart.Title = p.Title;
                if (p.Author.Length > 0) Cart.Author = p.Author;
                Cart.Description = p.Notes ?? "";
                Cart.Recompute();
            }
            SourceChanged?.Invoke(); CartChanged?.Invoke();
        }

        public void SetTarget(Catalog c, string path)
        {
            Target = c; TargetPath = path;
            Options.LastTarget = path ?? ""; if (path != null) Options.Remember(path); Options.Save();
            Rebase();
            TargetChanged?.Invoke(); CartChanged?.Invoke();
        }

        /// <summary>After an install the target is another one; keep what was picked.</summary>
        public void Rebase()
        {
            if (Source == null) return;
            var old = Cart; NewCart();
            if (old == null) return;
            Cart.Title = old.Title; Cart.Author = old.Author; Cart.Description = old.Description;
            Cart.Scale = old.Scale; foreach (var x in old.PalettePicks) Cart.PalettePicks[x.Key] = x.Value;
            Cart.TakeOver(old);
            Cart.Recompute();
        }

        void NewCart()
        {
            if (Source == null) { Cart = null; return; }
            Cart = new Plan(Source, Target) { Author = Options.Author, Recolour = Options.Recolour, FixNames = Options.FixNames, Smaller = Options.Smaller, Bigger = Options.Bigger };
        }

        public Plan Scratch()
        {
            var p = new Plan(Source, Target) { Recolour = Cart.Recolour, FixNames = Cart.FixNames, Scale = Cart.Scale, Smaller = Cart.Smaller, Bigger = Cart.Bigger };
            foreach (var x in Cart.PalettePicks) p.PalettePicks[x.Key] = x.Value;
            return p;
        }

        public void Changed() { Cart.Recompute(); Raise(); }

        bool waiting;
        /// <summary>Tells the screens. While a mouse button is down it waits, so the click that ended typing still lands on what the user clicked.</summary>
        void Raise()
        {
            if (System.Windows.Input.Mouse.LeftButton != System.Windows.Input.MouseButtonState.Pressed) { CartChanged?.Invoke(); return; }
            if (waiting) return;
            waiting = true;
            var t = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(30) };
            t.Tick += (s, e) => { if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed) return; t.Stop(); waiting = false; CartChanged?.Invoke(); };
            t.Start();
        }

        public void Add(IEnumerable<Item> items) { foreach (var i in items) if (!Cart.Has(i)) Cart.AddMain(i); Changed(); }
        public void Remove(IEnumerable<Item> items) { foreach (var i in items.ToList()) if (Cart.Has(i)) { Cart.RemoveMain(i); var p = Cart.Get(i.Kind, i.Id, i.Theater); if (p != null) p.UserInclude = null; } Changed(); }
        public void Clear() { Cart.Clear(); CartChanged?.Invoke(); }
    }
}
