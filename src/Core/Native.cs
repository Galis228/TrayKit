// Общие вызовы WinAPI, скрытое окно для сообщений, горячие клавиши.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrayKit
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO p);

        // Сколько секунд пользователь ничего не нажимал и не двигал мышь.
        public static int IdleSeconds()
        {
            var li = new LASTINPUTINFO();
            li.cbSize = (uint)Marshal.SizeOf(li);
            if (!GetLastInputInfo(ref li)) return 0;
            return (int)(unchecked((uint)Environment.TickCount - li.dwTime) / 1000);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        public static MEMORYSTATUSEX Memory()
        {
            var m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(m);
            GlobalMemoryStatusEx(ref m);
            return m;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public int BatteryLifeTime, BatteryFullLifeTime;
        }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
        public static SYSTEM_POWER_STATUS Power()
        {
            SYSTEM_POWER_STATUS s;
            if (!GetSystemPowerStatus(out s)) s = new SYSTEM_POWER_STATUS { ACLineStatus = 1, BatteryFlag = 128, BatteryLifePercent = 255 };
            return s;
        }
        public static bool OnAc { get { return Power().ACLineStatus != 0; } }

        // Скругление углов окна в Windows 11 (в Windows 10 вызов просто ничего не делает).
        public static void RoundCorners(IntPtr hwnd, bool small = false)
        {
            try { int v = small ? 3 : 2; DwmSetWindowAttribute(hwnd, 33, ref v, 4); } catch { }
        }

        public static void DarkTitle(IntPtr hwnd)
        {
            try { int v = 1; DwmSetWindowAttribute(hwnd, 20, ref v, 4); } catch { }
        }
    }

    // Загрузка процессора по GetSystemTimes — без счётчиков производительности и WMI.
    class CpuMeter
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        long pIdle, pTotal;

        public double Sample()
        {
            long idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return 0;
            long total = kernel + user;   // kernel уже включает idle
            long dI = idle - pIdle, dT = total - pTotal;
            bool first = pTotal == 0;
            pIdle = idle; pTotal = total;
            if (first || dT <= 0) return 0;
            return Math.Max(0, Math.Min(100, 100.0 * (dT - dI) / dT));
        }
    }

    // Невидимое окно: горячие клавиши, буфер обмена, перезапуск Проводника и т.п.
    class MsgWindow : NativeWindow, IDisposable
    {
        public delegate void Handler(ref Message m);
        public event Handler Message;

        public static readonly int WM_TASKBARCREATED = (int)Native.RegisterWindowMessage("TaskbarCreated");
        const int WM_HOTKEY = 0x0312;
        readonly Dictionary<int, Action> hotkeys = new Dictionary<int, Action>();
        int nextId = 1;

        public MsgWindow()
        {
            CreateHandle(new CreateParams { Caption = "TrayKitMsg" });
            // TrayKit работает от администратора, а Проводник — нет: без разрешения Windows не доставит
            // сообщение о перезапуске панели задач более привилегированному окну.
            try { ChangeWindowMessageFilterEx(Handle, (uint)WM_TASKBARCREATED, 1, IntPtr.Zero); } catch { }
        }
        [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint msg, uint action, IntPtr info);

        // spec — строка вида "Ctrl+Alt+K". Возвращает id или 0, если не удалось.
        public int AddHotkey(string spec, Action action)
        {
            uint mods, vk;
            if (!Hotkey.Parse(spec, out mods, out vk)) return 0;
            int id = nextId++;
            if (!Native.RegisterHotKey(Handle, id, mods | 0x4000 /*NOREPEAT*/, vk))
            {
                Log.Write("Горячая клавиша " + spec + " занята другой программой");
                return 0;
            }
            hotkeys[id] = action;
            return id;
        }

        public void RemoveHotkey(int id)
        {
            if (id == 0) return;
            Native.UnregisterHotKey(Handle, id);
            hotkeys.Remove(id);
        }

        protected override void WndProc(ref Message m)
        {
            try
            {
                Action a;
                if (m.Msg == WM_HOTKEY && hotkeys.TryGetValue((int)m.WParam, out a)) a();
                var h = Message;
                if (h != null) h(ref m);
            }
            catch (Exception ex) { Log.Write("WndProc", ex); }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            foreach (var id in new List<int>(hotkeys.Keys)) Native.UnregisterHotKey(Handle, id);
            DestroyHandle();
        }
    }

    static class Hotkey
    {
        public static bool Parse(string spec, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrWhiteSpace(spec)) return false;
            foreach (var raw in spec.Split('+'))
            {
                string p = raw.Trim();
                switch (p.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= 2; break;
                    case "alt": mods |= 1; break;
                    case "shift": mods |= 4; break;
                    case "win": mods |= 8; break;
                    default:
                        Keys k;
                        if (!Enum.TryParse(p, true, out k)) return false;
                        vk = (uint)k;
                        break;
                }
            }
            return vk != 0;
        }

        public static string Format(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu || code == Keys.LWin || code == Keys.RWin || code == Keys.None)
                return "";
            string s = "";
            if ((keyData & Keys.Control) != 0) s += "Ctrl+";
            if ((keyData & Keys.Alt) != 0) s += "Alt+";
            if ((keyData & Keys.Shift) != 0) s += "Shift+";
            return s + code;
        }
    }
}
