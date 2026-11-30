namespace TubeSaver;

/// <summary>
/// Headless end-to-end check that drives the same services the UI uses:
///   VideoDesk.exe --selftest [url] [--audio] [--m4a] [--subs] [--fetch-only] [--quality 720]
/// Writes its report to data\selftest.log. Exit code 0 = passed.
/// </summary>
public static class SelfTest
{
    public static async Task<int> RunAsync(AppServices s, string[] args)
    {
        var logPath = Path.Combine(AppPaths.DataDir, "selftest.log");
        var report = new StringBuilder();
        void W(string line)
        {
            report.AppendLine(line);
            File.WriteAllText(logPath, report.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        try
        {
            var url = args.FirstOrDefault(a => !a.StartsWith("--") && !int.TryParse(a, out _)) ?? "https://www.youtube.com/watch?v=jNQXAC9IVRw";
            var audio = args.Contains("--audio") || args.Contains("--m4a");
            var qIndex = Array.IndexOf(args, "--quality");
            var quality = qIndex >= 0 && qIndex + 1 < args.Length ? args[qIndex + 1] switch
            {
                "2160" => VideoQuality.P2160, "1440" => VideoQuality.P1440, "1080" => VideoQuality.P1080, "720" => VideoQuality.P720, "480" => VideoQuality.P480,
                "360" => VideoQuality.P360, _ => VideoQuality.Best,
            } : VideoQuality.P360;

            W($"VideoDesk self-test {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            W($"App folder : {AppPaths.BaseDir}");
            W($"TEMP       : {Environment.GetEnvironmentVariable("TEMP")}");
            if (!s.YtDlp.IsInstalled)
            {
                W("yt-dlp missing, installing…");
                await s.YtDlp.InstallAsync(null, CancellationToken.None);
            }
            var lnkIndex = Array.IndexOf(args, "--shortcut-target");
            if (lnkIndex >= 0 && lnkIndex + 1 < args.Length)
            {
                W($"SHORTCUT {args[lnkIndex + 1]} → {Uninstaller.ShortcutTarget(args[lnkIndex + 1]) ?? "(none)"}");
                return 0;
            }

            if (args.Contains("--install-tools"))
            {
                if (!ToolInstaller.HasFfmpeg)
                {
                    var sw0 = Stopwatch.StartNew();
                    W("ffmpeg missing, installing…");
                    await s.Tools.InstallFfmpegAsync(null, CancellationToken.None);
                    W($"  ffmpeg installed in {sw0.Elapsed.TotalSeconds:0}s");
                }
                if (!ToolInstaller.HasDeno)
                {
                    var sw0 = Stopwatch.StartNew();
                    W("deno missing, installing…");
                    await s.Tools.InstallDenoAsync(null, CancellationToken.None);
                    W($"  deno installed in {sw0.Elapsed.TotalSeconds:0}s");
                }
            }
            W($"Installed  : {(AppPaths.IsInstalledCopy ? "yes (Setup)" : "no (portable)")}");
            W($"Downloads  : {s.Settings.DownloadFolder}");
            W($"yt-dlp     : {await s.YtDlp.GetVersionAsync()}  ({AppPaths.YtDlpExe})");
            W($"ffmpeg     : {AppPaths.FindFfmpeg() ?? "NOT FOUND"}");
            W($"deno       : {AppPaths.FindDeno() ?? "not found"}");

            if (args.Contains("--update-only"))
            {
                var r = await Task.Run(() => s.YtDlp.UpdateAsync(s.Settings.Current.UpdateChannel));
                W($"UPDATE {(r.Success ? "OK" : "FAILED")}: {r.Before} → {r.After}");
                W("  " + r.Output.Replace("\n", "\n  "));
                return r.Success ? 0 : 4;
            }

            if (args.Contains("--study")) return await StudyAsync(s, url, args, W);

            var normalized = UrlTools.Normalize(url);
            if (normalized == null) { W("FAIL: invalid URL " + url); return 3; }

            var sw = Stopwatch.StartNew();
            var info = await Task.Run(() => s.YtDlp.FetchAsync(normalized, CancellationToken.None));
            W($"FETCH OK in {sw.Elapsed.TotalSeconds:0.0}s");
            W($"  playlist : {info.IsPlaylist} ({info.Entries.Count} entries)");
            W($"  title    : {info.Title}");
            W($"  channel  : {info.Channel}");
            W($"  duration : {info.DurationText}");
            W($"  max res  : {info.MaxHeight}");
            W($"  thumbnail: {info.ThumbnailUrl}");
            foreach (var e in info.Entries.Take(5)) W($"    #{e.Index} {e.Title} [{e.Subtitle}] {e.Url}");

            var thumb = await Thumbnails.LoadAsync(info.ThumbnailUrl, 320);
            W($"  thumb img: {(thumb != null ? $"{thumb.PixelWidth}x{thumb.PixelHeight} decoded" : "NOT DECODED")}");

            if (args.Contains("--fetch-only")) { W("PASS (fetch only)"); return 0; }

            var target = info.IsPlaylist
                ? info.Entries.FirstOrDefault(e => e.IsAvailable) is { } first
                    ? (first.Url, first.Title, first.Channel, (string?)first.Id, first.ThumbnailUrl, first.DurationSeconds)
                    : throw new InvalidOperationException("playlist has no available entries")
                : (info.Url, info.Title, info.Channel, (string?)info.Id, info.ThumbnailUrl, info.DurationSeconds);

            var options = new DownloadOptions(
                audio ? DownloadKind.Audio : DownloadKind.Video, quality,
                args.Contains("--m4a") ? AudioFormat.M4a : AudioFormat.Mp3,
                Subtitles: args.Contains("--subs"), EmbedThumbnail: true, EmbedMetadata: true);
            W($"DOWNLOAD {options.Label}: {target.Item2}");

            var historyBefore = s.History.Items.Count;
            var done = new TaskCompletionSource<DownloadJob>(TaskCreationOptions.RunContinuationsAsynchronously);
            sw.Restart();
            var job = s.Downloads.Enqueue(target.Item1, target.Item2, target.Item3, target.Item4, target.Item5, target.Item6, options);
            var lastStatus = "";
            job.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(DownloadJob.StatusText) && job.StatusText != lastStatus)
                {
                    lastStatus = job.StatusText;
                    W($"  [{sw.Elapsed.TotalSeconds,5:0.0}s] {job.StatusText} {job.DetailText}");
                }
                if (e.PropertyName == nameof(DownloadJob.State) && job.IsFinished) done.TrySetResult(job);
            };

            var finished = await done.Task.WaitAsync(TimeSpan.FromMinutes(15));
            W($"  [{sw.Elapsed.TotalSeconds,5:0.0}s] state={finished.State}");
            if (finished.State != JobState.Completed)
            {
                W("FAIL: " + finished.ErrorMessage);
                return 2;
            }
            W($"  file     : {finished.FilePath}");
            W($"  size     : {Fmt.Bytes(finished.SizeBytes)}");
            var latest = s.History.Items.FirstOrDefault();
            W($"  history  : {historyBefore} → {s.History.Items.Count} (latest: {latest?.Title}, {latest?.FileType}, thumb={latest?.ThumbnailPath ?? "none"})");
            W($"  job temp cleaned: {!Directory.Exists(finished.TempDir)}");
            W("PASS");
            return 0;
        }
        catch (Exception ex)
        {
            W("FAIL with exception: " + (ex is YtDlpException y ? y.Message + "\n" + y.Details : ex.ToString()));
            return 1;
        }
    }

    /// <summary>VideoDesk.exe --selftest &lt;url&gt; --study [--comments] [--shorts] [--limit N] [--save]</summary>
    private static async Task<int> StudyAsync(AppServices s, string url, string[] args, Action<string> W)
    {
        var normalized = ChannelUrls.Normalize(url);
        if (normalized == null) { W("FAIL: invalid URL " + url); return 3; }
        var save = args.Contains("--save");
        var sw = Stopwatch.StartNew();
        if (UrlTools.IsSingleVideo(normalized))
        {
            var v = await Task.Run(() => s.Study.FetchVideoAsync(normalized, CancellationToken.None));
            W($"STUDY VIDEO OK in {sw.Elapsed.TotalSeconds:0.0}s");
            if (args.Contains("--comments"))
            {
                sw.Restart();
                v.Comments = await Task.Run(() => s.Study.FetchCommentsAsync(normalized, CancellationToken.None));
                W($"  comments fetched in {sw.Elapsed.TotalSeconds:0.0}s");
            }
            W($"  title     : {v.Title} ({v.Title.Length} chars)");
            W($"  channel   : {v.Channel} {v.Handle} subs={v.Subscribers} verified={v.Verified}");
            W($"  published : {v.Published} (time={v.PublishedHasTime})  short={v.IsShort}  duration={v.DurationText}");
            W($"  views={v.Views} likes={v.Likes} comments={v.CommentCount} vpd={v.ViewsPerDay:0} eng={Fmt.Percent(v.Engagement)} v/sub={v.ViewsPerSubscriber:0.00}");
            W($"  quality   : {v.BestQuality} | {string.Join(" · ", v.VideoCodecs)}");
            W($"  tags      : {v.Tags.Count} ({v.TagCharacters} chars) {string.Join(", ", v.Tags.Take(8))}");
            W($"  hashtags  : {string.Join(" ", v.Hashtags)}   links: {v.Links.Count}   category: {string.Join(",", v.Categories)}  lang: {v.Language}");
            W($"  captions  : manual=[{string.Join(",", v.ManualCaptions)}] auto={v.HasAutoCaptions}");
            W($"  chapters  : {v.Chapters.Count}  {string.Join(" | ", v.Chapters.Take(5).Select(c => c.StartText + " " + c.Title))}");
            W($"  heatmap   : {v.Heatmap.Count} points; peaks {string.Join(", ", v.Peaks.Select(p => $"{p.StartText} ({p.Value:P0})"))}");
            W($"  comments  : {v.Comments.Count}  first: {v.Comments.FirstOrDefault()?.Author} [{v.Comments.FirstOrDefault()?.Meta}] {v.Comments.FirstOrDefault()?.Text.Split('\n')[0]}");
            W($"  thumbnail : {v.ThumbnailUrl}");
            if (save)
            {
                W("  report    : " + await s.Study.SaveVideoReportAsync(v));
                W("  thumb file: " + await s.Study.SaveThumbnailAsync(v, CancellationToken.None));
                try { W("  transcript: " + await s.Study.SaveTranscriptAsync(v, CancellationToken.None)); }
                catch (YtDlpException ex) { W("  transcript: not saved - " + ex.Message); }
            }
        }
        else
        {
            var li = Array.IndexOf(args, "--limit");
            var limit = li >= 0 && li + 1 < args.Length && int.TryParse(args[li + 1], out var n) ? n : 30;
            var tab = args.Contains("--shorts") ? ChannelTab.Shorts : args.Contains("--live") ? ChannelTab.Live : ChannelTab.Videos;
            W($"  target    : {ChannelUrls.ForTab(normalized, tab)}");
            var c = await Task.Run(() => s.Study.FetchChannelAsync(normalized, tab, limit, CancellationToken.None));
            W($"STUDY CHANNEL OK in {sw.Elapsed.TotalSeconds:0.0}s");
            W($"  name      : {c.Name} {c.Handle} subs={c.Subscribers} verified={c.Verified} playlist={c.IsPlaylist} tab={c.TabName}");
            W($"  avatar    : {c.AvatarUrl}");
            W($"  keywords  : {string.Join(", ", c.Keywords)}");
            W($"  videos={c.Videos.Count} median={c.MedianViews:0} avg={c.AverageViews:0} total={c.TotalViews} last30={c.UploadsLast30Days} last90={c.UploadsLast90Days} gap={c.AverageGapDays:0.0}d avgLen={Fmt.Duration(c.AverageDuration)}");
            W($"  top words : {string.Join(", ", c.TopTitleWords)}");
            foreach (var v in c.Videos.OrderByDescending(v => v.Outlier ?? -1).Take(5))
                W($"    {v.OutlierText,6} {v.ViewsText,6} {v.PublishedText,12} {v.DurationText,8}  {v.Title}");
            if (save) W("  csv       : " + await s.Study.ExportChannelCsvAsync(c));
        }
        W("PASS (study)");
        return 0;
    }
}
