// Вентиляторы HP Pavilion Gaming 15-ec1xxx напрямую через встроенный контроллер (EC).
// BIOS этих ноутбуков не умеет ни ручных оборотов, ни профилей охлаждения (HP WMI отвечает
// «принято», но ничего не делает), зато EC управляет вентиляторами сам.
//
// Карта регистров — из проекта paveconel (github.com/hrkcz001/paveconel, Apache-2.0),
// проверена его автором на плате Quanta G35D с BIOS F.35:
//   0x62 — режим: 0x06 ручной, 0x00 автоматический (EC);
//   0x2C/0x2D — заданная скорость CPU/GPU-вентилятора, %; 0xFF — отдать EC;
//   0xB0..0xB3 — обороты CPU и GPU (16 бит, младший байт первым);
//   0x5A — температура CPU, °C.
// Доступ к портам EC (0x62/0x66) — через модуль LpcACPIEC драйвера PawnIO из LibreHardwareMonitor.
// Писать разрешено только в три регистра выше: ошибка в другом может сбить работу EC.
using System;
using Microsoft.Win32;
using LibreHardwareMonitor.PawnIo;

namespace TrayKit
{
    static class PavilionEc
    {
        const byte Data = 0x62, Cmd = 0x66, RdEc = 0x80, WrEc = 0x81, Obf = 0x01, Ibf = 0x02;
        public const byte RegMode = 0x62, RegCpuDuty = 0x2C, RegGpuDuty = 0x2D, RegCpuTemp = 0x5A;
        public const byte ModeManual = 0x06, ModeAuto = 0x00, DutyAuto = 0xFF;

        static readonly object gate = new object();
        static LpcAcpiEc ec;
        static bool faulted;   // запись в EC не удалась даже после повторов: дальше не трогаем EC, пока не нажмут «Повторить»
        static int readFails;  // подряд неудачных чтений

        public static string Model, Bios, Error;

        // Только модели, для которых известна карта регистров.
        public static bool IsSupportedModel()
        {
            try
            {
                const string key = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
                Model = Registry.GetValue(key, "SystemProductName", "") as string ?? "";
                Bios = Registry.GetValue(key, "BIOSVersion", "") as string ?? "";
                string maker = Registry.GetValue(key, "SystemManufacturer", "") as string ?? "";
                return maker.IndexOf("HP", StringComparison.OrdinalIgnoreCase) >= 0
                    && Model.IndexOf("15-ec1", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        // Открыть EC и проверить, что он отвечает правдоподобно.
        public static bool Open()
        {
            lock (gate)
            {
                if (faulted) return false;
                if (ec != null) return true;
                try
                {
                    ec = new LpcAcpiEc();
                    int mode = ReadLocked(RegMode);
                    if (mode != ModeManual && mode != ModeAuto) { Error = "EC: неожиданный режим 0x" + mode.ToString("X2"); CloseLocked(); return false; }
                    Error = null;
                    return true;
                }
                catch (Exception ex)
                {
                    Error = "Нет доступа к контроллеру (нужен драйвер PawnIO): " + ex.Message;
                    Log.Write("PavilionEc.Open", ex);
                    CloseLocked();
                    return false;
                }
            }
        }

        public static void Close() { lock (gate) CloseLocked(); }

        static void CloseLocked()
        {
            if (ec != null) try { ec.Close(); } catch { }
            ec = null;
        }

        // ---------------------------------------------- обмен с EC (стандартный ACPI EC)
        static void Wait(byte mask, bool set)
        {
            // Windows (ACPI) тоже работает с EC через эти порты — даём ему время закончить.
            var until = DateTime.UtcNow.AddMilliseconds(300);
            while (true)
            {
                bool on = (ec.ReadPort(Cmd) & mask) != 0;
                if (on == set) return;
                if (DateTime.UtcNow > until) throw new TimeoutException("EC не ответил");
            }
        }

        // Байт, оставшийся в выходном буфере от чужого обмена (ACPI), иначе прочитаем его вместо своего.
        static void Drain()
        {
            for (int i = 0; i < 4 && (ec.ReadPort(Cmd) & Obf) != 0; i++) ec.ReadPort(Data);
        }

        // Контроллер бывает занят Windows — повторяем транзакцию целиком, с паузой.
        static T Retry<T>(Func<T> f)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return f(); }
                catch (TimeoutException)
                {
                    if (attempt >= 4) throw;
                    System.Threading.Thread.Sleep(10 + attempt * 20);
                    try { Drain(); } catch { }
                }
            }
        }

        static int ReadLocked(byte reg) { return Retry(() => ReadOnce(reg)); }

        static int ReadOnce(byte reg)
        {
            Wait(Ibf, false);
            Drain();
            ec.WritePort(Cmd, RdEc);
            Wait(Ibf, false);
            ec.WritePort(Data, reg);
            Wait(Obf, true);
            return ec.ReadPort(Data);
        }

        static void WriteLocked(byte reg, byte value)
        {
            if (reg != RegMode && reg != RegCpuDuty && reg != RegGpuDuty) throw new ArgumentException("запись в регистр EC 0x" + reg.ToString("X2") + " запрещена");
            Retry(() => { WriteOnce(reg, value); return true; });
        }

        static void WriteOnce(byte reg, byte value)
        {
            Wait(Ibf, false);
            ec.WritePort(Cmd, WrEc);
            Wait(Ibf, false);
            ec.WritePort(Data, reg);
            Wait(Ibf, false);
            ec.WritePort(Data, value);
        }

        // Ошибка чтения не опасна — просто нет данных (EC отключаем только после 10 подряд).
        // Ошибка записи после всех повторов — больше не пишем: недописанную команду вслепую не исправить.
        static T Guard<T>(Func<T> f, T fail, bool write)
        {
            lock (gate)
            {
                if (faulted || ec == null) return fail;
                try { T r = f(); readFails = 0; return r; }
                catch (Exception ex)
                {
                    Log.Write("PavilionEc", ex);
                    if (write || ++readFails >= 10)
                    {
                        faulted = true;
                        Error = "Контроллер не ответил (" + ex.Message + "). Управление вентиляторами остановлено.";
                    }
                    return fail;
                }
            }
        }

        public static bool Faulted { get { return faulted; } }

        // «Повторить» после сбоя: переоткрыть EC с нуля.
        public static bool Reset()
        {
            lock (gate) { faulted = false; readFails = 0; Error = null; CloseLocked(); }
            return Open();
        }

        // ---------------------------------------------- вентиляторы
        // Ручная скорость в процентах для обоих вентиляторов.
        public static bool SetDuty(int pct)
        {
            byte d = (byte)Math.Max(0, Math.Min(100, pct));
            return Guard(() =>
            {
                WriteLocked(RegMode, ModeManual);
                WriteLocked(RegCpuDuty, d);
                WriteLocked(RegGpuDuty, d);
                return true;
            }, false, true);
        }

        // Вернуть вентиляторы под управление EC.
        public static bool Auto()
        {
            return Guard(() =>
            {
                WriteLocked(RegCpuDuty, DutyAuto);
                WriteLocked(RegGpuDuty, DutyAuto);
                WriteLocked(RegMode, ModeAuto);
                return true;
            }, false, true);
        }

        // Проверка «больше 100 %»: записать в регистры скорости значение выше 100 (только из теста в настройках).
        // 0xFF не пишем никогда: это «отдать EC».
        public static bool SetDutyRaw(int value)
        {
            byte d = (byte)Math.Max(0, Math.Min(0xFE, value));
            return Guard(() =>
            {
                WriteLocked(RegMode, ModeManual);
                WriteLocked(RegCpuDuty, d);
                WriteLocked(RegGpuDuty, d);
                return true;
            }, false, true);
        }

        // Мощность, которую EC реально применил (0x2E/0x2F), %.
        public static int[] AppliedDuty()
        {
            return Guard<int[]>(() => new[] { ReadLocked(0x2E), ReadLocked(0x2F) }, null, false);
        }

        public static bool IsManual() { return Guard(() => ReadLocked(RegMode) == ModeManual, false, false); }

        // Обороты CPU и GPU, об/мин; null — не удалось прочитать или значения неправдоподобны.
        public static int[] Rpm()
        {
            return Guard<int[]>(() =>
            {
                int c = ReadLocked(0xB0) | (ReadLocked(0xB1) << 8);
                int g = ReadLocked(0xB2) | (ReadLocked(0xB3) << 8);
                return c <= 10000 && g <= 10000 ? new[] { c, g } : null;
            }, null, false);
        }

        // Температура CPU по данным EC, °C; -1 — нет данных.
        public static int CpuTemp()
        {
            return Guard(() => { int t = ReadLocked(RegCpuTemp); return t >= 10 && t <= 115 ? t : -1; }, -1, false);
        }
    }
}
