// Стиль панели задач Windows 11 (эксперимент): прозрачность, плавающая панель со скруглёнными углами.
// В отличие от модуля «Панель задач» (обрезает окно панели), здесь меняется сама разметка XAML панели —
// тем же способом, что у Windhawk и TranslucentTB: TrayKit просит Проводник загрузить
// native\TrayKitTap.dll как инструмент отладки XAML (InitializeXamlDiagnosticsEx), а библиотека
// меняет свойства фона панели. Настройки передаются через %APPDATA%\TrayKit\taskbar-style.ini,
// журнал библиотеки — %APPDATA%\TrayKit\tap.log.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TrayKit
{
    class TaskbarStyleModule : Module
    {
        public override string Id { get { return "TbStyle"; } }
        public override string Title { get { return "Стиль панели задач (эксперимент)"; } }
        public override string Description { get { return "Прозрачная или плавающая панель задач Windows 11 со скруглёнными углами — как в Windhawk. Меняет оформление внутри Проводника, поэтому не используйте одновременно с Windhawk-стилями панели, TranslucentTB и модулем «Панель задач»."; } }
        public override bool DefaultEnabled { get { return false; } }
        public override bool FlyoutWhenDisabled { get { return true; } }

        static readonly Guid Clsid = new Guid("1ff4d2d7-c3e2-433a-ae8f-a20bea351cc8");
        const string ReloadEvent = "Local\\TrayKitTapReload";
        static readonly string[] Modes = { "acrylic", "tint", "clear" };
        static readonly string[] ModeNames = { "Системный материал (размытие)", "Полупрозрачный цвет", "Полностью прозрачная" };

        public static string Status = "Не подключено";
        static string IniPath { get { return Path.Combine(Cfg.Dir, "taskbar-style.ini"); } }
        static string LogPath { get { return Path.Combine(Cfg.Dir, "tap.log"); } }

        int busy;
        System.Windows.Forms.Timer retry, debounce;
        int retries;

        protected override void Start()
        {
            WriteIni(true);
            if (Signal()) Status = "Подключено";
            else Inject();
        }

        protected override void Restart() { WriteIni(true); if (!Signal()) Inject(); }

        protected override void Stop()
        {
            StopTimers();
            WriteIni(false);
            Signal();   // библиотека вернёт исходные свойства
        }

        // Перезапуск Проводника или смена мониторов: если библиотеки в новом Проводнике нет — подключаемся заново.
        public override void OnDisplayChanged()
        {
            if (TapAlive()) return;
            retries = 0;
            StartRetry(4000);
        }

        void StartRetry(int ms)
        {
            if (retry == null) { retry = new System.Windows.Forms.Timer(); retry.Tick += (o, e) => { retry.Stop(); if (Running && !TapAlive()) Inject(); }; }
            retry.Interval = ms; retry.Stop(); retry.Start();
        }

        void StopTimers() { if (retry != null) retry.Stop(); if (debounce != null) debounce.Stop(); }

        void WriteIni(bool on)
        {
            try
            {
                Directory.CreateDirectory(Cfg.Dir);
                Color c = C("Tint", Color.FromArgb(32, 32, 32));
                int a = I("TintAlpha", 50, 0, 100) * 255 / 100;
                var sb = new StringBuilder();
                sb.AppendLine("[Style]");
                sb.AppendLine("Enabled=" + (on ? 1 : 0));
                sb.AppendLine("Mode=" + S("Mode", "acrylic"));
                sb.AppendLine("Color=" + string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", a, c.R, c.G, c.B));
                sb.AppendLine("Opacity=" + I("Opacity", 100, 0, 100));
                sb.AppendLine("Radius=" + I("Radius", 8, 0, 40));
                sb.AppendLine("MarginX=" + I("MarginX", 6, 0, 400));
                sb.AppendLine("MarginY=" + I("MarginY", 4, 0, 30));
                sb.AppendLine("HideStroke=" + (B("HideStroke", true) ? 1 : 0));
                sb.AppendLine("MoveIcons=" + (B("MoveIcons", true) ? 1 : 0));
                File.WriteAllText(IniPath, sb.ToString(), new UnicodeEncoding(false, true));   // UTF-16 с BOM — так его понимает GetPrivateProfileString
            }
            catch (Exception ex) { Log.Write("TbStyle.ini", ex); }
        }

        // ------------------------------------------------------------ связь с библиотекой в Проводнике
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenEvent(uint access, bool inherit, string name);
        [DllImport("kernel32.dll")] static extern bool SetEvent(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string name, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr mod, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int InitXamlDiagEx([MarshalAs(UnmanagedType.LPWStr)] string endPoint, uint pid,
            [MarshalAs(UnmanagedType.LPWStr)] string diagDll, [MarshalAs(UnmanagedType.LPWStr)] string tapDll,
            Guid tapClsid, [MarshalAs(UnmanagedType.LPWStr)] string initData);

        static bool TapAlive()
        {
            IntPtr h = OpenEvent(0x00100000 /*SYNCHRONIZE*/, false, ReloadEvent);
            if (h == IntPtr.Zero) return false;
            CloseHandle(h); return true;
        }

        static bool Signal()
        {
            IntPtr h = OpenEvent(0x0002 /*EVENT_MODIFY_STATE*/, false, ReloadEvent);
            if (h == IntPtr.Zero) return false;
            SetEvent(h); CloseHandle(h);
            return true;
        }

        // Копия библиотеки с хешем в имени: загруженную в Проводник библиотеку нельзя перезаписать,
        // а после обновления TrayKit Проводник должен получить новую.
        static string PrepareDll()
        {
            string src = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "native", "TrayKitTap.dll");
            if (!File.Exists(src)) Download(src);
            byte[] data = File.ReadAllBytes(src);
            string hash;
            using (var md5 = MD5.Create()) hash = BitConverter.ToString(md5.ComputeHash(data)).Replace("-", "").Substring(0, 8).ToLowerInvariant();
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrayKit", "tap");
            Directory.CreateDirectory(dir);
            string dst = Path.Combine(dir, "TrayKitTap-" + hash + ".dll");
            if (!File.Exists(dst)) File.WriteAllBytes(dst, data);
            foreach (var old in Directory.GetFiles(dir, "TrayKitTap-*.dll"))
                if (!string.Equals(old, dst, StringComparison.OrdinalIgnoreCase)) try { File.Delete(old); } catch { }
            return dst;
        }

        // Папки native может не быть: её не копировали старые версии автообновления. Берём библиотеку с GitHub.
        static void Download(string dst)
        {
            string url = "https://raw.githubusercontent.com/" + Updater.Repo + "/" + Updater.Branch + "/native/TrayKitTap.dll";
            Log.Trace("Стиль панели: скачиваю " + url);
            try
            {
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                string tmp = dst + ".tmp";
                using (var wc = new System.Net.WebClient())
                {
                    wc.Headers[System.Net.HttpRequestHeader.UserAgent] = "TrayKit";
                    wc.DownloadFile(url, tmp);
                }
                if (new FileInfo(tmp).Length < 10000) { File.Delete(tmp); throw new Exception("скачан неполный файл"); }
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(tmp, dst);
            }
            catch (Exception ex)
            {
                throw new Exception("Нет файла " + dst + " и не удалось скачать его с GitHub (" + ex.Message + "). Скачайте его вручную: " + url);
            }
        }

        void Inject()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            var ui = SynchronizationContext.Current;
            Status = "Подключаюсь к Проводнику…";
            var t = new Thread(() =>
            {
                string result;
                bool ok = false;
                try { ok = DoInject(out result); }
                catch (Exception ex) { result = ex.Message; Log.Write("TbStyle.Inject", ex); }
                finally { busy = 0; }
                Log.Trace("Стиль панели: " + result);
                if (ui != null) ui.Post(_ => AfterInject(ok, result), null);
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void AfterInject(bool ok, string result)
        {
            Status = result;
            if (!Running) { if (ok) { WriteIni(false); Signal(); } return; }
            // Сразу после запуска Проводника XAML панели может быть ещё не загружен — пробуем ещё несколько раз.
            if (!ok && retries++ < 6) StartRetry(3000);
        }

        static bool DoInject(out string result)
        {
            IntPtr tray = FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) { result = "Панель задач не найдена"; return false; }
            uint pid;
            GetWindowThreadProcessId(tray, out pid);
            if (pid == 0) { result = "Не удалось определить процесс Проводника"; return false; }

            string dll = PrepareDll();
            IntPtr xaml = LoadLibraryEx("Windows.UI.Xaml.dll", IntPtr.Zero, 0x00000800 /*LOAD_LIBRARY_SEARCH_SYSTEM32*/);
            if (xaml == IntPtr.Zero) { result = "Нет Windows.UI.Xaml.dll (нужна Windows 11)"; return false; }
            IntPtr fn = GetProcAddress(xaml, "InitializeXamlDiagnosticsEx");
            if (fn == IntPtr.Zero) { result = "Нет InitializeXamlDiagnosticsEx в Windows.UI.Xaml.dll"; return false; }
            var init = (InitXamlDiagEx)Marshal.GetDelegateForFunctionPointer(fn, typeof(InitXamlDiagEx));

            int hr = 0;
            // Имя канала уже может быть занято прошлым подключением — пробуем следующие.
            for (int i = 1; i <= 10; i++)
            {
                hr = init("VisualDiagConnection" + i, pid, null, dll, Clsid, IniPath);
                Log.Trace("InitializeXamlDiagnosticsEx(VisualDiagConnection" + i + ", pid " + pid + ") = 0x" + hr.ToString("X8"));
                if (hr >= 0) break;
            }
            if (hr < 0) { result = "Ошибка подключения 0x" + hr.ToString("X8"); return false; }
            // Библиотека создаёт событие перезагрузки, когда Проводник её загрузил.
            for (int i = 0; i < 30 && !TapAlive(); i++) Thread.Sleep(100);
            result = TapAlive() ? "Подключено к Проводнику (pid " + pid + ")" : "Проводник принял запрос, но библиотека не ответила — см. tap.log";
            return TapAlive();
        }

        // ------------------------------------------------------------ интерфейс
        void Live(string key, int v)
        {
            Cfg.Set(K(key), v);
            saveLater = true;
            if (!Running) return;
            if (debounce == null)
            {
                debounce = new System.Windows.Forms.Timer { Interval = 250 };
                debounce.Tick += (o, e) => { debounce.Stop(); WriteIni(true); if (!Signal()) Inject(); };
            }
            debounce.Stop(); debounce.Start();
        }
        bool saveLater;
        public override void FlyoutClosed() { if (saveLater) { Cfg.Save(); saveLater = false; } }

        static void RestartExplorer()
        {
            // Завершённый Проводник Windows перезапускает сама (AutoRestartShell).
            foreach (var p in Process.GetProcessesByName("explorer")) try { p.Kill(); } catch { }
            var t = new System.Windows.Forms.Timer { Interval = 6000 };
            t.Tick += (o, e) =>
            {
                t.Stop(); t.Dispose();
                if (FindWindow("Shell_TrayWnd", null) == IntPtr.Zero) try { Process.Start("explorer.exe"); } catch { }
            };
            t.Start();
        }

        public override void Flyout(FPage p)
        {
            string mode = S("Mode", "acrylic");
            int mi = Math.Max(0, Array.IndexOf(Modes, mode));
            p.Tile("", "Стиль панели", Enabled ? ModeNames[mi] : "Выкл.", Enabled,
                () => { Cfg.Set(K("Enabled"), !Enabled); Cfg.Save(); App.Reload(); },
                pg =>
                {
                    pg.Info(Enabled ? Status : "Выключено (эксперимент)", "");
                    if (!Enabled) pg.Item("Включить", () => { Cfg.Set(K("Enabled"), true); Cfg.Save(); App.Reload(); }, false, "");
                    pg.Header("Фон");
                    string md = S("Mode", "acrylic");
                    for (int i = 0; i < Modes.Length; i++)
                    {
                        string m = Modes[i];
                        pg.Item(ModeNames[i], () => { Cfg.Set(K("Mode"), m); Cfg.Save(); if (Running) { WriteIni(true); if (!Signal()) Inject(); } }, md == m);
                    }
                    if (md == "acrylic") pg.Slider("", "Непрозрачность материала, %", 0, 100, I("Opacity", 100, 0, 100), v => Live("Opacity", v));
                    if (md == "tint") pg.Slider("", "Непрозрачность цвета, %", 0, 100, I("TintAlpha", 50, 0, 100), v => Live("TintAlpha", v));
                    pg.Header("Форма");
                    pg.Slider("", "Радиус углов, px", 0, 40, I("Radius", 8, 0, 40), v => Live("Radius", v));
                    pg.Slider("", "Отступ слева и справа, px", 0, 400, I("MarginX", 6, 0, 400), v => Live("MarginX", v));
                    pg.Slider("", "Отступ сверху и снизу, px", 0, 30, I("MarginY", 4, 0, 30), v => Live("MarginY", v));
                    bool mv = B("MoveIcons", true);
                    pg.Item("Сдвигать значки вместе с фоном", () => { Cfg.Set(K("MoveIcons"), !mv); Cfg.Save(); if (Running) { WriteIni(true); if (!Signal()) Inject(); } }, mv, "\uE8AB");
                    pg.Item("Перезапустить Проводник", RestartExplorer, false, "").CloseAfter = true;
                    pg.Item("Открыть журнал", () => { try { Process.Start("notepad.exe", "\"" + LogPath + "\""); } catch { } }, false, "").CloseAfter = true;
                });
        }

        public override void Settings(Page p)
        {
            p.Choice(K("Mode"), "Фон панели", Modes, ModeNames, "acrylic");
            p.Int(K("Opacity"), "Непрозрачность материала (режим «Системный материал»), %", 0, 100, 100);
            p.Color(K("Tint"), "Цвет (режим «Полупрозрачный цвет»)", Color.FromArgb(32, 32, 32));
            p.Int(K("TintAlpha"), "Непрозрачность цвета, %", 0, 100, 50);
            p.Int(K("Radius"), "Радиус углов, px", 0, 40, 8);
            p.Int(K("MarginX"), "Отступ фона слева и справа, px", 0, 400, 6);
            p.Int(K("MarginY"), "Отступ фона сверху и снизу, px", 0, 30, 4);
            p.Bool(K("HideStroke"), "Убрать светлую линию по верхнему краю", true);
            p.Bool(K("MoveIcons"), "Сдвигать значки и трей вместе с фоном (как в Windhawk)", true);
            p.Button("Перезапустить Проводник", RestartExplorer);
            p.Button("Открыть журнал (tap.log)", () => { try { Process.Start("notepad.exe", "\"" + LogPath + "\""); } catch { } });
            p.Note("Экспериментальная функция. TrayKit подключает к Проводнику библиотеку native\\TrayKitTap.dll — так же работают Windhawk и TranslucentTB. Если панель выглядит странно, выключите модуль или нажмите «Перезапустить Проводник»: всё вернётся к обычному виду. Антивирус может предупредить о внедрении в Проводник. Не включайте вместе с модулем «Панель задач», TranslucentTB и стилями панели в Windhawk. Для эффекта «Системный материал» в Windows должны быть включены эффекты прозрачности (Параметры → Персонализация → Цвета).");
        }
    }
}
