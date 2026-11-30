using System.Net.Http;

namespace TubeSaver;

/// <summary>Runs the bundled yt-dlp.exe. Every call runs the process asynchronously, off the UI thread.</summary>
public sealed class YtDlpService
{
    private const string DownloadUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";

    public bool IsInstalled => File.Exists(AppPaths.YtDlpExe);

    public ProcessStartInfo CreateStartInfo(IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(AppPaths.YtDlpExe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppPaths.DataDir,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        // Keep yt-dlp's Python, its unpacked runtime, and deno (YouTube's JS challenges) inside the app folder.
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["TEMP"] = AppPaths.TempDir;
        psi.Environment["TMP"] = AppPaths.TempDir;
        psi.Environment["DENO_DIR"] = AppPaths.DenoDir;
        psi.Environment["DENO_NO_UPDATE_CHECK"] = "1";
        psi.Environment["XDG_CACHE_HOME"] = Path.Combine(AppPaths.DataDir, "cache");
        return psi;
    }

    /// <summary>Arguments every yt-dlp call gets: no user config files, cache inside the app folder.</summary>
    public List<string> CommonArgs()
    {
        var args = new List<string> { "--ignore-config", "--no-color", "--cache-dir", AppPaths.YtDlpCacheDir };
        var ffmpeg = AppPaths.FindFfmpeg();
        if (ffmpeg != null) { args.Add("--ffmpeg-location"); args.Add(ffmpeg); }
        var deno = AppPaths.FindDeno();
        if (deno != null) { args.Add("--js-runtimes"); args.Add("deno:" + deno); }
        return args;
    }

    public async Task<ProcessOutput> RunAsync(IEnumerable<string> args, CancellationToken ct = default, TimeSpan? timeout = null)
    {
        if (!IsInstalled)
            throw new YtDlpException("yt-dlp isn't installed yet. Open Settings and click \"Install yt-dlp\".");

        var psi = CreateStartInfo(args);
        Log.Info("yt-dlp " + string.Join(' ', psi.ArgumentList.Select(Quote)));

        using var process = new Process { StartInfo = psi };
        process.Start();
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout is { } t) linked.CancelAfter(t);
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ProcessUtil.KillTree(process);
            if (ct.IsCancellationRequested) throw;
            throw new YtDlpException("yt-dlp took too long to respond. Check your internet connection and try again.");
        }
        return new ProcessOutput(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }

    public async Task<MediaInfo> FetchAsync(string url, CancellationToken ct)
    {
        var args = CommonArgs();
        args.AddRange(new[] { "-J", "--flat-playlist", "--no-warnings" });
        if (UrlTools.IsSingleVideo(url)) args.Add("--no-playlist");
        args.Add("--");
        args.Add(url);

        var result = await RunAsync(args, ct, TimeSpan.FromMinutes(2)).ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StdOut))
        {
            Log.Error($"Fetch failed ({result.ExitCode}): {result.StdErr}");
            throw new YtDlpException(ErrorMapper.Friendly(result.StdErr), result.StdErr);
        }
        try
        {
            var info = MediaParser.Parse(result.StdOut, url);
            if (!info.IsPlaylist) info.RawJson = result.StdOut;
            return info;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Log.Error("Couldn't parse yt-dlp JSON", ex);
            throw new YtDlpException("yt-dlp returned data VideoDesk couldn't read. " + ErrorMapper.UpdateHint, ex.ToString());
        }
    }

    public async Task<string?> GetVersionAsync()
    {
        if (!IsInstalled) return null;
        try
        {
            var r = await RunAsync(new[] { "--version" }, default, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            var v = r.StdOut.Trim().Split('\n').LastOrDefault()?.Trim();
            return r.ExitCode == 0 && !string.IsNullOrEmpty(v) ? v : null;
        }
        catch (Exception ex)
        {
            Log.Error("yt-dlp --version failed", ex);
            return null;
        }
    }

    public async Task<UpdateResult> UpdateAsync(string channel, CancellationToken ct = default)
    {
        var before = await GetVersionAsync().ConfigureAwait(false);
        var r = await RunAsync(new[] { "--ignore-config", "--no-color", "--update-to", channel }, ct, TimeSpan.FromMinutes(5)).ConfigureAwait(false);
        var after = await GetVersionAsync().ConfigureAwait(false);
        var output = (r.StdOut + "\n" + r.StdErr).Trim();
        Log.Info($"yt-dlp update ({channel}) exit {r.ExitCode}: {output}");
        return new UpdateResult(before, after, r.ExitCode == 0 && after != null, output);
    }

    /// <summary>Downloads the official yt-dlp.exe from GitHub into the tools folder.</summary>
    public async Task InstallAsync(IProgress<double>? progress, CancellationToken ct)
    {
        await HttpDownload.ToFileAsync(DownloadUrl, AppPaths.YtDlpExe, progress, ct).ConfigureAwait(false);
        Log.Info("Installed yt-dlp from GitHub");
    }

    public static List<string> BuildDownloadArgs(List<string> common, DownloadOptions o, string url, string outputDir, string tempDir, string resultFile)
    {
        var a = new List<string>(common)
        {
            "--newline", "--progress", "--no-playlist", "--no-mtime", "--ignore-errors", "--continue",
            "--concurrent-fragments", "4",
            "--progress-template",
            "download:TSPROG|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s",
            // The final path is written to a file once the finished file has been moved into place.
            "--print-to-file", "after_move:%(filepath)s", resultFile,
            // Work happens in the job's temp folder; only the finished file lands in the download folder.
            "-P", "home:" + outputDir,
            "-P", "temp:" + tempDir,
            // Video names carry the resolution, so the same video in two qualities gives two files.
            "-o", o.Kind == DownloadKind.Video ? "%(title).150B [%(id)s] %(resolution)s.%(ext)s" : "%(title).150B [%(id)s].%(ext)s",
        };

        if (o.Kind == DownloadKind.Video)
        {
            // "res" sorts by the shorter side, so caps work the same for landscape and vertical video.
            // Highest resolution (up to the cap) first; at equal resolution prefer H.264 + AAC, which plays
            // everywhere. Above 1080p YouTube only offers VP9/AV1, so 4K and 1440p come out as VP9/AV1 in MP4.
            var h = DownloadOptions.MaxHeight(o.Quality);
            var sort = h is int height ? $"res:{height},+codec:avc:m4a" : "res,+codec:avc:m4a";
            a.AddRange(new[] { "-f", "bv*+ba/b", "-S", sort, "--merge-output-format", "mp4" });
        }
        else if (o.AudioFormat == AudioFormat.Mp3)
        {
            a.AddRange(new[] { "-f", "ba/b", "-x", "--audio-format", "mp3", "--audio-quality", "192K" });
        }
        else
        {
            a.AddRange(new[] { "-f", "ba[ext=m4a]/ba/b", "-x", "--audio-format", "m4a" });
        }

        if (o.Subtitles)
        {
            // Real subtitles when they exist, otherwise YouTube's automatic English captions (one track, not every variant).
            a.AddRange(new[] { "--write-subs", "--write-auto-subs", "--sub-langs", "en,en-US,en-GB", "--convert-subs", "srt" });
            if (o.Kind == DownloadKind.Video) a.Add("--embed-subs");
        }
        if (o.EmbedThumbnail) a.AddRange(new[] { "--embed-thumbnail", "--convert-thumbnails", "jpg" });
        if (o.EmbedMetadata) a.Add("--embed-metadata");

        a.Add("--");
        a.Add(url);
        return a;
    }

    public static string Quote(string s) => s.Contains(' ') || s.Contains('"') ? "\"" + s.Replace("\"", "\\\"") + "\"" : s;
}

internal static class MediaParser
{
    public static MediaInfo Parse(string json, string requestedUrl)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var type = Str(root, "_type") ?? "video";

        if (type is "playlist" or "multi_video")
        {
            var pageUrl = Str(root, "webpage_url") ?? requestedUrl;
            var info = new MediaInfo
            {
                IsPlaylist = true,
                Id = Str(root, "id") ?? "",
                Title = Str(root, "title") ?? "Playlist",
                Channel = Str(root, "channel") ?? Str(root, "uploader") ?? "",
                Url = pageUrl,
            };
            var youtube = UrlTools.IsYouTube(pageUrl);
            int index = 0;
            if (root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in entries.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    var id = Str(e, "id");
                    var url = Str(e, "url") ?? Str(e, "webpage_url");
                    if ((url == null || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) && youtube && id != null)
                        url = "https://www.youtube.com/watch?v=" + id;
                    if (url == null) continue;

                    var title = Str(e, "title") ?? (id != null ? $"Untitled video ({id})" : "Untitled video");
                    var available = !(title.StartsWith("[Private", StringComparison.OrdinalIgnoreCase) ||
                                      title.StartsWith("[Deleted", StringComparison.OrdinalIgnoreCase) ||
                                      title.StartsWith("[Unavailable", StringComparison.OrdinalIgnoreCase));
                    var entry = new PlaylistEntry
                    {
                        Index = ++index,
                        Id = id ?? "",
                        Url = url,
                        Title = title,
                        Channel = Str(e, "channel") ?? Str(e, "uploader") ?? info.Channel,
                        DurationSeconds = Num(e, "duration"),
                        ThumbnailUrl = PickThumbnail(e, id, youtube, small: true),
                        IsAvailable = available,
                    };
                    entry.IsSelected = available;
                    info.Entries.Add(entry);
                }
            }
            info.ThumbnailUrl = info.Entries.FirstOrDefault()?.ThumbnailUrl ?? PickThumbnail(root, null, false, small: false);
            return info;
        }

        var videoId = Str(root, "id");
        var extractor = (Str(root, "extractor_key") ?? Str(root, "extractor") ?? "").ToLowerInvariant();
        int? maxHeight = null;
        double? maxFps = null;
        bool hdr = false;
        var sizes = new List<FormatSize>();
        var duration = Num(root, "duration");
        if (root.TryGetProperty("formats", out var formats) && formats.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in formats.EnumerateArray())
            {
                var bytes = Num(f, "filesize") ?? Num(f, "filesize_approx") ??
                            (Num(f, "tbr") is double tbr && duration is double dur ? tbr * 1000 / 8 * dur : null);
                var h = Num(f, "height");
                sizes.Add(new FormatSize(h is double hd ? (int)hd : null, Str(f, "vcodec") ?? "none", Str(f, "acodec") ?? "none",
                                         bytes is double b ? (long)b : null));

                if (Str(f, "vcodec") == "none") continue;
                if (QualitySide(f) is not int side) continue;
                if (maxHeight == null || side > maxHeight) { maxHeight = side; maxFps = null; hdr = false; }
                if (side == maxHeight)
                {
                    if (Num(f, "fps") is double fps && (maxFps == null || fps > maxFps)) maxFps = fps;
                    if ((Str(f, "dynamic_range") ?? "SDR") != "SDR") hdr = true;
                }
            }
        }
        return new MediaInfo
        {
            Id = videoId ?? "",
            Title = Str(root, "title") ?? "Untitled",
            Channel = Str(root, "channel") ?? Str(root, "uploader") ?? "",
            DurationSeconds = Num(root, "duration"),
            Url = Str(root, "webpage_url") ?? requestedUrl,
            ThumbnailUrl = PickThumbnail(root, videoId, extractor.StartsWith("youtube"), small: false),
            MaxHeight = maxHeight,
            MaxFps = maxFps,
            HasHdr = hdr,
            Language = Str(root, "language"),
            Captions = TranscriptService.ParseTracks(root),
            Formats = sizes,
        };
    }

    /// <summary>
    /// YouTube's "best" thumbnail is usually WebP, which WPF can't decode, so for YouTube
    /// use the always-present JPEG. Elsewhere, prefer any non-WebP thumbnail.
    /// </summary>
    private static string? PickThumbnail(JsonElement e, string? id, bool youtube, bool small)
    {
        if (youtube && id is { Length: 11 })
            return $"https://i.ytimg.com/vi/{id}/{(small ? "mqdefault" : "hqdefault")}.jpg";

        var single = Str(e, "thumbnail");
        if (single != null && !single.Contains(".webp", StringComparison.OrdinalIgnoreCase)) return single;
        if (e.TryGetProperty("thumbnails", out var thumbs) && thumbs.ValueKind == JsonValueKind.Array)
        {
            var urls = thumbs.EnumerateArray().Select(t => Str(t, "url")).Where(u => u != null).ToList();
            return urls.LastOrDefault(u => !u!.Contains(".webp", StringComparison.OrdinalIgnoreCase)) ?? urls.LastOrDefault() ?? single;
        }
        return single;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static readonly System.Text.RegularExpressions.Regex NoteRx = new(@"^(\d{3,4})p", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// The quality YouTube itself names a format ("2160p" for a 3840x1920 ultrawide), falling back to the
    /// shorter side when there's no label, so vertical and ultrawide videos are labelled like on YouTube.
    /// </summary>
    internal static int? QualitySide(JsonElement f)
    {
        if (f.TryGetProperty("format_note", out var n) && n.ValueKind == JsonValueKind.String &&
            NoteRx.Match(n.GetString()!) is { Success: true } m) return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var h = f.TryGetProperty("height", out var hv) && hv.ValueKind == JsonValueKind.Number ? hv.GetDouble() : (double?)null;
        if (h is not double hh) return null;
        var w = f.TryGetProperty("width", out var wv) && wv.ValueKind == JsonValueKind.Number ? wv.GetDouble() : hh;
        return (int)Math.Min(w, hh);
    }
}
