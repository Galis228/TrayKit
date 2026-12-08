// Окно настроек в стиле «Параметров» Windows 11: слева навигация с иконками, справа карточки
// с переключателями, полями и списками. Всё рисуется вручную в цветах темы TrayKit.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TrayKit
{
    // ------------------------------------------------------------ общие цвета, шрифты, масштаб
    static class SUi
    {
        public static FTheme T;
        public static float S = 1;
        public static Font Body, Small, Title, Section, Glyph, GlyphBig, GlyphSmall, Logo;
        public static Color Field, FieldHover, CardBorder;

        public static int P(float v) { return (int)Math.Round(v * S); }

        public static void Init(float scale)
        {
            T = FTheme.Current();
            S = scale;
            string text = "Segoe UI", disp = "Segoe UI Semibold";
            try
            {
                using (var fc = new System.Drawing.Text.InstalledFontCollection())
                {
                    if (fc.Families.Any(f => f.Name == "Segoe UI Variable Text")) text = "Segoe UI Variable Text";
                    if (fc.Families.Any(f => f.Name == "Segoe UI Variable Display Semib")) disp = "Segoe UI Variable Display Semib";
                }
            }
            catch { }
            // Шрифты задаются в пунктах: масштаб экрана Windows учитывает сама.
            Body = new Font(text, 10f);
            Small = new Font(text, 8.5f);
            Section = new Font(disp, 10.5f);
            Title = new Font(disp, 20f);
            Logo = new Font(disp, 8.5f, FontStyle.Bold);
            if (FStyle.IconFont == null) using (new FStyle(1)) { }
            string icons = FStyle.IconFont ?? "Segoe MDL2 Assets";
            Glyph = new Font(icons, 11.5f);
            GlyphBig = new Font(icons, 18f);
            GlyphSmall = new Font(icons, 8f);
            Field = T.Dark ? Color.FromArgb(0x2D, 0x2D, 0x2D) : Color.FromArgb(0xFB, 0xFB, 0xFB);
            FieldHover = T.Dark ? Color.FromArgb(0x35, 0x35, 0x35) : Color.FromArgb(0xF4, 0xF4, 0xF4);
            CardBorder = T.Dark ? Color.FromArgb(0x1C, 0x1C, 0x1C) : Color.FromArgb(0xE5, 0xE5, 0xE5);
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Box(Graphics g, Rectangle r, float rad, Color fill, Color border)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            using (var p = Round(rf, rad))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border.A > 0) using (var pen = new Pen(border)) g.DrawPath(pen, p);
            }
        }

        public const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        public const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        public const TextFormatFlags Wrap = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

        public static int TextHeight(string s, Font f, int width)
        {
            if (string.IsNullOrEmpty(s) || width <= 0) return 0;
            return TextRenderer.MeasureText(s, f, new Size(width, int.MaxValue), Wrap).Height;
        }
    }

    // Базовый элемент: двойная буферизация, плавная подсветка при наведении.
    class SControl : Control
    {
        protected float hover, hoverTarget;
        static Timer anim;
        static readonly List<SControl> animating = new List<SControl>();

        public SControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hoverTarget = 1; Animate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverTarget = 0; Animate(); }

        protected void Animate()
        {
            if (!animating.Contains(this)) animating.Add(this);
            if (anim == null)
            {
                anim = new Timer { Interval = 15 };
                anim.Tick += (o, e) =>
                {
                    foreach (var c in animating.ToArray())
                    {
                        if (c.IsDisposed || !c.Step()) animating.Remove(c);
                        if (!c.IsDisposed) c.Invalidate();
                    }
                    if (animating.Count == 0) anim.Stop();
                };
            }
            anim.Start();
        }

        // Шаг анимации; false — всё доехало.
        protected virtual bool Step()
        {
            hover += Math.Sign(hoverTarget - hover) * Math.Min(Math.Abs(hoverTarget - hover), 0.2f);
            return hover != hoverTarget;
        }

        // Высота элемента при заданной ширине (для вертикальной раскладки страницы).
        public virtual int HeightFor(int width) { return Height; }
    }

    // ------------------------------------------------------------ переключатель
    class Toggle : SControl
    {
        bool on;
        float pos;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Animate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); }
        }

        public Toggle(bool value)
        {
            on = value; pos = value ? 1 : 0;
            Size = new Size(SUi.P(100), SUi.P(24));
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override bool Step()
        {
            bool more = base.Step();
            float t = on ? 1 : 0;
            pos += Math.Sign(t - pos) * Math.Min(Math.Abs(t - pos), 0.16f);
            return more || pos != t;
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); Focus(); Checked = !Checked; }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) Checked = !Checked; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var t = SUi.T;
            int w = SUi.P(40), h = SUi.P(20);
            var r = new Rectangle(Width - w - 1, (Height - h) / 2, w, h);
            TextRenderer.DrawText(g, on ? "Вкл." : "Откл.", SUi.Body, new Rectangle(0, 0, r.X - SUi.P(10), Height), t.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            Color offFill = FTheme.Mix(SUi.Field, t.Text, 0.03f + 0.05f * hover);
            Color onFill = FTheme.Mix(t.Accent, t.AccentHover, hover);
            SUi.Box(g, r, h / 2f, FTheme.Mix(offFill, onFill, pos), FTheme.Mix(t.Sub, onFill, pos));
            float knob = SUi.P(12) + SUi.P(2) * hover;
            float cx = r.X + h / 2f + (w - h) * pos, cy = r.Y + h / 2f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(FTheme.Mix(t.Sub, t.AccentText, pos)))
                g.FillEllipse(b, cx - knob / 2, cy - knob / 2, knob, knob);
        }
    }

    // ------------------------------------------------------------ кнопка
    class SButton : SControl
    {
        public bool Primary;
        bool down;
        public SButton(string text, bool primary = false)
        {
            Text = text; Primary = primary;
            Font = SUi.Body;
            Size = new Size(Math.Max(SUi.P(110), TextRenderer.MeasureText(text, SUi.Body).Width + SUi.P(32)), SUi.P(34));
            Cursor = Cursors.Hand;
            TabStop = true;
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = SUi.T;
            Color fill = Primary ? FTheme.Mix(t.Accent, t.AccentHover, hover) : FTheme.Mix(SUi.Field, SUi.FieldHover, hover);
            if (down) fill = FTheme.Mix(fill, t.Bg, 0.25f);
            SUi.Box(e.Graphics, ClientRectangle, SUi.P(5), fill, Primary ? Color.Transparent : t.Border);
            TextRenderer.DrawText(e.Graphics, Text, SUi.Body, ClientRectangle, Primary ? t.AccentText : t.Text, SUi.Center);
        }
    }

    // ------------------------------------------------------------ поле ввода (рамка + полоска акцента в фокусе)
    class SInput : SControl
    {
        public readonly TextBox Box;
        protected int rightPad;

        public SInput(TextBox inner, int width)
        {
            Box = inner;
            Box.BorderStyle = BorderStyle.None;
            Box.Font = SUi.Body;
            Box.BackColor = SUi.Field;
            Box.ForeColor = SUi.T.Text;
            Controls.Add(Box);
            Size = new Size(width, SUi.P(32));
            Box.GotFocus += (o, e) => Invalidate();
            Box.LostFocus += (o, e) => Invalidate();
            Box.MouseEnter += (o, e) => { hoverTarget = 1; Animate(); };
            Box.MouseLeave += (o, e) => { hoverTarget = 0; Animate(); };
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = SUi.P(10);
            Box.Bounds = new Rectangle(pad, (Height - Box.PreferredHeight) / 2 + 1, Width - pad * 2 - rightPad, Box.PreferredHeight);
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); Box.Focus(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = SUi.T;
            Color fill = Box.Focused ? (t.Dark ? Color.FromArgb(0x1F, 0x1F, 0x1F) : Color.White) : FTheme.Mix(SUi.Field, SUi.FieldHover, hover);
            if (Box.BackColor != fill) Box.BackColor = fill;
            SUi.Box(e.Graphics, ClientRectangle, SUi.P(5), fill, t.Border);
            if (Box.Focused)
                using (var b = new SolidBrush(t.Accent))
                    e.Graphics.FillRectangle(b, SUi.P(3), Height - SUi.P(2), Width - SUi.P(6), SUi.P(2));
            PaintExtra(e.Graphics);
        }

        protected virtual void PaintExtra(Graphics g) { }
    }

    // Число с кнопками − и +; колесо мыши и стрелки тоже меняют значение.
    class SNumber : SInput
    {
        readonly int min, max;
        int hot = -1;

        public SNumber(int value, int min, int max) : base(new TextBox(), SUi.P(150))
        {
            this.min = min; this.max = max;
            Box.Text = value.ToString();
            rightPad = SUi.P(60);
            Box.KeyPress += (o, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && !(e.KeyChar == '-' && min < 0)) e.Handled = true; };
            Box.LostFocus += (o, e) => Box.Text = Value.ToString();
            Box.MouseWheel += (o, e) => Change(Math.Sign(e.Delta));
            Box.KeyDown += (o, e) => { if (e.KeyCode == Keys.Up) { Change(1); e.Handled = true; } if (e.KeyCode == Keys.Down) { Change(-1); e.Handled = true; } };
        }

        public int Value
        {
            get { int v; if (!int.TryParse(Box.Text.Trim(), out v)) v = min; return Math.Max(min, Math.Min(max, v)); }
        }

        void Change(int d)
        {
            if ((ModifierKeys & Keys.Shift) != 0) d *= Math.Max(10, (max - min) / 10);
            Box.Text = Math.Max(min, Math.Min(max, Value + d)).ToString();
            Box.SelectionStart = Box.Text.Length;
        }

        Rectangle Btn(int i) { int w = SUi.P(26); return new Rectangle(Width - SUi.P(4) - w * (2 - i), SUi.P(4), w, Height - SUi.P(8)); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = Btn(0).Contains(e.Location) ? 0 : Btn(1).Contains(e.Location) ? 1 : -1;
            if (h != hot) { hot = h; Invalidate(); }
            Cursor = h >= 0 ? Cursors.Hand : Cursors.IBeam;
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Change(Math.Sign(e.Delta)); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Btn(0).Contains(e.Location)) Change(-1);
            else if (Btn(1).Contains(e.Location)) Change(1);
            else Box.Focus();
        }
        protected override void OnClick(EventArgs e) { }

        protected override void PaintExtra(Graphics g)
        {
            var t = SUi.T;
            for (int i = 0; i < 2; i++)
            {
                var r = Btn(i);
                if (hot == i) SUi.Box(g, r, SUi.P(3), FTheme.Mix(SUi.Field, t.Text, 0.1f), Color.Transparent);
                TextRenderer.DrawText(g, i == 0 ? "" : "", SUi.GlyphSmall, r, t.Text, SUi.Center);
            }
        }
    }

    // ------------------------------------------------------------ выпадающий список (меню в стиле TrayKit)
    class SDropDown : SControl
    {
        readonly string[] texts;
        int sel;

        public SDropDown(string[] texts, int selected)
        {
            this.texts = texts; sel = selected;
            int w = SUi.P(140);
            foreach (var s in texts) w = Math.Max(w, TextRenderer.MeasureText(s, SUi.Body).Width + SUi.P(56));
            Size = new Size(Math.Min(w, SUi.P(340)), SUi.P(32));
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public int SelectedIndex { get { return sel; } }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Focus();
            var m = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, Font = SUi.Body };
            Ui.Style(m);
            for (int i = 0; i < texts.Length; i++)
            {
                int ii = i;
                var it = new ToolStripMenuItem(texts[i]) { Checked = i == sel };
                it.Click += (o, a) => { sel = ii; Invalidate(); };
                m.Items.Add(it);
            }
            m.MinimumSize = new Size(Width, 0);
            m.Closed += (o, a) => BeginInvoke(new Action(m.Dispose));
            m.Show(this, new Point(0, Height + SUi.P(2)));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Down && sel < texts.Length - 1) { sel++; Invalidate(); }
            if (e.KeyCode == Keys.Up && sel > 0) { sel--; Invalidate(); }
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = SUi.T;
            SUi.Box(e.Graphics, ClientRectangle, SUi.P(5), FTheme.Mix(SUi.Field, SUi.FieldHover, hover), t.Border);
            var r = new Rectangle(SUi.P(12), 0, Width - SUi.P(44), Height);
            TextRenderer.DrawText(e.Graphics, sel >= 0 && sel < texts.Length ? texts[sel] : "", SUi.Body, r, t.Text, SUi.Left);
            TextRenderer.DrawText(e.Graphics, "", SUi.GlyphSmall, new Rectangle(Width - SUi.P(36), 0, SUi.P(28), Height), t.Sub, SUi.Center);
        }
    }

    // ------------------------------------------------------------ выбор цвета
    class SColor : SControl
    {
        Color c;
        public SColor(Color c) { this.c = c; Size = new Size(SUi.P(150), SUi.P(32)); Cursor = Cursors.Hand; TabStop = true; }
        public Color Value { get { return c; } }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            using (var d = new ColorDialog { Color = c, FullOpen = true })
                if (d.ShowDialog(FindForm()) == DialogResult.OK) { c = d.Color; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = SUi.T;
            SUi.Box(e.Graphics, ClientRectangle, SUi.P(5), FTheme.Mix(SUi.Field, SUi.FieldHover, hover), t.Border);
            var sw = new Rectangle(SUi.P(6), SUi.P(6), SUi.P(40), Height - SUi.P(12));
            SUi.Box(e.Graphics, sw, SUi.P(3), c, FTheme.Mix(t.Border, t.Text, 0.3f));
            TextRenderer.DrawText(e.Graphics, string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B), SUi.Body,
                new Rectangle(sw.Right + SUi.P(10), 0, Width - sw.Right - SUi.P(10), Height), t.Text, SUi.Left);
        }
    }

    // ------------------------------------------------------------ карточка: заголовок и описание слева, элемент справа
    class SCard : SControl
    {
        public string Title, Desc, Glyph;
        public Control Right;
        public Action Action;          // клик по всей карточке
        public bool Chevron, Hero;

        public SCard(string title, string desc, Control right)
        {
            Title = title; Desc = desc; Right = right;
            if (right != null) Controls.Add(right);
        }

        bool Clickable { get { return Action != null || Right is Toggle; } }
        int TextLeft { get { return SUi.P(Glyph != null ? (Hero ? 68 : 54) : 20); } }
        int TextWidth(int width) { return width - TextLeft - SUi.P(20) - (Right != null ? Right.Width + SUi.P(16) : 0) - (Chevron ? SUi.P(28) : 0); }

        public override int HeightFor(int width)
        {
            int tw = TextWidth(width);
            int h = SUi.TextHeight(Title, SUi.Body, tw) + (string.IsNullOrEmpty(Desc) ? 0 : SUi.P(2) + SUi.TextHeight(Desc, SUi.Small, tw));
            return Math.Max(SUi.P(Hero ? 88 : 66), h + SUi.P(Hero ? 36 : 28));
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Right != null) Right.Location = new Point(Width - SUi.P(20) - Right.Width - (Chevron ? SUi.P(28) : 0), (Height - Right.Height) / 2);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Action != null) Action();
            else { var tg = Right as Toggle; if (tg != null) tg.Checked = !tg.Checked; }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Cursor = Clickable ? Cursors.Hand : Cursors.Default; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = SUi.T;
            var g = e.Graphics;
            Color fill = FTheme.Mix(t.Card, t.CardHover, Clickable ? hover * 0.8f : 0);
            SUi.Box(g, ClientRectangle, SUi.P(7), fill, SUi.CardBorder);
            if (Glyph != null)
            {
                var gr = new Rectangle(SUi.P(Hero ? 18 : 16), 0, SUi.P(Hero ? 36 : 26), Height);
                TextRenderer.DrawText(g, Glyph, Hero ? SUi.GlyphBig : SUi.Glyph, gr, Hero ? t.Accent : t.Text, SUi.Center);
            }
            int tw = TextWidth(Width);
            Font tf = SUi.Body;
            int th = SUi.TextHeight(Title, tf, tw), dh = string.IsNullOrEmpty(Desc) ? 0 : SUi.TextHeight(Desc, SUi.Small, tw);
            int y = (Height - th - (dh > 0 ? dh + SUi.P(2) : 0)) / 2;
            TextRenderer.DrawText(g, Title, tf, new Rectangle(TextLeft, y, tw, th), t.Text, SUi.Wrap);
            if (dh > 0) TextRenderer.DrawText(g, Desc, SUi.Small, new Rectangle(TextLeft, y + th + SUi.P(2), tw, dh), t.Sub, SUi.Wrap);
            if (Chevron)
                TextRenderer.DrawText(g, "", SUi.GlyphSmall, new Rectangle(Width - SUi.P(44), 0, SUi.P(28), Height), t.Sub, SUi.Center);
        }
    }

    // Заголовок группы или поясняющий текст.
    class SLabel : SControl
    {
        readonly bool header;
        public SLabel(string text, bool header) { Text = text; this.header = header; }
        Font F { get { return header ? SUi.Section : SUi.Small; } }
        public override int HeightFor(int width) { return SUi.TextHeight(Text, F, width - SUi.P(4)) + SUi.P(header ? 30 : 10); }
        protected override void OnPaint(PaintEventArgs e)
        {
            int top = header ? SUi.P(22) : SUi.P(4);
            TextRenderer.DrawText(e.Graphics, Text, F, new Rectangle(SUi.P(2), top, Width - SUi.P(4), Height - top), header ? SUi.T.Text : SUi.T.Sub, SUi.Wrap);
        }
    }

    // ------------------------------------------------------------ страница настроек (API для модулей)
    // Значения записываются в Cfg только по кнопкам «ОК» и «Применить».
    class Page
    {
        public readonly List<SControl> Items = new List<SControl>();
        readonly List<Action> commits = new List<Action>();
        public string Title, Glyph;

        public void Commit() { foreach (var c in commits) c(); }
        public void OnCommit(Action a) { commits.Add(a); }

        SCard Card(string title, string desc, Control right)
        {
            var c = new SCard(title, desc, right);
            Items.Add(c);
            return c;
        }

        public void Header(string text) { Items.Add(new SLabel(text, true)); }
        public void Note(string text) { Items.Add(new SLabel(text, false)); }

        // Строка «подпись — элемент» для собственных элементов.
        public void Row(string label, Control c) { Card(label, null, c); }

        public Toggle Switch(string text, bool value, string desc = null)
        {
            var tg = new Toggle(value);
            Card(text, desc, tg);
            return tg;
        }

        public Toggle Bool(string key, string text, bool def, string desc = null)
        {
            var tg = Switch(text, Cfg.GetBool(key, def), desc);
            commits.Add(() => Cfg.Set(key, tg.Checked));
            return tg;
        }

        public SNumber Int(string key, string label, int min, int max, int def)
        {
            var n = new SNumber(Cfg.GetInt(key, def, min, max), min, max);
            Card(label, "от " + min + " до " + max, n);
            commits.Add(() => Cfg.Set(key, n.Value));
            return n;
        }

        public SColor Color(string key, string label, Color def)
        {
            var c = new SColor(Cfg.GetColor(key, def));
            Card(label, null, c);
            commits.Add(() => Cfg.Set(key, c.Value));
            return c;
        }

        public SDropDown Choice(string key, string label, string[] values, string[] texts, string def)
        {
            int i = Array.IndexOf(values, Cfg.Get(key, def));
            if (i < 0) i = Math.Max(0, Array.IndexOf(values, def));
            var d = new SDropDown(texts, i);
            Card(label, null, d);
            commits.Add(() => { if (d.SelectedIndex >= 0 && d.SelectedIndex < values.Length) Cfg.Set(key, values[d.SelectedIndex]); });
            return d;
        }

        public TextBox Text(string key, string label, string def)
        {
            var t = new SInput(new TextBox { Text = Cfg.Get(key, def) }, SUi.P(280));
            Card(label, null, t);
            commits.Add(() => Cfg.Set(key, t.Box.Text.Trim()));
            return t.Box;
        }

        public HotkeyBox Hotkey(string key, string label, string def)
        {
            var h = new HotkeyBox { Text = Cfg.Get(key, def) };
            var t = new SInput(h, SUi.P(220));
            Card(label, "Нажмите в поле нужное сочетание клавиш, Backspace — очистить", t);
            commits.Add(() => Cfg.Set(key, h.Text));
            return h;
        }

        public SCard Button(string text, Action click, string glyph = null)
        {
            var c = Card(text, null, null);
            c.Chevron = true;
            c.Glyph = glyph;
            c.Action = () =>
            {
                try { click(); } catch (Exception ex) { MessageBox.Show(c.FindForm(), ex.Message, "TrayKit"); }
            };
            return c;
        }

        public SCard Hero(string glyph, string title, string desc, Control right)
        {
            var c = Card(title, desc, right);
            c.Glyph = glyph; c.Hero = true;
            return c;
        }
    }

    // Поле, которое запоминает нажатое сочетание клавиш. Backspace/Delete — очистить.
    class HotkeyBox : TextBox
    {
        public HotkeyBox() { ReadOnly = true; ShortcutsEnabled = false; Cursor = Cursors.Hand; }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Back || code == Keys.Delete) { Text = ""; return true; }
            if (code == Keys.Tab || code == Keys.Escape || code == Keys.Enter) return base.ProcessCmdKey(ref msg, keyData);
            string s = TrayKit.Hotkey.Format(keyData);
            if (s != "") Text = s;
            return true;
        }
    }

    // ------------------------------------------------------------ навигация слева
    class SNav : SControl
    {
        public class Item { public string Glyph, Title, Id; public Page Page; }
        public readonly List<Item> Items = new List<Item>();
        public event Action Selected;
        int sel, hot = -1, scroll;
        float pill;   // анимированная позиция полоски выбранного пункта

        public int SelectedIndex
        {
            get { return sel; }
            set { sel = Math.Max(0, Math.Min(Items.Count - 1, value)); Animate(); Invalidate(); if (Selected != null) Selected(); }
        }
        public Item Current { get { return sel >= 0 && sel < Items.Count ? Items[sel] : null; } }
        public void JumpPill() { pill = sel; }

        int Top0 { get { return SUi.P(70) - scroll; } }
        int ItemH { get { return SUi.P(38); } }
        int Gap { get { return SUi.P(3); } }
        Rectangle ItemRect(int i) { return new Rectangle(SUi.P(10), Top0 + i * (ItemH + Gap), Width - SUi.P(18), ItemH); }

        protected override bool Step()
        {
            bool more = base.Step();
            pill += (sel - pill) * 0.28f;
            if (Math.Abs(sel - pill) < 0.01f) pill = sel;
            return more || pill != sel;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = -1;
            for (int i = 0; i < Items.Count; i++) if (ItemRect(i).Contains(e.Location)) h = i;
            if (h != hot) { hot = h; Invalidate(); }
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (hot >= 0 && hot != sel) SelectedIndex = hot; }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int full = SUi.P(70) + Items.Count * (ItemH + Gap) + SUi.P(12);
            scroll = Math.Max(0, Math.Min(Math.Max(0, full - Height), scroll - e.Delta / 2));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var t = SUi.T;
            // Шапка: значок и название.
            var logo = new Rectangle(SUi.P(20), SUi.P(20) - scroll, SUi.P(30), SUi.P(30));
            SUi.Box(g, logo, SUi.P(7), t.Accent, System.Drawing.Color.Transparent);
            TextRenderer.DrawText(g, "TK", SUi.Logo, logo, t.AccentText, SUi.Center);
            TextRenderer.DrawText(g, "TrayKit", SUi.Section, new Rectangle(logo.Right + SUi.P(12), logo.Y, Width, logo.Height), t.Text, SUi.Left);

            for (int i = 0; i < Items.Count; i++)
            {
                var r = ItemRect(i);
                if (r.Bottom < 0 || r.Top > Height) continue;
                if (i == sel) SUi.Box(g, r, SUi.P(5), t.CardHover, System.Drawing.Color.Transparent);
                else if (i == hot) SUi.Box(g, r, SUi.P(5), FTheme.Mix(t.Bg, t.CardHover, 0.6f), System.Drawing.Color.Transparent);
                TextRenderer.DrawText(g, Items[i].Glyph ?? "", SUi.Glyph, new Rectangle(r.X + SUi.P(12), r.Y, SUi.P(24), r.Height), t.Text, SUi.Center);
                TextRenderer.DrawText(g, Items[i].Title, SUi.Body, new Rectangle(r.X + SUi.P(46), r.Y, r.Width - SUi.P(50), r.Height), t.Text, SUi.Left);
            }
            // Полоска акцента у выбранного пункта плавно переезжает.
            if (Items.Count > 0)
            {
                float y = Top0 + pill * (ItemH + Gap) + ItemH / 2f, ph = SUi.P(16);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = SUi.Round(new RectangleF(SUi.P(10), y - ph / 2, SUi.P(3), ph), SUi.P(1.5f)))
                using (var b = new SolidBrush(t.Accent)) g.FillPath(b, p);
            }
        }
    }

    // Содержимое страницы: заголовок и элементы одной колонкой с прокруткой.
    class SStack : Panel
    {
        Page page;

        public SStack()
        {
            AutoScroll = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        }

        public void Show(Page p)
        {
            SuspendLayout();
            Controls.Clear();
            AutoScrollPosition = Point.Empty;
            page = p;
            foreach (var c in p.Items) Controls.Add(c);
            ResumeLayout(false);
            Relayout();
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        public void Relayout()
        {
            if (page == null) return;
            int pad = SUi.P(32), top = SUi.P(84);
            int w = Math.Min(ClientSize.Width - pad * 2, SUi.P(1000));
            if (w < SUi.P(200)) return;
            int y = top + AutoScrollPosition.Y;
            SControl prev = null;
            foreach (var c in page.Items)
            {
                if (prev != null) y += c is SCard && prev is SCard ? SUi.P(4) : SUi.P(2);
                int h = c.HeightFor(w);
                c.SetBounds(pad, y, w, h);
                y += h;
                prev = c;
            }
            AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y + SUi.P(32));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (page == null) return;
            TextRenderer.DrawText(e.Graphics, page.Title ?? "", SUi.Title, new Rectangle(SUi.P(30), SUi.P(22) + AutoScrollPosition.Y, Width, SUi.P(48)), SUi.T.Text, SUi.Left);
        }

        protected override void OnScroll(ScrollEventArgs se) { base.OnScroll(se); Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
    }

    // ------------------------------------------------------------ окно
    class SettingsForm : Form
    {
        readonly List<Page> pages = new List<Page>();
        readonly SNav nav;
        readonly SStack host;

        static readonly Dictionary<string, string> Glyphs = new Dictionary<string, string>
        {
            { "Temp", "" }, { "Load", "" }, { "Net", "" }, { "Battery", "" },
            { "Omen", "" }, { "Keyboard", "" }, { "Audio", "" }, { "Locks", "" },
            { "Awake", "" }, { "Tools", "" }, { "Screen", "" }, { "Disk", "" }, { "Clip", "" },
        };

        public SettingsForm(IList<Module> modules, string select)
        {
            float scale;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;   // окно ещё не создано — берём масштаб экрана
            SUi.Init(scale);
            var t = SUi.T;

            Text = "TrayKit — настройки";
            Font = SUi.Body;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            ClientSize = new Size(SUi.P(1000), SUi.P(720));
            MinimumSize = new Size(SUi.P(760), SUi.P(480));
            Icon = SystemIcons.Application;
            BackColor = t.Bg;
            ForeColor = t.Text;
            KeyPreview = true;

            nav = new SNav { Dock = DockStyle.Left, Width = SUi.P(280) };
            host = new SStack { Dock = DockStyle.Fill, BackColor = t.Bg };

            var bar = new Panel { Dock = DockStyle.Bottom, Height = SUi.P(68), BackColor = t.Dark ? Color.FromArgb(0x1A, 0x1A, 0x1A) : Color.FromArgb(0xEC, 0xEC, 0xEC) };
            var ok = new SButton("ОК", true);
            var cancel = new SButton("Отмена");
            var apply = new SButton("Применить");
            bar.Controls.Add(ok); bar.Controls.Add(cancel); bar.Controls.Add(apply);
            bar.Layout += (o, e) =>
            {
                int x = bar.Width - SUi.P(24);
                foreach (var b in new Control[] { cancel, ok, apply }) { x -= b.Width; b.Location = new Point(x, (bar.Height - b.Height) / 2); x -= SUi.P(8); }
            };
            ok.Click += (o, e) => { Commit(); DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (o, e) => { DialogResult = DialogResult.Cancel; Close(); };
            apply.Click += (o, e) => { Commit(); Osd.Show("Настройки применены"); };

            Controls.Add(host);
            Controls.Add(nav);
            Controls.Add(bar);

            var gp = new Page { Title = "Общие", Glyph = "" };
            GeneralPage(gp);
            Add(gp, null);

            foreach (var m in modules)
            {
                string gl;
                var p = new Page { Title = m.Title, Glyph = Glyphs.TryGetValue(m.Id, out gl) ? gl : "" };
                // Верхняя карточка: описание модуля и его главный переключатель.
                var en = new Toggle(Cfg.GetBool(m.Id + ".Enabled", m.DefaultEnabled));
                string key = m.Id + ".Enabled";
                p.Hero(p.Glyph, m.Description != "" ? m.Description : "Модуль " + m.Title, "Выключенный модуль ничего не опрашивает и не тратит ресурсы", en);
                p.OnCommit(() => Cfg.Set(key, en.Checked));
                try { m.Settings(p); }
                catch (Exception ex) { p.Note("Ошибка: " + ex.Message); }
                Add(p, m.Id);
            }

            nav.Selected += () => { if (nav.Current != null) host.Show(nav.Current.Page); };
            int sel = 0;
            for (int i = 0; i < nav.Items.Count; i++) if (nav.Items[i].Id == select) sel = i;
            nav.SelectedIndex = sel;
            nav.JumpPill();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (SUi.T != null && SUi.T.Dark) Native.DarkTitle(Handle);
            Native.RoundCorners(Handle);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        void Add(Page p, string id)
        {
            pages.Add(p);
            nav.Items.Add(new SNav.Item { Glyph = p.Glyph, Title = p.Title, Id = id, Page = p });
        }

        void Commit()
        {
            foreach (var p in pages)
                try { p.Commit(); } catch (Exception ex) { Log.Write("Settings", ex); }
            Cfg.Save();
            App.Reload();
        }

        void GeneralPage(Page p)
        {
            p.Hero("", "Несколько маленьких утилит в одном процессе. Каждый модуль включается отдельно — выберите его в списке слева.", null, null);

            p.Header("Иконки в трее");
            var fonts = new[] { "Segoe UI", "Bahnschrift", "Arial", "Consolas", "Tahoma", "Verdana", "Impact" };
            p.Choice("General.Font", "Шрифт цифр", fonts, fonts, "Segoe UI");
            p.Bool("General.TransparentBack", "Прозрачный фон иконок", true);
            p.Color("General.BackColor", "Цвет фона иконок", System.Drawing.Color.FromArgb(0x20, 0x20, 0x20));
            p.Choice("General.LeftClick", "Левый клик по иконке", new[] { "panel", "menu" }, new[] { "Графическая панель", "Обычное меню" }, "panel");

            p.Header("Какие иконки показывать");
            foreach (var m in App.Modules)
                foreach (var i in m.Icons)
                    p.Bool("Icon." + i.Key, i.Name, true, m.Title);
            p.Note("Иконка показывается, только если её модуль включён.");

            p.Header("Оформление");
            p.Choice("General.Theme", "Тема", new[] { "auto", "dark", "light" }, new[] { "Как в Windows", "Тёмная", "Светлая" }, "auto");
            p.Bool("General.Osd", "Подсказки на экране", true, "Caps Lock, микрофон, таймер и т. п.");
            var auto = p.Switch("Запускать вместе с Windows", Autostart.Enabled);
            p.OnCommit(() =>
            {
                if (auto.Checked == Autostart.Enabled) return;
                try { Autostart.Enabled = auto.Checked; }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось настроить автозапуск: " + ex.Message, "TrayKit"); }
            });

            p.Header("Обновления");
            p.Bool("Update.Auto", "Обновляться автоматически", true, "Проверка раз в 6 часов");
            p.Text("Update.Repo", "Репозиторий GitHub", "Galis228/TrayKit");
            var tok = p.Text("Update.Token", "Токен GitHub", "");
            tok.UseSystemPasswordChar = true;
            p.Button("Проверить обновления", () => { Commit(); Updater.Check(true); }, "");
            p.Note("TrayKit скачивает исходники, собирает их встроенным в Windows компилятором и перезапускается. Токен нужен только для приватного репозитория (Fine-grained token с правом Contents: Read-only). Состояние: " + (Updater.Status == "" ? "ещё не проверялось" : Updater.Status));

            p.Header("Прочее");
            p.Button("Открыть папку с настройками и журналом", () =>
            {
                System.IO.Directory.CreateDirectory(Cfg.Dir);
                Process.Start("explorer.exe", "\"" + Cfg.Dir + "\"");
            }, "");
        }
    }
}
