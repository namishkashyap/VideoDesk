using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace TubeSaver.Views;

/// <summary>
/// YouTube's embedded player in a WebView2, driven through the IFrame Player API. The page is served from a
/// virtual https host (YouTube refuses to play in pages without an origin), reports the playback position
/// a few times a second, and can be told to seek. Created on first play, so analysing a video costs nothing.
/// Browser data (cookies, cache) lives in data\webview2 next to the app.
/// </summary>
public sealed class YouTubePlayer : Border
{
    private const string Host = "player.videodesk.example";
    private static Task<CoreWebView2Environment>? _environment;

    private WebView2? _web;
    private string? _videoId;
    private bool _loaded;

    public event Action<double>? TimeChanged;
    /// <summary>YouTube's error code: 2 bad id, 5 HTML5 error, 100 not found, 101/150 embedding disabled by the owner, 153 no referrer.</summary>
    public event Action<int>? PlayerError;

    public bool IsActive => _web != null;

    public YouTubePlayer()
    {
        Background = Brushes.Black;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Pause(); };
    }

    public async Task PlayAsync(string videoId, double startSeconds)
    {
        if (_web?.CoreWebView2 != null && _videoId == videoId && _loaded)
        {
            Seek(startSeconds);
            return;
        }
        Stop();
        _videoId = videoId;
        var web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
        _web = web;
        Child = web;

        _environment ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.DataDir, "webview2"),
            new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
        var env = await _environment;
        await web.EnsureCoreWebView2Async(env);
        if (!ReferenceEquals(_web, web)) return; // stopped or replaced while starting

        var core = web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsZoomControlEnabled = false;

        var dir = Path.Combine(AppPaths.DataDir, "player");
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, "player.html"), Html);
        core.SetVirtualHostNameToFolderMapping(Host, dir, CoreWebView2HostResourceAccessKind.Allow);

        core.WebMessageReceived += OnMessage;
        // "Watch on YouTube" and similar links open in the normal browser, not inside the app.
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase)) FileActions.Open(e.Uri);
        };
        _loaded = true;
        web.Source = new Uri($"https://{Host}/player.html?v={Uri.EscapeDataString(videoId)}&t={(int)Math.Max(0, startSeconds)}");
    }

    public void Seek(double seconds)
    {
        if (_web?.CoreWebView2 == null) return;
        _ = _web.CoreWebView2.ExecuteScriptAsync("seek(" + seconds.ToString("0.###", CultureInfo.InvariantCulture) + ")");
    }

    public void Pause()
    {
        if (_web?.CoreWebView2 == null) return;
        _ = _web.CoreWebView2.ExecuteScriptAsync("pause()");
    }

    public void Stop()
    {
        _loaded = false;
        _videoId = null;
        if (_web == null) return;
        var web = _web;
        _web = null;
        Child = null;
        try { web.Dispose(); } catch { }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();
            var value = root.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
            if (type == "time") TimeChanged?.Invoke(value);
            else if (type == "error") PlayerError?.Invoke((int)value);
        }
        catch { /* malformed message */ }
    }

    private const string Html = """
        <!doctype html>
        <html>
        <head>
          <meta charset="utf-8">
          <meta name="referrer" content="strict-origin-when-cross-origin">
          <style>html,body{margin:0;height:100%;background:#000;overflow:hidden}#p{position:absolute;inset:0;width:100%;height:100%}</style>
        </head>
        <body>
          <div id="p"></div>
          <script>
            var q = new URLSearchParams(location.search);
            var player = null;
            function post(type, value) { window.chrome.webview.postMessage(JSON.stringify({ type: type, value: value })); }
            function seek(t) { if (player && player.seekTo) { player.seekTo(t, true); player.playVideo(); } }
            function pause() { if (player && player.pauseVideo) player.pauseVideo(); }
            function onYouTubeIframeAPIReady() {
              player = new YT.Player('p', {
                videoId: q.get('v'),
                playerVars: { autoplay: 1, start: parseInt(q.get('t') || '0', 10), rel: 0, playsinline: 1, origin: location.origin },
                events: {
                  onReady: function (e) { e.target.playVideo(); },
                  onError: function (e) { post('error', e.data); }
                }
              });
              setInterval(function () {
                if (player && player.getCurrentTime && player.getPlayerState && player.getPlayerState() !== -1) post('time', player.getCurrentTime());
              }, 250);
            }
            var tag = document.createElement('script');
            tag.src = 'https://www.youtube.com/iframe_api';
            tag.onerror = function () { post('error', 5); };
            document.head.appendChild(tag);
          </script>
        </body>
        </html>
        """;
}
