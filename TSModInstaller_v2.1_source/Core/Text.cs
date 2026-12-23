using System;
using System.Collections.Generic;
using System.Text;

namespace TSModInstaller
{
    public static class Text
    {
        // INI files of the C&C games are plain 8-bit text. Latin-1 keeps every byte as it is.
        public static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        public static string Decode(byte[] data)
        {
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
                return Encoding.UTF8.GetString(data, 3, data.Length - 3);
            return Latin1.GetString(data);
        }

        public static TV Get<TK, TV>(this Dictionary<TK, TV> d, TK key)
        {
            TV v;
            return d.TryGetValue(key, out v) ? v : default(TV);
        }

        public static string StripComment(string line)
        {
            int i = line.IndexOf(';');
            return i >= 0 ? line.Substring(0, i) : line;
        }

        public static string FileName(string path)
        {
            path = path.Replace('\\', '/');
            int i = path.LastIndexOf('/');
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
    }
}
