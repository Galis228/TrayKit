// История буфера обмена (только текст, только в памяти).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TrayKit
{
    class ClipModule : Module
    {
        public override string Id { get { return "Clip"; } }
        public override string Title { get { return "История буфера обмена"; } }
        public override string Description { get { return "Последние скопированные тексты в меню. Хранятся только в памяти и пропадают при выходе. Пароли из менеджеров паролей не сохраняются."; } }
        public override bool DefaultEnabled { get { return false; } }

        [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        const int WM_CLIPBOARDUPDATE = 0x031D;

        readonly List<string> history = new List<string>();
        string ignore;

        protected override void Start()
        {
            AddClipboardFormatListener(App.Msg.Handle);
            App.Msg.Message += OnMsg;
        }

        protected override void Stop()
        {
            RemoveClipboardFormatListener(App.Msg.Handle);
            App.Msg.Message -= OnMsg;
            history.Clear();
        }

        protected override void Restart() { }   // история не должна пропадать при сохранении настроек

        void OnMsg(ref Message m)
        {
            if (m.Msg != WM_CLIPBOARDUPDATE) return;
            try
            {
                var data = Clipboard.GetDataObject();
                if (data == null || !data.GetDataPresent(DataFormats.UnicodeText)) return;
                // Менеджеры паролей помечают такие данные специальными форматами.
                if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return;
                if (data.GetDataPresent("CanIncludeInClipboardHistory"))
                {
                    var ms = data.GetData("CanIncludeInClipboardHistory") as System.IO.MemoryStream;
                    if (ms != null && ms.Length >= 4 && BitConverter.ToInt32(ms.ToArray(), 0) == 0) return;
                }
                string t = data.GetData(DataFormats.UnicodeText) as string;
                if (string.IsNullOrWhiteSpace(t) || t == ignore) return;
                if (t.Length > 20000) t = t.Substring(0, 20000);
                history.Remove(t);
                history.Insert(0, t);
                int max = I("Max", 20, 5, 100);
                if (history.Count > max) history.RemoveRange(max, history.Count - max);
            }
            catch { }   // буфер может быть занят другим приложением
        }

        public override void Menu(ToolStripItemCollection items)
        {
            var m = Ui.Sub("Буфер обмена");
            if (history.Count == 0) m.DropDownItems.Add(Ui.Info("Пока пусто"));
            foreach (var h in history)
            {
                string text = h;
                string title = h.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
                if (title.Length > 60) title = title.Substring(0, 60) + "…";
                var it = Ui.Item(title.Replace("&", "&&"), () => { ignore = text; Clipboard.SetText(text); Osd.Show("Скопировано"); });
                m.DropDownItems.Add(it);
            }
            if (history.Count > 0)
            {
                m.DropDownItems.Add(new ToolStripSeparator());
                m.DropDownItems.Add(Ui.Item("Очистить историю", () => history.Clear()));
            }
            items.Add(m);
        }

        public override void Flyout(FPage p)
        {
            p.Tile("\uE8C8", "Буфер обмена", history.Count == 0 ? "пусто" : history.Count + " зап.", false, null, pg =>
            {
                if (history.Count == 0) pg.Info("Пока пусто");
                foreach (var h in history)
                {
                    string text = h;
                    string title = h.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
                    if (title.Length > 48) title = title.Substring(0, 48) + "…";
                    pg.Item(title, () => { ignore = text; Clipboard.SetText(text); Osd.Show("Скопировано"); }).CloseAfter = true;
                }
                if (history.Count > 0) pg.Item("Очистить историю", () => history.Clear(), false, "\uE74D");
            });
        }

        public override void Settings(Page p)
        {
            p.Int(K("Max"), "Сколько записей хранить", 5, 100, 20);
            p.Note("В Windows есть встроенный журнал буфера (Win+V). Этот модуль — облегчённая альтернатива прямо в меню трея.");
        }
    }
}
