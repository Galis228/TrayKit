// Подсветка клавиатуры HP OMEN: вкл/выкл, цвета 4 зон, автоотключение при бездействии.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TrayKit
{
    class KeyboardModule : Module
    {
        public override string Id { get { return "Keyboard"; } }
        public override string Title { get { return "Подсветка клавиатуры"; } }
        public override string Description { get { return "Для ноутбуков HP OMEN/Victus (через BIOS, как OMEN Gaming Hub). Включение, выключение, цвета 4 зон, автоотключение при бездействии."; } }

        bool autoOff;          // подсветку выключили мы из-за бездействия
        bool idleChecked;
        bool? hasColors;
        int hotkeyId;
        bool lastAc = true;

        static readonly string[] PresetNames = { "Белый", "Красный", "Оранжевый", "Жёлтый", "Зелёный", "Голубой", "Синий", "Фиолетовый", "Розовый" };
        static readonly Color[] Presets = {
            Color.White, Color.FromArgb(255, 0, 0), Color.FromArgb(255, 80, 0), Color.FromArgb(255, 200, 0), Color.FromArgb(0, 255, 0),
            Color.FromArgb(0, 200, 255), Color.FromArgb(0, 40, 255), Color.FromArgb(140, 0, 255), Color.FromArgb(255, 0, 140) };
        static readonly Color[] DefZones = { Color.FromArgb(255, 0, 0), Color.FromArgb(255, 0, 0), Color.FromArgb(255, 0, 0), Color.FromArgb(255, 0, 0) };

        protected override void Start()
        {
            if (!HpWmi.Available) return;
            autoOff = false;
            lastAc = Native.OnAc;
            if (B("ApplyOnStart", false)) { HpWmi.SetColors(Zones()); }
            string hk = S("Hotkey", "");
            if (hk != "") hotkeyId = App.Msg.AddHotkey(hk, Toggle);
        }

        protected override void Stop()
        {
            App.Msg.RemoveHotkey(hotkeyId); hotkeyId = 0;
            if (autoOff) { HpWmi.Backlight = true; autoOff = false; }
        }

        Color[] Zones()
        {
            var z = new Color[4];
            for (int i = 0; i < 4; i++) z[i] = C("Zone" + i, DefZones[i]);
            return z;
        }

        void Toggle()
        {
            bool on = HpWmi.Backlight != true;
            HpWmi.Backlight = on;
            autoOff = false;
            Osd.Show("Подсветка клавиатуры " + (on ? "включена" : "выключена"));
        }

        public override void Tick(int sec)
        {
            if (!HpWmi.Available) return;
            int idleLimit = I("IdleOff", 0, 0, 3600);
            if (idleLimit > 0)
            {
                int idle = Native.IdleSeconds();
                if (idle < idleLimit) idleChecked = false;
                if (!autoOff && !idleChecked && idle >= idleLimit)
                {
                    idleChecked = true;   // состояние спрашиваем у BIOS один раз за период бездействия
                    if (HpWmi.Backlight == true) { HpWmi.Backlight = false; autoOff = true; }
                }
                else if (autoOff && idle < 2) { HpWmi.Backlight = true; autoOff = false; }
            }
        }

        public override void OnPowerChanged(bool onAc)
        {
            if (!HpWmi.Available || onAc == lastAc) return;
            lastAc = onAc;
            if (!onAc && B("OffOnBattery", false)) { HpWmi.Backlight = false; }
            if (onAc && B("OffOnBattery", false)) { HpWmi.Backlight = true; autoOff = false; }
        }

        public override void Menu(ToolStripItemCollection items)
        {
            if (!HpWmi.Available) return;
            var m = Ui.Sub("Подсветка клавиатуры");
            bool? on = HpWmi.Backlight;
            m.DropDownItems.Add(Ui.Item("Включена", () => { HpWmi.Backlight = on != true; autoOff = false; }, on == true));
            if (hasColors == null) hasColors = HpWmi.ColorTable() != null;
            if (hasColors == true)
            {
                m.DropDownItems.Add(new ToolStripSeparator());
                m.DropDownItems.Add(Ui.Item("Мои цвета зон", () => { HpWmi.SetColors(Zones()); HpWmi.Backlight = true; }));
                for (int i = 0; i < Presets.Length; i++)
                {
                    Color c = Presets[i];
                    var it = Ui.Item(PresetNames[i], () =>
                    {
                        HpWmi.SetColors(new[] { c, c, c, c });
                        HpWmi.Backlight = true;
                        for (int z = 0; z < 4; z++) Cfg.Set(K("Zone" + z), c);
                        Cfg.Save();
                    });
                    it.Image = Swatch(c);
                    m.DropDownItems.Add(it);
                }
            }
            items.Add(m);
        }

        static Bitmap Swatch(Color c)
        {
            var b = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                using (var br = new SolidBrush(c)) g.FillEllipse(br, 2, 2, 12, 12);
            }
            return b;
        }

        bool? blCached;

        public override void Flyout(FPage p)
        {
            if (!HpWmi.Available) return;
            if (p.Fresh) blCached = HpWmi.Backlight;
            if (hasColors == null) hasColors = HpWmi.ColorTable() != null;
            Action<FPage> colors = null;
            if (hasColors == true)
                colors = pg =>
                {
                    pg.Item("Мои цвета зон", () => { HpWmi.SetColors(Zones()); HpWmi.Backlight = true; blCached = true; }, false, "\uE790");
                    pg.Header("Один цвет для всей клавиатуры");
                    Color cur = C("Zone0", DefZones[0]);
                    bool same = true;
                    for (int z = 1; z < 4; z++) if (C("Zone" + z, DefZones[z]).ToArgb() != cur.ToArgb()) same = false;
                    for (int i = 0; i < Presets.Length; i++)
                    {
                        Color c = Presets[i];
                        var it = pg.Item(PresetNames[i], () =>
                        {
                            HpWmi.SetColors(new[] { c, c, c, c });
                            HpWmi.Backlight = true; blCached = true;
                            for (int z = 0; z < 4; z++) Cfg.Set(K("Zone" + z), c);
                            Cfg.Save();
                        }, same && c.ToArgb() == cur.ToArgb());
                        it.Swatch = c;
                    }
                };
            p.Tile("\uE765", "Подсветка", blCached == true ? "Вкл" : blCached == false ? "Выкл" : "", blCached == true,
                () => { bool v = blCached != true; HpWmi.Backlight = v; blCached = v; autoOff = false; }, colors);
        }

        public override void Settings(Page p)
        {
            if (!HpWmi.Available)
            {
                p.Note("Интерфейс HP WMI не найден: модуль работает только на ноутбуках HP OMEN/Victus.");
                return;
            }
            int kt = HpWmi.KeyboardType();
            p.Note("Тип клавиатуры по данным BIOS: " + (kt == 3 ? "RGB для каждой клавиши (цвета зон могут не работать)" : kt >= 0 ? "4-зонная" : "неизвестен"));
            p.Header("Цвета зон");
            for (int i = 0; i < 4; i++) p.Color(K("Zone" + i), "Зона " + (i + 1), DefZones[i]);
            p.Note("Порядок зон зависит от модели. Цвета применяются из меню («Мои цвета зон») или кнопкой ниже.");
            p.Bool(K("ApplyOnStart"), "Применять мои цвета при запуске", false);
            p.Header("Поведение");
            p.Int(K("IdleOff"), "Выключать при бездействии через, сек (0 — нет)", 0, 3600, 0);
            p.Bool(K("OffOnBattery"), "Выключать на батарее, включать от сети", false);
            p.Hotkey(K("Hotkey"), "Горячая клавиша вкл/выкл", "");
            p.Button("Проверить HP WMI (диагностика)", () => ShowDiag());
        }

        public static void ShowDiag()
        {
            string r = HpWmi.Diagnose();
            Clipboard.SetText(r);
            MessageBox.Show(r + "\nОтчёт скопирован в буфер обмена.", "TrayKit — HP WMI");
        }
    }
}
