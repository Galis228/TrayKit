// Мелочи: таймер и помодоро, блокировка клавиатуры для чистки, быстрые ссылки.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrayKit
{
    class ToolsModule : Module
    {
        public override string Id { get { return "Tools"; } }
        public override string Title { get { return "Таймер и мелочи"; } }
        public override string Description { get { return "Таймер и помодоро с обратным отсчётом на иконке, блокировка клавиатуры для чистки, быстрый доступ к настройкам тачпада."; } }

        readonly TrayIcon icon;
        DateTime? end;
        string label = "";
        bool pomodoro, isBreak;
        int pomoCount;

        public ToolsModule() { icon = NewIcon("Таймер"); }

        protected override void Stop() { end = null; }

        void StartTimer(int minutes, string name)
        {
            end = DateTime.Now.AddMinutes(minutes);
            label = name;
            Tick(0);
        }

        void StopTimer() { end = null; pomodoro = false; icon.Visible = false; }

        public override void Tick(int sec)
        {
            if (!end.HasValue) { icon.Visible = false; return; }
            TimeSpan left = end.Value - DateTime.Now;
            if (left <= TimeSpan.Zero)
            {
                end = null;
                SystemSounds.Asterisk.Play();
                if (pomodoro)
                {
                    if (!isBreak)
                    {
                        pomoCount++;
                        bool longBreak = pomoCount % 4 == 0;
                        isBreak = true;
                        StartTimer(longBreak ? I("PomoLong", 15, 1, 60) : I("PomoShort", 5, 1, 30), longBreak ? "Длинный перерыв" : "Перерыв");
                        icon.Balloon("Помодоро", "Время отдохнуть: " + label.ToLowerInvariant());
                    }
                    else
                    {
                        isBreak = false;
                        StartTimer(I("PomoWork", 25, 1, 120), "Работа");
                        icon.Balloon("Помодоро", "Перерыв окончен — за работу");
                    }
                }
                else
                {
                    icon.Balloon("Таймер", label + ": время вышло");
                    Osd.Show(label + ": время вышло");
                    icon.Visible = false;
                }
                return;
            }
            string text = left.TotalMinutes >= 1 ? Math.Ceiling(left.TotalMinutes).ToString("0") : Math.Ceiling(left.TotalSeconds).ToString("0");
            Color c = pomodoro && isBreak ? C("BreakColor", Color.FromArgb(0x81, 0xC7, 0x84)) : left.TotalMinutes >= 1 ? C("Color", Color.FromArgb(0xFF, 0x8A, 0x65)) : C("LastColor", Color.FromArgb(0xFF, 0x52, 0x52));
            icon.Set(text, c, label + ": осталось " + (int)left.TotalMinutes + ":" + left.Seconds.ToString("00") + (left.TotalMinutes >= 1 ? " (в иконке — минуты)" : ""));
        }

        public override void Menu(ToolStripItemCollection items)
        {
            var t = Ui.Sub(end.HasValue ? "Таймер: " + label + " до " + end.Value.ToString("HH:mm") : "Таймер");
            if (end.HasValue) t.DropDownItems.Add(Ui.Item("Остановить", StopTimer));
            foreach (int m in new[] { 5, 10, 15, 25, 45, 60 })
            {
                int mm = m;
                t.DropDownItems.Add(Ui.Item(m + " мин", () => { pomodoro = false; StartTimer(mm, "Таймер " + mm + " мин"); }));
            }
            t.DropDownItems.Add(new ToolStripSeparator());
            t.DropDownItems.Add(Ui.Item("Помодоро (" + I("PomoWork", 25, 1, 120) + "/" + I("PomoShort", 5, 1, 30) + ")", () =>
            {
                pomodoro = true; isBreak = false; pomoCount = 0;
                StartTimer(I("PomoWork", 25, 1, 120), "Работа");
            }, pomodoro));
            items.Add(t);

            var x = Ui.Sub("Инструменты");
            x.DropDownItems.Add(Ui.Item("Заблокировать клавиатуру для чистки (" + I("LockSec", 30, 5, 300) + " с)", () => new KeyboardLock(I("LockSec", 30, 5, 300)).Show()));
            x.DropDownItems.Add(Ui.Item("Настройки тачпада", () => Process.Start("ms-settings:devices-touchpad")));
            x.DropDownItems.Add(Ui.Item("Ночной свет Windows", () => Process.Start("ms-settings:nightlight")));
            x.DropDownItems.Add(Ui.Item("Электропитание", () => Process.Start("ms-settings:powersleep")));
            items.Add(x);
        }

        public override void Flyout(FPage p)
        {
            string sub = "Выкл";
            if (end.HasValue)
            {
                var left = end.Value - DateTime.Now;
                sub = (pomodoro ? label + " · " : "") + (int)Math.Max(0, left.TotalMinutes) + ":" + Math.Max(0, left.Seconds).ToString("00");
            }
            p.Tile("\uE916", "Таймер", sub, end.HasValue, end.HasValue ? (Action)StopTimer : null, pg =>
            {
                if (end.HasValue) pg.Item("Остановить", () => StopTimer(), false, "\uE71A");
                foreach (int m in new[] { 5, 10, 15, 25, 45, 60 }) { int mm = m; pg.Item(m + " мин", () => { pomodoro = false; StartTimer(mm, "Таймер " + mm + " мин"); }, false, "\uE916").CloseAfter = true; }
                pg.Header("Помодоро");
                pg.Item("Работа " + I("PomoWork", 25, 1, 120) + " / перерыв " + I("PomoShort", 5, 1, 30) + " мин", () =>
                {
                    pomodoro = true; isBreak = false; pomoCount = 0;
                    StartTimer(I("PomoWork", 25, 1, 120), "Работа");
                }, pomodoro).CloseAfter = true;
            });
            var t = p.Tile("\uE72E", "Чистка", "клавиатура " + I("LockSec", 30, 5, 300) + " с", false, () => new KeyboardLock(I("LockSec", 30, 5, 300)).Show());
            t.CloseAfter = true;
        }

        public override void Settings(Page p)
        {
            p.Header("Таймер");
            p.Color(K("Color"), "Цвет таймера", Color.FromArgb(0xFF, 0x8A, 0x65));
            p.Color(K("LastColor"), "Цвет последней минуты", Color.FromArgb(0xFF, 0x52, 0x52));
            p.Color(K("BreakColor"), "Цвет перерыва", Color.FromArgb(0x81, 0xC7, 0x84));
            p.Int(K("PomoWork"), "Помодоро: работа, мин", 1, 120, 25);
            p.Int(K("PomoShort"), "Помодоро: перерыв, мин", 1, 30, 5);
            p.Int(K("PomoLong"), "Помодоро: длинный перерыв (каждый 4-й), мин", 1, 60, 15);
            p.Header("Блокировка клавиатуры");
            p.Int(K("LockSec"), "Длительность, сек", 5, 300, 30);
            p.Note("Клавиатура не реагирует, пока на экране отсчёт; мышь работает — можно разблокировать раньше кнопкой. Ctrl+Alt+Del Windows не даёт перехватить.");
            p.Header("Тачпад");
            p.Note("Отключение тачпада при подключённой мыши уже встроено в Windows: «Настройки тачпада» → снимите «Не отключать сенсорную панель при подключении мыши». Ссылка есть в меню «Инструменты».");
        }
    }

    // Полупрозрачное окно с отсчётом; пока оно открыто, все нажатия клавиш глотаются.
    class KeyboardLock : Form
    {
        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr hMod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);

        readonly HookProc proc;   // держим ссылку, чтобы делегат не собрал GC
        IntPtr hook;
        int left;
        readonly Timer t = new Timer { Interval = 1000 };
        readonly Label lbl;

        public KeyboardLock(int seconds)
        {
            left = seconds;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            Opacity = 0.8;
            lbl = new Label { Dock = DockStyle.Fill, ForeColor = Color.White, Font = new Font("Segoe UI", 28f), TextAlign = ContentAlignment.MiddleCenter };
            var btn = new Button { Text = "Разблокировать", AutoSize = true, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 12f), Anchor = AnchorStyles.None };
            btn.Click += (o, e) => Close();
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 120, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            bottom.Controls.Add(btn);
            bottom.Padding = new Padding(0, 20, 0, 0);
            Controls.Add(lbl);
            Controls.Add(bottom);
            UpdateText();

            proc = (code, w, l) => code >= 0 ? (IntPtr)1 : CallNextHookEx(hook, code, w, l);
            Shown += (o, e) =>
            {
                btn.Margin = new Padding((bottom.Width - btn.Width) / 2, 0, 0, 0);
                hook = SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, proc, GetModuleHandle(null), 0);
                t.Start();
            };
            t.Tick += (o, e) => { if (--left <= 0) Close(); else UpdateText(); };
            FormClosed += (o, e) =>
            {
                t.Dispose();
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
                Osd.Show("Клавиатура разблокирована");
            };
        }

        void UpdateText() { lbl.Text = "Клавиатура заблокирована — можно протирать\n" + left; }
    }
}
