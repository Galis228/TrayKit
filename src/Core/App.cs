// Приложение: общий таймер, меню, запуск и остановка модулей.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("TrayKit")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace TrayKit
{
    static class App
    {
        public static ContextMenuStrip Menu;
        public static MsgWindow Msg;
        public static bool Exiting;   // программа закрывается (а не модуль выключили)
        public static int StyleVersion;
        public static List<Module> Modules;
        static TrayApp ctx;

        public static void ShowMenu(NotifyIcon ni)
        {
            try
            {
                typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(ni, null);
            }
            catch { }
        }

        public static void OpenSettings(string moduleId) { ctx.ShowSettings(moduleId); }
        public static void Reload() { ctx.Reload(); }
        public static void Exit() { ctx.ExitThread(); }
        public static void Init(TrayApp c) { ctx = c; }

        public static IEnumerable<TrayIcon> AllIcons()
        {
            foreach (var m in Modules) if (m.Running) foreach (var i in m.Icons) yield return i;
        }

        public static void ToggleIcon(TrayIcon i)
        {
            Cfg.Set("Icon." + i.Key, !i.Allowed);
            Cfg.Save();
            Reload();
        }

        public static T Get<T>() where T : Module
        {
            foreach (var m in Modules) { var t = m as T; if (t != null) return t; }
            return null;
        }
    }

    class TrayApp : ApplicationContext
    {
        readonly Timer timer = new Timer { Interval = 1000 };
        readonly TrayIcon fallback;
        int sec;
        SettingsForm openForm;

        public TrayApp()
        {
            App.Init(this);
            App.Msg = new MsgWindow();
            App.Menu = new ContextMenuStrip();
            Ui.Style(App.Menu);
            App.Menu.Opening += (o, e) => { e.Cancel = false; BuildMenu(); };

            // Порядок важен: Windows запоминает место иконки в трее по её номеру,
            // поэтому все иконки создаются сразу и всегда в одном порядке.
            Log.Trace("Создание модулей");
            App.Modules = new List<Module>
            {
                new TempModule(),
                new LoadModule(),
                new NetModule(),
                new BatteryModule(),
                new OmenModule(),
                new KeyboardModule(),
                new AudioModule(),
                new LocksModule(),
                new AwakeModule(),
                new ToolsModule(),
                new ScreenModule(),
                new DiskModule(),
                new ClipModule(),
            };
            fallback = new TrayIcon();
            // Сразу показываем иконку «TK»: открытие датчиков может занять несколько секунд.
            fallback.Set("TK", Color.FromArgb(0x4F, 0xC3, 0xF7), "TrayKit запускается…");
            Log.Trace("Иконка TK показана");

            SystemEvents.PowerModeChanged += OnPower;
            SystemEvents.DisplaySettingsChanged += OnDisplay;
            App.Msg.Message += OnMessage;

            timer.Tick += (o, e) => Tick();
            var init = new Timer { Interval = 300 };
            init.Tick += (o, e) =>
            {
                init.Stop(); init.Dispose();
                try { Reload(); }
                catch (Exception ex) { Log.Write("Reload", ex); Log.Trace("ОШИБКА: " + ex); }
                timer.Start();
                Log.Trace("Запуск завершён");
                if (!Cfg.GetBool("General.Welcomed", false))
                {
                    Cfg.Set("General.Welcomed", true); Cfg.Save();
                    Osd.Show("TrayKit запущен — меню по клику на иконку");
                }
            };
            init.Start();
            Updater.Init();
            TaskbarCleanup.Run();

            // Запись о новой иконке Windows создаёт только после её появления — закрепляем повторно.
            var promote = new Timer { Interval = 5000 };
            promote.Tick += (o, e) => { promote.Stop(); promote.Dispose(); Autostart.PromoteTrayIcons(); };
            promote.Start();
        }

        public void Reload()
        {
            App.StyleVersion++;
            Ui.Style(App.Menu);
            foreach (var m in App.Modules)
                if (!m.Enabled)
                    try { m.DoStop(); } catch (Exception ex) { Log.Write(m.Id + ".Stop", ex); }

            HwNeeds needs = HwNeeds.None;
            foreach (var m in App.Modules) if (m.Enabled) needs |= m.Needs;
            Log.Trace("Открытие датчиков: " + needs);
            Hw.Configure(needs);
            Log.Trace("Датчики открыты" + (Hw.Error != null ? " с ошибкой: " + Hw.Error : ""));

            foreach (var m in App.Modules)
                if (m.Enabled)
                {
                    Log.Trace("Старт модуля " + m.Id);
                    try { m.DoRestart(); } catch (Exception ex) { Log.Write(m.Id + ".Start", ex); Log.Trace("  ошибка: " + ex.Message); }
                }
            Log.Trace("Первое обновление");
            traceTick = true;
            Tick();
            traceTick = false;
        }

        bool traceTick;
        void Tick()
        {
            sec++;
            Hw.NextTick();
            foreach (var m in App.Modules)
                if (m.Running)
                {
                    if (traceTick) Log.Trace("  обновление " + m.Id);
                    try { m.Tick(sec); } catch (Exception ex) { Log.Write(m.Id + ".Tick", ex); }
                }
            UpdateFallback();
            // Windows 11 прячет каждый новый значок под стрелку. Значки модулей появляются в разное время
            // (предупреждения, таймер, Caps Lock), поэтому закрепляем их на панели регулярно, а не только при запуске.
            if (sec % 20 == 3) Autostart.PromoteTrayIcons();
        }

        // Если ни один модуль не показывает иконку, нужна хотя бы одна — чтобы было где открыть меню.
        void UpdateFallback()
        {
            bool any = false;
            foreach (var m in App.Modules) if (m.Running && m.HasVisibleIcon) { any = true; break; }
            if (any) fallback.Visible = false;
            else fallback.Set("TK", Color.FromArgb(0x4F, 0xC3, 0xF7), "TrayKit");
        }

        void BuildMenu()
        {
            var items = App.Menu.Items;
            while (items.Count > 0) items[0].Dispose();   // Dispose убирает пункт из меню и освобождает картинки
            foreach (var m in App.Modules)
            {
                if (!m.Running) continue;
                int before = items.Count;
                try { m.Menu(items); } catch (Exception ex) { Log.Write(m.Id + ".Menu", ex); }
                if (items.Count > before && !(items[items.Count - 1] is ToolStripSeparator))
                    items.Add(new ToolStripSeparator());
            }
            var ic = Ui.Sub("Иконки в трее");
            foreach (var i in App.AllIcons()) { var ii = i; ic.DropDownItems.Add(Ui.Item(i.Name, () => App.ToggleIcon(ii), i.Allowed)); }
            items.Add(ic);
            items.Add(Ui.Item("Панель TrayKit", () => FlyoutForm.Toggle()));
            items.Add(Ui.Item("Проверить обновления", () => Updater.Check(true)));
            items.Add(Ui.Item("Настройки…", () => ShowSettings(null)));
            items.Add(Ui.Item("Выход", () => ExitThread()));
            foreach (ToolStripItem it in items)
            {
                var mi = it as ToolStripMenuItem;
                if (mi != null && mi.HasDropDownItems) Ui.Style(mi.DropDown);
            }
        }

        public void ShowSettings(string moduleId)
        {
            if (openForm != null && !openForm.IsDisposed) { openForm.Activate(); return; }
            DialogResult r = DialogResult.Cancel;
            try
            {
                using (openForm = new SettingsForm(App.Modules, moduleId))
                    r = openForm.ShowDialog();
            }
            catch (Exception ex)
            {
                Log.Write("Settings", ex);
                MessageBox.Show("Не удалось открыть настройки:\n\n" + ex.Message, "TrayKit");
            }
            finally { openForm = null; }
            // Автозапуск включён, а работаем не из постоянной папки — переезжаем.
            if (r == DialogResult.OK && !Autostart.RunningFromInstallDir && Autostart.Enabled)
            {
                Program.Relaunch = true;
                ExitThread();
            }
        }

        void OnPower(object o, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) { foreach (var m in App.Modules) if (m.Running) Safe(m, () => m.OnDisplayChanged()); }
            if (e.Mode != PowerModes.StatusChange && e.Mode != PowerModes.Resume) return;
            bool ac = Native.OnAc;
            foreach (var m in App.Modules) if (m.Running) Safe(m, () => m.OnPowerChanged(ac));
        }

        void OnDisplay(object o, EventArgs e)
        {
            App.StyleVersion++;   // при смене DPI иконки нужно перерисовать
            foreach (var m in App.Modules) if (m.Running) Safe(m, () => m.OnDisplayChanged());
        }

        void OnMessage(ref Message m)
        {
            if (m.Msg == MsgWindow.WM_TASKBARCREATED)
                foreach (var mod in App.Modules) if (mod.Running) Safe(mod, () => mod.OnDisplayChanged());
        }

        static void Safe(Module m, Action a)
        {
            try { a(); } catch (Exception ex) { Log.Write(m.Id, ex); }
        }

        protected override void ExitThreadCore()
        {
            App.Exiting = true;
            try { Cfg.Save(); } catch { }
            timer.Stop();
            SystemEvents.PowerModeChanged -= OnPower;
            SystemEvents.DisplaySettingsChanged -= OnDisplay;
            foreach (var m in App.Modules)
                try { m.DoStop(); } catch { }
            foreach (var m in App.Modules)
                try { m.Dispose(); } catch { }
            fallback.Dispose();
            Hw.Close();
            App.Msg.Dispose();
            base.ExitThreadCore();
        }
    }

    static class Program
    {
        public static bool Relaunch;
        public static string RelaunchPath;   // после автообновления — перезапустить этот exe

        [STAThread]
        static void Main()
        {
            AppDomain.CurrentDomain.UnhandledException += (o, e) => Fatal(e.ExceptionObject as Exception);
            bool created;
            using (var mtx = new System.Threading.Mutex(true, "TrayKit_SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("TrayKit уже запущен. Его иконка может быть спрятана под стрелкой ^ у часов.\n\n" +
                        "Если иконки нигде нет, завершите процесс TrayKit.exe в Диспетчере задач и запустите снова.", "TrayKit");
                    return;
                }
                Log.Trace("Старт " + Application.ExecutablePath);
                try { Native.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (o, e) => Log.Write("UI", e.Exception);
                Cfg.Load();

                string lib = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "lib", "LibreHardwareMonitorLib.dll");
                if (!System.IO.File.Exists(lib) || !System.IO.File.Exists(Application.ExecutablePath + ".config"))
                {
                    MessageBox.Show("Рядом с TrayKit.exe нет папки lib\\ или файла TrayKit.exe.config.\n\n" +
                        "Запускайте TrayKit.exe из папки, где лежит build.cmd (после сборки там появятся lib\\ и exe).", "TrayKit");
                    return;
                }

                try
                {
                    Relaunch = Autostart.RelaunchFromInstallDir();
                    if (!Relaunch)
                    {
                        Autostart.PromoteTrayIcons();
                        Log.Trace("Запуск интерфейса");
                        Application.Run(new TrayApp());
                    }
                }
                catch (Exception ex) { Fatal(ex); }
                mtx.ReleaseMutex();
            }
            if (RelaunchPath != null)
                try { Process.Start(RelaunchPath); } catch { }
            else if (Relaunch)
                try { Process.Start(Autostart.InstalledExe); } catch { }
        }

        static void Fatal(Exception ex)
        {
            if (ex == null) return;
            Log.Write("FATAL", ex);
            Log.Trace("FATAL: " + ex);
            MessageBox.Show("TrayKit не смог запуститься:\n\n" + ex.GetType().Name + ": " + ex.Message +
                "\n\nПодробности — в " + System.IO.Path.Combine(Cfg.Dir, "startup.log"), "TrayKit", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
