using Microsoft.Win32;

namespace TubeSaver;

/// <summary>
/// "VideoDesk.exe --uninstall [--quiet]", registered by VideoDesk-Setup as the uninstall command in
/// Windows Settings → Apps. Removes exactly what Setup created: the files listed in the .installed
/// marker, the tools and data folders, the shortcuts and the Apps entry. Downloaded videos are kept.
/// </summary>
public static class Uninstaller
{
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\VideoDesk";
    public const string ShortcutName = "VideoDesk.lnk";

    public static int Run(bool quiet)
    {
        var dir = AppPaths.BaseDir;
        if (!AppPaths.IsInstalledCopy)
        {
            if (!quiet)
                MessageBox.Show("This copy of VideoDesk is portable (it wasn't installed by Setup).\n\nTo remove it, close it and delete its folder:\n" + dir,
                    "Uninstall VideoDesk", MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }

        string downloads;
        try { var settings = new SettingsService(); settings.Load(); downloads = settings.DownloadFolder; }
        catch { downloads = AppPaths.DefaultDownloadDir; }

        if (!quiet && MessageBox.Show(
                "Remove VideoDesk from this PC?\n\nYour settings and download history are deleted.\n" +
                $"Downloaded files are kept in:\n{downloads}",
                "Uninstall VideoDesk", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return 2;

        CloseOtherInstances(dir);
        RemoveShortcuts(dir);
        RemoveAppsEntry(dir);

        // Files Setup put here (relative paths, one per line), followed by Setup's own folders.
        var files = File.ReadAllLines(AppPaths.InstallMarker)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#') && !Path.IsPathRooted(l) && !l.Contains(".."))
            .Select(l => Path.Combine(dir, l))
            .Append(AppPaths.InstallMarker)
            .ToList();

        // This exe is running, so the final deletion happens in a hidden cmd.exe once we've exited.
        // "rmdir" without /s only removes the install folder if nothing else is left in it.
        var script = new StringBuilder("ping 127.0.0.1 -n 3 >nul");
        foreach (var f in files) script.Append($" & del /f /q \"{f}\" 2>nul");
        foreach (var sub in new[] { AppPaths.ToolsDir, AppPaths.DataDir })
            script.Append($" & rmdir /s /q \"{sub}\" 2>nul");
        // Subfolders the listed files lived in (e.g. runtimes\win-x64\native), deepest first, only if now empty.
        var subDirs = files
            .Select(Path.GetDirectoryName)
            .SelectMany(d => Ancestors(d!, dir))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(d => d.Length);
        foreach (var sub in subDirs) script.Append($" & rmdir \"{sub}\" 2>nul");
        script.Append($" & rmdir \"{dir}\" 2>nul");

        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c " + script)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory,
        });

        if (!quiet)
            MessageBox.Show("VideoDesk was removed from this PC.", "Uninstall VideoDesk", MessageBoxButton.OK, MessageBoxImage.Information);
        return 0;
    }

    /// <summary>Folders from <paramref name="start"/> up to (not including) the install folder.</summary>
    private static IEnumerable<string> Ancestors(string start, string root)
    {
        for (var d = Path.TrimEndingDirectorySeparator(start); d.Length > root.Length && d.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
             d = Path.GetDirectoryName(d) ?? root)
            yield return d;
    }

    private static bool SameDir(string? a, string b) =>
        a != null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), b, StringComparison.OrdinalIgnoreCase);

    private static void CloseOtherInstances(string dir)
    {
        foreach (var p in Process.GetProcessesByName("VideoDesk"))
        {
            try
            {
                if (p.Id == Environment.ProcessId || !SameDir(Path.GetDirectoryName(p.MainModule?.FileName), dir)) continue;
                p.Kill(entireProcessTree: true);
                p.WaitForExit(5000);
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    /// <summary>Removes VideoDesk.lnk from the Start menu and desktop, but only if it points into this install.</summary>
    private static void RemoveShortcuts(string dir)
    {
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.DesktopDirectory })
        {
            try
            {
                var lnk = Path.Combine(Environment.GetFolderPath(folder), ShortcutName);
                if (File.Exists(lnk) && SameDir(Path.GetDirectoryName(ShortcutTarget(lnk)), dir))
                    File.Delete(lnk);
            }
            catch { }
        }
    }

    internal static string? ShortcutTarget(string lnk)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return null;
        var shell = Activator.CreateInstance(shellType)!;
        try
        {
            var link = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk })!;
            try { return link.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, link, null) as string; }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link); }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }

    private static void RemoveAppsEntry(string dir)
    {
        try
        {
            string? location;
            using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey))
                location = key?.GetValue("InstallLocation") as string;
            // Only remove the entry if it belongs to this copy (not a second install elsewhere).
            if (location == null || SameDir(location, dir))
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch { }
    }
}
