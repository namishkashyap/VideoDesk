namespace TubeSaver;

public sealed class DownloadJob : ObservableObject
{
    public DownloadJob(string url, string title, string channel, string? videoId, string? thumbnailUrl, double? duration, DownloadOptions options)
    {
        Url = url;
        Title = title;
        Channel = channel;
        VideoId = videoId;
        ThumbnailUrl = thumbnailUrl;
        DurationSeconds = duration;
        Options = options;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public string Url { get; }
    public string Title { get; }
    public string Channel { get; }
    public string? VideoId { get; }
    public string? ThumbnailUrl { get; }
    public double? DurationSeconds { get; }
    public DownloadOptions Options { get; }
    public DateTime CreatedAt { get; } = DateTime.Now;

    public string Subtitle => string.Join(" · ",
        new[] { Channel, Fmt.Duration(DurationSeconds), Options.Label }.Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>Per-job temp folder. Kept after a failure so a retry can resume partial files.</summary>
    public string TempDir => Path.Combine(AppPaths.JobsTempDir, Id.ToString("N"));

    internal CancellationTokenSource? Cts { get; set; }
    internal Process? Process { get; set; }

    private JobState _state = JobState.Queued;
    public JobState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            OnPropertyChanged(nameof(CanCancel));
            OnPropertyChanged(nameof(CanRetry));
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsCompleted));
            OnPropertyChanged(nameof(IsFailed));
            OnPropertyChanged(nameof(IsFinished));
            OnPropertyChanged(nameof(StateLabel));
        }
    }

    public bool CanCancel => State is JobState.Queued or JobState.Running;
    public bool CanRetry => State is JobState.Failed or JobState.Canceled;
    public bool IsRunning => State == JobState.Running;
    public bool IsCompleted => State == JobState.Completed;
    public bool IsFailed => State == JobState.Failed;
    public bool IsFinished => State is JobState.Completed or JobState.Failed or JobState.Canceled;

    public string StateLabel => State switch
    {
        JobState.Queued => "Queued",
        JobState.Running => "Active",
        JobState.Completed => "Completed",
        JobState.Failed => "Failed",
        _ => "Canceled",
    };

    private double _progress;
    public double Progress { get => _progress; set => Set(ref _progress, value); }

    private bool _isIndeterminate = true;
    public bool IsIndeterminate { get => _isIndeterminate; set => Set(ref _isIndeterminate, value); }

    private string _statusText = "Waiting in queue…";
    public string StatusText { get => _statusText; set => Set(ref _statusText, value); }

    private string _detailText = "";
    public string DetailText { get => _detailText; set => Set(ref _detailText, value); }

    private string? _errorMessage;
    public string? ErrorMessage { get => _errorMessage; set => Set(ref _errorMessage, value); }

    private string? _filePath;
    public string? FilePath { get => _filePath; set => Set(ref _filePath, value); }

    private long _sizeBytes;
    public long SizeBytes { get => _sizeBytes; set => Set(ref _sizeBytes, value); }

    private ImageSource? _thumbnail;
    public ImageSource? Thumbnail { get => _thumbnail; set => Set(ref _thumbnail, value); }
}
