using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FastASS
{
    /// <summary>Значок в скрытых значках. Без окон и звуков: о новом говорит только точка на значке.</summary>
    sealed class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly Node node;
        readonly NotifyIcon tray;
        readonly MainForm form;
        readonly Icon normal = Draw(false), unread = Draw(true);
        readonly RegisteredWaitHandle wait;
        readonly System.Windows.Forms.Timer netTimer = new System.Windows.Forms.Timer { Interval = 3000 };

        public TrayApp(Node node, EventWaitHandle show, bool open)
        {
            this.node = node;
            form = new MainForm(node);
            var _ = form.Handle; // нужен для BeginInvoke до первого показа

            var menu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem("Открыть", null, (s, e) => ShowForm());
            if (form.HotkeyActive) openItem.ShortcutKeyDisplayString = "Ctrl+Alt+F";
            menu.Items.Add(openItem);
            form.HotkeyPressed += Toggle;
            menu.Items.Add("Связать телефон", null, (s, e) => { ShowForm(); form.PairDevice(); });
            var auto = new ToolStripMenuItem("Запускать вместе с Windows");
            auto.Click += (s, e) => SetAutostart(!Autostart());
            menu.Items.Add(auto);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Выход", null, (s, e) => ExitThread());
            menu.Opening += (s, e) => auto.Checked = Autostart();

            tray = new NotifyIcon { Icon = normal, Text = "FastASS", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Toggle(); };

            node.Received += item => form.BeginInvoke((Action)(() =>
            {
                form.RefreshLists();
                if (!form.Visible) { tray.Icon = unread; tray.Text = "FastASS: есть новое"; }
            }));
            node.Paired += p => form.BeginInvoke((Action)(() => form.OnPaired(p)));
            wait = ThreadPool.RegisterWaitForSingleObject(show, (s, t) => form.BeginInvoke((Action)ShowForm), null, -1, false);

            netTimer.Tick += (s, e) => { netTimer.Stop(); Task.Run(() => node.Announce()); };
            NetworkChange.NetworkAddressChanged += OnNetwork;
            netTimer.Start();
            if (open) ShowForm();
        }

        void OnNetwork(object s, EventArgs e)
        {
            if (form.IsHandleCreated) form.BeginInvoke((Action)(() => { netTimer.Stop(); netTimer.Start(); }));
        }

        void Toggle()
        {
            if (form.Visible) form.Hide(); else ShowForm();
        }

        void ShowForm()
        {
            tray.Icon = normal;
            tray.Text = "FastASS";
            form.ShowNearTray();
        }

        static bool Autostart()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("FastASS") != null;
        }

        static void SetAutostart(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (on) k.SetValue("FastASS", "\"" + Application.ExecutablePath + "\" --tray");
                else k.DeleteValue("FastASS", false);
        }

        protected override void ExitThreadCore()
        {
            NetworkChange.NetworkAddressChanged -= OnNetwork;
            wait.Unregister(null);
            tray.Visible = false;
            tray.Dispose();
            base.ExitThreadCore();
        }

        static Icon Draw(bool dot)
        {
            using (var b = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(b))
                using (var bg = new SolidBrush(Ui.Accent))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.FillEllipse(bg, 1, 1, 30, 30);
                    g.FillPolygon(Brushes.White, new[] { new Point(18, 5), new Point(9, 18), new Point(15, 18), new Point(13, 27), new Point(23, 13), new Point(17, 13) });
                    if (dot) { g.FillEllipse(Brushes.White, 19, 19, 13, 13); g.FillEllipse(Brushes.OrangeRed, 21, 21, 9, 9); }
                }
                return Icon.FromHandle(b.GetHicon()); // два значка на всё время работы
            }
        }
    }
}
