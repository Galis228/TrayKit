// Общий доступ к датчикам LibreHardwareMonitor. Открываются только те группы
// железа, которые нужны включённым модулям, и каждое устройство обновляется
// не чаще одного раза за тик, даже если его читают несколько модулей.
// Само обновление (драйвер, NVAPI, батарея) идёт в фоновом потоке: интерфейс не ждёт датчики,
// а модули читают значения, полученные на прошлом обновлении.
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

        static readonly object gate = new object();
        static readonly List<IHardware> wanted = new List<IHardware>();
        static readonly System.Threading.AutoResetEvent kick = new System.Threading.AutoResetEvent(false);
        static System.Threading.Thread worker;

        public static string Error;
        // Меняется при каждом переоткрытии — модули по нему пересобирают списки датчиков.
        public static int Version;

        public static void Configure(HwNeeds needs)
        {
            if (needs == open && (pc != null || needs == HwNeeds.None)) return;
            lock (gate) ConfigureLocked(needs);
        }

        static void ConfigureLocked(HwNeeds needs)
        {
            CloseLocked();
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
            lock (wanted) if (!wanted.Contains(hw)) wanted.Add(hw);
            if (worker == null)
            {
                worker = new System.Threading.Thread(Work) { IsBackground = true, Name = "Hw", Priority = System.Threading.ThreadPriority.BelowNormal };
                worker.Start();
            }
            kick.Set();
        }

        static void Work()
        {
            while (true)
            {
                kick.WaitOne();
                IHardware[] list;
                lock (wanted) { list = wanted.ToArray(); wanted.Clear(); }
                lock (gate)
                {
                    if (pc == null) continue;
                    foreach (var hw in list)
                        try
                        {
                            hw.Update();
                            foreach (var sub in hw.SubHardware) sub.Update();
                        }
                        catch { }
                }
            }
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

        public static void Close() { lock (gate) CloseLocked(); }

        static void CloseLocked()
        {
            lock (wanted) wanted.Clear();
            if (pc != null) try { pc.Close(); } catch { }
            pc = null;
            updatedAt.Clear();
            open = HwNeeds.None;
        }
    }
}
