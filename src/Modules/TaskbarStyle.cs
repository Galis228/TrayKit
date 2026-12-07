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
        public override string Title { get { return "Панель задач"; } }
        public override string Description { get { return "Плавающая, короткая или прозрачная панель задач Windows 11 со скруглёнными углами — как в Windhawk. Не включайте вместе с TranslucentTB и стилями панели в Windhawk."; } }
        public override bool DefaultEnabled { get { return false; } }
        public override bool FlyoutWhenDisabled { get { return true; } }

        static readonly Guid Clsid = new Guid("1ff4d2d7-c3e2-433a-ae8f-a20bea351cc8");
        const string ReloadEvent = "Local\\TrayKitTapReload";
        static readonly string[] Bgs = { "blur", "color", "none" };
        static readonly string[] BgNames = { "Размытие", "Цвет", "Без фона" };

        // Готовые варианты формы: ширина %, скругление, отступ от края. Фон и прозрачность они не трогают.
        class Preset { public string Name, Glyph; public int Width, Radius, Edge; }
        static readonly Preset[] Presets =
        {
            new Preset { Name = "Во всю ширину", Glyph = "\uE75B", Width = 100, Radius = 0, Edge = 0 },
            new Preset { Name = "Плавающая", Glyph = "\uE737", Width = 98, Radius = 12, Edge = 4 },
            new Preset { Name = "Док по центру", Glyph = "\uE8A0", Width = 60, Radius = 22, Edge = 4 },
        };

        string Bg { get { string v = S("Bg", ""); return Array.IndexOf(Bgs, v) >= 0 ? v : "blur"; } }
        int Transp { get { return I("Transp", 50, 0, 100); } }
        int WidthPct { get { return I("Width", 98, 30, 100); } }
        int Radius { get { return I("Radius", 12, 0, 30); } }
        int Edge { get { return I("Edge", 4, 0, 16); } }

        Preset Current()
        {
            foreach (var p in Presets)
                if (p.Width == WidthPct && p.Radius == Radius && p.Edge == Edge) return p;
            return null;
        }

        void ApplyPreset(Preset p)
        {
            Cfg.Set(K("Width"), p.Width);
            Cfg.Set(K("Radius"), p.Radius); Cfg.Set(K("Edge"), p.Edge);
            Cfg.Set(K("Enabled"), true); Cfg.Save();
            if (Running) Push(); else App.Reload();
        }

        // Раньше панель обрезалась отдельным модулем «Панель задач» (регион окна). Теперь всё здесь:
        // снимаем старый регион и переносим включённость.
        public TaskbarStyleModule()
        {
            try
            {
                if (Cfg.Get("Taskbar.Enabled", null) != null)
                {
                    bool was = Cfg.GetBool("Taskbar.Enabled", false);
                    Cfg.Remove("Taskbar.Enabled");
                    if (was)
                    {
                        Cfg.Set(K("Enabled"), true);
                        foreach (var cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                            for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); h != IntPtr.Zero; h = FindWindowEx(IntPtr.Zero, h, cls, null))
                                SetWindowRgn(h, IntPtr.Zero, true);
                    }
                    Cfg.Save();
                }
            }
            catch (Exception ex) { Log.Write("TbStyle.Migrate", ex); }
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);

        public static string Status = "Не подключено";
        static string IniPath { get { return Path.Combine(Cfg.Dir, "taskbar-style.ini"); } }
        static string LogPath { get { return Path.Combine(Cfg.Dir, "tap.log"); } }

        int busy;
        System.Windows.Forms.Timer retry, debounce;
        int retries;

        protected override void Start() { Push(); }

        // В Проводнике может работать старая библиотека (TrayKit обновился, а Проводник — нет).
        // Новая метит себя событием с хешем в имени; если его нет — перезапускаем Проводник один раз.
        static bool restartedForUpdate;
        static bool StaleTap()
        {
            try
            {
                string name = Path.GetFileNameWithoutExtension(PrepareDll());
                IntPtr h = OpenEvent(0x00100000, false, "Local\\" + name);
                if (h == IntPtr.Zero) return true;
                CloseHandle(h); return false;
            }
            catch { return false; }
        }

        protected override void Restart() { Push(); }

        protected override void Stop()
        {
            StopTimers();
            if (saveLater) { Cfg.Save(); saveLater = false; }
            // При выходе из TrayKit оформление остаётся (библиотека живёт в Проводнике до его перезапуска).
            // Снимаем его, только когда модуль выключили.
            if (App.Exiting) return;
            WriteIni(false);
            Signal();   // библиотека вернёт исходные свойства
        }

        // Перезапуск Проводника или смена мониторов: если библиотеки в новом Проводнике нет — подключаемся заново.
        public override void OnDisplayChanged()
        {
            if (TapAlive()) { WriteIni(true); Signal(); return; }   // могла смениться ширина экрана
            retries = 0;
            StartRetry(4000);
        }

        void StartRetry(int ms)
        {
            if (retry == null) { retry = new System.Windows.Forms.Timer(); retry.Tick += (o, e) => { retry.Stop(); if (Running && !TapAlive()) Inject(); }; }
            retry.Interval = ms; retry.Stop(); retry.Start();
        }

        void StopTimers() { if (retry != null) retry.Stop(); if (debounce != null) debounce.Stop(); }

        // Отступ сбоку в единицах XAML (без учёта масштаба), чтобы панель заняла WidthPct % ширины экрана.
        static int SideMargin(int pct)
        {
            if (pct >= 100) return 0;
            double scale = 1;
            try { IntPtr t = FindWindow("Shell_TrayWnd", null); uint dpi = t != IntPtr.Zero ? GetDpiForWindow(t) : 0; if (dpi > 0) scale = dpi / 96.0; } catch { }
            double w = Screen.PrimaryScreen.Bounds.Width / scale;
            return (int)Math.Round(w * (100 - pct) / 200.0);
        }

        void WriteIni(bool on)
        {
            try
            {
                Directory.CreateDirectory(Cfg.Dir);
                Color c = C("Tint", Color.FromArgb(32, 32, 32));
                int opaque = 100 - Transp;
                string bg = Bg;
                var sb = new StringBuilder();
                sb.AppendLine("[Style]");
                sb.AppendLine("Enabled=" + (on ? 1 : 0));
                sb.AppendLine("Mode=" + (bg == "color" ? "tint" : bg == "none" ? "clear" : "acrylic"));
                // При размытии цвет — лишь оттенок поверх него: даже при 0 % прозрачности размытие слегка видно.
                int alpha = (bg == "blur" ? opaque * 80 / 100 : opaque) * 255 / 100;
                sb.AppendLine("Color=" + string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", alpha, c.R, c.G, c.B));
                sb.AppendLine("Opacity=" + opaque);
                sb.AppendLine("Radius=" + Radius);
                sb.AppendLine("MarginX=" + SideMargin(WidthPct));
                sb.AppendLine("MarginY=" + Edge);
                sb.AppendLine("HideStroke=" + (B("HideStroke", true) ? 1 : 0));
                sb.AppendLine("MoveIcons=" + (B("MoveIcons", true) ? 1 : 0));
                string bt = S("BlurType", "system");
                sb.AppendLine("BlurType=" + (bt == "blur" ? 3 : bt == "system" ? 5 : 4));
                File.WriteAllText(IniPath, sb.ToString(), new UnicodeEncoding(false, true));   // UTF-16 с BOM — так его понимает GetPrivateProfileString
            }
            catch (Exception ex) { Log.Write("TbStyle.ini", ex); }
        }

        // Передать текущие настройки в Проводник.
        void Push()
        {
            WriteIni(true);
            if (!TapAlive()) { Inject(); return; }
            if (!restartedForUpdate && StaleTap())
            {
                restartedForUpdate = true;
                Log.Trace("Стиль панели: в Проводнике старая библиотека — перезапускаю Проводник");
                Osd.Show("Оформление панели обновилось — перезапускаю Проводник");
                RestartExplorer();
                return;
            }
            Signal();
            Status = "Подключено";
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
        static string preparedDll;
        static string PrepareDll()
        {
            if (preparedDll != null && File.Exists(preparedDll)) return preparedDll;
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
            preparedDll = dst;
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
                debounce.Tick += (o, e) => { debounce.Stop(); Push(); if (saveLater) { Cfg.Save(); saveLater = false; } };
            }
            debounce.Stop(); debounce.Start();
        }
        bool saveLater;
        public override void FlyoutClosed() { if (saveLater) { Cfg.Save(); saveLater = false; } }

        void SetOpt(string key, bool v) { Cfg.Set(K(key), v); Cfg.Save(); if (Running) Push(); }
        void SetOpt(string key, string v) { Cfg.Set(K(key), v); Cfg.Save(); if (Running) Push(); }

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
            var cur = Current();
            p.Tile("\uE75B", "Панель задач", Enabled ? (cur != null ? cur.Name : "Своя форма") + " · " + BgNames[Array.IndexOf(Bgs, Bg)] : "Обычная", Enabled,
                () => { Cfg.Set(K("Enabled"), !Enabled); Cfg.Save(); App.Reload(); },
                Page);
        }

        static readonly string[] ViewShort = { "Обычная", "Широкая", "Плавающая", "Док" };

        void Page(FPage pg)
        {
            var cur = Enabled ? Current() : null;
            int sel = !Enabled ? 0 : cur == null ? -1 : Array.IndexOf(Presets, cur) + 1;
            pg.Seg(sel == -1 ? "Вид — своя форма" : "Вид", ViewShort, sel, i =>
            {
                if (i == 0) { Cfg.Set(K("Enabled"), false); Cfg.Save(); App.Reload(); }
                else ApplyPreset(Presets[i - 1]);
            });
            if (!Enabled) return;

            string bg = Bg;
            pg.Seg("Фон", BgNames, Array.IndexOf(Bgs, bg), i => SetOpt("Bg", Bgs[i]));
            if (bg != "none") pg.Slider("\uE706", "Прозрачность фона, %", 0, 100, Transp, v => Live("Transp", v));
            pg.Slider("\uE740", "Ширина, % экрана", 30, 100, WidthPct, v => Live("Width", v));
            pg.Sub("Дополнительно", More, "\uE713");
        }

        void More(FPage pg)
        {
            if (Bg == "blur")
            {
                string bt = S("BlurType", "system");
                string[] types = { "acrylic", "system", "blur" };
                pg.Seg("Тип размытия", new[] { "Акрил", "Системный", "Простое" }, Math.Max(0, Array.IndexOf(types, bt)), i => SetOpt("BlurType", types[i]));
            }
            pg.Slider("\uE71A", "Скругление углов", 0, 30, Radius, v => Live("Radius", v));
            pg.Slider("\uE70D", "Отступ от края экрана", 0, 16, Edge, v => Live("Edge", v));
            bool mv = B("MoveIcons", true), hs = B("HideStroke", true);
            pg.Item("Кнопки и трей сужаются с фоном", () => SetOpt("MoveIcons", !mv), mv, "\uE8AB");
            pg.Item("Убрать линию сверху", () => SetOpt("HideStroke", !hs), hs, "\uE738");
            var color = pg.Item("Цвет фона…", () => App.OpenSettings(Id), false, "\uE790");
            color.Swatch = C("Tint", Color.FromArgb(32, 32, 32));
            color.CloseAfter = true;
            pg.Item("Сбросить", () =>
            {
                foreach (var k in new[] { "Bg", "Transp", "Width", "Radius", "Edge", "Tint", "MoveIcons", "HideStroke", "BlurType" }) Cfg.Remove(K(k));
                Cfg.Save(); if (Running) Push();
            }, false, "\uE777");
            pg.Item("Перезапустить Проводник", RestartExplorer, false, "\uE72C").CloseAfter = true;
            pg.Item("Журнал", () => { try { Process.Start("notepad.exe", "\"" + LogPath + "\""); } catch { } }, false, "\uE8A5", Running ? Short(Status) : "выкл.").CloseAfter = true;
        }

        static string Short(string s) { return s.Length > 22 ? s.Substring(0, 21) + "…" : s; }

        public override void Settings(Page p)
        {
            p.Choice(K("Bg"), "Фон", Bgs, BgNames, "blur");
            p.Int(K("Transp"), "Прозрачность фона, %", 0, 100, 50);
            p.Color(K("Tint"), "Цвет фона (и оттенок размытия)", Color.FromArgb(32, 32, 32));
            p.Int(K("Width"), "Ширина панели, % экрана", 30, 100, 98);
            p.Int(K("Radius"), "Скругление углов", 0, 30, 12);
            p.Int(K("Edge"), "Отступ от края экрана", 0, 16, 4);
            p.Bool(K("MoveIcons"), "Кнопки и трей сужаются вместе с фоном", true);
            p.Bool(K("HideStroke"), "Убрать светлую линию сверху", true);
            p.Button("Перезапустить Проводник", RestartExplorer);
            p.Button("Открыть журнал", () => { try { Process.Start("notepad.exe", "\"" + LogPath + "\""); } catch { } });
            p.Note("Готовые варианты и ползунки удобнее в панели TrayKit: плитка «Панель задач» — изменения видны сразу. Оформление меняется внутри Проводника (как в Windhawk); если панель выглядит странно, выключите модуль или нажмите «Перезапустить Проводник». Для «Размытия» в Windows должны быть включены эффекты прозрачности.");
        }
    }
}
