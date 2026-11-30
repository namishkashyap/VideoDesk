using System.IO.Compression;

namespace TubeSaver;

/// <summary>Streams a URL to a file, reporting 0..1 progress. Writes to "&lt;target&gt;.download" first.</summary>
public static class HttpDownload
{
    public static async Task ToFileAsync(string url, string target, IProgress<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var partial = target + ".download";
        try
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("VideoDesk/1.0");
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? 0;
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var output = File.Create(partial);
                var buffer = new byte[81920];
                long read = 0;
                int n;
                while ((n = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    read += n;
                    if (total > 0) progress?.Report((double)read / total);
                }
            }
            File.Move(partial, target, overwrite: true);
        }
        catch
        {
            try { File.Delete(partial); } catch { }
            throw;
        }
    }
}

/// <summary>
/// Fetches ffmpeg and deno into the tools folder on PCs that don't have them, so a fresh install
/// works without the user hunting for either.
/// </summary>
public sealed class ToolInstaller
{
    // yt-dlp's own ffmpeg builds (patched for yt-dlp). The "shared" variant is half the size of the static one.
    private const string FfmpegUrl = "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl-shared.zip";
    private const string DenoUrl = "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip";

    public const string FfmpegSize = "about 90 MB";
    public const string DenoSize = "about 45 MB";

    public static bool HasFfmpeg => AppPaths.FindFfmpeg() != null;
    public static bool HasDeno => AppPaths.FindDeno() != null;

    /// <summary>Installs ffmpeg.exe, ffprobe.exe and their DLLs into tools\ffmpeg\.</summary>
    public async Task InstallFfmpegAsync(IProgress<double>? progress, CancellationToken ct)
    {
        var zip = Path.Combine(AppPaths.TempDir, "ffmpeg.zip");
        var staging = AppPaths.FfmpegDir + ".new";
        try
        {
            await HttpDownload.ToFileAsync(FfmpegUrl, zip, progress, ct).ConfigureAwait(false);
            ProcessUtil.TryDeleteDir(staging);
            Directory.CreateDirectory(staging);
            using (var archive = ZipFile.OpenRead(zip))
            {
                foreach (var entry in archive.Entries)
                {
                    // Layout: ffmpeg-master-latest-win64-gpl-shared/bin/<file>
                    var parts = entry.FullName.Replace('\\', '/').Split('/');
                    if (parts.Length != 3 || !parts[1].Equals("bin", StringComparison.OrdinalIgnoreCase) || parts[2].Length == 0) continue;
                    if (parts[2].Equals("ffplay.exe", StringComparison.OrdinalIgnoreCase)) continue; // a player; not needed
                    entry.ExtractToFile(Path.Combine(staging, parts[2]), overwrite: true);
                }
            }
            if (!File.Exists(Path.Combine(staging, "ffmpeg.exe")))
                throw new InvalidDataException("The ffmpeg download didn't contain ffmpeg.exe.");
            ProcessUtil.TryDeleteDir(AppPaths.FfmpegDir);
            Directory.Move(staging, AppPaths.FfmpegDir);
            Log.Info("Installed ffmpeg into " + AppPaths.FfmpegDir);
        }
        finally
        {
            try { File.Delete(zip); } catch { }
            ProcessUtil.TryDeleteDir(staging);
        }
    }

    /// <summary>Installs deno.exe into tools\.</summary>
    public async Task InstallDenoAsync(IProgress<double>? progress, CancellationToken ct)
    {
        var zip = Path.Combine(AppPaths.TempDir, "deno.zip");
        var target = Path.Combine(AppPaths.ToolsDir, "deno.exe");
        try
        {
            await HttpDownload.ToFileAsync(DenoUrl, zip, progress, ct).ConfigureAwait(false);
            using var archive = ZipFile.OpenRead(zip);
            var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals("deno.exe", StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("The deno download didn't contain deno.exe.");
            entry.ExtractToFile(target + ".new", overwrite: true);
            File.Move(target + ".new", target, overwrite: true);
            Log.Info("Installed deno into " + target);
        }
        finally
        {
            try { File.Delete(zip); } catch { }
            try { File.Delete(target + ".new"); } catch { }
        }
    }
}
