// Доступ к BIOS ноутбуков HP OMEN/Victus через WMI (root\wmi, класс hpqBIntM).
// Это тот же интерфейс, которым пользуются OMEN Gaming Hub, OmenMon и драйвер hp-wmi в Linux.
using System;
using System.Collections.Generic;
using System.Management;
using System.Text;

namespace TrayKit
{
    static class HpWmi
    {
        public const uint CmdDefault = 0x20008;   // вентиляторы, режимы, сведения о системе
        public const uint CmdKeyboard = 0x20009;  // подсветка клавиатуры
        public const uint CmdRead = 1, CmdWrite = 2;  // общие команды BIOS обычных ноутбуков HP

        static bool? available;
        static ManagementObject bios;

        public static bool Available
        {
            get
            {
                if (available == null)
                {
                    try
                    {
                        using (var cls = new ManagementClass(@"root\wmi", "hpqBIntM", null))
                            foreach (ManagementObject o in cls.GetInstances()) { bios = o; break; }
                        available = bios != null;
                    }
                    catch { available = false; }
                }
                return available.Value;
            }
        }

        // Возвращает код ответа BIOS (0 — успех) и данные ответа (outSize байт).
        static readonly object gate = new object();   // вызовы идут и из фоновых потоков — по одному за раз

        public static int Call(uint command, uint type, byte[] input, int outSize, out byte[] output)
        {
            lock (gate) return CallLocked(command, type, input, outSize, out output);
        }

        static int CallLocked(uint command, uint type, byte[] input, int outSize, out byte[] output)
        {
            output = new byte[outSize];
            if (!Available) return -1;
            input = input ?? new byte[4];
            try
            {
                using (var inCls = new ManagementClass(@"root\wmi", "hpqBDataIn", null))
                using (var inData = inCls.CreateInstance())
                {
                    inData["Sign"] = Encoding.ASCII.GetBytes("SECU");
                    inData["Command"] = command;
                    inData["CommandType"] = type;
                    inData["Size"] = (uint)input.Length;
                    inData["hpqBData"] = input;

                    string method = "hpqBIOSInt" + (outSize <= 0 ? 0 : outSize <= 4 ? 4 : outSize <= 128 ? 128 : outSize <= 1024 ? 1024 : 4096);
                    using (var p = bios.GetMethodParameters(method))
                    {
                        p["InData"] = inData;
                        using (var res = bios.InvokeMethod(method, p, null))
                        {
                            var outData = res == null ? null : res["OutData"] as ManagementBaseObject;
                            if (outData == null) return -2;
                            int rc = -3;
                            foreach (PropertyData pd in outData.Properties)
                            {
                                if (pd.Name.IndexOf("ReturnCode", StringComparison.OrdinalIgnoreCase) >= 0 && pd.Value != null) rc = Convert.ToInt32(pd.Value);
                                else if (pd.Name == "Data" && pd.Value is byte[])
                                {
                                    var d = (byte[])pd.Value;
                                    Array.Copy(d, output, Math.Min(d.Length, output.Length));
                                }
                            }
                            return rc;
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("HP WMI 0x" + command.ToString("X") + "/0x" + type.ToString("X2"), ex); return -4; }
        }

        public static byte[] Get(uint command, uint type, byte[] input = null, int outSize = 128)
        {
            byte[] o;
            return Call(command, type, input, outSize, out o) == 0 ? o : null;
        }

        public static bool Set(uint command, uint type, byte[] input)
        {
            byte[] o;
            return Call(command, type, input, 0, out o) == 0;
        }

        // ------------------------------------------------ клавиатура
        public static bool? Backlight
        {
            get { var d = Get(CmdKeyboard, 0x04); return d == null ? (bool?)null : d[0] == 0xE4; }
            set { byte[] o; Call(CmdKeyboard, 0x05, new byte[] { value == true ? (byte)0xE4 : (byte)0x64, 0, 0, 0 }, 128, out o); }
        }

        public const int ZoneOffset = 25;

        // Таблица цветов 4-зонной RGB-клавиатуры: 128 байт, цвета зон с 25-го байта по 3 байта (R, G, B).
        public static byte[] ColorTable() { return Get(CmdKeyboard, 0x02); }

        public static bool SetColors(System.Drawing.Color[] zones)
        {
            var t = ColorTable();
            if (t == null) return false;
            for (int i = 0; i < zones.Length && i < 4; i++)
            {
                t[ZoneOffset + i * 3] = zones[i].R;
                t[ZoneOffset + i * 3 + 1] = zones[i].G;
                t[ZoneOffset + i * 3 + 2] = zones[i].B;
            }
            // Как в KeyLight: полная таблица (128 байт) через hpqBIOSInt128.
            byte[] o;
            return Call(CmdKeyboard, 0x03, t, 128, out o) == 0;
        }

        // 0 — обычная, 1 — с цифровым блоком, 2 — без цифрового блока, 3 — RGB для каждой клавиши.
        public static int KeyboardType()
        {
            var d = Get(CmdDefault, 0x2B);
            return d == null ? -1 : d[0];
        }

        // ------------------------------------------------ вентиляторы и режимы
        // Версия теплового профиля: 0 — старые OMEN, 1 — новые (влияет на коды режимов).
        public static int ThermalVersion()
        {
            var d = Get(CmdDefault, 0x28, new byte[8]);
            return d == null ? -1 : d[3];
        }

        public static bool SetFanMode(byte mode) { return Set(CmdDefault, 0x1A, new byte[] { 0xFF, mode }); }

        public static bool? MaxFan
        {
            get { var d = Get(CmdDefault, 0x26); return d == null ? (bool?)null : d[0] != 0; }
            set { Set(CmdDefault, 0x27, new byte[] { value == true ? (byte)1 : (byte)0, 0, 0, 0 }); }
        }

        // Фиксированные обороты: уровень в сотнях об/мин для CPU и GPU (как в OmenMon, команда 0x2E).
        // Возвращает код BIOS (0 — принято). Если короткий вызов не принят, пробуем как KeyLight — через hpqBIOSInt128.
        // На новых OMEN BIOS отвечает «принято», но игнорирует уровень, пока перед ним не спросили число
        // вентиляторов (0x10) — так делает OmenMon-Reborn. Уровень держится ~2 мин, потом снова решает BIOS.
        public static int SetFanLevel(int cpu, int gpu)
        {
            byte[] o;
            Call(CmdDefault, 0x10, new byte[] { 0 }, 4, out o);
            return SetRc(CmdDefault, 0x2E, new byte[] { (byte)cpu, (byte)gpu, 0, 0 });
        }

        // Максимальные обороты. Как и с уровнем, на OMEN 16 команда без предварительного запроса
        // числа вентиляторов (0x10) срабатывает только через ~90 с, а с ним — сразу.
        // BIOS держит максимум ~2 мин после последней команды, потом вентиляторы останавливаются:
        // его нужно подтверждать (повторное «вкл» оборотов не сбивает).
        public static int SetMaxFan(bool on)
        {
            if (on) { byte[] o; Call(CmdDefault, 0x10, new byte[] { 0 }, 4, out o); }
            return SetRc(CmdDefault, 0x27, new byte[] { on ? (byte)1 : (byte)0, 0, 0, 0 });
        }

        public static int SetRc(uint command, uint type, byte[] input)
        {
            byte[] o;
            int rc = Call(command, type, input, 0, out o);
            if (rc != 0) rc = Call(command, type, input, 128, out o);
            if (rc != 0) Log.Write("HP WMI 0x" + command.ToString("X") + "/0x" + type.ToString("X2") + ": код " + rc);
            return rc;
        }

        // Обороты вентиляторов, об/мин. На OMEN 16 честно отвечает только 0x2D (уровни в сотнях об/мин,
        // ответ 128 байт); 0x11 возвращает нули. 0x11 пробуем лишь если 0x2D не поддерживается.
        public static int[] FanRpm()
        {
            var lv = Get(CmdDefault, 0x2D);
            if (lv != null) return new[] { lv[0] * 100, lv[1] * 100 };
            var r = new List<int>();
            for (byte fan = 0; fan < 2; fan++)
            {
                var d = Get(CmdDefault, 0x11, new byte[] { fan, 0, 0, 0 }, 4);
                if (d == null) break;
                r.Add((d[2] << 8) | d[3]);
            }
            // Одни нули при неподдерживаемом 0x2D — это «нет данных», а не стоящие вентиляторы.
            return r.Count == 2 && (r[0] > 0 || r[1] > 0) && r[0] < 10000 && r[1] < 10000 ? r.ToArray() : null;
        }

        // Тепловой профиль обычных ноутбуков HP (Pavilion, Envy и др.), как в драйвере hp-wmi Linux:
        // 0 — производительность, 1 — сбалансированный, 2 — холодный, 3 — тихий. -1 — не поддерживается.
        public static int ThermalProfile()
        {
            var d = Get(CmdRead, 0x4C, new byte[4], 4);
            return d == null ? -1 : d[0];
        }

        public static bool SetThermalProfile(int v) { return SetRc(CmdWrite, 0x4C, new byte[] { (byte)v, 0, 0, 0 }) == 0; }

        // Есть ли у BIOS функции OMEN/Victus. На OMEN «системные данные» (0x28) заполнены,
        // на Pavilion и других обычных HP команда отвечает «принято», но одними нулями.
        public static bool OmenBios()
        {
            var d = Get(CmdDefault, 0x28, new byte[8]);
            if (d == null) return false;
            foreach (var b in d) if (b != 0) return true;
            return false;
        }

        // Умеет ли BIOS ручные обороты. Только чтение: на OMEN/Victus 0x2D отвечает уровнями,
        // на Pavilion и других — кодом ошибки (там работает лишь «макс. обороты»).
        public static bool FanLevelsSupported()
        {
            return Get(CmdDefault, 0x2D) != null;
        }

        // Тест вентиляторов: пробует разные форматы команд и после каждой перечитывает показания.
        // Нужен, чтобы понять, какой вариант понимает конкретный BIOS. Идёт ~30 с, вызывать в фоне.
        public static string FanTest(Action<string> progress)
        {
            var sb = new StringBuilder();
            Func<uint, byte[], int, string> q = (type, inp, outSize) =>
            {
                byte[] o;
                int rc = Call(CmdDefault, type, inp, outSize, out o);
                return "rc=" + rc + " " + BitConverter.ToString(o, 0, Math.Min(o.Length, 8));
            };
            Action<string> read = title =>
            {
                sb.AppendLine("== " + title);
                sb.AppendLine("  0x2D out4   " + q(0x2D, new byte[4], 4));
                sb.AppendLine("  0x2D out128 " + q(0x2D, new byte[4], 128));
                sb.AppendLine("  0x11 fan0 in1 " + q(0x11, new byte[] { 0 }, 4));
                sb.AppendLine("  0x11 fan1 in1 " + q(0x11, new byte[] { 1 }, 4));
                sb.AppendLine("  0x11 fan0 in4 " + q(0x11, new byte[] { 0, 0, 0, 0 }, 4));
                sb.AppendLine("  0x26 out4   " + q(0x26, new byte[4], 4));
            };
            Action<string, Action> step = (title, act) =>
            {
                if (progress != null) progress(title);
                try { act(); } catch (Exception ex) { sb.AppendLine("  ошибка: " + ex.Message); }
                System.Threading.Thread.Sleep(5000);
                read(title);
            };
            read("Исходное состояние");
            step("A: 0x10 + 0x2E 40/40 (2 байта, Int0)", () =>
            {
                sb.AppendLine("  0x10: " + q(0x10, new byte[] { 0 }, 4));
                sb.AppendLine("  0x2E: " + q(0x2E, new byte[] { 40, 40 }, 0));
            });
            step("B: 0x10 + 0x2E 50/50 (4 байта, Int4)", () =>
            {
                sb.AppendLine("  0x10: " + q(0x10, new byte[] { 0 }, 4));
                sb.AppendLine("  0x2E: " + q(0x2E, new byte[] { 50, 50, 0, 0 }, 4));
            });
            step("C: 0x10 + 0x2E 30/30 (128 байт, Int128)", () =>
            {
                var big = new byte[128]; big[0] = 30; big[1] = 30;
                sb.AppendLine("  0x10: " + q(0x10, new byte[] { 0 }, 128));
                sb.AppendLine("  0x2E: " + q(0x2E, big, 128));
            });
            step("D: макс. обороты (0x27 = 1)", () => sb.AppendLine("  0x27: " + q(0x27, new byte[] { 1, 0, 0, 0 }, 0)));
            if (progress != null) progress("Возвращаю обычный режим");
            sb.AppendLine("Возврат: 0x27=0 " + q(0x27, new byte[] { 0, 0, 0, 0 }, 0));
            return sb.ToString();
        }

        // Отчёт для отладки: что отвечает BIOS на каждую команду.
        public static string Diagnose()
        {
            var sb = new StringBuilder();
            sb.AppendLine("HP WMI: " + (Available ? "есть" : "нет"));
            if (!Available) return sb.ToString();
            Action<string, uint, uint, byte[], int> q = (name, cmd, type, inp, size) =>
            {
                byte[] o;
                int rc = Call(cmd, type, inp, size, out o);
                sb.AppendLine(name + " [0x" + cmd.ToString("X") + "/0x" + type.ToString("X2") + "] rc=" + rc + "  " + BitConverter.ToString(o, 0, Math.Min(o.Length, 32)));
            };
            q("Системные данные", CmdDefault, 0x28, new byte[8], 128);
            q("Тип клавиатуры", CmdDefault, 0x2B, null, 128);
            q("Подсветка", CmdKeyboard, 0x04, null, 128);
            q("Таблица цветов", CmdKeyboard, 0x02, null, 128);
            q("Вентилятор 0 (0x11)", CmdDefault, 0x11, new byte[] { 0, 0, 0, 0 }, 4);
            q("Вентилятор 1 (0x11)", CmdDefault, 0x11, new byte[] { 1, 0, 0, 0 }, 4);
            q("Число вентиляторов (0x10)", CmdDefault, 0x10, new byte[] { 0 }, 4);
            q("Тепловой профиль (0x4C)", CmdRead, 0x4C, new byte[4], 4);
            q("Уровни вентиляторов", CmdDefault, 0x2D, null, 128);
            q("Макс. обороты", CmdDefault, 0x26, null, 128);
            return sb.ToString();
        }
    }
}
