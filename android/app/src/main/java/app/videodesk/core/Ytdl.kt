package app.videodesk.core

import android.content.Context
import com.yausername.ffmpeg.FFmpeg
import com.yausername.youtubedl_android.YoutubeDL
import com.yausername.youtubedl_android.YoutubeDLException
import com.yausername.youtubedl_android.YoutubeDLRequest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.util.UUID

/**
 * Runs yt-dlp through youtubedl-android (bundled Python, ffmpeg and QuickJS for YouTube's JavaScript checks).
 * Every call runs on the IO dispatcher.
 */
class Ytdl(private val context: Context) {
    private val initLock = Mutex()
    @Volatile var isReady = false
        private set

    private val ytdl get() = YoutubeDL.getInstance()
    private val cacheDir get() = File(context.cacheDir, "yt-dlp").apply { mkdirs() }

    /** Unpacks Python and ffmpeg on first launch (a few seconds), then is a no-op. */
    suspend fun ensureInit() = withContext(Dispatchers.IO) {
        initLock.withLock {
            if (isReady) return@withLock
            try {
                ytdl.init(context)
                FFmpeg.getInstance().init(context)
                isReady = true
            } catch (e: YoutubeDLException) {
                throw YtdlException("Couldn't start the download engine: ${e.message}")
            }
        }
    }

    private fun baseRequest(url: String) = YoutubeDLRequest(url).apply {
        addOption("--no-color")
        addOption("--cache-dir", cacheDir.absolutePath)
    }

    /** Title, channel, formats, captions and details of a video, or the entries of a playlist. */
    suspend fun fetch(url: String, processId: String? = null): MediaInfo = withContext(Dispatchers.IO) {
        ensureInit()
        val req = baseRequest(url).apply {
            addOption("-J")
            addOption("--flat-playlist")
            addOption("--no-warnings")
            if (UrlTools.isSingleVideo(url)) addOption("--no-playlist")
        }
        val out = run(req, processId)
        if (out.isBlank()) throw YtdlException("yt-dlp returned nothing for this link. ${Errors.UPDATE_HINT}")
        try {
            Parser.parse(out, url)
        } catch (e: Exception) {
            throw YtdlException("yt-dlp returned data VideoDesk couldn't read. ${Errors.UPDATE_HINT}", e.toString())
        }
    }

    /** Downloads one caption track as timed cues. With the video's JSON, yt-dlp skips re-reading the page. */
    suspend fun fetchCues(url: String, track: CaptionTrack, infoJson: String?): List<TranscriptCue> = withContext(Dispatchers.IO) {
        ensureInit()
        val dir = File(context.cacheDir, "subs/" + UUID.randomUUID()).apply { mkdirs() }
        try {
            val target = if (infoJson != null) {
                val info = File(dir, "info.json").apply { writeText(infoJson) }
                info.absolutePath
            } else url
            val req = YoutubeDLRequest(if (infoJson != null) emptyList() else listOf(url)).apply {
                addOption("--no-color")
                addOption("--cache-dir", cacheDir.absolutePath)
                addOption("--skip-download")
                addOption("--no-playlist")
                addOption("--no-warnings")
                addOption(if (track.isAuto) "--write-auto-subs" else "--write-subs")
                addOption("--sub-langs", track.lang) // codes like "en", "pt-BR", "en-orig": no regex characters
                addOption("--sub-format", "json3/vtt/srt/best")
                addOption("-o", File(dir, "sub.%(ext)s").absolutePath)
                if (infoJson != null) addOption("--load-info-json", target)
            }
            run(req, null)
            val file = dir.listFiles()?.firstOrNull { it.name.startsWith("sub.") && it.name != "info.json" }
                ?: throw YtdlException("YouTube didn't return captions for this language.")
            val text = file.readText()
            val cues = if (file.name.endsWith(".json3")) Transcripts.parseJson3(text) else Transcripts.parseSrtOrVtt(text)
            if (cues.isEmpty()) throw YtdlException("This caption track is empty.")
            cues
        } finally {
            dir.deleteRecursively()
        }
    }

    /**
     * Downloads into [workDir] and returns the finished file. [onProgress] gets (percent 0-100, eta seconds, output line).
     */
    suspend fun download(
        job: DownloadJob,
        workDir: File,
        onProgress: (Float, Long, String) -> Unit,
    ): File = withContext(Dispatchers.IO) {
        ensureInit()
        workDir.mkdirs()
        val result = File(workDir, "result.txt")
        val o = job.options
        val req = baseRequest(job.url).apply {
            addOption("--newline")
            addOption("--no-playlist")
            addOption("--no-mtime")
            addOption("--continue")
            addOption("--concurrent-fragments", "4")
            // Two-argument option: addOption only takes one argument.
            addCommands(listOf("--print-to-file", "after_move:%(filepath)s", result.absolutePath))
            addOption("-o", File(workDir, "%(title).120B [%(id)s].%(ext)s").absolutePath)
            when (o.output) {
                Output.Video -> {
                    val h = o.quality.maxHeight
                    addOption("-f", if (h != null) "bv*[height<=$h]+ba/b[height<=$h]/bv*+ba/b" else "bv*+ba/b")
                    // At equal resolution prefer H.264 + AAC, which every phone plays.
                    addOption("-S", "res,+codec:avc:m4a")
                    addOption("--merge-output-format", "mp4")
                    if (o.subtitles) {
                        addOption("--write-subs"); addOption("--write-auto-subs")
                        addOption("--sub-langs", "en,en-US,en-GB")
                        addOption("--convert-subs", "srt"); addOption("--embed-subs")
                    }
                }
                Output.Audio -> {
                    if (o.audioFormat == AudioFormat.Mp3) {
                        addOption("-f", "ba/b"); addOption("-x")
                        addOption("--audio-format", "mp3"); addOption("--audio-quality", "192K")
                    } else {
                        addOption("-f", "ba[ext=m4a]/ba/b"); addOption("-x")
                        addOption("--audio-format", "m4a")
                    }
                }
                Output.Transcript -> error("Transcripts are saved by the transcript exporter")
            }
            if (o.embedThumbnail) { addOption("--embed-thumbnail"); addOption("--convert-thumbnails", "jpg") }
            if (o.embedMetadata) addOption("--embed-metadata")
        }
        try {
            ytdl.execute(req, job.id) { progress, eta, line -> onProgress(progress, eta, line) }
        } catch (e: YoutubeDL.CanceledException) {
            throw e
        } catch (e: YoutubeDLException) {
            // A partial failure (e.g. thumbnail embedding) can still leave a finished file.
            if (!result.exists()) throw YtdlException(Errors.friendly(e.message), e.message.orEmpty())
        }
        val path = result.takeIf { it.exists() }?.readLines()?.lastOrNull { it.isNotBlank() }?.trim()
        val file = path?.let { File(it) }?.takeIf { it.exists() }
            ?: workDir.listFiles()?.filter { it.isFile && it.name != "result.txt" && !it.name.endsWith(".part") }?.maxByOrNull { it.length() }
            ?: throw YtdlException("The download finished but no file was produced. ${Errors.UPDATE_HINT}")
        file
    }

    fun cancel(processId: String) {
        runCatching { ytdl.destroyProcessById(processId) }
    }

    /** "2026.11.23" (the library reports "yt-dlp 2026.11.23"). */
    fun version(): String? = runCatching { ytdl.versionName(context) ?: ytdl.version(context) }.getOrNull()
        ?.removePrefix("yt-dlp")?.trim()

    /** Returns (before, after, alreadyUpToDate). */
    suspend fun update(channel: String): Triple<String?, String?, Boolean> = withContext(Dispatchers.IO) {
        ensureInit()
        val before = version()
        val ch = if (channel == "nightly") YoutubeDL.UpdateChannel.NIGHTLY else YoutubeDL.UpdateChannel.STABLE
        val status = try {
            ytdl.updateYoutubeDL(context, ch)
        } catch (e: YoutubeDLException) {
            throw YtdlException("Couldn't update yt-dlp: ${e.message ?: "network error"}")
        }
        Triple(before, version(), status == YoutubeDL.UpdateStatus.ALREADY_UP_TO_DATE)
    }

    private fun run(req: YoutubeDLRequest, processId: String?): String = try {
        ytdl.execute(req, processId, null).out
    } catch (e: YoutubeDL.CanceledException) {
        throw kotlinx.coroutines.CancellationException("canceled")
    } catch (e: YoutubeDLException) {
        throw YtdlException(Errors.friendly(e.message), e.message.orEmpty())
    }
}
