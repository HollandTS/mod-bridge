using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TSModInstaller
{
    /// <summary>Dark colours for every control.</summary>
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(30, 30, 32);
        public static readonly Color Surface = Color.FromArgb(40, 40, 44);
        public static readonly Color Input = Color.FromArgb(24, 24, 26);
        public static readonly Color Border = Color.FromArgb(70, 70, 78);
        public static readonly Color ButtonBack = Color.FromArgb(56, 56, 62);
        public static readonly Color ButtonHover = Color.FromArgb(72, 72, 80);
        public static readonly Color Textc = Color.FromArgb(225, 225, 228);
        public static readonly Color Dim = Color.FromArgb(150, 150, 158);
        public static readonly Color Accent = Color.FromArgb(108, 196, 74);   // tiberium green
        public static readonly Color AccentDark = Color.FromArgb(46, 92, 34);
        public static readonly Color Warn = Color.FromArgb(232, 168, 64);
        public static readonly Color Bad = Color.FromArgb(240, 100, 100);
        public static readonly Color Info = Color.FromArgb(110, 165, 240);
        public static readonly Color Selected = Color.FromArgb(52, 74, 104);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hWnd, string app, string idList);
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

        /// <summary>Dark title bar (Windows 10 2004+ and 11).</summary>
        public static void DarkTitle(Form f)
        {
            if (!IsWindows) return;
            f.HandleCreated += (s, e) =>
            {
                try { int on = 1; if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4); } catch { }
            };
        }

        static void DarkScroll(Control c)
        {
            if (!IsWindows) return;
            Action set = () => { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
            if (c.IsHandleCreated) set(); else c.HandleCreated += (s, e) => set();
        }

        public static void Apply(Control root)
        {
            Style(root);
            foreach (Control c in root.Controls) Apply(c);
            root.ControlAdded += (s, e) => Apply(e.Control);
        }

        static void Style(Control c)
        {
            if (c.Tag as string == "themed") return;
            if (c is Button b)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.UseVisualStyleBackColor = false;
                if (b.Tag as string != "accent")
                {
                    b.BackColor = ButtonBack;
                    b.ForeColor = Textc;
                    b.FlatAppearance.BorderColor = Border;
                    b.FlatAppearance.MouseOverBackColor = ButtonHover;
                }
                else
                {
                    b.BackColor = Accent;
                    b.ForeColor = Color.FromArgb(16, 24, 12);
                    b.FlatAppearance.BorderColor = Accent;
                    b.FlatAppearance.MouseOverBackColor = Color.FromArgb(130, 214, 96);
                }
                return;
            }
            if (c is TextBox t)
            {
                t.BackColor = Input; t.ForeColor = Textc; t.BorderStyle = BorderStyle.FixedSingle;
                if (t.Multiline) DarkScroll(t);
                return;
            }
            if (c is ComboBox cb) { cb.BackColor = Input; cb.ForeColor = Textc; cb.FlatStyle = FlatStyle.Flat; return; }
            if (c is ListBox lb) { lb.BackColor = Input; lb.ForeColor = Textc; lb.BorderStyle = BorderStyle.FixedSingle; DarkScroll(lb); return; }
            if (c is TreeView tv) { tv.BackColor = Input; tv.ForeColor = Textc; tv.BorderStyle = BorderStyle.FixedSingle; tv.LineColor = Dim; DarkScroll(tv); return; }
            if (c is ListView lv) { lv.BackColor = Input; lv.ForeColor = Textc; DarkHeader(lv); DarkScroll(lv); return; }
            if (c is NumericUpDown nu) { nu.BackColor = Input; nu.ForeColor = Textc; nu.BorderStyle = BorderStyle.FixedSingle; return; }
            if (c is CheckBox ch) { ch.ForeColor = Textc; ch.FlatStyle = FlatStyle.Flat; return; }
            if (c is Label l) { if (l.ForeColor == SystemColors.ControlText || l.ForeColor == Color.Empty) l.ForeColor = Textc; return; }
            if (c is SplitContainer sc) { sc.BackColor = Border; sc.Panel1.BackColor = Back; sc.Panel2.BackColor = Back; return; }
            if (c is Form || c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel || c is UserControl)
            {
                if (c.BackColor == SystemColors.Control || c.BackColor == Color.Empty || c is Form) c.BackColor = Back;
                c.ForeColor = Textc;
                if (c is ScrollableControl sc2 && sc2.AutoScroll) DarkScroll(c);
            }
        }

        static void DarkHeader(ListView lv)
        {
            if (lv.OwnerDraw) return;
            lv.OwnerDraw = true;
            lv.DrawColumnHeader += (s, e) =>
            {
                using (var bg = new SolidBrush(Surface)) e.Graphics.FillRectangle(bg, e.Bounds);
                using (var p = new Pen(Border)) e.Graphics.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top + 3, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, lv.Font, new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height), Textc, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            lv.DrawItem += (s, e) => e.DrawDefault = true;
            lv.DrawSubItem += (s, e) => e.DrawDefault = true;
        }

        public static Button MakeButton(string text, EventHandler click, bool accent = false)
        {
            var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(3, 3, 3, 3) };
            if (accent) { b.Tag = "accent"; b.Font = new Font(SystemFonts.MessageBoxFont.FontFamily, 9.5f, FontStyle.Bold); b.Padding = new Padding(18, 4, 18, 4); }
            if (click != null) b.Click += click;
            return b;
        }
    }

    /// <summary>A dark message box.</summary>
    static class Msg
    {
        public static DialogResult Show(IWin32Window owner, string text, string title = "TS Mod Installer", MessageBoxButtons buttons = MessageBoxButtons.OK)
        {
            using (var f = new Form
            {
                Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Font = new Font("Segoe UI", 9.5f), Padding = new Padding(14)
            })
            {
                var lay = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
                lay.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(620, 0), Margin = new Padding(0, 0, 0, 14) });
                var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
                Func<string, DialogResult, bool, Button> add = (t, r, acc) =>
                {
                    var b = Theme.MakeButton(t, null, acc);
                    b.DialogResult = r;
                    b.MinimumSize = new Size(90, 0);
                    row.Controls.Add(b);
                    return b;
                };
                switch (buttons)
                {
                    case MessageBoxButtons.OKCancel:
                        f.CancelButton = add("Cancel", DialogResult.Cancel, false);
                        f.AcceptButton = add("OK", DialogResult.OK, true);
                        break;
                    case MessageBoxButtons.YesNo:
                        f.CancelButton = add("No", DialogResult.No, false);
                        f.AcceptButton = add("Yes", DialogResult.Yes, true);
                        break;
                    default:
                        f.AcceptButton = add("OK", DialogResult.OK, true);
                        break;
                }
                lay.Controls.Add(row);
                f.Controls.Add(lay);
                f.Shown += (s, e) => { if (f.AcceptButton is Button ab) ab.Focus(); };
                Theme.Apply(f);
                Theme.DarkTitle(f);
                return f.ShowDialog(owner);
            }
        }
    }

    /// <summary>The modern Windows folder picker (with an address bar you can paste into). Falls back to the old one.</summary>
    static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        class FileOpenDialogCom { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

        public static string Pick(IWin32Window owner, string title, string start)
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                try
                {
                    var dlg = (IFileDialog)new FileOpenDialogCom();
                    dlg.SetOptions(0x20 | 0x40 | 0x800 | 0x8); // pick folders, file system only, path must exist, no change dir
                    dlg.SetTitle(title);
                    dlg.SetOkButtonLabel("Use this folder");
                    if (!string.IsNullOrEmpty(start) && Directory.Exists(start))
                    {
                        var iid = typeof(IShellItem).GUID;
                        IShellItem item;
                        SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out item);
                        if (item != null) dlg.SetFolder(item);
                    }
                    int hr = dlg.Show(owner?.Handle ?? IntPtr.Zero);
                    if (hr != 0) return null; // cancelled
                    IShellItem res;
                    dlg.GetResult(out res);
                    IntPtr p;
                    res.GetDisplayName(0x80058000, out p); // file system path
                    string path = Marshal.PtrToStringUni(p);
                    Marshal.FreeCoTaskMem(p);
                    return path;
                }
                catch { }
            }
            using (var d = new FolderBrowserDialog { Description = title, SelectedPath = start ?? "", ShowNewFolderButton = false })
                return d.ShowDialog(owner) == DialogResult.OK ? d.SelectedPath : null;
        }
    }
}
