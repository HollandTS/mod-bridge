using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TSModInstaller
{
    /// <summary>Draws one SHP frame, zoomed with sharp pixels, centred. Can draw markers (for the FireFLH finder).</summary>
    class ShpCanvas : Panel
    {
        public Shp Shp;
        public Palette Pal;
        public int Frame;
        public int Zoom = 3;
        public bool AutoZoom = true;
        public bool FitContent;     // zoom to the pixels of the frame, not the whole canvas
        public List<Tuple<PointF, Color, string>> Marks = new List<Tuple<PointF, Color, string>>(); // canvas pixel coords
        Bitmap cache;
        int cacheFrame = -1;
        Shp cacheShp;
        Palette cachePal;

        public ShpCanvas()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(22, 22, 24);
        }

        Rectangle ContentBox()
        {
            var r = Shp.Bounds(Frame);
            return r.IsEmpty ? new Rectangle(0, 0, Shp.Width, Shp.Height) : Rectangle.Inflate(r, 4, 4);
        }

        public int EffectiveZoom
        {
            get
            {
                if (Shp == null) return 1;
                if (!AutoZoom) return Zoom;
                if (FitContent)
                {
                    var cb = ContentBox();
                    return Math.Max(1, Math.Min(8, Math.Min((Width - 8) / Math.Max(1, cb.Width), (Height - 8) / Math.Max(1, cb.Height))));
                }
                int z = Math.Min((Width - 8) / Math.Max(1, Shp.Width), (Height - 8) / Math.Max(1, Shp.Height));
                return Math.Max(1, Math.Min(6, z));
            }
        }

        public Point Origin
        {
            get
            {
                int z = EffectiveZoom;
                if (Shp == null) return Point.Empty;
                if (FitContent && AutoZoom)
                {
                    var cb = ContentBox();
                    return new Point(Width / 2 - (cb.X + cb.Width / 2) * z, Height / 2 - (cb.Y + cb.Height / 2) * z);
                }
                return new Point((Width - Shp.Width * z) / 2, (Height - Shp.Height * z) / 2);
            }
        }

        /// <summary>Screen point -> SHP canvas pixel (fractional, pixel centres at .5).</summary>
        public PointF ToCanvas(Point p)
        {
            int z = EffectiveZoom;
            var o = Origin;
            return new PointF((p.X - o.X) / (float)z, (p.Y - o.Y) / (float)z);
        }

        PointF ToScreen(PointF c)
        {
            int z = EffectiveZoom;
            var o = Origin;
            return new PointF(o.X + c.X * z, o.Y + c.Y * z);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            if (Shp == null || Pal == null)
            {
                TextRenderer.DrawText(g, Shp == null ? "No picture" : "", Font, ClientRectangle, Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            if (cache == null || cacheFrame != Frame || cacheShp != Shp || cachePal != Pal)
            {
                cache?.Dispose();
                cache = Shp.Render(Frame, Pal);
                cacheFrame = Frame; cacheShp = Shp; cachePal = Pal;
            }
            int z = EffectiveZoom;
            var o = Origin;
            using (var br = new SolidBrush(Color.FromArgb(34, 34, 38))) g.FillRectangle(br, o.X, o.Y, Shp.Width * z, Shp.Height * z);
            using (var pen = new Pen(Color.FromArgb(60, 60, 66))) g.DrawRectangle(pen, o.X - 1, o.Y - 1, Shp.Width * z + 1, Shp.Height * z + 1);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(cache, new Rectangle(o.X, o.Y, Shp.Width * z, Shp.Height * z));
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var m in Marks)
            {
                var p = ToScreen(m.Item1);
                using (var pen = new Pen(m.Item2, 1.5f))
                {
                    g.DrawLine(pen, p.X - 9, p.Y, p.X - 3, p.Y); g.DrawLine(pen, p.X + 3, p.Y, p.X + 9, p.Y);
                    g.DrawLine(pen, p.X, p.Y - 9, p.X, p.Y - 3); g.DrawLine(pen, p.X, p.Y + 3, p.X, p.Y + 9);
                    g.DrawEllipse(pen, p.X - 2.5f, p.Y - 2.5f, 5, 5);
                }
                if (!string.IsNullOrEmpty(m.Item3))
                    TextRenderer.DrawText(g, m.Item3, Font, new Point((int)p.X + 10, (int)p.Y - 18), m.Item2);
            }
        }
    }

    /// <summary>Shows the SHP files of an entry: pick a file, palette and frame, or play it.</summary>
    class ShpViewer : UserControl
    {
        public ArtSource Source;
        readonly ComboBox fileCombo, palCombo;
        readonly NumericUpDown frameBox;
        readonly Button playButton;
        readonly Label info;
        public readonly ShpCanvas Canvas;
        readonly Timer timer = new Timer { Interval = Opt.AnimMs };
        public int AnimMs { get { return timer.Interval; } set { timer.Interval = value; } }
        readonly Dictionary<string, ItemKind?> kinds = new Dictionary<string, ItemKind?>(StringComparer.OrdinalIgnoreCase);
        bool busy;

        public ShpViewer()
        {
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
            fileCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
            palCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
            frameBox = new NumericUpDown { Minimum = 1, Maximum = 1, Width = 60 };
            playButton = Theme.MakeButton("Play", (s, e) => TogglePlay());
            top.Controls.Add(fileCombo);
            top.Controls.Add(palCombo);

            top.Controls.Add(frameBox);
            top.Controls.Add(playButton);
            Canvas = new ShpCanvas { Dock = DockStyle.Fill, FitContent = true };
            info = new Label { Dock = DockStyle.Bottom, Height = 20, ForeColor = Theme.Dim, TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(Canvas);
            Controls.Add(info);
            Controls.Add(top);

            fileCombo.SelectedIndexChanged += (s, e) => LoadFile();
            palCombo.SelectedIndexChanged += (s, e) => { if (busy) return; Canvas.Pal = Source?.GetPalette(palCombo.SelectedItem as string) ?? Canvas.Pal; Canvas.Invalidate(); };
            frameBox.ValueChanged += (s, e) => { Canvas.Frame = (int)frameBox.Value - 1; Canvas.Invalidate(); UpdateInfo(); };
            timer.Tick += (s, e) =>
            {
                if (Canvas.Shp == null) return;
                int half = HalfFrames(Canvas.Shp);
                frameBox.Value = (int)frameBox.Value >= half ? 1 : frameBox.Value + 1;
            };
        }

        static int HalfFrames(Shp s) => s.Frames.Count > 1 && s.Frames.Count % 2 == 0 && LooksShadowed(s) ? s.Frames.Count / 2 : s.Frames.Count;

        static bool LooksShadowed(Shp s)
        {
            // second half only uses index 1 (shadow)?
            var f = s.Frames[s.Frames.Count - 1];
            return f.Pixels == null || f.Pixels.All(p => p <= 1);
        }

        void TogglePlay()
        {
            timer.Enabled = !timer.Enabled;
            playButton.Text = timer.Enabled ? "Stop" : "Play";
        }

        public void SetFiles(IEnumerable<KeyValuePair<string, ItemKind?>> files, string select = null)
        {
            busy = true;
            timer.Enabled = false; playButton.Text = "Play";
            fileCombo.Items.Clear(); kinds.Clear();
            foreach (var f in files)
            {
                if (kinds.ContainsKey(f.Key)) continue;
                kinds[f.Key] = f.Value;
                fileCombo.Items.Add(f.Key);
            }
            palCombo.Items.Clear();
            if (Source != null) foreach (var p in Source.PaletteNames()) palCombo.Items.Add(p);
            busy = false;
            if (fileCombo.Items.Count == 0) { Canvas.Shp = null; Canvas.Invalidate(); info.Text = "No SHP files for this entry."; return; }
            int i = select != null ? fileCombo.Items.IndexOf(select) : -1;
            fileCombo.SelectedIndex = i >= 0 ? i : 0;
        }

        public void ShowFile(string file)
        {
            int i = fileCombo.Items.IndexOf(file);
            if (i >= 0) fileCombo.SelectedIndex = i;
        }

        void LoadFile()
        {
            if (busy || Source == null) return;
            string name = fileCombo.SelectedItem as string;
            var shp = Source.GetShp(name);
            Canvas.Shp = shp;
            ItemKind? k;
            kinds.TryGetValue(name ?? "", out k);
            var pal = Source.Best(name, k);
            Canvas.Pal = pal;
            busy = true;
            int pi = palCombo.Items.IndexOf(pal.Name);
            palCombo.SelectedIndex = pi;
            busy = false;
            frameBox.Maximum = Math.Max(1, shp?.Frames.Count ?? 1);
            frameBox.Value = 1;
            Canvas.Frame = 0;
            Canvas.Invalidate();
            UpdateInfo();
        }

        void UpdateInfo()
        {
            var s = Canvas.Shp;
            string name = fileCombo.SelectedItem as string;
            if (s == null) { info.Text = name + ": not found in the mod or the game"; return; }
            string from = Source.FromMod(name) ? "from the mod" : "from your game";
            int half = HalfFrames(s);
            info.Text = name + "  " + s.Width + "x" + s.Height + ", " + s.Frames.Count + " frames" + (half != s.Frames.Count ? " (" + half + " + shadows)" : "") + ", " + from;
        }

        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
    }
}
