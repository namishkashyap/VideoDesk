package app.videodesk.ui

import android.annotation.SuppressLint
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.webkit.JavascriptInterface
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.viewinterop.AndroidView
import app.videodesk.core.Share
import kotlinx.coroutines.flow.SharedFlow
import java.util.Locale

/** Called from the player page's JavaScript (on a binder thread); hops to the main thread. */
class PlayerBridge(private val onTime: (Double) -> Unit, private val onError: (Int) -> Unit) {
    private val main = Handler(Looper.getMainLooper())
    @JavascriptInterface fun time(seconds: Double) { main.post { onTime(seconds) } }
    @JavascriptInterface fun error(code: Int) { main.post { onError(code) } }
}

/**
 * YouTube's embedded player in a WebView, driven through the IFrame Player API. The page gets an https
 * origin (YouTube refuses to play in pages without one), reports the position four times a second and
 * listens for seeks.
 */
@SuppressLint("SetJavaScriptEnabled")
@Composable
fun YouTubePlayer(
    videoId: String,
    startSeconds: Double,
    seekRequests: SharedFlow<Double>,
    onTime: (Double) -> Unit,
    onError: (Int) -> Unit,
    modifier: Modifier = Modifier,
) {
    val time by rememberUpdatedState(onTime)
    val err by rememberUpdatedState(onError)
    val holder = remember { arrayOfNulls<WebView>(1) }

    AndroidView(
        modifier = modifier,
        factory = { ctx ->
            WebView(ctx).apply {
                setBackgroundColor(android.graphics.Color.BLACK)
                settings.javaScriptEnabled = true
                settings.domStorageEnabled = true
                settings.mediaPlaybackRequiresUserGesture = false
                addJavascriptInterface(PlayerBridge({ time(it) }, { err(it) }), "VideoDesk")
                webChromeClient = WebChromeClient()
                webViewClient = object : WebViewClient() {
                    // Links inside the player (YouTube logo, "Watch on YouTube") open in the YouTube app or browser.
                    override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                        if (!request.isForMainFrame) return false
                        Share.openUrl(ctx, request.url.toString())
                        return true
                    }
                }
                loadDataWithBaseURL("https://player.videodesk.example/", html(videoId, startSeconds), "text/html", "utf-8", null)
                holder[0] = this
            }
        },
        onRelease = { it.stopLoading(); it.destroy(); holder[0] = null },
    )

    LaunchedEffect(seekRequests) {
        seekRequests.collect { t -> holder[0]?.evaluateJavascript("seek(" + String.format(Locale.US, "%.3f", t) + ")", null) }
    }
}

private fun html(videoId: String, start: Double): String = """
<!doctype html>
<html>
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <meta name="referrer" content="strict-origin-when-cross-origin">
  <style>html,body{margin:0;height:100%;background:#000;overflow:hidden}#p{position:absolute;inset:0;width:100%;height:100%}</style>
</head>
<body>
  <div id="p"></div>
  <script>
    var player = null;
    function seek(t) { if (player && player.seekTo) { player.seekTo(t, true); player.playVideo(); } }
    function onYouTubeIframeAPIReady() {
      player = new YT.Player('p', {
        videoId: '${Uri.encode(videoId)}',
        playerVars: { autoplay: 1, start: ${start.toInt()}, rel: 0, playsinline: 1, origin: location.origin },
        events: {
          onReady: function (e) { e.target.playVideo(); },
          onError: function (e) { VideoDesk.error(e.data); }
        }
      });
      setInterval(function () {
        if (player && player.getCurrentTime && player.getPlayerState && player.getPlayerState() !== -1) VideoDesk.time(player.getCurrentTime());
      }, 250);
    }
    var tag = document.createElement('script');
    tag.src = 'https://www.youtube.com/iframe_api';
    tag.onerror = function () { VideoDesk.error(5); };
    document.head.appendChild(tag);
  </script>
</body>
</html>
""".trimIndent()
