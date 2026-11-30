using System.Net.NetworkInformation;

namespace TubeSaver;

public enum HomeOutput { Video, Audio, Transcript }

/// <summary>The downloader page: paste a link, analyze it, choose Video, Audio or Transcript, download.</summary>
public sealed class HomeViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly MainViewModel _main;
    private CancellationTokenSource? _fetchCts;

    public HomeViewModel(AppServices services, MainViewModel main)
    {
        _services = services;
        _main = main;
        ApplyDefaults();

        PasteCommand = new RelayCommand(Paste);
        FetchCommand = new AsyncRelayCommand(FetchAsync, () => !IsFetching && !string.IsNullOrWhiteSpace(Url));
        CancelFetchCommand = new RelayCommand(() => _fetchCts?.Cancel(), () => IsFetching);
        OpenAdvancedCommand = new RelayCommand(OpenAdvanced, () => !IsFetching && !_main.Study.IsBusy && !_main.Study.IsWorking);
        DownloadCommand = new AsyncRelayCommand(DownloadAsync, CanDownload);
        ClearCommand = new RelayCommand(Clear);
        ViewDownloadsCommand = new RelayCommand(() => _main.SelectedTab = MainViewModel.QueueTab);
        ShowSavedCommand = new RelayCommand(() => { if (SavedPath != null) FileActions.ShowInFolder(SavedPath); });
    }

    public RelayCommand PasteCommand { get; }
    public AsyncRelayCommand FetchCommand { get; }
    public RelayCommand CancelFetchCommand { get; }
    public RelayCommand OpenAdvancedCommand { get; }
    public AsyncRelayCommand DownloadCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand ViewDownloadsCommand { get; }
    public RelayCommand ShowSavedCommand { get; }

    public IReadOnlyList<Choice<AudioFormat>> AudioFormats => DownloadOptions.AudioChoices;
    public IReadOnlyList<Choice<TranscriptExport>> TranscriptFormats => TranscriptFormat.Choices;
    public ObservableCollection<PlaylistEntry> Entries { get; } = new();

    /// <summary>Only the qualities this video actually has (plus "Best available").</summary>
    public IReadOnlyList<Choice<VideoQuality>> Qualities =>
        DownloadOptions.QualityChoices.Where(c => Info?.MaxHeight is not int max || DownloadOptions.MaxHeight(c.Value) is not int h || h <= max).ToList();

    // ------------------------------------------------------------ input

    private string _url = "";
    public string Url
    {
        get => _url;
        set
        {
            if (!Set(ref _url, value)) return;
            _fetchCts?.Cancel();
            Info = null;
            ClearEntries();
            Error = null;
            Message = null;
            SavedPath = null;
        }
    }

    private bool _isFetching;
    public bool IsFetching
    {
        get => _isFetching;
        set { if (Set(ref _isFetching, value)) OnPropertyChanged(nameof(ShowHint)); }
    }

    private bool _isSaving;
    /// <summary>A transcript is being fetched and saved.</summary>
    public bool IsSaving { get => _isSaving; private set => Set(ref _isSaving, value); }

    private string? _error;
    public string? Error { get => _error; set => Set(ref _error, value); }

    private string? _message;
    public string? Message { get => _message; set => Set(ref _message, value); }

    private string? _savedPath;
    public string? SavedPath { get => _savedPath; private set { if (Set(ref _savedPath, value)) OnPropertyChanged(nameof(HasSavedPath)); } }
    public bool HasSavedPath => SavedPath != null;

    private bool _showViewDownloads;
    public bool ShowViewDownloads { get => _showViewDownloads; private set => Set(ref _showViewDownloads, value); }

    // ------------------------------------------------------------ analyzed link

    private MediaInfo? _info;
    public MediaInfo? Info
    {
        get => _info;
        private set
        {
            if (!Set(ref _info, value)) return;
            if (value?.IsPlaylist == true && Output == HomeOutput.Transcript) Output = HomeOutput.Video;
            SelectedTrack = value == null ? null : TranscriptService.DefaultTrack(value.Captions, value.Language);
            if (value?.MaxHeight is int max && DownloadOptions.MaxHeight(SelectedQuality) is int h && h > max)
                SelectedQuality = VideoQuality.Best;
            foreach (var name in new[]
            {
                nameof(HasInfo), nameof(IsPlaylist), nameof(IsSingleVideo), nameof(ShowHint), nameof(AnalyzedLabel), nameof(InfoLine),
                nameof(ShowCodecNote), nameof(Qualities), nameof(Tracks), nameof(CanTranscript), nameof(TranscriptHint),
            }) OnPropertyChanged(name);
            OnOptionsChanged();
        }
    }

    public bool HasInfo => Info != null;
    public bool IsPlaylist => Info?.IsPlaylist == true;
    public bool IsSingleVideo => Info is { IsPlaylist: false };
    public bool ShowHint => Info == null && !IsFetching;

    public string AnalyzedLabel => IsPlaylist ? "Playlist analyzed" : "Video analyzed";

    /// <summary>"Outdoor Stories · 12:48 · Up to 1080p".</summary>
    public string InfoLine
    {
        get
        {
            if (Info == null) return "";
            if (Info.IsPlaylist)
                return string.Join(" · ", new[] { Info.Channel, $"{Info.Entries.Count} video{(Info.Entries.Count == 1 ? "" : "s")}" }.Where(s => s.Length > 0));
            var quality = Info.MaxHeight is int h
                ? $"Up to {(h >= 2160 ? "4K" : h + "p")}{(Info.MaxFps is double f && f > 30 ? " " + Math.Round(f).ToString(CultureInfo.InvariantCulture) + "fps" : "")}{(Info.HasHdr ? " HDR" : "")}"
                : "";
            return string.Join(" · ", new[] { Info.Channel, Info.DurationText, quality }.Where(s => s.Length > 0));
        }
    }

    // ------------------------------------------------------------ output choice

    private HomeOutput _output = HomeOutput.Video;
    public HomeOutput Output
    {
        get => _output;
        set
        {
            if (!Set(ref _output, value)) return;
            OnPropertyChanged(nameof(IsVideo));
            OnPropertyChanged(nameof(IsAudio));
            OnPropertyChanged(nameof(IsTranscript));
            OnPropertyChanged(nameof(ShowCodecNote));
            OnOptionsChanged();
        }
    }

    public bool IsVideo { get => Output == HomeOutput.Video; set { if (value) Output = HomeOutput.Video; } }
    public bool IsAudio { get => Output == HomeOutput.Audio; set { if (value) Output = HomeOutput.Audio; } }
    public bool IsTranscript => Output == HomeOutput.Transcript;

    private VideoQuality _quality;
    public VideoQuality SelectedQuality
    {
        get => _quality;
        set { if (Set(ref _quality, value)) { OnPropertyChanged(nameof(ShowCodecNote)); OnOptionsChanged(); } }
    }

    private AudioFormat _audioFormat;
    public AudioFormat SelectedAudioFormat { get => _audioFormat; set { if (Set(ref _audioFormat, value)) OnOptionsChanged(); } }

    public IReadOnlyList<CaptionTrack> Tracks => Info?.Captions ?? (IReadOnlyList<CaptionTrack>)Array.Empty<CaptionTrack>();

    private CaptionTrack? _track;
    public CaptionTrack? SelectedTrack { get => _track; set { if (Set(ref _track, value)) OnOptionsChanged(); } }

    private TranscriptExport _transcriptFormat = TranscriptExport.Txt;
    public TranscriptExport SelectedTranscriptFormat
    {
        get => _transcriptFormat;
        set { if (Set(ref _transcriptFormat, value)) { OnPropertyChanged(nameof(TimestampsApply)); OnOptionsChanged(); } }
    }

    private bool _transcriptTimestamps = true;
    public bool TranscriptTimestamps { get => _transcriptTimestamps; set { if (Set(ref _transcriptTimestamps, value)) OnOptionsChanged(); } }
    public bool TimestampsApply => SelectedTranscriptFormat == TranscriptExport.Txt;

    /// <summary>Transcripts need a single video that has captions.</summary>
    public bool CanTranscript => Info == null || (IsSingleVideo && Info.Captions.Count > 0);
    public string TranscriptHint => Info == null ? "Save the video's captions as text"
        : IsPlaylist ? "Transcripts work on single videos"
        : Info.Captions.Count == 0 ? "This video has no captions" : $"{Info.Captions.Count(c => !c.IsTranslation)} caption track(s), plus translations";

    /// <summary>Shown under the quality picker when the pick can be above 1080p.</summary>
    public bool ShowCodecNote => IsVideo && SelectedQuality is VideoQuality.Best or VideoQuality.P2160 or VideoQuality.P1440 &&
                                 Info?.MaxHeight is int h && h > 1080;

    private bool _subtitles;
    public bool Subtitles { get => _subtitles; set => Set(ref _subtitles, value); }

    private bool _embedThumbnail;
    public bool EmbedThumbnail { get => _embedThumbnail; set => Set(ref _embedThumbnail, value); }

    private bool _embedMetadata;
    public bool EmbedMetadata { get => _embedMetadata; set => Set(ref _embedMetadata, value); }

    public string SaveLocationText => "Saves to " + _services.Settings.DownloadFolder;

    // ------------------------------------------------------------ playlist selection

    public string SelectionSummary => $"{Entries.Count(e => e.IsSelected)} of {Entries.Count} selected";

    public bool? AllSelected
    {
        get
        {
            var selected = Entries.Count(e => e.IsSelected);
            return selected == 0 ? false : selected == Entries.Count ? true : null;
        }
        set
        {
            var on = value == true;
            foreach (var e in Entries) e.IsSelected = on && e.IsAvailable;
        }
    }

    // ------------------------------------------------------------ button and size line

    public string DownloadButtonText
    {
        get
        {
            if (IsTranscript) return "Download transcript";
            var what = IsVideo ? "video" : "audio";
            if (!IsPlaylist) return "Download " + what;
            var n = Entries.Count(e => e.IsSelected);
            return IsVideo ? (n == 1 ? "Download 1 video" : $"Download {n} videos") : $"Download audio ({n})";
        }
    }

    /// <summary>"MP4 · About 148 MB", "MP3 · 192 kbps · About 4.5 MB", "TXT · with timestamps".</summary>
    public string SizeText
    {
        get
        {
            if (IsTranscript)
                return SelectedTranscriptFormat == TranscriptExport.Txt
                    ? "TXT · " + (TranscriptTimestamps ? "with timestamps" : "plain text")
                    : SelectedTranscriptFormat.ToString().ToUpperInvariant() + " · with timing";
            var format = IsVideo ? "MP4" : SelectedAudioFormat == AudioFormat.Mp3 ? "MP3 · 192 kbps" : "M4A";
            if (Info == null) return format;
            if (Info.IsPlaylist)
            {
                var n = Entries.Count(e => e.IsSelected);
                return $"{format} · {n} video{(n == 1 ? "" : "s")}";
            }
            var bytes = Info.EstimateSize(IsVideo ? DownloadKind.Video : DownloadKind.Audio, SelectedQuality, SelectedAudioFormat);
            return bytes is long b && b > 0 ? $"{format} · About {Fmt.Bytes(b)}" : format;
        }
    }

    private void OnOptionsChanged()
    {
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(SizeText));
        CommandManager.InvalidateRequerySuggested();
    }

    private bool CanDownload()
    {
        if (Info == null || IsFetching || IsSaving) return false;
        if (IsTranscript) return IsSingleVideo && SelectedTrack != null;
        return !IsPlaylist || Entries.Any(e => e.IsSelected);
    }

    // ------------------------------------------------------------ actions

    private void ApplyDefaults()
    {
        var s = _services.Settings.Current;
        Output = s.DefaultKind == DownloadKind.Video ? HomeOutput.Video : HomeOutput.Audio;
        SelectedQuality = s.DefaultQuality;
        SelectedAudioFormat = s.DefaultAudioFormat;
        Subtitles = s.Subtitles;
        EmbedThumbnail = s.EmbedThumbnail;
        EmbedMetadata = s.EmbedMetadata;
        OnPropertyChanged(nameof(SaveLocationText));
    }

    private void Paste()
    {
        try
        {
            if (!Clipboard.ContainsText()) { Error = "The clipboard doesn't contain any text."; return; }
            var text = Clipboard.GetText();
            Url = UrlTools.Normalize(text) ?? text.Trim();
            Error = null;
            if (UrlTools.Normalize(text) != null && FetchCommand.CanExecute(null)) FetchCommand.Execute(null);
        }
        catch (Exception ex)
        {
            Error = "Couldn't read the clipboard: " + ex.Message;
        }
    }

    private async Task FetchAsync()
    {
        Error = null;
        Message = null;
        SavedPath = null;
        ShowViewDownloads = false;
        var url = UrlTools.Normalize(Url);
        if (url == null)
        {
            Error = "That doesn't look like a link. Paste a YouTube video or playlist URL (for example https://youtu.be/…).";
            return;
        }
        Url = url;
        if (!NetworkInterface.GetIsNetworkAvailable())
        {
            Error = "No internet connection.";
            return;
        }

        _fetchCts?.Cancel();
        var cts = _fetchCts = new CancellationTokenSource();
        IsFetching = true;
        Info = null;
        ClearEntries();
        try
        {
            var info = await Task.Run(() => _services.YtDlp.FetchAsync(url, cts.Token));
            cts.Token.ThrowIfCancellationRequested();
            foreach (var e in info.Entries)
            {
                e.PropertyChanged += OnEntryChanged;
                Entries.Add(e);
            }
            ApplyDefaults();
            Info = info;
            OnSelectionChanged();
            if (info.IsPlaylist && info.Entries.Count == 0) Error = "This playlist is empty, or its videos aren't available.";
        }
        catch (OperationCanceledException) { }
        catch (YtDlpException ex) { Error = ex.Message; }
        catch (Exception ex)
        {
            Log.Error("Fetch failed", ex);
            Error = "Something went wrong while analyzing this link: " + ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_fetchCts, cts)) _fetchCts = null;
            cts.Dispose();
            IsFetching = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void OpenAdvanced()
    {
        _main.SelectedTab = MainViewModel.StudyTab;
        if (string.IsNullOrWhiteSpace(Url)) return;

        // Analyze the current input, including a newly typed link, unless it's already showing there.
        var normalized = UrlTools.Normalize(Url) ?? Url;
        if (_main.Study.HasResultFor(normalized)) return;
        _main.Study.Url = normalized;
        if (_main.Study.AnalyzeCommand.CanExecute(null)) _main.Study.AnalyzeCommand.Execute(null);
    }

    private async Task DownloadAsync()
    {
        if (Info == null) return;
        Error = null;
        Message = null;
        SavedPath = null;
        ShowViewDownloads = false;

        if (IsTranscript)
        {
            await SaveTranscriptAsync();
            return;
        }

        var options = new DownloadOptions(
            IsVideo ? DownloadKind.Video : DownloadKind.Audio,
            SelectedQuality, SelectedAudioFormat, Subtitles, EmbedThumbnail, EmbedMetadata);

        int count = 0;
        if (Info.IsPlaylist)
        {
            foreach (var e in Entries.Where(e => e.IsSelected))
            {
                _services.Downloads.Enqueue(e.Url, e.Title, e.Channel, e.Id, e.ThumbnailUrl, e.DurationSeconds, options);
                count++;
            }
            if (count == 0) { Error = "Select at least one video."; return; }
        }
        else
        {
            _services.Downloads.Enqueue(Info.Url, Info.Title, Info.Channel, Info.Id, Info.ThumbnailUrl, Info.DurationSeconds, options);
            count = 1;
        }
        Message = count == 1 ? "Download started." : $"{count} downloads started.";
        ShowViewDownloads = true;
    }

    private async Task SaveTranscriptAsync()
    {
        if (Info == null || SelectedTrack is not { } track) return;
        IsSaving = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var info = Info;
            var format = SelectedTranscriptFormat;
            var timestamps = TranscriptTimestamps;
            var path = await Task.Run(async () =>
            {
                var cues = await _services.Transcripts.FetchCuesAsync(info.Url, track, info.RawJson, CancellationToken.None);
                var segments = TranscriptService.Merge(cues);
                var content = format switch
                {
                    TranscriptExport.Srt => TranscriptFormat.ToSrt(cues),
                    TranscriptExport.Vtt => TranscriptFormat.ToVtt(cues),
                    TranscriptExport.Json => TranscriptFormat.ToJson(segments),
                    _ => $"{info.Title}\n{info.Url}\n{track.Label}\n\n" + TranscriptFormat.ToText(segments, timestamps),
                };
                var dir = Path.Combine(_services.Settings.DownloadFolder, "Transcripts");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, Fmt.SafeFileName($"{info.Title} [{info.Id}].{track.Lang}", 150) + TranscriptFormat.Extension(format));
                await File.WriteAllTextAsync(file, content, new UTF8Encoding(true));
                return file;
            });
            SavedPath = path;
            Message = "Transcript saved: " + Path.GetFileName(path);
        }
        catch (YtDlpException ex) { Error = ex.Message; }
        catch (Exception ex)
        {
            Log.Error("Transcript save failed", ex);
            Error = "Couldn't save the transcript: " + ex.Message;
        }
        finally
        {
            IsSaving = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void Clear()
    {
        _fetchCts?.Cancel();
        Url = "";
        Error = null;
        Message = null;
        SavedPath = null;
        ShowViewDownloads = false;
        Info = null;
        ClearEntries();
        ApplyDefaults();
    }

    private void ClearEntries()
    {
        foreach (var e in Entries) e.PropertyChanged -= OnEntryChanged;
        Entries.Clear();
        OnSelectionChanged();
    }

    private void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaylistEntry.IsSelected)) OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(AllSelected));
        OnOptionsChanged();
    }
}
