using System.Windows.Shell;
using System.Windows.Threading;

namespace TubeSaver;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _taskbarTimer;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        TaskbarItemInfo = new TaskbarItemInfo();

        _taskbarTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _taskbarTimer.Tick += (_, _) => UpdateTaskbar();
        _taskbarTimer.Start();

        ContentRendered += OnContentRendered;
    }

    private async void OnContentRendered(object? sender, EventArgs e)
    {
        var settings = App.Services.Settings;
        if (!settings.Current.NoticeAccepted)
        {
            MessageBox.Show(this,
                "Only download videos you own or have permission to use.\n\n" +
                "VideoDesk runs entirely on this PC. It has no ads, no analytics and no servers.",
                "Before you start", MessageBoxButton.OK, MessageBoxImage.Information);
            settings.Current.NoticeAccepted = true;
            settings.Save();
        }
        await _vm.InitializeAsync();
    }

    /// <summary>Shows overall progress on the taskbar button and in the title, like a download notification.</summary>
    private void UpdateTaskbar()
    {
        var running = App.Services.Downloads.Jobs.Where(j => j.IsRunning).ToList();
        if (running.Count == 0)
        {
            TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
            Title = "VideoDesk";
            return;
        }
        var measurable = running.Where(j => !j.IsIndeterminate).ToList();
        if (measurable.Count == 0)
        {
            TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Indeterminate;
            Title = $"VideoDesk: {running.Count} downloading";
            return;
        }
        var avg = measurable.Average(j => j.Progress);
        TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal;
        TaskbarItemInfo.ProgressValue = avg / 100.0;
        var first = running[0];
        Title = running.Count == 1 && first.DetailText.Length > 0
            ? $"VideoDesk: {first.DetailText}"
            : $"VideoDesk: {running.Count} downloading ({avg:0}%)";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        var downloads = App.Services.Downloads;
        var active = downloads.ActiveCount;
        if (active > 0)
        {
            var r = MessageBox.Show(this,
                $"{active} download{(active == 1 ? " is" : "s are")} still running or queued.\n\nQuit and cancel {(active == 1 ? "it" : "them")}?",
                "VideoDesk", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) { e.Cancel = true; return; }
            downloads.KillAll();
        }
        _taskbarTimer.Stop();
        base.OnClosing(e);
    }
}
