// Батарея: процент, мощность заряда/разряда, износ, оставшееся время; схемы и режимы питания.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace TrayKit
{
    class BatteryModule : Module
    {
        public override string Id { get { return "Battery"; } }
        public override string Title { get { return "Батарея и питание"; } }
        public override string Description { get { return "Точный процент заряда, мощность заряда/разряда в ваттах, износ батареи и быстрое переключение схем и режимов питания."; } }
        public override HwNeeds Needs { get { return HwNeeds.Battery; } }

        readonly TrayIcon icon;
        bool lowNotified;
        List<KeyValuePair<Guid, string>> plansCached;

        void SetSaver(bool on)
        {
            if (!PowerPlans.SetSaver(on))
            {
                Osd.Show("Windows не дала переключить экономию энергии");
                return;
            }
            Osd.Show("Экономия энергии " + (on ? "включена" : "выключена"));
        }
        bool hasBattery, lastAc;
        double lastPct;
        double? lastRate;
        Color lastColor = Color.White;
        static readonly Color DefNorm = Color.FromArgb(0xE0, 0xE0, 0xE0), DefCharge = Color.FromArgb(0x81, 0xC7, 0x84), DefLow = Color.FromArgb(0xFF, 0x52, 0x52);

        public BatteryModule() { icon = NewIcon("Батарея"); }

        public override void Tick(int sec)
        {
            if (sec % I("IntervalSec", 5, 1, 60) != 0) return;
            var ps = Native.Power();
            if (ps.BatteryFlag == 128 || ps.BatteryLifePercent == 255) { icon.Visible = false; return; }   // батареи нет

            bool ac = ps.ACLineStatus != 0;
            double pct = ps.BatteryLifePercent;
            double? rate = null, wear = null, chargeLevel = null;
            TimeSpan? left = null;
            foreach (var hw in Hw.Of(HardwareType.Battery))
            {
                Hw.Update(hw);
                foreach (var s in Hw.Sensors(hw))
                {
                    if (!s.Value.HasValue) continue;
                    string n = s.Name.ToLowerInvariant();
                    float v = s.Value.Value;
                    if (s.SensorType == SensorType.Level && n.Contains("charge")) chargeLevel = v;
                    else if (s.SensorType == SensorType.Level && n.Contains("degradation")) wear = v;
                    else if (s.SensorType == SensorType.Power && Math.Abs(v) > 0.05 && (n.Contains("discharge") || n.Contains("charge"))) rate = n.Contains("discharge") ? -Math.Abs(v) : Math.Abs(v);
                    else if (s.SensorType == SensorType.TimeSpan && v > 0) left = TimeSpan.FromSeconds(v);
                }
            }
            if (chargeLevel.HasValue) pct = chargeLevel.Value;
            if (left == null && !ac && ps.BatteryLifeTime > 0) left = TimeSpan.FromSeconds(ps.BatteryLifeTime);

            int low = I("Low", 20, 5, 50);
            bool charging = ac && pct < 99.5;
            Color c = !ac && pct <= low ? C("LowColor", DefLow) : charging ? C("ChargeColor", DefCharge) : C("Color", DefNorm);

            string text;
            string mode = S("Show", "pct");
            if ((mode == "watts" || mode == "auto" && !ac) && rate.HasValue && Math.Abs(rate.Value) >= 0.05)
                text = Math.Abs(rate.Value) < 10 ? Math.Abs(rate.Value).ToString("0.0", CultureInfo.InvariantCulture) : Math.Round(Math.Abs(rate.Value)).ToString("0");
            else text = Math.Min(99, Math.Round(pct)).ToString("0");

            string tip = "Батарея " + pct.ToString("0.#", CultureInfo.InvariantCulture) + " %" + (ac ? (charging ? " · заряжается" : " · от сети") : "");
            if (rate.HasValue && Math.Abs(rate.Value) >= 0.05) tip += "\n" + (rate.Value < 0 ? "разряд " : "заряд ") + Math.Abs(rate.Value).ToString("0.0", CultureInfo.InvariantCulture) + " Вт";
            if (left.HasValue && !ac) tip += " · осталось " + (int)left.Value.TotalHours + " ч " + left.Value.Minutes + " мин";
            if (wear.HasValue) tip += "\nизнос " + Math.Round(wear.Value) + " %";
            hasBattery = true; lastAc = ac; lastPct = pct; lastRate = rate; lastColor = c;
            if (B("ShowIcon", true)) icon.Set(text, c, tip); else icon.Visible = false;

            if (!ac && pct <= low && !lowNotified && B("LowNotify", true))
            {
                lowNotified = true;
                if (B("ShowIcon", true)) icon.Balloon("Батарея разряжается", "Осталось " + Math.Round(pct) + " %", ToolTipIcon.Warning);
                else Osd.Show("Батарея: " + Math.Round(pct) + " %");
            }
            if (ac || pct > low + 3) lowNotified = false;
        }

        public override void Menu(ToolStripItemCollection items)
        {
            var plans = Ui.Sub("Схема питания");
            Guid active = PowerPlans.Active();
            foreach (var p in PowerPlans.List())
            {
                Guid g = p.Key;
                plans.DropDownItems.Add(Ui.Item(p.Value, () => PowerPlans.SetActive(g), g == active));
            }
            if (plans.DropDownItems.Count > 0) items.Add(plans);

            Guid? overlay = PowerPlans.Overlay();
            if (overlay.HasValue)
            {
                var modes = Ui.Sub("Режим питания");
                foreach (var m in PowerPlans.Overlays)
                {
                    Guid g = m.Key;
                    modes.DropDownItems.Add(Ui.Item(m.Value, () => PowerPlans.SetOverlay(g), g == overlay.Value));
                }
                items.Add(modes);
            }
            bool sv = PowerPlans.SaverOn;
            items.Add(Ui.Item("Экономия энергии", () => SetSaver(!sv), sv));
        }

        public override void Flyout(FPage p)
        {
            if (hasBattery)
            {
                string sub = lastRate.HasValue && Math.Abs(lastRate.Value) >= 0.05
                    ? (lastRate.Value < 0 ? "−" : "+") + Math.Abs(lastRate.Value).ToString("0.0", CultureInfo.InvariantCulture) + " Вт"
                    : lastAc ? "от сети" : "";
                p.Stat("Батарея", Math.Round(lastPct) + " %", lastColor, sub, () => System.Diagnostics.Process.Start("ms-settings:batterysaver"));
            }
            if (p.Fresh || plansCached == null) plansCached = PowerPlans.List();
            Guid? overlay = PowerPlans.Overlay();
            bool saver = PowerPlans.SaverOn;
            string cur = null;
            if (overlay.HasValue) foreach (var o in PowerPlans.Overlays) if (o.Key == overlay.Value) cur = o.Value;
            if (cur == null) { Guid a = PowerPlans.Active(); foreach (var pl in plansCached) if (pl.Key == a) cur = pl.Value; }
            // Плитка включает и выключает экономию энергии, стрелка открывает режимы и схемы.
            p.Tile("\uEBA8", "Питание", saver ? "Экономия" : cur ?? "", saver, () => SetSaver(!PowerPlans.SaverOn), pg =>
            {
                bool sv = PowerPlans.SaverOn;
                pg.Item("Экономия энергии", () => SetSaver(!sv), sv, "\uEC48");
                Guid? ov = PowerPlans.Overlay();
                if (ov.HasValue)
                {
                    pg.Header(sv ? "Режим питания · выбор режима выключит экономию" : "Режим питания");
                    foreach (var m in PowerPlans.Overlays)
                    {
                        Guid g = m.Key;
                        pg.Item(m.Value, () =>
                        {
                            // Пока включена экономия, Windows держит свой режим и не даёт его сменить.
                            if (PowerPlans.SaverOn) { PowerPlans.SetSaver(false); System.Threading.Thread.Sleep(300); }
                            PowerPlans.SetOverlay(g);
                        }, !sv && g == ov.Value);
                    }
                }
                pg.Header("Схема питания");
                Guid act = PowerPlans.Active();
                foreach (var pl in plansCached) { Guid g = pl.Key; pg.Item(pl.Value, () => PowerPlans.SetActive(g), g == act); }
                pg.Item("Параметры экономии энергии", () => System.Diagnostics.Process.Start("ms-settings:batterysaver"), false, "\uE713").CloseAfter = true;
                pg.Item("Параметры питания Windows", () => System.Diagnostics.Process.Start("ms-settings:powersleep"), false, "\uE713").CloseAfter = true;
            });
        }

        public override void Settings(Page p)
        {
            p.Bool(K("ShowIcon"), "Показывать иконку батареи", true);
            p.Choice(K("Show"), "В иконке", new[] { "pct", "watts", "auto" }, new[] { "Процент заряда", "Мощность, Вт", "Процент от сети, ватты на батарее" }, "pct");
            p.Color(K("Color"), "Цвет", DefNorm);
            p.Color(K("ChargeColor"), "Цвет при зарядке", DefCharge);
            p.Color(K("LowColor"), "Цвет при низком заряде", DefLow);
            p.Int(K("Low"), "Низкий заряд, %", 5, 50, 20);
            p.Bool(K("LowNotify"), "Предупреждать о низком заряде", true);
            p.Int(K("IntervalSec"), "Обновление, сек", 1, 60, 5);
            p.Note("Схемы и режимы питания переключаются в меню иконки.");
        }
    }

    static class PowerPlans
    {
        [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint flags, uint index, byte[] buffer, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, byte[] buffer, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid g);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid g);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        public static readonly KeyValuePair<Guid, string>[] Overlays =
        {
            new KeyValuePair<Guid, string>(new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"), "Максимальная экономия энергии"),
            new KeyValuePair<Guid, string>(Guid.Empty, "Сбалансированный"),
            new KeyValuePair<Guid, string>(new Guid("ded574b5-45a0-4f42-8737-46345c09c238"), "Максимальная производительность"),
        };

        public static List<KeyValuePair<Guid, string>> List()
        {
            var r = new List<KeyValuePair<Guid, string>>();
            try
            {
                for (uint i = 0; ; i++)
                {
                    var buf = new byte[16];
                    uint size = 16;
                    if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16 /*ACCESS_SCHEME*/, i, buf, ref size) != 0) break;
                    var g = new Guid(buf);
                    r.Add(new KeyValuePair<Guid, string>(g, Name(g)));
                }
            }
            catch (Exception ex) { Log.Write("PowerEnumerate", ex); }
            return r;
        }

        static string Name(Guid g)
        {
            uint size = 0;
            PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, null, ref size);
            if (size == 0) return g.ToString();
            var buf = new byte[size];
            if (PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0) return g.ToString();
            return System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0');
        }

        public static Guid Active()
        {
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return Guid.Empty;
            var g = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
            LocalFree(p);
            return g;
        }

        public static void SetActive(Guid g) { PowerSetActiveScheme(IntPtr.Zero, ref g); }

        // Режимы питания Windows 10/11 (ползунок «Режим питания»). Работают только со схемой «Сбалансированная».
        public static Guid? Overlay()
        {
            try { Guid g; return PowerGetEffectiveOverlayScheme(out g) == 0 ? g : (Guid?)null; }
            catch { return null; }
        }

        // Экономия энергии (Windows 11) / экономия заряда (Windows 10).
        // Состояние: реестр EnergySaverState, иначе флаг SystemStatusFlag. Переключение — через
        // WNF-событие, которое публикует сама Windows (так же делает G-Helper).
        [DllImport("ntdll.dll")] static extern int RtlPublishWnfStateData(ulong name, IntPtr type, byte[] buf, int len, IntPtr scope);
        const ulong WnfEnergySaver = 0x41C6013DA3BC3075;
        static bool? saverWanted;
        static DateTime saverAt;

        public static bool SaverOn
        {
            get
            {
                // Windows применяет переключение не мгновенно — пару секунд показываем то, что выбрали.
                if (saverWanted.HasValue && (DateTime.Now - saverAt).TotalSeconds < 3) return saverWanted.Value;
                try
                {
                    object v = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\System\CurrentControlSet\Control\Power", "EnergySaverState", null);
                    if (v is int) return (int)v == 1;
                }
                catch { }
                return Native.Power().SystemStatusFlag != 0;
            }
        }

        public static bool SetSaver(bool on)
        {
            int rc;
            try { rc = RtlPublishWnfStateData(WnfEnergySaver, IntPtr.Zero, BitConverter.GetBytes(on ? 1 : 2), 4, IntPtr.Zero); }
            catch (Exception ex) { Log.Write("EnergySaver", ex); return false; }
            if (rc != 0) { Log.Write("EnergySaver: NTSTATUS 0x" + rc.ToString("X8")); return false; }
            saverWanted = on; saverAt = DateTime.Now;
            return true;
        }

        public static void SetOverlay(Guid g)
        {
            uint rc = PowerSetActiveOverlayScheme(g);
            if (rc != 0) throw new Exception("Windows не дала сменить режим питания (код " + rc + "). Режимы работают только со схемой «Сбалансированная».");
        }
    }
}
