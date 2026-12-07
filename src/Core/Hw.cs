// Общий доступ к датчикам LibreHardwareMonitor. Открываются только те группы
// железа, которые нужны включённым модулям, и каждое устройство обновляется
// не чаще одного раза за тик, даже если его читают несколько модулей.
using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;

namespace TrayKit
{
    [Flags]
    enum HwNeeds { None = 0, Cpu = 1, Gpu = 2, Battery = 4, Storage = 8 }

    static class Hw
    {
        static Computer pc;
        static HwNeeds open = HwNeeds.None;
        static int tick;
        static readonly Dictionary<IHardware, int> updatedAt = new Dictionary<IHardware, int>();

        public static string Error;
        // Меняется при каждом переоткрытии — модули по нему пересобирают списки датчиков.
        public static int Version;

        public static void Configure(HwNeeds needs)
        {
            if (needs == open && (pc != null || needs == HwNeeds.None)) return;
            Close();
            open = needs;
            if (needs == HwNeeds.None) return;
            try
            {
                pc = new Computer
                {
                    IsCpuEnabled = (needs & HwNeeds.Cpu) != 0,
                    IsGpuEnabled = (needs & HwNeeds.Gpu) != 0,
                    IsBatteryEnabled = (needs & HwNeeds.Battery) != 0,
                    IsStorageEnabled = (needs & HwNeeds.Storage) != 0,
                };
                pc.Open();
                Error = null;
            }
            catch (Exception ex) { Error = ex.Message; Log.Write("LibreHardwareMonitor", ex); pc = null; }
            Version++;
        }

        public static void NextTick() { tick++; }

        public static List<IHardware> Of(params HardwareType[] types)
        {
            var r = new List<IHardware>();
            if (pc == null) return r;
            try
            {
                foreach (var hw in pc.Hardware)
                    if (Array.IndexOf(types, hw.HardwareType) >= 0) r.Add(hw);
            }
            catch { }
            return r;
        }

        public static void Update(IHardware hw)
        {
            int t;
            if (updatedAt.TryGetValue(hw, out t) && t == tick) return;
            updatedAt[hw] = tick;
            try
            {
                hw.Update();
                foreach (var sub in hw.SubHardware) sub.Update();
            }
            catch { }
        }

        // Все датчики устройства, включая вложенные.
        public static IEnumerable<ISensor> Sensors(IHardware hw)
        {
            foreach (var s in hw.Sensors) yield return s;
            foreach (var sub in hw.SubHardware)
                foreach (var s in sub.Sensors) yield return s;
        }

        public static bool IsGpu(HardwareType t)
        {
            return t == HardwareType.GpuNvidia || t == HardwareType.GpuAmd || t == HardwareType.GpuIntel;
        }

        public static void Close()
        {
            if (pc != null) try { pc.Close(); } catch { }
            pc = null;
            updatedAt.Clear();
            open = HwNeeds.None;
        }
    }
}
