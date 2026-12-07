// Форма панели задач: скруглённые углы и отступы от краёв, «плавающая» панель.
// Окно панели задач обрезается по скруглённому прямоугольнику (SetWindowRgn) —
// без внедрения кода в Проводник. Прозрачность/размытие фона так не сделать:
// для этого нужен Windhawk или TranslucentTB.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrayKit
{
    class TaskbarModule : Module
    {
        public override string Id { get { return "Taskbar"; } }
        public override string Title { get { return "Панель задач"; } }
        public override string Description { get { return "Делает панель задач «плавающей»: скруглённые углы и отступы от краёв экрана. Работает без вмешательства в Проводник; после перезапуска Проводника форма применяется заново."; } }
        public override bool DefaultEnabled { get { return false; } }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr hwnd, IntPtr rgn);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        readonly Dictionary<IntPtr, RECT> applied = new Dictionary<IntPtr, RECT>();

        protected override void Start() { applied.Clear(); Apply(true); }

        protected override void Stop()
        {
            foreach (var h in Taskbars()) SetWindowRgn(h, IntPtr.Zero, true);
            applied.Clear();
        }

        protected override void Restart() { applied.Clear(); Apply(true); }

        public override void Tick(int sec) { if (sec % 2 == 0) Apply(false); }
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
                if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") r.Add(h);
                return true;
            }, IntPtr.Zero);
            return r;
        }

        void Apply(bool force)
        {
            bool all = B("AllMonitors", true);
            var bars = Taskbars();
            foreach (var key in new List<IntPtr>(applied.Keys)) if (!IsWindow(key)) applied.Remove(key);

            foreach (var h in bars)
            {
                if (!all && !IsPrimary(h)) continue;
                RECT r;
                if (!GetWindowRect(h, out r)) continue;
                int w = r.Right - r.Left, ht = r.Bottom - r.Top;
                if (w <= 0 || ht <= 0) continue;

                RECT prev;
                bool same = applied.TryGetValue(h, out prev) && prev.Left == r.Left && prev.Top == r.Top && prev.Right == r.Right && prev.Bottom == r.Bottom;
                if (same && !force && HasRegion(h)) continue;

                float scale = 1f;
                try { scale = GetDpiForWindow(h) / 96f; } catch { }
                if (scale <= 0) scale = 1f;
                int side = (int)(I("Side", 8, 0, 400) * scale), vert = (int)(I("Vertical", 6, 0, 40) * scale), rad = (int)(I("Radius", 12, 0, 40) * scale);
                bool horizontal = w >= ht;
                int x1 = horizontal ? side : vert, x2 = w - (horizontal ? side : vert);
                int y1 = horizontal ? vert : side, y2 = ht - (horizontal ? vert : side);
                if (x2 - x1 < 50 || y2 - y1 < 16) continue;

                IntPtr rgn = CreateRoundRectRgn(x1, y1, x2 + 1, y2 + 1, rad * 2, rad * 2);
                if (SetWindowRgn(h, rgn, true) == 0) DeleteObject(rgn);   // при успехе регионом владеет система
                applied[h] = r;
            }
        }

        static bool IsPrimary(IntPtr h)
        {
            var sb = new System.Text.StringBuilder(64);
            GetClassName(h, sb, 64);
            return sb.ToString() == "Shell_TrayWnd";
        }

        static bool HasRegion(IntPtr h)
        {
            IntPtr tmp = CreateRectRgn(0, 0, 0, 0);
            int type = GetWindowRgn(h, tmp);
            DeleteObject(tmp);
            return type != 0;   // 0 = ERROR: региона нет (Проводник его сбросил)
        }

        public override void Settings(Page p)
        {
            p.Int(K("Radius"), "Радиус углов, px", 0, 40, 12);
            p.Int(K("Side"), "Отступ слева и справа, px", 0, 400, 8);
            p.Int(K("Vertical"), "Отступ сверху и снизу, px", 0, 40, 6);
            p.Bool(K("AllMonitors"), "На всех мониторах", true);
            p.Note("Если панель уже меняет Windhawk (мод Taskbar Styler) или RoundedTB, включайте форму только в одной программе. Прозрачность и размытие фона так сделать нельзя — для них оставьте Windhawk/TranslucentTB.");
        }
    }
}
