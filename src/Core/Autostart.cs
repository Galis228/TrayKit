// Автозапуск через Планировщик заданий и установка в постоянную папку.
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TrayKit
{
    // Программа работает с правами администратора, поэтому автозапуск — через
    // Планировщик заданий (ключ Run не умеет запускать с повышенными правами без UAC).
    static class Autostart
    {
        const string Task = "TrayKit";

        static int Schtasks(string args)
        {
            var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { CreateNoWindow = true, UseShellExecute = false });
            p.WaitForExit();
            return p.ExitCode;
        }

        // Постоянная локальная папка. Папки OneDrive (например, Рабочий стол) при входе
        // в Windows ещё недоступны, поэтому автозапуск оттуда падает с «файл не найден».
        // Кроме того, Windows запоминает место иконки в трее по пути к exe — путь
        // должен быть всегда одним и тем же.
        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "TrayKit"); }
        }
        public static string InstalledExe { get { return Path.Combine(InstallDir, "TrayKit.exe"); } }

        public static bool RunningFromInstallDir
        {
            get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
        }

        // Копирует exe, config и lib\ в InstallDir (обновляет, если уже есть).
        public static void Install()
        {
            if (RunningFromInstallDir) return;
            string src = Path.GetDirectoryName(Application.ExecutablePath);
            Directory.CreateDirectory(Path.Combine(InstallDir, "lib"));
            File.Copy(Application.ExecutablePath, InstalledExe, true);
            string cfg = Application.ExecutablePath + ".config";
            if (File.Exists(cfg)) File.Copy(cfg, InstalledExe + ".config", true);
            foreach (var f in Directory.GetFiles(Path.Combine(src, "lib"), "*.dll"))
                File.Copy(f, Path.Combine(InstallDir, "lib", Path.GetFileName(f)), true);
        }

        public static bool Enabled
        {
            get { try { return Schtasks("/Query /TN " + Task) == 0; } catch { return false; } }
            set
            {
                if (!value) { if (Enabled) Schtasks("/Delete /TN " + Task + " /F"); return; }
                Install();
                string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
                string xml =
@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + Esc(user) + @"</UserId><Delay>PT3S</Delay></LogonTrigger></Triggers>
  <Principals><Principal id=""Author""><UserId>" + Esc(user) + @"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author""><Exec><Command>" + Esc(InstalledExe) + @"</Command></Exec></Actions>
</Task>";
                string tmp = Path.Combine(Path.GetTempPath(), "TrayKit_task.xml");
                File.WriteAllText(tmp, xml, System.Text.Encoding.Unicode);
                int rc = Schtasks("/Create /TN " + Task + " /XML \"" + tmp + "\" /F");
                File.Delete(tmp);
                if (rc != 0) throw new Exception("schtasks вернул код " + rc);
            }
        }

        static string Esc(string v) { return System.Security.SecurityElement.Escape(v); }

        // При включённом автозапуске программа всегда работает из InstallDir: если её
        // запустили из другой папки, обновляем установленную копию и запускаем её.
        // Возвращает true, если текущий процесс должен завершиться.
        public static bool RelaunchFromInstallDir()
        {
            if (RunningFromInstallDir || !Enabled) return false;
            try
            {
                Install();
                Enabled = true;   // перерегистрируем задачу на установленный exe
                return true;
            }
            catch { return false; }
        }

        // Windows 11 может спрятать иконку под стрелку ^. Помечаем все наши
        // иконки как закреплённые на панели задач.
        public static void PromoteTrayIcons()
        {
            try
            {
                using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
                {
                    if (root == null) return;
                    foreach (var name in root.GetSubKeyNames())
                        using (var k = root.OpenSubKey(name, true))
                        {
                            var p = k == null ? null : k.GetValue("ExecutablePath") as string;
                            if (p != null && p.EndsWith("\\TrayKit.exe", StringComparison.OrdinalIgnoreCase)
                                && !Equals(k.GetValue("IsPromoted"), 1))
                                k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                        }
                }
            }
            catch { }
        }
    }
}
