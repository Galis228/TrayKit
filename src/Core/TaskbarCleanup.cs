// Функция оформления панели задач удалена. Если в Проводнике ещё работает её библиотека,
// просим её вернуть обычный вид панели и убираем оставшиеся файлы и настройки.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TrayKit
{
    static class TaskbarCleanup
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr OpenEvent(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")] static extern bool SetEvent(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        public static void Run()
        {
            try
            {
                string ini = Path.Combine(Cfg.Dir, "taskbar-style.ini");
                IntPtr ev = OpenEvent(0x0002 /*EVENT_MODIFY_STATE*/, false, "Local\\TrayKitTapReload");
                if (ev != IntPtr.Zero)
                {
                    // Библиотека перечитает файл, увидит Enabled=0 и вернёт панели исходный вид.
                    File.WriteAllText(ini, "[Style]\r\nEnabled=0\r\n", new UnicodeEncoding(false, true));
                    SetEvent(ev); CloseHandle(ev);
                    Log.Trace("Оформление панели задач снято");
                    return;   // файлы удалим при следующем запуске, когда Проводник их отпустит
                }
                try { File.Delete(ini); } catch { }
                try { File.Delete(Path.Combine(Cfg.Dir, "tap.log")); } catch { }
                try { Directory.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrayKit", "tap"), true); } catch { }
                try { Directory.Delete(Path.Combine(Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath), "native"), true); } catch { }
                bool changed = false;
                foreach (var k in Cfg.Keys().Where(k => k.StartsWith("TbStyle.") || k.StartsWith("Taskbar.")).ToList()) { Cfg.Remove(k); changed = true; }
                if (changed) Cfg.Save();
            }
            catch (Exception ex) { Log.Write("TaskbarCleanup", ex); }
        }
    }
}
