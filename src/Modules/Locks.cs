// Индикатор Caps Lock / Num Lock: иконка в трее и подсказка на экране при переключении.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace TrayKit
{
    class LocksModule : Module
    {
        public override string Id { get { return "Locks"; } }
        public override string Title { get { return "Caps Lock / Num Lock"; } }
        public override string Description { get { return "Показывает состояние Caps Lock и Num Lock: иконкой в трее и подсказкой на экране при нажатии."; } }

        readonly TrayIcon capsIcon, numIcon;
        readonly Timer poll = new Timer { Interval = 200 };
        bool caps, num, first;

        public LocksModule()
        {
            capsIcon = NewIcon("Caps Lock"); numIcon = NewIcon("Num Lock");
            poll.Tick += (o, e) => Check();
            capsIcon.Click = () => Toggle(Keys.CapsLock);
            numIcon.Click = () => Toggle(Keys.NumLock);
        }

        protected override void Start() { first = true; Check(); poll.Start(); }
        protected override void Stop() { poll.Stop(); }

        void Check()
        {
            bool c = Control.IsKeyLocked(Keys.CapsLock), n = Control.IsKeyLocked(Keys.NumLock);
            if (!first && B("Osd", true))
            {
                if (c != caps) Osd.Show("Caps Lock " + (c ? "ВКЛ" : "выкл"));
                if (n != num && B("NumOsd", true)) Osd.Show("Num Lock " + (n ? "ВКЛ" : "выкл"));
            }
            bool changed = first || c != caps || n != num;
            caps = c; num = n; first = false;
            if (!changed) return;
            Show(capsIcon, S("CapsIcon", "on"), c, "A", "Caps Lock");
            Show(numIcon, S("NumIcon", "never"), n, "1", "Num Lock");
        }

        void Show(TrayIcon icon, string mode, bool on, string glyph, string name)
        {
            if (mode == "never" || mode == "on" && !on) { icon.Visible = false; return; }
            icon.Set(glyph, on ? C("OnColor", Color.FromArgb(0xFF, 0xD5, 0x4F)) : C("OffColor", Color.FromArgb(0x75, 0x75, 0x75)), name + (on ? " включён" : " выключен"));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        static void Toggle(Keys k)
        {
            keybd_event((byte)k, 0x45, 1, UIntPtr.Zero);
            keybd_event((byte)k, 0x45, 3, UIntPtr.Zero);
        }

        public override void Settings(Page p)
        {
            var modes = new[] { "on", "always", "never" };
            var names = new[] { "Только когда включён", "Всегда", "Не показывать" };
            p.Choice(K("CapsIcon"), "Иконка Caps Lock", modes, names, "on");
            p.Choice(K("NumIcon"), "Иконка Num Lock", modes, names, "never");
            p.Color(K("OnColor"), "Цвет: включён", Color.FromArgb(0xFF, 0xD5, 0x4F));
            p.Color(K("OffColor"), "Цвет: выключен", Color.FromArgb(0x75, 0x75, 0x75));
            p.Bool(K("Osd"), "Подсказка на экране при нажатии Caps Lock", true);
            p.Bool(K("NumOsd"), "…и Num Lock", true);
        }
    }
}
