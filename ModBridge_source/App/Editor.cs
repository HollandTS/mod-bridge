using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace ModBridge.App
{
    /// <summary>The "Change it" tab: every setting of an entry in plain words, with pickers for everything that has a name.</summary>
    class Editor
    {
        readonly Session s; readonly Plan plan; readonly PlanItem p;
        readonly Action<Action<Plan, PlanItem>> edit; readonly Action<PlanItem, Action<Plan, PlanItem>> editOther; readonly Action<Item> open;
        static readonly HashSet<string> unfolded = new HashSet<string>();

        static readonly string[] Basics = "Name UIName Cost Strength Armor Speed Sight TechLevel BuildLimit Owner Prerequisite Damage ROF Range Burst Verses CellSpread PercentAtMax Power Adjacent Foundation SetName FileName TilesInSet Volume Priority Control Sounds Rate LoopCount Passengers Ammo Points".Split(' ');
        static readonly Dictionary<string, string> Words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "UIName", "Name label" }, { "TechLevel", "Tech level" }, { "BuildLimit", "Most you can have" }, { "Owner", "Who can build it" }, { "Prerequisite", "Needs building" }, { "ROF", "Time between shots" }, { "Burst", "Shots per burst" },
            { "Verses", "Damage against each armour" }, { "CellSpread", "Blast size in cells" }, { "PercentAtMax", "Damage at the blast edge" }, { "Adjacent", "Build distance" }, { "SetName", "Name in the map editor" }, { "FileName", "File name start" }, { "TilesInSet", "Number of tiles" },
            { "Primary", "Main weapon" }, { "Secondary", "Second weapon" }, { "Elite", "Elite weapon" }, { "VoiceSelect", "Voice: selected" }, { "VoiceMove", "Voice: move" }, { "VoiceAttack", "Voice: attack" }, { "VoiceFeedback", "Voice: under fire" }, { "VoiceDie", "Voice: dies" }, { "DieSound", "Sound: dies" },
            { "Report", "Firing sound" }, { "Anim", "Muzzle flash" }, { "AnimList", "Explosions" }, { "Explosion", "Explodes with" }, { "DebrisTypes", "Debris" }, { "Image", "Uses the pictures of" }, { "Cameo", "Sidebar icon" }, { "AltCameo", "Veteran icon" }, { "MaxDebris", "Most debris" }, { "Sight", "How far it sees" }, { "Strength", "Health" }
        };

        public Editor(Session s, Plan plan, PlanItem p, Action<Action<Plan, PlanItem>> edit, Action<PlanItem, Action<Plan, PlanItem>> editOther, Action<Item> open) { this.s = s; this.plan = plan; this.p = p; this.edit = edit; this.editOther = editOther; this.open = open; }

        public UIElement Build()
        {
            var c = new StackPanel();
            bool techno = KindInfo.IsTechno(p.Kind);
            if (techno || p.Kind == Kind.SuperWeapon) c.Children.Add(Icon());
            if (p.Kind != Kind.TileSet) c.Children.Add(Line("ID in the INI", "The name of its section. Pick another one to keep both.", Ui.Box(p.OutId, v =>
            {
                v = v.Trim(); var bad = v.Length == 0 || Text.Same(v, p.Id) ? null : plan.CheckNewName(p, v);
                if (bad != null) throw new InvalidOperationException(bad);
                edit((pl, q) => { q.UserNewId = v.Length == 0 || Text.Same(v, q.Id) ? null : v; });
            })));
            if (p.Kind == Kind.TileSet) c.Children.Add(Line("Goes to theater", "The theater INI it is added to", Ui.Combo(plan.TargetTheaters.Select(t => t.Title), Math.Max(0, plan.TargetTheaters.FindIndex(t => Text.Same(t.Id, p.TargetTheater))), i => edit((pl, q) => q.TargetTheater = pl.TargetTheaters[i].Id))));

            var groups = new Dictionary<string, StackPanel>();
            var order = new[] { "Basics", "Weapons and damage", "Voices and sounds", "Looks and effects", "Other settings" };
            foreach (var g in order) groups[g] = new StackPanel();
            var home = KindInfo.Of(p.Kind).Home;
            var slots = new List<Tuple<IniRole, string, string>>();
            if (home != IniRole.Art && p.Rules != null) foreach (var x in p.Rules.Pairs) slots.Add(Tuple.Create(IniRole.Rules, x.Key, x.Value));
            if (p.Art != null) foreach (var x in p.Art.Pairs) slots.Add(Tuple.Create(IniRole.Art, x.Key, x.Value));
            // empty places people often want to fill
            foreach (var k in techno ? "Primary Secondary Elite VoiceSelect VoiceMove VoiceAttack DieSound Explosion DebrisTypes".Split(' ') : p.Kind == Kind.Weapon ? "Projectile Warhead Report Anim".Split(' ') : p.Kind == Kind.Warhead ? new[] { "AnimList" } : new string[0])
                if (p.Rules == null || !p.Rules.Has(k)) slots.Add(Tuple.Create(IniRole.Rules, k, ""));
            foreach (var x in slots.OrderBy(x => { int i = Array.FindIndex(Basics, b => Text.Same(b, x.Item2)); return i < 0 ? 999 : i; }))
            {
                if ((techno || p.Kind == Kind.SuperWeapon) && (Text.Same(x.Item2, "Cameo") || Text.Same(x.Item2, "SidebarImage"))) continue;
                groups[Group(x.Item1, x.Item2)].Children.Add(Setting(x.Item1, x.Item2, x.Item3));
            }
            foreach (var g in order)
            {
                int n = groups[g].Children.Count;
                if (n == 0) continue;
                bool fold = n > 8 && g == "Other settings" && !unfolded.Contains(g);
                c.Children.Add(Ui.Txt(g, 14.5, null, true).M(0, 16, 0, 4));
                if (!fold) { c.Children.Add(groups[g]); continue; }
                var holder = groups[g]; Button b = null;
                b = Ui.Btn("Show " + n + " more settings", () => { unfolded.Add(g); int at = c.Children.IndexOf(b); c.Children.RemoveAt(at); c.Children.Insert(at, holder); }, "Link");
                b.HorizontalAlignment = HorizontalAlignment.Left;
                c.Children.Add(b);
            }
            if (home != IniRole.Theater || p.Rules != null) c.Children.Add(AddLine(home));
            return c.M(0, 0, 10);
        }

        string Group(IniRole r, string key)
        {
            if (Basics.Contains(key, StringComparer.OrdinalIgnoreCase)) return "Basics";
            var rule = Schema.Rule(r, key);
            if (rule != null && rule.To != null && !rule.Soft)
            {
                if (rule.To.Any(k => k == Kind.Weapon || k == Kind.Projectile || k == Kind.Warhead)) return "Weapons and damage";
                if (rule.To.Any(k => k == Kind.Sound || k == Kind.Eva)) return "Voices and sounds";
                return "Looks and effects";
            }
            if (rule?.FileExt != null || r == IniRole.Art) return "Looks and effects";
            return "Other settings";
        }

        static string Label(string key, KeyRule rule)
        {
            string w; if (Words.TryGetValue(key, out w)) return w;
            if (rule?.What != null && rule.What != "Uses" && rule.What != "Mentions" && !Regex.IsMatch(key, @"\d$")) return rule.What;
            string t = Regex.Replace(key, @"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ").Replace('.', ' ');
            return t.Substring(0, 1) + t.Substring(1).ToLowerInvariant();
        }

        static FrameworkElement Line(string label, string key, FrameworkElement value)
        {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 32 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var l = Ui.Txt(label).Tip(key); value.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(l.M(0, 0, 8).At(0, 0)); g.Children.Add(value.At(0, 1));
            return g;
        }

        FrameworkElement Setting(IniRole role, string key, string value)
        {
            var rule = Schema.Rule(role, key);
            string label = Label(key, rule), tip = key + "=" + value + "  (" + (role == IniRole.Art ? "art" : KindInfo.Of(p.Kind).Home.ToString().ToLowerInvariant()) + ".ini)";
            var uses = p.Uses.Where(u => u.Ref.Role == role && Text.Same(u.Ref.Key, key)).ToList();
            var kinds = rule?.To ?? uses.Where(u => u.Item != null).Select(u => u.Item.Kind).Distinct().ToArray();
            if (kinds.Length > 0 && (uses.Count > 0 || Text.IsNone(value))) return Line(label, tip, Names(role, key, value, kinds, uses));
            if (key.EndsWith("FLH", StringComparison.OrdinalIgnoreCase)) return Line(label, tip, Ui.Docked(Ui.Btn("Find…", () => FlhWindow.Open(s, p, key, value, v => edit((pl, q) => pl.SetKey(q, role, key, v))), "Link", "Click the muzzle in the picture").Dock(Dock.Right), Value(role, key, value)));
            if (Regex.IsMatch(value, "^(yes|no|true|false)$", RegexOptions.IgnoreCase))
            {
                bool yes = Text.Yes(value), tf = value.Length > 3 || Text.Same(value, "true");
                return Line(label, tip, Ui.Check(null, yes, on => edit((pl, q) => pl.SetKey(q, role, key, tf ? on ? "true" : "false" : on ? "yes" : "no"))));
            }
            return Line(label, tip, Value(role, key, value));
        }

        TextBox Value(IniRole role, string key, string value) => Ui.Box(value, v => edit((pl, q) => pl.SetKey(q, role, key, v.Trim().Length == 0 ? null : v))).Id(role + key);

        /// <summary>One or more named things: a chip for each, and a button to pick another one.</summary>
        FrameworkElement Names(IniRole role, string key, string value, Kind[] kinds, List<PlanUse> uses)
        {
            var w = new WrapPanel();
            bool sound = kinds.Contains(Kind.Sound), many = sound && p.Kind != Kind.Weapon || Regex.IsMatch(key, "List|Types|Owner|Prerequisite|Houses|Systems|Dock", RegexOptions.IgnoreCase) || Text.SplitList(value).Count() > 1;
            var parts = Text.IsNone(value) ? new List<string>() : Text.SplitList(value).ToList();
            foreach (var id in parts)
            {
                var u = uses.FirstOrDefault(x => Text.Same(x.Ref.Id, id));
                Item it = u?.Item?.Source, tg = it == null && s.Target != null ? kinds.Select(k => s.Target.Find(k, id)).FirstOrDefault(x => x != null) : null;
                var name = it != null ? Ui.Btn(it.Label, () => open(it), "Link", "Open " + id) : null;
                var chip = new Border { Background = Ui.B("Raised"), CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 2, 5, 2), Padding = new Thickness(3, 1, 3, 1) };
                chip.Child = Ui.Row(sound && (it != null || tg != null) ? Ui.Btn("▶", () => Ui.PlayItem(it != null ? s.Source : s.Target, it ?? tg), "Link", "Play") : null,
                    name ?? (UIElement)Ui.Txt(u?.Item != null ? u.Item.Title : tg != null ? tg.Label : id, 13, u?.Item != null ? Ui.Info : tg != null ? Ui.Fg : Ui.Dim).M(5, 0, 3).Tip(u?.Item != null ? "Your own" : tg != null ? "From your game" : "Not found in the source" + (s.Target != null ? " or your game" : "")),
                    Ui.Btn("✕", () => edit((pl, q) => pl.SetKey(q, role, key, string.Join(",", parts.Where(x => x != id)))), "Link", "Take it out of this line"));
                w.Children.Add(chip);
            }
            if (parts.Count == 0) w.Children.Add(Ui.Txt("none", 13, Ui.Dim).M(0, 0, 6));
            if (parts.Count == 1 || !many) w.Children.Add(Ui.Btn(parts.Count == 0 ? "Pick…" : "Change…", () => Pick(role, key, kinds, false), "Link"));
            if (many && parts.Count > 0) w.Children.Add(Ui.Btn("+ Add", () => Pick(role, key, kinds, true), "Link"));
            else if (many && parts.Count == 0) { }
            if (Text.Same(key, "Sequence") && parts.Count == 1) w.Children.Add(Ui.Btn("Make its own", () =>
            {
                var seq = uses.FirstOrDefault()?.Item; if (seq == null) return;
                editOther(seq, (pl, q) => { q.UserInclude = true; q.UserClash = Clash.AsCopy; q.Edited = true; string n = p.OutId + "Sequence"; q.UserNewId = pl.CheckNewName(q, n) == null ? n : pl.FreeName(q.Id, Kind.Sequence); });
                if (seq.Source != null) open(seq.Source);
            }, "Link", "Makes a copy of the sequence only for this unit, so you can change it without touching other soldiers"));
            return w;
        }

        void Pick(IniRole role, string key, Kind[] kinds, bool add)
        {
            var r = EntryPicker.Pick(s, kinds, Label(key, Schema.Rule(role, key)));
            if (r == null) return;
            if (r.File != null) edit((pl, q) => pl.AddOwnSound(q, role, key, Text.Stem(r.FileName), r.File, add));
            else if (r.Item == null) edit((pl, q) => pl.SetKey(q, role, key, "none"));
            else edit((pl, q) => pl.PickEntry(q, role, key, r.Item.Kind, r.Item.Id, r.FromTarget, add));
        }

        UIElement Icon()
        {
            var f = p.Files.FirstOrDefault(x => x.Use.What.Contains("icon") && x.State != FileState.Missing);
            Pic pic = null;
            if (f != null)
            {
                try
                {
                    var data = f.Custom ?? s.Source.Game.Read(f.Use.Name) ?? s.Target?.Game.Read(f.Use.Name);
                    var g = f.Custom != null && s.Target != null || !f.Use.Exists ? s.Target.Game : s.Source.Game;
                    pic = f.Use.Name.EndsWith(".pcx") ? Pcx.Load(data) : Shp.Load(data)?.Render(0, g.GetPalette("cameo.pal") ?? Palette.Gray());
                }
                catch { }
            }
            var img = pic != null ? (UIElement)Ui.Img(pic, 96, 72) : new Border { Width = 96, Height = 72, Background = Ui.B("Bg"), CornerRadius = new CornerRadius(4), Child = new TextBlock { Text = "no icon", Foreground = Ui.Dim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var name = p.Title;
            var nameBox = Ui.Box(name, v => edit((pl, q) => { pl.SetKey(q, IniRole.Rules, "Name", v); if (q.Rules["UIName"] != null) q.Rules.Remove("UIName"); q.Title = v; }), "Name in the game");
            nameBox.FontSize = 15;
            return Ui.Docked(img.Dock(Dock.Left), Ui.Col(nameBox, Ui.Row(Ui.Btn("Change icon…", PickIcon).M(0, 8, 8), Ui.Txt(f == null ? "" : f.Use.Name, 12, Ui.Dim).M(0, 8))).M(14)).M(0, 0, 0, 8);
        }

        void PickIcon()
        {
            var r = FilePicker.Pick(s, "icon", "Pick an icon for " + p.Title);
            if (r == null) return;
            bool sw = p.Kind == Kind.SuperWeapon;
            // an icon of your own game only needs its name
            if (r.FromTarget && Text.Ext(r.Name) == ".shp") edit((pl, q) => { pl.SetKey(q, sw ? IniRole.Rules : IniRole.Art, sw ? "SidebarImage" : "Cameo", Text.Stem(r.Name).ToUpperInvariant()); if (!sw) q.Art.Remove("CameoPCX"); });
            else edit((pl, q) => pl.SetCameo(q, r.AsIcon(s), r.From));
        }

        UIElement AddLine(IniRole home)
        {
            var key = new TextBox { Tag = "Setting, like Crusher", Width = 190 }; var val = new TextBox { Tag = "Value" };
            var where = new ComboBox { Width = 90 }; where.Items.Add(home == IniRole.Theater ? "theater" : home.ToString().ToLowerInvariant()); if (home != IniRole.Art && p.ArtName != null) where.Items.Add("art"); where.SelectedIndex = 0;
            var b = Ui.Btn("Add", () => { if (key.Text.Trim().Length == 0) return; bool art = home == IniRole.Art || where.SelectedIndex == 1; edit((pl, q) => pl.SetKey(q, art ? IniRole.Art : IniRole.Rules, key.Text.Trim(), val.Text)); });
            return Ui.Col(Ui.Txt("Add a setting", 14.5, null, true).M(0, 18, 0, 6), Ui.Docked(key.M(0, 0, 6).Dock(Dock.Left), b.M(6).Dock(Dock.Right), where.M(6).Dock(Dock.Right), val)).M(0, 0, 0, 12);
        }
    }
}
