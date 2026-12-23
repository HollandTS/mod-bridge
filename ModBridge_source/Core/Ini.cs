using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ModBridge
{
    /// <summary>The keys of one section, in order. A repeated key keeps its last value, like in the game.</summary>
    public class IniSection
    {
        /// <summary>Only numbered entries, like [InfantryTypes].</summary>
        public bool IsList { get { int n = 0, x; foreach (var p in Pairs) { if (!int.TryParse(p.Key, out x)) return false; n++; } return n > 0; } }
        public string Name;
        public readonly List<KeyValuePair<string, string>> Pairs = new List<KeyValuePair<string, string>>();
        readonly Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public IniSection(string name) { Name = name; }

        public static IniSection FromLines(string name, IEnumerable<string> lines)
        {
            var s = new IniSection(name);
            if (lines != null) foreach (var l in lines) { var kv = IniDocument.ParseKey(l); if (kv != null) s.Set(kv.Value.Key, kv.Value.Value); }
            return s;
        }

        public void Set(string key, string value)
        {
            int i;
            if (index.TryGetValue(key, out i)) Pairs[i] = new KeyValuePair<string, string>(Pairs[i].Key, value);
            else { index[key] = Pairs.Count; Pairs.Add(new KeyValuePair<string, string>(key, value)); }
        }

        public bool Remove(string key)
        {
            int i;
            if (!index.TryGetValue(key, out i)) return false;
            Pairs.RemoveAt(i);
            index.Clear();
            for (int k = 0; k < Pairs.Count; k++) index[Pairs[k].Key] = k;
            return true;
        }

        public string this[string key] { get { int i; return index.TryGetValue(key, out i) ? Pairs[i].Value : null; } }
        public bool Has(string key) => index.ContainsKey(key);
        public int Count => Pairs.Count;
        public List<string> ToLines() => Pairs.Select(p => p.Key + "=" + p.Value).ToList();
        public IniSection Clone() { var s = new IniSection(Name); foreach (var p in Pairs) s.Set(p.Key, p.Value); return s; }
    }

    /// <summary>
    /// An INI file that keeps every line and comment as it was, so files stay readable after we change them.
    /// Reads like the engine: a section that appears twice is one section, and the last value of a key counts.
    /// </summary>
    public class IniDocument
    {
        public readonly List<string> Lines = new List<string>();
        bool bom, lastBreak = true;
        string eol = "\r\n";
        class Range { public int Start, End; }  // header line, end (exclusive)
        Dictionary<string, List<Range>> index;
        List<string> order;

        public static IniDocument Parse(byte[] data)
        {
            var d = new IniDocument();
            int skip = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
            d.bom = skip > 0;
            string all = Text.Latin1.GetString(data, skip, data.Length - skip);
            if (all.Length == 0) return d;
            // keep the line ends of the file as they are
            int lf = all.Count(c => c == '\n'), crlf = 0;
            for (int i = 1; i < all.Length; i++) if (all[i] == '\n' && all[i - 1] == '\r') crlf++;
            if (lf > 0 && crlf < lf) d.eol = "\n"; // then the lines that do have a CR keep it
            d.lastBreak = all.EndsWith("\n");
            var lines = all.Split(new[] { d.eol }, StringSplitOptions.None);
            d.Lines.AddRange(d.lastBreak ? lines.Take(lines.Length - 1) : lines);
            return d;
        }

        public static IniDocument Parse(string text) => Parse(Text.Latin1.GetBytes(text ?? ""));

        public byte[] ToBytes()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < Lines.Count; i++) { sb.Append(Lines[i]); if (i < Lines.Count - 1 || lastBreak) sb.Append(eol); }
            var b = Text.Latin1.GetBytes(sb.ToString());
            return bom ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(b).ToArray() : b;
        }

        public static string HeaderName(string line)
        {
            int i = 0;
            while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            if (i >= line.Length || line[i] != '[') return null;
            int e = line.IndexOf(']', i);
            if (e < 0) return null;
            string n = line.Substring(i + 1, e - i - 1).Trim();
            return n.Length == 0 ? null : n;
        }

        /// <summary>Key and value of a "key=value" line, or null.</summary>
        public static KeyValuePair<string, string>? ParseKey(string line)
        {
            int c = line.IndexOf(';');
            int eq = line.IndexOf('=');
            if (eq <= 0 || (c >= 0 && c < eq)) return null;
            string k = line.Substring(0, eq).Trim();
            if (k.Length == 0 || k[0] == '[') return null;
            string v = c >= 0 ? line.Substring(eq + 1, c - eq - 1) : line.Substring(eq + 1);
            return new KeyValuePair<string, string>(k, v.Trim());
        }

        Dictionary<string, List<Range>> Index
        {
            get
            {
                if (index != null) return index;
                index = new Dictionary<string, List<Range>>(StringComparer.OrdinalIgnoreCase);
                order = new List<string>();
                Range cur = null;
                for (int i = 0; i < Lines.Count; i++)
                {
                    string n = HeaderName(Lines[i]);
                    if (n == null) continue;
                    if (cur != null) cur.End = i;
                    cur = new Range { Start = i, End = Lines.Count };
                    List<Range> l;
                    if (!index.TryGetValue(n, out l)) { index[n] = l = new List<Range>(); order.Add(n); }
                    l.Add(cur);
                }
                return index;
            }
        }

        public IEnumerable<string> SectionNames { get { var x = Index; return order; } }
        public bool HasSection(string name) => name != null && Index.ContainsKey(name);

        public IniSection GetSection(string name)
        {
            List<Range> rs;
            if (name == null || !Index.TryGetValue(name, out rs)) return null;
            var s = new IniSection(name);
            foreach (var r in rs)
                for (int i = r.Start + 1; i < r.End; i++) { var kv = ParseKey(Lines[i]); if (kv != null) s.Set(kv.Value.Key, kv.Value.Value); }
            return s;
        }

        /// <summary>Raw lines of a section with comments, without the header.</summary>
        public List<string> GetBody(string name)
        {
            var res = new List<string>();
            List<Range> rs;
            if (!Index.TryGetValue(name, out rs)) return res;
            foreach (var r in rs) res.AddRange(Lines.GetRange(r.Start + 1, r.End - r.Start - 1));
            return Trim(res);
        }

        public static List<string> Trim(List<string> b)
        {
            b = new List<string>(b);
            while (b.Count > 0 && b[b.Count - 1].Trim().Length == 0) b.RemoveAt(b.Count - 1);
            while (b.Count > 0 && b[0].Trim().Length == 0) b.RemoveAt(0);
            return b;
        }

        int LastContent(Range r)
        {
            // Comment blocks at the end of a section usually belong to the next one.
            int last = r.Start;
            for (int i = r.Start + 1; i < r.End; i++) if (ParseKey(Lines[i]) != null) last = i;
            return last;
        }

        /// <summary>Adds "N=name" to a list like [InfantryTypes]. Returns the key, or null if it was listed already.</summary>
        public string AddToList(string section, string name)
        {
            var s = GetSection(section);
            if (s != null && s.Pairs.Any(p => Text.Same(p.Value, name))) return null;
            int max = -1, n;
            if (s != null) foreach (var p in s.Pairs) if (int.TryParse(p.Key, out n) && n > max) max = n;
            string key = (max + 1).ToString();
            Set(section, key, name);
            return key;
        }

        public bool RemoveFromList(string section, string name)
        {
            List<Range> rs;
            if (!Index.TryGetValue(section, out rs)) return false;
            foreach (var r in rs)
                for (int i = r.Start + 1; i < r.End; i++)
                {
                    var kv = ParseKey(Lines[i]);
                    if (kv == null || !Text.Same(kv.Value.Value, name)) continue;
                    Lines.RemoveAt(i); index = null;
                    return true;
                }
            return false;
        }

        public void Set(string section, string key, string value)
        {
            List<Range> rs;
            if (!Index.TryGetValue(section, out rs)) { AppendSection(section, new[] { key + "=" + value }); return; }
            for (int k = rs.Count - 1; k >= 0; k--)
                for (int i = rs[k].End - 1; i > rs[k].Start; i--)
                {
                    var kv = ParseKey(Lines[i]);
                    if (kv == null || !Text.Same(kv.Value.Key, key)) continue;
                    int c = Lines[i].IndexOf(';');
                    Lines[i] = kv.Value.Key + "=" + value + (c >= 0 ? " " + Lines[i].Substring(c) : "");
                    return; // the section layout did not change
                }
            Lines.Insert(LastContent(rs[rs.Count - 1]) + 1, key + "=" + value);
            index = null;
        }

        public bool RemoveKey(string section, string key)
        {
            List<Range> rs;
            bool any = false;
            if (!Index.TryGetValue(section, out rs)) return false;
            for (int k = rs.Count - 1; k >= 0; k--)
                for (int i = rs[k].End - 1; i > rs[k].Start; i--)
                {
                    var kv = ParseKey(Lines[i]);
                    if (kv != null && Text.Same(kv.Value.Key, key)) { Lines.RemoveAt(i); any = true; }
                }
            if (any) index = null;
            return any;
        }

        public void AppendSection(string section, IEnumerable<string> body)
        {
            if (Lines.Count > 0) Lines.Add("");
            Lines.Add("[" + section + "]");
            Lines.AddRange(body);
            index = null;
        }

        /// <summary>Puts new lines in place of the whole section (also when it appears more than once).</summary>
        public void ReplaceSection(string section, IList<string> body)
        {
            List<Range> rs;
            if (!Index.TryGetValue(section, out rs)) { AppendSection(section, body); return; }
            for (int k = rs.Count - 1; k >= 0; k--)
            {
                int last = LastContent(rs[k]);
                if (k > 0) Lines.RemoveRange(rs[k].Start, last - rs[k].Start + 1);
                else
                {
                    Lines.RemoveRange(rs[0].Start + 1, last - rs[0].Start);
                    Lines.InsertRange(rs[0].Start + 1, body);
                }
            }
            index = null;
        }

        /// <param name="lastOnly">Only the last block with this name (an older empty one may have been there before).</param>
        public bool RemoveSection(string section, bool lastOnly = false)
        {
            List<Range> rs;
            if (!Index.TryGetValue(section, out rs)) return false;
            for (int k = rs.Count - 1; k >= (lastOnly ? rs.Count - 1 : 0); k--)
            {
                int last = LastContent(rs[k]);
                Lines.RemoveRange(rs[k].Start, last - rs[k].Start + 1);
                // don't leave a double gap behind
                if (rs[k].Start == Lines.Count && rs[k].Start > 0 && Lines[rs[k].Start - 1].Length == 0) Lines.RemoveAt(rs[k].Start - 1);
                else if (rs[k].Start < Lines.Count && rs[k].Start > 0 && Lines[rs[k].Start].Trim().Length == 0 && Lines[rs[k].Start - 1].Trim().Length == 0) Lines.RemoveAt(rs[k].Start);
            }
            index = null;
            return true;
        }

        /// <summary>Call after changing Lines directly.</summary>
        public void Touch() { index = null; }
        public void AppendLine(string l) { Lines.Add(l); index = null; }
        public bool RemoveLine(string l) { bool r = Lines.Remove(l); index = null; return r; }
    }

    /// <summary>Several INI files read as one, later files over earlier ones (rules.ini + firestrm.ini, #include files).</summary>
    public class IniView
    {
        readonly Dictionary<string, IniSection> secs = new Dictionary<string, IniSection>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> order = new List<string>();

        /// <summary>listsGrow: the game reads this file after the others, so 1=HUEY in it comes next to 1=E1, not in its place.</summary>
        public void Add(IniDocument d, bool listsGrow = false)
        {
            if (d == null) return;
            foreach (var n in d.SectionNames) { var s = d.GetSection(n); if (listsGrow && Has(n) && s.IsList) Append(s); else Add(s); }
        }

        /// <summary>Puts the entries of a list behind the ones that are there.</summary>
        public void Append(IniSection s)
        {
            var have = secs[s.Name]; var known = new HashSet<string>(have.Pairs.Select(p => p.Value), StringComparer.OrdinalIgnoreCase); int no = 0;
            foreach (var p in s.Pairs) { if (!known.Add(p.Value)) continue; string k = p.Key; while (have.Has(k)) k = "more" + no++; have.Set(k, p.Value); }
        }

        public void Add(IniSection s)
        {
            IniSection have;
            if (!secs.TryGetValue(s.Name, out have)) { secs[s.Name] = s; order.Add(s.Name); }
            else foreach (var p in s.Pairs) have.Set(p.Key, p.Value);
        }

        /// <summary>Takes the place of a section with the same name.</summary>
        public void Put(IniSection s) { if (!secs.ContainsKey(s.Name)) order.Add(s.Name); secs[s.Name] = s; }

        /// <summary>Phobos $Inherits= : fill a section from its parents.</summary>
        public void ResolveInherits()
        {
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var kids = order.Where(n => secs[n].Has("$Inherits")).ToList();
            foreach (var n in kids) Resolve(n, done, 0);
            foreach (var n in kids) secs[n].Remove("$Inherits");
        }

        void Resolve(string n, HashSet<string> done, int depth)
        {
            if (depth > 20 || !done.Add(n) || !secs.ContainsKey(n)) return;
            var s = secs[n];
            foreach (var parent in Text.SplitList(s["$Inherits"]))
            {
                Resolve(parent, done, depth + 1);
                var p = this[parent];
                if (p != null) foreach (var kv in p.Pairs) if (!s.Has(kv.Key) && !kv.Key.StartsWith("$")) s.Set(kv.Key, kv.Value);
            }
        }

        public IniSection this[string name] => name == null ? null : secs.Get(name);
        public bool Has(string name) => name != null && secs.ContainsKey(name);
        public IEnumerable<string> Names => order;
        public string Get(string section, string key) => this[section]?[key];
        public int Count => order.Count;
        public List<string> ListNames(string section)
        {
            var res = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var s = this[section];
            if (s != null) foreach (var p in s.Pairs) if (!Text.IsNone(p.Value) && seen.Add(p.Value)) res.Add(p.Value);
            return res;
        }
    }
}
