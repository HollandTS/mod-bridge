using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace TSModInstaller
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => ShowError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowError(e.ExceptionObject as Exception);
            Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
        }

        public static void ShowError(Exception ex)
        {
            MessageBox.Show("Something went wrong:\n\n" + (ex?.Message ?? "unknown error") + "\n\n" + ex?.StackTrace, "TS Mod Installer",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Remembers the game folder between runs (in %AppData%\TSModInstaller\settings.txt).</summary>
    static class Settings
    {
        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TSModInstaller");
        static readonly string FilePath = Path.Combine(Dir, "settings.txt");
        static Dictionary<string, string> values;

        static Dictionary<string, string> Values
        {
            get
            {
                if (values != null) return values;
                values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (File.Exists(FilePath))
                        foreach (var l in File.ReadAllLines(FilePath))
                        {
                            int i = l.IndexOf('=');
                            if (i > 0) values[l.Substring(0, i)] = l.Substring(i + 1);
                        }
                }
                catch { }
                return values;
            }
        }

        public static string Get(string key) => Values.Get(key);

        public static void Set(string key, string value)
        {
            Values[key] = value ?? "";
            try
            {
                Directory.CreateDirectory(Dir);
                var lines = new List<string>();
                foreach (var kv in Values) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(FilePath, lines);
            }
            catch { }
        }
    }
}
