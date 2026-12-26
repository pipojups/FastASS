using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace FastASS
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                if (new AssemblyName(e.Name).Name != "QRCoder") return null;
                using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("QRCoder.dll"))
                using (var ms = new MemoryStream())
                {
                    r.CopyTo(ms);
                    return Assembly.Load(ms.ToArray());
                }
            };

            // FASTASS_HOME: отдельная папка данных для проверки
            var home = Environment.GetEnvironmentVariable("FASTASS_HOME");
            var suffix = string.IsNullOrEmpty(home) ? "" : "-" + Math.Abs(home.GetHashCode());
            if (string.IsNullOrEmpty(home))
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastASS");

            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\FastASS-show" + suffix, out var first))
            {
                if (!first) { show.Set(); return; } // уже запущен: просто открыть меню
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Run(home, show, Array.IndexOf(args, "--tray") < 0);
            }
        }

        // Отдельный метод, чтобы QRCoder не загружался раньше AssemblyResolve
        static void Run(string home, EventWaitHandle show, bool open)
        {
            using (var node = new Node(home))
            {
                L.Use(node.Config.Lang);
                Ui.Use(node.Config.Theme, node.Config.Accent, MainForm.PhotoPath(node));
                node.Start(int.TryParse(Environment.GetEnvironmentVariable("FASTASS_PORT"), out var port) ? port : Node.DefaultPort);
                Application.Run(new TrayApp(node, show, open));
            }
        }
    }
}
