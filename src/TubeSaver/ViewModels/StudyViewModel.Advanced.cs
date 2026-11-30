using System.Windows.Data;
using Microsoft.Win32;

namespace TubeSaver;

public enum AdvancedPane { Transcript, Subtitles, Metadata }

/// <summary>
/// The Advanced features page on top of the Study data: the link bar ("Video ready" / "Change video"),
/// the player's position, and the Transcript and Subtitles panes.
/// </summary>
public sealed partial class StudyViewModel
{
    private CancellationTokenSource? _transcriptCts;
    private List<TranscriptCue>? _cues;

    /// <summary>Raised when the user clicks a timestamp: the view seeks (or starts) the player there.</summary>
    public event Action<double>? SeekRequested;
    /// <summary>Raised by "Change video": the view focuses the link box.</summary>
    public event Action? FocusUrlRequested;

    public RelayCommand ChangeVideoCommand { get; private set; } = null!;
    public RelayCommand SeekCommand { get; private set; } = null!;
    public RelayCommand CopyTranscriptCommand { get; private set; } = null!;
    public RelayCommand ExportTranscriptCommand { get; private set; } = null!;
    public AsyncRelayCommand SaveSubtitleCommand { get; private set; } = null!;
    public AsyncRelayCommand LoadCommentsCommand { get; private set; } = null!;
    public RelayCommand ShowSavedCommand { get; private set; } = null!;

    private void InitAdvanced()
    {
        ChangeVideoCommand = new RelayCommand(ChangeVideo);
        SeekCommand = new RelayCommand(p => { if (p is TranscriptSegment s) SeekRequested?.Invoke(s.Start); });
        CopyTranscriptCommand = new RelayCommand(() => Copy(TranscriptFormat.ToText(Segments, IncludeTimestamps)), () => HasSegments);
        ExportTranscriptCommand = new RelayCommand(ExportTranscript, () => HasSegments);
        SaveSubtitleCommand = new AsyncRelayCommand(p => SaveSubtitleAsync(p as CaptionTrack), p => p is CaptionTrack && !IsWorking);
        LoadCommentsCommand = new AsyncRelayCommand(async () =>
        {
            if (Video is not { } v) return;
            _commentsLoading = true;
            try { await LoadCommentsAsync(v); }
            finally { _commentsLoading = false; CommandManager.InvalidateRequerySuggested(); }
        }, () => Video != null && !HasComments && !_commentsLoading);
        ShowSavedCommand = new RelayCommand(() => { if (SavedPath != null) FileActions.ShowInFolder(SavedPath); });
        SegmentsView = CollectionViewSource.GetDefaultView(Segments);
        SubtitleTracksView = CollectionViewSource.GetDefaultView(Tracks);
        SubtitleTracksView.Filter = o => o is CaptionTrack t && (SubtitleSearch.Length == 0 ||
                                         t.Label.Contains(SubtitleSearch, StringComparison.CurrentCultureIgnoreCase) ||
                                         t.Lang.Contains(SubtitleSearch, StringComparison.OrdinalIgnoreCase));
    }

    private bool _commentsLoading;

    /// <summary>True if this link is already showing, so "View video details" doesn't analyze it again.</summary>
    public bool HasResultFor(string url) =>
        (HasVideo || HasChannel) && !IsBusy && string.Equals(Url, url, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------ link bar

    public bool IsEditing => !HasVideo && !HasChannel;
    public bool ShowReady => !IsEditing;
    public string ReadyLabel => HasVideo ? "Video ready" : ChannelInfo?.IsPlaylist == true ? "Playlist ready" : "Channel ready";
    public bool ShowChannelOptions => IsEditing && ChannelUrls.Normalize(Url) is { } u && !UrlTools.IsSingleVideo(u);

    private void ChangeVideo()
    {
        _cts?.Cancel();
        _commentsCts?.Cancel();
        _lastChannel = null;
        Video = null;
        ChannelInfo = null;
        Thumbnail = null;
        Error = null;
        Message = null;
        SavedPath = null;
        FocusUrlRequested?.Invoke();
    }

    private void OnResultChanged()
    {
        foreach (var name in new[] { nameof(IsEditing), nameof(ShowReady), nameof(ReadyLabel), nameof(ShowChannelOptions) })
            OnPropertyChanged(name);
    }

    // ------------------------------------------------------------ left column

    private AdvancedPane _pane = AdvancedPane.Transcript;
    public AdvancedPane Pane { get => _pane; set => Set(ref _pane, value); }

    public string ChannelInitial => Video?.Channel is { Length: > 0 } c ? c[..1].ToUpperInvariant() : "?";
    public string QualityChip => Video?.BestQuality is { Length: > 0 } q ? q : "";
    public string LanguageChip => TranscriptService.LanguageName(Video?.Language) is { Length: > 0 } l ? l
        : Tracks.FirstOrDefault(t => t.IsAuto && !t.IsTranslation)?.Name ?? "";
    public string DescriptionPreview
    {
        get
        {
            var d = Video?.Description ?? "";
            if (d.Length == 0) return "No description.";
            d = System.Text.RegularExpressions.Regex.Replace(d, @"\s+", " ").Trim();
            return d.Length > 240 ? d[..240].TrimEnd() + "…" : d;
        }
    }

    // ------------------------------------------------------------ transcript

    public ObservableCollection<CaptionTrack> Tracks { get; } = new();
    public ObservableCollection<TranscriptSegment> Segments { get; } = new();
    public ICollectionView SegmentsView { get; private set; } = null!;
    public ICollectionView SubtitleTracksView { get; private set; } = null!;
    public IReadOnlyList<Choice<TranscriptExport>> ExportFormats => TranscriptFormat.Choices;

    private CaptionTrack? _selectedTrack;
    public CaptionTrack? SelectedTrack
    {
        get => _selectedTrack;
        set
        {
            if (!Set(ref _selectedTrack, value)) return;
            OnPropertyChanged(nameof(TranscriptKindLabel));
            _ = LoadTranscriptAsync();
        }
    }

    public string TranscriptKindLabel => SelectedTrack?.KindLabel ?? "";

    private bool _isTranscriptLoading;
    public bool IsTranscriptLoading { get => _isTranscriptLoading; private set => Set(ref _isTranscriptLoading, value); }

    private string? _transcriptStatus;
    /// <summary>"Loading transcript…", "This video has no captions", or an error; null when rows are showing.</summary>
    public string? TranscriptStatus { get => _transcriptStatus; private set => Set(ref _transcriptStatus, value); }

    public bool HasSegments => Segments.Count > 0;

    private string _transcriptSearch = "";
    public string TranscriptSearch
    {
        get => _transcriptSearch;
        set
        {
            if (!Set(ref _transcriptSearch, value ?? "")) return;
            var q = _transcriptSearch.Trim();
            SegmentsView.Filter = q.Length == 0 ? null : o => o is TranscriptSegment s && s.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase);
            OnPropertyChanged(nameof(MatchText));
        }
    }

    public string MatchText
    {
        get
        {
            if (TranscriptSearch.Trim().Length == 0 || !HasSegments) return "";
            var n = SegmentsView.Cast<object>().Count();
            return n == 0 ? "No matches" : n == 1 ? "1 match" : $"{n} matches";
        }
    }

    private bool _followPlayback = true;
    public bool FollowPlayback { get => _followPlayback; set => Set(ref _followPlayback, value); }

    private TranscriptSegment? _currentSegment;
    public TranscriptSegment? CurrentSegment { get => _currentSegment; private set => Set(ref _currentSegment, value); }

    private TranscriptExport _exportFormat = TranscriptExport.Txt;
    public TranscriptExport SelectedExportFormat
    {
        get => _exportFormat;
        set { if (Set(ref _exportFormat, value)) OnPropertyChanged(nameof(TimestampsApply)); }
    }
    public bool TimestampsApply => SelectedExportFormat == TranscriptExport.Txt;

    private bool _includeTimestamps = true;
    public bool IncludeTimestamps { get => _includeTimestamps; set => Set(ref _includeTimestamps, value); }

    private string _subtitleSearch = "";
    public string SubtitleSearch
    {
        get => _subtitleSearch;
        set { if (Set(ref _subtitleSearch, value ?? "")) SubtitleTracksView.Refresh(); }
    }

    public string SubtitleSummary
    {
        get
        {
            var own = Tracks.Count(t => !t.IsAuto);
            var auto = Tracks.Any(t => t.IsAuto && !t.IsTranslation);
            var translated = Tracks.Count(t => t.IsTranslation);
            if (Tracks.Count == 0) return "This video has no subtitles.";
            return string.Join(" · ", new[]
            {
                own > 0 ? $"{own} from the creator" : "none from the creator",
                auto ? "automatic captions" : "",
                translated > 0 ? $"{translated} auto-translated" : "",
            }.Where(s => s.Length > 0));
        }
    }

    /// <summary>The player reports its position here a few times a second.</summary>
    public void UpdatePlaybackTime(double seconds)
    {
        if (Segments.Count == 0) return;
        // Last row that has started (rows are in time order).
        int lo = 0, hi = Segments.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (Segments[mid].Start <= seconds + 0.25) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        var next = found >= 0 ? Segments[found] : null;
        if (ReferenceEquals(next, CurrentSegment)) return;
        if (CurrentSegment != null) CurrentSegment.IsCurrent = false;
        if (next != null) next.IsCurrent = true;
        CurrentSegment = next;
    }

    private void OnVideoChanged()
    {
        _transcriptCts?.Cancel();
        _cues = null;
        Segments.Clear();
        CurrentSegment = null;
        Tracks.Clear();
        _transcriptSearch = "";
        SegmentsView.Filter = null;
        SubtitleSearch = "";
        TranscriptStatus = null;
        IsTranscriptLoading = false;
        _commentsLoading = false;
        Pane = AdvancedPane.Transcript;

        if (Video is { } v && v.RawJson.Length > 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(v.RawJson);
                foreach (var t in TranscriptService.ParseTracks(doc.RootElement)) Tracks.Add(t);
            }
            catch (Exception ex) { Log.Error("Couldn't read caption tracks", ex); }
        }
        _selectedTrack = null;
        SelectedTrack = Video == null ? null : TranscriptService.DefaultTrack(Tracks, Video.Language);
        if (Video != null && SelectedTrack == null) TranscriptStatus = "This video has no captions, so there's no transcript.";

        foreach (var name in new[]
        {
            nameof(TranscriptSearch), nameof(MatchText), nameof(HasSegments), nameof(ChannelInitial), nameof(QualityChip),
            nameof(LanguageChip), nameof(DescriptionPreview), nameof(SubtitleSummary), nameof(SelectedTrack), nameof(TranscriptKindLabel),
        }) OnPropertyChanged(name);
        OnResultChanged();
    }

    private async Task LoadTranscriptAsync()
    {
        _transcriptCts?.Cancel();
        _cues = null;
        CurrentSegment = null;
        Segments.Clear();
        OnPropertyChanged(nameof(HasSegments));
        OnPropertyChanged(nameof(MatchText));
        var v = Video;
        var track = SelectedTrack;
        if (v == null || track == null) return;

        var cts = _transcriptCts = new CancellationTokenSource();
        IsTranscriptLoading = true;
        TranscriptStatus = "Loading transcript…";
        try
        {
            var cues = await Task.Run(() => _services.Transcripts.FetchCuesAsync(v.Url, track, v.RawJson, cts.Token));
            if (cts.IsCancellationRequested || !ReferenceEquals(Video, v)) return;
            _cues = cues;
            foreach (var s in TranscriptService.Merge(cues)) Segments.Add(s);
            TranscriptStatus = null;
        }
        catch (OperationCanceledException) { }
        catch (YtDlpException ex) { if (!cts.IsCancellationRequested) TranscriptStatus = ex.Message; }
        catch (Exception ex)
        {
            Log.Error("Transcript failed", ex);
            if (!cts.IsCancellationRequested) TranscriptStatus = "Couldn't load the transcript: " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_transcriptCts, cts))
            {
                _transcriptCts = null;
                IsTranscriptLoading = false;
            }
            cts.Dispose();
            OnPropertyChanged(nameof(HasSegments));
            OnPropertyChanged(nameof(MatchText));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private string BaseFileName(CaptionTrack track) =>
        Fmt.SafeFileName($"{Video?.Title} [{Video?.Id}].{track.Lang}", 150);

    private void ExportTranscript()
    {
        if (Video == null || SelectedTrack is not { } track || _cues == null) return;
        var format = SelectedExportFormat;
        var dialog = new SaveFileDialog
        {
            Title = "Export transcript",
            FileName = BaseFileName(track) + TranscriptFormat.Extension(format),
            Filter = $"{format.ToString().ToUpperInvariant()} file|*{TranscriptFormat.Extension(format)}|All files|*.*",
            InitialDirectory = _services.Study.StudyFolder,
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var content = format switch
            {
                TranscriptExport.Srt => TranscriptFormat.ToSrt(_cues),
                TranscriptExport.Vtt => TranscriptFormat.ToVtt(_cues),
                TranscriptExport.Json => TranscriptFormat.ToJson(Segments),
                _ => $"{Video.Title}\n{Video.Url}\n{track.Label}\n\n" + TranscriptFormat.ToText(Segments, IncludeTimestamps),
            };
            File.WriteAllText(dialog.FileName, content, new UTF8Encoding(true));
            Error = null;
            SavedPath = dialog.FileName;
            Message = "Transcript saved: " + Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex)
        {
            Log.Error("Transcript export failed", ex);
            Error = "Couldn't save the transcript: " + ex.Message;
        }
    }

    /// <summary>Subtitles pane: saves one track as .srt (or .vtt when the file name says so).</summary>
    private async Task SaveSubtitleAsync(CaptionTrack? track)
    {
        if (Video is not { } v || track == null) return;
        var dialog = new SaveFileDialog
        {
            Title = "Save subtitles",
            FileName = BaseFileName(track) + ".srt",
            Filter = "SubRip subtitles (*.srt)|*.srt|WebVTT subtitles (*.vtt)|*.vtt",
            InitialDirectory = _services.Study.StudyFolder,
        };
        if (dialog.ShowDialog() != true) return;
        var path = dialog.FileName;
        var vtt = path.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase);

        Error = null;
        Message = null;
        SavedPath = null;
        IsWorking = true;
        Status = $"Downloading {track.Label} subtitles…";
        try
        {
            var cues = ReferenceEquals(track, SelectedTrack) && _cues != null
                ? _cues
                : await Task.Run(() => _services.Transcripts.FetchCuesAsync(v.Url, track, v.RawJson, CancellationToken.None));
            await File.WriteAllTextAsync(path, vtt ? TranscriptFormat.ToVtt(cues) : TranscriptFormat.ToSrt(cues), new UTF8Encoding(true));
            SavedPath = path;
            Message = "Subtitles saved: " + Path.GetFileName(path);
        }
        catch (YtDlpException ex) { Error = ex.Message; }
        catch (Exception ex)
        {
            Log.Error("Subtitle save failed", ex);
            Error = "Couldn't save the subtitles: " + ex.Message;
        }
        finally
        {
            IsWorking = false;
            Status = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
