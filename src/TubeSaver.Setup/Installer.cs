using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace TubeSaverSetup
{
    public sealed class InstallOptions
    {
        public string Dir;
        public bool StartMenuShortcut = true;
        public bool DesktopShortcut = true;
        /// <summary>Adds VideoDesk to Windows Settings → Apps (with an Uninstall button).</summary>
        public bool RegisterApp = true;
    }

    /// <summary>
    /// Copies the embedded payload (VideoDesk.exe, its native DLLs, tools\yt-dlp.exe) into the install
    /// folder, writes the .installed marker the app uses to find its files at uninstall, and creates the
    /// shortcuts and the Apps entry. Everything is per-user (HKCU, the user's Start menu and desktop).
    /// </summary>
    public static class Installer
    {
        public const string ProductName = "VideoDesk";
        public const string ExeName = "VideoDesk.exe";
        public const string MarkerName = ".installed";
        public const string ShortcutName = "VideoDesk.lnk";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\VideoDesk";

        public static string Version
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";
                var plus = v.IndexOf('+');
                return plus >= 0 ? v.Substring(0, plus) : v;
            }
        }

        public static string DefaultDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", ProductName);

        public static bool HasPayload => Assembly.GetExecutingAssembly().GetManifestResourceInfo("payload.zip") != null;

        /// <summary>Folder and version of an existing install registered for this user, if its exe is still there.</summary>
        public static (string Dir, string Version)? FindExisting()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    var dir = key?.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, ExeName)))
                        return (dir, key.GetValue("DisplayVersion") as string ?? "");
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Always install into a folder of VideoDesk's own: choosing "D:\Apps" means "D:\Apps\VideoDesk".
        /// That keeps the uninstaller from ever sharing a folder with unrelated files.
        /// </summary>
        public static string NormalizeDir(string chosen)
        {
            var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(chosen.Trim().Trim('"')));
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length <= 2) full += "\\"; // "D:" → "D:\"
            return string.Equals(Path.GetFileName(full), ProductName, StringComparison.OrdinalIgnoreCase)
                ? full
                : Path.Combine(full, ProductName);
        }

        /// <summary>True if the folder holds files that aren't from a VideoDesk install (Setup or portable).</summary>
        public static bool HasForeignFiles(string dir)
        {
            if (!Directory.Exists(dir)) return false;
            if (File.Exists(Path.Combine(dir, ExeName))) return false;
            return Directory.EnumerateFileSystemEntries(dir).Any();
        }

        /// <summary>Throws UnauthorizedAccessException with a friendly message if we can't write there.</summary>
        public static void EnsureWritable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".setup-write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                throw new UnauthorizedAccessException(
                    "Setup can't write to " + dir + ".\n\nChoose a folder you own, for example " + DefaultDir +
                    " or a folder on another drive.", ex);
            }
        }

        /// <summary>VideoDesk processes (and the tools it runs) started from this folder.</summary>
        public static List<Process> RunningFrom(string dir)
        {
            var result = new List<Process>();
            var names = new[] { "VideoDesk", "yt-dlp", "ffmpeg", "ffprobe", "deno" };
            foreach (var p in names.SelectMany(Process.GetProcessesByName))
            {
                try
                {
                    var file = p.MainModule?.FileName;
                    if (file != null && file.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(p);
                        continue;
                    }
                }
                catch { /* process exited or belongs to another user */ }
                p.Dispose();
            }
            return result;
        }

        public static void Install(InstallOptions o, Action<int, string> progress)
        {
            var dir = o.Dir;
            EnsureWritable(dir);

            progress(0, "Closing VideoDesk…");
            foreach (var p in RunningFrom(dir))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { }
                p.Dispose();
            }

            var previous = ReadMarker(dir);
            var installed = new List<string>();

            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (stream == null) throw new InvalidOperationException("This Setup file is damaged: the VideoDesk files are missing. Download it again.");
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    var entries = zip.Entries.Where(e => e.Name.Length > 0).ToList();
                    long total = Math.Max(1, entries.Sum(e => e.Length)), done = 0;
                    foreach (var entry in entries)
                    {
                        var rel = entry.FullName.Replace('/', '\\');
                        var target = Path.GetFullPath(Path.Combine(dir, rel));
                        if (!target.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Unexpected path in Setup payload: " + entry.FullName);

                        installed.Add(rel);
                        // The app keeps its own tools up to date (Settings → Update yt-dlp), so an
                        // update must not put back the older copy that came with this Setup.
                        var isTool = rel.StartsWith("tools\\", StringComparison.OrdinalIgnoreCase);
                        if (isTool && File.Exists(target))
                        {
                            done += entry.Length;
                            continue;
                        }

                        progress((int)(done * 100 / total), "Copying " + entry.Name + "…");
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        var tmp = target + ".new";
                        using (var src = entry.Open())
                        using (var dst = File.Create(tmp))
                        {
                            var buffer = new byte[1 << 16];
                            int n;
                            while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                dst.Write(buffer, 0, n);
                                done += n;
                                progress((int)(done * 100 / total), "Copying " + entry.Name + "…");
                            }
                        }
                        ReplaceFile(tmp, target);
                    }
                }
            }

            // Files an older version installed that this version no longer has.
            foreach (var old in previous.Except(installed, StringComparer.OrdinalIgnoreCase))
            {
                if (old.StartsWith("tools\\", StringComparison.OrdinalIgnoreCase) || old.StartsWith("data\\", StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(Path.Combine(dir, old)); } catch { }
            }

            var marker = new StringBuilder();
            marker.AppendLine("# Installed by VideoDesk Setup " + Version + " on " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ".");
            marker.AppendLine("# VideoDesk.exe --uninstall removes these files, plus the tools and data folders.");
            foreach (var f in installed) marker.AppendLine(f);
            File.WriteAllText(Path.Combine(dir, MarkerName), marker.ToString(), new UTF8Encoding(false));

            var exe = Path.Combine(dir, ExeName);
            progress(100, "Creating shortcuts…");
            if (o.StartMenuShortcut)
                CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutName), exe, dir);
            if (o.DesktopShortcut)
                CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutName), exe, dir);

            if (o.RegisterApp)
            {
                progress(100, "Adding VideoDesk to Apps…");
                Register(dir, exe);
            }
            progress(100, "Done");
        }

        private static List<string> ReadMarker(string dir)
        {
            var path = Path.Combine(dir, MarkerName);
            if (!File.Exists(path)) return new List<string>();
            return File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
        }

        private static void ReplaceFile(string source, string target)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(source, target);
                    return;
                }
                catch (IOException) when (attempt < 10)
                {
                    System.Threading.Thread.Sleep(500); // a just-killed process may still hold the file
                }
            }
        }

        /// <summary>Creates a .lnk through the Windows Script Host COM object (no extra libraries needed).</summary>
        private static void CreateShortcut(string lnkPath, string target, string workingDir)
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host isn't available.");
            var shell = Activator.CreateInstance(shellType);
            try
            {
                var lnk = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                var t = lnk.GetType();
                t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
                t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workingDir });
                t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
                t.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Download YouTube videos and audio" });
                t.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(lnk);
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        }

        private static void Register(string dir, string exe)
        {
            long sizeKb = 0;
            try { sizeKb = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024; } catch { }

            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", ProductName);
                key.SetValue("DisplayVersion", Version);
                key.SetValue("Publisher", ProductName);
                key.SetValue("DisplayIcon", exe + ",0");
                key.SetValue("InstallLocation", dir);
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
                key.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                key.SetValue("QuietUninstallString", "\"" + exe + "\" --uninstall --quiet");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, sizeKb), RegistryValueKind.DWord);
            }
        }
    }
}
