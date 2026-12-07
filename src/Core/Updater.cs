// Автообновление с GitHub. Программа сравнивает последний коммит ветки с установленным,
// скачивает исходники, собирает их встроенным в Windows компилятором csc.exe (как build.cmd),
// подменяет exe и перезапускается. Работающий exe нельзя перезаписать, но можно переименовать:
// старый становится TrayKit.old.exe и удаляется при следующем запуске.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace TrayKit
{
    static class Updater
    {
        public static string Repo { get { return Cfg.Get("Update.Repo", "Galis228/TrayKit"); } }
        public static string Branch { get { return Cfg.Get("Update.Branch", "main"); } }
        public static string Status = "";
        static int busy;
        static SynchronizationContext ui;
        static System.Windows.Forms.Timer timer;

        public static void Init()
        {
            ui = SynchronizationContext.Current;
            // Остаток от прошлого обновления.
            try { string old = Path.Combine(ExeDir, "TrayKit.old.exe"); if (File.Exists(old)) File.Delete(old); } catch { }
            string done = Cfg.Get("Update.Done", "");
            if (done != "")
            {
                Cfg.Set("Update.Done", ""); Cfg.Save();
                Osd.Show("TrayKit обновлён: " + done);
            }
            timer = new System.Windows.Forms.Timer { Interval = 60 * 1000 };   // первая проверка через минуту после запуска
            timer.Tick += (o, e) =>
            {
                timer.Interval = 6 * 3600 * 1000;                               // дальше — раз в 6 часов
                if (Cfg.GetBool("Update.Auto", true)) Check(false);
            };
            timer.Start();
        }

        static string ExeDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }

        // manual — пользователь сам нажал «Проверить»: сообщаем результат в любом случае.
        public static void Check(bool manual)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) { if (manual) Osd.Show("Обновление уже идёт…"); return; }
            if (manual) Osd.Show("Проверяю обновления…");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Run(manual); }
                catch (Exception ex)
                {
                    Status = "Ошибка: " + ex.Message;
                    Log.Write("Обновление", ex);
                    if (manual) Post(() => MessageBox.Show("Не удалось обновить TrayKit:\n\n" + ex.Message, "TrayKit"));
                }
                finally { busy = 0; }
            });
        }

        static void Post(Action a) { if (ui != null) ui.Post(_ => a(), null); }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var wc = new WebClient { Encoding = Encoding.UTF8 };
            wc.Headers[HttpRequestHeader.UserAgent] = "TrayKit-Updater";
            string token = Cfg.Get("Update.Token", "");
            if (token != "") wc.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
            return wc;
        }

        static void Run(bool manual)
        {
            string json;
            using (var wc = Client())
            {
                wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                try { json = wc.DownloadString("https://api.github.com/repos/" + Repo + "/commits/" + Branch); }
                catch (WebException ex)
                {
                    var r = ex.Response as HttpWebResponse;
                    if (r != null && r.StatusCode == HttpStatusCode.NotFound)
                        throw new Exception("Репозиторий " + Repo + " не найден. Если он приватный, укажите токен GitHub в настройках («Общие» → «Обновления»).");
                    throw;
                }
            }
            string sha = Regex.Match(json, "\"sha\"\\s*:\\s*\"([0-9a-f]{40})\"").Groups[1].Value;
            string msg = Regex.Match(json, "\"message\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value;
            msg = Regex.Unescape(msg).Split('\n')[0];
            if (sha == "") throw new Exception("GitHub вернул неожиданный ответ.");

            string cur = Cfg.Get("Update.Sha", "");
            if (cur == "" && !manual)
            {
                // Первый запуск: считаем, что собрана актуальная версия.
                Cfg.Set("Update.Sha", sha); Post(Cfg.Save);
                Status = "Версия " + sha.Substring(0, 7);
                return;
            }
            if (cur == sha)
            {
                Status = "Последняя версия (" + sha.Substring(0, 7) + "), проверено " + DateTime.Now.ToString("HH:mm");
                if (manual) Post(() => Osd.Show("Установлена последняя версия"));
                return;
            }

            Status = "Скачиваю обновление…";
            if (manual) Post(() => Osd.Show("Скачиваю обновление…"));
            string work = Path.Combine(Path.GetTempPath(), "TrayKit_update");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            string zip = Path.Combine(work, "src.zip");
            using (var wc = Client()) wc.DownloadFile("https://api.github.com/repos/" + Repo + "/zipball/" + sha, zip);
            ZipFile.ExtractToDirectory(zip, work);
            string root = Directory.GetDirectories(work).First();

            Status = "Собираю…";
            string newExe = Path.Combine(ExeDir, "TrayKit.new.exe");
            if (File.Exists(newExe)) File.Delete(newExe);
            string output = Compile(root, newExe);
            if (!File.Exists(newExe)) throw new Exception("Сборка не удалась:\n" + Tail(output, 1500));

            // Подмена: работающий exe переименовываем, новый ставим на его место.
            string exe = Application.ExecutablePath, old = Path.Combine(ExeDir, "TrayKit.old.exe");
            if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            File.Move(newExe, exe);
            string cfgSrc = Path.Combine(root, "TrayKit.exe.config");
            if (File.Exists(cfgSrc)) File.Copy(cfgSrc, exe + ".config", true);
            // Готовая библиотека стиля панели (Проводник грузит её копию, так что файл не занят).
            string nativeSrc = Path.Combine(root, "native");
            if (Directory.Exists(nativeSrc))
            {
                string nativeDst = Path.Combine(ExeDir, "native");
                Directory.CreateDirectory(nativeDst);
                foreach (var f in Directory.GetFiles(nativeSrc, "*.dll"))
                    try { File.Copy(f, Path.Combine(nativeDst, Path.GetFileName(f)), true); } catch (Exception ex) { Log.Write("Обновление native", ex); }
            }
            try { Directory.Delete(work, true); } catch { }

            Post(() =>
            {
                Cfg.Set("Update.Sha", sha);
                Cfg.Set("Update.Done", msg.Length > 80 ? msg.Substring(0, 80) + "…" : msg);
                Cfg.Save();
                Program.RelaunchPath = exe;
                App.Exit();
            });
        }

        static string Compile(string src, string outExe)
        {
            string rt = RuntimeEnvironment.GetRuntimeDirectory();
            string csc = Path.Combine(rt, "csc.exe");
            if (!File.Exists(csc)) throw new Exception("Не найден компилятор " + csc);
            string lib = Path.Combine(ExeDir, "lib");
            var args = new StringBuilder();
            args.Append("/nologo /utf8output /target:winexe /optimize+ /platform:x64 ");
            args.Append("/out:\"" + outExe + "\" ");
            args.Append("/win32manifest:\"" + Path.Combine(src, "app.manifest") + "\" ");
            args.Append("/lib:\"" + Path.Combine(rt, "WPF") + "\" ");
            args.Append("/r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ");
            args.Append("/r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ");
            args.Append("/r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll ");
            args.Append("/r:\"" + Path.Combine(lib, "LibreHardwareMonitorLib.dll") + "\" ");
            args.Append("/recurse:\"" + Path.Combine(src, "src") + "\\*.cs\"");
            var psi = new ProcessStartInfo(csc, args.ToString())
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) { try { File.Delete(outExe); } catch { } }
                return o;
            }
        }

        static string Tail(string s, int n) { return s.Length <= n ? s : "…" + s.Substring(s.Length - n); }
    }
}
