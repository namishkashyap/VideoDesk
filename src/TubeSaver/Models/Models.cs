namespace TubeSaver;

public enum DownloadKind { Video, Audio }
public enum VideoQuality { Best, P2160, P1440, P1080, P720, P480, P360 }
public enum AudioFormat { Mp3, M4a }
public enum JobState { Queued, Running, Completed, Failed, Canceled }

public sealed record Choice<T>(T Value, string Label);

public sealed record DownloadOptions(
    DownloadKind Kind,
    VideoQuality Quality,
    AudioFormat AudioFormat,
    bool Subtitles,
    bool EmbedThumbnail,
    bool EmbedMetadata)
{
    /// <summary>The cap on the video's shorter side, so a vertical Short at "1080p" is 1080x1920, not 608x1080.</summary>
    public static int? MaxHeight(VideoQuality q) => q switch
    {
        VideoQuality.P2160 => 2160,
        VideoQuality.P1440 => 1440,
        VideoQuality.P1080 => 1080,
        VideoQuality.P720 => 720,
        VideoQuality.P480 => 480,
        VideoQuality.P360 => 360,
        _ => null,
    };

    public static string QualityLabel(VideoQuality q) => q switch
    {
        VideoQuality.P2160 => "4K (2160p)",
        VideoQuality.P1440 => "1440p",
        VideoQuality.P1080 => "1080p",
        VideoQuality.P720 => "720p",
        VideoQuality.P480 => "480p",
        VideoQuality.P360 => "360p",
        _ => "Best",
    };

    public static string AudioLabel(AudioFormat f) => f == AudioFormat.Mp3 ? "MP3 · 192 kbps" : "M4A (original AAC)";

    /// <summary>Longer names for the quality picker ("1080p · Full HD").</summary>
    public static string QualityChoiceLabel(VideoQuality q) => q switch
    {
        VideoQuality.P2160 => "2160p · 4K Ultra HD",
        VideoQuality.P1440 => "1440p · Quad HD",
        VideoQuality.P1080 => "1080p · Full HD",
        VideoQuality.P720 => "720p · HD",
        VideoQuality.P480 => "480p · Standard",
        VideoQuality.P360 => "360p · Small",
        _ => "Best available",
    };

    public static IReadOnlyList<Choice<VideoQuality>> QualityChoices { get; } =
        Enum.GetValues<VideoQuality>().Select(q => new Choice<VideoQuality>(q, QualityChoiceLabel(q))).ToList();

    public static IReadOnlyList<Choice<AudioFormat>> AudioChoices { get; } =
        Enum.GetValues<AudioFormat>().Select(f => new Choice<AudioFormat>(f, AudioLabel(f))).ToList();

    public string Label => Kind == DownloadKind.Video
        ? $"MP4 · {QualityLabel(Quality)}"
        : AudioFormat == AudioFormat.Mp3 ? "MP3 · 192 kbps" : "M4A";
}

/// <summary>Result of fetching a link: a single video, or a playlist with entries.</summary>
public sealed class MediaInfo
{
    public string Url { get; init; } = "";
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Channel { get; init; } = "";
    public double? DurationSeconds { get; init; }
    public string? ThumbnailUrl { get; set; }
    /// <summary>Best resolution offered, measured on the shorter side (2160 = 4K, also for vertical video).</summary>
    public int? MaxHeight { get; init; }
    public double? MaxFps { get; init; }
    public bool HasHdr { get; init; }
    public bool IsPlaylist { get; init; }
    public List<PlaylistEntry> Entries { get; } = new();

    /// <summary>Spoken language code, when YouTube knows it.</summary>
    public string? Language { get; init; }
    public List<CaptionTrack> Captions { get; init; } = new();
    /// <summary>Sizes of the offered formats, for the "About 148 MB" estimate.</summary>
    public List<FormatSize> Formats { get; init; } = new();
    /// <summary>yt-dlp's JSON for a single video, so transcripts can be fetched without re-reading the page.</summary>
    public string? RawJson { get; set; }

    public string DurationText => Fmt.Duration(DurationSeconds);

    /// <summary>Rough size of a download with these options, or null when YouTube didn't say.</summary>
    public long? EstimateSize(DownloadKind kind, VideoQuality quality, AudioFormat audio)
    {
        long? BestAudio() => Formats.Where(f => f.IsAudioOnly && f.ACodec.StartsWith("mp4a")).Select(f => f.Bytes).Max()
                             ?? Formats.Where(f => f.IsAudioOnly).Select(f => f.Bytes).Max();
        if (kind == DownloadKind.Audio)
            return audio == AudioFormat.Mp3
                ? DurationSeconds is double d ? (long)(d * 192_000 / 8) : null
                : BestAudio();

        var cap = DownloadOptions.MaxHeight(quality) ?? int.MaxValue;
        var video = Formats.Where(f => f.IsVideoOnly && f.Height is int h && h <= cap).ToList();
        if (video.Count == 0)
            return Formats.Where(f => f.HasBoth && (f.Height ?? 0) <= cap).OrderByDescending(f => f.Height).Select(f => f.Bytes).FirstOrDefault();
        var top = video.Max(f => f.Height);
        var atTop = video.Where(f => f.Height == top).ToList();
        // Matches the download's sort: H.264 preferred when it exists at that resolution.
        var pick = atTop.Where(f => f.VCodec.StartsWith("avc")).Select(f => f.Bytes).Max() ?? atTop.Select(f => f.Bytes).Max();
        return pick is long v ? v + (BestAudio() ?? 0) : null;
    }
}

public sealed record FormatSize(int? Height, string VCodec, string ACodec, long? Bytes)
{
    public bool IsVideoOnly => VCodec != "none" && ACodec == "none";
    public bool IsAudioOnly => VCodec == "none" && ACodec != "none";
    public bool HasBoth => VCodec != "none" && ACodec != "none";
}

public sealed class PlaylistEntry : ObservableObject
{
    public int Index { get; init; }
    public string Id { get; init; } = "";
    public string Url { get; init; } = "";
    public string Title { get; init; } = "";
    public string Channel { get; init; } = "";
    public double? DurationSeconds { get; init; }
    public string? ThumbnailUrl { get; init; }
    public bool IsAvailable { get; init; } = true;

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Channel)) parts.Add(Channel);
            var d = Fmt.Duration(DurationSeconds);
            if (d.Length > 0) parts.Add(d);
            if (!IsAvailable) parts.Add("unavailable");
            return string.Join(" · ", parts);
        }
    }

    private bool _isSelected = true;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    private ImageSource? _thumbnail;
    private bool _thumbnailRequested;

    /// <summary>Loaded lazily, so a virtualized list only downloads thumbnails it actually shows.</summary>
    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbnailRequested && ThumbnailUrl != null)
            {
                _thumbnailRequested = true;
                _ = LoadThumbnailAsync();
            }
            return _thumbnail;
        }
    }

    private async Task LoadThumbnailAsync()
    {
        var img = await Thumbnails.LoadAsync(ThumbnailUrl, 160);
        if (img != null) { _thumbnail = img; OnPropertyChanged(nameof(Thumbnail)); }
    }
}

public sealed class AppSettings
{
    public string? DownloadFolder { get; set; }
    public DownloadKind DefaultKind { get; set; } = DownloadKind.Video;
    public VideoQuality DefaultQuality { get; set; } = VideoQuality.Best;
    public AudioFormat DefaultAudioFormat { get; set; } = AudioFormat.Mp3;
    public bool Subtitles { get; set; }
    public bool EmbedThumbnail { get; set; } = true;
    public bool EmbedMetadata { get; set; } = true;
    public int MaxConcurrentDownloads { get; set; } = 2;
    public string Theme { get; set; } = "System";
    public string UpdateChannel { get; set; } = "stable";
    public bool NoticeAccepted { get; set; }
}

public sealed class HistoryItem : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Url { get; set; } = "";
    public string? VideoId { get; set; }
    public string? ThumbnailPath { get; set; }
    public string FileType { get; set; } = "";
    public bool IsAudio { get; set; }
    public long SizeBytes { get; set; }
    public DateTime DownloadedAt { get; set; } = DateTime.Now;
    public string FilePath { get; set; } = "";

    [JsonIgnore] public string SizeText => Fmt.Bytes(SizeBytes);
    [JsonIgnore] public string DateText => DownloadedAt.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture);
    [JsonIgnore] public string Details => string.Join(" · ", new[] { FileType, SizeText, DateText }.Where(s => !string.IsNullOrWhiteSpace(s)));
    [JsonIgnore] public bool FileExists => File.Exists(FilePath);

    private ImageSource? _thumbnail;
    private bool _thumbnailLoaded;

    [JsonIgnore]
    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbnailLoaded) { _thumbnailLoaded = true; _thumbnail = Thumbnails.FromFile(ThumbnailPath); }
            return _thumbnail;
        }
    }

    public void RefreshFileState() => OnPropertyChanged(nameof(FileExists));
}

public sealed class YtDlpException : Exception
{
    public string Details { get; }
    public YtDlpException(string message, string details = "") : base(message) => Details = details;
}

public sealed record ProcessOutput(int ExitCode, string StdOut, string StdErr);

public sealed record UpdateResult(string? Before, string? After, bool Success, string Output);
