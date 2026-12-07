// Свободное место на дисках и здоровье SSD. Проверка раз в несколько минут.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace TrayKit
{
    class DiskModule : Module
    {
        public override string Id { get { return "Disk"; } }
        public override string Title { get { return "Диски"; } }
        public override string Description { get { return "Предупреждает, когда на диске мало места или SSD изнашивается. Проверяет раз в несколько минут."; } }
        public override HwNeeds Needs { get { return B("Smart", true) ? HwNeeds.Storage : HwNeeds.None; } }

        readonly TrayIcon icon;

        readonly List<string> health = new List<string>();
        int lastCheck = -100000;

        public DiskModule() { icon = NewIcon("Предупреждения о дисках"); }

        protected override void Start() { lastCheck = -100000; }

        public override void Tick(int sec)
        {
            if (sec - lastCheck < I("CheckMin", 10, 1, 120) * 60) return;
            lastCheck = sec;
            var problems = new List<string>();

            int minGb = I("MinGb", 10, 1, 1000), minPct = I("MinPct", 5, 1, 50);
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    double free = d.AvailableFreeSpace / 1073741824.0, pct = 100.0 * d.AvailableFreeSpace / d.TotalSize;
                    if (free < minGb || pct < minPct) problems.Add(d.Name.TrimEnd('\\') + " — свободно " + free.ToString("0.0") + " ГБ");
                }
                catch { }
            }

            health.Clear();
            if (B("Smart", true))
                foreach (var hw in Hw.Of(HardwareType.Storage))
                {
                    Hw.Update(hw);
                    int wear = I("WearPct", 90, 50, 100);
                    // Порог резерва — не состояние диска, а заданная производителем граница («Available Spare Threshold»).
                    float spareThreshold = 10;
                    foreach (var s in Hw.Sensors(hw))
                        if (s.Value.HasValue && s.Name.ToLowerInvariant().Contains("spare threshold")) spareThreshold = s.Value.Value;

                    foreach (var s in Hw.Sensors(hw))
                    {
                        if (!s.Value.HasValue) continue;
                        string n = s.Name.ToLowerInvariant();
                        float v = s.Value.Value;
                        if (n.Contains("threshold")) continue;
                        bool bad;
                        if (s.SensorType == SensorType.Level && n.Contains("percentage used")) bad = v >= wear;
                        else if (s.SensorType == SensorType.Level && n.Contains("available spare")) bad = v <= spareThreshold;
                        else if (s.SensorType == SensorType.Level && n.Contains("life")) bad = v <= 100 - wear;
                        else
                        {
                            if (s.SensorType == SensorType.Temperature && n == "temperature")
                                health.Add(hw.Name + ": " + Math.Round(v) + " °C");
                            continue;
                        }
                        health.Add(hw.Name + ": " + s.Name + " " + Math.Round(v) + " %");
                        if (bad) problems.Add(hw.Name + ": " + s.Name + " " + Math.Round(v) + " %");
                    }
                }

            if (problems.Count > 0) icon.Set("!", System.Drawing.Color.FromArgb(0xFF, 0xB7, 0x4D), "Диски: " + string.Join("; ", problems));
            else icon.Visible = false;
            // Каждое предупреждение — не чаще раза в сутки, даже после перезапуска программы.
            string today = DateTime.Today.ToString("yyyy-MM-dd");
            var shown = new List<string>(S("Warned", "").Split('|'));
            if (shown.Count == 0 || shown[0] != today) shown = new List<string> { today };
            bool changed = false;
            foreach (var p in problems)
            {
                string key = p.Split('—')[0].Trim();
                if (shown.Contains(key)) continue;
                shown.Add(key); changed = true;
                icon.Balloon("Диски", p, ToolTipIcon.Warning);
            }
            if (changed) { Cfg.Set(K("Warned"), string.Join("|", shown)); Cfg.Save(); }
        }

        public override void Menu(ToolStripItemCollection items)
        {
            var m = Ui.Sub("Диски");
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string root = d.Name;
                    m.DropDownItems.Add(Ui.Item(d.Name.TrimEnd('\\') + "  свободно " + (d.AvailableFreeSpace / 1073741824.0).ToString("0") + " из " + (d.TotalSize / 1073741824.0).ToString("0") + " ГБ",
                        () => System.Diagnostics.Process.Start("explorer.exe", root)));
                }
                catch { }
            }
            if (health.Count > 0) m.DropDownItems.Add(new ToolStripSeparator());
            foreach (var h in health) m.DropDownItems.Add(Ui.Info(h));
            m.DropDownItems.Add(new ToolStripSeparator());
            m.DropDownItems.Add(Ui.Item("Очистка диска", () => System.Diagnostics.Process.Start("cleanmgr.exe")));
            items.Add(m);
        }

        public override void Flyout(FPage p)
        {
            string sub = "";
            try
            {
                var sys = new DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory));
                sub = sys.Name.TrimEnd('\\') + " " + (sys.AvailableFreeSpace / 1073741824.0).ToString("0") + " ГБ своб.";
            }
            catch { }
            p.Tile("\uEDA2", "Диски", sub, false, null, pg =>
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        string root = d.Name;
                        pg.Item(d.Name.TrimEnd('\\') + (string.IsNullOrEmpty(d.VolumeLabel) ? "" : " " + d.VolumeLabel), () => System.Diagnostics.Process.Start("explorer.exe", root), false, "\uEDA2",
                            (d.AvailableFreeSpace / 1073741824.0).ToString("0") + " из " + (d.TotalSize / 1073741824.0).ToString("0") + " ГБ").CloseAfter = true;
                    }
                    catch { }
                }
                if (health.Count > 0) pg.Header("Состояние SSD");
                foreach (var h in health) pg.Info(h);
                pg.Item("Очистка диска", () => System.Diagnostics.Process.Start("cleanmgr.exe"), false, "\uE74D").CloseAfter = true;
            });
        }

        public override void Settings(Page p)
        {
            p.Int(K("MinGb"), "Предупреждать, если свободно меньше, ГБ", 1, 1000, 10);
            p.Int(K("MinPct"), "…или меньше, %", 1, 50, 5);
            p.Bool(K("Smart"), "Следить за износом и температурой SSD", true);
            p.Int(K("WearPct"), "Предупреждать при износе SSD от, %", 50, 100, 90);
            p.Int(K("CheckMin"), "Проверять раз в, мин", 1, 120, 10);
        }
    }
}
