package app.videodesk.core

import android.content.Context
import android.content.Intent
import androidx.core.content.ContextCompat
import com.yausername.youtubedl_android.YoutubeDL
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import java.io.File
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap

/**
 * The download queue. Jobs run on a background scope (kept alive by DownloadService while any are
 * active), at most [AppSettings.maxConcurrent] at a time; each finished file is copied to
 * Downloads/VideoDesk and added to the history.
 */
class DownloadManager(
    private val context: Context,
    private val ytdl: Ytdl,
    private val settings: SettingsStore,
    private val history: HistoryStore,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val running = ConcurrentHashMap<String, Job>()
    private var semaphore = Semaphore(settings.current.maxConcurrent.coerceIn(1, 3))
    private var semaphoreSize = settings.current.maxConcurrent.coerceIn(1, 3)

    private val _jobs = MutableStateFlow<List<DownloadJob>>(emptyList())
    val jobs: StateFlow<List<DownloadJob>> = _jobs.asStateFlow()

    val activeCount get() = _jobs.value.count { it.isActive }

    private fun update(id: String, change: (DownloadJob) -> DownloadJob) =
        _jobs.update { list -> list.map { if (it.id == id) change(it) else it } }

    private fun job(id: String) = _jobs.value.firstOrNull { it.id == id }

    fun enqueue(url: String, title: String, channel: String, videoId: String, thumbnail: String?, duration: Double?, options: DownloadOptions): DownloadJob {
        val job = DownloadJob(UUID.randomUUID().toString(), url, title, channel, videoId, thumbnail, duration, options)
        _jobs.update { it + job }
        start(job.id)
        return job
    }

    private fun start(id: String) {
        ensureService()
        val wanted = settings.current.maxConcurrent.coerceIn(1, 3)
        if (wanted != semaphoreSize) { semaphore = Semaphore(wanted); semaphoreSize = wanted }
        val sem = semaphore
        running[id] = scope.launch {
            sem.withPermit { execute(id) }
        }.also { it.invokeOnCompletion { _ -> running.remove(id) } }
    }

    private fun ensureService() {
        val intent = Intent(context, DownloadService::class.java)
        runCatching { ContextCompat.startForegroundService(context, intent) }
    }

    private suspend fun execute(id: String) {
        val job = job(id) ?: return
        if (job.state != JobState.Queued) return
        val workDir = File(context.cacheDir, "jobs/$id")
        update(id) { it.copy(state = JobState.Running, status = "Preparing…", indeterminate = true, progress = 0f, error = null) }
        val tracker = ProgressTracker(job.options)
        try {
            val file = ytdl.download(job, workDir) { progress, eta, line ->
                tracker.onLine(progress, eta, line)?.let { s ->
                    update(id) { it.copy(progress = s.progress, indeterminate = s.indeterminate, status = s.status, detail = s.detail) }
                }
            }
            update(id) { it.copy(status = "Saving to Downloads…", indeterminate = true) }
            val sub = if (job.options.output == Output.Audio) "Audio" else "Video"
            val uri = MediaSaver.saveFile(context, file, sub)
            val mime = MediaSaver.mimeFor(file.name)
            val size = file.length()
            history.add(
                HistoryItem(
                    id = id, title = job.title, channel = job.channel, url = job.url, videoId = job.videoId,
                    label = job.options.label, uri = uri.toString(), mime = mime, size = size,
                    date = System.currentTimeMillis(), thumbnail = job.thumbnail, isAudio = job.options.output == Output.Audio,
                )
            )
            update(id) {
                it.copy(state = JobState.Completed, progress = 100f, indeterminate = false, status = "Saved to Downloads/VideoDesk/$sub",
                        detail = Fmt.bytes(size), uri = uri.toString(), mime = mime, size = size)
            }
            DownloadService.notifyDone(context, job.title, uri.toString(), mime)
            workDir.deleteRecursively()
        } catch (e: YoutubeDL.CanceledException) {
            update(id) { it.copy(state = JobState.Canceled, status = "", detail = "", indeterminate = false) }
        } catch (e: CancellationException) {
            update(id) { it.copy(state = JobState.Canceled, status = "", detail = "", indeterminate = false) }
            throw e
        } catch (e: YtdlException) {
            update(id) { it.copy(state = JobState.Failed, error = e.message, status = "", detail = "", indeterminate = false) }
        } catch (e: Exception) {
            update(id) { it.copy(state = JobState.Failed, error = e.message ?: e.toString(), status = "", detail = "", indeterminate = false) }
        }
    }

    fun cancel(id: String) {
        val j = job(id) ?: return
        if (!j.isActive) return
        ytdl.cancel(id)
        running[id]?.cancel()
        update(id) { it.copy(state = JobState.Canceled, status = "", detail = "", indeterminate = false) }
        File(context.cacheDir, "jobs/$id").deleteRecursively()
    }

    fun retry(id: String) {
        val j = job(id) ?: return
        if (!j.canRetry) return
        update(id) { it.copy(state = JobState.Queued, status = "Waiting in queue…", error = null, progress = 0f, indeterminate = true) }
        start(id)
    }

    fun remove(id: String) {
        cancel(id)
        _jobs.update { list -> list.filter { it.id != id } }
    }

    fun clearFinished() = _jobs.update { list -> list.filter { it.isActive } }
}

/** Turns yt-dlp's output lines into "Downloading video… 45% · 2.1 MB/s · 12 s left". */
private class ProgressTracker(private val options: DownloadOptions) {
    data class Snapshot(val progress: Float, val indeterminate: Boolean, val status: String, val detail: String)

    private var part = 0
    private var lastStatus = ""
    private var lastDest = ""
    private val speedRx = Regex("""at\s+([\d.]+\s*[KMG]?i?B/s)""")
    private val sizeRx = Regex("""of\s+~?\s*([\d.]+\s*[KMG]?i?B)""")
    private val destRx = Regex("""\[download\] Destination: (.+)$""")

    fun onLine(progress: Float, eta: Long, line: String): Snapshot? {
        val l = line.trim()
        destRx.find(l)?.let { m ->
            val dest = m.groupValues[1]
            if (dest != lastDest && !dest.endsWith(".vtt") && !dest.endsWith(".srt") && !dest.endsWith(".json3")) { lastDest = dest; part++ }
            return null
        }
        val status = when {
            l.startsWith("[download]") && progress > 0 -> when {
                options.output == Output.Audio -> "Downloading audio…"
                part <= 1 -> "Downloading video…"
                else -> "Downloading audio…"
            }
            l.startsWith("[Merger]") -> "Merging video and audio…"
            l.startsWith("[ExtractAudio]") -> "Converting audio…"
            l.startsWith("[EmbedSubtitle]") -> "Embedding subtitles…"
            l.startsWith("[EmbedThumbnail]") -> "Embedding thumbnail…"
            l.startsWith("[Metadata]") -> "Adding metadata…"
            l.startsWith("[FixupM3u8]") || l.startsWith("[FixupM4a]") -> "Finishing…"
            else -> null
        } ?: return null

        if (l.startsWith("[download]") && progress > 0) {
            val speed = speedRx.find(l)?.groupValues?.get(1)?.replace("iB", "B") ?: ""
            val size = sizeRx.find(l)?.groupValues?.get(1)?.replace("iB", "B") ?: ""
            val left = if (eta > 0) (if (eta >= 60) "${eta / 60} min ${eta % 60} s left" else "$eta s left") else ""
            val detail = listOf(String.format(java.util.Locale.US, "%.0f%%", progress), size, speed, left).filter { it.isNotBlank() }.joinToString(" · ")
            lastStatus = status
            return Snapshot(progress, false, status, detail)
        }
        if (status == lastStatus) return null
        lastStatus = status
        return Snapshot(100f, true, status, "")
    }
}
