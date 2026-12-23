using System;
using System.Collections.Generic;
using System.Text;

namespace ModBridge
{
    public static class Text
    {
        // INI files of the C&C games are plain 8-bit text. Latin-1 keeps every byte as it is.
        public static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        public static TV Get<TK, TV>(this Dictionary<TK, TV> d, TK key)
        {
            TV v;
            return key != null && d.TryGetValue(key, out v) ? v : default(TV);
        }

        public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public static string StripComment(string line)
        {
            int i = line.IndexOf(';');
            return i >= 0 ? line.Substring(0, i) : line;
        }

        public static string FileName(string path)
        {
            int i = path.LastIndexOfAny(new[] { '/', '\\' });
            return i >= 0 ? path.Substring(i + 1) : path;
        }

        public static string Stem(string path)
        {
            string n = FileName(path);
            int i = n.LastIndexOf('.');
            return i > 0 ? n.Substring(0, i) : n;
        }

        public static string Ext(string path)
        {
            string n = FileName(path);
            int i = n.LastIndexOf('.');
            return i > 0 ? n.Substring(i).ToLowerInvariant() : "";
        }

        public static IEnumerable<string> SplitList(string value)
        {
            if (string.IsNullOrEmpty(value)) yield break;
            foreach (var p in value.Split(','))
            {
                var t = p.Trim();
                if (t.Length > 0) yield return t;
            }
        }

        public static bool Yes(string v) => !string.IsNullOrEmpty(v) && "yt1".IndexOf(char.ToLowerInvariant(v.Trim()[0])) >= 0;

        public static bool IsNone(string v) => string.IsNullOrWhiteSpace(v) || Same(v, "none") || Same(v, "<none>");

        /// <summary>Cuts a fixed-size, zero-ended name out of a file header.</summary>
        public static string Fixed(byte[] b, int pos, int len)
        {
            int n = 0;
            while (n < len && b[pos + n] != 0) n++;
            return Latin1.GetString(b, pos, n);
        }

        public static string SafeFileName(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "") sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' ? c : '_');
            string r = sb.ToString().Trim('.', '_');
            return r.Length == 0 ? "mod" : r;
        }
    }
}
