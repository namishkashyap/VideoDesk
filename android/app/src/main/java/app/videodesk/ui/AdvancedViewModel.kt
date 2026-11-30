package app.videodesk.ui

import android.app.Application
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.videodesk.VideoDeskApp
import app.videodesk.core.CaptionTrack
import app.videodesk.core.Fmt
import app.videodesk.core.MediaInfo
import app.videodesk.core.MediaSaver
import app.videodesk.core.Share
import app.videodesk.core.TranscriptCue
import app.videodesk.core.TranscriptExport
import app.videodesk.core.TranscriptSegment
import app.videodesk.core.Transcripts
import app.videodesk.core.UrlTools
import app.videodesk.core.YtdlException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

enum class Pane { Transcript, Subtitles, Metadata }

/** Advanced features: player, transcript (search, follow playback, export), subtitles and metadata. */
class AdvancedViewModel(app: Application) : AndroidViewModel(app) {
    private val services = (app as VideoDeskApp).services
    private var loadJob: Job? = null
    private var transcriptJob: Job? = null

    var url by mutableStateOf("")
    var busy by mutableStateOf(false)
        private set
    var error by mutableStateOf<String?>(null)
        private set
    var message by mutableStateOf<String?>(null)
        private set
    var savedUri by mutableStateOf<Pair<String, String>?>(null)
        private set
    var working by mutableStateOf<String?>(null)
        private set

    var video by mutableStateOf<MediaInfo?>(null)
        private set
    /** A playlist or channel link shows its videos; tapping one opens it. */
    var list by mutableStateOf<MediaInfo?>(null)
        private set
    private var lastList: MediaInfo? = null

    var pane by mutableStateOf(Pane.Transcript)

    var track by mutableStateOf<CaptionTrack?>(null)
        private set
    var segments by mutableStateOf<List<TranscriptSegment>>(emptyList())
        private set
    private var cues: List<TranscriptCue> = emptyList()
    var transcriptStatus by mutableStateOf<String?>(null)
        private set
    var transcriptLoading by mutableStateOf(false)
        private set
    var search by mutableStateOf("")
    var followPlayback by mutableStateOf(true)
    var currentIndex by mutableIntStateOf(-1)
        private set
    var exportFormat by mutableStateOf(TranscriptExport.TXT)
    var timestamps by mutableStateOf(true)
    var subtitleSearch by mutableStateOf("")

    /** Seconds to jump to; the player starts at this point if it isn't playing yet. */
    private val _seek = MutableSharedFlow<Double>(extraBufferCapacity = 1, onBufferOverflow = BufferOverflow.DROP_OLDEST)
    val seekRequests: SharedFlow<Double> = _seek
    var playerActive by mutableStateOf(false)
    var playerStart by mutableStateOf(0.0)
        private set
    var playerError by mutableStateOf<String?>(null)

    val isEditing get() = video == null && list == null
    val visibleSegments: List<TranscriptSegment>
        get() = search.trim().let { q -> if (q.isEmpty()) segments else segments.filter { it.text.contains(q, ignoreCase = true) } }

    fun openUrl(link: String) {
        val normalized = UrlTools.normalize(link) ?: link
        if (normalized == url && (video != null || list != null)) return
        url = normalized
        analyze()
    }

    fun paste() {
        val text = Share.clipboardText(getApplication()) ?: return
        url = UrlTools.normalize(text) ?: text.trim()
        if (UrlTools.normalize(text) != null) analyze()
    }

    fun analyze(keepList: Boolean = false) {
        error = null; message = null; savedUri = null
        val normalized = UrlTools.normalize(url)
        if (normalized == null) { error = "Paste a link to a video, a playlist or a channel."; return }
        url = normalized
        loadJob?.cancel()
        loadJob = viewModelScope.launch {
            busy = true
            showVideo(null)
            if (!keepList) { list = null; lastList = null }
            try {
                val info = services.ytdl.fetch(normalized)
                if (info.isPlaylist) { list = info; lastList = info } else { list = null; showVideo(info) }
            } catch (e: CancellationException) {
                throw e
            } catch (e: YtdlException) {
                error = e.message
            } catch (e: Exception) {
                error = "Something went wrong: ${e.message}"
            } finally {
                busy = false
            }
        }
    }

    fun openEntry(entryUrl: String) { url = entryUrl; analyze(keepList = true) }

    fun backToList() { lastList?.let { showVideo(null); list = it; url = it.url } }
    val canGoBack get() = video != null && lastList != null

    fun changeVideo() {
        loadJob?.cancel(); transcriptJob?.cancel()
        showVideo(null); list = null; lastList = null
        error = null; message = null; savedUri = null
    }

    private fun showVideo(v: MediaInfo?) {
        video = v
        transcriptJob?.cancel()
        segments = emptyList(); cues = emptyList(); currentIndex = -1
        search = ""; subtitleSearch = ""; pane = Pane.Transcript
        playerActive = false; playerStart = 0.0; playerError = null
        transcriptStatus = null; transcriptLoading = false
        track = null
        if (v != null) {
            val t = Transcripts.defaultTrack(v.captions, v.language)
            if (t == null) transcriptStatus = "This video has no captions, so there's no transcript." else selectTrack(t)
        }
    }

    fun selectTrack(t: CaptionTrack) {
        val v = video ?: return
        track = t
        transcriptJob?.cancel()
        segments = emptyList(); cues = emptyList(); currentIndex = -1
        transcriptJob = viewModelScope.launch {
            transcriptLoading = true
            transcriptStatus = "Loading transcript…"
            try {
                cues = services.ytdl.fetchCues(v.url, t, v.rawJson)
                segments = Transcripts.merge(cues)
                transcriptStatus = null
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                transcriptStatus = e.message ?: "Couldn't load the transcript."
            } finally {
                transcriptLoading = false
            }
        }
    }

    /** The player reports its position a few times a second. */
    fun onPlaybackTime(seconds: Double) {
        val list = segments
        if (list.isEmpty()) return
        var lo = 0; var hi = list.size - 1; var found = -1
        while (lo <= hi) {
            val mid = (lo + hi) / 2
            if (list[mid].start <= seconds + 0.25) { found = mid; lo = mid + 1 } else hi = mid - 1
        }
        if (found != currentIndex) currentIndex = found
    }

    fun seek(seconds: Double) {
        if (!playerActive) { playerStart = seconds; playerError = null; playerActive = true }
        else _seek.tryEmit(seconds)
    }

    fun play() { playerStart = 0.0; playerError = null; playerActive = true }

    fun onPlayerError(code: Int) {
        playerActive = false
        playerError = when (code) {
            101, 150 -> "The owner of this video doesn't allow it to be played outside YouTube."
            100 -> "This video isn't available (it may be private or removed)."
            else -> "YouTube couldn't play this video here (error $code)."
        }
    }

    private fun header(v: MediaInfo, t: CaptionTrack) = "${v.title}\n${v.url}\n${t.label}\n\n"

    fun copyTranscript() {
        Share.copy(getApplication(), Transcripts.toText(segments, timestamps), "Transcript copied")
    }

    fun shareTranscript() {
        val v = video ?: return
        Share.shareText(getApplication(), Transcripts.toText(segments, timestamps), v.title)
    }

    fun exportTranscript() {
        val v = video ?: return
        val t = track ?: return
        save("Saving transcript…") {
            val text = Transcripts.export(exportFormat, cues, segments, timestamps, header(v, t))
            MediaSaver.saveText(getApplication(), Fmt.safeFileName("${v.title} [${v.id}].${t.lang}") + exportFormat.ext, text, "Transcripts") to exportFormat.mime
        }
    }

    fun saveSubtitles(t: CaptionTrack, vtt: Boolean) {
        val v = video ?: return
        save("Downloading ${t.label} subtitles…") {
            val c = if (t == track && cues.isNotEmpty()) cues else services.ytdl.fetchCues(v.url, t, v.rawJson)
            val fmt = if (vtt) TranscriptExport.VTT else TranscriptExport.SRT
            val text = if (vtt) Transcripts.toVtt(c) else Transcripts.toSrt(c)
            MediaSaver.saveText(getApplication(), Fmt.safeFileName("${v.title} [${v.id}].${t.lang}") + fmt.ext, text, "Subtitles") to fmt.mime
        }
    }

    fun saveThumbnail() {
        val v = video ?: return
        save("Saving thumbnail…") { app.videodesk.core.ThumbnailSaver.save(getApplication(), v) }
    }

    private fun save(status: String, action: suspend () -> Pair<android.net.Uri, String>) {
        viewModelScope.launch {
            working = status; error = null; message = null; savedUri = null
            try {
                val (uri, mime) = withContext(Dispatchers.IO) { action() }
                savedUri = uri.toString() to mime
                message = "Saved to Downloads/VideoDesk"
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                error = e.message ?: "Couldn't save."
            } finally {
                working = null
            }
        }
    }

    fun dismissMessage() { message = null; savedUri = null }
}
