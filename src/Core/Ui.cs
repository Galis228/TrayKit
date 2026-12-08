// Оформление меню (тёмная тема, скругления Windows 11) и всплывающая подсказка (OSD).
using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TrayKit
{
    static class Ui
    {
        public static bool Dark
        {
            get
            {
                string mode = Cfg.Get("General.Theme", "auto");
                if (mode == "dark") return true;
                if (mode == "light") return false;
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                        return k != null && Equals(k.GetValue("SystemUsesLightTheme"), 0);
                }
                catch { return false; }
            }
        }

        public static void Style(ToolStripDropDown dd)
        {
            dd.Renderer = Dark ? (ToolStripRenderer)new DarkRenderer() : new ToolStripProfessionalRenderer(new LightColors());
            dd.Opened -= RoundOnOpen;
            dd.Opened += RoundOnOpen;
        }

        static void RoundOnOpen(object o, EventArgs e) { Native.RoundCorners(((Control)o).Handle); }

        // Пункт-подменю с тем же оформлением.
        public static ToolStripMenuItem Sub(string text)
        {
            var m = new ToolStripMenuItem(text);
            Style(m.DropDown);
            return m;
        }

        public static ToolStripMenuItem Item(string text, Action click, bool check = false)
        {
            var m = new ToolStripMenuItem(text) { Checked = check };
            m.Click += (o, e) =>
            {
                try { click(); } catch (Exception ex) { Log.Write(text, ex); MessageBox.Show(ex.Message, "TrayKit"); }
            };
            return m;
        }

        public static ToolStripMenuItem Info(string text)
        {
            return new ToolStripMenuItem(text) { Enabled = false };
        }
    }

    class LightColors : ProfessionalColorTable
    {
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(249, 249, 249); } }
        public override Color ImageMarginGradientMiddle { get { return ImageMarginGradientBegin; } }
        public override Color ImageMarginGradientEnd { get { return ImageMarginGradientBegin; } }
        public override Color ToolStripDropDownBackground { get { return ImageMarginGradientBegin; } }
        public override Color MenuBorder { get { return Color.FromArgb(220, 220, 220); } }
    }

    class DarkColors : ProfessionalColorTable
    {
        static readonly Color Back = Color.FromArgb(0x2B, 0x2B, 0x2B), Sel = Color.FromArgb(0x3D, 0x3D, 0x3D);
        public override Color ToolStripDropDownBackground { get { return Back; } }
        public override Color ImageMarginGradientBegin { get { return Back; } }
        public override Color ImageMarginGradientMiddle { get { return Back; } }
        public override Color ImageMarginGradientEnd { get { return Back; } }
        public override Color MenuBorder { get { return Color.FromArgb(0x45, 0x45, 0x45); } }
        public override Color MenuItemBorder { get { return Sel; } }
        public override Color MenuItemSelected { get { return Sel; } }
        public override Color MenuItemSelectedGradientBegin { get { return Sel; } }
        public override Color MenuItemSelectedGradientEnd { get { return Sel; } }
        public override Color MenuItemPressedGradientBegin { get { return Sel; } }
        public override Color MenuItemPressedGradientEnd { get { return Sel; } }
        public override Color SeparatorDark { get { return Color.FromArgb(0x48, 0x48, 0x48); } }
        public override Color SeparatorLight { get { return Back; } }
        public override Color CheckBackground { get { return Color.FromArgb(0x50, 0x50, 0x50); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(0x5A, 0x5A, 0x5A); } }
        public override Color CheckPressedBackground { get { return CheckSelectedBackground; } }
    }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Color.FromArgb(0xF0, 0xF0, 0xF0) : Color.FromArgb(0x9A, 0x9A, 0x9A);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Color.FromArgb(0xE0, 0xE0, 0xE0);
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            using (var b = new SolidBrush(Color.FromArgb(0x50, 0x50, 0x50))) e.Graphics.FillRectangle(b, r);
            using (var p = new Pen(Color.White, 1.6f))
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawLines(p, new[] {
                    new PointF(r.Left + r.Width * 0.22f, r.Top + r.Height * 0.52f),
                    new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.72f),
                    new PointF(r.Left + r.Width * 0.78f, r.Top + r.Height * 0.30f) });
            }
        }
    }

    // Небольшая надпись внизу экрана, которая сама исчезает. Не забирает фокус.
    class Osd : Form
    {
        static Osd inst;
        readonly Timer hide = new Timer { Interval = 1400 };
        string text = "";

        public static void Show(string text)
        {
            if (!Cfg.GetBool("General.Osd", true)) return;
            if (inst == null || inst.IsDisposed) inst = new Osd();
            inst.Display(text);
        }

        Osd()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            // TopMost не ставим: WinForms при этом активирует окно, и панель TrayKit закрывается.
            // Поверх всех окон делает WS_EX_TOPMOST в CreateParams и SetWindowPos без активации.
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(0x20, 0x20, 0x20);
            Opacity = 0.92;
            Font = new Font("Segoe UI", 14f, FontStyle.Regular);
            DoubleBuffered = true;
            hide.Tick += (o, e) => { hide.Stop(); Hide(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/ | 0x20 /*TRANSPARENT*/ | 0x8 /*TOPMOST*/;
                return cp;
            }
        }

        void Display(string t)
        {
            text = t;
            Size ts = TextRenderer.MeasureText(t, Font);
            Size = new Size(ts.Width + 48, ts.Height + 24);
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - wa.Height / 10);
            if (!Visible) { ShowWindow(Handle, 4 /*SW_SHOWNOACTIVATE*/); Visible = true; }
            SetWindowPos(Handle, new IntPtr(-1) /*HWND_TOPMOST*/, Left, Top, Width, Height, 0x0010 /*NOACTIVATE*/ | 0x0040 /*SHOWWINDOW*/);
            Native.RoundCorners(Handle);
            Invalidate();
            hide.Stop(); hide.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, text, Font, ClientRectangle, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
