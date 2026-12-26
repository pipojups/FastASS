using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FastASS
{
    static class Ui
    {
        public static readonly Color Back = Color.FromArgb(28, 28, 32), Panel = Color.FromArgb(42, 42, 48),
            Text = Color.FromArgb(240, 240, 243), Muted = Color.FromArgb(160, 160, 170), Accent = Color.FromArgb(91, 91, 235);

        public static Button Button(string text, bool primary = false)
        {
            var b = new Button
            {
                Text = text, FlatStyle = FlatStyle.Flat, ForeColor = Text, BackColor = primary ? Accent : Panel,
                Cursor = Cursors.Hand, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        public static string Size(long n) =>
            n < 1024 ? n + " Б" : n < 1024 * 1024 ? (n / 1024.0).ToString("0") + " КБ" :
            n < 1024L * 1024 * 1024 ? (n / 1048576.0).ToString("0.0") + " МБ" : (n / 1073741824.0).ToString("0.0") + " ГБ";
    }

    /// <summary>Меню возле трея. Поверх окон, чтобы в него можно было перетаскивать файлы.</summary>
    sealed class MainForm : Form
    {
        readonly Node node;
        readonly TextBox text = new TextBox();
        readonly Label hint = new Label(), files = new Label(), status = new Label();
        readonly ComboBox device = new ComboBox();
        readonly Button send, pick, pair, unpair;
        readonly FlowLayoutPanel lists = new FlowLayoutPanel();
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
            BackColor = Ui.Back;
            ForeColor = Ui.Text;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            AllowDrop = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(S(380), S(560));
            Padding = new Padding(S(14));

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7 };
            foreach (var h in new[] { 34, 34, 100, 24, 42, 24 }) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, S(h)));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(grid);

            var title = new Label { Text = "FastASS", Font = new Font("Segoe UI Semibold", 13f), AutoSize = true, Dock = DockStyle.Left };
            var close = Ui.Button("✕");
            close.BackColor = Ui.Back;
            close.Dock = DockStyle.Right;
            close.Click += (s, e) => Hide();
            var head = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            head.Controls.Add(title);
            head.Controls.Add(close);
            grid.Controls.Add(head);

            device.DropDownStyle = ComboBoxStyle.DropDownList;
            device.FlatStyle = FlatStyle.Flat;
            device.BackColor = Ui.Panel;
            device.ForeColor = Ui.Text;
            device.Dock = DockStyle.Fill;
            unpair = Ui.Button("Отвязать");
            unpair.Dock = DockStyle.Right;
            unpair.Click += (s, e) => Unpair();
            pair = Ui.Button("+");
            pair.Dock = DockStyle.Right;
            pair.Click += (s, e) => PairDevice();
            var devRow = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, S(4)) };
            devRow.Controls.Add(device);
            devRow.Controls.Add(unpair);
            devRow.Controls.Add(pair);
            grid.Controls.Add(devRow);

            text.Multiline = true;
            text.BorderStyle = BorderStyle.None;
            text.BackColor = Ui.Panel;
            text.ForeColor = Ui.Text;
            text.Dock = DockStyle.Fill;
            text.MaxLength = 0;
            hint.Text = "Напиши текст, перетащи сюда файл\nили вставь скриншот (Ctrl+V)";
            hint.ForeColor = Ui.Muted;
            hint.BackColor = Ui.Panel;
            hint.AutoSize = true;
            hint.Location = new Point(S(8), S(8));
            hint.Click += (s, e) => text.Focus();
            text.TextChanged += (s, e) => hint.Visible = text.TextLength == 0;
            var box = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Panel, Padding = new Padding(S(8)), Margin = Padding.Empty };
            box.Controls.Add(hint);
            box.Controls.Add(text);
            grid.Controls.Add(box);

            files.Dock = DockStyle.Fill;
            files.AutoEllipsis = true;
            files.TextAlign = ContentAlignment.MiddleLeft;
            files.Cursor = Cursors.Hand;
            files.Click += (s, e) => { if (!busy) { attached.Clear(); ShowFiles(); } };
            grid.Controls.Add(files);

            pick = Ui.Button("Фото или файл…");
            pick.Dock = DockStyle.Left;
            pick.Click += (s, e) => Pick();
            send = Ui.Button("Отправить", true);
            send.Dock = DockStyle.Right;
            send.Click += async (s, e) => await SendAll();
            var row = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, S(2), 0, S(4)) };
            row.Controls.Add(pick);
            row.Controls.Add(send);
            grid.Controls.Add(row);

            status.Dock = DockStyle.Fill;
            status.AutoEllipsis = true;
            status.ForeColor = Ui.Muted;
            grid.Controls.Add(status);

            lists.Dock = DockStyle.Fill;
            lists.FlowDirection = FlowDirection.TopDown;
            lists.WrapContents = false;
            lists.AutoScroll = true;
            lists.Margin = Padding.Empty;
            lists.HandleCreated += (s, e) => SetWindowTheme(lists.Handle, "DarkMode_Explorer", null); // тёмная прокрутка
            grid.Controls.Add(lists);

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
            RefreshDevices();
            RefreshLists();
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
            if (key == Keys.Escape) { Hide(); return true; }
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
                    var path = Path.Combine(TempDir, "Скриншот " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff") + ".png");
                    img.Save(path, ImageFormat.Png);
                    Attach(new[] { path });
                    return true;
                }
            }
            catch (ExternalException) { Say("Буфер занят другой программой", true); return true; }
        }

        void Pick()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Title = "Что отправить?" })
                if (d.ShowDialog(this) == DialogResult.OK) Attach(d.FileNames);
        }

        void Attach(string[] paths)
        {
            if (busy) return;
            attached.AddRange(paths.Where(p => File.Exists(p) && !attached.Contains(p)));
            if (paths.Any(Directory.Exists)) Say("Папки не отправляются, выбери файлы", true);
            ShowFiles();
        }

        void ShowFiles() => files.Text = attached.Count == 0 ? "" :
            "✕  " + (attached.Count == 1 ? Path.GetFileName(attached[0]) : "Файлов: " + attached.Count);

        void Say(string s, bool error = false)
        {
            status.ForeColor = error ? Color.FromArgb(255, 130, 120) : Ui.Muted;
            status.Text = s;
        }

        async Task SendAll()
        {
            if (busy) return;
            if (!(device.SelectedItem is Peer peer)) { PairDevice(); return; }
            var body = text.Text;
            if (body.Trim().Length == 0 && attached.Count == 0) { Say("Нечего отправлять"); return; }
            busy = true;
            send.Enabled = pick.Enabled = text.Enabled = false;
            Say("Отправляю…");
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
                Say("Отправлено на " + peer.Name);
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
            device.Items.Clear();
            device.Items.AddRange(node.Config.Peers);
            bool any = device.Items.Count > 0;
            device.Visible = unpair.Visible = any;
            pair.Text = any ? "+" : "Связать телефон";
            pair.Dock = any ? DockStyle.Right : DockStyle.Fill;
            pair.BackColor = any ? Ui.Panel : Ui.Accent;
            if (device.Items.Count > 0)
                device.SelectedIndex = Math.Max(0, Array.FindIndex(node.Config.Peers, p => p.Id == node.Config.LastPeer));
            else Say("");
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
            RefreshDevices();
            Say("Связано: " + p.Name);
        }

        void Unpair()
        {
            if (!(device.SelectedItem is Peer p)) return;
            if (MessageBox.Show(this, "Отвязать " + p.Name + "?", "FastASS", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            node.Config.RemovePeer(p.Id);
            RefreshDevices();
        }

        // ---------- пришло и история ----------

        public void RefreshLists()
        {
            lists.SuspendLayout();
            foreach (Control c in lists.Controls.Cast<Control>().ToArray()) c.Dispose();
            int w = ClientSize.Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - S(4);

            var items = node.Inbox.Newest();
            lists.Controls.Add(Header(items.Length == 0 ? "Пока ничего не пришло" : "Пришло", w));
            foreach (var it in items) lists.Controls.Add(Row(it, w));

            var history = node.History();
            if (history.Length > 0) lists.Controls.Add(Header("История", w));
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
            var p = new Panel { Width = w, Height = S(76), BackColor = Ui.Panel, Margin = new Padding(0, 0, 0, S(6)) };
            int x = S(8);
            string title;
            try
            {
                title = it.Kind == "text" ? it.ReadText().Trim() : it.Name + "\n" + Ui.Size(it.Size);
                if (title.Length > 300) title = title.Substring(0, 300);
                if (it.Kind == "photo" && it.Size < 40 * 1024 * 1024)
                    using (var img = Image.FromFile(it.DataPath))
                    {
                        var thumb = new Bitmap(S(60), S(60));
                        using (var g = Graphics.FromImage(thumb))
                        {
                            float k = Math.Max((float)thumb.Width / img.Width, (float)thumb.Height / img.Height);
                            g.DrawImage(img, (thumb.Width - img.Width * k) / 2, (thumb.Height - img.Height * k) / 2, img.Width * k, img.Height * k);
                        }
                        var pic = new PictureBox { Image = thumb, Size = thumb.Size, Location = new Point(S(8), S(8)) };
                        pic.Disposed += (s, e) => thumb.Dispose();
                        p.Controls.Add(pic);
                        x = S(76);
                    }
            }
            catch (OutOfMemoryException) { title = it.Name + "\n" + Ui.Size(it.Size); } // так GDI+ сообщает о неизвестном формате (HEIC, WebP)
            catch (IOException) { title = it.Name; }

            var bin = Ui.Button("\uE74D"); // ведёрко из системного шрифта значков
            bin.AccessibleName = "Удалить";
            bin.Font = new Font("Segoe MDL2 Assets", 10f);
            bin.ForeColor = Ui.Muted;
            bin.AutoSize = false;
            bin.Size = new Size(S(30), S(30));
            bin.Location = new Point(w - S(34), S(4));
            bin.Click += (s, e) => { node.Inbox.Remove(it); Say("Удалено"); BeginInvoke((Action)RefreshLists); };
            p.Controls.Add(bin);
            p.Controls.Add(new Label
            {
                Text = title, Location = new Point(x, S(6)), Size = new Size(w - x - S(40), S(36)), AutoEllipsis = true, UseMnemonic = false
            });
            var bar = new FlowLayoutPanel { Location = new Point(x - S(3), S(42)), Size = new Size(w - x, S(34)), WrapContents = false };
            var save = Ui.Button("Сохранить");
            save.BackColor = Ui.Accent;
            save.Click += (s, e) => Save(it);
            bar.Controls.Add(save);
            if (it.Kind != "file")
            {
                var copy = Ui.Button("Копировать");
                copy.BackColor = Ui.Back;
                copy.Click += (s, e) => Copy(it);
                bar.Controls.Add(copy);
            }
            p.Controls.Add(bar);
            return p;
        }

        void Save(Item it)
        {
            try { Say("Сохранено: " + node.Inbox.Save(it, SaveFolder())); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Say("Не удалось сохранить: " + e.Message, true); }
            BeginInvoke((Action)RefreshLists); // не удалять кнопку внутри её же обработчика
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
                Say("Скопировано");
            }
            catch (OutOfMemoryException) { Say("Этот формат можно только сохранить", true); }
            catch (Exception e) when (e is ExternalException || e is IOException) { Say("Не удалось скопировать", true); }
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr h, string app, string ids);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        static string SaveFolder()
        {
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
