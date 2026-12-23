using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModBridge.App
{
    /// <summary>What the user chose, kept in %APPDATA%\ModBridge\settings.ini.</summary>
    static class Options
    {
        public static string Folder = Environment.GetEnvironmentVariable("MODBRIDGE_SETTINGS") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ModBridge");
        public static bool Frozen; // test pictures: don't save
        static string FileName => Path.Combine(Folder, "settings.ini");

        public static string LastTarget = "", LastSource = "", Author = "", ExtractFolder = "";
        public static List<string> Recent = new List<string>();
        public static bool OpenTargetAtStart = true, AskBeforeInstall = true, ShowKeyNames = false, Recolour = true, FixNames = true, Thumbnails = true, ShowVanilla = false;
        public static string Smaller = Resizer.DefaultDown, Bigger = Resizer.DefaultUp;
        public static readonly Dictionary<GameKind, string> Originals = new Dictionary<GameKind, string>(); // where the original games are
        public static int PlaySpeed = 12, FlhNorth = 1, FlhWest = 3;
        public static MixMode Mix = MixMode.Own;
        public static readonly Dictionary<string, string> IniChoice = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // folder -> "rules|art"

        public static void Load()
        {
            try
            {
                if (!File.Exists(FileName)) return;
                var d = IniDocument.Parse(File.ReadAllBytes(FileName));
                var s = d.GetSection("Settings"); if (s == null) return;
                Func<string, string, string> str = (k, v) => s.Has(k) ? Uri.UnescapeDataString(s[k]) : v;
                Func<string, bool, bool> yes = (k, v) => s.Has(k) ? Text.Yes(s[k]) : v;
                Func<string, int, int> num = (k, v) => { int n; return int.TryParse(s[k] ?? "", out n) ? n : v; };
                LastTarget = str("LastTarget", ""); LastSource = str("LastSource", ""); Author = str("Author", ""); ExtractFolder = str("ExtractFolder", "");
                OpenTargetAtStart = yes("OpenTargetAtStart", true); AskBeforeInstall = yes("AskBeforeInstall", true); ShowKeyNames = yes("ShowKeyNames", false);
                Recolour = yes("Recolour", true); FixNames = yes("FixNames", true); Thumbnails = yes("Thumbnails", true);
                PlaySpeed = Math.Max(1, num("PlaySpeed", 12)); FlhNorth = num("FlhNorth", 1); FlhWest = num("FlhWest", 3);
                ShowVanilla = yes("ShowVanilla", false); Smaller = str("Smaller", Smaller); Bigger = str("Bigger", Bigger);
                foreach (GameKind k in Enum.GetValues(typeof(GameKind))) { var o = str("Original" + k, ""); if (o.Length > 0) Originals[k] = o; }
                MixMode m; if (Enum.TryParse(s["Mix"] ?? "", out m)) Mix = m;
                var r = d.GetSection("Recent"); if (r != null) Recent = r.Pairs.Select(p => Uri.UnescapeDataString(p.Value)).ToList();
                var c0 = d.GetSection("IniChoice"); if (c0 != null) foreach (var p in c0.Pairs) IniChoice[Uri.UnescapeDataString(p.Key)] = Uri.UnescapeDataString(p.Value);
            }
            catch { }
        }

        public static void Save()
        {
            if (Frozen) return;
            try
            {
                var d = new IniDocument();
                Func<string, string> e = Uri.EscapeDataString;
                d.AppendSection("Settings", new[]
                {
                    "LastTarget=" + e(LastTarget), "LastSource=" + e(LastSource), "Author=" + e(Author), "ExtractFolder=" + e(ExtractFolder),
                    "OpenTargetAtStart=" + (OpenTargetAtStart ? "yes" : "no"), "AskBeforeInstall=" + (AskBeforeInstall ? "yes" : "no"), "ShowKeyNames=" + (ShowKeyNames ? "yes" : "no"),
                    "Recolour=" + (Recolour ? "yes" : "no"), "FixNames=" + (FixNames ? "yes" : "no"), "Thumbnails=" + (Thumbnails ? "yes" : "no"),
                    "PlaySpeed=" + PlaySpeed, "FlhNorth=" + FlhNorth, "FlhWest=" + FlhWest, "Mix=" + Mix,
                    "ShowVanilla=" + (ShowVanilla ? "yes" : "no"), "Smaller=" + e(Smaller), "Bigger=" + e(Bigger)
                }.Concat(Originals.Select(o => "Original" + o.Key + "=" + e(o.Value))));
                d.AppendSection("Recent", Recent.Select((r, i) => i + "=" + e(r)));
                d.AppendSection("IniChoice", IniChoice.Select(c => e(c.Key) + "=" + e(c.Value)));
                Directory.CreateDirectory(Folder);
                File.WriteAllBytes(FileName, d.ToBytes());
            }
            catch { }
        }

        public static void Remember(string path)
        {
            Recent.RemoveAll(r => Text.Same(r, path));
            Recent.Insert(0, path);
            if (Recent.Count > 14) Recent.RemoveRange(14, Recent.Count - 14);
        }
    }
}
