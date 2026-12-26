using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FastASS.Setup
{
    /// <summary>
    /// Ставит FastASS для текущего пользователя. Права администратора нужны только для правила брандмауэра:
    /// без него телефон не сможет отправлять на ПК.
    /// </summary>
    static class Program
    {
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FastASS";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Rule = "FastASS";
        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string Dir = Path.Combine(Local, "Programs", "FastASS");
        static readonly string Exe = Path.Combine(Dir, "FastASS.exe");
        static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "FastASS.lnk");

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            try
            {
                switch (args.FirstOrDefault())
                {
                    case "--firewall-add": return Firewall(true, args[1]);
                    case "--firewall-remove": return Firewall(false, null);
                    case "--uninstall": Uninstall(); return 0;
                    default: Install(); return 0;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is Win32Exception)
            {
                MessageBox.Show("Не получилось: " + e.Message, "FastASS", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        static void Install()
        {
            if (MessageBox.Show("Установить FastASS?\n\nWindows один раз спросит разрешение администратора: оно нужно, чтобы телефон из твоей сети мог отправлять файлы на этот ПК.",
                "Установка FastASS", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

            StopApp();
            Directory.CreateDirectory(Dir);
            using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("FastASS.exe"))
            using (var f = File.Create(Exe)) r.CopyTo(f);
            var setup = Path.Combine(Dir, "Uninstall.exe");
            File.Copy(Application.ExecutablePath, setup, true);

            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var link = shell.CreateShortcut(Shortcut);
            link.TargetPath = Exe;
            link.WorkingDirectory = Dir;
            link.Save();

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "FastASS");
                k.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + setup + "\" --uninstall");
                k.SetValue("EstimatedSize", (int)((new FileInfo(Exe).Length + new FileInfo(setup).Length) / 1024));
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
            }

            var firewall = Elevate("--firewall-add \"" + Exe + "\"");
            Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = false });
            MessageBox.Show(firewall
                ? "Готово. FastASS живёт в скрытых значках возле часов.\nОткрыть его можно откуда угодно: Ctrl+Alt+F.\n\nНажми «Связать телефон», чтобы подключить телефон."
                : "FastASS установлен, но без разрешения в брандмауэре телефон может не достучаться до ПК.\nЕсли Windows спросит про доступ к сети, разреши его.",
                "FastASS", MessageBoxButtons.OK, firewall ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        static void Uninstall()
        {
            var answer = MessageBox.Show("Удалить FastASS?\n\nДа: удалить и связи с устройствами, и несохранённое.\nНет: удалить только программу.\nСохранённые файлы в «Загрузках» останутся.",
                "Удаление FastASS", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) return;
            StopApp();
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.DeleteValue("FastASS", false);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            File.Delete(Shortcut);
            File.Delete(Exe);
            var data = Path.Combine(Local, "FastASS");
            if (answer == DialogResult.Yes && Directory.Exists(data)) Directory.Delete(data, true);
            Elevate("--firewall-remove");
            MessageBox.Show("FastASS удалён.", "FastASS");
            // Сам себя exe удалить не может: это сделает cmd после выхода. rmdir без /s уберёт только пустую папку.
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del \"" + Path.Combine(Dir, "Uninstall.exe") + "\" & rmdir \"" + Dir + "\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }

        static void StopApp()
        {
            foreach (var p in Process.GetProcessesByName("FastASS"))
                using (p)
                    try
                    {
                        if (!string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) continue;
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch (Exception e) when (e is Win32Exception || e is InvalidOperationException) { }
        }

        static bool Elevate(string args)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, args) { Verb = "runas", UseShellExecute = true }))
                {
                    p.WaitForExit();
                    return p.ExitCode == 0;
                }
            }
            catch (Win32Exception) { return false; } // пользователь отказал
        }

        // ---------- с правами администратора ----------

        static int Firewall(bool add, string exe)
        {
            Netsh("advfirewall firewall delete rule name=\"" + Rule + "\"");
            if (!add) return 0;
            // Только своя подсеть. Публичный профиль тоже нужен: домашний Wi-Fi в Windows часто помечен как общедоступный.
            return Netsh("advfirewall firewall add rule name=\"" + Rule + "\" dir=in action=allow program=\"" + exe +
                "\" enable=yes profile=any remoteip=localsubnet");
        }

        static int Netsh(string args)
        {
            var netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
            using (var p = Process.Start(new ProcessStartInfo(netsh, args) { CreateNoWindow = true, UseShellExecute = false }))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
    }
}
