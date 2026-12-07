// Температура CPU/GPU в трее (перенесено из TempTray) + частота, мощность,
// признак троттлинга, журнал мин/макс за день и график за последний час.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace TrayKit
{
    class TempSensor
    {
        public string Id, Name;
        public bool IsCpu;
        public ISensor Sensor;
        public double? Value { get { var v = Sensor.Value; return v.HasValue && v.Value > 0 && v.Value < 150 ? v.Value : (double?)null; } }
    }

    class TempModule : Module
    {
        public override string Id { get { return "Temp"; } }
        public override string Title { get { return "Температура"; } }
        public override string Description { get { return "Температура процессора и видеокарты цифрами в трее. Для точной температуры CPU нужен драйвер PawnIO (pawnio.eu)."; } }
        public override HwNeeds Needs { get { return HwNeeds.Cpu | HwNeeds.Gpu; } }

        readonly TrayIcon cpuIcon, gpuIcon;
        readonly List<TempSensor> sensors = new List<TempSensor>();
        int hwVersion = -1;
        double maxClock;
        int lowClockCount;
        DateTime lastAcpi;
        double? acpiValue;
        bool hotNotified;
        double? lastCpu, lastGpu;
        string lastExtra = "";
        bool lastThrottle;

        // История для графика: последний час.
        public readonly List<KeyValuePair<DateTime, double?[]>> History = new List<KeyValuePair<DateTime, double?[]>>();
        // Мин/макс за сегодня.
        DateTime day = DateTime.Today;
        double cpuMin = double.MaxValue, cpuMax, gpuMin = double.MaxValue, gpuMax;
        DateTime lastLogWrite;

        public TempModule() { cpuIcon = NewIcon("Температура CPU"); gpuIcon = NewIcon("Температура GPU"); }

        static readonly Color DefCpu = Color.FromArgb(0x4F, 0xC3, 0xF7), DefGpu = Color.FromArgb(0x81, 0xC7, 0x84),
            DefHot = Color.FromArgb(0xFF, 0x52, 0x52), DefThrottle = Color.FromArgb(0xFF, 0xB7, 0x4D);

        protected override void Start() { hwVersion = -1; }
        protected override void Stop() { WriteLog(); }

        void Collect()
        {
            if (hwVersion == Hw.Version) return;
            hwVersion = Hw.Version;
            sensors.Clear();
            foreach (var hw in Hw.Of(HardwareType.Cpu, HardwareType.GpuNvidia, HardwareType.GpuAmd, HardwareType.GpuIntel))
            {
                Hw.Update(hw);
                foreach (var s in Hw.Sensors(hw))
                    if (s.SensorType == SensorType.Temperature)
                        sensors.Add(new TempSensor { Id = s.Identifier.ToString(), Name = hw.Name + " — " + s.Name, IsCpu = hw.HardwareType == HardwareType.Cpu, Sensor = s });
            }
        }

        public List<TempSensor> Sensors { get { Collect(); return sensors; } }

        static int Score(TempSensor t)
        {
            string n = t.Sensor.Name.ToLowerInvariant();
            var type = t.Sensor.Hardware.HardwareType;
            int sc;
            if (t.IsCpu)
            {
                if (n.Contains("tctl") || n.Contains("tdie")) sc = 100;
                else if (n.Contains("package")) sc = 90;
                else if (n.Contains("core (max)") || n.Contains("core max")) sc = 80;
                else if (n.Contains("ccd")) sc = 50;
                else sc = 10;
            }
            else
            {
                sc = type == HardwareType.GpuNvidia ? 200 : type == HardwareType.GpuAmd ? 100 : 0;
                if (n == "gpu core" || n == "gpu") sc += 50;
                else if (n.Contains("hot spot")) sc += 20;
                else sc += 10;
            }
            return sc;
        }

        TempSensor Pick(bool cpu, string id)
        {
            TempSensor best = null;
            foreach (var t in sensors)
            {
                if (t.IsCpu != cpu) continue;
                if (!string.IsNullOrEmpty(id)) { if (t.Id == id) return t; continue; }
                if (best == null || Score(t) > Score(best)) best = t;
            }
            return best;
        }

        public override void Tick(int sec)
        {
            int interval = I("IntervalSec", 2, 1, 60);
            if (sec % interval != 0 && hwVersion == Hw.Version) return;
            Collect();

            bool showCpu = B("ShowCpu", true), showGpu = B("ShowGpu", true);
            bool gpuAllowed = Native.OnAc || B("GpuOnBattery", false);
            foreach (var hw in Hw.Of(HardwareType.Cpu)) Hw.Update(hw);
            if (gpuAllowed)
                foreach (var hw in Hw.Of(HardwareType.GpuNvidia, HardwareType.GpuAmd, HardwareType.GpuIntel)) Hw.Update(hw);

            int hot = I("HotThreshold", 85, 40, 120);

            // CPU
            var tc = Pick(true, S("CpuSensor", ""));
            double? cpu = tc != null ? tc.Value : null;
            string cpuNote = "";
            if (cpu == null)
            {
                if ((DateTime.Now - lastAcpi).TotalSeconds >= 5) { acpiValue = ReadAcpi(); lastAcpi = DateTime.Now; }
                cpu = acpiValue;
                cpuNote = " (ACPI, неточно)";
            }
            string extra = CpuExtra();
            bool throttle = B("Throttle", true) && DetectThrottle();
            if (showCpu)
            {
                Color c = cpu.HasValue && cpu.Value >= hot ? C("HotColor", DefHot) : throttle ? C("ThrottleColor", DefThrottle) : C("CpuColor", DefCpu);
                cpuIcon.Set(Fmt(cpu), c, "CPU: " + Deg(cpu) + cpuNote + extra + (throttle ? "\nпохоже на троттлинг" : "") + DayLine(true));
            }
            else cpuIcon.Visible = false;

            // GPU
            double? gpu = null;
            if (gpuAllowed)
            {
                var tg = Pick(false, S("GpuSensor", ""));
                gpu = tg != null ? tg.Value : null;
            }
            if (showGpu)
            {
                Color c = gpu.HasValue && gpu.Value >= hot ? C("HotColor", DefHot) : C("GpuColor", DefGpu);
                gpuIcon.Set(gpuAllowed ? Fmt(gpu) : "··", c, gpuAllowed ? "GPU: " + Deg(gpu) + DayLine(false) : "GPU: не опрашивается на батарее");
            }
            else gpuIcon.Visible = false;

            lastCpu = cpu; lastGpu = gpu; lastExtra = extra.TrimStart(' ', '·'); lastThrottle = throttle;
            Record(cpu, gpu);

            if (B("HotNotify", false))
            {
                bool isHot = (cpu ?? 0) >= hot || (gpu ?? 0) >= hot;
                if (isHot && !hotNotified) (showCpu ? cpuIcon : gpuIcon).Balloon("Перегрев", "CPU " + Deg(cpu) + ", GPU " + Deg(gpu), ToolTipIcon.Warning);
                if ((cpu ?? 0) < hot - 5 && (gpu ?? 0) < hot - 5) hotNotified = false; else if (isHot) hotNotified = true;
            }
        }

        static string Fmt(double? v) { return v.HasValue ? Math.Round(v.Value).ToString("0") : "--"; }
        static string Deg(double? v) { return v.HasValue ? Math.Round(v.Value) + " °C" : "нет данных"; }

        // Средняя частота ядер и мощность пакета.
        double avgClock;
        string CpuExtra()
        {
            double sum = 0; int n = 0; double? power = null;
            foreach (var hw in Hw.Of(HardwareType.Cpu))
                foreach (var s in Hw.Sensors(hw))
                {
                    if (!s.Value.HasValue) continue;
                    if (s.SensorType == SensorType.Clock && s.Name.StartsWith("Core", StringComparison.OrdinalIgnoreCase) && s.Value.Value > 100) { sum += s.Value.Value; n++; }
                    if (s.SensorType == SensorType.Power && s.Name.IndexOf("Package", StringComparison.OrdinalIgnoreCase) >= 0) power = s.Value.Value;
                }
            avgClock = n > 0 ? sum / n : 0;
            string r = "";
            if (avgClock > 0) r += " · " + (avgClock / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " ГГц";
            if (power.HasValue) r += " · " + Math.Round(power.Value) + " Вт";
            return r;
        }

        // Троттлинг: процессор нагружен, а частота заметно ниже максимальной из виденных.
        readonly CpuMeter load = new CpuMeter();
        bool DetectThrottle()
        {
            double l = load.Sample();
            if (avgClock <= 0) return false;
            if (avgClock > maxClock) maxClock = avgClock;
            bool low = l > 60 && avgClock < maxClock * 0.6;
            lowClockCount = low ? lowClockCount + 1 : 0;
            return lowClockCount >= 3;
        }

        static double? ReadAcpi()
        {
            double? max = null;
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\cimv2", "SELECT HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation"))
                    foreach (ManagementObject o in s.Get())
                    {
                        double c = Convert.ToDouble(o["HighPrecisionTemperature"]) / 10.0 - 273.15;
                        if (c > 1 && c < 150 && (max == null || c > max)) max = c;
                        o.Dispose();
                    }
            }
            catch { }
            return max;
        }

        // ------------------------------------------------ история и журнал
        void Record(double? cpu, double? gpu)
        {
            DateTime now = DateTime.Now;
            History.Add(new KeyValuePair<DateTime, double?[]>(now, new[] { cpu, gpu }));
            int drop = 0;
            while (drop < History.Count && (now - History[drop].Key).TotalMinutes > 60) drop++;
            if (drop > 0) History.RemoveRange(0, drop);

            if (now.Date != day) { WriteLog(); day = now.Date; cpuMin = gpuMin = double.MaxValue; cpuMax = gpuMax = 0; }
            if (cpu.HasValue) { cpuMin = Math.Min(cpuMin, cpu.Value); cpuMax = Math.Max(cpuMax, cpu.Value); }
            if (gpu.HasValue) { gpuMin = Math.Min(gpuMin, gpu.Value); gpuMax = Math.Max(gpuMax, gpu.Value); }
            if ((now - lastLogWrite).TotalMinutes >= 10) WriteLog();
        }

        string DayLine(bool cpu)
        {
            double mn = cpu ? cpuMin : gpuMin, mx = cpu ? cpuMax : gpuMax;
            return mx > 0 ? "\nсегодня: " + Math.Round(mn) + "–" + Math.Round(mx) + " °C" : "";
        }

        void WriteLog()
        {
            lastLogWrite = DateTime.Now;
            if (!B("Log", true) || cpuMax <= 0 && gpuMax <= 0) return;
            try
            {
                string path = Path.Combine(Cfg.Dir, "temps.csv");
                var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string> { "Дата;CPU мин;CPU макс;GPU мин;GPU макс" };
                string d = day.ToString("yyyy-MM-dd");
                lines.RemoveAll(l => l.StartsWith(d));
                Func<double, string> f = v => v <= 0 || v == double.MaxValue ? "" : Math.Round(v).ToString();
                lines.Add(d + ";" + f(cpuMin) + ";" + f(cpuMax) + ";" + f(gpuMin) + ";" + f(gpuMax));
                Directory.CreateDirectory(Cfg.Dir);
                File.WriteAllLines(path, lines);
            }
            catch (Exception ex) { Log.Write("temps.csv", ex); }
        }

        // ------------------------------------------------ меню и настройки
        public override void Menu(ToolStripItemCollection items)
        {
            items.Add(Ui.Item("График температур…", () => new TempGraph(this).Show()));
        }

        public override void Flyout(FPage p)
        {
            int hot = I("HotThreshold", 85, 40, 120);
            Action graph = () => new TempGraph(this).Show();
            Color cc = lastCpu >= hot ? C("HotColor", DefHot) : lastThrottle ? C("ThrottleColor", DefThrottle) : C("CpuColor", DefCpu);
            p.Stat("CPU", Fmt(lastCpu) + "°", cc, lastThrottle ? "троттлинг" : lastExtra, graph);
            p.Stat("GPU", Native.OnAc || B("GpuOnBattery", false) ? Fmt(lastGpu) + "°" : "—", lastGpu >= hot ? C("HotColor", DefHot) : C("GpuColor", DefGpu),
                gpuMax > 0 ? "макс. сегодня " + Math.Round(gpuMax) + "°" : "", graph);
        }

        public override void Settings(Page p)
        {
            p.Bool(K("ShowCpu"), "Показывать CPU", true);
            p.Bool(K("ShowGpu"), "Показывать GPU", true);
            p.Color(K("CpuColor"), "Цвет CPU", DefCpu);
            p.Color(K("GpuColor"), "Цвет GPU", DefGpu);
            p.Color(K("HotColor"), "Цвет при перегреве", DefHot);
            p.Int(K("HotThreshold"), "Порог перегрева, °C", 40, 120, 85);
            p.Bool(K("HotNotify"), "Уведомлять о перегреве", false);
            p.Int(K("IntervalSec"), "Обновление, сек", 1, 60, 2);

            Collect();
            foreach (var hw in Hw.Of(HardwareType.Cpu, HardwareType.GpuNvidia, HardwareType.GpuAmd, HardwareType.GpuIntel)) Hw.Update(hw);
            SensorChoice(p, "CpuSensor", "Датчик CPU", true);
            SensorChoice(p, "GpuSensor", "Датчик GPU", false);

            p.Bool(K("GpuOnBattery"), "Опрашивать видеокарту на батарее", false);
            p.Note("Опрос дискретной видеокарты может не давать ей уснуть и сокращает время работы от батареи, поэтому на батарее он по умолчанию выключен.");
            p.Bool(K("Throttle"), "Подсвечивать CPU при троттлинге (нагрузка высокая, а частота упала)", true);
            p.Color(K("ThrottleColor"), "Цвет при троттлинге", DefThrottle);
            p.Bool(K("Log"), "Записывать мин/макс за день в temps.csv", true);
        }

        void SensorChoice(Page p, string key, string label, bool cpu)
        {
            var ids = new List<string> { "" };
            var names = new List<string> { "Авто" };
            foreach (var t in sensors)
                if (t.IsCpu == cpu)
                {
                    ids.Add(t.Id);
                    var v = t.Value;
                    names.Add(t.Name + (v.HasValue ? "  (" + Math.Round(v.Value) + " °C)" : "  (нет данных)"));
                }
            p.Choice(K(key), label, ids.ToArray(), names.ToArray(), "");
        }
    }

    // Окно с графиком за последний час.
    class TempGraph : Form
    {
        readonly TempModule m;
        readonly Timer t = new Timer { Interval = 2000 };

        public TempGraph(TempModule m)
        {
            this.m = m;
            Text = "TrayKit — температура за последний час";
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(720, 320);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(0x1E, 0x1E, 0x1E);
            ResizeRedraw = true;
            Icon = SystemIcons.Application;
            t.Tick += (o, e) => Invalidate();
            t.Start();
            FormClosed += (o, e) => t.Dispose();
            HandleCreated += (o, e) => Native.DarkTitle(Handle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(44, 16, ClientSize.Width - 60, ClientSize.Height - 44);
            var h = m.History;
            double lo = 30, hi = 100;
            foreach (var p in h) foreach (var v in p.Value) if (v.HasValue) { lo = Math.Min(lo, Math.Floor(v.Value / 10) * 10); hi = Math.Max(hi, Math.Ceiling(v.Value / 10) * 10); }

            using (var grid = new Pen(Color.FromArgb(0x3A, 0x3A, 0x3A)))
            using (var txt = new SolidBrush(Color.FromArgb(0xB0, 0xB0, 0xB0)))
            {
                for (double y = lo; y <= hi; y += 10)
                {
                    float py = (float)(r.Bottom - (y - lo) / (hi - lo) * r.Height);
                    g.DrawLine(grid, r.Left, py, r.Right, py);
                    g.DrawString(y.ToString("0"), Font, txt, 8, py - 8);
                }
                for (int min = 0; min <= 60; min += 10)
                {
                    float px = r.Right - min / 60f * r.Width;
                    g.DrawLine(grid, px, r.Top, px, r.Bottom);
                    g.DrawString(min == 0 ? "сейчас" : "−" + min + " мин", Font, txt, px - 18, r.Bottom + 6);
                }
            }

            DateTime now = DateTime.Now;
            Color[] colors = { Cfg.GetColor("Temp.CpuColor", Color.FromArgb(0x4F, 0xC3, 0xF7)), Cfg.GetColor("Temp.GpuColor", Color.FromArgb(0x81, 0xC7, 0x84)) };
            string[] names = { "CPU", "GPU" };
            for (int s = 0; s < 2; s++)
            {
                var pts = new List<PointF>();
                foreach (var p in h)
                {
                    var v = p.Value[s];
                    if (!v.HasValue) continue;
                    float px = (float)(r.Right - (now - p.Key).TotalMinutes / 60 * r.Width);
                    float py = (float)(r.Bottom - (v.Value - lo) / (hi - lo) * r.Height);
                    pts.Add(new PointF(px, py));
                }
                using (var pen = new Pen(colors[s], 2f))
                    if (pts.Count > 1) g.DrawLines(pen, pts.ToArray());
                using (var b = new SolidBrush(colors[s]))
                using (var bold = new Font(Font, FontStyle.Bold))
                    g.DrawString(names[s], bold, b, r.Left + 8 + s * 50, r.Top + 4);
            }
        }
    }
}
