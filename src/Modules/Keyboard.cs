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
        public override string Description { get { return "Для ноутбуков HP OMEN/Victus (через BIOS, как OMEN Gaming Hub). Включение и выключение, цвета 4 зон на схеме клавиатуры, автоотключение при бездействии и на батарее."; } }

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
            Background(() =>
            {
                bool on = HpWmi.Backlight != true;
                HpWmi.Backlight = on;
                blCached = on;
                autoOff = false;
            }, () => Osd.Show("Подсветка клавиатуры " + (blCached == true ? "включена" : "выключена")));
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
                    bool off = false;
                    Background(() => { if (HpWmi.Backlight == true) { HpWmi.Backlight = false; off = true; } },
                        () => { if (off) { autoOff = true; blCached = false; } });
                }
                else if (autoOff && idle < 2) { autoOff = false; blCached = true; Background(() => { HpWmi.Backlight = true; }); }
            }
        }

        public override void OnPowerChanged(bool onAc)
        {
            if (!HpWmi.Available || onAc == lastAc) return;
            lastAc = onAc;
            if (B("OffOnBattery", false)) { blCached = onAc; autoOff = false; Background(() => { HpWmi.Backlight = onAc; }); }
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
                m.DropDownItems.Add(Ui.Item("Мои цвета зон", () => ApplyColors(Zones())));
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
        bool colorsProbed;
        int selZone = -1;   // зона, выбранная на схеме клавиатуры (-1 — все)

        static readonly int[] IdleValues = { 0, 30, 60, 300 };

        void SetBacklight(bool on)
        {
            blCached = on; autoOff = false;
            Background(() => { HpWmi.Backlight = on; });
        }

        // Покрасить выбранную зону (или все) и сразу отправить цвета в BIOS.
        void Paint(Color c)
        {
            var z = Zones();
            for (int i = 0; i < 4; i++) if (selZone < 0 || selZone == i) { z[i] = c; Cfg.Set(K("Zone" + i), c); }
            Cfg.Save();
            ApplyColors(z);
        }

        void ApplyColors(Color[] z)
        {
            blCached = true; autoOff = false;
            Background(() => { HpWmi.SetColors(z); HpWmi.Backlight = true; });
        }

        void PickCustom()
        {
            using (var d = new ColorDialog { FullOpen = true, Color = Zones()[selZone < 0 ? 0 : selZone] })
                if (d.ShowDialog() == DialogResult.OK) Paint(d.Color);
        }

        void KbPage(FPage pg)
        {
            bool on = blCached == true;
            pg.Item("Подсветка включена", () => SetBacklight(!on), on, "");
            if (hasColors == true)
            {
                var z = Zones();
                pg.Header(selZone < 0 ? "Цвет всей клавиатуры · нажмите на клавишу, чтобы выбрать зону" : "Цвет зоны «" + FKeys.ZoneNames[selZone] + "»");
                pg.Keys(z, selZone, v => selZone = v);
                Color cur = z[selZone < 0 ? 0 : selZone];
                bool same = true;
                if (selZone < 0) for (int i = 1; i < 4; i++) if (z[i].ToArgb() != z[0].ToArgb()) same = false;
                int sel = -1;
                if (same) for (int i = 0; i < Presets.Length; i++) if (Presets[i].ToArgb() == cur.ToArgb()) sel = i;
                pg.Swatches(Presets, sel, i => Paint(Presets[i]), PickCustom);
                pg.Item("Применить мои цвета ещё раз", () => ApplyColors(Zones()), false, "");
            }
            else if (hasColors == null) pg.Info("Проверяю поддержку цветов…", "");
            pg.Header("Автоматически");
            int idle = I("IdleOff", 0, 0, 3600);
            pg.Seg("Выключать при бездействии", new[] { "Нет", "30 с", "1 мин", "5 мин" }, Array.IndexOf(IdleValues, idle),
                i => { Cfg.Set(K("IdleOff"), IdleValues[i]); Cfg.Save(); });
            bool bat = B("OffOnBattery", false);
            pg.Item("Выключать на батарее", () => { Cfg.Set(K("OffOnBattery"), !bat); Cfg.Save(); }, bat, "");
            bool st = B("ApplyOnStart", false);
            pg.Item("Применять цвета при запуске", () => { Cfg.Set(K("ApplyOnStart"), !st); Cfg.Save(); }, st, "");
        }

        public override void Flyout(FPage p)
        {
            if (!HpWmi.Available) return;
            if (p.Fresh)
                Background(() =>
                {
                    blCached = HpWmi.Backlight;
                    if (!colorsProbed) { hasColors = HpWmi.ColorTable() != null; colorsProbed = true; }
                });
            // BIOS без подсветки (rc≠0 на чтение, например Pavilion 15-ec) — плитку не показываем.
            if (colorsProbed && blCached == null) return;
            string sub = blCached == true ? "Вкл" : blCached == false ? "Выкл" : "…";
            p.Tile("", "Подсветка", sub, blCached == true, () => SetBacklight(blCached != true), KbPage);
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
            foreach (int i in new[] { 2, 3, 1, 0 }) p.Color(K("Zone" + i), "Зона «" + FKeys.ZoneNames[i] + "»", DefZones[i]);
            p.Note("Цвета применяются сразу из панели (плитка «Подсветка») или пунктом «Мои цвета зон» в меню.");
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
