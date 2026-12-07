// «Не засыпать»: запрет сна (и, по желанию, отключения экрана) на время или до отмены.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TrayKit
{
    class AwakeModule : Module
    {
        public override string Id { get { return "Awake"; } }
        public override string Title { get { return "Не засыпать"; } }
        public override string Description { get { return "Запрещает компьютеру уходить в сон, пока включено. Включается в меню."; } }

        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 1, ES_DISPLAY_REQUIRED = 2;
        readonly TrayIcon icon;
        bool active;
        DateTime? until;

        public AwakeModule() { icon = NewIcon("Не засыпать"); }

        protected override void Start() { if (B("Remember", false) && B("Active", false)) On(null); }
        protected override void Stop() { Off(false); }
        protected override void Restart() { if (active) Apply(); }

        void On(TimeSpan? duration)
        {
            active = true;
            until = duration.HasValue ? DateTime.Now + duration.Value : (DateTime?)null;
            Apply();
            Cfg.Set(K("Active"), true); Cfg.Save();
        }

        void Off(bool save = true)
        {
            if (!active) return;
            active = false;
            until = null;
            Native.SetThreadExecutionState(ES_CONTINUOUS);
            icon.Visible = false;
            if (save) { Cfg.Set(K("Active"), false); Cfg.Save(); }
        }

        void Apply()
        {
            uint f = ES_CONTINUOUS | ES_SYSTEM_REQUIRED;
            if (B("Display", false)) f |= ES_DISPLAY_REQUIRED;
            Native.SetThreadExecutionState(f);
        }

        public override void Tick(int sec)
        {
            if (!active) { icon.Visible = false; return; }
            if (until.HasValue && DateTime.Now >= until.Value) { Off(); Osd.Show("Сон снова разрешён"); return; }
            if (B("ShowIcon", true))
            {
                string tip = "Не засыпать: " + (until.HasValue ? "до " + until.Value.ToString("HH:mm") : "пока не отключу");
                icon.Set("☕", C("Color", Color.FromArgb(0xFF, 0xCC, 0x80)), tip, "Segoe UI Symbol");
                icon.Click = () => { Off(); Osd.Show("Сон снова разрешён"); };
            }
            else icon.Visible = false;
        }

        public override void Menu(ToolStripItemCollection items)
        {
            var m = Ui.Sub(active ? "Не засыпать: " + (until.HasValue ? "до " + until.Value.ToString("HH:mm") : "вкл") : "Не засыпать");
            m.Checked = active;
            m.DropDownItems.Add(Ui.Item("Выключено", () => Off(), !active));
            m.DropDownItems.Add(Ui.Item("Пока не отключу", () => On(null), active && !until.HasValue));
            foreach (int h in new[] { 1, 2, 4, 8 })
            {
                int hh = h;
                m.DropDownItems.Add(Ui.Item(h + " ч", () => On(TimeSpan.FromHours(hh))));
            }
            m.DropDownItems.Add(new ToolStripSeparator());
            m.DropDownItems.Add(Ui.Item("Не выключать экран", () =>
            {
                Cfg.Set(K("Display"), !B("Display", false)); Cfg.Save();
                if (active) Apply();
            }, B("Display", false)));
            items.Add(m);
        }

        public override void Flyout(FPage p)
        {
            p.Tile("\uE7F8", "Не засыпать", active ? (until.HasValue ? "до " + until.Value.ToString("HH:mm") : "Вкл") : "Выкл", active,
                () => { if (active) Off(); else On(null); },
                pg =>
                {
                    pg.Item("Выключено", () => Off(), !active);
                    pg.Item("Пока не отключу", () => On(null), active && !until.HasValue);
                    foreach (int h in new[] { 1, 2, 4, 8 }) { int hh = h; pg.Item(h + " ч", () => On(TimeSpan.FromHours(hh)), false, "\uE916"); }
                    pg.Header("Дополнительно");
                    pg.Item("Не выключать экран", () => { Cfg.Set(K("Display"), !B("Display", false)); Cfg.Save(); if (active) Apply(); }, B("Display", false));
                });
        }

        public override void Settings(Page p)
        {
            p.Bool(K("Display"), "Также не выключать экран", false);
            p.Bool(K("ShowIcon"), "Показывать иконку ☕, пока включено (клик — выключить)", true);
            p.Color(K("Color"), "Цвет иконки", Color.FromArgb(0xFF, 0xCC, 0x80));
            p.Bool(K("Remember"), "Восстанавливать «Не засыпать» после перезапуска программы", false);
        }
    }
}
