// Настройки (ini-файл ключ=значение) и журнал ошибок.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace TrayKit
{
    static class Cfg
    {
        static readonly Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TrayKit"); } }
        static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        public static void Load()
        {
            d.Clear();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0 || line.StartsWith(";")) continue;
                    d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            }
            catch (Exception ex) { Log.Write("Cfg.Load", ex); }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllLines(FilePath, d.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => p.Key + "=" + p.Value));
            }
            catch (Exception ex) { Log.Write("Cfg.Save", ex); }
        }

        public static string Get(string key, string def)
        {
            string v;
            return d.TryGetValue(key, out v) ? v : def;
        }

        public static int GetInt(string key, int def, int min = int.MinValue, int max = int.MaxValue)
        {
            int v;
            if (!int.TryParse(Get(key, null), out v)) v = def;
            return Math.Max(min, Math.Min(max, v));
        }

        public static bool GetBool(string key, bool def)
        {
            string v = Get(key, null);
            return v == null ? def : v == "1";
        }

        public static Color GetColor(string key, Color def)
        {
            string v = Get(key, null);
            if (string.IsNullOrEmpty(v)) return def;
            try { return ColorTranslator.FromHtml(v); } catch { return def; }
        }

        public static void Set(string key, string v) { d[key] = v ?? ""; }
        public static void Remove(string key) { d.Remove(key); }
        public static System.Collections.Generic.IEnumerable<string> Keys() { return d.Keys; }
        public static void Set(string key, int v) { d[key] = v.ToString(); }
        public static void Set(string key, bool v) { d[key] = v ? "1" : "0"; }
        public static void Set(string key, Color c) { d[key] = Hex(c); }

        public static string Hex(Color c) { return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B); }
    }

    static class Log
    {
        static readonly HashSet<string> seen = new HashSet<string>();

        // Одинаковые ошибки пишем один раз, чтобы журнал не рос бесконечно.
        public static void Write(string where, Exception ex)
        {
            Write(where + ": " + ex.GetType().Name + ": " + ex.Message);
        }

        // Пошаговый журнал запуска (перезаписывается при каждом старте): видно, где программа зависла.
        static string tracePath;
        public static void Trace(string msg)
        {
            try
            {
                Directory.CreateDirectory(Cfg.Dir);
                if (tracePath == null)
                {
                    tracePath = Path.Combine(Cfg.Dir, "startup.log");
                    File.WriteAllText(tracePath, "");
                }
                File.AppendAllText(tracePath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }

        public static void Write(string msg)
        {
            try
            {
                if (!seen.Add(msg)) return;
                Directory.CreateDirectory(Cfg.Dir);
                string path = Path.Combine(Cfg.Dir, "error.log");
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }
    }
}
