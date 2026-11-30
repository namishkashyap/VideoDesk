package app.videodesk.ui

import android.app.Application
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.videodesk.VideoDeskApp
import app.videodesk.core.AudioFormat
import app.videodesk.core.CaptionTrack
import app.videodesk.core.DownloadOptions
import app.videodesk.core.Fmt
import app.videodesk.core.MediaInfo
import app.videodesk.core.MediaSaver
import app.videodesk.core.Output
import app.videodesk.core.Quality
import app.videodesk.core.Share
import app.videodesk.core.TranscriptExport
import app.videodesk.core.Transcripts
import app.videodesk.core.UrlTools
import app.videodesk.core.YtdlException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** The downloader page: paste a link, analyze it, choose Video, Audio or Transcript, download. */
class HomeViewModel(app: Application) : AndroidViewModel(app) {
    private val services = (app as VideoDeskApp).services
    private var fetchJob: Job? = null

    var url by mutableStateOf("")
        private set
    var fetching by mutableStateOf(false)
        private set
    var saving by mutableStateOf(false)
        private set
    var error by mutableStateOf<String?>(null)
        private set
    var message by mutableStateOf<String?>(null)
        private set
    var savedUri by mutableStateOf<Pair<String, String>?>(null)
        private set
    var showProgressLink by mutableStateOf(false)
        private set
    var info by mutableStateOf<MediaInfo?>(null)
        private set
    var selected by mutableStateOf<Set<String>>(emptySet())

    var output by mutableStateOf(Output.Video)
    var quality by mutableStateOf(Quality.Best)
    var audioFormat by mutableStateOf(AudioFormat.Mp3)
    var track by mutableStateOf<CaptionTrack?>(null)
    var transcriptFormat by mutableStateOf(TranscriptExport.TXT)
    var timestamps by mutableStateOf(true)
    var subtitles by mutableStateOf(false)
    var embedThumbnail by mutableStateOf(true)
    var embedMetadata by mutableStateOf(true)

    init { applyDefaults() }

    private fun applyDefaults() {
        val o = services.settings.defaultOptions()
        output = if (o.output == Output.Audio) Output.Audio else Output.Video
        quality = o.quality
        audioFormat = o.audioFormat
        subtitles = o.subtitles
        embedThumbnail = o.embedThumbnail
        embedMetadata = o.embedMetadata
    }

    fun onUrlChange(value: String) {
        url = value
        fetchJob?.cancel()
        info = null
        error = null
        message = null
        savedUri = null
        showProgressLink = false
    }

    val isPlaylist get() = info?.isPlaylist == true
    val isSingle get() = info?.isPlaylist == false
    val canTranscript get() = info == null || (isSingle && info!!.captions.isNotEmpty())

    /** Only the qualities this video actually has (plus "Best available"). */
    val qualities: List<Quality>
        get() = Quality.entries.filter { q -> val max = info?.maxHeight; max == null || q.maxHeight == null || q.maxHeight <= max }

    val infoLine: String
        get() {
            val i = info ?: return ""
            return if (i.isPlaylist) listOf(i.channel, "${i.entries.size} video${if (i.entries.size == 1) "" else "s"}").filter { it.isNotBlank() }.joinToString(" · ")
            else listOf(i.channel, i.durationText, i.qualityText).filter { it.isNotBlank() }.joinToString(" · ")
        }

    val buttonText: String
        get() = when {
            output == Output.Transcript -> "Download transcript"
            !isPlaylist -> if (output == Output.Video) "Download video" else "Download audio"
            output == Output.Video -> if (selected.size == 1) "Download 1 video" else "Download ${selected.size} videos"
            else -> "Download audio (${selected.size})"
        }

    val sizeText: String
        get() {
            if (output == Output.Transcript)
                return if (transcriptFormat == TranscriptExport.TXT) "TXT · ${if (timestamps) "with timestamps" else "plain text"}"
                else "${transcriptFormat.name} · with timing"
            val format = if (output == Output.Video) "MP4" else if (audioFormat == AudioFormat.Mp3) "MP3 · 192 kbps" else "M4A"
            val i = info ?: return format
            if (i.isPlaylist) return "$format · ${selected.size} video${if (selected.size == 1) "" else "s"}"
            val bytes = i.estimateSize(output, quality, audioFormat)
            return if (bytes != null && bytes > 0) "$format · About ${Fmt.bytes(bytes)}" else format
        }

    val canDownload: Boolean
        get() = info != null && !fetching && !saving && when {
            output == Output.Transcript -> isSingle && track != null
            isPlaylist -> selected.isNotEmpty()
            else -> true
        }

    fun paste() {
        val text = Share.clipboardText(getApplication())
        if (text.isNullOrBlank()) { error = "The clipboard is empty."; return }
        val normalized = UrlTools.normalize(text)
        onUrlChange(normalized ?: text.trim())
        if (normalized != null) analyze()
    }

    /** From "Share → VideoDesk" or the Advanced page's Download button. */
    fun openShared(link: String) {
        onUrlChange(link)
        analyze()
    }

    fun analyze() {
        error = null
        message = null
        val normalized = UrlTools.normalize(url)
        if (normalized == null) {
            error = "That doesn't look like a link. Paste a YouTube video or playlist URL (for example https://youtu.be/…)."
            return
        }
        url = normalized
        fetchJob?.cancel()
        fetchJob = viewModelScope.launch {
            fetching = true
            info = null
            try {
                val result = services.ytdl.fetch(normalized)
                applyDefaults()
                info = result
                selected = result.entries.filter { it.available }.map { it.url }.toSet()
                track = Transcripts.defaultTrack(result.captions, result.language)
                if (output == Output.Transcript && !canTranscript) output = Output.Video
                if (result.maxHeight != null && (quality.maxHeight ?: 0) > result.maxHeight) quality = Quality.Best
                if (result.isPlaylist && result.entries.isEmpty()) error = "This playlist is empty, or its videos aren't available."
            } catch (e: CancellationException) {
                throw e
            } catch (e: YtdlException) {
                error = e.message
            } catch (e: Exception) {
                error = "Something went wrong while analyzing this link: ${e.message}"
            } finally {
                fetching = false
            }
        }
    }

    fun cancelFetch() { fetchJob?.cancel(); fetching = false }

    fun toggle(entryUrl: String) { selected = if (entryUrl in selected) selected - entryUrl else selected + entryUrl }

    fun selectAll(on: Boolean) { selected = if (on) info?.entries?.filter { it.available }?.map { it.url }?.toSet().orEmpty() else emptySet() }

    fun download() {
        val i = info ?: return
        error = null; message = null; savedUri = null; showProgressLink = false
        if (output == Output.Transcript) { saveTranscript(i); return }
        val options = DownloadOptions(output, quality, audioFormat, subtitles, embedThumbnail, embedMetadata)
        val d = services.downloads
        val count = if (i.isPlaylist) {
            i.entries.filter { it.url in selected }.onEach { e -> d.enqueue(e.url, e.title, e.channel, e.id, e.thumbnail, e.duration, options) }.size
        } else {
            d.enqueue(i.url, i.title, i.channel, i.id, i.thumbnail, i.duration, options); 1
        }
        if (count == 0) { error = "Select at least one video."; return }
        message = if (count == 1) "Download started." else "$count downloads started."
        showProgressLink = true
    }

    private fun saveTranscript(i: MediaInfo) {
        val t = track ?: return
        viewModelScope.launch {
            saving = true
            try {
                val cues = services.ytdl.fetchCues(i.url, t, i.rawJson)
                val segments = Transcripts.merge(cues)
                val text = Transcripts.export(transcriptFormat, cues, segments, timestamps, "${i.title}\n${i.url}\n${t.label}\n\n")
                val name = Fmt.safeFileName("${i.title} [${i.id}].${t.lang}") + transcriptFormat.ext
                val uri = withContext(Dispatchers.IO) { MediaSaver.saveText(getApplication(), name, text, "Transcripts") }
                savedUri = uri.toString() to transcriptFormat.mime
                message = "Transcript saved to Downloads/VideoDesk/Transcripts"
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                error = e.message ?: "Couldn't save the transcript."
            } finally {
                saving = false
            }
        }
    }

    var thumbSaving by mutableStateOf(false)
        private set

    /** Saves the video's thumbnail (largest size YouTube has) to Downloads/VideoDesk/Thumbnails. */
    fun saveThumbnail() {
        val i = info ?: return
        if (i.isPlaylist || thumbSaving) return
        error = null; message = null; savedUri = null; showProgressLink = false
        viewModelScope.launch {
            thumbSaving = true
            try {
                val (uri, mime) = app.videodesk.core.ThumbnailSaver.save(getApplication(), i)
                savedUri = uri.toString() to mime
                message = "Thumbnail saved to Downloads/VideoDesk/Thumbnails"
                android.widget.Toast.makeText(getApplication(), "Thumbnail saved", android.widget.Toast.LENGTH_SHORT).show()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                error = e.message ?: "Couldn't save the thumbnail."
            } finally {
                thumbSaving = false
            }
        }
    }

    fun clear() {
        onUrlChange("")
        applyDefaults()
    }
}
