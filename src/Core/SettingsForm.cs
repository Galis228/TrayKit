// Окно настроек: слева список модулей, справа страница выбранного модуля.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace TrayKit
{
    // Конструктор страницы настроек. Значения записываются в Cfg только по кнопке OK.
    class Page
    {
        public readonly TableLayoutPanel T;
        readonly List<Action> commits = new List<Action>();
        public const int W = 300;

        public Page()
        {
            T = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(4) };
            T.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            T.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        }

        public void Commit() { foreach (var c in commits) c(); }
        public void OnCommit(Action a) { commits.Add(a); }

        public void Row(string label, Control c)
        {
            T.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 12, 3) });
            T.Controls.Add(c);
        }

        public void Wide(Control c)
        {
            T.Controls.Add(c);
            T.SetColumnSpan(c, 2);
        }

        public void Header(string text)
        {
            Wide(new Label { Text = text, AutoSize = true, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Margin = new Padding(3, 12, 3, 4) });
        }

        public void Note(string text)
        {
            Wide(new Label { Text = text, AutoSize = true, MaximumSize = new Size(W + 220, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 2, 3, 6) });
        }

        public CheckBox Bool(string key, string text, bool def)
        {
            var c = new CheckBox { Text = text, Checked = Cfg.GetBool(key, def), AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            Wide(c);
            commits.Add(() => Cfg.Set(key, c.Checked));
            return c;
        }

        public NumericUpDown Int(string key, string label, int min, int max, int def)
        {
            var n = new NumericUpDown { Minimum = min, Maximum = max, Value = Cfg.GetInt(key, def, min, max), Width = 120 };
            Row(label, n);
            commits.Add(() => Cfg.Set(key, (int)n.Value));
            return n;
        }

        public Button Color(string key, string label, Color def)
        {
            Color cur = Cfg.GetColor(key, def);
            var b = new Button { Width = 120, Height = 26, FlatStyle = FlatStyle.Flat, BackColor = cur };
            b.Click += (o, e) =>
            {
                using (var d = new ColorDialog { Color = b.BackColor, FullOpen = true })
                    if (d.ShowDialog(b.FindForm()) == DialogResult.OK) b.BackColor = d.Color;
            };
            Row(label, b);
            commits.Add(() => Cfg.Set(key, b.BackColor));
            return b;
        }

        public ComboBox Choice(string key, string label, string[] values, string[] texts, string def)
        {
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = W };
            foreach (var t in texts) cb.Items.Add(t);
            int i = Array.IndexOf(values, Cfg.Get(key, def));
            if (i < 0) i = Math.Max(0, Array.IndexOf(values, def));
            if (cb.Items.Count > 0) cb.SelectedIndex = i;
            Row(label, cb);
            commits.Add(() => { if (cb.SelectedIndex >= 0) Cfg.Set(key, values[cb.SelectedIndex]); });
            // Ширина выпадающего списка — по самому длинному пункту.
            cb.HandleCreated += (o, e) =>
            {
                int w = cb.Width;
                foreach (var it in cb.Items)
                    w = Math.Max(w, TextRenderer.MeasureText(it.ToString(), cb.Font).Width + SystemInformation.VerticalScrollBarWidth + 12);
                cb.DropDownWidth = w;
            };
            return cb;
        }

        public TextBox Text(string key, string label, string def)
        {
            var t = new TextBox { Text = Cfg.Get(key, def), Width = W };
            Row(label, t);
            commits.Add(() => Cfg.Set(key, t.Text.Trim()));
            return t;
        }

        public HotkeyBox Hotkey(string key, string label, string def)
        {
            var h = new HotkeyBox { Text = Cfg.Get(key, def), Width = W };
            Row(label, h);
            commits.Add(() => Cfg.Set(key, h.Text));
            return h;
        }

        public Button Button(string text, Action click)
        {
            var b = new Button { Text = text, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            b.Click += (o, e) =>
            {
                try { click(); } catch (Exception ex) { MessageBox.Show(b.FindForm(), ex.Message, "TrayKit"); }
            };
            Wide(b);
            return b;
        }
    }

    // Поле, которое запоминает нажатое сочетание клавиш. Backspace/Delete — очистить.
    class HotkeyBox : TextBox
    {
        public HotkeyBox() { ReadOnly = true; BackColor = SystemColors.Window; ShortcutsEnabled = false; }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Back || code == Keys.Delete) { Text = ""; return true; }
            if (code == Keys.Tab || code == Keys.Escape || code == Keys.Enter) return base.ProcessCmdKey(ref msg, keyData);
            string s = TrayKit.Hotkey.Format(keyData);
            if (s != "") Text = s;
            return true;
        }
    }

    class SettingsForm : Form
    {
        readonly List<Page> pages = new List<Page>();
        readonly Panel host;
        readonly ListBox list;

        public SettingsForm(IList<Module> modules, string select)
        {
            Text = "TrayKit — настройки";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            ClientSize = new Size(860, 600);
            MinimumSize = new Size(700, 400);
            Icon = SystemIcons.Application;

            list = new ListBox { Dock = DockStyle.Left, Width = 210, IntegralHeight = false, ItemHeight = 26, DrawMode = DrawMode.OwnerDrawFixed, BorderStyle = BorderStyle.None };
            host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12, 6, 6, 6) };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(6) };
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
            var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, Width = 90 };
            var apply = new Button { Text = "Применить", Width = 100 };
            buttons.Controls.Add(cancel); buttons.Controls.Add(ok); buttons.Controls.Add(apply);
            AcceptButton = ok; CancelButton = cancel;

            Controls.Add(host);
            Controls.Add(new Panel { Dock = DockStyle.Left, Width = 1, BackColor = SystemColors.ControlLight });
            Controls.Add(list);
            Controls.Add(buttons);

            // Общие настройки
            var gp = new Page();
            GeneralPage(gp);
            Add("Общие", gp, null);

            foreach (var m in modules)
            {
                var p = new Page();
                p.Header(m.Title);
                if (m.Description != "") p.Note(m.Description);
                p.Bool(m.Id + ".Enabled", "Включить модуль", m.DefaultEnabled);
                try { m.Settings(p); }
                catch (Exception ex) { p.Note("Ошибка: " + ex.Message); }
                Add(m.Title, p, m.Id);
            }

            list.DrawItem += (o, e) =>
            {
                if (e.Index < 0) return;
                e.DrawBackground();
                var it = (Entry)list.Items[e.Index];
                var r = e.Bounds; r.X += 10;
                TextRenderer.DrawText(e.Graphics, it.Title, list.Font, r, (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : list.ForeColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            list.SelectedIndexChanged += (o, e) => ShowPage();
            int sel = 0;
            for (int i = 0; i < list.Items.Count; i++) if (((Entry)list.Items[i]).Id == select) sel = i;
            list.SelectedIndex = sel;

            ok.Click += (o, e) => Commit();
            apply.Click += (o, e) => Commit();
        }

        class Entry
        {
            public string Title, Id; public Page Page;
            public override string ToString() { return Title; }
        }

        void Add(string title, Page p, string id)
        {
            pages.Add(p);
            list.Items.Add(new Entry { Title = title, Page = p, Id = id });
        }

        void ShowPage()
        {
            var e = list.SelectedItem as Entry;
            if (e == null) return;
            host.SuspendLayout();
            host.Controls.Clear();
            host.Controls.Add(e.Page.T);
            host.ResumeLayout();
            host.AutoScrollPosition = Point.Empty;
        }

        void Commit()
        {
            foreach (var p in pages)
                try { p.Commit(); } catch (Exception ex) { Log.Write("Settings", ex); }
            Cfg.Save();
            App.Reload();
        }

        void GeneralPage(Page p)
        {
            p.Header("Общие");
            p.Note("TrayKit объединяет несколько маленьких утилит в одном процессе. Каждый модуль включается отдельно; выключенный модуль ничего не опрашивает и не тратит ресурсы.");

            var fonts = new[] { "Segoe UI", "Bahnschrift", "Arial", "Consolas", "Tahoma", "Verdana", "Impact" };
            p.Choice("General.Font", "Шрифт цифр в трее", fonts, fonts, "Segoe UI");
            p.Bool("General.TransparentBack", "Прозрачный фон иконок", true);
            p.Color("General.BackColor", "Цвет фона иконок", Color.FromArgb(0x20, 0x20, 0x20));
            p.Choice("General.LeftClick", "Левый клик по иконке", new[] { "panel", "menu" }, new[] { "Графическая панель", "Обычное меню" }, "panel");
            p.Header("Иконки в трее");
            foreach (var m in App.Modules)
                foreach (var i in m.Icons)
                    p.Bool("Icon." + i.Key, i.Name + "  (" + m.Title + ")", true);
            p.Note("Иконка показывается, только если её модуль включён.");
            p.Header("Оформление");
            p.Choice("General.Theme", "Тема меню", new[] { "auto", "dark", "light" }, new[] { "Как в Windows", "Тёмная", "Светлая" }, "auto");
            p.Bool("General.Osd", "Всплывающие подсказки на экране (Caps Lock, микрофон и т.п.)", true);

            var auto = new CheckBox { Text = "Запускать вместе с Windows", Checked = Autostart.Enabled, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            p.Wide(auto);
            p.OnCommit(() =>
            {
                if (auto.Checked == Autostart.Enabled) return;
                try { Autostart.Enabled = auto.Checked; }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось настроить автозапуск: " + ex.Message, "TrayKit"); }
            });

            p.Header("Обновления");
            p.Bool("Update.Auto", "Обновляться автоматически с GitHub (проверка раз в 6 часов)", true);
            p.Text("Update.Repo", "Репозиторий", "Galis228/TrayKit");
            var tok = p.Text("Update.Token", "Токен GitHub (для приватного репозитория)", "");
            tok.UseSystemPasswordChar = true;
            p.Note("Обновление скачивает исходники, собирает их встроенным в Windows компилятором и перезапускает программу. Для приватного репозитория нужен токен: github.com → Settings → Developer settings → Fine-grained tokens, доступ только к этому репозиторию, права Contents: Read-only. Состояние: " + (Updater.Status == "" ? "ещё не проверялось" : Updater.Status));
            p.Button("Проверить обновления сейчас", () => { Commit(); Updater.Check(true); });

            p.Button("Открыть папку с настройками и журналом ошибок", () =>
            {
                System.IO.Directory.CreateDirectory(Cfg.Dir);
                Process.Start("explorer.exe", "\"" + Cfg.Dir + "\"");
            });
        }
    }
}
