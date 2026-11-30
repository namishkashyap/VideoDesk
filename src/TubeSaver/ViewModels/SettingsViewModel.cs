using System.Reflection;
using Microsoft.Win32;

namespace TubeSaver;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppServices _services;
    private AppSettings S => _services.Settings.Current;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        UpdateCommand = new AsyncRelayCommand(UpdateAsync, () => !IsBusy && _services.YtDlp.IsInstalled);
        InstallCommand = new AsyncRelayCommand(InstallAsync, () => !IsBusy);
        InstallFfmpegCommand = new AsyncRelayCommand(
            () => InstallToolAsync("ffmpeg", ToolInstaller.FfmpegSize, (p, ct) => _services.Tools.InstallFfmpegAsync(p, ct)), () => !IsToolBusy);
        InstallDenoCommand = new AsyncRelayCommand(
            () => InstallToolAsync("deno", ToolInstaller.DenoSize, (p, ct) => _services.Tools.InstallDenoAsync(p, ct)), () => !IsToolBusy);
        BrowseFolderCommand = new RelayCommand(BrowseFolder);
        OpenFolderCommand = new RelayCommand(() => { Directory.CreateDirectory(DownloadFolder); FileActions.ShowInFolder(DownloadFolder); });
        ResetFolderCommand = new RelayCommand(() => { S.DownloadFolder = null; Save(); OnPropertyChanged(nameof(DownloadFolder)); });
        OpenDataFolderCommand = new RelayCommand(() => FileActions.ShowInFolder(AppPaths.DataDir));
        OpenToolsFolderCommand = new RelayCommand(() => FileActions.ShowInFolder(AppPaths.ToolsDir));
    }

    public AsyncRelayCommand UpdateCommand { get; }
    public AsyncRelayCommand InstallCommand { get; }
    public AsyncRelayCommand InstallFfmpegCommand { get; }
    public AsyncRelayCommand InstallDenoCommand { get; }
    public RelayCommand BrowseFolderCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand ResetFolderCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }
    public RelayCommand OpenToolsFolderCommand { get; }

    public IReadOnlyList<Choice<VideoQuality>> Qualities => DownloadOptions.QualityChoices;
    public IReadOnlyList<Choice<AudioFormat>> AudioFormats => DownloadOptions.AudioChoices;
    public IReadOnlyList<int> ConcurrencyChoices { get; } = new[] { 1, 2, 3, 4, 5 };
    public IReadOnlyList<string> Themes { get; } = new[] { "System", "Light", "Dark" };
    public IReadOnlyList<Choice<string>> Channels { get; } = new[]
    {
        new Choice<string>("stable", "Stable (recommended)"),
        new Choice<string>("nightly", "Nightly (fixes land here first)"),
    };

    public string AppVersion { get; } =
        (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0").Split('+')[0];

    private string _ytDlpVersion = "checking…";
    public string YtDlpVersion { get => _ytDlpVersion; private set => Set(ref _ytDlpVersion, value); }

    private string? _updateStatus;
    public string? UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }

    public bool IsInstalled => _services.YtDlp.IsInstalled;

    public string FfmpegStatus => AppPaths.FindFfmpeg() is { } f ? f : "Not found. Needed to merge video and audio and to convert to MP3.";
    public string DenoStatus => AppPaths.FindDeno() is { } d ? d : "Not found. Without it YouTube may hide some formats or refuse downloads.";
    public bool HasFfmpeg => ToolInstaller.HasFfmpeg;
    public bool HasDeno => ToolInstaller.HasDeno;

    private bool _isToolBusy;
    public bool IsToolBusy { get => _isToolBusy; private set => Set(ref _isToolBusy, value); }

    private string? _toolStatus;
    public string? ToolStatus { get => _toolStatus; private set => Set(ref _toolStatus, value); }
    public string ToolsFolder => AppPaths.ToolsDir;
    public string DataFolder => AppPaths.DataDir;

    public string DownloadFolder => _services.Settings.DownloadFolder;

    public string UpdateChannel
    {
        get => S.UpdateChannel;
        set { S.UpdateChannel = value; Save(); OnPropertyChanged(); }
    }

    public bool DefaultIsVideo
    {
        get => S.DefaultKind == DownloadKind.Video;
        set { S.DefaultKind = value ? DownloadKind.Video : DownloadKind.Audio; Save(); OnPropertyChanged(); OnPropertyChanged(nameof(DefaultIsAudio)); }
    }
    public bool DefaultIsAudio { get => !DefaultIsVideo; set => DefaultIsVideo = !value; }

    public VideoQuality DefaultQuality
    {
        get => S.DefaultQuality;
        set { S.DefaultQuality = value; Save(); OnPropertyChanged(); }
    }

    public AudioFormat DefaultAudioFormat
    {
        get => S.DefaultAudioFormat;
        set { S.DefaultAudioFormat = value; Save(); OnPropertyChanged(); }
    }

    public bool Subtitles { get => S.Subtitles; set { S.Subtitles = value; Save(); OnPropertyChanged(); } }
    public bool EmbedThumbnail { get => S.EmbedThumbnail; set { S.EmbedThumbnail = value; Save(); OnPropertyChanged(); } }
    public bool EmbedMetadata { get => S.EmbedMetadata; set { S.EmbedMetadata = value; Save(); OnPropertyChanged(); } }

    public int MaxConcurrentDownloads
    {
        get => S.MaxConcurrentDownloads;
        set { S.MaxConcurrentDownloads = Math.Clamp(value, 1, 5); Save(); OnPropertyChanged(); }
    }

    public string Theme
    {
        get => S.Theme;
        set { S.Theme = value; Save(); ThemeHelper.Apply(value); OnPropertyChanged(); }
    }

    private void Save() => _services.Settings.Save();

    public async Task RefreshAsync()
    {
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(FfmpegStatus));
        OnPropertyChanged(nameof(DenoStatus));
        OnPropertyChanged(nameof(HasFfmpeg));
        OnPropertyChanged(nameof(HasDeno));
        YtDlpVersion = "checking…";
        YtDlpVersion = await Task.Run(_services.YtDlp.GetVersionAsync) ?? (IsInstalled ? "unknown (couldn't run yt-dlp)" : "not installed");
    }

    private async Task UpdateAsync()
    {
        IsBusy = true;
        UpdateStatus = "Checking for a newer yt-dlp…";
        try
        {
            var channel = UpdateChannel;
            var r = await Task.Run(() => _services.YtDlp.UpdateAsync(channel));
            YtDlpVersion = r.After ?? "unknown";
            if (!r.Success)
                UpdateStatus = "Update failed: " + (ErrorMapper.LastErrorLine(r.Output) ?? r.Output.Split('\n').LastOrDefault()?.Trim() ?? "unknown error");
            else if (r.Before == r.After)
                UpdateStatus = $"Already up to date: {r.After} ({channel}).";
            else
                UpdateStatus = $"Updated: {r.Before ?? "?"} → {r.After}";
        }
        catch (Exception ex)
        {
            Log.Error("Update failed", ex);
            UpdateStatus = "Update failed: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task InstallAsync()
    {
        IsBusy = true;
        UpdateStatus = "Downloading yt-dlp from GitHub…";
        try
        {
            await _services.YtDlp.InstallAsync(new Progress<double>(p => UpdateStatus = $"Downloading yt-dlp from GitHub… {p:P0}"), CancellationToken.None);
            UpdateStatus = "yt-dlp installed.";
        }
        catch (Exception ex)
        {
            Log.Error("Install failed", ex);
            UpdateStatus = "Couldn't download yt-dlp: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            await RefreshAsync();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task InstallToolAsync(string name, string size, Func<IProgress<double>, CancellationToken, Task> install)
    {
        IsToolBusy = true;
        ToolStatus = $"Downloading {name} ({size})…";
        CommandManager.InvalidateRequerySuggested();
        try
        {
            var progress = new Progress<double>(p => ToolStatus = $"Downloading {name} ({size})… {p:P0}");
            await Task.Run(() => install(progress, CancellationToken.None));
            ToolStatus = $"{name} installed.";
        }
        catch (Exception ex)
        {
            Log.Error($"Install of {name} failed", ex);
            ToolStatus = $"Couldn't download {name}: {ex.Message}";
        }
        finally
        {
            IsToolBusy = false;
            OnPropertyChanged(nameof(FfmpegStatus));
            OnPropertyChanged(nameof(DenoStatus));
            OnPropertyChanged(nameof(HasFfmpeg));
            OnPropertyChanged(nameof(HasDeno));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose where VideoDesk saves downloads" };
        if (Directory.Exists(DownloadFolder)) dialog.InitialDirectory = DownloadFolder;
        if (dialog.ShowDialog() != true) return;
        S.DownloadFolder = dialog.FolderName;
        Save();
        OnPropertyChanged(nameof(DownloadFolder));
    }
}
