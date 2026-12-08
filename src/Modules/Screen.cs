// Экран: яркость (встроенный дисплей через WMI, внешние мониторы через DDC/CI),
// тёплый оттенок по расписанию (гамма-рампа) и частота обновления по источнику питания.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TrayKit
{
    class ScreenModule : Module
    {
        public override string Id { get { return "Screen"; } }
        public override string Title { get { return "Экран"; } }
        public override string Description { get { return "Яркость всех мониторов в одном окне, тёплый оттенок по расписанию и автоматическая частота обновления: высокая от сети, низкая на батарее."; } }

        bool warmApplied;
        bool lastAc = true;

        protected override void Start()
        {
            lastAc = Native.OnAc;
            if (B("AutoHz", false)) Display.ApplyForPower(lastAc, I("HzBattery", 60, 30, 500));
            if (WarmEnabled) Gamma.EnsureRange();
            ApplyWarm();
        }

        protected override void Stop()
        {
            if (warmApplied) Gamma.Reset();
            warmApplied = false;
        }

        bool WarmEnabled { get { return S("Warm", "off") != "off"; } }

        bool WarmNow
        {
            get
            {
                string mode = S("Warm", "off");
                if (mode == "on") return true;
                if (mode != "schedule") return false;
                TimeSpan from, to, now = DateTime.Now.TimeOfDay;
                if (!TimeSpan.TryParse(S("WarmFrom", "21:00"), out from)) from = new TimeSpan(21, 0, 0);
                if (!TimeSpan.TryParse(S("WarmTo", "07:00"), out to)) to = new TimeSpan(7, 0, 0);
                return from <= to ? now >= from && now < to : now >= from || now < to;
            }
        }

        public override void Tick(int sec)
        {
            // Гамму сбрасывают игры и драйверы, поэтому раз в минуту применяем заново.
            if (sec % 60 != 0 && sec > 2) return;
            ApplyWarm();
        }

        void ApplyWarm()
        {
            if (WarmNow) { Gamma.Apply(I("WarmK", 4000, 2500, 6500)); warmApplied = true; }
            else if (warmApplied) { Gamma.Reset(); warmApplied = false; }
        }

        public override void OnDisplayChanged() { if (warmApplied || WarmNow) ApplyWarm(); }

        public override void OnPowerChanged(bool onAc)
        {
            if (onAc == lastAc) return;
            lastAc = onAc;
            if (B("AutoHz", false)) Display.ApplyForPower(onAc, I("HzBattery", 60, 30, 500));
        }

        public override void Menu(ToolStripItemCollection items)
        {
            items.Add(Ui.Item("Яркость…", () => BrightnessPopup.Open()));

            var w = Ui.Sub("Тёплый экран");
            string mode = S("Warm", "off");
            Action<string> set = v => { Cfg.Set(K("Warm"), v); Cfg.Save(); if (v != "off") Gamma.EnsureRange(); ApplyWarm(); };
            w.DropDownItems.Add(Ui.Item("Выключен", () => set("off"), mode == "off"));
            w.DropDownItems.Add(Ui.Item("Включён", () => set("on"), mode == "on"));
            w.DropDownItems.Add(Ui.Item("По расписанию (" + S("WarmFrom", "21:00") + "–" + S("WarmTo", "07:00") + ")", () => set("schedule"), mode == "schedule"));
            items.Add(w);

            var rates = Display.Rates();
            if (rates.Count > 1)
            {
                var hz = Ui.Sub("Частота экрана");
                int cur = Display.Current();
                foreach (int r in rates)
                {
                    int rr = r;
                    hz.DropDownItems.Add(Ui.Item(r + " Гц", () => Display.Set(rr), r == cur));
                }
                items.Add(hz);
            }
        }

        List<MonitorCtl> mons;
        List<int> ratesCached;

        bool monLoading;

        void ReleaseMonitors()
        {
            if (mons != null) foreach (var m in mons) if (m.Physical != IntPtr.Zero) Brightness.DestroyPhysicalMonitor(m.Physical);
            mons = null;
        }

        public override void Flyout(FPage p)
        {
            // Опрос мониторов (DDC/WMI) медленный: делаем его в фоне, пока показываем прошлые значения.
            if ((p.Fresh || mons == null) && !monLoading)
            {
                monLoading = true;
                List<MonitorCtl> fresh = null; List<int> rates = null;
                Background(() =>
                {
                    try { fresh = Brightness.List(); } catch { fresh = new List<MonitorCtl>(); }
                    try { rates = Display.Rates(); } catch { }
                }, () => { ReleaseMonitors(); mons = fresh; ratesCached = rates; monLoading = false; });
            }
            if (mons != null && mons.Count > 0)
            {
                var m0 = mons[0];
                p.Slider("\uE706", null, m0.Min, m0.Max, m0.Value, v => { m0.Value = v; m0.SetAsync(v); });
            }
            if (mons != null && mons.Count > 1)
                p.Tile("\uE7F4", "Мониторы", mons.Count + " шт.", false, null, pg =>
                {
                    foreach (var m in mons) { var mm = m; pg.Slider("\uE706", m.Name, m.Min, m.Max, m.Value, v => { mm.Value = v; mm.SetAsync(v); }); }
                });

            string mode = S("Warm", "off");
            Action<string> set = v => { Cfg.Set(K("Warm"), v); Cfg.Save(); if (v != "off") Gamma.EnsureRange(); ApplyWarm(); };
            p.Tile("\uE708", "Тёплый экран", mode == "schedule" ? S("WarmFrom", "21:00") + "–" + S("WarmTo", "07:00") : WarmNow ? "Вкл" : "Выкл", WarmNow,
                () => set(WarmNow ? "off" : "on"),
                pg =>
                {
                    string md = S("Warm", "off");
                    pg.Item("Выключен", () => set("off"), md == "off");
                    pg.Item("Включён", () => set("on"), md == "on");
                    pg.Item("По расписанию", () => set("schedule"), md == "schedule", null, S("WarmFrom", "21:00") + "–" + S("WarmTo", "07:00"));
                    pg.Header("Оттенок");
                    foreach (int k in new[] { 5000, 4000, 3400, 2800 })
                    {
                        int kk = k;
                        pg.Item(k + " K" + (k == 5000 ? " — слабый" : k == 2800 ? " — сильный" : ""), () => { Cfg.Set(K("WarmK"), kk); Cfg.Save(); ApplyWarm(); }, I("WarmK", 4000, 2500, 6500) == k);
                    }
                });

            if (ratesCached != null && ratesCached.Count > 1)
            {
                int cur = Display.Current();
                p.Tile("\uE7F4", "Частота", cur + " Гц", false, null, pg =>
                {
                    int c = Display.Current();
                    foreach (int r in Display.Rates()) { int rr = r; pg.Item(r + " Гц", () => Display.Set(rr), r == c); }
                    pg.Header("Автоматически");
                    pg.Item("Макс. от сети, " + I("HzBattery", 60, 30, 500) + " Гц на батарее", () =>
                    {
                        Cfg.Set(K("AutoHz"), !B("AutoHz", false)); Cfg.Save();
                        if (B("AutoHz", false)) Display.ApplyForPower(Native.OnAc, I("HzBattery", 60, 30, 500));
                    }, B("AutoHz", false));
                });
            }
        }

        public override void Settings(Page p)
        {
            p.Header("Тёплый экран");
            p.Choice(K("Warm"), "Режим", new[] { "off", "on", "schedule" }, new[] { "Выключен", "Включён", "По расписанию" }, "off");
            p.Text(K("WarmFrom"), "Включать в (ЧЧ:ММ)", "21:00");
            p.Text(K("WarmTo"), "Выключать в (ЧЧ:ММ)", "07:00");
            p.Int(K("WarmK"), "Цветовая температура, K (меньше — теплее)", 2500, 6500, 4000);
            p.Note("Не включайте одновременно с «Ночным светом» Windows. Для сильного оттенка (ниже ~3500 K) после первого включения может понадобиться перезагрузка: Windows по умолчанию ограничивает гамму.");
            p.Header("Частота обновления");
            p.Bool(K("AutoHz"), "Менять частоту основного экрана: максимальная от сети, низкая на батарее", false);
            p.Int(K("HzBattery"), "Частота на батарее, Гц", 30, 500, 60);
            var rates = Display.Rates();
            if (rates.Count > 0) p.Note("Доступно: " + string.Join(", ", rates) + " Гц.");
        }
    }

    // ------------------------------------------------ частота обновления
    static class Display
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);
        const int ENUM_CURRENT = -1, DM_DISPLAYFREQUENCY = 0x400000, CDS_UPDATEREGISTRY = 1;

        static string Dev { get { return Screen.PrimaryScreen.DeviceName; } }

        static DEVMODE New() { var d = new DEVMODE(); d.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)); return d; }

        public static int Current()
        {
            var d = New();
            return EnumDisplaySettings(Dev, ENUM_CURRENT, ref d) ? d.dmDisplayFrequency : 0;
        }

        // Частоты, доступные при текущем разрешении.
        public static List<int> Rates()
        {
            var r = new SortedSet<int>();
            var cur = New();
            if (!EnumDisplaySettings(Dev, ENUM_CURRENT, ref cur)) return r.ToList();
            var d = New();
            for (int i = 0; EnumDisplaySettings(Dev, i, ref d); i++)
            {
                if (d.dmPelsWidth == cur.dmPelsWidth && d.dmPelsHeight == cur.dmPelsHeight && d.dmBitsPerPel == cur.dmBitsPerPel && d.dmDisplayFrequency > 1)
                    r.Add(d.dmDisplayFrequency);
                d = New();
            }
            return r.ToList();
        }

        public static void Set(int hz)
        {
            var d = New();
            if (!EnumDisplaySettings(Dev, ENUM_CURRENT, ref d) || d.dmDisplayFrequency == hz) return;
            d.dmDisplayFrequency = hz;
            d.dmFields = DM_DISPLAYFREQUENCY;
            int rc = ChangeDisplaySettingsEx(Dev, ref d, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
            if (rc != 0) Log.Write("Смена частоты на " + hz + " Гц: код " + rc);
        }

        public static void ApplyForPower(bool ac, int batteryHz)
        {
            var rates = Rates();
            if (rates.Count < 2) return;
            int target = ac ? rates.Max() : rates.Where(r => r >= batteryHz).DefaultIfEmpty(rates.Min()).Min();
            Set(target);
        }
    }

    // ------------------------------------------------ тёплый оттенок
    static class Gamma
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RAMP
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] Red;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] Green;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] Blue;
        }
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string device, string output, IntPtr init);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, ref RAMP ramp);

        // Снимаем ограничение Windows на диапазон гаммы (нужны права администратора).
        public static void EnsureRange()
        {
            try
            {
                using (var k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM"))
                    if (!Equals(k.GetValue("GdiIcmGammaRange"), 256)) k.SetValue("GdiIcmGammaRange", 256, RegistryValueKind.DWord);
            }
            catch (Exception ex) { Log.Write("GdiIcmGammaRange", ex); }
        }

        public static void Reset() { Apply(6500); }

        public static void Apply(int kelvin)
        {
            double r, g, b;
            KelvinToRgb(kelvin, out r, out g, out b);
            var ramp = new RAMP { Red = new ushort[256], Green = new ushort[256], Blue = new ushort[256] };
            for (int i = 0; i < 256; i++)
            {
                ramp.Red[i] = (ushort)Math.Min(65535, i * 257 * r);
                ramp.Green[i] = (ushort)Math.Min(65535, i * 257 * g);
                ramp.Blue[i] = (ushort)Math.Min(65535, i * 257 * b);
            }
            foreach (var s in Screen.AllScreens)
            {
                IntPtr dc = CreateDC(null, s.DeviceName, null, IntPtr.Zero);
                if (dc == IntPtr.Zero) continue;
                if (!SetDeviceGammaRamp(dc, ref ramp)) Log.Write("SetDeviceGammaRamp отклонён для " + s.DeviceName + " (" + kelvin + " K)");
                DeleteDC(dc);
            }
        }

        // Приближение Таннера Хелланда; 6500 K ≈ белый.
        static void KelvinToRgb(int k, out double r, out double g, out double b)
        {
            if (k >= 6500) { r = g = b = 1; return; }
            double t = k / 100.0;
            r = 1;
            g = Clamp((99.4708025861 * Math.Log(t) - 161.1195681661) / 255);
            b = t <= 19 ? 0 : Clamp((138.5177312231 * Math.Log(t - 10) - 305.0447927307) / 255);
        }

        static double Clamp(double v) { return Math.Max(0, Math.Min(1, v)); }
    }

    // ------------------------------------------------ яркость
    class MonitorCtl
    {
        public string Name;
        public int Min, Max, Value;
        public IntPtr Physical;   // DDC/CI; IntPtr.Zero — встроенный экран через WMI
        readonly object gate = new object();
        int pending = -1;

        public void SetAsync(int v)
        {
            lock (gate)
            {
                bool start = pending < 0;
                pending = v;
                if (!start) return;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                while (true)
                {
                    int val;
                    lock (gate) { val = pending; if (val < 0) return; }
                    try
                    {
                        if (Physical != IntPtr.Zero) Brightness.SetMonitorBrightness(Physical, (uint)val);
                        else Brightness.SetWmi(val);
                    }
                    catch (Exception ex) { Log.Write("Яркость " + Name, ex); }
                    lock (gate) { if (pending == val) { pending = -1; return; } }
                }
            });
        }
    }

    static class Brightness
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PHYSICAL_MONITOR { public IntPtr hPhysicalMonitor; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription; }
        delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMon, out uint count);
        [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMon, uint count, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll")] public static extern bool DestroyPhysicalMonitor(IntPtr h);
        [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll")] public static extern bool SetMonitorBrightness(IntPtr h, uint v);

        public static List<MonitorCtl> List()
        {
            var r = new List<MonitorCtl>();
            // Встроенный экран ноутбука
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                    foreach (ManagementObject o in s.Get())
                    {
                        r.Add(new MonitorCtl { Name = "Экран ноутбука", Min = 0, Max = 100, Value = Convert.ToInt32(o["CurrentBrightness"]) });
                        o.Dispose();
                        break;
                    }
            }
            catch { }

            // Внешние мониторы по DDC/CI
            var mons = new List<IntPtr>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, dc, rc, d) => { mons.Add(h); return true; }, IntPtr.Zero);
            foreach (var hm in mons)
            {
                uint n;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out n) || n == 0) continue;
                var arr = new PHYSICAL_MONITOR[n];
                if (!GetPhysicalMonitorsFromHMONITOR(hm, n, arr)) continue;
                foreach (var pm in arr)
                {
                    uint mn, cur, mx;
                    if (GetMonitorBrightness(pm.hPhysicalMonitor, out mn, out cur, out mx) && mx > mn)
                        r.Add(new MonitorCtl { Name = string.IsNullOrEmpty(pm.szPhysicalMonitorDescription) ? "Монитор" : pm.szPhysicalMonitorDescription, Min = (int)mn, Max = (int)mx, Value = (int)cur, Physical = pm.hPhysicalMonitor });
                    else DestroyPhysicalMonitor(pm.hPhysicalMonitor);
                }
            }
            return r;
        }

        public static void SetWmi(int v)
        {
            using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods"))
                foreach (ManagementObject o in s.Get())
                {
                    o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)v });
                    o.Dispose();
                    break;
                }
        }
    }

    // Окошко с ползунками у курсора; закрывается при потере фокуса.
    class BrightnessPopup : Form
    {
        static BrightnessPopup inst;
        readonly List<MonitorCtl> mons;

        public static void Open()
        {
            if (inst != null && !inst.IsDisposed) { inst.Activate(); return; }
            inst = new BrightnessPopup();
            inst.Show();
            inst.Activate();
        }

        BrightnessPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9.5f);
            bool dark = Ui.Dark;
            BackColor = dark ? Color.FromArgb(0x2B, 0x2B, 0x2B) : Color.FromArgb(0xF7, 0xF7, 0xF7);
            ForeColor = dark ? Color.White : Color.Black;
            Padding = new Padding(14);

            mons = Brightness.List();
            var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
            Controls.Add(t);
            if (mons.Count == 0) t.Controls.Add(new Label { Text = "Нет мониторов с регулировкой яркости", AutoSize = true });
            foreach (var m in mons)
            {
                var mon = m;
                var lbl = new Label { Text = m.Name + ": " + m.Value, AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
                var tb = new TrackBar { Minimum = m.Min, Maximum = m.Max, Value = Math.Max(m.Min, Math.Min(m.Max, m.Value)), Width = 300, TickStyle = TickStyle.None, SmallChange = 5, LargeChange = 10 };
                tb.ValueChanged += (o, e) => { lbl.Text = mon.Name + ": " + tb.Value; mon.SetAsync(tb.Value); };
                t.Controls.Add(lbl);
                t.Controls.Add(tb);
            }
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Deactivate += (o, e) => Close();
            FormClosed += (o, e) => { foreach (var m in mons) if (m.Physical != IntPtr.Zero) Brightness.DestroyPhysicalMonitor(m.Physical); };
            Load += (o, e) =>
            {
                Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                Location = new Point(Math.Max(wa.Left, Math.Min(Cursor.Position.X - Width / 2, wa.Right - Width - 8)), wa.Bottom - Height - 8);
                Native.RoundCorners(Handle);
            };
        }
    }
}
