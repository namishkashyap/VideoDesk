using System.Net.NetworkInformation;
using System.Windows.Threading;

namespace TubeSaver;

/// <summary>
/// Download queue. Public members are called from the UI thread; each yt-dlp process runs on a
/// background thread and posts its progress back through the dispatcher.
/// </summary>
public sealed class DownloadManager
{
    private readonly YtDlpService _ytDlp;
    private readonly SettingsService _settings;
    private readonly HistoryService _history;
    private readonly Dispatcher _ui;

    public DownloadManager(YtDlpService ytDlp, SettingsService settings, HistoryService history)
    {
        _ytDlp = ytDlp;
        _settings = settings;
        _history = history;
        _ui = Application.Current.Dispatcher;
    }

    public ObservableCollection<DownloadJob> Jobs { get; } = new();

    /// <summary>Raised on the UI thread whenever a job changes state.</summary>
    public event Action? Changed;

    public int ActiveCount => Jobs.Count(j => j.CanCancel);

    public DownloadJob Enqueue(string url, string title, string channel, string? videoId, string? thumbnailUrl, double? duration, DownloadOptions options)
    {
        var job = new DownloadJob(url, title, channel, videoId, thumbnailUrl, duration, options);
        Jobs.Add(job);
        _ = LoadThumbnailAsync(job);
        Pump();
        Changed?.Invoke();
        return job;
    }

    public void Cancel(DownloadJob job)
    {
        if (job.State == JobState.Queued)
        {
            job.State = JobState.Canceled;
            job.StatusText = "";
            job.DetailText = "";
            Changed?.Invoke();
        }
        else if (job.State == JobState.Running)
        {
            job.StatusText = "Canceling…";
            job.Cts?.Cancel();
        }
    }

    public void Retry(DownloadJob job)
    {
        if (!job.CanRetry) return;
        job.ErrorMessage = null;
        job.Progress = 0;
        job.IsIndeterminate = true;
        job.StatusText = "Waiting in queue…";
        job.DetailText = "";
        job.State = JobState.Queued;
        Pump();
        Changed?.Invoke();
    }

    public void Remove(DownloadJob job)
    {
        if (job.CanCancel) return;
        Jobs.Remove(job);
        ProcessUtil.TryDeleteDir(job.TempDir);
        Changed?.Invoke();
    }

    public void ClearFinished()
    {
        foreach (var job in Jobs.Where(j => j.IsFinished).ToList()) Remove(job);
    }

    public void CancelAll()
    {
        foreach (var job in Jobs.Where(j => j.CanCancel).ToList()) Cancel(job);
    }

    /// <summary>Used when the app exits: stop every process right away.</summary>
    public void KillAll()
    {
        foreach (var job in Jobs.Where(j => j.CanCancel).ToList())
        {
            job.Cts?.Cancel();
            ProcessUtil.KillTree(job.Process);
        }
    }

    private void Pump()
    {
        var max = Math.Clamp(_settings.Current.MaxConcurrentDownloads, 1, 5);
        while (Jobs.Count(j => j.State == JobState.Running) < max)
        {
            var next = Jobs.FirstOrDefault(j => j.State == JobState.Queued);
            if (next == null) break;
            next.State = JobState.Running;
            _ = RunAsync(next);
        }
    }

    private async Task LoadThumbnailAsync(DownloadJob job)
    {
        var img = await Thumbnails.LoadAsync(job.ThumbnailUrl, 240);
        if (img != null) job.Thumbnail = img;
    }

    private async Task RunAsync(DownloadJob job)
    {
        job.Cts = new CancellationTokenSource();
        job.StatusText = "Starting…";
        job.DetailText = "";
        job.IsIndeterminate = true;
        job.Progress = 0;
        Changed?.Invoke();

        Outcome outcome;
        try
        {
            var token = job.Cts.Token;
            outcome = await Task.Run(() => ExecuteAsync(job, token));
        }
        catch (Exception ex)
        {
            Log.Error("Download crashed", ex);
            outcome = Outcome.Fail(ex is YtDlpException y ? y.Message : "Unexpected error: " + ex.Message);
        }

        // Back on the UI thread.
        await ApplyAsync(job, outcome);
        job.Cts.Dispose();
        job.Cts = null;
        Pump();
        Changed?.Invoke();
    }

    private async Task<Outcome> ExecuteAsync(DownloadJob job, CancellationToken ct)
    {
        if (!_ytDlp.IsInstalled)
            return Outcome.Fail("yt-dlp isn't installed yet. Open Settings → Install yt-dlp.");
        if (AppPaths.FindFfmpeg() == null)
            return Outcome.Fail("ffmpeg wasn't found. Put ffmpeg.exe in VideoDesk's tools folder, or install ffmpeg (see Settings → Tools).");
        if (!NetworkInterface.GetIsNetworkAvailable())
            return Outcome.Fail("No internet connection.");

        // Video → <folder>\Video, audio → <folder>\Audio (the desktop version of Movies/ and Music/).
        var outputDir = Path.Combine(_settings.DownloadFolder, job.Options.Kind == DownloadKind.Audio ? "Audio" : "Video");
        try
        {
            Directory.CreateDirectory(outputDir);
            Directory.CreateDirectory(job.TempDir);
        }
        catch (Exception ex)
        {
            return Outcome.Fail($"Couldn't create the download folder ({outputDir}): {ex.Message}");
        }

        var resultFile = Path.Combine(job.TempDir, "result.txt");
        try { File.Delete(resultFile); } catch { }

        var args = YtDlpService.BuildDownloadArgs(_ytDlp.CommonArgs(), job.Options, job.Url, outputDir, job.TempDir, resultFile);
        var psi = _ytDlp.CreateStartInfo(args);
        Log.Info("download: yt-dlp " + string.Join(' ', psi.ArgumentList.Select(YtDlpService.Quote)));

        var errors = new StringBuilder();
        var tracker = new ProgressTracker(job, _ui);
        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) tracker.OnLine(e.Data); };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (errors) errors.AppendLine(e.Data);
            tracker.OnLine(e.Data);
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        job.Process = process;

        var canceled = false;
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            canceled = true;
            ProcessUtil.KillTree(process);
        }
        try { process.WaitForExit(); } catch { } // flush the remaining output events
        job.Process = null;

        if (canceled)
        {
            ProcessUtil.TryDeleteDir(job.TempDir);
            return Outcome.Canceled();
        }

        string? file = null;
        if (File.Exists(resultFile))
            file = File.ReadAllLines(resultFile, Encoding.UTF8).Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && File.Exists(l));

        if (file != null)
        {
            var size = new FileInfo(file).Length;
            ProcessUtil.TryDeleteDir(job.TempDir);
            Log.Info($"Saved {file} ({size} bytes)");
            return Outcome.Ok(file, size);
        }

        string err;
        lock (errors) err = errors.ToString();
        Log.Error($"Download failed (exit {process.ExitCode}) for {job.Url}:\n{err}");
        return Outcome.Fail(ErrorMapper.Friendly(err));
    }

    private async Task ApplyAsync(DownloadJob job, Outcome outcome)
    {
        switch (outcome.Kind)
        {
            case OutcomeKind.Ok:
                job.FilePath = outcome.FilePath;
                job.SizeBytes = outcome.Size;
                job.Progress = 100;
                job.IsIndeterminate = false;
                job.StatusText = "Saved to your downloads folder";
                job.DetailText = $"{Fmt.Bytes(outcome.Size)} · {Path.GetFileName(outcome.FilePath)}";
                try
                {
                    var thumb = await Thumbnails.SaveAsync(job.ThumbnailUrl, job.VideoId ?? job.Id.ToString("N"));
                    _history.Add(new HistoryItem
                    {
                        Title = job.Title,
                        Channel = job.Channel,
                        Url = job.Url,
                        VideoId = job.VideoId,
                        ThumbnailPath = thumb,
                        FileType = job.Options.Label,
                        IsAudio = job.Options.Kind == DownloadKind.Audio,
                        SizeBytes = outcome.Size,
                        FilePath = outcome.FilePath!,
                        DownloadedAt = DateTime.Now,
                    });
                }
                catch (Exception ex) { Log.Error("Couldn't add to history", ex); }
                job.State = JobState.Completed;
                break;

            case OutcomeKind.Canceled:
                job.IsIndeterminate = false;
                job.StatusText = "";
                job.DetailText = "";
                job.State = JobState.Canceled;
                break;

            default:
                job.IsIndeterminate = false;
                job.ErrorMessage = outcome.Error;
                job.StatusText = "";
                job.DetailText = outcome.Error ?? "";
                job.State = JobState.Failed;
                break;
        }
    }

    private enum OutcomeKind { Ok, Failed, Canceled }

    private sealed record Outcome(OutcomeKind Kind, string? FilePath = null, long Size = 0, string? Error = null)
    {
        public static Outcome Ok(string file, long size) => new(OutcomeKind.Ok, file, size);
        public static Outcome Fail(string error) => new(OutcomeKind.Failed, Error: error);
        public static Outcome Canceled() => new(OutcomeKind.Canceled);
    }

    /// <summary>Reads yt-dlp's output lines and turns them into status, percentage, speed and ETA.</summary>
    private sealed class ProgressTracker
    {
        private readonly DownloadJob _job;
        private readonly Dispatcher _ui;
        private int _part;
        private bool _subtitles;
        private string? _lastStatus;
        private DateTime _lastPost = DateTime.MinValue;

        public ProgressTracker(DownloadJob job, Dispatcher ui)
        {
            _job = job;
            _ui = ui;
        }

        public void OnLine(string line)
        {
            if (line.StartsWith("TSPROG|", StringComparison.Ordinal))
            {
                OnProgress(line);
                return;
            }

            string? status = null;
            if (line.StartsWith("[download] Destination:", StringComparison.Ordinal))
            {
                if (IsSubtitleFile(line)) { _subtitles = true; status = "Downloading subtitles…"; }
                else { _subtitles = false; _part++; status = PartLabel(); }
            }
            else if (line.StartsWith("[ThumbnailsConvertor]", StringComparison.Ordinal) || line.StartsWith("[info]", StringComparison.Ordinal)) status = null;
            else if (line.Contains("has already been downloaded", StringComparison.Ordinal)) { _part++; status = "Already downloaded, finishing…"; }
            else if (_part == 0) status = line.StartsWith('[') ? "Preparing…" : null; // extraction, thumbnail prep, etc.
            else if (line.StartsWith("[Merger]", StringComparison.Ordinal)) status = "Merging video and audio…";
            else if (line.StartsWith("[ExtractAudio]", StringComparison.Ordinal)) status = _job.Options.AudioFormat == AudioFormat.Mp3 ? "Converting to MP3…" : "Extracting audio…";
            else if (line.StartsWith("[EmbedSubtitle]", StringComparison.Ordinal) || line.StartsWith("[FFmpegSubtitlesConvertor]", StringComparison.Ordinal)) status = "Adding subtitles…";
            else if (line.StartsWith("[Metadata]", StringComparison.Ordinal)) status = "Adding metadata…";
            else if (line.StartsWith("[EmbedThumbnail]", StringComparison.Ordinal)) status = "Embedding thumbnail…";
            else if (line.StartsWith("[MoveFiles]", StringComparison.Ordinal)) status = "Saving file…";

            if (status == null || status == _lastStatus) return;
            _lastStatus = status;
            var postProcessing = !status.StartsWith("Downloading", StringComparison.Ordinal) && status != "Preparing…";
            _ui.InvokeAsync(() =>
            {
                if (_job.State != JobState.Running || _job.StatusText == "Canceling…") return;
                _job.StatusText = status;
                if (postProcessing) { _job.IsIndeterminate = true; _job.DetailText = ""; }
            });
        }

        private static bool IsSubtitleFile(string line)
        {
            var l = line.TrimEnd().ToLowerInvariant();
            return l.EndsWith(".vtt") || l.EndsWith(".srt") || l.EndsWith(".ttml") || l.EndsWith(".srv3") || l.EndsWith(".json3") || l.EndsWith(".ass");
        }

        private string PartLabel()
        {
            if (_subtitles) return "Downloading subtitles…";
            if (_job.Options.Kind == DownloadKind.Audio) return "Downloading audio…";
            return _part switch { 1 => "Downloading…", 2 => "Downloading audio…", _ => "Downloading…" };
        }

        private void OnProgress(string line)
        {
            // TSPROG|percent|speed|eta|downloaded|total|estimate
            var p = line.Split('|');
            double? pct = null;
            if (p.Length >= 7 && long.TryParse(p[4], out var done))
            {
                long total = long.TryParse(p[5], out var t) ? t : long.TryParse(p[6].Split('.')[0], out var est) ? est : 0;
                if (total > 0) pct = Math.Min(100, done * 100.0 / total);
            }
            if (pct == null && p.Length > 1 &&
                double.TryParse(p[1].Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                pct = parsed;

            var speed = p.Length > 2 ? Clean(p[2]) : "";
            var eta = p.Length > 3 ? Clean(p[3]) : "";

            var now = DateTime.UtcNow;
            if ((now - _lastPost).TotalMilliseconds < 200 && pct < 100) return;
            _lastPost = now;

            var detail = string.Join(" · ", new[]
            {
                pct is double v ? v.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "",
                speed,
                eta.Length > 0 ? "ETA " + eta : "",
            }.Where(s => s.Length > 0));

            var label = _part == 0 && !_subtitles ? "Downloading…" : PartLabel();
            _ui.InvokeAsync(() =>
            {
                if (_job.State != JobState.Running || _job.StatusText == "Canceling…") return;
                _job.StatusText = label;
                if (pct is double value) { _job.IsIndeterminate = false; _job.Progress = value; }
                _job.DetailText = detail;
            });
        }

        private static string Clean(string s)
        {
            s = s.Trim();
            return s is "NA" or "N/A" or "Unknown" or "Unknown B/s" or "None" ? "" : s;
        }
    }
}
