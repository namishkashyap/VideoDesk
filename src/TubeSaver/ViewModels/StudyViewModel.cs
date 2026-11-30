using System.Collections;
using System.Net.NetworkInformation;

namespace TubeSaver;

/// <summary>The Study tab: paste a video link for its full breakdown, or a channel/playlist link for the outlier table.</summary>
public sealed partial class StudyViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _commentsCts;

    public StudyViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;

        PasteCommand = new RelayCommand(Paste);
        AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(Url));
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        ClearCommand = new RelayCommand(Clear);
        BackToDownloaderCommand = new RelayCommand(() => _main.SelectedTab = MainViewModel.HomeTab);
        CopyCommand = new RelayCommand(p => Copy(p as string));
        OpenLinkCommand = new RelayCommand(p => { if (p is string s && s.StartsWith("http")) FileActions.Open(s); });
        OpenStudyFolderCommand = new RelayCommand(() => FileActions.ShowInFolder(_services.Study.StudyFolder));

        SaveThumbnailCommand = new AsyncRelayCommand(() => RunFileAction("Saving thumbnail…", ct => _services.Study.SaveThumbnailAsync(Video!, ct)), () => Video != null && !IsWorking);
        SaveTranscriptCommand = new AsyncRelayCommand(() => RunFileAction("Saving transcript…", ct => _services.Study.SaveTranscriptAsync(Video!, ct)), () => Video != null && !IsWorking && HasCaptions);
        SaveReportCommand = new AsyncRelayCommand(() => RunFileAction("Saving report…", ct => _services.Study.SaveVideoReportAsync(Video!, ct)), () => Video != null && !IsWorking);
        DownloadVideoCommand = new RelayCommand(() => SendToDownload(Video!.Url), () => Video != null);

        ExportCsvCommand = new AsyncRelayCommand(() => RunFileAction("Exporting CSV…", _ => _services.Study.ExportChannelCsvAsync(ChannelInfo!)), () => ChannelInfo != null && !IsWorking);
        StudyRowCommand = new AsyncRelayCommand(p => StudyRowAsync(p as ChannelVideo), p => p is ChannelVideo && !IsBusy);
        DownloadRowsCommand = new RelayCommand(p => DownloadRows(p as IList), p => p is IList { Count: > 0 });
        BackToChannelCommand = new RelayCommand(BackToChannel, () => _lastChannel != null && Video != null);
        InitAdvanced();
    }

    public RelayCommand PasteCommand { get; }
    public AsyncRelayCommand AnalyzeCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand BackToDownloaderCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand OpenLinkCommand { get; }
    public RelayCommand OpenStudyFolderCommand { get; }
    public AsyncRelayCommand SaveThumbnailCommand { get; }
    public AsyncRelayCommand SaveTranscriptCommand { get; }
    public AsyncRelayCommand SaveReportCommand { get; }
    public RelayCommand DownloadVideoCommand { get; }
    public AsyncRelayCommand ExportCsvCommand { get; }
    public AsyncRelayCommand StudyRowCommand { get; }
    public RelayCommand DownloadRowsCommand { get; }
    public RelayCommand BackToChannelCommand { get; }

    public IReadOnlyList<Choice<ChannelTab>> Tabs { get; } = new[]
    {
        new Choice<ChannelTab>(ChannelTab.Videos, "Videos"),
        new Choice<ChannelTab>(ChannelTab.Shorts, "Shorts"),
        new Choice<ChannelTab>(ChannelTab.Live, "Live"),
    };

    public IReadOnlyList<Choice<int>> Limits { get; } = new[]
    {
        new Choice<int>(30, "Latest 30"),
        new Choice<int>(100, "Latest 100"),
        new Choice<int>(300, "Latest 300"),
        new Choice<int>(0, "All (slow for big channels)"),
    };

    private string _url = "";
    public string Url
    {
        get => _url;
        set { if (Set(ref _url, value)) OnPropertyChanged(nameof(ShowChannelOptions)); }
    }

    private ChannelTab _tab = ChannelTab.Videos;
    public ChannelTab SelectedTab { get => _tab; set => Set(ref _tab, value); }

    private int _limit = 100;
    public int SelectedLimit { get => _limit; set => Set(ref _limit, value); }

    private bool _includeComments;
    public bool IncludeComments { get => _includeComments; set => Set(ref _includeComments, value); }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set { if (Set(ref _isBusy, value)) OnPropertyChanged(nameof(ShowEmptyState)); }
    }

    private bool _isWorking;
    /// <summary>A save/export is running (the report stays visible meanwhile).</summary>
    public bool IsWorking { get => _isWorking; private set => Set(ref _isWorking, value); }

    private string? _status;
    public string? Status { get => _status; private set => Set(ref _status, value); }

    private string? _error;
    public string? Error { get => _error; set => Set(ref _error, value); }

    private string? _message;
    public string? Message { get => _message; set => Set(ref _message, value); }

    private string? _savedPath;
    /// <summary>The last file written, for the "Show in folder" link.</summary>
    public string? SavedPath { get => _savedPath; private set => Set(ref _savedPath, value); }

    public bool ShowEmptyState => Video == null && ChannelInfo == null && !IsBusy;

    // ------------------------------------------------------------ video state

    private VideoReport? _video;
    public VideoReport? Video
    {
        get => _video;
        private set
        {
            if (!Set(ref _video, value)) return;
            OnPropertyChanged(nameof(HasVideo));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(HasCaptions));
            OnPropertyChanged(nameof(CanGoBack));
            BuildVideoView();
            OnVideoChanged();
        }
    }

    public bool HasVideo => Video != null;
    public bool HasCaptions => Video is { } v && (v.ManualCaptions.Count > 0 || v.HasAutoCaptions);
    public bool CanGoBack => _lastChannel != null && Video != null;

    private ImageSource? _thumbnail;
    public ImageSource? Thumbnail { get => _thumbnail; private set => Set(ref _thumbnail, value); }

    public ObservableCollection<Metric> VideoMetrics { get; } = new();
    public ObservableCollection<Metric> VideoFacts { get; } = new();
    public ObservableCollection<StudyComment> Comments { get; } = new();

    public string ChannelLine { get; private set; } = "";
    public string PublishedLine { get; private set; } = "";
    public string TitleInfo { get; private set; } = "";
    public string TagsInfo { get; private set; } = "";
    public string TagsJoined { get; private set; } = "";
    public string HashtagsJoined { get; private set; } = "";
    public string DescriptionInfo { get; private set; } = "";
    public string ChaptersText { get; private set; } = "";
    public string PeaksText { get; private set; } = "";
    public string CommentsInfo { get; private set; } = "";
    public PointCollection? HeatPoints { get; private set; }
    public bool HasHeatmap => HeatPoints != null;
    public bool HasChapters => Video?.Chapters.Count > 0;
    public bool HasComments => Comments.Count > 0;
    public bool HasTags => Video?.Tags.Count > 0;
    public bool HasHashtags => Video?.Hashtags.Count > 0;
    public bool HasLinks => Video?.Links.Count > 0;

    // ------------------------------------------------------------ channel state

    private ChannelReport? _channel;
    private ChannelReport? _lastChannel;

    public ChannelReport? ChannelInfo
    {
        get => _channel;
        private set
        {
            if (!Set(ref _channel, value)) return;
            OnPropertyChanged(nameof(HasChannel));
            OnPropertyChanged(nameof(ShowEmptyState));
            BuildChannelView();
            OnResultChanged();
        }
    }

    public bool HasChannel => ChannelInfo != null;
    public ObservableCollection<ChannelVideo> Rows { get; } = new();
    public ObservableCollection<Metric> ChannelMetrics { get; } = new();
    public string ChannelHeader { get; private set; } = "";
    public string ChannelSubline { get; private set; } = "";
    public string KeywordsText { get; private set; } = "";
    public string TopWordsText { get; private set; } = "";
    public string TableNote { get; private set; } = "";

    private ImageSource? _avatar;
    public ImageSource? Avatar { get => _avatar; private set => Set(ref _avatar, value); }

    // ------------------------------------------------------------ actions

    private void Paste()
    {
        try
        {
            if (!Clipboard.ContainsText()) { Error = "The clipboard doesn't contain any text."; return; }
            var text = Clipboard.GetText();
            Url = ChannelUrls.Normalize(text) ?? text.Trim();
            Error = null;
            if (ChannelUrls.Normalize(text) != null && AnalyzeCommand.CanExecute(null)) AnalyzeCommand.Execute(null);
        }
        catch (Exception ex) { Error = "Couldn't read the clipboard: " + ex.Message; }
    }

    private async Task AnalyzeAsync()
    {
        Error = null;
        Message = null;
        SavedPath = null;
        var url = ChannelUrls.Normalize(Url);
        if (url == null)
        {
            Error = "Paste a link to a video, a channel (or just @handle) or a playlist.";
            return;
        }
        Url = url;
        if (!NetworkInterface.GetIsNetworkAvailable()) { Error = "No internet connection."; return; }

        if (UrlTools.IsSingleVideo(url)) await LoadVideoAsync(url, keepChannel: false);
        else await LoadChannelAsync(url);
    }

    private async Task LoadVideoAsync(string url, bool keepChannel)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _commentsCts?.Cancel();
        Status = "Reading the video…";
        IsBusy = true;
        if (!keepChannel) { _lastChannel = null; ChannelInfo = null; }
        else ChannelInfo = null;
        Video = null;
        Thumbnail = null;
        try
        {
            var v = await Task.Run(() => _services.Study.FetchVideoAsync(url, cts.Token));
            Video = v;
            if (IncludeComments) _ = LoadCommentsAsync(v);
            Thumbnail = await Thumbnails.LoadAsync(v.ThumbnailUrl, 640);
            if (Thumbnail == null && v.ThumbnailCandidates.Count > 1)
                foreach (var t in v.ThumbnailCandidates.Skip(1))
                    if ((Thumbnail = await Thumbnails.LoadAsync(t, 640)) != null) break;
        }
        catch (OperationCanceledException) { if (keepChannel) BackToChannel(); }
        catch (YtDlpException ex) { Error = ex.Message; if (keepChannel) BackToChannel(); }
        catch (Exception ex)
        {
            Log.Error("Study video failed", ex);
            Error = "Something went wrong: " + ex.Message;
        }
        finally { EndBusy(cts); }
    }

    private async Task LoadCommentsAsync(VideoReport v)
    {
        var cts = _commentsCts = new CancellationTokenSource();
        CommentsInfo = "Loading the top 100 comments… (this can take a minute)";
        OnPropertyChanged(nameof(CommentsInfo));
        try
        {
            var list = await Task.Run(() => _services.Study.FetchCommentsAsync(v.Url, cts.Token));
            if (!ReferenceEquals(Video, v)) return;
            v.Comments = list;
            foreach (var c in list) Comments.Add(c);
            CommentsInfo = list.Count > 0 ? $"Top {list.Count} comments, pinned first, then most liked" : "No comments returned (they may be turned off).";
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Error("Comments failed", ex);
            if (ReferenceEquals(Video, v)) CommentsInfo = "Couldn't load comments: " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_commentsCts, cts)) _commentsCts = null;
            cts.Dispose();
        }
        OnPropertyChanged(nameof(CommentsInfo));
        OnPropertyChanged(nameof(HasComments));
    }

    private async Task LoadChannelAsync(string url)
    {
        _commentsCts?.Cancel();
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var isChannel = ChannelUrls.IsChannel(url);
        Status = isChannel
            ? $"Reading the channel's {ChannelUrls.TabLabel(SelectedTab)} tab… ({(SelectedLimit > 0 ? $"latest {SelectedLimit}" : "every video")}; big channels take a minute)"
            : "Reading the playlist…";
        IsBusy = true;
        Video = null;
        ChannelInfo = null;
        _lastChannel = null;
        try
        {
            var tab = SelectedTab;
            var limit = SelectedLimit;
            var c = await Task.Run(() => _services.Study.FetchChannelAsync(url, tab, limit, cts.Token));
            ChannelInfo = _lastChannel = c;
            if (c.Videos.Count == 0) Error = "No videos found on that page.";
            Avatar = await Thumbnails.LoadAsync(c.AvatarUrl, 120);
        }
        catch (OperationCanceledException) { }
        catch (YtDlpException ex) { Error = ex.Message; }
        catch (Exception ex)
        {
            Log.Error("Study channel failed", ex);
            Error = "Something went wrong: " + ex.Message;
        }
        finally { EndBusy(cts); }
    }

    private void EndBusy(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_cts, cts)) _cts = null;
        cts.Dispose();
        IsBusy = false;
        Status = null;
        OnPropertyChanged(nameof(CanGoBack));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task StudyRowAsync(ChannelVideo? row)
    {
        if (row == null) return;
        Error = null; Message = null; SavedPath = null;
        await LoadVideoAsync(row.Url, keepChannel: true);
    }

    private void BackToChannel()
    {
        if (_lastChannel == null) return;
        Video = null;
        Thumbnail = null;
        ChannelInfo = _lastChannel;
        Url = _lastChannel.Url;
        OnPropertyChanged(nameof(CanGoBack));
    }

    private async Task RunFileAction(string status, Func<CancellationToken, Task<string>> action)
    {
        Error = null;
        Message = null;
        IsWorking = true;
        Status = status;
        try
        {
            var path = await Task.Run(() => action(CancellationToken.None));
            SavedPath = path;
            Message = "Saved " + System.IO.Path.GetFileName(path);
        }
        catch (YtDlpException ex) { Error = ex.Message; }
        catch (Exception ex)
        {
            Log.Error(status + " failed", ex);
            Error = "Couldn't save: " + ex.Message;
        }
        finally
        {
            IsWorking = false;
            Status = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Copy(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); Message = "Copied to the clipboard."; Error = null; SavedPath = null; }
        catch (Exception ex) { Error = "Couldn't copy: " + ex.Message; }
    }

    private void SendToDownload(string url)
    {
        _main.Home.Url = url;
        _main.SelectedTab = MainViewModel.HomeTab;
        if (_main.Home.FetchCommand.CanExecute(null)) _main.Home.FetchCommand.Execute(null);
    }

    private void DownloadRows(IList? rows)
    {
        var list = rows?.OfType<ChannelVideo>().OrderBy(r => r.Index).ToList();
        if (list == null || list.Count == 0) return;
        var s = _services.Settings.Current;
        var options = new DownloadOptions(s.DefaultKind, s.DefaultQuality, s.DefaultAudioFormat, s.Subtitles, s.EmbedThumbnail, s.EmbedMetadata);
        foreach (var r in list)
            _services.Downloads.Enqueue(r.Url, r.Title, ChannelInfo?.Name ?? "", r.Id, r.ThumbnailUrl, r.Duration, options);
        Error = null;
        SavedPath = null;
        Message = list.Count == 1
            ? $"Added 1 video to the download queue ({options.Label}, from Settings defaults)."
            : $"Added {list.Count} videos to the download queue ({options.Label}, from Settings defaults).";
    }

    private void Clear()
    {
        _cts?.Cancel();
        _commentsCts?.Cancel();
        Url = "";
        Error = null;
        Message = null;
        SavedPath = null;
        _lastChannel = null;
        Video = null;
        ChannelInfo = null;
        Thumbnail = null;
        Avatar = null;
    }

    // ------------------------------------------------------------ view building

    private void BuildVideoView()
    {
        VideoMetrics.Clear();
        VideoFacts.Clear();
        Comments.Clear();
        HeatPoints = null;
        var v = Video;
        if (v != null)
        {
            string N(long? n) => n is long x ? Fmt.Count(x) : "—";
            string Full(long? n) => n is long x ? x.ToString("N0", CultureInfo.CurrentCulture) : "not shown";

            VideoMetrics.Add(new Metric("Views", N(v.Views), Full(v.Views)));
            VideoMetrics.Add(new Metric("Likes", N(v.Likes), Full(v.Likes)));
            VideoMetrics.Add(new Metric("Comments", N(v.CommentCount), Full(v.CommentCount)));
            VideoMetrics.Add(new Metric("Views per day", v.ViewsPerDay is double vpd ? Fmt.Count((long)vpd) : "—", "Average since it was published"));
            VideoMetrics.Add(new Metric("Engagement", Fmt.Percent(v.Engagement), "(likes + comments) ÷ views"));
            VideoMetrics.Add(new Metric("Like rate", Fmt.Percent(v.LikeRate), "likes ÷ views"));
            VideoMetrics.Add(new Metric("Views ÷ subscribers", v.ViewsPerSubscriber is double vs ? vs.ToString(vs >= 10 ? "0" : "0.00", CultureInfo.CurrentCulture) + "×" : "—",
                "Above 1× means it reached well beyond the channel's subscribers"));
            VideoMetrics.Add(new Metric("Length", Fmt.Duration(v.Duration) is { Length: > 0 } d ? d : "—", v.IsShort ? "Short" : "Long-form video"));

            VideoFacts.Add(new Metric("Best quality", v.BestQuality.Length > 0 ? v.BestQuality : "—"));
            VideoFacts.Add(new Metric("Codecs", v.VideoCodecs.Count > 0 ? string.Join(" · ", v.VideoCodecs) : "—"));
            VideoFacts.Add(new Metric("Category", v.Categories.Count > 0 ? string.Join(", ", v.Categories) : "—"));
            VideoFacts.Add(new Metric("Language", v.Language.Length > 0 ? v.Language : "not set"));
            VideoFacts.Add(new Metric("Captions", (v.ManualCaptions.Count > 0 ? "creator's own: " + string.Join(", ", v.ManualCaptions.Take(8)) + (v.ManualCaptions.Count > 8 ? $" +{v.ManualCaptions.Count - 8}" : "") : "none from the creator") +
                                                 (v.HasAutoCaptions ? " · automatic: yes" : "")));
            VideoFacts.Add(new Metric("Availability", string.Join(" · ", new[] { v.Availability, v.LiveStatus.Replace('_', ' '), v.AgeLimit > 0 ? $"age {v.AgeLimit}+" : "" }.Where(s => s.Length > 0))));
            if (v.Location.Length > 0) VideoFacts.Add(new Metric("Location", v.Location));
            VideoFacts.Add(new Metric("Video ID", v.Id));

            ChannelLine = string.Join(" · ", new[]
            {
                v.Channel + (v.Verified ? " ✓" : ""), v.Handle,
                v.Subscribers is long subs ? Fmt.Count(subs) + " subscribers" : "",
                v.Collaborators.Count > 0 ? "collab with " + string.Join(", ", v.Collaborators) + " (subscriber count not shown)" : "",
            }.Where(s => s.Length > 0));
            PublishedLine = v.Published is DateTime p
                ? $"Published {p.ToString(v.PublishedHasTime ? "d MMM yyyy, HH:mm" : "d MMM yyyy", CultureInfo.CurrentCulture)} ({Fmt.Ago(p)})"
                : "Publish date not shown";
            TitleInfo = $"Title: {v.Title.Length} characters" + (v.Title.Length > 70 ? " · longer than ~70, so it gets cut off in search and suggestions" : "");
            TagsInfo = v.Tags.Count > 0 ? $"{v.Tags.Count} tags · {v.TagCharacters} of 500 characters" : "No tags (the creator didn't add any, or YouTube hides them)";
            TagsJoined = string.Join(", ", v.Tags);
            HashtagsJoined = string.Join("  ", v.Hashtags);
            DescriptionInfo = $"{v.Description.Length} characters · {v.Description.Split('\n').Length} lines · {v.Links.Count} links · {v.Hashtags.Count} hashtags";
            ChaptersText = string.Join(Environment.NewLine, v.Chapters.Select(c => $"{c.StartText}  {c.Title}"));
            PeaksText = v.Peaks.Count > 0
                ? "Most replayed at " + string.Join(", ", v.Peaks.Select(p => p.StartText)) + ". Watch these moments: they're what viewers rewind to."
                : "";
            CommentsInfo = "";

            if (v.Heatmap.Count >= 5)
            {
                // Drawn into a 1000 × 100 box; the Viewbox in the view stretches it to fit.
                var total = v.Duration ?? v.Heatmap[^1].End;
                var pts = new PointCollection { new Point(0, 100) };
                foreach (var (s, e, val) in v.Heatmap)
                    pts.Add(new Point((s + e) / 2 / total * 1000, 100 - val * 95));
                pts.Add(new Point(1000, 100));
                pts.Freeze();
                HeatPoints = pts;
            }
        }
        foreach (var name in new[]
        {
            nameof(ChannelLine), nameof(PublishedLine), nameof(TitleInfo), nameof(TagsInfo), nameof(TagsJoined),
            nameof(HashtagsJoined), nameof(DescriptionInfo), nameof(ChaptersText), nameof(PeaksText), nameof(CommentsInfo),
            nameof(HeatPoints), nameof(HasHeatmap), nameof(HasChapters), nameof(HasComments), nameof(HasTags),
            nameof(HasHashtags), nameof(HasLinks),
        }) OnPropertyChanged(name);
    }

    private void BuildChannelView()
    {
        Rows.Clear();
        ChannelMetrics.Clear();
        var c = ChannelInfo;
        if (c != null)
        {
            foreach (var r in c.Videos) Rows.Add(r);
            string N(double? n) => n is double x ? Fmt.Count((long)Math.Round(x)) : "—";

            var best = c.Videos.Where(v => v.Outlier != null).OrderByDescending(v => v.Outlier).FirstOrDefault();
            ChannelMetrics.Add(new Metric("Videos analyzed", c.Videos.Count.ToString(CultureInfo.CurrentCulture), c.TabName + " tab"));
            if (c.Subscribers is long subs) ChannelMetrics.Add(new Metric("Subscribers", Fmt.Count(subs), subs.ToString("N0", CultureInfo.CurrentCulture)));
            ChannelMetrics.Add(new Metric("Median views", N(c.MedianViews), "The typical video. Outliers are measured against this"));
            ChannelMetrics.Add(new Metric("Average views", N(c.AverageViews), "Pulled up by hits; compare with the median"));
            ChannelMetrics.Add(new Metric("Total views", N(c.TotalViews), "Across the videos analyzed"));
            if (best != null) ChannelMetrics.Add(new Metric("Biggest outlier", best.OutlierText, best.Title));
            if (c.HasDates)
            {
                ChannelMetrics.Add(new Metric("Uploads, last 30 days", c.UploadsLast30Days.ToString(CultureInfo.CurrentCulture), $"{c.UploadsLast90Days} in the last 90 days"));
                if (c.AverageGapDays is double gap)
                    ChannelMetrics.Add(new Metric("Posts every", gap < 1.5 ? "~1 day" : $"~{gap:0.#} days", "Average gap over the latest 30 uploads"));
            }
            if (c.AverageDuration is double avg) ChannelMetrics.Add(new Metric("Average length", Fmt.Duration(avg), ""));

            ChannelHeader = c.Name + (c.Verified ? " ✓" : "");
            ChannelSubline = string.Join(" · ", new[]
            {
                c.Handle, c.Subscribers is long s2 ? Fmt.Count(s2) + " subscribers" : "", c.IsPlaylist ? "Playlist" : c.TabName + " tab",
            }.Where(s => s.Length > 0));
            KeywordsText = c.Keywords.Count > 0 ? "Channel keywords: " + string.Join(", ", c.Keywords) : "";
            TopWordsText = c.TopTitleWords.Count > 0 ? "Words that repeat in the best performers' titles: " + string.Join(", ", c.TopTitleWords) : "";
            TableNote = "Outlier = views ÷ the median above, so 3.0× is three times a normal video. Views are rounded the way YouTube shows them on channel pages" +
                        (c.HasDates ? "; dates are approximate (from \"2 weeks ago\")." : ".") +
                        " Double-click a row to study that video. Click a column header to sort.";
        }
        foreach (var name in new[] { nameof(ChannelHeader), nameof(ChannelSubline), nameof(KeywordsText), nameof(TopWordsText), nameof(TableNote) })
            OnPropertyChanged(name);
    }
}
