namespace TubeSaver;

public sealed class AppServices
{
    public AppServices()
    {
        Settings.Load();
        History.Load();
        Downloads = new DownloadManager(YtDlp, Settings, History);
        Study = new StudyService(YtDlp, Settings);
        Transcripts = new TranscriptService(YtDlp);
    }

    public TranscriptService Transcripts { get; }

    public SettingsService Settings { get; } = new();
    public HistoryService History { get; } = new();
    public YtDlpService YtDlp { get; } = new();
    public ToolInstaller Tools { get; } = new();
    public DownloadManager Downloads { get; }
    public StudyService Study { get; }
}

public sealed class MainViewModel : ObservableObject
{
    public const int HomeTab = 0, StudyTab = 1, QueueTab = 2, HistoryTab = 3, SettingsTab = 4;

    private readonly AppServices _services;

    public MainViewModel(AppServices services, string? initialUrl)
    {
        _services = services;
        Home = new HomeViewModel(services, this);
        Study = new StudyViewModel(services, this);
        Queue = new QueueViewModel(services.Downloads);
        History = new HistoryViewModel(services.History);
        Settings = new SettingsViewModel(services);
        if (!string.IsNullOrWhiteSpace(initialUrl)) Home.Url = initialUrl;

        NavigateCommand = new RelayCommand(p =>
        {
            if (p != null && int.TryParse(p.ToString(), out var page)) SelectedTab = page;
        });
        HelpCommand = new RelayCommand(ShowHelp);
        Queue.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(QueueViewModel.Header)) OnPropertyChanged(nameof(ActiveDownloads)); };
    }

    public RelayCommand NavigateCommand { get; }
    public RelayCommand HelpCommand { get; }

    /// <summary>Number on the "Downloads" button in the top bar ("" when nothing is running).</summary>
    public string ActiveDownloads => _services.Downloads.ActiveCount > 0 ? _services.Downloads.ActiveCount.ToString(CultureInfo.CurrentCulture) : "";

    public bool IsHome => SelectedTab == HomeTab;
    public bool IsAdvanced => SelectedTab == StudyTab;
    public bool IsOtherPage => SelectedTab is QueueTab or HistoryTab or SettingsTab;

    public string PageTitle => SelectedTab switch
    {
        QueueTab => "Downloads",
        HistoryTab => "History",
        SettingsTab => "Settings",
        _ => "",
    };

    public string PageSubtitle => SelectedTab switch
    {
        QueueTab => "Downloads in progress, finished and failed. Progress also shows on the taskbar.",
        HistoryTab => "Everything you've downloaded. Double-click to open, right-click for more.",
        SettingsTab => "Download folder, defaults, yt-dlp updates, tools and appearance.",
        _ => "",
    };

    private static void ShowHelp() => MessageBox.Show(
        "Downloader\n" +
        "  Paste a YouTube link and select Analyze video. Choose Video, Audio or Transcript, pick the quality and download.\n" +
        "  Playlists list every video so you can choose which to save.\n\n" +
        "Advanced features\n" +
        "  Watch the video, read and search its transcript (click a timestamp to jump there), save subtitles in any language,\n" +
        "  and see its metadata: views, engagement, tags, chapters, most-replayed moments and comments.\n" +
        "  Paste a channel (@handle) or playlist link to get a table of its videos with an outlier score.\n\n" +
        "Only download videos you own or have permission to use.",
        "VideoDesk help", MessageBoxButton.OK, MessageBoxImage.Information);

    public HomeViewModel Home { get; }
    public StudyViewModel Study { get; }
    public QueueViewModel Queue { get; }
    public HistoryViewModel History { get; }
    public SettingsViewModel Settings { get; }

    private int _selectedTab;
    public int SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (!Set(ref _selectedTab, value)) return;
            if (value == HistoryTab) History.RefreshFileStates();
            foreach (var name in new[] { nameof(IsHome), nameof(IsAdvanced), nameof(IsOtherPage), nameof(PageTitle), nameof(PageSubtitle) })
                OnPropertyChanged(name);
        }
    }

    private string? _banner;
    public string? Banner { get => _banner; set => Set(ref _banner, value); }

    private bool _bannerIsError;
    public bool BannerIsError { get => _bannerIsError; set => Set(ref _bannerIsError, value); }

    /// <summary>
    /// First-run setup: make sure yt-dlp, ffmpeg and deno exist (downloading only what this PC lacks),
    /// then fetch a link passed on the command line.
    /// </summary>
    public async Task InitializeAsync()
    {
        var failed = new List<string>();

        if (!_services.YtDlp.IsInstalled &&
            !await SetupStepAsync("yt-dlp", (p, ct) => _services.YtDlp.InstallAsync(p, ct)))
            failed.Add("yt-dlp");

        // Fetching a shared link shouldn't wait for the larger tools: yt-dlp alone can fetch.
        if (!string.IsNullOrWhiteSpace(Home.Url) && _services.YtDlp.IsInstalled)
            Home.FetchCommand.Execute(null);

        if (!ToolInstaller.HasFfmpeg &&
            !await SetupStepAsync($"ffmpeg ({ToolInstaller.FfmpegSize})", (p, ct) => _services.Tools.InstallFfmpegAsync(p, ct)))
            failed.Add("ffmpeg");

        if (!ToolInstaller.HasDeno &&
            !await SetupStepAsync($"deno ({ToolInstaller.DenoSize})", (p, ct) => _services.Tools.InstallDenoAsync(p, ct)))
            failed.Add("deno");

        if (failed.Count > 0)
        {
            Banner = $"Couldn't download {string.Join(" and ", failed)}. Check your internet connection, then use Settings → Tools.";
            BannerIsError = true;
        }
        else Banner = null;

        await Settings.RefreshAsync();
    }

    private async Task<bool> SetupStepAsync(string what, Func<IProgress<double>, CancellationToken, Task> install)
    {
        Banner = $"Setting up: downloading {what}…";
        BannerIsError = false;
        try
        {
            var progress = new Progress<double>(p => Banner = $"Setting up: downloading {what}… {p:P0}");
            await Task.Run(() => install(progress, CancellationToken.None));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Setup of {what} failed", ex);
            return false;
        }
    }
}
