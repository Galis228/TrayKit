// Загрузка процессора и памяти. Без датчиков и WMI — только GetSystemTimes и GlobalMemoryStatusEx.
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace TrayKit
{
    class LoadModule : Module
    {
        public override string Id { get { return "Load"; } }
        public override string Title { get { return "Нагрузка CPU/RAM"; } }
        public override string Description { get { return "Загрузка процессора и занятая память в процентах."; } }

        readonly TrayIcon cpuIcon, ramIcon;
        readonly CpuMeter meter = new CpuMeter();
        static readonly Color DefCpu = Color.FromArgb(0xFF, 0xD5, 0x4F), DefRam = Color.FromArgb(0xCE, 0x93, 0xD8), DefHigh = Color.FromArgb(0xFF, 0x52, 0x52);

        public LoadModule() { cpuIcon = NewIcon(); ramIcon = NewIcon(); }

        protected override void Start() { meter.Sample(); }

        public override void Tick(int sec)
        {
            int interval = I("IntervalSec", 2, 1, 60);
            if (sec % interval != 0) return;
            int high = I("High", 90, 50, 100);
            double cpu = meter.Sample();

            if (B("ShowCpu", true))
                cpuIcon.Set(Pct(cpu), cpu >= high ? C("HighColor", DefHigh) : C("CpuColor", DefCpu), "Загрузка CPU: " + Math.Round(cpu) + " %");
            else cpuIcon.Visible = false;

            if (B("ShowRam", true))
            {
                var m = Native.Memory();
                double used = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0, total = m.ullTotalPhys / 1073741824.0;
                ramIcon.Set(Pct(m.dwMemoryLoad), m.dwMemoryLoad >= high ? C("HighColor", DefHigh) : C("RamColor", DefRam),
                    "Память: " + m.dwMemoryLoad + " % · " + used.ToString("0.0", CultureInfo.InvariantCulture) + " из " + total.ToString("0.0", CultureInfo.InvariantCulture) + " ГБ");
            }
            else ramIcon.Visible = false;
        }

        // 100 % не помещается крупно — показываем «99».
        static string Pct(double v) { return Math.Min(99, Math.Round(v)).ToString("0"); }

        public override void Menu(ToolStripItemCollection items)
        {
            items.Add(Ui.Item("Диспетчер задач", () => System.Diagnostics.Process.Start("taskmgr.exe")));
        }

        public override void Settings(Page p)
        {
            p.Bool(K("ShowCpu"), "Показывать загрузку CPU", true);
            p.Bool(K("ShowRam"), "Показывать занятую память", true);
            p.Color(K("CpuColor"), "Цвет CPU", DefCpu);
            p.Color(K("RamColor"), "Цвет памяти", DefRam);
            p.Color(K("HighColor"), "Цвет при высокой нагрузке", DefHigh);
            p.Int(K("High"), "Порог высокой нагрузки, %", 50, 100, 90);
            p.Int(K("IntervalSec"), "Обновление, сек", 1, 60, 2);
        }
    }
}
