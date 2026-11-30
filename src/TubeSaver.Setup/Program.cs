using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TubeSaverSetup
{
    /// <summary>
    /// VideoDesk-Setup.exe [options]       → the setup window
    /// VideoDesk-Setup.exe /S [options]    → silent install, exit code 0 on success
    ///   /D=&lt;folder&gt;        install folder (default %LOCALAPPDATA%\Programs\VideoDesk)
    ///   /NoShortcuts        skip the Start menu and desktop shortcuts
    ///   /NoRegister         don't add VideoDesk to Windows Settings → Apps
    ///   /Log=&lt;file&gt;        write the result to a text file
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string Arg(string name) => args
                .Where(a => a.StartsWith("/" + name + "=", StringComparison.OrdinalIgnoreCase))
                .Select(a => a.Substring(name.Length + 2).Trim('"'))
                .LastOrDefault();
            bool Flag(string name) => args.Any(a => string.Equals(a, "/" + name, StringComparison.OrdinalIgnoreCase));

            if (Flag("S")) return Silent(Arg("D"), !Flag("NoShortcuts"), !Flag("NoRegister"), Arg("Log"));

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(Arg("D"), shortcuts: !Flag("NoShortcuts"), register: !Flag("NoRegister")));
            return 0;
        }

        private static int Silent(string dir, bool shortcuts, bool register, string log)
        {
            void Write(string text)
            {
                if (log == null) return;
                try { File.AppendAllText(log, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "  " + text + Environment.NewLine); } catch { }
            }

            try
            {
                var options = new InstallOptions
                {
                    Dir = Installer.NormalizeDir(dir ?? Installer.FindExisting()?.Dir ?? Installer.DefaultDir),
                    StartMenuShortcut = shortcuts,
                    DesktopShortcut = shortcuts,
                    RegisterApp = register,
                };
                Write("Installing VideoDesk " + Installer.Version + " to " + options.Dir);
                Installer.Install(options, (_, __) => { });
                Write("OK");
                return 0;
            }
            catch (Exception ex)
            {
                Write("FAILED: " + ex);
                return 1;
            }
        }
    }
}
