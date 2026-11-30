using System.Windows.Data;

namespace TubeSaver;

public sealed class QueueViewModel : ObservableObject
{
    private readonly DownloadManager _manager;

    public QueueViewModel(DownloadManager manager)
    {
        _manager = manager;
        JobsView = CollectionViewSource.GetDefaultView(manager.Jobs);
        JobsView.Filter = o => o is DownloadJob j && Matches(j);

        CancelCommand = new RelayCommand(p => { if (p is DownloadJob j) _manager.Cancel(j); });
        RetryCommand = new RelayCommand(p => { if (p is DownloadJob j) _manager.Retry(j); });
        RemoveCommand = new RelayCommand(p => { if (p is DownloadJob j) _manager.Remove(j); });
        OpenCommand = new RelayCommand(p => { if (p is DownloadJob { FilePath: { } f }) OpenOrWarn(f); });
        ShowInFolderCommand = new RelayCommand(p => { if (p is DownloadJob { FilePath: { } f }) FileActions.ShowInFolder(f); });
        ClearFinishedCommand = new RelayCommand(_manager.ClearFinished, () => _manager.Jobs.Any(j => j.IsFinished));
        CancelAllCommand = new RelayCommand(_manager.CancelAll, () => _manager.ActiveCount > 0);

        _manager.Changed += () =>
        {
            JobsView.Refresh();
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(Header));
            OnPropertyChanged(nameof(IsEmpty));
            CommandManager.InvalidateRequerySuggested();
        };
    }

    public ICollectionView JobsView { get; }
    public IReadOnlyList<string> Filters { get; } = new[] { "All", "Active", "Completed", "Failed" };

    private string _filter = "All";
    public string Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value)) { JobsView.Refresh(); OnPropertyChanged(nameof(IsEmpty)); } }
    }

    public RelayCommand CancelCommand { get; }
    public RelayCommand RetryCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand ShowInFolderCommand { get; }
    public RelayCommand ClearFinishedCommand { get; }
    public RelayCommand CancelAllCommand { get; }

    public bool IsEmpty => !_manager.Jobs.Any(Matches);

    public string Header => _manager.ActiveCount > 0 ? $"Queue ({_manager.ActiveCount})" : "Queue";

    public string Summary
    {
        get
        {
            var jobs = _manager.Jobs;
            return $"{jobs.Count(j => j.CanCancel)} active · {jobs.Count(j => j.IsCompleted)} completed · {jobs.Count(j => j.IsFailed)} failed";
        }
    }

    private bool Matches(DownloadJob j) => Filter switch
    {
        "Active" => j.CanCancel,
        "Completed" => j.IsCompleted,
        "Failed" => j.State is JobState.Failed or JobState.Canceled,
        _ => true,
    };

    internal static void OpenOrWarn(string path)
    {
        if (File.Exists(path)) FileActions.Open(path);
        else MessageBox.Show("That file has been moved or deleted.", "VideoDesk", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}

public sealed class HistoryViewModel : ObservableObject
{
    private readonly HistoryService _history;

    public HistoryViewModel(HistoryService history)
    {
        _history = history;
        ItemsView = CollectionViewSource.GetDefaultView(history.Items);
        ItemsView.Filter = o => o is HistoryItem i && Matches(i);
        history.Items.CollectionChanged += (_, _) => NotifySummary();

        OpenCommand = new RelayCommand(p => { if (p is HistoryItem i) Open(i); });
        ShowInFolderCommand = new RelayCommand(p => { if (p is HistoryItem i) FileActions.ShowInFolder(i.FilePath); });
        CopyFileCommand = new RelayCommand(p => { if (p is HistoryItem i) CopyFile(i); });
        CopyLinkCommand = new RelayCommand(p => { if (p is HistoryItem i) Clipboard.SetText(i.Url); });
        DeleteFileCommand = new RelayCommand(p => { if (p is HistoryItem i) DeleteFile(i); });
        RemoveCommand = new RelayCommand(p => { if (p is HistoryItem i) _history.Remove(i); });
        ClearCommand = new RelayCommand(ClearAll, () => _history.Items.Count > 0);
    }

    public ICollectionView ItemsView { get; }

    private string _search = "";
    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) { ItemsView.Refresh(); NotifySummary(); } }
    }

    public RelayCommand OpenCommand { get; }
    public RelayCommand ShowInFolderCommand { get; }
    public RelayCommand CopyFileCommand { get; }
    public RelayCommand CopyLinkCommand { get; }
    public RelayCommand DeleteFileCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand ClearCommand { get; }

    public bool IsEmpty => !_history.Items.Any(Matches);

    public string Summary
    {
        get
        {
            var n = _history.Items.Count;
            var total = _history.Items.Where(i => i.FileExists).Sum(i => i.SizeBytes);
            return n == 0 ? "No downloads yet" : $"{n} download{(n == 1 ? "" : "s")} · {Fmt.Bytes(total)} on disk";
        }
    }

    public void RefreshFileStates()
    {
        foreach (var i in _history.Items) i.RefreshFileState();
        NotifySummary();
    }

    private bool Matches(HistoryItem i) =>
        string.IsNullOrWhiteSpace(Search) ||
        i.Title.Contains(Search, StringComparison.CurrentCultureIgnoreCase) ||
        i.Channel.Contains(Search, StringComparison.CurrentCultureIgnoreCase);

    private void NotifySummary()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void Open(HistoryItem item)
    {
        if (item.FileExists) { FileActions.Open(item.FilePath); return; }
        var r = MessageBox.Show("This file has been moved or deleted.\n\nRemove it from the history?", "VideoDesk",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (r == MessageBoxResult.Yes) _history.Remove(item);
    }

    private static void CopyFile(HistoryItem item)
    {
        if (!item.FileExists) { MessageBox.Show("This file has been moved or deleted.", "VideoDesk"); return; }
        FileActions.CopyFileToClipboard(item.FilePath);
    }

    private void DeleteFile(HistoryItem item)
    {
        var r = MessageBox.Show($"Delete this file from your PC?\n\n{item.FilePath}", "Delete file",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (r != MessageBoxResult.Yes) return;
        try
        {
            if (File.Exists(item.FilePath)) File.Delete(item.FilePath);
            // Subtitle files written next to the video share its base name.
            var dir = Path.GetDirectoryName(item.FilePath);
            var stem = Path.GetFileNameWithoutExtension(item.FilePath);
            if (dir != null && Directory.Exists(dir))
                foreach (var srt in Directory.EnumerateFiles(dir, "*.srt").Where(f => Path.GetFileName(f).StartsWith(stem + ".", StringComparison.Ordinal)))
                    File.Delete(srt);
            _history.Remove(item);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Couldn't delete the file: " + ex.Message, "VideoDesk", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearAll()
    {
        var r = MessageBox.Show("Clear the whole download history?\n\nYour downloaded files stay where they are.", "Clear history",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r == MessageBoxResult.Yes) _history.Clear();
    }
}
