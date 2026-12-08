// Вентиляторы и режим производительности HP OMEN.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TrayKit
{
    class OmenModule : Module
    {
        public override string Id { get { return "Omen"; } }
        public override string Title { get { return "Вентиляторы OMEN"; } }
        public override string Description { get { return "Режим производительности (как в OMEN Gaming Hub), максимальные обороты вентиляторов и их скорость в трее. Только для HP OMEN/Victus."; } }

        readonly TrayIcon icon;
        int version = -2;
        bool lastAc = true;

        static readonly string[] ModeIds = { "default", "performance", "cool" };
        static readonly string[] ModeNames = { "Сбалансированный", "Производительность", "Тихий/холодный" };

        public OmenModule() { icon = NewIcon("Обороты вентиляторов"); }

        protected override void Start()
        {
            if (!HpWmi.Available) return;
            lastAc = Native.OnAc;
            if (B("ApplyOnStart", true)) ApplyForPower(lastAc, true);
        }

        int Version
        {
            get
            {
                string v = S("Profile", "auto");
                if (v == "v0") return 0;
                if (v == "v1") return 1;
                if (version == -2) version = HpWmi.ThermalVersion();
                return version == 0 ? 0 : 1;
            }
        }

        byte Code(string mode)
        {
            bool v0 = Version == 0;
            switch (mode)
            {
                case "performance": return v0 ? (byte)0x01 : (byte)0x31;
                case "cool": return v0 ? (byte)0x02 : (byte)0x50;
                default: return v0 ? (byte)0x00 : (byte)0x30;
            }
        }

        void SetMode(string mode, bool quiet = false)
        {
            if (!HpWmi.SetFanMode(Code(mode)))
            {
                if (!quiet) MessageBox.Show("BIOS не принял режим. Попробуйте другую версию профиля в настройках модуля.", "TrayKit");
                return;
            }
            Cfg.Set(K("Mode"), mode); Cfg.Save();
            if (!quiet) Osd.Show("Режим: " + ModeNames[Array.IndexOf(ModeIds, mode)]);
        }

        void ApplyForPower(bool ac, bool startup)
        {
            string m = S(ac ? "ModeAc" : "ModeDc", "keep");
            if (m == "keep") { if (startup && S("Mode", "") != "") SetMode(S("Mode", "default"), true); return; }
            SetMode(m, true);
        }

        public override void OnPowerChanged(bool onAc)
        {
            if (!HpWmi.Available || onAc == lastAc) return;
            lastAc = onAc;
            ApplyForPower(onAc, false);
        }

        public override void Tick(int sec)
        {
            if (!HpWmi.Available || !B("ShowIcon", false)) { icon.Visible = false; return; }
            if (sec % I("IntervalSec", 3, 1, 60) != 0) return;
            var rpm = HpWmi.FanRpm();
            if (rpm == null) { icon.Set("--", C("Color", Color.FromArgb(0xB0, 0xBE, 0xC5)), "Вентиляторы: нет данных"); return; }
            int max = Math.Max(rpm[0], rpm[1]);
            // В иконку помещаются 2 цифры — показываем тысячи об/мин с десятыми: 3.4 = 3400 об/мин.
            string text = max <= 0 ? "0" : (max / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            icon.Set(text, C("Color", Color.FromArgb(0xB0, 0xBE, 0xC5)), "Вентиляторы: CPU " + rpm[0] + ", GPU " + rpm[1] + " об/мин");
        }

        public override void Menu(ToolStripItemCollection items)
        {
            if (!HpWmi.Available) return;
            var m = Ui.Sub("Режим OMEN");
            string cur = S("Mode", "");
            for (int i = 0; i < ModeIds.Length; i++)
            {
                string id = ModeIds[i];
                m.DropDownItems.Add(Ui.Item(ModeNames[i], () => SetMode(id), cur == id));
            }
            m.DropDownItems.Add(new ToolStripSeparator());
            bool? max = HpWmi.MaxFan;
            m.DropDownItems.Add(Ui.Item("Максимальные обороты", () =>
            {
                HpWmi.MaxFan = max != true;
                Osd.Show("Максимальные обороты: " + (max != true ? "вкл" : "выкл"));
            }, max == true));
            var rpm = HpWmi.FanRpm();
            if (rpm != null) m.DropDownItems.Add(Ui.Info("CPU " + rpm[0] + " · GPU " + rpm[1] + " об/мин"));
            items.Add(m);
        }

        bool? maxCached;
        int[] rpmCached;

        // Состояние «макс. оборотов». BIOS не на всех моделях честно сообщает его (0x26 может
        // отвечать «выкл», когда вентиляторы на максимуме), поэтому помним и то, что включили сами.
        bool MaxOn { get { return maxCached == true || B("MaxFanOn", false); } }

        void SetMax(bool v)
        {
            maxCached = v;
            Cfg.Set(K("MaxFanOn"), v); Cfg.Save();
            Osd.Show("Максимальные обороты: " + (v ? "вкл" : "выкл"));
            Background(() => { HpWmi.MaxFan = v; System.Threading.Thread.Sleep(1500); rpmCached = HpWmi.FanRpm(); });
        }

        public override void Flyout(FPage p)
        {
            if (!HpWmi.Available) return;
            if (p.Fresh) Background(() => { bool? m = HpWmi.MaxFan; if (m == true) maxCached = true; rpmCached = HpWmi.FanRpm(); });
            string cur = S("Mode", "");
            int ci = Array.IndexOf(ModeIds, cur);
            p.Tile("\uE945", "Режим OMEN", ci >= 0 ? ModeNames[ci] : "не выбран", cur == "performance", null, pg =>
            {
                string c = S("Mode", "");
                for (int i = 0; i < ModeIds.Length; i++) { string id = ModeIds[i]; pg.Item(ModeNames[i], () => SetMode(id, true), c == id); }
                pg.Header("Вентиляторы");
                bool mx = MaxOn;
                pg.Item("Максимальные обороты", () => SetMax(!mx), mx);
                var r = rpmCached;
                if (r != null) pg.Info("CPU " + r[0] + " · GPU " + r[1] + " об/мин", "\uE7AD");
            });
            bool on = MaxOn;
            p.Tile("\uE7AD", "Макс. обороты", (on ? "Вкл" : "Выкл") + (rpmCached != null ? " · " + Math.Max(rpmCached[0], rpmCached[1]) + " об/мин" : ""), on,
                () => SetMax(!MaxOn));
        }

        public override void Settings(Page p)
        {
            if (!HpWmi.Available)
            {
                p.Note("Интерфейс HP WMI не найден: модуль работает только на ноутбуках HP OMEN/Victus.");
                return;
            }
            var vals = new[] { "keep", "default", "performance", "cool" };
            var names = new[] { "Не менять", ModeNames[0], ModeNames[1], ModeNames[2] };
            p.Choice(K("ModeAc"), "Режим от сети", vals, names, "keep");
            p.Choice(K("ModeDc"), "Режим на батарее", vals, names, "keep");
            p.Bool(K("ApplyOnStart"), "Восстанавливать последний режим при запуске", true);
            p.Bool(K("ShowIcon"), "Показывать обороты в трее (3.4 = 3400 об/мин)", false);
            p.Color(K("Color"), "Цвет", Color.FromArgb(0xB0, 0xBE, 0xC5));
            p.Int(K("IntervalSec"), "Обновление оборотов, сек", 1, 60, 3);
            int v = HpWmi.ThermalVersion();
            p.Choice(K("Profile"), "Версия теплового профиля", new[] { "auto", "v0", "v1" },
                new[] { "Авто (BIOS сообщает: " + (v < 0 ? "?" : "v" + v) + ")", "v0 (старые модели)", "v1 (OMEN 16 и новее)" }, "auto");
            p.Note("Если режим не переключается — смените версию профиля. OMEN Gaming Hub может перезаписывать режим: лучше не держать их запущенными одновременно.");
            p.Button("Проверить HP WMI (диагностика)", () => KeyboardModule.ShowDiag());
        }
    }
}
