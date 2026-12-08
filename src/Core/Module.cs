// Базовый класс модуля. Модуль живёт в общем процессе: один таймер раз в секунду,
// одно меню, одно окно настроек. Выключенный модуль ничего не делает.
using System;
using System.Windows.Forms;

namespace TrayKit
{
    abstract class Module
    {
        public abstract string Id { get; }
        public abstract string Title { get; }
        public virtual string Description { get { return ""; } }
        public virtual bool DefaultEnabled { get { return true; } }
        public virtual HwNeeds Needs { get { return HwNeeds.None; } }

        public bool Enabled { get { return Cfg.GetBool(Id + ".Enabled", DefaultEnabled); } }
        public bool Running { get; private set; }

        public void DoStart() { if (Running) return; Running = true; Start(); }

        // Перезапуск после изменения настроек. Иконки не прячем, чтобы Windows не переставляла их в трее.
        public void DoRestart()
        {
            if (!Running) { DoStart(); return; }
            Restart();
        }
        protected virtual void Restart() { Stop(); Start(); }
        public void DoStop()
        {
            if (!Running) return;
            Running = false;
            try { Stop(); }
            finally { foreach (var i in icons) i.Visible = false; }
        }

        // Иконки создаются в конструкторе модуля (см. App: порядок важен).
        readonly System.Collections.Generic.List<TrayIcon> icons = new System.Collections.Generic.List<TrayIcon>();
        protected TrayIcon NewIcon(string name)
        {
            var i = new TrayIcon(Id + "." + icons.Count, name);
            icons.Add(i);
            return i;
        }
        public System.Collections.Generic.IList<TrayIcon> Icons { get { return icons; } }
        // Модуль показывается в панели, даже когда выключен (чтобы его можно было включить оттуда).
        public virtual bool FlyoutWhenDisabled { get { return false; } }
        public bool HasVisibleIcon { get { foreach (var i in icons) if (i.Visible) return true; return false; } }
        public void Dispose() { foreach (var i in icons) i.Dispose(); }

        protected virtual void Start() { }
        protected virtual void Stop() { }

        // Вызывается раз в секунду; sec — номер тика с момента запуска.
        public virtual void Tick(int sec) { }

        // Пункты контекстного меню (вызывается при каждом открытии меню).
        public virtual void Menu(ToolStripItemCollection items) { }

        // Содержимое графической панели (плитки, показатели, ползунки).
        public virtual void Flyout(FPage p) { }
        public virtual void FlyoutClosed() { }

        // Страница в окне настроек.
        public virtual void Settings(Page p) { }

        public virtual void OnPowerChanged(bool onAc) { }
        public virtual void OnDisplayChanged() { }

        // Медленная работа (BIOS HP, мониторы, устройства) — в фоне, чтобы панель не подвисала.
        // После неё панель TrayKit перерисовывается с новыми данными.
        protected void Background(Action work, Action done = null)
        {
            var ui = System.Threading.SynchronizationContext.Current;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { work(); } catch (Exception ex) { Log.Write(Id + ".Background", ex); }
                if (ui != null) ui.Post(__ =>
                {
                    try { if (done != null) done(); } catch (Exception ex) { Log.Write(Id + ".Background", ex); }
                    FlyoutForm.RefreshIfOpen();
                }, null);
            });
        }

        // Удобные обёртки для ключей настроек модуля.
        protected string S(string key, string def) { return Cfg.Get(Id + "." + key, def); }
        protected int I(string key, int def, int min = int.MinValue, int max = int.MaxValue) { return Cfg.GetInt(Id + "." + key, def, min, max); }
        protected bool B(string key, bool def) { return Cfg.GetBool(Id + "." + key, def); }
        protected System.Drawing.Color C(string key, System.Drawing.Color def) { return Cfg.GetColor(Id + "." + key, def); }
        protected string K(string key) { return Id + "." + key; }
    }
}
