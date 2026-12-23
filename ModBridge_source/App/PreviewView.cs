using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ModBridge.App
{
    /// <summary>
    /// Shows a picture with frames, a voxel model or tiles.
    /// The canvas is measured once over all frames, so nothing jumps or changes size while you go through them.
    /// </summary>
    class PreviewView : DockPanel
    {
        Preview p;
        Box box;            // the part of the SHP canvas that any frame uses
        int frame;
        double zoom, turn = 135, scale;
        bool fit = true, shadow = true;
        readonly Image img = new Image { Stretch = Stretch.Fill };
        readonly Grid area = new Grid { ClipToBounds = true, Background = Brushes.Transparent };
        readonly Canvas over = new Canvas { IsHitTestVisible = false };
        readonly Slider slider = new Slider { Minimum = 0, SmallChange = 1, LargeChange = 1, IsSnapToTickEnabled = true, TickFrequency = 1 };
        readonly TextBlock label = Ui.Txt("", 12, Ui.Dim), info = Ui.Txt("", 12, Ui.Dim), empty = Ui.Txt("No picture", 13, Ui.Dim);
        readonly Button play, zoomIn, zoomOut, zoomFit;
        readonly CheckBox shadowBox;
        readonly DockPanel frames;
        readonly DispatcherTimer timer = new DispatcherTimer();
        Point? drag; double dragTurn;

        public Action<PreviewView> Extra;       // draws more on top (FLH finder)
        public Action<Point, MouseButton> Clicked; // in canvas pixels
        public int Frame { get => frame; set { slider.Value = Math.Max(0, Math.Min(slider.Maximum, value)); } }
        public Preview Shown => p;
        public Canvas Over => over;

        public PreviewView(bool compact = false)
        {
            LastChildFill = true;
            play = Ui.Btn("▶", () => { if (timer.IsEnabled) Halt(); else { timer.Interval = TimeSpan.FromSeconds(1.0 / Options.PlaySpeed); timer.Start(); play.Content = "❚❚"; } }, "Link", "Play the frames").W(34);
            zoomOut = Ui.Btn("−", () => Zoom(-1), "Link", "Smaller (mouse wheel)"); zoomIn = Ui.Btn("+", () => Zoom(1), "Link", "Bigger (mouse wheel)"); zoomFit = Ui.Btn("Fit", () => { fit = true; Layout(); Draw(); }, "Link", "Fit the view");
            shadowBox = Ui.Check("Shadow", true, v => { shadow = v; Draw(); }, "Draw the shadow frames under the unit, like the game does");
            label.Width = 92; label.TextAlignment = TextAlignment.Right;
            frames = Ui.Docked(play.Dock(System.Windows.Controls.Dock.Left), label.Dock(System.Windows.Controls.Dock.Right), slider);
            var tools = Ui.Docked(Ui.Row(shadowBox.M(0, 0, 8), zoomOut, zoomFit, zoomIn).Dock(System.Windows.Controls.Dock.Right), info);
            if (!compact) Children.Add(tools.Dock(System.Windows.Controls.Dock.Bottom));
            Children.Add(frames.Dock(System.Windows.Controls.Dock.Bottom));
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            img.HorizontalAlignment = HorizontalAlignment.Center; img.VerticalAlignment = VerticalAlignment.Center;
            area.Children.Add(empty); area.Children.Add(img); area.Children.Add(over);
            Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x33, 0x3A)), CornerRadius = new CornerRadius(6), Child = area });
            slider.ValueChanged += (s, e) => { frame = (int)Math.Round(slider.Value); Draw(); };
            timer.Tick += (s, e) => { if (p == null || p.Frames < 2) { Halt(); return; } slider.Value = (frame + 1) % (int)(slider.Maximum + 1); };
            area.SizeChanged += (s, e) => { Layout(); Draw(); };
            area.MouseWheel += (s, e) => { Zoom(e.Delta > 0 ? 1 : -1); e.Handled = true; };
            area.MouseDown += (s, e) =>
            {
                if (p == null) return;
                if (Clicked != null && p.Shp != null) { Clicked(ToCanvas(e.GetPosition(area)), e.ChangedButton); return; }
                if (p.Voxel != null && e.ChangedButton == MouseButton.Left) { drag = e.GetPosition(area); dragTurn = turn; area.CaptureMouse(); }
            };
            area.MouseMove += (s, e) => { if (drag == null) return; turn = dragTurn + (e.GetPosition(area).X - drag.Value.X) * .8; Draw(); };
            area.MouseUp += (s, e) => { drag = null; area.ReleaseMouseCapture(); };
            Unloaded += (s, e) => Halt();
            Show(null);
        }

        void Halt() { timer.Stop(); play.Content = "▶"; }

        public void Show(Preview preview, int start = -1)
        {
            Halt();
            p = preview; fit = true;
            int n = p == null ? 0 : p.Frames;
            bool half = p?.Shp != null && p.Shp.HasShadowHalf;
            box = p?.Shp != null ? p.Shp.AllBounds() : default(Box);
            if (box.IsEmpty && p?.Shp != null) box = new Box(0, 0, p.Shp.Width, p.Shp.Height);
            frame = start >= 0 ? start : p?.Shp != null ? p.Shp.ThumbFrame : 0;
            slider.Maximum = Math.Max(0, n - 1);
            slider.Value = frame;
            frames.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
            shadowBox.Visibility = half ? Visibility.Visible : Visibility.Collapsed;
            empty.Visibility = p == null ? Visibility.Visible : Visibility.Collapsed;
            zoomIn.IsEnabled = zoomOut.IsEnabled = zoomFit.IsEnabled = p != null;
            info.Text = p == null ? "" : p.FileName + "  ·  " + (p.Shp != null ? p.Shp.Width + "×" + p.Shp.Height + ", " + n + (n == 1 ? " frame" : " frames") : p.Voxel != null ? string.Join(" + ", p.Voxel.Select(v => v.Name.ToLowerInvariant())) + "  ·  drag to turn" : p.Still.W + "×" + p.Still.H);
            info.ToolTip = p?.PaletteName == null ? null : "Colours: " + p.PaletteName;
            Layout(); Draw();
        }

        void Layout()
        {
            if (p == null || area.ActualWidth < 10) return;
            double w = area.ActualWidth - 16, h = area.ActualHeight - 16;
            if (p.Voxel != null) { if (fit) scale = Math.Min(w, h * 1.25) / (2 * Math.Max(1, VoxelRenderer.Radius(p.Voxel))); return; }
            if (!fit) return;
            int pw = p.Shp != null ? box.W : p.Still.W, ph = p.Shp != null ? box.H : p.Still.H;
            double k = Math.Min(w / pw, h / ph);
            zoom = k >= 1 ? Math.Min(6, Math.Floor(k)) : Math.Max(.05, k);
        }

        void Zoom(int d)
        {
            if (p == null) return;
            fit = false;
            if (p.Voxel != null) scale = Math.Max(.5, Math.Min(24, scale * (d > 0 ? 1.2 : 1 / 1.2)));
            else zoom = zoom < 1 || zoom == 1 && d < 0 ? Math.Max(.1, Math.Min(1, zoom * (d > 0 ? 1.5 : 1 / 1.5))) : Math.Max(1, Math.Min(16, Math.Round(zoom) + d));
            Draw();
        }

        public void Draw()
        {
            over.Children.Clear();
            if (p == null || area.ActualWidth < 10) { img.Source = null; return; }
            Pic pic;
            if (p.Voxel != null)
            {
                pic = VoxelRenderer.Render(p.Voxel, p.Palette, Math.Max(16, (int)area.ActualWidth), Math.Max(16, (int)area.ActualHeight), turn, frame, scale);
                img.Width = pic.W; img.Height = pic.H;
            }
            else
            {
                pic = p.Shp != null ? p.Shp.Render(Math.Min(frame, p.Shp.Frames.Count - 1), p.Palette, shadow && p.Shp.HasShadowHalf && frame < p.Shp.Frames.Count / 2).Crop(box) : p.Still;
                img.Width = pic.W * zoom; img.Height = pic.H * zoom;
                RenderOptions.SetBitmapScalingMode(img, zoom >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
            }
            img.Source = Ui.Bmp(pic);
            label.Text = "Frame " + (frame + 1) + " / " + p.Frames;
            Extra?.Invoke(this);
        }

        // canvas pixels of the SHP <-> points on the screen
        public Point ToCanvas(Point s) => new Point((s.X - (area.ActualWidth - box.W * zoom) / 2) / zoom + box.X, (s.Y - (area.ActualHeight - box.H * zoom) / 2) / zoom + box.Y);
        public Point ToScreen(Point c) => new Point((c.X - box.X) * zoom + (area.ActualWidth - box.W * zoom) / 2, (c.Y - box.Y) * zoom + (area.ActualHeight - box.H * zoom) / 2);

        public void Cross(Point canvas, Brush color, string text)
        {
            var s = ToScreen(canvas);
            over.Children.Add(new Line { X1 = s.X - 8, X2 = s.X + 8, Y1 = s.Y, Y2 = s.Y, Stroke = color, StrokeThickness = 2 });
            over.Children.Add(new Line { X1 = s.X, X2 = s.X, Y1 = s.Y - 8, Y2 = s.Y + 8, Stroke = color, StrokeThickness = 2 });
            var t = Ui.Txt(text, 11, color); Canvas.SetLeft(t, s.X + 9); Canvas.SetTop(t, s.Y + 3); over.Children.Add(t);
        }
    }

    /// <summary>A sound with its wave and a play button.</summary>
    class SoundView : StackPanel
    {
        public SoundView(string title, Func<Snd> load, UIElement extra = null)
        {
            Orientation = Orientation.Horizontal; Margin = new Thickness(0, 2, 0, 2);
            Snd s = null; try { s = load(); } catch { }
            Children.Add(Ui.Btn("▶", () => Ui.Play(s), "Link", "Play").W(32));
            if (s != null && s.Samples.Length > 0)
            {
                var peaks = s.Peaks(110); var g = new StreamGeometry();
                using (var c = g.Open()) for (int i = 0; i < peaks.Length; i++) { double y = Math.Max(.6, Math.Min(1, peaks[i]) * 13); c.BeginFigure(new Point(i * 2, 14 - y), false, false); c.LineTo(new Point(i * 2, 14 + y), true, false); }
                g.Freeze();
                Children.Add(new Path { Data = g, Stroke = Ui.Accent, StrokeThickness = 1.3, Width = 224, Height = 28, VerticalAlignment = VerticalAlignment.Center });
            }
            Children.Add(Ui.Txt(title + (s == null ? "  (missing)" : "  " + s.Seconds.ToString("0.0") + " s"), 12.5, s == null ? Ui.Bad : Ui.Fg).M(10));
            if (extra != null) Children.Add(extra);
        }
    }
}
