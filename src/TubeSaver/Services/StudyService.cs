using System.Text.RegularExpressions;

namespace TubeSaver;

/// <summary>
/// The Study tab's data: reads a video's or a channel's metadata through yt-dlp (no download)
/// and works out the numbers a creator compares: engagement, views per day, outliers, cadence.
/// </summary>
public sealed class StudyService
{
    private readonly YtDlpService _yt;
    private readonly SettingsService _settings;

    public StudyService(YtDlpService yt, SettingsService settings)
    {
        _yt = yt;
        _settings = settings;
    }

    /// <summary>Reports, transcripts, thumbnails and CSVs go to &lt;download folder&gt;\Study.</summary>
    public string StudyFolder
    {
        get
        {
            var dir = Path.Combine(_settings.DownloadFolder, "Study");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    // ---------------------------------------------------------------- video

    public async Task<VideoReport> FetchVideoAsync(string url, CancellationToken ct)
    {
        var args = _yt.CommonArgs();
        args.AddRange(new[] { "-J", "--no-playlist", "--skip-download", "--no-warnings", "--", url });

        var r = await _yt.RunAsync(args, ct, TimeSpan.FromMinutes(2)).ConfigureAwait(false);
        if (r.ExitCode != 0 || string.IsNullOrWhiteSpace(r.StdOut))
        {
            Log.Error($"Study fetch failed ({r.ExitCode}): {r.StdErr}");
            throw new YtDlpException(ErrorMapper.Friendly(r.StdErr), r.StdErr);
        }
        try { return StudyParser.ParseVideo(r.StdOut, url); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Log.Error("Couldn't parse video JSON", ex);
            throw new YtDlpException("yt-dlp returned data VideoDesk couldn't read. " + ErrorMapper.UpdateHint, ex.ToString());
        }
    }

    /// <summary>
    /// The top 100 top-level comments, as a separate run: when yt-dlp fetches comments it replaces the
    /// video's real comment count with the number it fetched, so the main fetch never asks for them.
    /// </summary>
    public async Task<List<StudyComment>> FetchCommentsAsync(string url, CancellationToken ct)
    {
        var args = _yt.CommonArgs();
        args.AddRange(new[]
        {
            "--skip-download", "--no-playlist", "--no-warnings", "--get-comments",
            "--extractor-args", "youtube:max_comments=100,all,0,0;comment_sort=top",
            "-O", "%(comments)j", "--", url,
        });
        var r = await _yt.RunAsync(args, ct, TimeSpan.FromMinutes(4)).ConfigureAwait(false);
        var json = r.StdOut.Trim();
        if (r.ExitCode != 0 || json.Length == 0)
        {
            Log.Error($"Comments fetch failed ({r.ExitCode}): {r.StdErr}");
            throw new YtDlpException(ErrorMapper.Friendly(r.StdErr), r.StdErr);
        }
        if (json is "NA" or "null") return new();
        using var doc = JsonDocument.Parse(json);
        return StudyParser.ParseComments(doc.RootElement);
    }

    /// <summary>Downloads the captions (creator's own if they exist, else YouTube's automatic ones) as .srt and a clean .txt.</summary>
    public async Task<string> SaveTranscriptAsync(VideoReport v, CancellationToken ct)
    {
        string langs;
        if (v.ManualCaptions.Count > 0)
        {
            var lang = v.ManualCaptions.FirstOrDefault(c => v.Language.Length > 0 && c.StartsWith(v.Language, StringComparison.OrdinalIgnoreCase))
                       ?? v.ManualCaptions.FirstOrDefault(c => c.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                       ?? v.ManualCaptions[0];
            langs = lang;
        }
        else if (v.HasAutoCaptions)
        {
            var lang = v.Language.Length > 0 ? v.Language : "en";
            langs = $"{lang}-orig,{lang}";
        }
        else throw new YtDlpException("This video has no captions, so there's no transcript to save.");

        var temp = Path.Combine(AppPaths.TempDir, "study-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            var args = _yt.CommonArgs();
            args.AddRange(new[]
            {
                "--skip-download", "--no-playlist", "--no-warnings",
                "--write-subs", "--write-auto-subs", "--sub-langs", langs, "--convert-subs", "srt",
                "-P", "home:" + temp, "-P", "temp:" + temp, "-o", "%(id)s.%(ext)s", "--", v.Url,
            });
            var r = await _yt.RunAsync(args, ct, TimeSpan.FromMinutes(2)).ConfigureAwait(false);
            var srt = Directory.GetFiles(temp, "*.srt").OrderBy(f => f.Length).FirstOrDefault();
            if (srt == null)
            {
                Log.Error($"Transcript failed ({r.ExitCode}): {r.StdErr}");
                throw new YtDlpException(r.ExitCode != 0 ? ErrorMapper.Friendly(r.StdErr) : "YouTube didn't return captions for this video.", r.StdErr);
            }

            var baseName = Path.Combine(StudyFolder, $"{Fmt.SafeFileName(v.Title, 90)} [{v.Id}] transcript");
            File.Copy(srt, baseName + ".srt", overwrite: true);
            var text = Transcript.FromSrt(await File.ReadAllTextAsync(srt, ct).ConfigureAwait(false));
            var header = $"{v.Title}\n{v.Url}\nCaptions: {Path.GetFileNameWithoutExtension(srt).Split('.').LastOrDefault()}\n\n";
            await File.WriteAllTextAsync(baseName + ".txt", header + text, new UTF8Encoding(true), ct).ConfigureAwait(false);
            return baseName + ".txt";
        }
        finally { ProcessUtil.TryDeleteDir(temp); }
    }

    /// <summary>Saves the largest thumbnail YouTube has (maxres, then sd, then hq).</summary>
    public async Task<string> SaveThumbnailAsync(VideoReport v, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) VideoDesk/1.1");
        foreach (var url in v.ThumbnailCandidates)
        {
            try
            {
                using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length < 2000) continue; // YouTube's grey "no thumbnail" placeholder
                var ext = url.Contains(".webp", StringComparison.OrdinalIgnoreCase) ? ".webp" : url.Contains(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
                var path = Path.Combine(StudyFolder, $"{Fmt.SafeFileName(v.Title, 90)} [{v.Id}] thumbnail{ext}");
                await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
                return path;
            }
            catch (HttpRequestException) { }
        }
        throw new YtDlpException("Couldn't download the thumbnail.");
    }

    /// <summary>Writes a readable Markdown report and yt-dlp's full JSON next to it.</summary>
    public async Task<string> SaveVideoReportAsync(VideoReport v, CancellationToken ct = default)
    {
        var baseName = Path.Combine(StudyFolder, $"{Fmt.SafeFileName(v.Title, 90)} [{v.Id}]");
        await File.WriteAllTextAsync(baseName + " report.md", Reports.VideoMarkdown(v), new UTF8Encoding(true), ct).ConfigureAwait(false);
        if (v.RawJson.Length > 0)
            await File.WriteAllTextAsync(baseName + ".info.json", v.RawJson, new UTF8Encoding(false), ct).ConfigureAwait(false);
        return baseName + " report.md";
    }

    // ---------------------------------------------------------------- channel

    public async Task<ChannelReport> FetchChannelAsync(string url, ChannelTab tab, int limit, CancellationToken ct)
    {
        var target = ChannelUrls.ForTab(url, tab);
        var args = _yt.CommonArgs();
        args.AddRange(new[] { "-J", "--flat-playlist", "--no-warnings", "--extractor-args", "youtubetab:approximate_date" });
        if (limit > 0) { args.Add("-I"); args.Add($"1:{limit}"); }
        args.Add("--");
        args.Add(target);

        var r = await _yt.RunAsync(args, ct, TimeSpan.FromMinutes(limit is > 0 and <= 200 ? 3 : 10)).ConfigureAwait(false);
        if (r.ExitCode != 0 || string.IsNullOrWhiteSpace(r.StdOut))
        {
            Log.Error($"Channel fetch failed ({r.ExitCode}): {r.StdErr}");
            var msg = r.StdErr.Contains("does not have a", StringComparison.OrdinalIgnoreCase)
                ? $"This channel has no {ChannelUrls.TabLabel(tab)} tab."
                : ErrorMapper.Friendly(r.StdErr);
            throw new YtDlpException(msg, r.StdErr);
        }
        ChannelReport report;
        try { report = StudyParser.ParseChannel(r.StdOut, target, tab); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            Log.Error("Couldn't parse channel JSON", ex);
            throw new YtDlpException("yt-dlp returned data VideoDesk couldn't read. " + ErrorMapper.UpdateHint, ex.ToString());
        }

        // The channel page doesn't always include the subscriber count; a video page from the same
        // channel does (collab videos are skipped, their count can be a co-creator's).
        if (!report.IsPlaylist && report.Subscribers == null)
        {
            foreach (var v in report.Videos.Take(3))
            {
                try
                {
                    var info = await FetchVideoAsync(v.Url, ct).ConfigureAwait(false);
                    if (info.Subscribers is long subs && info.Collaborators.Count == 0) { report.Subscribers = subs; break; }
                }
                catch (YtDlpException) { }
            }
        }
        return report;
    }

    public async Task<string> ExportChannelCsvAsync(ChannelReport c, CancellationToken ct = default)
    {
        var name = $"{Fmt.SafeFileName(c.Name, 60)} - {c.TabName} - {DateTime.Now:yyyy-MM-dd}.csv";
        var path = Path.Combine(StudyFolder, name);
        var sb = new StringBuilder();
        sb.AppendLine("Rank,Title,URL,Published (approx.),Views,Outlier (x median),Views per day,Duration (s),Duration,Title length");
        var inv = CultureInfo.InvariantCulture;
        foreach (var v in c.Videos)
        {
            sb.AppendLine(string.Join(',',
                v.Index.ToString(inv), Csv(v.Title), Csv(v.Url),
                v.Published?.ToString("yyyy-MM-dd", inv) ?? "",
                v.Views?.ToString(inv) ?? "",
                v.Outlier?.ToString("0.00", inv) ?? "",
                v.ViewsPerDay?.ToString("0", inv) ?? "",
                v.Duration?.ToString("0", inv) ?? "",
                Fmt.Duration(v.Duration),
                v.TitleLength.ToString(inv)));
        }
        await File.WriteAllTextAsync(path, sb.ToString(), new UTF8Encoding(true), ct).ConfigureAwait(false);
        return path;
    }

    private static string Csv(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}

public static class ChannelUrls
{
    private static readonly Regex Handle = new(@"^@[\w.\-]{2,}$", RegexOptions.Compiled);

    /// <summary>Accepts "@handle" on its own as well as links.</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        if (Handle.IsMatch(t)) return "https://www.youtube.com/" + t;
        return UrlTools.Normalize(t);
    }

    public static bool IsChannel(string url)
    {
        if (!UrlTools.IsYouTube(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        if (Regex.IsMatch(u.Query, @"(^|[?&])list=", RegexOptions.IgnoreCase)) return false;
        var first = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return first.StartsWith('@') || first is "channel" or "c" or "user";
    }

    public static string TabLabel(ChannelTab t) => t switch { ChannelTab.Shorts => "Shorts", ChannelTab.Live => "Live", _ => "Videos" };

    /// <summary>Points a channel link at one tab (…/@name/videos, /shorts, /streams). Playlists and other links are left alone.</summary>
    public static string ForTab(string url, ChannelTab tab)
    {
        if (!IsChannel(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        var segs = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var keep = segs[0].StartsWith('@') ? 1 : Math.Min(2, segs.Length);
        var basePath = string.Join('/', segs.Take(keep));
        var suffix = tab switch { ChannelTab.Shorts => "shorts", ChannelTab.Live => "streams", _ => "videos" };
        return $"https://www.youtube.com/{basePath}/{suffix}";
    }
}

internal static class StudyParser
{
    private static readonly Regex HashtagRx = new(@"(?<![\w&])#([\p{L}\p{N}_]{2,})", RegexOptions.Compiled);
    private static readonly Regex LinkRx = new(@"https?://[^\s<>""')\]]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static VideoReport ParseVideo(string json, string requestedUrl)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if ((Str(root, "_type") ?? "video") is "playlist" or "multi_video")
            throw new YtDlpException("That link is a playlist or channel. Use a link to one video, or switch to a channel link for the table.");

        var id = Str(root, "id") ?? "";
        var url = Str(root, "webpage_url") ?? requestedUrl;
        var extractor = (Str(root, "extractor_key") ?? "").ToLowerInvariant();
        var youtube = extractor.StartsWith("youtube");
        var description = Str(root, "description") ?? "";
        var duration = Num(root, "duration");

        // Published: an exact timestamp when YouTube gives one, otherwise the upload day.
        DateTime? published = null;
        bool hasTime = false;
        if ((Num(root, "release_timestamp") ?? Num(root, "timestamp")) is double ts)
        {
            published = DateTimeOffset.FromUnixTimeSeconds((long)ts).LocalDateTime;
            hasTime = true;
        }
        else if (Str(root, "upload_date") is { Length: 8 } ud &&
                 DateTime.TryParseExact(ud, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            published = d;

        // Formats: best resolution (shorter side) and which codecs reach which resolution.
        int best = 0; double bestFps = 0; bool hdr = false;
        var codecMax = new Dictionary<string, int>();
        double? w0 = Num(root, "width"), h0 = Num(root, "height");
        if (root.TryGetProperty("formats", out var formats) && formats.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in formats.EnumerateArray())
            {
                var vc = Str(f, "vcodec");
                if (vc is null or "none") continue;
                if (Num(f, "height") is not double h || MediaParser.QualitySide(f) is not int side) continue;
                var w = Num(f, "width") ?? h;
                if (side > best) { best = side; bestFps = 0; hdr = false; w0 = w; h0 = h; }
                if (side == best)
                {
                    bestFps = Math.Max(bestFps, Num(f, "fps") ?? 0);
                    hdr |= (Str(f, "dynamic_range") ?? "SDR") != "SDR";
                }
                var family = CodecFamily(vc);
                if (family != null) codecMax[family] = Math.Max(codecMax.GetValueOrDefault(family), side);
            }
        }
        var bestText = best > 0 ? $"{best}p{(bestFps > 30 ? Math.Round(bestFps).ToString(CultureInfo.InvariantCulture) : "")}{(hdr ? " HDR" : "")}{(best >= 2160 ? " (4K)" : "")}" : "";
        var codecs = codecMax.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} up to {kv.Value}p").ToList();

        var isShort = url.Contains("/shorts/", StringComparison.OrdinalIgnoreCase) ||
                      (duration is <= 180 && w0 is double ww && h0 is double hh && hh > ww);

        // Captions.
        var manual = new List<string>();
        if (root.TryGetProperty("subtitles", out var subs) && subs.ValueKind == JsonValueKind.Object)
            manual.AddRange(subs.EnumerateObject().Select(p => p.Name).Where(n => n != "live_chat"));
        var hasAuto = root.TryGetProperty("automatic_captions", out var auto) && auto.ValueKind == JsonValueKind.Object && auto.EnumerateObject().Any();

        // Chapters.
        var chapters = new List<Chapter>();
        if (root.TryGetProperty("chapters", out var ch) && ch.ValueKind == JsonValueKind.Array)
            foreach (var c in ch.EnumerateArray())
                chapters.Add(new Chapter(Num(c, "start_time") ?? 0, Str(c, "title") ?? ""));

        // Most replayed.
        var heat = new List<(double, double, double)>();
        if (root.TryGetProperty("heatmap", out var hm) && hm.ValueKind == JsonValueKind.Array)
            foreach (var p in hm.EnumerateArray())
                heat.Add((Num(p, "start_time") ?? 0, Num(p, "end_time") ?? 0, Num(p, "value") ?? 0));

        // Thumbnails: largest JPEG first (WPF can't show WebP).
        var thumbs = new List<string>();
        if (youtube && id.Length == 11)
            thumbs.AddRange(new[] { "maxresdefault", "sddefault", "hqdefault" }.Select(n => $"https://i.ytimg.com/vi/{id}/{n}.jpg"));
        if (root.TryGetProperty("thumbnails", out var th) && th.ValueKind == JsonValueKind.Array)
        {
            var list = th.EnumerateArray()
                .Select(t => (Url: Str(t, "url"), W: Num(t, "width") ?? 0, Pref: Num(t, "preference") ?? 0))
                .Where(t => t.Url != null)
                .OrderByDescending(t => t.W).ThenByDescending(t => t.Pref)
                .Select(t => t.Url!).ToList();
            thumbs.AddRange(list.Where(u => !u.Contains(".webp", StringComparison.OrdinalIgnoreCase)));
            thumbs.AddRange(list.Where(u => u.Contains(".webp", StringComparison.OrdinalIgnoreCase)));
        }
        if (Str(root, "thumbnail") is string single) thumbs.Add(single);
        thumbs = thumbs.Distinct().ToList();

        // On collab videos YouTube lists several creators and yt-dlp may report a co-creator's
        // subscriber count, so it isn't shown for those.
        var creators = StrList(root, "creators");
        var mainChannel = Str(root, "channel") ?? Str(root, "uploader") ?? "";
        var collab = creators.Count > 1;

        return new VideoReport
        {
            Id = id,
            Url = url,
            Title = Str(root, "title") ?? "Untitled",
            Description = description,
            Tags = StrList(root, "tags"),
            Categories = StrList(root, "categories"),
            Hashtags = HashtagRx.Matches(description).Select(m => "#" + m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Links = LinkRx.Matches(description).Select(m => m.Value.TrimEnd('.', ',', ';', ':')).Distinct().ToList(),
            Channel = Str(root, "channel") ?? Str(root, "uploader") ?? "",
            ChannelUrl = Str(root, "uploader_url") ?? Str(root, "channel_url") ?? "",
            Handle = Str(root, "uploader_id") is string up && up.StartsWith('@') ? up : "",
            Subscribers = collab ? null : Long(root, "channel_follower_count"),
            Collaborators = collab ? creators.Where(c => !c.Equals(mainChannel, StringComparison.OrdinalIgnoreCase)).ToList() : new(),
            Verified = Bool(root, "channel_is_verified"),
            Published = published,
            PublishedHasTime = hasTime,
            Duration = duration,
            Views = Long(root, "view_count"),
            Likes = Long(root, "like_count"),
            CommentCount = Long(root, "comment_count"),
            Language = Str(root, "language") ?? "",
            AgeLimit = (int)(Num(root, "age_limit") ?? 0),
            Availability = Str(root, "availability") ?? "",
            LiveStatus = Str(root, "live_status") ?? "",
            Location = Str(root, "location") ?? "",
            IsShort = isShort,
            BestQuality = bestText,
            VideoCodecs = codecs,
            ManualCaptions = manual,
            HasAutoCaptions = hasAuto,
            Chapters = chapters,
            Heatmap = heat,
            Peaks = FindPeaks(heat, duration),
            ThumbnailUrl = thumbs.FirstOrDefault(u => !u.Contains(".webp", StringComparison.OrdinalIgnoreCase)) ?? "",
            ThumbnailCandidates = thumbs,
            RawJson = json,
        };
    }

    public static List<StudyComment> ParseComments(JsonElement cm)
    {
        var comments = new List<StudyComment>();
        if (cm.ValueKind != JsonValueKind.Array) return comments;
        foreach (var c in cm.EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Object || (Str(c, "parent") ?? "root") != "root") continue;
            comments.Add(new StudyComment
            {
                Author = Str(c, "author") ?? "",
                Text = (Str(c, "text") ?? "").Trim(),
                Likes = Long(c, "like_count"),
                IsPinned = Bool(c, "is_pinned"),
                IsHearted = Bool(c, "is_favorited"),
                ByUploader = Bool(c, "author_is_uploader"),
                When = Str(c, "_time_text") ?? "",
            });
        }
        return comments.OrderByDescending(c => c.IsPinned).ThenByDescending(c => c.Likes ?? 0).Take(100).ToList();
    }

    /// <summary>
    /// The three highest local maxima of the "most replayed" curve, ignoring the first few percent
    /// (the start of every video is always high) and keeping peaks apart from each other.
    /// </summary>
    private static List<ReplayPeak> FindPeaks(List<(double Start, double End, double Value)> heat, double? duration)
    {
        if (heat.Count < 5) return new();
        var total = duration ?? heat[^1].End;
        var skip = total * 0.04;
        var gap = Math.Max(total * 0.08, 3);
        var candidates = new List<ReplayPeak>();
        for (int i = 1; i < heat.Count - 1; i++)
        {
            var (s, _, v) = heat[i];
            if (s < skip) continue;
            if (v >= heat[i - 1].Value && v >= heat[i + 1].Value) candidates.Add(new ReplayPeak(s, v));
        }
        if (heat[^1].Value >= heat[^2].Value && heat[^1].Start >= skip) candidates.Add(new ReplayPeak(heat[^1].Start, heat[^1].Value));
        var picked = new List<ReplayPeak>();
        foreach (var c in candidates.OrderByDescending(c => c.Value))
        {
            if (picked.All(p => Math.Abs(p.Start - c.Start) >= gap)) picked.Add(c);
            if (picked.Count == 3) break;
        }
        return picked.OrderBy(p => p.Start).ToList();
    }

    private static string? CodecFamily(string vcodec)
    {
        var v = vcodec.ToLowerInvariant();
        if (v.StartsWith("avc") || v.StartsWith("h264")) return "H.264";
        if (v.StartsWith("vp09") || v.StartsWith("vp9")) return "VP9";
        if (v.StartsWith("av01")) return "AV1";
        if (v.StartsWith("hev") || v.StartsWith("hvc") || v.StartsWith("h265")) return "H.265";
        return null;
    }

    public static ChannelReport ParseChannel(string json, string requestedUrl, ChannelTab tab)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var pageUrl = Str(root, "webpage_url") ?? requestedUrl;
        var isPlaylist = !ChannelUrls.IsChannel(pageUrl);
        var youtube = UrlTools.IsYouTube(pageUrl);

        // Channel avatar: yt-dlp lists it as "avatar_uncropped"; fall back to any square thumbnail.
        string? avatar = null;
        if (root.TryGetProperty("thumbnails", out var th) && th.ValueKind == JsonValueKind.Array)
        {
            var list = th.EnumerateArray().ToList();
            avatar = list.Where(t => Str(t, "id") == "avatar_uncropped").Select(t => Str(t, "url")).FirstOrDefault()
                     ?? list.Where(t => Num(t, "width") is double w && Num(t, "height") is double h && Math.Abs(w - h) < 1)
                            .OrderByDescending(t => Num(t, "width")).Select(t => Str(t, "url")).FirstOrDefault();
        }

        var name = Str(root, "channel") ?? Str(root, "uploader") ?? Str(root, "title") ?? "";
        var report = new ChannelReport
        {
            Name = isPlaylist ? Str(root, "title") ?? name : name,
            Handle = Str(root, "uploader_id") is string up && up.StartsWith('@') ? up : "",
            Url = pageUrl,
            ChannelUrl = Str(root, "uploader_url") ?? Str(root, "channel_url") ?? pageUrl,
            Description = Str(root, "description") ?? "",
            Keywords = StrList(root, "tags"),
            Subscribers = Long(root, "channel_follower_count"),
            Verified = Bool(root, "channel_is_verified"),
            IsPlaylist = isPlaylist,
            TabName = isPlaylist ? "Playlist" : ChannelUrls.TabLabel(tab),
            AvatarUrl = avatar,
        };

        int index = 0;
        if (root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in entries.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) continue;
                var id = Str(e, "id") ?? "";
                var url = Str(e, "url") ?? Str(e, "webpage_url");
                if ((url == null || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) && youtube && id.Length == 11)
                    url = "https://www.youtube.com/watch?v=" + id;
                if (url == null) continue;
                var title = Str(e, "title") ?? "";
                if (title.StartsWith("[Private", StringComparison.OrdinalIgnoreCase) || title.StartsWith("[Deleted", StringComparison.OrdinalIgnoreCase)) continue;

                DateTime? published = null;
                if (Num(e, "timestamp") is double ts) published = DateTimeOffset.FromUnixTimeSeconds((long)ts).LocalDateTime.Date;
                else if (Str(e, "upload_date") is { Length: 8 } ud &&
                         DateTime.TryParseExact(ud, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) published = d;

                report.Videos.Add(new ChannelVideo
                {
                    Index = ++index,
                    Id = id,
                    Url = url,
                    Title = title.Length > 0 ? title : $"Untitled ({id})",
                    Published = published,
                    Views = Long(e, "view_count"),
                    Duration = Num(e, "duration"),
                    ThumbnailUrl = youtube && id.Length == 11 ? $"https://i.ytimg.com/vi/{id}/mqdefault.jpg" : null,
                });
            }
        }
        ChannelStats.Compute(report);
        return report;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static long? Long(JsonElement e, string name) => Num(e, name) is double d ? (long)d : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static List<string> StrList(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : new();
}

public static class ChannelStats
{
    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","a","an","and","or","but","of","to","in","on","for","with","at","by","from","is","are","was","were","be","this",
        "that","it","its","my","your","our","you","we","i","me","how","what","why","when","who","vs","not","no","do","does",
        "did","so","as","than","then","just","about","into","out","up","all","new","can","get","got","will","im","i'm","it's",
        "&","-","|","–","—","ft","feat",
    };

    public static void Compute(ChannelReport r)
    {
        var withViews = r.Videos.Where(v => v.Views is long).Select(v => (double)v.Views!.Value).OrderBy(x => x).ToList();
        if (withViews.Count > 0)
        {
            var n = withViews.Count;
            r.MedianViews = n % 2 == 1 ? withViews[n / 2] : (withViews[n / 2 - 1] + withViews[n / 2]) / 2;
            r.AverageViews = withViews.Average();
            r.TotalViews = (long)withViews.Sum();
            if (r.MedianViews > 0)
                foreach (var v in r.Videos)
                    v.Outlier = v.Views is long views ? views / r.MedianViews : null;
        }

        var now = DateTime.Now;
        var dated = r.Videos.Where(v => v.Published != null).Select(v => v.Published!.Value).OrderByDescending(d => d).ToList();
        r.UploadsLast30Days = dated.Count(d => (now - d).TotalDays <= 30);
        r.UploadsLast90Days = dated.Count(d => (now - d).TotalDays <= 90);
        var recent = dated.Take(30).ToList();
        if (recent.Count >= 2) r.AverageGapDays = (recent[0] - recent[^1]).TotalDays / (recent.Count - 1);

        var durations = r.Videos.Where(v => v.Duration is > 0).Select(v => v.Duration!.Value).ToList();
        if (durations.Count > 0) r.AverageDuration = durations.Average();

        // Words that show up most in the titles of the top quarter by outlier score.
        var top = r.Videos.Where(v => v.Outlier != null).OrderByDescending(v => v.Outlier).Take(Math.Max(3, r.Videos.Count / 4)).ToList();
        if (top.Count >= 3)
        {
            r.TopTitleWords = top
                .SelectMany(v => Regex.Split(v.Title.ToLowerInvariant(), @"[^\p{L}\p{N}']+").Where(w => w.Length >= 3 && !Stop.Contains(w)).Distinct())
                .GroupBy(w => w).Where(g => g.Count() >= 2)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                .Take(10).Select(g => $"{g.Key} ({g.Count()})").ToList();
        }
    }
}

public static class Transcript
{
    private static readonly Regex Tag = new(@"<[^>]+>|\{\\[^}]*\}", RegexOptions.Compiled);

    /// <summary>
    /// Turns .srt into readable text: one paragraph roughly every 30 seconds with a timestamp.
    /// YouTube's automatic captions repeat each line as it scrolls; repeats are dropped.
    /// </summary>
    public static string FromSrt(string srt)
    {
        var blocks = Regex.Split(srt.Replace("\r\n", "\n").Trim(), @"\n\s*\n");
        var sb = new StringBuilder();
        var recent = new Queue<string>();
        double paraStart = -1;
        var para = new StringBuilder();

        void Flush()
        {
            if (para.Length == 0) return;
            sb.Append('[').Append(Fmt.Duration(paraStart) is { Length: > 0 } t ? t : "0:00").Append("] ")
              .AppendLine(para.ToString().Trim()).AppendLine();
            para.Clear();
        }

        foreach (var block in blocks)
        {
            var lines = block.Split('\n');
            var timeLine = lines.FirstOrDefault(l => l.Contains("-->"));
            if (timeLine == null) continue;
            var start = ParseTime(timeLine.Split("-->")[0].Trim());
            var textLines = lines.SkipWhile(l => !l.Contains("-->")).Skip(1)
                .Select(l => System.Net.WebUtility.HtmlDecode(Tag.Replace(l, "")).Trim())
                .Where(l => l.Length > 0);
            foreach (var line in textLines)
            {
                if (recent.Contains(line)) continue;
                recent.Enqueue(line);
                if (recent.Count > 3) recent.Dequeue();
                if (paraStart < 0) paraStart = start;
                if (start - paraStart >= 30 && para.Length > 0) { Flush(); paraStart = start; }
                para.Append(line).Append(' ');
            }
        }
        Flush();
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    private static double ParseTime(string t)
    {
        t = t.Replace(',', '.');
        return TimeSpan.TryParse(t, CultureInfo.InvariantCulture, out var ts) ? ts.TotalSeconds : 0;
    }
}

public static class Reports
{
    public static string VideoMarkdown(VideoReport v)
    {
        var sb = new StringBuilder();
        string N(long? n) => n is long x ? x.ToString("N0", CultureInfo.CurrentCulture) : "—";
        sb.AppendLine($"# {v.Title}").AppendLine();
        sb.AppendLine($"- Link: {v.Url}");
        sb.AppendLine($"- Channel: {v.Channel} {v.Handle} ({N(v.Subscribers)} subscribers){(v.Verified ? ", verified" : "")}");
        if (v.Collaborators.Count > 0) sb.AppendLine($"- Collab with: {string.Join(", ", v.Collaborators)}");
        if (v.Published is DateTime p) sb.AppendLine($"- Published: {p.ToString(v.PublishedHasTime ? "d MMM yyyy, HH:mm" : "d MMM yyyy", CultureInfo.CurrentCulture)} ({Fmt.Ago(p)})");
        sb.AppendLine($"- Type: {(v.IsShort ? "Short" : "Video")}, {Fmt.Duration(v.Duration)}");
        sb.AppendLine($"- Report made: {DateTime.Now:d MMM yyyy, HH:mm}").AppendLine();

        sb.AppendLine("## Numbers").AppendLine();
        sb.AppendLine("| Metric | Value |").AppendLine("|---|---|");
        sb.AppendLine($"| Views | {N(v.Views)} |");
        sb.AppendLine($"| Likes | {N(v.Likes)} |");
        sb.AppendLine($"| Comments | {N(v.CommentCount)} |");
        sb.AppendLine($"| Views per day | {(v.ViewsPerDay is double d ? N((long)d) : "—")} |");
        sb.AppendLine($"| Like rate (likes ÷ views) | {Fmt.Percent(v.LikeRate)} |");
        sb.AppendLine($"| Comment rate | {Fmt.Percent(v.CommentRate)} |");
        sb.AppendLine($"| Engagement ((likes + comments) ÷ views) | {Fmt.Percent(v.Engagement)} |");
        sb.AppendLine($"| Views ÷ subscribers | {(v.ViewsPerSubscriber is double vs ? vs.ToString("0.00", CultureInfo.CurrentCulture) + "×" : "—")} |");
        sb.AppendLine($"| Best quality | {v.BestQuality} |").AppendLine();

        sb.AppendLine("## Packaging").AppendLine();
        sb.AppendLine($"- Title length: {v.Title.Length} characters");
        sb.AppendLine($"- Category: {string.Join(", ", v.Categories)}");
        sb.AppendLine($"- Language: {(v.Language.Length > 0 ? v.Language : "not set")}");
        sb.AppendLine($"- Tags ({v.Tags.Count}, {v.TagCharacters}/500 characters): {string.Join(", ", v.Tags)}");
        sb.AppendLine($"- Hashtags: {string.Join(" ", v.Hashtags)}");
        sb.AppendLine($"- Captions: {(v.ManualCaptions.Count > 0 ? "creator's own (" + string.Join(", ", v.ManualCaptions) + ")" : "none from the creator")}{(v.HasAutoCaptions ? "; automatic captions available" : "")}");
        sb.AppendLine();

        if (v.Peaks.Count > 0)
        {
            sb.AppendLine("## Most replayed moments").AppendLine();
            foreach (var pk in v.Peaks) sb.AppendLine($"- {pk.StartText} (replay level {pk.Value:P0})");
            sb.AppendLine();
        }
        if (v.Chapters.Count > 0)
        {
            sb.AppendLine("## Chapters").AppendLine();
            foreach (var c in v.Chapters) sb.AppendLine($"- {c.StartText} {c.Title}");
            sb.AppendLine();
        }
        sb.AppendLine("## Description").AppendLine().AppendLine("```").AppendLine(v.Description).AppendLine("```").AppendLine();
        if (v.Links.Count > 0)
        {
            sb.AppendLine("## Links in the description").AppendLine();
            foreach (var l in v.Links) sb.AppendLine("- " + l);
            sb.AppendLine();
        }
        if (v.Comments.Count > 0)
        {
            sb.AppendLine($"## Top comments ({v.Comments.Count})").AppendLine();
            foreach (var c in v.Comments)
                sb.AppendLine($"- **{c.Author}** ({c.Meta}): {c.Text.Replace("\n", " ")}");
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
