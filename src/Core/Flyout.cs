// Графическая панель в стиле быстрых настроек Windows 11: показатели, ползунки,
// плитки-переключатели с подменю и анимациями. Рисуется вручную (GDI+), без
// сторонних библиотек. Пока панель закрыта, она не существует и ничего не тратит.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TrayKit
{
    // ------------------------------------------------------------ тема
    class FTheme
    {
        public bool Dark;
        public Color Bg, Card, CardHover, Text, Sub, Accent, AccentHover, AccentText, Border, Track;

        public static FTheme Current()
        {
            bool dark = Ui.Dark;
            Color acc = AccentColor(dark);
            return new FTheme
            {
                Dark = dark,
                Bg = dark ? Color.FromArgb(0x20, 0x20, 0x20) : Color.FromArgb(0xF3, 0xF3, 0xF3),
                Card = dark ? Color.FromArgb(0x2D, 0x2D, 0x2D) : Color.FromArgb(0xFF, 0xFF, 0xFF),
                CardHover = dark ? Color.FromArgb(0x3A, 0x3A, 0x3A) : Color.FromArgb(0xEA, 0xEA, 0xEA),
                Text = dark ? Color.FromArgb(0xF2, 0xF2, 0xF2) : Color.FromArgb(0x1A, 0x1A, 0x1A),
                Sub = dark ? Color.FromArgb(0xA8, 0xA8, 0xA8) : Color.FromArgb(0x60, 0x60, 0x60),
                Accent = acc,
                AccentHover = Mix(acc, dark ? Color.White : Color.Black, 0.12f),
                AccentText = dark ? Color.Black : Color.White,
                Border = dark ? Color.FromArgb(0x40, 0x40, 0x40) : Color.FromArgb(0xD8, 0xD8, 0xD8),
                Track = dark ? Color.FromArgb(0x55, 0x55, 0x55) : Color.FromArgb(0xC4, 0xC4, 0xC4),
            };
        }

        // Акцентный цвет Windows (в тёмной теме — светлее, как в самой Windows 11).
        static Color AccentColor(bool dark)
        {
            Color c = dark ? Color.FromArgb(0x4C, 0xC2, 0xFF) : Color.FromArgb(0x00, 0x5F, 0xB8);
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    object v = k == null ? null : k.GetValue("AccentColor");
                    if (v is int)
                    {
                        int abgr = (int)v;
                        c = Color.FromArgb(abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
                        if (dark) c = Mix(c, Color.White, 0.35f);
                    }
                }
            }
            catch { }
            return c;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }

    // Шрифты и геометрия для текущего масштаба экрана.
    class FStyle : IDisposable
    {
        public float S;
        public Font Title, Normal, Small, Big, Glyph, GlyphSmall;
        public static string IconFont;

        public FStyle(float s)
        {
            S = s;
            if (IconFont == null)
            {
                IconFont = "Segoe MDL2 Assets";
                using (var fc = new InstalledFontCollection())
                    if (fc.Families.Any(f => f.Name == "Segoe Fluent Icons")) IconFont = "Segoe Fluent Icons";
            }
            Title = new Font("Segoe UI Semibold", 10.5f);
            Normal = new Font("Segoe UI", 9f);
            Small = new Font("Segoe UI", 8f);
            Big = new Font("Segoe UI Semibold", 15f);
            Glyph = new Font(IconFont, 12f);
            GlyphSmall = new Font(IconFont, 9f);
        }

        public int P(float px) { return (int)Math.Round(px * S); }

        public void Dispose()
        {
            foreach (var f in new[] { Title, Normal, Small, Big, Glyph, GlyphSmall }) f.Dispose();
        }
    }

    static class Gfx
    {
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Rectangle r, float rad, Color c)
        {
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void Text(Graphics g, string t, Font f, Rectangle r, Color c, TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, t, f, r, c, flags | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        public const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
        public const TextFormatFlags Right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
    }

    // ------------------------------------------------------------ элементы
    abstract class FNode
    {
        public string Key;
        public Rectangle R;
        public int Section = 3;          // порядок на главной странице: 0 — показатели, 1 — ползунки, 2 — плитки
        public virtual int Columns { get { return 1; } }   // >1 — элемент в сетке
        public float Hover, On;           // анимируемые значения 0..1
        public bool HoverTarget;
        public virtual float OnTarget { get { return 0; } }
        public virtual bool Interactive { get { return false; } }
        public abstract int Height(FStyle st);
        public abstract void Paint(Graphics g, FTheme t, FStyle st);
        public virtual void Click(Point p, FlyoutForm f) { }
        public virtual bool Drag(Point p, FlyoutForm f, bool start) { return false; }
        public virtual void Wheel(int delta, FlyoutForm f) { }
    }

    // Шапка страницы: заголовок и кнопки (настройки/выход или «назад»).
    class FBar : FNode
    {
        public string Title;
        public bool Sub;
        Rectangle b1, b2;
        public int HoverBtn;   // 0 — нет, 1 — b1, 2 — b2
        public override bool Interactive { get { return true; } }
        public override int Height(FStyle st) { return st.P(40); }

        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            int bs = st.P(32);
            if (Sub)
            {
                b1 = new Rectangle(R.X, R.Y + (R.Height - bs) / 2, bs, bs);
                if (HoverBtn == 1) Gfx.Fill(g, b1, st.P(6), t.CardHover);
                Gfx.Text(g, "", st.GlyphSmall, b1, t.Text, Gfx.Center);
                Gfx.Text(g, Title, st.Title, new Rectangle(b1.Right + st.P(6), R.Y, R.Width - bs, R.Height), t.Text, Gfx.Left);
            }
            else
            {
                Gfx.Text(g, Title, st.Title, new Rectangle(R.X + st.P(4), R.Y, R.Width / 2, R.Height), t.Text, Gfx.Left);
                b2 = new Rectangle(R.Right - bs, R.Y + (R.Height - bs) / 2, bs, bs);
                b1 = new Rectangle(b2.X - bs - st.P(4), b2.Y, bs, bs);
                if (HoverBtn == 1) Gfx.Fill(g, b1, st.P(6), t.CardHover);
                if (HoverBtn == 2) Gfx.Fill(g, b2, st.P(6), t.CardHover);
                Gfx.Text(g, "", st.GlyphSmall, b1, t.Text, Gfx.Center);
                Gfx.Text(g, "", st.GlyphSmall, b2, t.Text, Gfx.Center);
            }
        }

        public int Hit(Point p) { return b1.Contains(p) ? 1 : b2.Contains(p) ? 2 : 0; }

        public override void Click(Point p, FlyoutForm f)
        {
            int h = Hit(p);
            if (Sub && h == 1) f.Back();
            else if (!Sub && h == 1) f.CloseThen(() => App.OpenSettings(null));
            else if (!Sub && h == 2) f.CloseThen(App.Exit);
        }
    }

    // Показатель: подпись, крупное значение, вторая строка.
    class FStat : FNode
    {
        public string Label, Value, Sub;
        public Color Color;
        public Action Action;
        public override int Columns { get { return 3; } }
        public override bool Interactive { get { return Action != null; } }
        public override int Height(FStyle st) { return st.P(66); }

        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            Gfx.Fill(g, R, st.P(8), FTheme.Mix(t.Card, t.CardHover, Hover));
            int pad = st.P(10);
            var inner = new Rectangle(R.X + pad, R.Y + st.P(6), R.Width - pad * 2, R.Height - st.P(12));
            Gfx.Text(g, Label, st.Small, new Rectangle(inner.X, inner.Y, inner.Width, st.P(16)), t.Sub, Gfx.Left);
            Gfx.Text(g, Value, st.Big, new Rectangle(inner.X - st.P(1), inner.Y + st.P(14), inner.Width, st.P(28)), Color, Gfx.Left);
            if (!string.IsNullOrEmpty(Sub))
                Gfx.Text(g, Sub, st.Small, new Rectangle(inner.X, inner.Bottom - st.P(14), inner.Width, st.P(14)), t.Sub, Gfx.Left);
        }

        public override void Click(Point p, FlyoutForm f) { if (Action != null) f.Run(Action, true); }
    }

    // Плитка-переключатель. Если есть подменю — справа стрелка, которая его открывает.
    class FTile : FNode
    {
        public string Glyph, Title, Sub;
        public bool IsOn;
        public Action Toggle;
        public Action<FPage> Page;
        public bool CloseAfter;
        public float ChevHover;
        public override int Columns { get { return 3; } }
        public override bool Interactive { get { return true; } }
        public override float OnTarget { get { return IsOn ? 1 : 0; } }
        public override int Height(FStyle st) { return st.P(78); }

        // Зона стрелки — правая полоса во всю высоту: нажатие на неё открывает подробности,
        // на остальную плитку — включает/выключает.
        Rectangle Chevron(FStyle st) { return new Rectangle(R.Right - st.P(34), R.Y, st.P(34), R.Height); }
        bool Split { get { return Page != null && Toggle != null; } }

        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            Color off = FTheme.Mix(t.Card, t.CardHover, Hover);
            Color on = FTheme.Mix(t.Accent, t.AccentHover, Hover);
            Gfx.Fill(g, R, st.P(8), FTheme.Mix(off, on, On));
            Color fg = FTheme.Mix(t.Text, t.AccentText, On);
            Color sub = FTheme.Mix(t.Sub, FTheme.Mix(t.AccentText, t.Accent, 0.3f), On);
            int pad = st.P(10);
            Gfx.Text(g, Glyph, st.Glyph, new Rectangle(R.X + pad, R.Y + st.P(10), st.P(22), st.P(22)), fg, Gfx.Center);
            int textW = R.Width - pad * 2;
            if (Page != null)
            {
                var ch = Chevron(st);
                if (Split)
                {
                    // Разделитель и своя подсветка у зоны стрелки — видно, что это отдельная кнопка.
                    using (var pen = new Pen(Color.FromArgb(50, fg))) g.DrawLine(pen, ch.X, R.Y + st.P(12), ch.X, R.Bottom - st.P(12));
                    if (ChevHover > 0.01f) Gfx.Fill(g, new Rectangle(ch.X + st.P(2), R.Y + st.P(4), ch.Width - st.P(6), R.Height - st.P(8)), st.P(6), Color.FromArgb((int)(45 * ChevHover), fg));
                    textW = ch.X - R.X - pad - st.P(2);
                }
                Gfx.Text(g, "\uE76C", st.GlyphSmall, new Rectangle(ch.X, R.Y, ch.Width - st.P(2), R.Height), fg, Gfx.Center);
            }
            // Длинное название (рядом со стрелкой) — мельче, но целиком, без «…».
            Font tf = TextRenderer.MeasureText(g, Title, st.Normal, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width > textW ? st.Small : st.Normal;
            Gfx.Text(g, Title, tf, new Rectangle(R.X + pad, R.Bottom - st.P(38), textW, st.P(18)), fg, Gfx.Left);
            if (!string.IsNullOrEmpty(Sub))
                Gfx.Text(g, Sub, st.Small, new Rectangle(R.X + pad, R.Bottom - st.P(21), textW, st.P(16)), sub, Gfx.Left);
        }

        public bool OnChevron(Point p, FStyle st) { return Page != null && Chevron(st).Contains(p); }

        public override void Click(Point p, FlyoutForm f)
        {
            if (Page != null && (Toggle == null || OnChevron(p, f.St))) f.Navigate(Title, Page);
            else if (Toggle != null) f.Run(Toggle, CloseAfter);
        }
    }

    // Ползунок (яркость и т.п.).
    class FSlider : FNode
    {
        public string Glyph, Label;
        public int Min, Max, Value;
        public Action<int> Changed;
        public Func<int, string> Format;   // текст значения справа (по умолчанию — число)
        Rectangle track;
        public override bool Interactive { get { return true; } }
        public override int Height(FStyle st) { return st.P(Label == null ? 44 : 60); }

        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            int top = R.Y;
            if (Label != null)
            {
                Gfx.Text(g, Label, st.Small, new Rectangle(R.X + st.P(4), R.Y, R.Width, st.P(18)), t.Sub, Gfx.Left);
                top += st.P(16);
            }
            var row = new Rectangle(R.X, top, R.Width, R.Bottom - top);
            Gfx.Text(g, Glyph, st.Glyph, new Rectangle(row.X, row.Y, st.P(32), row.Height), t.Text, Gfx.Center);
            int vw = st.P(Format != null ? 84 : 36);
            Gfx.Text(g, Format != null ? Format(Value) : Value.ToString(), st.Normal, new Rectangle(row.Right - vw, row.Y, vw, row.Height), t.Text, Gfx.Right);
            int th = st.P(4);
            track = new Rectangle(row.X + st.P(42), row.Y + row.Height / 2 - th / 2, row.Width - st.P(42) - vw - st.P(12), th);
            float frac = Max > Min ? (float)(Value - Min) / (Max - Min) : 0;
            Gfx.Fill(g, track, th / 2f, t.Track);
            Gfx.Fill(g, new Rectangle(track.X, track.Y, (int)(track.Width * frac), th), th / 2f, t.Accent);
            float cx = track.X + track.Width * frac, cy = track.Y + th / 2f;
            float outer = st.P(10), innerR = st.P(5) + st.P(2) * Hover;
            using (var b = new SolidBrush(t.Dark ? Color.FromArgb(0x45, 0x45, 0x45) : Color.White)) g.FillEllipse(b, cx - outer, cy - outer, outer * 2, outer * 2);
            using (var p = new Pen(t.Border)) g.DrawEllipse(p, cx - outer, cy - outer, outer * 2, outer * 2);
            using (var b = new SolidBrush(t.Accent)) g.FillEllipse(b, cx - innerR, cy - innerR, innerR * 2, innerR * 2);
        }

        public override bool Drag(Point p, FlyoutForm f, bool start)
        {
            if (start && !new Rectangle(track.X - f.St.P(12), R.Y, track.Width + f.St.P(24), R.Height).Contains(p)) return false;
            float frac = Math.Max(0, Math.Min(1, (float)(p.X - track.X) / Math.Max(1, track.Width)));
            Set((int)Math.Round(Min + frac * (Max - Min)));
            return true;
        }

        public override void Wheel(int delta, FlyoutForm f) { Set(Value + Math.Sign(delta) * Math.Max(1, (Max - Min) / 20)); }

        void Set(int v)
        {
            v = Math.Max(Min, Math.Min(Max, v));
            if (v == Value) return;
            Value = v;
            try { Changed(v); } catch (Exception ex) { Log.Write("Slider", ex); }
        }
    }

    // Переключатель из нескольких вариантов в одну строку (как сегменты в настройках Windows 11).
    class FSeg : FNode
    {
        public string Label;
        public string[] Options;
        public int Selected;
        public Action<int> Changed;
        Rectangle box;
        public override bool Interactive { get { return true; } }
        public override int Height(FStyle st) { return st.P(Label == null ? 40 : 58); }

        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            int top = R.Y;
            if (Label != null)
            {
                Gfx.Text(g, Label, st.Small, new Rectangle(R.X + st.P(4), R.Y, R.Width, st.P(18)), t.Sub, Gfx.Left);
                top += st.P(20);
            }
            box = new Rectangle(R.X, top, R.Width, st.P(34));
            Gfx.Fill(g, box, st.P(6), t.Card);
            int n = Options.Length;
            for (int i = 0; i < n; i++)
            {
                int x0 = box.X + box.Width * i / n, x1 = box.X + box.Width * (i + 1) / n;
                var cell = new Rectangle(x0 + st.P(3), box.Y + st.P(3), x1 - x0 - st.P(6), box.Height - st.P(6));
                bool sel = i == Selected;
                if (sel) Gfx.Fill(g, cell, st.P(4), t.Accent);
                Gfx.Text(g, Options[i], st.Small, cell, sel ? t.AccentText : t.Text, Gfx.Center);
            }
        }

        public override void Click(Point p, FlyoutForm f)
        {
            if (box.Width <= 0 || !box.Contains(p)) return;
            int i = (p.X - box.X) * Options.Length / box.Width;
            if (i < 0 || i >= Options.Length || i == Selected) return;
            Selected = i;
            f.Run(() => Changed(i), false);
        }
    }

    // Строка подменю: пункт с отметкой, цветом или значением справа.
    class FItem : FNode
    {
        public string Text, Glyph, Right;
        public bool Checked, CloseAfter, Disabled;
        public Color? Swatch;
        public Action Action;
        public Action<FPage> Page;   // пункт открывает вложенную страницу
        public override bool Interactive { get { return (Action != null || Page != null) && !Disabled; } }
        public override float OnTarget { get { return Checked ? 1 : 0; } }
        public override int Height(FStyle st) { return st.P(40); }

        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            if (Hover > 0.01f) Gfx.Fill(g, R, st.P(6), FTheme.Mix(t.Bg, t.CardHover, Hover));
            int x = R.X + st.P(14);
            // Индикатор выбора — полоска акцентного цвета слева (как в меню Windows 11).
            if (On > 0.01f)
            {
                int h = (int)(st.P(16) * On);
                Gfx.Fill(g, new Rectangle(R.X + st.P(2), R.Y + (R.Height - h) / 2, st.P(3), h), st.P(1.5f), t.Accent);
            }
            if (Swatch.HasValue)
            {
                var c = new Rectangle(x + st.P(2), R.Y + (R.Height - st.P(16)) / 2, st.P(16), st.P(16));
                using (var b = new SolidBrush(Swatch.Value)) { g.FillEllipse(b, c); }
                using (var p = new Pen(t.Border)) g.DrawEllipse(p, c);
                x += st.P(28);
            }
            else if (Glyph != null)
            {
                Gfx.Text(g, Glyph, st.GlyphSmall, new Rectangle(x, R.Y, st.P(20), R.Height), Disabled ? t.Sub : t.Text, Gfx.Center);
                x += st.P(28);
            }
            int rw = Right != null ? st.P(110) : 0;
            Gfx.Text(g, Text, st.Normal, new Rectangle(x, R.Y, R.Right - x - rw - st.P(8), R.Height), Disabled ? t.Sub : t.Text, Gfx.Left);
            if (Right != null) Gfx.Text(g, Right, st.Small, new Rectangle(R.Right - rw - st.P(8), R.Y, rw, R.Height), t.Sub, Gfx.Right);
            if (Checked) Gfx.Text(g, "", st.GlyphSmall, new Rectangle(R.Right - st.P(30), R.Y, st.P(22), R.Height), t.Accent, Gfx.Center);
        }

        public override void Click(Point p, FlyoutForm f)
        {
            if (!Interactive) return;
            if (Page != null) f.Navigate(Text, Page);
            else f.Run(Action, CloseAfter);
        }
    }

    // Схема клавиатуры OMEN 16 (как в KeyLight): клавиши окрашены цветом своей зоны, щелчок выбирает зону.
    // Зоны BIOS: 0 — справа, 1 — центр, 2 — слева, 3 — WASD.
    class FKeys : FNode
    {
        public Color[] Zones;
        public int Selected = -1;          // -1 — вся клавиатура
        public Action<int> Changed;
        public static readonly string[] ZoneNames = { "Справа", "Центр", "Слева", "WASD" };

        struct Key { public string L; public int Row; public float X, W; public int Zone; public RectangleF R; }

        static readonly string[][] RowKeys = {
            new[] { "esc", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "prt", "del" },
            new[] { "`", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "⌫" },
            new[] { "tab", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "\\" },
            new[] { "caps", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "enter" },
            new[] { "shift", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "shift", "▲" },
            new[] { "ctrl", "fn", "⊞", "alt", "", "alt", "ctrl", "◀", "▼", "▶" },
        };
        static readonly float[][] RowWidths = {
            new float[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 },
            new float[] { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2 },
            new float[] { 1.5f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5f },
            new float[] { 1.75f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.25f },
            new float[] { 2.25f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.75f, 1 },
            new float[] { 1.25f, 1, 1, 1.25f, 5.5f, 1, 1, 1, 1, 1 },
        };
        static Key[] layout;
        static Key[] Layout()
        {
            if (layout != null) return layout;
            var l = new List<Key>();
            for (int r = 0; r < RowKeys.Length; r++)
            {
                float x = 0;
                for (int i = 0; i < RowKeys[r].Length; i++)
                {
                    var k = new Key { L = RowKeys[r][i], Row = r, X = x, W = RowWidths[r][i] };
                    float c = x + k.W / 2;
                    k.Zone = (k.L == "W" || k.L == "A" || k.L == "S" || k.L == "D") ? 3 : c < 5.6f ? 2 : c < 10.6f ? 1 : 0;
                    l.Add(k); x += k.W;
                }
            }
            return layout = l.ToArray();
        }

        Key[] keys;
        Rectangle board;
        Rectangle[] chips = new Rectangle[5];
        Font keyFont;
        float keyFontSize;
        public override bool Interactive { get { return true; } }
        public override int Height(FStyle st) { return st.P(178); }

        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            keys = (Key[])Layout().Clone();
            board = new Rectangle(R.X, R.Y + st.P(2), R.Width, st.P(130));
            Gfx.Fill(g, board, st.P(8), t.Card);
            float pad = st.P(8), gap = Math.Max(2, st.P(3));
            float u = (board.Width - pad * 2) / 15f;
            float kh = (board.Height - pad * 2 - gap * 5) / 6f;
            if (keyFont == null || keyFontSize != st.S) { keyFont = new Font("Segoe UI", 5.5f); keyFontSize = st.S; }
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Color dark = t.Dark ? Color.FromArgb(0x18, 0x18, 0x1C) : Color.FromArgb(0x48, 0x48, 0x50);
            for (int i = 0; i < keys.Length; i++)
            {
                var k = keys[i];
                k.R = new RectangleF(board.X + pad + k.X * u + gap / 2, board.Y + pad + k.Row * (kh + gap), k.W * u - gap, kh);
                keys[i] = k;
                bool sel = Selected < 0 || Selected == k.Zone;
                Color c = Zones[k.Zone];
                Color fill = FTheme.Mix(dark, c, sel ? 0.8f : 0.25f);
                using (var path = Gfx.Round(k.R, st.P(2.5f))) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (k.L.Length > 0 && kh >= st.P(12))
                {
                    int lum = (fill.R * 3 + fill.G * 6 + fill.B) / 10;
                    var tc = Color.FromArgb(sel ? 200 : 110, lum > 140 ? Color.Black : Color.White);
                    TextRenderer.DrawText(g, k.L, keyFont, Rectangle.Round(k.R), tc, Gfx.Center | TextFormatFlags.NoPadding);
                }
            }
            if (Selected < 0)
                using (var path = Gfx.Round(board, st.P(8))) using (var pen = new Pen(t.Accent, st.P(2))) g.DrawPath(pen, path);
            // Кнопки зон под схемой: «Все» и четыре зоны в порядке слева направо.
            int[] order = { -1, 2, 3, 1, 0 };
            int cy = board.Bottom + st.P(10), ch = st.P(30), cg = st.P(6);
            int cw = (R.Width - cg * 4) / 5;
            for (int i = 0; i < 5; i++)
            {
                int z = order[i];
                var r = new Rectangle(R.X + i * (cw + cg), cy, cw, ch);
                chips[i] = r;
                bool sel = Selected == z;
                Gfx.Fill(g, r, st.P(6), sel ? t.Accent : t.Card);
                int x = r.X + st.P(8);
                if (z >= 0)
                {
                    var dot = new Rectangle(x, r.Y + (ch - st.P(10)) / 2, st.P(10), st.P(10));
                    using (var b = new SolidBrush(Zones[z])) g.FillEllipse(b, dot);
                    using (var pn = new Pen(sel ? t.AccentText : t.Border)) g.DrawEllipse(pn, dot);
                    x += st.P(14);
                }
                Gfx.Text(g, z < 0 ? "Все" : ZoneNames[z], st.Small, new Rectangle(x, r.Y, r.Right - x - st.P(2), ch), sel ? t.AccentText : t.Text, z < 0 ? Gfx.Center : Gfx.Left);
            }
            g.SmoothingMode = old;
        }

        public override void Click(Point p, FlyoutForm f)
        {
            int[] order = { -1, 2, 3, 1, 0 };
            int v = -2;
            for (int i = 0; i < 5; i++) if (chips[i].Contains(p)) v = order[i];
            if (v == -2 && keys != null)
                foreach (var k in keys) if (k.R.Contains(p)) { v = Selected == k.Zone ? -1 : k.Zone; break; }
            if (v == -2 || v == Selected) return;
            Selected = v;
            f.Run(() => Changed(v), false);
        }
    }

    // Ряд цветных кружков (готовые цвета) и кнопка «+» для своего цвета.
    class FSwatches : FNode
    {
        public Color[] Colors;
        public int Selected = -1;
        public Action<int> Changed;
        public Action Custom;
        int cell, hot = -1;
        public override bool Interactive { get { return true; } }
        public override int Height(FStyle st) { return st.P(44); }

        int Count { get { return Colors.Length + (Custom != null ? 1 : 0); } }

        Rectangle Dot(int i, FStyle st)
        {
            cell = R.Width / Count;
            int d = Math.Min(st.P(26), cell - st.P(4));
            return new Rectangle(R.X + cell * i + (cell - d) / 2, R.Y + (R.Height - d) / 2, d, d);
        }

        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            for (int i = 0; i < Count; i++)
            {
                var r = Dot(i, st);
                if (i < Colors.Length)
                {
                    using (var b = new SolidBrush(Colors[i])) g.FillEllipse(b, r);
                    using (var p = new Pen(t.Border)) g.DrawEllipse(p, r);
                    if (i == Selected)
                    {
                        var o = Rectangle.Inflate(r, st.P(3), st.P(3));
                        using (var p = new Pen(t.Accent, st.P(2))) g.DrawEllipse(p, o);
                    }
                }
                else
                {
                    using (var b = new SolidBrush(Hover > 0.01f ? t.CardHover : t.Card)) g.FillEllipse(b, r);
                    using (var p = new Pen(t.Border)) g.DrawEllipse(p, r);
                    Gfx.Text(g, "", st.GlyphSmall, r, t.Text, Gfx.Center);
                }
            }
            g.SmoothingMode = old;
        }

        public override void Click(Point p, FlyoutForm f)
        {
            if (cell <= 0) return;
            int i = (p.X - R.X) / cell;
            if (i < 0 || i >= Count) return;
            if (i >= Colors.Length) { f.Run(Custom, true); return; }
            Selected = i;
            f.Run(() => Changed(i), false);
        }
    }

    class FHeader : FNode
    {
        public string Text;
        public override int Height(FStyle st) { return st.P(30); }
        public override void Paint(Graphics g, FTheme t, FStyle st)
        {
            Gfx.Text(g, Text, st.Small, new Rectangle(R.X + st.P(8), R.Y + st.P(8), R.Width, R.Height - st.P(8)), t.Sub, Gfx.Left);
        }
    }

    // ------------------------------------------------------------ страница и её построитель
    class FPage
    {
        public bool Fresh;   // первое построение после открытия: модули могут обновить кэш (опрос BIOS, устройств)
        public readonly List<FNode> Nodes = new List<FNode>();
        int seq;

        T Add<T>(T n, string key) where T : FNode
        {
            n.Key = key + "#" + (seq++);
            Nodes.Add(n);
            return n;
        }

        public FStat Stat(string label, string value, Color color, string sub = null, Action click = null)
        {
            return Add(new FStat { Label = label, Value = value, Color = color, Sub = sub, Action = click, Section = 0 }, "stat:" + label);
        }

        public FSlider Slider(string glyph, string label, int min, int max, int value, Action<int> changed)
        {
            return Add(new FSlider { Glyph = glyph, Label = label, Min = min, Max = max, Value = value, Changed = changed, Section = 1 }, "slider:" + label + glyph);
        }

        public FTile Tile(string glyph, string title, string sub, bool on, Action toggle, Action<FPage> page = null)
        {
            return Add(new FTile { Glyph = glyph, Title = title, Sub = sub, IsOn = on, Toggle = toggle, Page = page, Section = 2 }, "tile:" + title);
        }

        public FItem Item(string text, Action click, bool check = false, string glyph = null, string right = null)
        {
            return Add(new FItem { Text = text, Action = click, Checked = check, Glyph = glyph, Right = right }, "item:" + text);
        }

        public FSeg Seg(string label, string[] options, int selected, Action<int> changed)
        {
            return Add(new FSeg { Label = label, Options = options, Selected = selected, Changed = changed }, "seg:" + label);
        }

        public FItem Sub(string text, Action<FPage> page, string glyph = null, string right = null)
        {
            return Add(new FItem { Text = text, Page = page, Glyph = glyph, Right = (right != null ? right + "  " : "") + "\u203A" }, "sub:" + text);
        }

        public FItem Info(string text, string glyph = null)
        {
            return Add(new FItem { Text = text, Glyph = glyph, Disabled = true }, "info:" + text);
        }

        public void Header(string text) { Add(new FHeader { Text = text }, "hdr:" + text); }

        public FKeys Keys(Color[] zones, int selected, Action<int> changed)
        {
            return Add(new FKeys { Zones = zones, Selected = selected, Changed = changed }, "keys");
        }

        public FSwatches Swatches(Color[] colors, int selected, Action<int> changed, Action custom = null)
        {
            return Add(new FSwatches { Colors = colors, Selected = selected, Changed = changed, Custom = custom }, "swatches");
        }
    }

    // ------------------------------------------------------------ окно панели
    class FlyoutForm : Form
    {
        static FlyoutForm inst;
        static DateTime closedAt;

        public FStyle St;
        FTheme theme;
        FPage page, oldPage;
        readonly List<KeyValuePair<string, Action<FPage>>> stack = new List<KeyValuePair<string, Action<FPage>>>();
        readonly Dictionary<string, float[]> anim = new Dictionary<string, float[]>();
        readonly Timer animTimer = new Timer { Interval = 15 };
        readonly Timer refresh = new Timer { Interval = 1000 };
        DateTime openStart, closeStart, transStart;
        bool closing, fresh = true;
        int transDir;          // +1 — вперёд (в подменю), -1 — назад
        float curH, targetH;
        int bottom, baseLeft;
        FNode hover, dragging;
        Point mouse = new Point(-1, -1);

        const int OpenMs = 200, CloseMs = 120, TransMs = 230;

        public static void Toggle()
        {
            if (inst != null && !inst.IsDisposed && inst.Visible && !inst.closing) { inst.BeginClose(); return; }
            // Клик по иконке сначала отнимает фокус у панели (она закрывается) — не открываем её тут же снова.
            if ((DateTime.Now - closedAt).TotalMilliseconds < 350) return;
            try
            {
                inst = new FlyoutForm();
                inst.Open();
            }
            catch (Exception ex)
            {
                // Панель не должна молча не открываться: пишем причину в журнал и показываем её.
                Log.Write("Flyout.Open", ex);
                Osd.Show("Панель не открылась: " + ex.Message);
                try { if (inst != null) inst.Dispose(); } catch { }
                inst = null;
            }
        }

        public static void RefreshIfOpen() { if (inst != null && !inst.IsDisposed && inst.Visible && !inst.closing && inst.dragging == null) inst.Rebuild(); }

        public static void CloseIfOpen() { if (inst != null && !inst.IsDisposed) inst.BeginClose(); }

        FlyoutForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            float s;
            using (var g = CreateGraphics()) s = g.DpiX / 96f;
            St = new FStyle(s);
            theme = FTheme.Current();
            BackColor = theme.Bg;

            animTimer.Tick += (o, e) => Animate();
            refresh.Tick += (o, e) => { if (stack.Count == 0 && dragging == null && !closing) Rebuild(); };
            Deactivate += (o, e) => BeginClose();
            KeyDown += (o, e) =>
            {
                if (e.KeyCode == Keys.Escape) { if (stack.Count > 0) Back(); else BeginClose(); }
                if (e.KeyCode == Keys.Back && stack.Count > 0) Back();
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80;            // WS_EX_TOOLWINDOW — нет в Alt+Tab
                cp.ExStyle |= 0x80000;         // WS_EX_LAYERED — прозрачность задаём сами, без пересоздания стиля
                cp.ClassStyle |= 0x20000;      // CS_DROPSHADOW — тень (Windows 10)
                cp.ClassStyle &= ~0x8;         // без CS_DBLCLKS: быстрые повторные нажатия — обычные клики
                return cp;
            }
        }

        int W { get { return St.P(372); } }

        // Прозрачность через SetLayeredWindowAttributes. Свойство Opacity у WinForms при переходе
        // через 1.0 снимает и снова ставит WS_EX_LAYERED — окно перерисовывается целиком и дёргается.
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        float alpha = -1;
        float Alpha
        {
            get { return alpha; }
            set
            {
                value = Math.Max(0, Math.Min(1, value));
                if (Math.Abs(value - alpha) < 0.002f || !IsHandleCreated) return;
                alpha = value;
                try { SetLayeredWindowAttributes(Handle, 0, (byte)(value * 255), 2 /*LWA_ALPHA*/); }
                catch (EntryPointNotFoundException) { Opacity = value; }   // не Windows (тесты под Mono)
            }
        }

        void Open()
        {
            page = Build();
            curH = targetH = page.Nodes.Count == 0 ? St.P(100) : page.Nodes.Max(n => n.R.Bottom) + St.P(14);
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            bottom = wa.Bottom - St.P(12);
            baseLeft = wa.Right - W - St.P(12);
            Bounds = new Rectangle(baseLeft, bottom - (int)curH + St.P(18), W, (int)curH);
            if (!IsHandleCreated) CreateHandle();   // окно уже создано в конструкторе (CreateGraphics)
            Alpha = 0;
            Show();
            Native.RoundCorners(Handle);
            Activate();
            openStart = DateTime.Now;
            animTimer.Start();
            refresh.Start();
        }

        public void BeginClose()
        {
            if (closing || IsDisposed) return;
            closing = true;
            closedAt = DateTime.Now;
            refresh.Stop();
            closeStart = DateTime.Now;
            animTimer.Start();
        }

        // ---------------------------------------------- построение страниц
        FPage Build()
        {
            var p = new FPage { Fresh = fresh };
            fresh = false;
            FBar bar;
            if (stack.Count == 0)
            {
                bar = new FBar { Title = "TrayKit", Key = "bar:main", Section = -1 };
                foreach (var m in App.Modules)
                    if (m.Running || m.FlyoutWhenDisabled)
                        try { m.Flyout(p); } catch (Exception ex) { Log.Write(m.Id + ".Flyout", ex); }
                var icons = App.AllIcons().ToList();
                if (icons.Count > 0)
                    p.Tile("\uE8A9", "Иконки", icons.Count(i => i.Allowed) + " из " + icons.Count, false, null, pg =>
                    {
                        pg.Header("Показывать в трее");
                        foreach (var i in App.AllIcons()) { var ii = i; pg.Item(i.Name, () => App.ToggleIcon(ii), i.Allowed); }
                    });
                if (p.Nodes.Count == 0) p.Info("Включите модули в настройках");
                p.Item("Проверить обновления", () => Updater.Check(true), false, "\uE895", Updater.Status.Length > 40 ? "" : Updater.Status);
            }
            else
            {
                var top = stack[stack.Count - 1];
                bar = new FBar { Title = top.Key, Sub = true, Key = "bar:" + top.Key, Section = -1 };
                try { top.Value(p); } catch (Exception ex) { Log.Write("Flyout page " + top.Key, ex); p.Info("Ошибка: " + ex.Message); }
            }
            p.Nodes.Insert(0, bar);
            // Главная страница: стабильная сортировка по секциям — показатели, ползунки, плитки, остальное.
            // На вложенных страницах порядок задаёт модуль (ползунки стоят под своими заголовками).
            var sorted = stack.Count > 0 ? p.Nodes.ToList()
                : p.Nodes.Select((n, i) => new { n, i }).OrderBy(x => x.n.Section).ThenBy(x => x.i).Select(x => x.n).ToList();
            p.Nodes.Clear(); p.Nodes.AddRange(sorted);
            DoLayout(p);
            foreach (var n in p.Nodes)
            {
                float[] a;
                if (anim.TryGetValue(n.Key, out a)) { n.Hover = a[0]; n.On = a[1]; }
                else n.On = n.OnTarget;
            }
            return p;
        }

        void DoLayout(FPage p)
        {
            int pad = St.P(12), gap = St.P(8), x0 = pad, width = W - pad * 2;
            int y = St.P(6);
            int col = 0, cols = 0, rowH = 0, lastSection = int.MinValue;
            foreach (var n in p.Nodes)
            {
                int h = n.Height(St);
                bool grid = n.Columns > 1;
                if (col > 0 && (!grid || n.Columns != cols || n.Section != lastSection)) { y += rowH + gap; col = 0; rowH = 0; }
                if (n.Section != lastSection && lastSection != int.MinValue && lastSection >= 0 && col == 0) y += St.P(4);
                if (grid)
                {
                    cols = n.Columns;
                    int cw = (width - gap * (cols - 1)) / cols;
                    n.R = new Rectangle(x0 + col * (cw + gap), y, cw, h);
                    rowH = Math.Max(rowH, h);
                    if (++col == cols) { y += rowH + gap; col = 0; rowH = 0; }
                }
                else
                {
                    n.R = new Rectangle(x0, y, width, h);
                    y += h + (n is FItem ? St.P(2) : gap);
                }
                lastSection = n.Section;
            }
        }

        void Rebuild()
        {
            string hk = hover != null ? hover.Key : null;
            page = Build();
            hover = hk == null ? null : page.Nodes.FirstOrDefault(n => n.Key == hk);
            SetTargetHeight();
            UpdateHover();
            Invalidate();
        }

        void SetTargetHeight()
        {
            float h = page.Nodes.Max(n => n.R.Bottom) + St.P(14);
            int max = Screen.FromPoint(new Point(Left, bottom - 1)).WorkingArea.Height - St.P(24);
            targetH = Math.Min(h, max);
            animTimer.Start();
        }

        public void Navigate(string title, Action<FPage> builder)
        {
            stack.Add(new KeyValuePair<string, Action<FPage>>(title, builder));
            StartTransition(1);
        }

        public void Back()
        {
            if (stack.Count == 0) return;
            stack.RemoveAt(stack.Count - 1);
            StartTransition(-1);
        }

        void StartTransition(int dir)
        {
            oldPage = page;
            fresh = true;
            page = Build();
            hover = null;
            transDir = dir;
            transStart = DateTime.Now;
            SetTargetHeight();
        }

        // Выполнить действие пункта и обновить страницу (или закрыть панель).
        // Действие выполняется после того, как панель полностью закрылась. Иначе открытое окно
        // (например, настройки) становится «дочерним» для панели и погибает вместе с ней.
        Action after;
        public void CloseThen(Action a)
        {
            after = a;
            BeginClose();
        }

        static void Later(Action a)
        {
            var t = new Timer { Interval = 1 };
            t.Tick += (o, e) =>
            {
                t.Stop(); t.Dispose();
                try { a(); }
                catch (Exception ex) { Log.Write("Flyout action", ex); Osd.Show("Ошибка: " + ex.Message); }
            };
            t.Start();
        }

        public void Run(Action a, bool close)
        {
            if (close) { CloseThen(a); return; }
            try { a(); }
            catch (Exception ex) { Log.Write("Flyout action", ex); Osd.Show("Ошибка: " + ex.Message); }
            if (!close && !IsDisposed) Rebuild();
        }

        // ---------------------------------------------- анимация
        static float Ease(float t) { t = Math.Max(0, Math.Min(1, t)); return 1 - (1 - t) * (1 - t) * (1 - t); }

        void Animate()
        {
            if (IsDisposed) return;
            bool busy = false;
            DateTime now = DateTime.Now;

            if (closing)
            {
                float t = (float)(now - closeStart).TotalMilliseconds / CloseMs;
                if (t >= 1) { animTimer.Stop(); refresh.Stop(); Close(); return; }
                Alpha = 1 - t;
                Top = bottom - (int)curH + (int)(St.P(10) * t);
                return;
            }

            float ot = (float)(now - openStart).TotalMilliseconds / OpenMs;
            float slide = 0;
            if (ot < 1) { busy = true; Alpha = Ease(ot); slide = (1 - Ease(ot)) * St.P(18); }
            else Alpha = 1;

            if (Math.Abs(curH - targetH) > 0.5f) { curH += (targetH - curH) * 0.3f; busy = true; }
            else curH = targetH;
            var nb = new Rectangle(baseLeft, bottom - (int)curH + (int)slide, W, (int)curH);
            if (nb != Bounds) Bounds = nb;

            if (oldPage != null)
            {
                if ((now - transStart).TotalMilliseconds >= TransMs) oldPage = null;
                else busy = true;
            }

            foreach (var n in page.Nodes)
            {
                float th = n.HoverTarget ? 1 : 0;
                if (Math.Abs(n.Hover - th) > 0.01f) { n.Hover += (th - n.Hover) * 0.3f; busy = true; } else n.Hover = th;
                if (Math.Abs(n.On - n.OnTarget) > 0.01f) { n.On += (n.OnTarget - n.On) * 0.25f; busy = true; } else n.On = n.OnTarget;
                var tile = n as FTile;
                if (tile != null)
                {
                    float ct = n.HoverTarget && tile.OnChevron(mouse, St) ? 1 : 0;
                    if (Math.Abs(tile.ChevHover - ct) > 0.01f) { tile.ChevHover += (ct - tile.ChevHover) * 0.3f; busy = true; } else tile.ChevHover = ct;
                }
                anim[n.Key] = new[] { n.Hover, n.On };
            }

            Invalidate();
            if (!busy) animTimer.Stop();
        }

        // ---------------------------------------------- отрисовка
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(theme.Bg);
            if (oldPage != null)
            {
                float t = Ease((float)(DateTime.Now - transStart).TotalMilliseconds / TransMs);
                int w = ClientSize.Width;
                DrawPage(g, oldPage, (int)(-transDir * t * w * 0.35f), 1 - t);
                DrawPage(g, page, (int)(transDir * (1 - t) * w * 0.35f), t);
            }
            else DrawPage(g, page, 0, 1);
            using (var p = new Pen(theme.Border)) g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        }

        void DrawPage(Graphics g, FPage p, int dx, float alpha)
        {
            if (p == null || alpha <= 0.02f) return;
            var state = g.Save();
            g.TranslateTransform(dx, 0);
            foreach (var n in p.Nodes)
                if (n.R.Bottom > 0 && n.R.Top < ClientSize.Height)
                    try { n.Paint(g, theme, St); } catch (Exception ex) { Log.Write("Paint", ex); }
            g.Restore(state);
            // Плавное появление/исчезновение страницы при переходе — полупрозрачной заливкой фона.
            if (alpha < 1)
            {
                var r = new Rectangle(dx, 0, ClientSize.Width, ClientSize.Height);
                using (var b = new SolidBrush(Color.FromArgb((int)(255 * (1 - alpha)), theme.Bg))) g.FillRectangle(b, r);
            }
        }

        // ---------------------------------------------- мышь
        FNode HitNode(Point p)
        {
            foreach (var n in page.Nodes) if (n.Interactive && n.R.Contains(p)) return n;
            return null;
        }

        void UpdateHover()
        {
            var h = dragging ?? HitNode(mouse);
            foreach (var n in page.Nodes)
            {
                n.HoverTarget = n == h;
                var bar = n as FBar;
                if (bar != null) bar.HoverBtn = n == h ? bar.Hit(mouse) : 0;
            }
            hover = h;
            Cursor = h != null ? Cursors.Hand : Cursors.Default;
            animTimer.Start();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            if (dragging != null) { dragging.Drag(e.Location, this, false); Invalidate(); return; }
            UpdateHover();
        }

        protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); UpdateHover(); }

        FNode pressed;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            // Нажатие во время перехода между страницами — сразу заканчиваем анимацию, чтобы клик не пропал.
            if (oldPage != null) { oldPage = null; Invalidate(); }
            mouse = e.Location;
            var n = HitNode(e.Location);
            pressed = n;
            if (n != null && n.Drag(e.Location, this, true)) { dragging = n; Capture = true; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging != null) { dragging = null; Capture = false; UpdateHover(); return; }
            if (e.Button != MouseButtons.Left) return;
            var n = HitNode(e.Location);
            // Страница могла перестроиться (обновление раз в секунду) между нажатием и отпусканием —
            // тогда ищем тот же элемент по ключу.
            if (n == null && pressed != null) n = page.Nodes.FirstOrDefault(x => x.Key == pressed.Key && x.R.Contains(e.Location));
            pressed = null;
            if (n != null) n.Click(e.Location, this);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var n = HitNode(e.Location);
            if (n != null) { n.Wheel(e.Delta, this); Invalidate(); }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            animTimer.Dispose(); refresh.Dispose();
            St.Dispose();
            foreach (var m in App.Modules) if (m.Running) try { m.FlyoutClosed(); } catch { }
            if (inst == this) inst = null;
            base.OnFormClosed(e);
            if (after != null) { var a = after; after = null; Later(a); }
        }
    }
}
