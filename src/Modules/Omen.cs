// Вентиляторы и режим производительности HP OMEN.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TrayKit
{
    class OmenModule : Module
    {
        public override string Id { get { return "Omen"; } }
        public override string Title { get { return "Охлаждение"; } }
        public override string Description { get { return "Режим производительности (как в OMEN Gaming Hub), скорость вентиляторов ползунком (авто, фиксированные обороты, максимум) и обороты в трее. HP OMEN/Victus, а также Pavilion Gaming 15-ec1 (через контроллер EC)."; } }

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
            if (FanStep > 0 && !fanWorking) WantFan(FanStep);
            if (levels == null)
                Background(() =>
                {
                    levels = HpWmi.FanLevelsSupported();
                    omenBios = levels == true || HpWmi.OmenBios();
                    if (levels == false) { profileCached = HpWmi.ThermalProfile(); hpProfile = profileCached >= 0; }
                    // Pavilion 15-ec1: BIOS вентиляторами не управляет — управляем напрямую через EC.
                    if (!omenBios && hpProfile != true && PavilionEc.IsSupportedModel()) ecFans = PavilionEc.Open();
                }, () =>
                {
                    int fs = FanStep;
                    if (ecFans) { if (fs > 0) { appliedStep = -1; WantFan(fs); } return; }
                    // Фиксированные обороты, выбранные раньше, на таком BIOS не работают — возвращаем «Авто».
                    if (levels == false && fs > 0 && fs < FanSteps) { Cfg.Set(K("Fan"), 0); Cfg.Save(); }
                    // На обычном HP команда максимума принимается, но ничего не делает — не шлём её зря.
                    if (hpProfile == true && fs > 0) { Cfg.Set(K("Fan"), 0); Cfg.Set(K("MaxFanOn"), false); Cfg.Save(); }
                });   // если режим не менялся (SetMode сам ставит обороты)
        }

        protected override void Stop()
        {
            // Выход из программы или перезапуск модуля: вентиляторы Pavilion отдаём обратно EC,
            // иначе они остались бы на последней ручной скорости без контроля температуры.
            if (ecFans) { PavilionEc.Auto(); appliedStep = -1; ecDuty = -1; }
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
            // Смена режима сбрасывает обороты на кривую BIOS — снова ставим выбранные на ползунке.
            int fs = FanStep;
            if (fs > 0) { appliedStep = -1; WantFan(fs); }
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
            if (!HpWmi.Available) return;
            // И фиксированный уровень, и максимум BIOS держит ~2 мин после последней команды,
            // потом возвращает свою кривую (вентиляторы могут встать) — подтверждаем раз в 30 с.
            int fs = FanStep;
            // Фиксированный уровень — только если BIOS его умеет (на Pavilion и др. есть лишь максимум).
            if (ecFans)
            {
                // EC: каждые 3 с проверяем температуру (защита от перегрева при низкой ручной скорости).
                if (fs > 0 && !fanWorking && !fanTesting && (DateTime.Now - fanApplied).TotalSeconds >= 5) WantFan(fs);
            }
            else if (fs > 0 && (fs >= FanSteps || levels != false) && !fanWorking && !fanTesting && (DateTime.Now - fanApplied).TotalSeconds >= 30) WantFan(fs);
            if (!B("ShowIcon", false)) { icon.Visible = false; return; }
            if (sec % I("IntervalSec", 3, 1, 60) != 0) return;
            ReadRpm(UpdateIcon);
        }

        void UpdateIcon()
        {
            var rpm = rpmCached;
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
            int fs = FanStep;
            m.DropDownItems.Add(Ui.Item("Вентиляторы: авто", () => SetFan(0), fs == 0));
            m.DropDownItems.Add(Ui.Item("Максимальные обороты", () => SetFan(FanSteps), fs >= FanSteps));
            var rpm = rpmCached;
            if (rpm != null) m.DropDownItems.Add(Ui.Info("CPU " + rpm[0] + " · GPU " + rpm[1] + " об/мин"));
            items.Add(m);
        }

        int[] rpmCached;

        // ---------------------------------------------- скорость вентиляторов
        // Ползунок: 0 — авто (управляет BIOS), 1…9 — фиксированные обороты, 10 — максимум.
        const int FanSteps = 10;
        int FanStep
        {
            get
            {
                // Перенос старой настройки «макс. обороты».
                if (Cfg.Get(K("Fan"), null) == null && B("MaxFanOn", false)) return FanSteps;
                return I("Fan", 0, 0, FanSteps);
            }
        }
        int FanTop { get { return I("FanTop", 55, 30, 80); } }   // максимум, сотни об/мин (узнаём в режиме «Макс»)

        int Level(int step) { return 20 + (FanTop - 2 - 20) * (step - 1) / (FanSteps - 2); }

        // «Обороты выше заводского предела» (экспериментально, включается в настройках).
        // Верх ползунка до «Макс» — предел, который BIOS реально выставил при проверке, у каждого вентилятора свой.
        bool HighFan { get { return B("HighFan", false); } }
        int TopCpu { get { return I("FanTopCpu", 55, 30, 90); } }
        int TopGpu { get { return I("FanTopGpu", 57, 30, 90); } }
        int LevelCpu(int step) { return HighFan ? 20 + (TopCpu - 20) * (step - 1) / (FanSteps - 2) : Level(step); }
        int LevelGpu(int step) { return HighFan ? 20 + (TopGpu - 20) * (step - 1) / (FanSteps - 2) : Level(step); }

        string FanText(int step)
        {
            if (step <= 0) return "Авто";
            if (step >= FanSteps) return "Макс";
            if (ecFans) return Duty(step) + " %";
            return Math.Max(LevelCpu(step), LevelGpu(step)) * 100 + " об/мин";
        }

        int pendingStep = -1;
        bool fanWorking;
        DateTime fanApplied;

        void SetFan(int step)
        {
            Cfg.Set(K("Fan"), step); Cfg.Set(K("MaxFanOn"), step >= FanSteps);
            fanDirty = true;
            userChange = true;
            WantFan(step);
        }

        // Команды BIOS медленные: пока одна выполняется, копим только последнее положение ползунка.
        void WantFan(int step)
        {
            System.Threading.Interlocked.Exchange(ref pendingStep, step);
            if (fanWorking) return;
            fanWorking = true;
            Background(() =>
            {
                int st;
                while ((st = System.Threading.Interlocked.Exchange(ref pendingStep, -1)) != -1) ApplyFan(st);
            }, () =>
            {
                fanWorking = false;
                fanApplied = DateTime.Now;
                if (fanDirty) { fanDirty = false; Cfg.Save(); }
                if (ecHot != ecHotShown)
                {
                    ecHotShown = ecHot;
                    Osd.Show(ecHot ? "Процессор перегрелся — вентиляторы на 100 %" : "Температура в норме — вернул выбранную скорость");
                }
                if (fanError != null && fanError != shownError) Osd.Show(fanError);   // без повторов каждые 10 с
                shownError = fanError;
                // Обороты меняются не сразу — обновляем показания через пару секунд
                // (только после действия пользователя: периодическое подтверждение EC не опрашивает лишний раз).
                if (userChange)
                {
                    userChange = false;
                    var t = new Timer { Interval = 2500 };
                    t.Tick += (o, e) => { t.Stop(); t.Dispose(); ReadRpm(); };
                    t.Start();
                }
                if (pendingStep != -1) WantFan(pendingStep);
            });
        }

        string fanError, shownError;
        bool fanDirty, userChange;

        // ---------------------------------------------- Pavilion 15-ec1: вентиляторы через EC
        bool ecFans;            // управляем напрямую через контроллер
        bool ecHot, ecHotShown; // перегрев: временно 100 %
        int ecDuty = -1;        // что записано в EC, %
        DateTime ecWritten;

        int Duty(int step) { return step >= FanSteps ? 100 : 20 + (step - 1) * 80 / (FanSteps - 1); }

        bool ApplyEc(int step)
        {
            if (!Running || App.Exiting) return true;
            if (step <= 0)
            {
                ecHot = false;
                if (step == appliedStep) return true;
                ecDuty = -1;
                return PavilionEc.Auto();
            }
            // Ручная скорость без контроля температуры опасна: при 90 °C ставим 100 %, ниже 80 °C — обратно.
            int t = PavilionEc.CpuTemp();
            if (t >= 90) ecHot = true;
            else if (t >= 0 && t < 80) ecHot = false;
            int d = ecHot ? 100 : Duty(step);
            if (d == ecDuty && step == appliedStep && (DateTime.Now - ecWritten).TotalSeconds < 30) return true;
            ecDuty = d; ecWritten = DateTime.Now;
            return PavilionEc.SetDuty(d);
        }

        bool? levels;           // поддерживает ли BIOS ручные обороты (null — ещё не проверили)
        bool? hpProfile;        // обычный HP: вместо режимов OMEN — тепловой профиль (0x4C)
        bool omenBios;          // есть ли у BIOS функции OMEN (режимы, максимум)
        int profileCached = -1;

        static readonly int[] ProfileIds = { 1, 0, 3, 2 };
        static readonly string[] ProfileNames = { "Сбалансированный", "Производительность", "Тихий", "Холодный" };

        string ProfileName(int v) { int i = Array.IndexOf(ProfileIds, v); return i >= 0 ? ProfileNames[i] : "не выбран"; }

        void SetProfile(int v)
        {
            profileCached = v;
            Cfg.Set(K("HpProfile"), v); Cfg.Save();
            Osd.Show("Охлаждение: " + ProfileName(v));
            bool ok = true;
            Background(() => { ok = HpWmi.SetThermalProfile(v); }, () => { if (!ok) Osd.Show("BIOS не принял профиль охлаждения"); });
        }
        int appliedStep = -1;   // что уже отправлено в BIOS (меняется только в фоновом потоке)

        void ApplyFan(int step)
        {
            if (ecFans)
            {
                bool ok = ApplyEc(step);
                appliedStep = step;
                fanError = ok ? null : (PavilionEc.Error ?? "Контроллер не принял команду вентиляторов");
                return;
            }
            int rc = 0;
            bool repeat = step == appliedStep;
            // Максимум подтверждаем тем же «вкл»: выключать его перед повтором нельзя (см. ниже).
            if (step >= FanSteps) rc = HpWmi.SetMaxFan(true);
            else if (repeat)
            {
                // Повторное подтверждение — только сам уровень. «Выключить максимум» здесь нельзя:
                // BIOS на мгновение возвращается к своей кривой, и вентиляторы останавливаются.
                if (step > 0) rc = HpWmi.SetFanLevel(LevelCpu(step), LevelGpu(step));
            }
            else
            {
                // При смене положения максимум выключаем всегда: BIOS не сообщает честно, включён ли он.
                rc = HpWmi.SetMaxFan(false);
                // «Авто»: перестаём повторять уровень — BIOS сам возвращает свою кривую через ~2 мин.
                if (step <= 0) HpWmi.SetFanMode(Code(S("Mode", "default")));
                else rc = HpWmi.SetFanLevel(LevelCpu(step), LevelGpu(step));
            }
            appliedStep = step;
            fanError = rc == 0 ? null : "BIOS не принял команду вентиляторов (код " + rc + ")";
        }

        void ReadRpm(Action done = null)
        {
            Background(() => { rpmCached = ecFans ? PavilionEc.Rpm() : HpWmi.FanRpm(); }, () =>
            {
                // В режиме «Макс» запоминаем предельные обороты — по ним размечен ползунок.
                if (!ecFans && FanStep >= FanSteps && rpmCached != null)
                {
                    int top = Math.Max(rpmCached[0], rpmCached[1]) / 100;
                    if (top >= 30 && top <= 80 && top != FanTop) { Cfg.Set(K("FanTop"), top); Cfg.Save(); }
                }
                if (done != null) done();
            });
        }

        public override void Flyout(FPage p)
        {
            if (!HpWmi.Available) return;
            if (levels == null) return;   // проверка BIOS ещё идёт (несколько мс после запуска)
            if (hpProfile == true)
            {
                // Обычный HP (Pavilion и др.): режимов OMEN и ручных оборотов нет, есть профиль охлаждения.
                // «Производительность» поднимает обороты вентиляторов и лимиты мощности.
                int pc = profileCached;
                p.Tile("\uE7AD", "Охлаждение", ProfileName(pc), pc == 0, () => SetProfile(profileCached == 0 ? 1 : 0), pg =>
                {
                    for (int i = 0; i < ProfileIds.Length; i++) { int v = ProfileIds[i]; pg.Item(ProfileNames[i], () => SetProfile(v), profileCached == v); }
                });
                return;
            }
            if (ecFans)
            {
                // Pavilion 15-ec1: скорость в процентах через EC.
                if (p.Fresh) ReadRpm();
                if (PavilionEc.Faulted)
                {
                    p.Tile("\uE7AD", "Вентиляторы", "ошибка EC", false, null, pg =>
                    {
                        pg.Info("Контроллер не ответил, управление остановлено", "\uE7BA");
                        pg.Item("Повторить", () =>
                        {
                            Background(() => PavilionEc.Reset(), () => { appliedStep = -1; ecDuty = -1; if (FanStep > 0) WantFan(FanStep); });
                        }, false, "\uE72C");
                    });
                    return;
                }
                string lb = "Вентиляторы" + (rpmCached != null ? " · сейчас " + Math.Max(rpmCached[0], rpmCached[1]) + " об/мин" : "") + (ecHot ? " · перегрев" : "");
                var es = p.Slider("\uE7AD", lb, 0, FanSteps, FanStep, SetFan);
                es.Format = FanText;
                return;
            }
            // Ни функций OMEN, ни профилей, ни карты EC: BIOS всё принимает, но ничего не делает.
            if (!omenBios) return;
            if (p.Fresh) ReadRpm();
            string cur = S("Mode", "");
            int ci = Array.IndexOf(ModeIds, cur);
            p.Tile("", "Режим OMEN", ci >= 0 ? ModeNames[ci] : "не выбран", cur == "performance", null, pg =>
            {
                string c = S("Mode", "");
                for (int i = 0; i < ModeIds.Length; i++) { string id = ModeIds[i]; pg.Item(ModeNames[i], () => SetMode(id, true), c == id); }
                var r = rpmCached;
                if (r != null) { pg.Header("Вентиляторы сейчас"); pg.Info("CPU " + r[0] + " · GPU " + r[1] + " об/мин", ""); }
            });
            if (levels == false)
            {
                // BIOS без ручных оборотов (Pavilion и др.): только переключатель максимума.
                bool mx = FanStep >= FanSteps;
                p.Tile("\uE7AD", "Макс. обороты", mx ? "Вкл" : "Выкл", mx, () => SetFan(FanStep >= FanSteps ? 0 : FanSteps));
                return;
            }
            string label = "Вентиляторы" + (rpmCached != null ? " · сейчас " + Math.Max(rpmCached[0], rpmCached[1]) + " об/мин" : "");
            var sl = p.Slider("", label, 0, FanSteps, FanStep, SetFan);
            sl.Format = FanText;
        }

        bool fanTesting;

        // Pavilion: сравнить 100 % и 150 % по оборотам и мощности, которую применил EC.
        void TryOverDuty()
        {
            if (fanTesting || !ecFans) return;
            fanTesting = true;
            Osd.Show("Проверка 150 %: вентиляторы выйдут на максимум");
            var sb = new System.Text.StringBuilder();
            Background(() =>
            {
                Func<int, bool> watch = secs =>
                {
                    for (int i = 0; i < secs; i++)
                    {
                        System.Threading.Thread.Sleep(1000);
                        if (PavilionEc.CpuTemp() >= 90) { PavilionEc.SetDuty(100); sb.AppendLine("Перегрев — поставил 100 %, проверка прервана"); return false; }
                    }
                    return true;
                };
                Action<string> read = title =>
                {
                    var r = PavilionEc.Rpm(); var a = PavilionEc.AppliedDuty();
                    sb.AppendLine(title + ": обороты " + (r == null ? "?" : "CPU " + r[0] + ", GPU " + r[1]) +
                        " · EC применил " + (a == null ? "?" : "CPU " + a[0] + " %, GPU " + a[1] + " %"));
                };
                PavilionEc.SetDuty(100);
                if (!watch(8)) return;
                read("100 %");
                PavilionEc.SetDutyRaw(150);
                if (!watch(8)) return;
                read("150 %");
            }, () =>
            {
                fanTesting = false;
                appliedStep = -1; ecDuty = -1;
                if (FanStep > 0) WantFan(FanStep); else { PavilionEc.Auto(); appliedStep = 0; }
                string report = sb.ToString();
                try { Clipboard.SetText(report); } catch { }
                MessageBox.Show(report + "\nЕсли при 150 % обороты не выше, чем при 100 %, — это предел вентиляторов.\nОтчёт скопирован в буфер обмена.", "TrayKit — проверка 150 %");
            });
        }

        // Просим у BIOS заведомо больше возможного и смотрим, сколько он реально выставил.
        void Calibrate()
        {
            if (fanTesting || !HpWmi.Available) return;
            fanTesting = true;
            Osd.Show("Определяю предел оборотов: вентиляторы ненадолго выйдут на максимум");
            int[] got = null; int rc = -1;
            Background(() =>
            {
                foreach (int ask in new[] { 80, 64 })
                {
                    rc = HpWmi.SetFanLevel(ask, ask);
                    if (rc == 0) break;
                }
                if (rc != 0) return;
                System.Threading.Thread.Sleep(8000);
                var lv = HpWmi.Get(HpWmi.CmdDefault, 0x2D);
                if (lv != null) got = new[] { (int)lv[0], (int)lv[1] };
            }, () =>
            {
                fanTesting = false;
                appliedStep = -1;
                WantFan(FanStep);   // вернуть выбранное на ползунке (для «Авто» BIOS заберёт управление сам)
                if (rc != 0 || got == null || got[0] < 30 || got[1] < 30)
                {
                    MessageBox.Show("BIOS не сообщил предел оборотов (код " + rc + "). Настройка не изменилась.", "TrayKit — охлаждение");
                    return;
                }
                Cfg.Set(K("FanTopCpu"), got[0]); Cfg.Set(K("FanTopGpu"), got[1]); Cfg.Save();
                bool higher = got[0] > 55 || got[1] > 57;
                MessageBox.Show("BIOS выставил: CPU " + got[0] * 100 + ", GPU " + got[1] * 100 + " об/мин.\n\n" +
                    (higher ? "Это выше заводского предела. Включите «Разрешить обороты выше заводского предела», чтобы ползунок доходил до этих значений."
                            : "Выше заводского предела BIOS не пускает — это и есть максимум вентиляторов. С настройкой ползунок просто дойдёт до самого предела."),
                    "TrayKit — охлаждение");
            });
        }

        // Во время теста слушайте вентиляторы: отчёт покажет, после какого шага BIOS изменил обороты.
        void RunFanTest()
        {
            if (fanTesting) return;
            fanTesting = true;
            Osd.Show("Тест вентиляторов: слушайте, когда они изменят обороты");
            string report = null;
            var ui = System.Threading.SynchronizationContext.Current;
            Background(() => report = HpWmi.FanTest(t => { if (ui != null) ui.Post(_ => Osd.Show(t), null); }), () =>
            {
                fanTesting = false;
                appliedStep = -1;   // тест менял состояние BIOS — отправить выбранное положение полностью
                if (FanStep > 0) WantFan(FanStep);   // вернуть выбранную на ползунке скорость
                try { Clipboard.SetText(report ?? ""); } catch { }
                MessageBox.Show((report ?? "") + "\nОтчёт скопирован в буфер обмена. Напишите также, на каком шаге (A, B, C, D) вентиляторы зашумели.", "TrayKit — тест вентиляторов");
            });
        }

        public override void Settings(Page p)
        {
            if (!HpWmi.Available)
            {
                p.Note("Интерфейс HP WMI не найден: модуль работает только на ноутбуках HP OMEN/Victus.");
                return;
            }
            if (ecFans)
                p.Note("Вентиляторы этого ноутбука (" + PavilionEc.Model + ", BIOS " + PavilionEc.Bios + ") управляются напрямую через контроллер EC: " +
                    "в панели — ползунок от «Авто» до «Макс» в процентах. При 90 °C на процессоре TrayKit сам ставит 100 %, при выходе из программы возвращает «Авто». " +
                    "Карта регистров проверена на BIOS F.35 (проект paveconel). Не запускайте одновременно NBFC, paveconel и другие программы управления вентиляторами.");
            else if (PavilionEc.Error != null && PavilionEc.IsSupportedModel()) p.Note(PavilionEc.Error);
            if (ecFans)
            {
                p.Header("Эксперимент: больше 100 %");
                p.Note("100 % — это полное напряжение на вентиляторе всё время, физически больше дать нельзя. " +
                    "Проверка запишет в контроллер 150 % и покажет, что он сделает: скорее всего, обрежет до 100 % " +
                    "или поймёт значение неправильно (вентиляторы замедлятся или ненадолго встанут). Вентилятор этим не повредить: " +
                    "напряжение выше обычного он не получит. Проверка идёт ~20 с, при 90 °C на процессоре сразу ставится 100 %, " +
                    "в конце возвращается выбранная на ползунке скорость.");
                p.Button("Проверить 150 % (~20 с)", () => TryOverDuty());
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
            p.Button("Тест вентиляторов (~30 с)", () => RunFanTest());
            if (levels != false && !ecFans)
            {
                p.Header("Обороты выше заводского предела");
                p.Note("Экспериментально. Без этой настройки ползунок до «Макс» доходит примерно до " + (FanTop - 2) * 100 + " об/мин. " +
                    "С ней верх ползунка — предел, который BIOS реально выставит вашим вентиляторам (у CPU и GPU он свой).\n" +
                    "Внимание: вентиляторы будут работать на пределе — сильнее шум, быстрее износ подшипников. " +
                    "Не держите их на максимуме постоянно. Физически раскрутить вентилятор выше его возможностей нельзя: " +
                    "если BIOS не пускает выше заводских оборотов, проверка это покажет и ничего не изменится.");
                p.Bool(K("HighFan"), "Разрешить обороты выше заводского предела", false,
                    "Сейчас верх ползунка: CPU " + TopCpu * 100 + ", GPU " + TopGpu * 100 + " об/мин");
                p.Button("Определить предел оборотов (~15 с)", () => Calibrate());
            }
        }
    }
}
