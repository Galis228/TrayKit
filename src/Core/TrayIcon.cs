// Иконка в трее с текстом. Картинка перерисовывается только когда текст или цвет
// действительно изменились — Проводник не дёргается лишний раз.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Reflection;
using System.Windows.Forms;

namespace TrayKit
{
    class TrayIcon : IDisposable
    {
        readonly NotifyIcon ni;
        string key, tip;
        public Action Click;        // левый клик; null — открыть панель
        public readonly string Key, Name;   // Key == null — служебная иконка, её нельзя скрыть

        // Пользователь может скрыть любую иконку (настройка Icon.<Key>).
        public bool Allowed { get { return Key == null || Cfg.GetBool("Icon." + Key, true); } }

        public TrayIcon(string key = null, string name = null)
        {
            Key = key; Name = name;
            ni = new NotifyIcon { ContextMenuStrip = App.Menu };
            ni.MouseClick += (o, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                if (Click != null) Click();
                else if (Cfg.Get("General.LeftClick", "panel") == "menu") App.ShowMenu(ni);
                else FlyoutForm.Toggle();
            };
        }

        public bool Visible
        {
            get { return ni.Visible; }
            set { if (ni.Visible != value) ni.Visible = value; }
        }

        public void Set(string text, Color color, string tooltip, string font = null)
        {
            SetLines(new[] { text }, new[] { color }, tooltip, font);
        }

        public void Set2(string top, Color c1, string bottom, Color c2, string tooltip)
        {
            SetLines(new[] { top, bottom }, new[] { c1, c2 }, tooltip, null);
        }

        void SetLines(string[] lines, Color[] colors, string tooltip, string font)
        {
            if (!Allowed) { Visible = false; return; }
            string k = App.StyleVersion + "|" + font + "|" + string.Join("\n", lines);
            foreach (var c in colors) k += "|" + c.ToArgb();
            if (k != key)
            {
                key = k;
                Icon old = ni.Icon;
                ni.Icon = IconPainter.Make(lines, colors, font);
                if (old != null) { old.Dispose(); }
            }
            SetTip(tooltip);
            Visible = true;
        }

        void SetTip(string text)
        {
            text = text ?? "";
            if (text == tip) return;
            tip = text;
            // NotifyIcon.Text ограничен 63 символами, хотя Windows допускает 127.
            if (text.Length > 127) text = text.Substring(0, 127);
            try
            {
                var t = typeof(NotifyIcon);
                t.GetField("text", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ni, text);
                if ((bool)t.GetField("added", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(ni))
                    t.GetMethod("UpdateIcon", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(ni, new object[] { true });
            }
            catch { ni.Text = text.Length > 63 ? text.Substring(0, 63) : text; }
        }

        public void Balloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
        {
            try { ni.ShowBalloonTip(5000, title, text, icon); } catch { }
        }

        public void Dispose()
        {
            ni.Visible = false;
            if (ni.Icon != null) ni.Icon.Dispose();
            ni.Dispose();
        }
    }

    static class IconPainter
    {
        public static Icon Make(string[] lines, Color[] colors, string fontOverride)
        {
            Size sz = SystemInformation.SmallIconSize;
            int w = sz.Width, h = sz.Height;
            bool transparent = Cfg.GetBool("General.TransparentBack", true);
            Color back = Cfg.GetColor("General.BackColor", Color.FromArgb(0x20, 0x20, 0x20));
            string fontName = fontOverride ?? Cfg.Get("General.Font", "Segoe UI");
            FontStyle style = fontOverride == null ? FontStyle.Bold : FontStyle.Regular;

            using (var bmp = new Bitmap(w, h))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(transparent ? Color.Transparent : back);

                int n = lines.Length;
                float lineH = (float)h / n;
                for (int i = 0; i < n; i++)
                {
                    if (string.IsNullOrEmpty(lines[i])) continue;
                    var area = new RectangleF(0, i * lineH + (n > 1 ? 0.5f : 0), w, lineH - (n > 1 ? 1f : 0));
                    Draw(g, lines[i], colors[Math.Min(i, colors.Length - 1)], fontName, style, area);
                }

                IntPtr hIcon = bmp.GetHicon();
                Icon ic = (Icon)Icon.FromHandle(hIcon).Clone();
                Native.DestroyIcon(hIcon);
                return ic;
            }
        }

        // Текст масштабируется так, чтобы занять всю отведённую область.
        static void Draw(Graphics g, string text, Color color, string fontName, FontStyle style, RectangleF area)
        {
            using (var path = new GraphicsPath())
            {
                FontFamily ff;
                try { ff = new FontFamily(fontName); } catch { ff = new FontFamily(GenericFontFamilies.SansSerif); }
                if (!ff.IsStyleAvailable(style)) style = FontStyle.Regular;
                using (ff)
                    path.AddString(text, ff, (int)style, 100f, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF b = path.GetBounds();
                if (b.Width <= 0 || b.Height <= 0) return;
                float scale = Math.Min(area.Width / b.Width, area.Height / b.Height);
                using (var m = new Matrix())
                {
                    m.Translate(area.X + area.Width / 2f, area.Y + area.Height / 2f);
                    m.Scale(scale, scale);
                    m.Translate(-(b.X + b.Width / 2f), -(b.Y + b.Height / 2f));
                    path.Transform(m);
                }
                using (var br = new SolidBrush(color)) g.FillPath(br, path);
            }
        }
    }
}
