using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FastASS
{
    /// <summary>Меню возле трея. Поверх окон, чтобы в него можно было перетаскивать файлы.</summary>
    sealed class MainForm : Form
    {
        readonly Node node;
        readonly TextBox text = new TextBox();
        readonly Label hint = new Label(), files = new Label(), status = new Label();
        readonly GlassButton device, send, pick, pair, gear, folder;
        readonly Panel pairGap;
        readonly GlassPanel box;
        readonly TableLayoutPanel grid;
        readonly GlassFlow lists = new GlassFlow();
        Bitmap backdrop;
        Peer current;
        readonly List<string> attached = new List<string>();
        readonly float scale;
        PairForm pairForm;
        bool busy;

        int S(int px) => (int)(px * scale);
        static string TempDir => Path.Combine(Path.GetTempPath(), "FastASS");

        public MainForm(Node node)
        {
            this.node = node;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            Text = "FastASS";
            Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            AllowDrop = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(S(384), S(590));
            Padding = new Padding(S(16), S(12), S(16), S(14));
            DoubleBuffered = true;

            grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, BackColor = Color.Transparent };
            foreach (var h in new[] { 40, 44, 104, 0, 48, 24 }) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(h)));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(grid);

            var title = new Label { Text = "FastASS", Font = new Font("Segoe UI Semibold", 13f), AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(0, S(4), 0, 0) };
            gear = Ui.Button("\uE713", plain: true); // шестерёнка из системного шрифта значков
            gear.Font = new Font("Segoe MDL2 Assets", 11f);
            gear.Dock = DockStyle.Right;
            gear.Click += (s, e) => OpenSettings();
            folder = Ui.Button("\uED25", plain: true); // папка, оттуда же
            folder.Font = gear.Font;
            folder.Dock = DockStyle.Right;
            folder.Click += (s, e) => OpenFolder();
            var close = Ui.Button("✕", plain: true);
            close.Dock = DockStyle.Right;
            close.Click += (s, e) => Hide();
            var head = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, S(6)) };
            head.Controls.Add(title);
            head.Controls.Add(folder);
            head.Controls.Add(gear);
            head.Controls.Add(close);
            grid.Controls.Add(head);

            device = Ui.Button("");
            device.AutoSize = false;
            device.Dock = DockStyle.Fill;
            device.Click += (s, e) => DeviceMenu();
            pair = Ui.Button("+");
            pair.Dock = DockStyle.Right;
            pair.Click += (s, e) => PairDevice();
            pairGap = new Panel { Dock = DockStyle.Right, Width = S(8) };
            var devRow = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, S(8)) };
            devRow.Controls.Add(device);
            devRow.Controls.Add(pairGap);
            devRow.Controls.Add(pair);
            grid.Controls.Add(devRow);

            text.Multiline = true;
            text.BorderStyle = BorderStyle.None;
            text.Dock = DockStyle.Fill;
            text.MaxLength = 0;
            hint.AutoSize = true;
            hint.Location = new Point(S(10), S(10));
            hint.Click += (s, e) => text.Focus();
            text.TextChanged += (s, e) => hint.Visible = text.TextLength == 0;
            box = new GlassPanel { Dock = DockStyle.Fill, Radius = S(16), Padding = new Padding(S(12), S(10), S(12), S(10)), Margin = Padding.Empty };
            box.Controls.Add(hint);
            box.Controls.Add(text);
            grid.Controls.Add(box);

            files.Dock = DockStyle.Fill;
            files.Margin = Padding.Empty;
            files.AutoEllipsis = true;
            files.TextAlign = ContentAlignment.MiddleLeft;
            files.Cursor = Cursors.Hand;
            files.Click += (s, e) => { if (!busy) { attached.Clear(); ShowFiles(); } };
            grid.Controls.Add(files);

            pick = Ui.Button("");
            pick.Dock = DockStyle.Left;
            pick.Click += (s, e) => Pick();
            send = Ui.Button("", true);
            send.Dock = DockStyle.Right;
            send.Click += async (s, e) => await SendAll();
            var row = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, S(8), 0, S(6)) };
            row.Controls.Add(pick);
            row.Controls.Add(send);
            grid.Controls.Add(row);

            status.Dock = DockStyle.Fill;
            status.AutoEllipsis = true;
            grid.Controls.Add(status);

            lists.FlowDirection = FlowDirection.TopDown;
            lists.WrapContents = false;
            lists.AutoScroll = true;
            lists.Margin = Padding.Empty;
            grid.Controls.Add(new GlassScroll(lists) { Dock = DockStyle.Fill, Margin = Padding.Empty });

            foreach (Control c in new Control[] { this, text })
            {
                c.AllowDrop = true;
                c.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)
                    ? DragDropEffects.Copy : DragDropEffects.None;
                c.DragDrop += (s, e) =>
                {
                    if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) Attach(paths);
                    else if (e.Data.GetData(DataFormats.UnicodeText) is string t) text.AppendText(t);
                };
            }
            Restyle();
        }

        // ---------- вид ----------

        public static string PhotoPath(Node node) => Path.Combine(node.Home, "theme.png");

        void SetTheme(string theme, int accent)
        {
            node.Config.Theme = theme;
            node.Config.Accent = accent;
            node.Config.Save();
            Ui.Use(theme, accent, PhotoPath(node));
            Restyle();
        }

        void PickPhoto()
        {
            using (var d = new OpenFileDialog { Title = L.T("Фото для фона", "Background photo"), Filter = L.T("Картинки", "Images") + "|*.jpg;*.jpeg;*.png;*.bmp;*.gif" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                using (var img = Ui.LoadPhoto(d.FileName, 1600))
                {
                    if (img == null) { MessageBox.Show(this, L.T("Не удалось открыть это фото", "Couldn't open this photo"), "FastASS"); return; }
                    img.Save(PhotoPath(node), ImageFormat.Png); // своя копия: исходное фото можно удалить
                }
            }
            SetTheme("photo", node.Config.Accent);
        }

        /// <summary>Применяет язык и тему ко всему, что уже на экране.</summary>
        void Restyle()
        {
            backdrop?.Dispose();
            backdrop = null;
            BackColor = Ui.Back;
            ForeColor = Ui.Text;
            Opacity = Ui.Opacity;
            text.BackColor = hint.BackColor = Ui.Well;
            text.ForeColor = Ui.Text;
            hint.ForeColor = Ui.Muted;
            box.Solid = Ui.Well;
            Say("");
            ApplyLanguage();
            Invalidate(true);
            Restyled?.Invoke();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (backdrop == null || backdrop.Size != ClientSize) { backdrop?.Dispose(); backdrop = Ui.Backdrop(ClientSize); }
            e.Graphics.DrawImageUnscaled(backdrop, 0, 0);
        }

        // ---------- язык ----------

        public event Action Restyled;

        void SwitchLanguage(string code)
        {
            node.Config.Lang = code;
            node.Config.Save();
            L.Use(node.Config.Lang);
            pairForm?.Close();
            Restyle();
        }

        void ApplyLanguage()
        {
            gear.AccessibleName = L.T("Настройки", "Settings");
            folder.AccessibleName = L.T("Открыть папку", "Open the folder");
            hint.Text = L.T("Напиши текст, перетащи сюда файл\nили вставь скриншот (Ctrl+V)", "Type a text, drop a file here\nor paste a screenshot (Ctrl+V)");
            pick.Text = L.T("Фото или файл…", "Photo or file…");
            send.Text = L.T("Отправить", "Send");
            ShowFiles();
            RefreshDevices();
            RefreshLists();
        }

        // ---------- настройки ----------

        Panel settings;
        GlassFlow settingsList;

        public void OpenSettings()
        {
            int scrolled = settingsList == null || settingsList.IsDisposed ? 0 : -settingsList.AutoScrollPosition.Y;
            CloseSettings();
            int w = ClientSize.Width - Padding.Horizontal - S(10);
            var list = new GlassFlow { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            settingsList = list;

            var change = Ui.Button(L.T("Изменить…", "Change…"));
            change.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = SaveFolder(), Description = L.T("Куда сохранять", "Where to save") })
                    if (d.ShowDialog(this) == DialogResult.OK) { node.Config.SaveDir = d.SelectedPath; node.Config.Save(); }
                BeginInvoke((Action)OpenSettings);
            };
            list.Controls.Add(Setting(L.T("Сохранять в: ", "Save to: ") + new DirectoryInfo(SaveFolder()).Name, w, change));

            var names = new[] { "Liquid Glass", L.T("Чёрная", "Black"), L.T("Белая", "White"), L.T("Прозрачная", "Transparent"), L.T("Своё фото…", "My photo…") };
            list.Controls.Add(Choice(L.T("Тема", "Theme"), w, names.Select((name, i) =>
            {
                var b = Ui.Button(name, Ui.Themes[i] == Ui.Theme);
                b.Click += (s, e) => BeginInvoke((Action)(() =>
                {
                    if (Ui.Themes[i] == "photo") PickPhoto(); else SetTheme(Ui.Themes[i], node.Config.Accent);
                    OpenSettings();
                }));
                return b;
            }).ToArray()));
            var colors = new[] { L.T("Фиолетовый", "Violet"), L.T("Синий", "Blue"), L.T("Зелёный", "Green"), L.T("Розовый", "Pink"), L.T("Оранжевый", "Orange") };
            list.Controls.Add(Choice(L.T("Цвет кнопок", "Button color"), w, Ui.Accents.Select((color, i) =>
            {
                var b = Ui.Button(color == Ui.Accent ? "✓" : "");
                b.Swatch = color;
                b.AccessibleName = colors[i];
                b.AutoSize = false;
                b.Size = new Size(S(34), S(34));
                b.Click += (s, e) => BeginInvoke((Action)(() => { SetTheme(Ui.Theme, i); OpenSettings(); }));
                return b;
            }).ToArray()));

            var ru = Ui.Button("Русский", !L.En);
            var en = Ui.Button("English", L.En);
            ru.Click += (s, e) => { if (L.En) BeginInvoke((Action)(() => { SwitchLanguage("ru"); OpenSettings(); })); };
            en.Click += (s, e) => { if (!L.En) BeginInvoke((Action)(() => { SwitchLanguage("en"); OpenSettings(); })); };
            list.Controls.Add(Setting(L.T("Язык", "Language"), w, ru, en));

            bool on = TrayApp.Autostart();
            var auto = Ui.Button(on ? L.T("Вкл", "On") : L.T("Выкл", "Off"), on);
            auto.AccessibleName = L.T("Запуск с Windows", "Start with Windows");
            auto.Click += (s, e) => { TrayApp.SetAutostart(!TrayApp.Autostart()); BeginInvoke((Action)OpenSettings); };
            list.Controls.Add(Setting(L.T("Запуск с Windows", "Start with Windows"), w, auto));

            var copy = Ui.Button(node.Config.AutoCopy ? L.T("Вкл", "On") : L.T("Выкл", "Off"), node.Config.AutoCopy);
            copy.AccessibleName = L.T("Копировать пришедший текст", "Copy received text");
            copy.Click += (s, e) => { node.Config.AutoCopy = !node.Config.AutoCopy; node.Config.Save(); BeginInvoke((Action)OpenSettings); };
            list.Controls.Add(Setting(L.T("Копировать пришедший текст", "Copy received text"), w, copy));

            list.Controls.Add(Header(L.T("Устройства", "Devices"), w));
            foreach (var p in node.Config.Peers)
            {
                var off = Ui.Button(L.T("Отвязать", "Unlink"));
                off.Click += (s, e) => { Unpair(p); BeginInvoke((Action)OpenSettings); };
                list.Controls.Add(Setting(p.Name, w, off));
            }
            var add = Ui.Button(L.T("Связать телефон", "Link a phone"), true);
            add.Click += (s, e) => PairDevice();
            list.Controls.Add(add);
            list.Controls.Add(new Label
            {
                Text = "FastASS " + Application.ProductVersion + (HotkeyActive ? "  ·  Ctrl+Alt+F" : ""),
                Width = w - S(3), Height = S(30), ForeColor = Ui.Muted, Margin = new Padding(S(3), S(14), 0, 0)
            });

            var back = Ui.Button("\uE72B", plain: true);
            back.AccessibleName = L.T("Назад", "Back");
            back.Font = gear.Font;
            back.Dock = DockStyle.Left;
            back.Click += (s, e) => BeginInvoke((Action)CloseSettings);
            var title = new Label
            {
                Text = L.T("Настройки", "Settings"), Font = new Font("Segoe UI Semibold", 13f), AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(S(4), S(4), 0, 0)
            };
            var head = new Panel { Dock = DockStyle.Top, Height = S(40) };
            head.Controls.Add(title);
            head.Controls.Add(back);
            settings = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            settings.Controls.Add(new GlassScroll(list) { Dock = DockStyle.Fill });
            settings.Controls.Add(head);
            grid.Hide();
            Controls.Add(settings);
            list.AutoScrollPosition = new Point(0, scrolled);
        }

        void CloseSettings()
        {
            settings?.Dispose();
            settings = null;
            grid.Show();
        }

        Control Choice(string name, int w, GlassButton[] buttons)
        {
            var flow = new FlowLayoutPanel { Location = new Point(S(10), S(32)), BackColor = Color.Transparent, Font = Font }; // шрифт нужен до измерения
            flow.Controls.AddRange(buttons);
            flow.Size = flow.GetPreferredSize(new Size(w - S(20), 0));
            var card = new GlassPanel { Width = w, Height = flow.Bottom + S(8), Radius = S(16), Margin = new Padding(0, S(4), 0, S(4)) };
            card.Controls.Add(new Label { Text = name, AutoSize = true, Location = new Point(S(12), S(9)) });
            card.Controls.Add(flow);
            return card;
        }

        Control Setting(string name, int w, params GlassButton[] buttons)
        {
            var card = new GlassPanel { Width = w, Height = S(56), Radius = S(16), Padding = new Padding(S(14), S(11), S(10), S(11)), Margin = new Padding(0, S(4), 0, S(4)) };
            card.Controls.Add(new Label { Text = name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false });
            foreach (var b in buttons)
            {
                b.Dock = DockStyle.Right;
                card.Controls.Add(new Panel { Dock = DockStyle.Right, Width = S(6) });
                card.Controls.Add(b);
            }
            return card;
        }

        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x80; p.ClassStyle |= 0x20000; return p; } // не в Alt+Tab, с тенью
        }

        // ---------- Ctrl+Alt+F из любой программы ----------

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);

        public event Action HotkeyPressed;
        /// <summary>false, если сочетание уже занято другой программой.</summary>
        public bool HotkeyActive { get; private set; }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.Soften(Handle);
            HotkeyActive = RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.F); // Ctrl + Alt, без автоповтора
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterHotKey(Handle, 1);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) HotkeyPressed?.Invoke();
            base.WndProc(ref m);
        }

        public void ShowNearTray()
        {
            var a = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(a.Right - Width - S(12), a.Bottom - Height - S(12));
            RefreshLists();
            Show();
            Activate();
            text.Focus();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape) { if (settings != null) CloseSettings(); else Hide(); return true; }
            if (settings != null) return base.ProcessCmdKey(ref msg, key);
            if (key == (Keys.Control | Keys.Enter)) { var _ = SendAll(); return true; }
            if (key == (Keys.Control | Keys.V) && PasteFiles()) return true;
            return base.ProcessCmdKey(ref msg, key);
        }

        bool PasteFiles()
        {
            try
            {
                if (Clipboard.ContainsFileDropList()) { Attach(Clipboard.GetFileDropList().Cast<string>().ToArray()); return true; }
                if (Clipboard.ContainsText() || !Clipboard.ContainsImage()) return false;
                using (var img = Clipboard.GetImage())
                {
                    if (img == null) return false;
                    Directory.CreateDirectory(TempDir);
                    var path = Path.Combine(TempDir, L.T("Скриншот ", "Screenshot ") + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff") + ".png");
                    img.Save(path, ImageFormat.Png);
                    Attach(new[] { path });
                    return true;
                }
            }
            catch (ExternalException) { Say(L.T("Буфер занят другой программой", "The clipboard is used by another app"), true); return true; }
        }

        void Pick()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Title = L.T("Что отправить?", "What to send?") })
                if (d.ShowDialog(this) == DialogResult.OK) Attach(d.FileNames);
        }

        void Attach(string[] paths)
        {
            if (busy) return;
            attached.AddRange(paths.Where(p => File.Exists(p) && !attached.Contains(p)));
            if (paths.Any(Directory.Exists)) Say(L.T("Папки не отправляются, выбери файлы", "Folders can't be sent, choose files"), true);
            ShowFiles();
        }

        void ShowFiles()
        {
            grid.RowStyles[3].Height = attached.Count == 0 ? 0 : S(26);
            files.Text = attached.Count == 0 ? "" :
                "✕  " + (attached.Count == 1 ? Path.GetFileName(attached[0]) : L.T("Файлов: ", "Files: ") + attached.Count);
        }

        void Say(string s, bool error = false)
        {
            status.ForeColor = error ? Ui.Error : Ui.Muted;
            status.Text = s;
        }

        async Task SendAll()
        {
            if (busy) return;
            var peer = current;
            if (peer == null) { PairDevice(); return; }
            var body = text.Text;
            if (body.Trim().Length == 0 && attached.Count == 0) { Say(L.T("Нечего отправлять", "Nothing to send")); return; }
            busy = true;
            send.Enabled = pick.Enabled = text.Enabled = false;
            Say(L.T("Отправляю…", "Sending…"));
            try
            {
                if (body.Trim().Length > 0)
                {
                    await Task.Run(() => node.SendText(peer, body));
                    text.Clear();
                }
                while (attached.Count > 0)
                {
                    var path = attached[0];
                    int shown = -1;
                    await Task.Run(() => node.SendFile(peer, path, p =>
                    {
                        int pct = (int)(p * 100);
                        if (pct == shown) return;
                        shown = pct;
                        BeginInvoke((Action)(() => { if (busy) Say(Path.GetFileName(path) + ": " + pct + "%"); }));
                    }));
                    attached.RemoveAt(0);
                    if (path.StartsWith(TempDir, StringComparison.OrdinalIgnoreCase)) try { File.Delete(path); } catch (IOException) { }
                }
                busy = false;
                Say(L.T("Отправлено на ", "Sent to ") + peer.Name);
            }
            catch (SendException e) { Say(e.Message, true); }
            finally
            {
                busy = false;
                send.Enabled = pick.Enabled = text.Enabled = true;
                ShowFiles();
                RefreshLists();
                text.Focus();
            }
        }

        // ---------- устройства ----------

        void RefreshDevices()
        {
            var peers = node.Config.Peers;
            current = peers.FirstOrDefault(p => p.Id == node.Config.LastPeer) ?? peers.FirstOrDefault();
            device.Text = current == null ? L.T("Связать телефон", "Link a phone") : current.Name + "  ▾";
            device.Primary = current == null;
            pair.Visible = pairGap.Visible = current != null;
            device.Invalidate();
        }

        void DeviceMenu()
        {
            if (current == null) { PairDevice(); return; }
            var menu = Ui.Menu();
            foreach (var p in node.Config.Peers)
                menu.Items.Add(new ToolStripMenuItem(p.Name.Replace("&", "&&"), null, (s, e) => { node.Config.LastPeer = p.Id; node.Config.Save(); RefreshDevices(); })
                { Checked = p == current });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L.T("Связать новое", "Link a new one"), null, (s, e) => PairDevice());
            menu.Closed += (s, e) => BeginInvoke((Action)menu.Dispose);
            menu.Show(device, 0, device.Height + S(4));
        }

        public void PairDevice()
        {
            if (pairForm != null) { pairForm.Activate(); return; }
            pairForm = new PairForm(node.BeginPairing(), scale);
            pairForm.FormClosed += (s, e) => { node.CancelPairing(); pairForm = null; };
            pairForm.Show(this);
        }

        public void OnPaired(Peer p)
        {
            pairForm?.Close();
            CloseSettings();
            RefreshDevices();
            Say(L.T("Связано: ", "Linked: ") + p.Name);
        }

        public void OnReceived(Item it)
        {
            if (node.Config.AutoCopy && it.Kind == "text") Copy(it);
            RefreshLists();
        }

        void Unpair(Peer p)
        {
            if (MessageBox.Show(this, L.T("Отвязать ", "Unlink ") + p.Name + "?", "FastASS", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            node.Config.RemovePeer(p.Id);
            RefreshDevices();
        }

        // ---------- пришло и история ----------

        public void RefreshLists()
        {
            lists.SuspendLayout();
            foreach (Control c in lists.Controls.Cast<Control>().ToArray()) c.Dispose();
            int w = ClientSize.Width - Padding.Horizontal - S(12);

            var items = node.Inbox.Newest();
            lists.Controls.Add(Header(items.Length == 0 ? L.T("Пока ничего не пришло", "Nothing received yet") : L.T("Пришло", "Received"), w));
            foreach (var it in items) lists.Controls.Add(Row(it, w));

            var history = node.History();
            if (history.Length > 0) lists.Controls.Add(Header(L.T("История", "History"), w));
            foreach (var h in history)
                lists.Controls.Add(new Label
                {
                    Text = h.Time.ToString("HH:mm") + (h.Outgoing ? "  →  " : "  ←  ") + h.Name, Width = w, Height = S(20),
                    AutoEllipsis = true, ForeColor = Ui.Muted, Margin = Padding.Empty, UseMnemonic = false
                });
            lists.ResumeLayout();
        }

        Label Header(string s, int w) => new Label
        {
            Text = s, Width = w, Height = S(24), Font = new Font("Segoe UI Semibold", 9.5f), Margin = new Padding(0, S(6), 0, S(2))
        };

        Control Row(Item it, int w)
        {
            var p = new GlassPanel { Width = w, Height = S(90), Radius = S(16), Margin = new Padding(0, 0, 0, S(8)) };
            int x = S(12);
            string title;
            try
            {
                title = it.Kind == "text" ? it.ReadText().Trim() : it.Name + "\n" + Ui.Size(it.Size);
                if (title.Length > 300) title = title.Substring(0, 300);
                if (it.Kind == "photo" && it.Size < 40 * 1024 * 1024)
                    using (var img = Image.FromFile(it.DataPath))
                    {
                        var thumb = new Bitmap(S(66), S(66));
                        using (var full = new Bitmap(thumb.Width, thumb.Height))
                        {
                            using (var g = Graphics.FromImage(full))
                            {
                                float k = Math.Max((float)full.Width / img.Width, (float)full.Height / img.Height);
                                g.DrawImage(img, (full.Width - img.Width * k) / 2, (full.Height - img.Height * k) / 2, img.Width * k, img.Height * k);
                            }
                            using (var g = Graphics.FromImage(thumb))
                            using (var brush = new TextureBrush(full))
                            using (var path = Ui.Round(new RectangleF(0, 0, thumb.Width - 1, thumb.Height - 1), S(12)))
                            {
                                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                                g.FillPath(brush, path);
                            }
                        }
                        var pic = new PictureBox { Image = thumb, Size = thumb.Size, Location = new Point(S(12), S(11)) };
                        pic.Disposed += (s, e) => thumb.Dispose();
                        p.Controls.Add(pic);
                        x = S(88);
                    }
            }
            catch (OutOfMemoryException) { title = it.Name + "\n" + Ui.Size(it.Size); } // так GDI+ сообщает о неизвестном формате (HEIC, WebP)
            catch (IOException) { title = it.Name; }

            var bin = Ui.Button("\uE74D", plain: true); // ведёрко из системного шрифта значков
            bin.AccessibleName = L.T("Удалить", "Delete");
            bin.Font = new Font("Segoe MDL2 Assets", 10f);
            bin.Dim = true;
            bin.AutoSize = false;
            bin.Size = new Size(S(30), S(30));
            bin.Location = new Point(w - S(38), S(8));
            bin.Click += (s, e) => { node.Inbox.Remove(it); Say(L.T("Удалено", "Deleted")); BeginInvoke((Action)RefreshLists); };
            p.Controls.Add(bin);
            p.Controls.Add(new Label
            {
                Text = title, Location = new Point(x, S(9)), Size = new Size(w - x - S(44), S(36)), AutoEllipsis = true, UseMnemonic = false
            });
            var bar = new FlowLayoutPanel { Location = new Point(x - S(3), S(46)), Size = new Size(w - x, S(38)), WrapContents = false };
            var save = Ui.Button(L.T("Сохранить", "Save"), true);
            save.Click += (s, e) => Save(it);
            bar.Controls.Add(save);
            if (it.Kind != "file")
            {
                var copy = Ui.Button(L.T("Копировать", "Copy"));
                copy.Click += (s, e) => Copy(it);
                bar.Controls.Add(copy);
            }
            p.Controls.Add(bar);
            return p;
        }

        void Save(Item it)
        {
            try { Say(L.T("Сохранено: ", "Saved: ") + node.Inbox.Save(it, SaveFolder())); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Say(L.T("Не удалось сохранить: ", "Couldn't save: ") + e.Message, true); }
            BeginInvoke((Action)RefreshLists); // не удалять кнопку внутри её же обработчика
        }

        void OpenFolder()
        {
            try
            {
                var dir = SaveFolder();
                Directory.CreateDirectory(dir);
                // со слешем на конце, иначе Windows может запустить соседний файл FastASS.exe
                using (Process.Start(new ProcessStartInfo(dir.TrimEnd('\\') + "\\") { UseShellExecute = true })) { }
                Hide(); // окно поверх всех и закрыло бы папку
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is Win32Exception)
            {
                Say(L.T("Не удалось открыть папку: ", "Couldn't open the folder: ") + e.Message, true);
            }
        }

        void Copy(Item it)
        {
            try
            {
                if (it.Kind == "text")
                {
                    var t = it.ReadText();
                    if (t.Length > 0) Clipboard.SetText(t);
                }
                else
                    using (var img = Image.FromFile(it.DataPath)) Clipboard.SetImage(img);
                Say(L.T("Скопировано", "Copied"));
            }
            catch (OutOfMemoryException) { Say(L.T("Этот формат можно только сохранить", "This format can only be saved"), true); }
            catch (Exception e) when (e is ExternalException || e is IOException) { Say(L.T("Не удалось скопировать", "Couldn't copy"), true); }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        string SaveFolder()
        {
            if (!string.IsNullOrEmpty(node.Config.SaveDir)) return node.Config.SaveDir;
            var custom = Environment.GetEnvironmentVariable("FASTASS_SAVE");
            if (!string.IsNullOrEmpty(custom)) return custom;
            string downloads = null;
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0)
                downloads = Marshal.PtrToStringUni(p);
            Marshal.FreeCoTaskMem(p);
            return Path.Combine(downloads ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), "FastASS");
        }
    }
}
