using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace TubeSaver.Views;

/// <summary>
/// Advanced features page. The view model owns the data; this code-behind owns the player: starting it,
/// seeking when a timestamp is clicked, feeding its position back for "Follow playback", and scrolling
/// the transcript to the current line.
/// </summary>
public partial class StudyView : UserControl
{
    private StudyViewModel? _vm;

    public StudyView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as StudyViewModel);
        Player.TimeChanged += t => _vm?.UpdatePlaybackTime(t);
        Player.PlayerError += OnPlayerError;
        Unloaded += (_, _) => Player.Stop();
    }

    private StudyViewModel? Vm => _vm;
    private ChannelVideo? Current => VideoGrid.SelectedItem as ChannelVideo;

    private void Attach(StudyViewModel? vm)
    {
        if (_vm != null)
        {
            _vm.SeekRequested -= OnSeekRequested;
            _vm.FocusUrlRequested -= OnFocusUrl;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = vm;
        if (vm == null) return;
        vm.SeekRequested += OnSeekRequested;
        vm.FocusUrlRequested += OnFocusUrl;
        vm.PropertyChanged += OnVmPropertyChanged;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StudyViewModel.Video):
                ResetPlayer();
                break;
            case nameof(StudyViewModel.CurrentSegment):
                if (_vm is { FollowPlayback: true, CurrentSegment: { } seg } && _vm.TranscriptSearch.Trim().Length == 0)
                    ScrollToSegment(seg);
                break;
        }
    }

    private void ScrollToSegment(TranscriptSegment seg)
    {
        TranscriptList.ScrollIntoView(seg);
        // Keep the current line a little below the top rather than glued to the edge.
        if (TranscriptList.ItemContainerGenerator.ContainerFromItem(seg) is FrameworkElement row)
            row.BringIntoView(new Rect(0, -60, row.ActualWidth, row.ActualHeight + 160));
    }

    // ------------------------------------------------------------ player

    private void ResetPlayer()
    {
        Player.Stop();
        Player.Visibility = Visibility.Collapsed;
        PlayerMessage.Visibility = Visibility.Collapsed;
        PlayOverlay.Visibility = Visibility.Visible;
        DurationBadge.Visibility = Visibility.Visible;
        PosterShade.Visibility = Visibility.Visible;
    }

    private void PlayOverlay_Click(object sender, RoutedEventArgs e) => _ = StartPlayerAsync(0);

    private void OnSeekRequested(double seconds)
    {
        if (Player.IsActive) Player.Seek(seconds);
        else _ = StartPlayerAsync(seconds);
    }

    private async Task StartPlayerAsync(double seconds)
    {
        if (_vm?.Video is not { Id.Length: > 0 } video) return;
        PlayOverlay.Visibility = Visibility.Collapsed;
        DurationBadge.Visibility = Visibility.Collapsed;
        PosterShade.Visibility = Visibility.Collapsed;
        PlayerMessage.Visibility = Visibility.Collapsed;
        Player.Visibility = Visibility.Visible;
        try
        {
            await Player.PlayAsync(video.Id, seconds);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowPlayerMessage("Playing here needs the Microsoft Edge WebView2 Runtime, which isn't installed on this PC.");
        }
        catch (Exception ex)
        {
            Log.Error("Player failed", ex);
            ShowPlayerMessage("The player couldn't start: " + ex.Message);
        }
    }

    private void OnPlayerError(int code) => ShowPlayerMessage(code switch
    {
        101 or 150 => "The owner of this video doesn't allow it to be played outside YouTube.",
        100 => "This video isn't available (it may be private or removed).",
        2 => "YouTube didn't recognise this video.",
        _ => $"YouTube couldn't play this video here (error {code}).",
    });

    private void ShowPlayerMessage(string text)
    {
        Player.Stop();
        Player.Visibility = Visibility.Collapsed;
        PlayerMessageText.Text = text;
        PlayerMessage.Visibility = Visibility.Visible;
    }

    private void OnFocusUrl()
    {
        Dispatcher.BeginInvoke(() =>
        {
            UrlBox.Focus();
            UrlBox.SelectAll();
        });
    }

    // ------------------------------------------------------------ channel table

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double-click on a row, not on a column header or the scrollbar.
        var d = e.OriginalSource as DependencyObject;
        while (d != null && d is not DataGridRow) d = VisualTreeHelper.GetParent(d);
        if (d is DataGridRow { Item: ChannelVideo row } && Vm?.StudyRowCommand.CanExecute(row) == true)
            Vm.StudyRowCommand.Execute(row);
    }

    private void StudyRow_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { } row && Vm?.StudyRowCommand.CanExecute(row) == true) Vm.StudyRowCommand.Execute(row);
    }

    private void DownloadRows_Click(object sender, RoutedEventArgs e) => Vm?.DownloadRowsCommand.Execute(VideoGrid.SelectedItems);
    private void CopyTitle_Click(object sender, RoutedEventArgs e) => Vm?.CopyCommand.Execute(Current?.Title);
    private void CopyLink_Click(object sender, RoutedEventArgs e) => Vm?.CopyCommand.Execute(Current?.Url);
    private void OpenRow_Click(object sender, RoutedEventArgs e) => Vm?.OpenLinkCommand.Execute(Current?.Url);
}
