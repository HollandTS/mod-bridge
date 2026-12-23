using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TSModInstaller
{
    /// <summary>
    /// An INI file that keeps every line, comment and empty line as it was,
    /// so the game's Rules and Art files stay readable after we change them.
    /// </summary>
    public class IniDocument
    {
        static readonly Regex HeaderRx = new Regex(@"^\s*\[([^\]]+)\]");

        public readonly List<string> Lines = new List<string>();
        Dictionary<string, int[]> index; // name -> {headerLine, endLineExclusive}
        List<string> order;

        public static IniDocument Parse(string text)
        {
            var d = new IniDocument();
            using (var r = new System.IO.StringReader(text ?? ""))
            {
                string line;
                while ((line = r.ReadLine()) != null) d.Lines.Add(line);
            }
            return d;
        }

        public string ToText()
        {
            var sb = new StringBuilder();
            foreach (var l in Lines) { sb.Append(l); sb.Append("\r\n"); }
            return sb.ToString();
        }

        public static string HeaderName(string line)
        {
            var m = HeaderRx.Match(line);
            if (!m.Success) return null;
            return m.Groups[1].Value.Trim();
        }

        /// <summary>Returns key and value of a "key=value" line, or null.</summary>
        public static KeyValuePair<string, string>? ParseKey(string line)
        {
            string s = Text.StripComment(line);
            int eq = s.IndexOf('=');
            if (eq <= 0) return null;
            string k = s.Substring(0, eq).Trim();
            if (k.Length == 0 || k.StartsWith("[")) return null;
            return new KeyValuePair<string, string>(k, s.Substring(eq + 1).Trim());
        }

        void Reindex()
        {
            index = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            order = new List<string>();
            int[] cur = null;
            for (int i = 0; i < Lines.Count; i++)
            {
                string n = HeaderName(Lines[i]);
                if (n == null) continue;
                if (cur != null) cur[1] = i;
                cur = new[] { i, Lines.Count };
                // The games use the first copy of a section, so we do too.
                if (!index.ContainsKey(n)) { index[n] = cur; order.Add(n); }
            }
        }

        void Dirty() { index = null; }
        Dictionary<string, int[]> Index { get { if (index == null) Reindex(); return index; } }

        public IEnumerable<string> SectionNames { get { var x = Index; return order; } }

        public bool HasSection(string name) => name != null && Index.ContainsKey(name);

        /// <summary>Keys of a section in order. First copy of a key wins, like in the game.</summary>
        public List<KeyValuePair<string, string>> GetPairs(string section)
        {
            var res = new List<KeyValuePair<string, string>>();
            int[] r;
            if (!Index.TryGetValue(section, out r)) return res;
            for (int i = r[0] + 1; i < r[1]; i++)
            {
                var kv = ParseKey(Lines[i]);
                if (kv != null) res.Add(kv.Value);
            }
            return res;
        }

        public Dictionary<string, string> GetDict(string section)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in GetPairs(section)) if (!d.ContainsKey(kv.Key)) d[kv.Key] = kv.Value;
            return d;
        }

        public string Get(string section, string key)
        {
            foreach (var kv in GetPairs(section))
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return null;
        }

        /// <summary>Raw lines of a section, without the header line.</summary>
        public List<string> GetBody(string section)
        {
            int[] r;
            if (!Index.TryGetValue(section, out r)) return new List<string>();
            return Lines.GetRange(r[0] + 1, r[1] - r[0] - 1);
        }

        /// <summary>The names listed in a list section such as [InfantryTypes].</summary>
        public List<string> GetListNames(string section)
        {
            return GetPairs(section).Select(p => p.Value).Where(v => v.Length > 0).ToList();
        }

        public bool ListContains(string section, string name)
        {
            return GetListNames(section).Any(v => string.Equals(v, name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The next free number in a list section (largest number + 1).</summary>
        public int NextListNumber(string section)
        {
            int max = -1;
            foreach (var p in GetPairs(section))
            {
                int n;
                if (int.TryParse(p.Key, out n) && n > max) max = n;
            }
            return max + 1;
        }

        int LastContentLine(int[] r)
        {
            int last = r[0];
            for (int i = r[0] + 1; i < r[1]; i++)
                if (Lines[i].Trim().Length > 0) last = i;
            return last;
        }

        /// <summary>Adds "N=name" to a list. Makes the list if the file has none. Returns the key used, or null if it was already listed.</summary>
        public string AddToList(string section, string name)
        {
            if (ListContains(section, name)) return null;
            int[] r;
            if (!Index.TryGetValue(section, out r))
            {
                if (Lines.Count > 0 && Lines[Lines.Count - 1].Trim().Length > 0) Lines.Add("");
                Lines.Add("[" + section + "]");
                Lines.Add("0=" + name);
                Dirty();
                return "0";
            }
            string key = NextListNumber(section).ToString();
            int at = LastContentLine(r) + 1;
            Lines.Insert(at, key + "=" + name);
            Dirty();
            return key;
        }

        public bool RemoveFromList(string section, string name)
        {
            int[] r;
            if (!Index.TryGetValue(section, out r)) return false;
            for (int i = r[0] + 1; i < r[1]; i++)
            {
                var kv = ParseKey(Lines[i]);
                if (kv != null && string.Equals(kv.Value.Value, name, StringComparison.OrdinalIgnoreCase))
                {
                    Lines.RemoveAt(i);
                    Dirty();
                    return true;
                }
            }
            return false;
        }

        /// <summary>Puts new lines for a section in place of the old ones (header stays).</summary>
        public void ReplaceSection(string section, IList<string> body)
        {
            int[] r;
            if (!Index.TryGetValue(section, out r)) { AppendSection(section, body); return; }
            int last = LastContentLine(r); // keep empty lines that separate sections
            Lines.RemoveRange(r[0] + 1, last - r[0]);
            Lines.InsertRange(r[0] + 1, body.Where(l => l.Trim().Length > 0 || true).ToList());
            Dirty();
        }

        /// <summary>Sets each key. Existing keys get the new value, missing keys are added at the end of the section.</summary>
        public void MergeKeys(string section, IList<KeyValuePair<string, string>> pairs)
        {
            if (!HasSection(section)) { AppendSection(section, pairs.Select(p => p.Key + "=" + p.Value).ToList()); return; }
            foreach (var p in pairs) Set(section, p.Key, p.Value);
        }

        public void Set(string section, string key, string value)
        {
            int[] r;
            if (!Index.TryGetValue(section, out r)) { AppendSection(section, new[] { key + "=" + value }); return; }
            for (int i = r[0] + 1; i < r[1]; i++)
            {
                var kv = ParseKey(Lines[i]);
                if (kv != null && string.Equals(kv.Value.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    Lines[i] = kv.Value.Key + "=" + value;
                    Dirty();
                    return;
                }
            }
            Lines.Insert(LastContentLine(r) + 1, key + "=" + value);
            Dirty();
        }

        public void AppendSection(string section, IEnumerable<string> body)
        {
            if (Lines.Count > 0 && Lines[Lines.Count - 1].Trim().Length > 0) Lines.Add("");
            Lines.Add("[" + section + "]");
            foreach (var l in body) Lines.Add(l);
            Dirty();
        }

        public void AppendLines(IEnumerable<string> lines)
        {
            foreach (var l in lines) Lines.Add(l);
            Dirty();
        }

        public void RemoveSection(string section)
        {
            int[] r;
            if (!Index.TryGetValue(section, out r)) return;
            int end = r[1];
            Lines.RemoveRange(r[0], end - r[0]);
            Dirty();
        }
    }
}
