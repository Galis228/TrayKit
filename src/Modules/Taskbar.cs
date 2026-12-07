// Форма панели задач: скруглённые углы, отступы, регулируемая длина и «островки».
// Окно панели задач обрезается регионом (SetWindowRgn) — код в Проводник не внедряется.
// Прозрачность/размытие фона так не сделать: для этого нужен TranslucentTB или Windhawk.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace TrayKit
{
    class TaskbarModule : Module
    {
        public override string Id { get { return "Taskbar"; } }
        public override string Title { get { return "Панель задач"; } }
        public override string Description { get { return "Делает панель задач «плавающей»: скруглённые углы, отступы и регулируемая длина. Можно разбить её на «островки» по иконкам, как док. Работает без вмешательства в Проводник."; } }
        public override bool DefaultEnabled { get { return false; } }
        public override bool FlyoutWhenDisabled { get { return true; } }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr hwnd, IntPtr rgn);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);
        [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr dst, IntPtr a, IntPtr b, int mode);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        static readonly string[] Modes = { "full", "fixed", "auto" };
        static readonly string[] ModeNames = { "Во всю ширину", "Заданной ширины + трей", "Островки по иконкам" };

        readonly Dictionary<IntPtr, string> applied = new Dictionary<IntPtr, string>();
        // Группы кнопок, найденные через UI Automation (в координатах окна панели).
        readonly Dictionary<IntPtr, List<Rectangle>> groups = new Dictionary<IntPtr, List<Rectangle>>();
        readonly object gate = new object();
        int scanning;
        bool dirty;

        protected override void Start() { applied.Clear(); Apply(true); }
        protected override void Restart() { applied.Clear(); Apply(true); }

        protected override void Stop()
        {
            foreach (var h in Taskbars()) SetWindowRgn(h, IntPtr.Zero, true);
            applied.Clear();
            lock (gate) groups.Clear();
        }

        public override void Tick(int sec)
        {
            if (S("Mode", "full") != "full" && sec % 2 == 0) Scan();
            if (sec % 2 == 0 || dirty) Apply(false);
        }

        public override void OnDisplayChanged() { Apply(true); }

        static List<IntPtr> Taskbars()
        {
            var r = new List<IntPtr>();
            var sb = new System.Text.StringBuilder(64);
            EnumWindows((h, l) =>
            {
                sb.Length = 0;
                GetClassName(h, sb, 64);
                string c = sb.ToString();
                if (c == "Shell_TrayWnd") r.Insert(0, h);
                else if (c == "Shell_SecondaryTrayWnd") r.Add(h);
                return true;
            }, IntPtr.Zero);
            return r;
        }

        // ---------------------------------------------- поиск кнопок (в фоне)
        void Scan()
        {
            if (Interlocked.CompareExchange(ref scanning, 1, 0) != 0) return;
            var bars = Taskbars();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    foreach (var h in bars)
                    {
                        RECT wr;
                        if (!GetWindowRect(h, out wr)) continue;
                        var g = FindGroups(h, wr);
                        lock (gate)
                        {
                            List<Rectangle> old;
                            if (!groups.TryGetValue(h, out old) || !old.SequenceEqual(g)) { groups[h] = g; dirty = true; }
                        }
                    }
                }
                catch (Exception ex) { Log.Write("Taskbar UIA", ex); }
                finally { scanning = 0; }
            });
        }

        static List<Rectangle> FindGroups(IntPtr h, RECT wr)
        {
            int w = wr.Right - wr.Left, ht = wr.Bottom - wr.Top;
            var rects = new List<Rectangle>();
            var root = AutomationElement.FromHandle(h);
            var cond = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, cond))
            {
                System.Windows.Rect b;
                try
                {
                    if (e.Current.IsOffscreen) continue;
                    b = e.Current.BoundingRectangle;
                }
                catch { continue; }
                if (b.IsEmpty || b.Width < 4 || b.Height < 4 || b.Width > w * 0.4) continue;
                var r = new Rectangle((int)b.X - wr.Left, (int)b.Y - wr.Top, (int)b.Width, (int)b.Height);
                if (r.Right <= 0 || r.Left >= w || r.Bottom <= 0 || r.Top >= ht) continue;
                rects.Add(r);
            }
            // Склеиваем соседние кнопки в группы: большой промежуток — новый «островок».
            float scale = 1f;
            try { scale = GetDpiForWindow(h) / 96f; } catch { }
            int gap = (int)(40 * Math.Max(1f, scale));
            var res = new List<Rectangle>();
            foreach (var r in rects.OrderBy(x => x.Left))
            {
                if (res.Count > 0 && r.Left - res[res.Count - 1].Right <= gap)
                    res[res.Count - 1] = Rectangle.Union(res[res.Count - 1], r);
                else res.Add(r);
            }
            return res;
        }

        // ---------------------------------------------- применение формы
        void Apply(bool force)
        {
            dirty = false;
            bool all = B("AllMonitors", true);
            string mode = S("Mode", "full");
            var bars = Taskbars();
            foreach (var key in new List<IntPtr>(applied.Keys)) if (!IsWindow(key)) applied.Remove(key);

            for (int bi = 0; bi < bars.Count; bi++)
            {
                IntPtr h = bars[bi];
                if (!all && bi > 0) continue;
                RECT r;
                if (!GetWindowRect(h, out r)) continue;
                int w = r.Right - r.Left, ht = r.Bottom - r.Top;
                if (w <= 0 || ht <= 0) continue;

                float scale = 1f;
                try { scale = GetDpiForWindow(h) / 96f; } catch { }
                if (scale <= 0) scale = 1f;
                bool horizontal = w >= ht;
                int side = (int)(I("Side", 8, 0, 800) * scale), vert = (int)(I("Vertical", 6, 0, 40) * scale), rad = (int)(I("Radius", 12, 0, 40) * scale);
                int pad = (int)(I("Pad", 10, 0, 60) * scale);

                var islands = new List<Rectangle>();
                if (!horizontal || mode == "full")
                    islands.Add(Rectangle.FromLTRB(horizontal ? side : vert, horizontal ? vert : side, w - (horizontal ? side : vert), ht - (horizontal ? vert : side)));
                else if (mode == "fixed")
                {
                    int cw = Math.Min(w - side * 2, (int)(I("Width", 900, 200, 8000) * scale));
                    var center = Rectangle.FromLTRB((w - cw) / 2, vert, (w + cw) / 2, ht - vert);
                    islands.Add(center);
                    // Трей: старое окно TrayNotifyWnd, а если его нет (новые сборки Windows 11) —
                    // самая правая группа кнопок, найденная через UI Automation.
                    Rectangle? trayRect = null;
                    IntPtr tray = FindWindowEx(h, IntPtr.Zero, "TrayNotifyWnd", null);
                    RECT tr;
                    if (tray != IntPtr.Zero && GetWindowRect(tray, out tr) && tr.Right > tr.Left && tr.Right - r.Left > w / 2)
                        trayRect = Rectangle.FromLTRB(tr.Left - r.Left, 0, tr.Right - r.Left, ht);
                    else
                    {
                        List<Rectangle> g;
                        lock (gate) groups.TryGetValue(h, out g);
                        if (g != null && g.Count > 0 && g[g.Count - 1].Left > w / 2) trayRect = g[g.Count - 1];
                    }
                    if (trayRect.HasValue)
                    {
                        var t = Rectangle.FromLTRB(trayRect.Value.Left - pad, vert, Math.Min(w - Math.Min(side, (int)(4 * scale)), trayRect.Value.Right + pad), ht - vert);
                        if (t.Left <= center.Right) islands[0] = Rectangle.Union(center, t); else islands.Add(t);
                    }
                    else islands[0] = Rectangle.Union(center, Rectangle.FromLTRB(center.Left, vert, w - (int)(4 * scale), ht - vert));   // трей не найден — не обрезаем его
                }
                else
                {
                    List<Rectangle> g;
                    lock (gate) groups.TryGetValue(h, out g);
                    if (g == null || g.Count == 0)
                        islands.Add(Rectangle.FromLTRB(side, vert, w - side, ht - vert));   // кнопки ещё не найдены
                    else
                        foreach (var x in g)
                            islands.Add(Rectangle.FromLTRB(Math.Max(side, x.Left - pad), vert, Math.Min(w - side, x.Right + pad), ht - vert));
                }

                string sig = r.Left + "," + r.Top + "," + w + "," + ht + "|" + rad + "|" + string.Join(";", islands.Select(x => x.ToString()));
                string prev;
                if (!force && applied.TryGetValue(h, out prev) && prev == sig && HasRegion(h)) continue;

                IntPtr rgn = CreateRectRgn(0, 0, 0, 0);
                foreach (var isl in islands)
                {
                    if (isl.Width < 20 || isl.Height < 10) continue;
                    IntPtr part = CreateRoundRectRgn(isl.Left, isl.Top, isl.Right + 1, isl.Bottom + 1, rad * 2, rad * 2);
                    CombineRgn(rgn, rgn, part, 2 /*RGN_OR*/);
                    DeleteObject(part);
                }
                if (SetWindowRgn(h, rgn, true) == 0) DeleteObject(rgn);   // при успехе регионом владеет система
                applied[h] = sig;
            }
        }

        static bool HasRegion(IntPtr h)
        {
            IntPtr tmp = CreateRectRgn(0, 0, 0, 0);
            int type = GetWindowRgn(h, tmp);
            DeleteObject(tmp);
            return type != 0;   // 0 = ERROR: региона нет (Проводник его сбросил)
        }

        // ---------------------------------------------- панель и настройки
        void Live(string key, int v)
        {
            Cfg.Set(K(key), v);
            saveLater = true;
            if (Running) Apply(true);
        }
        bool saveLater;
        public override void FlyoutClosed() { if (saveLater) { Cfg.Save(); saveLater = false; } }

        public override void Flyout(FPage p)
        {
            string mode = S("Mode", "full");
            int mi = Math.Max(0, Array.IndexOf(Modes, mode));
            p.Tile("", "Панель задач", Enabled ? ModeNames[mi] : "Обычная", Enabled,
                () => { Cfg.Set(K("Enabled"), !Enabled); Cfg.Save(); App.Reload(); },
                pg =>
                {
                    if (!Enabled) pg.Item("Включить форму панели", () => { Cfg.Set(K("Enabled"), true); Cfg.Save(); App.Reload(); }, false, "");
                    pg.Header("Длина");
                    string md = S("Mode", "full");
                    for (int i = 0; i < Modes.Length; i++)
                    {
                        string m = Modes[i];
                        pg.Item(ModeNames[i], () => { Cfg.Set(K("Mode"), m); Cfg.Save(); applied.Clear(); if (m != "full") Scan(); if (Running) Apply(true); }, md == m);
                    }
                    int sw = Screen.PrimaryScreen.Bounds.Width;
                    if (md == "fixed") pg.Slider("", "Ширина центральной части, px", 300, Math.Max(400, sw), I("Width", 900, 200, 8000), v => Live("Width", v));
                    if (md == "full") pg.Slider("", "Отступ слева и справа, px", 0, Math.Max(100, sw / 3), I("Side", 8, 0, 800), v => Live("Side", v));
                    if (md != "full") pg.Slider("", "Поля вокруг иконок, px", 0, 60, I("Pad", 10, 0, 60), v => Live("Pad", v));
                    pg.Header("Форма");
                    pg.Slider("", "Радиус углов, px", 0, 40, I("Radius", 12, 0, 40), v => Live("Radius", v));
                    pg.Slider("", "Отступ сверху и снизу, px", 0, 20, I("Vertical", 6, 0, 40), v => Live("Vertical", v));
                });
        }

        public override void Settings(Page p)
        {
            p.Choice(K("Mode"), "Длина панели", Modes, ModeNames, "full");
            p.Int(K("Width"), "Ширина центральной части (режим «заданной ширины»), px", 200, 8000, 900);
            p.Int(K("Side"), "Отступ слева и справа (режим «во всю ширину»), px", 0, 800, 8);
            p.Int(K("Pad"), "Поля вокруг иконок в островках, px", 0, 60, 10);
            p.Int(K("Radius"), "Радиус углов, px", 0, 40, 12);
            p.Int(K("Vertical"), "Отступ сверху и снизу, px", 0, 40, 6);
            p.Bool(K("AllMonitors"), "На всех мониторах", true);
            p.Note("Отступы в режиме «во всю ширину» обрезают края панели: при большом отступе справа скрываются часы и трей — для короткой панели используйте режимы «заданной ширины + трей» или «островки». Длину удобнее подбирать в панели TrayKit: плитка «Панель задач» → ползунки, изменения видны сразу. В режиме «островки» кнопки находятся автоматически раз в 2 секунды. Прозрачность фона так сделать нельзя — для неё используйте TranslucentTB или Windhawk, а форму меняйте только в одной программе.");
        }
    }
}
