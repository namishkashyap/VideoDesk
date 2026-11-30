namespace TubeSaver;

public enum ChannelTab { Videos, Shorts, Live }

/// <summary>One stat tile on the Study screen.</summary>
public sealed record Metric(string Label, string Value, string Hint = "");

public sealed record Chapter(double Start, string Title)
{
    public string StartText => Fmt.Duration(Start) is { Length: > 0 } t ? t : "0:00";
}

/// <summary>A "most replayed" moment from YouTube's heatmap.</summary>
public sealed record ReplayPeak(double Start, double Value)
{
    public string StartText => Fmt.Duration(Start) is { Length: > 0 } t ? t : "0:00";
}

public sealed class StudyComment
{
    public string Author { get; init; } = "";
    public string Text { get; init; } = "";
    public long? Likes { get; init; }
    public bool IsPinned { get; init; }
    public bool IsHearted { get; init; }
    public bool ByUploader { get; init; }
    public string When { get; init; } = "";

    public string Meta
    {
        get
        {
            var parts = new List<string>();
            if (Likes is long l) parts.Add(Fmt.Count(l) + " likes");
            if (!string.IsNullOrEmpty(When)) parts.Add(When);
            if (IsPinned) parts.Add("pinned");
            if (IsHearted) parts.Add("hearted by creator");
            if (ByUploader) parts.Add("creator");
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>Everything yt-dlp knows about one video, plus the numbers a creator reads off it.</summary>
public sealed class VideoReport
{
    public string Id { get; init; } = "";
    public string Url { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public List<string> Tags { get; init; } = new();
    public List<string> Categories { get; init; } = new();
    public List<string> Hashtags { get; init; } = new();
    public List<string> Links { get; init; } = new();
    public string Channel { get; init; } = "";
    public string ChannelUrl { get; init; } = "";
    public string Handle { get; init; } = "";
    public long? Subscribers { get; init; }
    /// <summary>Co-creators on a collab video (YouTube's "creators" list, minus the channel itself).</summary>
    public List<string> Collaborators { get; init; } = new();
    public bool Verified { get; init; }
    public DateTime? Published { get; init; }
    public bool PublishedHasTime { get; init; }
    public double? Duration { get; init; }
    public long? Views { get; init; }
    public long? Likes { get; init; }
    public long? CommentCount { get; init; }
    public string Language { get; init; } = "";
    public int AgeLimit { get; init; }
    public string Availability { get; init; } = "";
    public string LiveStatus { get; init; } = "";
    public string Location { get; init; } = "";
    public bool IsShort { get; init; }
    public string BestQuality { get; init; } = "";
    public List<string> VideoCodecs { get; init; } = new();
    public List<string> ManualCaptions { get; init; } = new();
    public bool HasAutoCaptions { get; init; }
    public List<Chapter> Chapters { get; init; } = new();
    public List<(double Start, double End, double Value)> Heatmap { get; init; } = new();
    public List<ReplayPeak> Peaks { get; init; } = new();
    /// <summary>Filled by a second, slower fetch when comments are asked for.</summary>
    public List<StudyComment> Comments { get; set; } = new();
    public string ThumbnailUrl { get; init; } = "";
    public List<string> ThumbnailCandidates { get; init; } = new();
    public string RawJson { get; init; } = "";

    public string DurationText => Fmt.Duration(Duration);
    public double? AgeDays => Published is DateTime p ? Math.Max((DateTime.Now - p).TotalDays, 1.0 / 24) : null;
    public double? ViewsPerDay => Views is long v && AgeDays is double d ? v / Math.Max(d, 1) : null;
    public double? LikeRate => Views is > 0 && Likes is long l ? (double)l / Views.Value : null;
    public double? CommentRate => Views is > 0 && CommentCount is long c ? (double)c / Views.Value : null;
    public double? Engagement => Views is > 0 && (Likes != null || CommentCount != null)
        ? (double)((Likes ?? 0) + (CommentCount ?? 0)) / Views.Value : null;
    public double? ViewsPerSubscriber => Views is long v && Subscribers is > 0 ? (double)v / Subscribers.Value : null;
    public int TagCharacters => Tags.Sum(t => t.Length) + Math.Max(Tags.Count - 1, 0);
}

/// <summary>A row in the channel table.</summary>
public sealed class ChannelVideo : ObservableObject
{
    public int Index { get; init; }
    public string Id { get; init; } = "";
    public string Url { get; init; } = "";
    public string Title { get; init; } = "";
    public DateTime? Published { get; init; }
    public long? Views { get; init; }
    public double? Duration { get; init; }
    public string? ThumbnailUrl { get; init; }

    /// <summary>Views divided by the channel's median: 3.0 means three times the usual video.</summary>
    public double? Outlier { get; set; }

    public double? ViewsPerDay => Views is long v && Published is DateTime p
        ? v / Math.Max((DateTime.Now - p).TotalDays, 1) : null;

    // Sortable values for the DataGrid, plus display text.
    public double SortViews => Views ?? -1;
    public double SortOutlier => Outlier ?? -1;
    public double SortViewsPerDay => ViewsPerDay ?? -1;
    public double SortDuration => Duration ?? -1;
    public DateTime SortPublished => Published ?? DateTime.MinValue;
    public int TitleLength => Title.Length;

    public string ViewsText => Views is long v ? Fmt.Count(v) : "—";
    public string OutlierText => Outlier is double o ? o.ToString(o >= 10 ? "0" : "0.0", CultureInfo.CurrentCulture) + "×" : "—";
    public string ViewsPerDayText => ViewsPerDay is double d ? Fmt.Count((long)Math.Round(d)) : "—";
    public string DurationText => Fmt.Duration(Duration) is { Length: > 0 } t ? t : "—";
    /// <summary>
    /// Channel pages only say "3 weeks ago" / "2 years ago", so older dates get a "~" and, past a year,
    /// only the year, rather than a day that isn't really known.
    /// </summary>
    public string PublishedText
    {
        get
        {
            if (Published is not DateTime p) return "—";
            var days = (DateTime.Now - p).TotalDays;
            var c = CultureInfo.CurrentCulture;
            return days <= 7 ? p.ToString("d MMM yyyy", c)
                 : days < 365 ? "~" + p.ToString("MMM yyyy", c)
                 : "~" + p.ToString("yyyy", c);
        }
    }
    public bool IsOutlier => Outlier >= 2;

    private ImageSource? _thumbnail;
    private bool _thumbnailRequested;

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
        var img = await Thumbnails.LoadAsync(ThumbnailUrl, 120);
        if (img != null) { _thumbnail = img; OnPropertyChanged(nameof(Thumbnail)); }
    }
}

/// <summary>A channel tab or playlist, with the stats that come from comparing its videos to each other.</summary>
public sealed class ChannelReport
{
    public string Name { get; init; } = "";
    public string Handle { get; init; } = "";
    public string Url { get; init; } = "";
    public string ChannelUrl { get; init; } = "";
    public string Description { get; init; } = "";
    public List<string> Keywords { get; init; } = new();
    public long? Subscribers { get; set; }
    public bool Verified { get; init; }
    public bool IsPlaylist { get; init; }
    public string TabName { get; init; } = "";
    public string? AvatarUrl { get; init; }
    public List<ChannelVideo> Videos { get; init; } = new();

    public double? MedianViews { get; set; }
    public double? AverageViews { get; set; }
    public long TotalViews { get; set; }
    public int UploadsLast30Days { get; set; }
    public int UploadsLast90Days { get; set; }
    public double? AverageGapDays { get; set; }
    public double? AverageDuration { get; set; }
    public List<string> TopTitleWords { get; set; } = new();
    public bool HasDates => Videos.Any(v => v.Published != null);
}
