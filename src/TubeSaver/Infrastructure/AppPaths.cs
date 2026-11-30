namespace TubeSaver;

/// <summary>
/// Every file VideoDesk reads or writes lives next to the executable, so the app is portable
/// and never writes to the user profile (AppData, Temp, .cache) on the system drive.
/// </summary>
public static class AppPaths
{
    public static string BaseDir { get; } = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    public static string ToolsDir { get; } = Path.Combine(BaseDir, "tools");
    public static string DataDir { get; } = Path.Combine(BaseDir, "data");

    public static string ThumbsDir => Path.Combine(DataDir, "thumbs");
    public static string TempDir => Path.Combine(DataDir, "tmp");
    public static string JobsTempDir => Path.Combine(TempDir, "jobs");
    public static string YtDlpCacheDir => Path.Combine(DataDir, "cache", "yt-dlp");
    public static string DenoDir => Path.Combine(DataDir, "cache", "deno");
    public static string FfmpegDir => Path.Combine(ToolsDir, "ffmpeg");

    /// <summary>Written by VideoDesk-Setup. Absent in the portable copy.</summary>
    public static string InstallMarker => Path.Combine(BaseDir, ".installed");
    public static bool IsInstalledCopy => File.Exists(InstallMarker);

    /// <summary>
    /// Portable copy: Downloads next to the exe. Installed copy: the user's own Downloads folder,
    /// so files aren't hidden inside the install folder (and survive an uninstall).
    /// </summary>
    public static string DefaultDownloadDir => IsInstalledCopy
        ? Path.Combine(KnownFolders.Downloads, "VideoDesk")
        : Path.Combine(BaseDir, "Downloads");

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string HistoryFile => Path.Combine(DataDir, "history.json");
    public static string LogFile => Path.Combine(DataDir, "tubesaver.log");
    public static string YtDlpExe => Path.Combine(ToolsDir, "yt-dlp.exe");

    public static void EnsureCreated()
    {
        foreach (var dir in new[] { ToolsDir, DataDir, ThumbsDir, TempDir, JobsTempDir, YtDlpCacheDir, DenoDir })
            Directory.CreateDirectory(dir);
    }

    /// <summary>Point TEMP/TMP at the app folder for this process and every child (yt-dlp, ffmpeg).</summary>
    public static void RedirectTemp()
    {
        Environment.SetEnvironmentVariable("TEMP", TempDir);
        Environment.SetEnvironmentVariable("TMP", TempDir);
    }

    /// <summary>Jobs are not persisted between runs, so their leftover temp folders can go.</summary>
    public static void CleanStaleJobTemp()
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(JobsTempDir))
                try { Directory.Delete(dir, recursive: true); } catch { /* in use: skip */ }
            foreach (var dir in Directory.EnumerateDirectories(TempDir, "_MEI*"))
                try { Directory.Delete(dir, recursive: true); } catch { }
        }
        catch { }
    }

    public static string? FindFfmpeg()
    {
        foreach (var local in new[] { Path.Combine(ToolsDir, "ffmpeg.exe"), Path.Combine(FfmpegDir, "ffmpeg.exe") })
            if (File.Exists(local)) return local;
        return FindOnPath("ffmpeg.exe");
    }

    public static string? FindDeno()
    {
        var local = Path.Combine(ToolsDir, "deno.exe");
        return File.Exists(local) ? local : FindOnPath("deno.exe");
    }

    public static string? FindOnPath(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch { /* malformed PATH entry */ }
        }
        return null;
    }
}

public static class KnownFolders
{
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out string path);

    /// <summary>The user's Downloads folder, honouring a relocated folder (for example one moved to D:).</summary>
    public static string Downloads
    {
        get
        {
            try
            {
                if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out var path) == 0 && !string.IsNullOrEmpty(path))
                    return path;
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }
}
