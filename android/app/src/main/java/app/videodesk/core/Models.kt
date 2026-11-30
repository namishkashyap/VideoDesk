package app.videodesk.core

import kotlinx.serialization.Serializable
import kotlin.math.roundToLong

enum class Output { Video, Audio, Transcript }

enum class Quality(val maxHeight: Int?, val label: String, val short: String) {
    Best(null, "Best available", "Best"),
    P2160(2160, "2160p · 4K Ultra HD", "4K"),
    P1440(1440, "1440p · Quad HD", "1440p"),
    P1080(1080, "1080p · Full HD", "1080p"),
    P720(720, "720p · HD", "720p"),
    P480(480, "480p · Standard", "480p"),
    P360(360, "360p · Small", "360p"),
}

enum class AudioFormat(val label: String) {
    Mp3("MP3 · 192 kbps"),
    M4a("M4A · original AAC"),
}

/** What a download produces. Mirrors the Windows app's DownloadOptions. */
data class DownloadOptions(
    val output: Output,
    val quality: Quality,
    val audioFormat: AudioFormat,
    val subtitles: Boolean,
    val embedThumbnail: Boolean,
    val embedMetadata: Boolean,
) {
    val label: String
        get() = when (output) {
            Output.Video -> "MP4 · ${quality.short}"
            Output.Audio -> if (audioFormat == AudioFormat.Mp3) "MP3 · 192 kbps" else "M4A"
            Output.Transcript -> "Transcript"
        }
}

data class FormatSize(val height: Int?, val vcodec: String, val acodec: String, val bytes: Long?) {
    val videoOnly get() = vcodec != "none" && acodec == "none"
    val audioOnly get() = vcodec == "none" && acodec != "none"
    val both get() = vcodec != "none" && acodec != "none"
}

data class Chapter(val start: Double, val title: String)

data class PlaylistEntry(
    val index: Int,
    val id: String,
    val url: String,
    val title: String,
    val channel: String,
    val duration: Double?,
    val thumbnail: String?,
    val available: Boolean,
)

/** Everything one yt-dlp "-J" call tells about a link: a single video (with its details) or a playlist. */
data class MediaInfo(
    val url: String,
    val id: String,
    val title: String,
    val channel: String,
    val duration: Double?,
    val thumbnail: String?,
    val isPlaylist: Boolean,
    val entries: List<PlaylistEntry> = emptyList(),
    val maxHeight: Int? = null,
    val maxFps: Double? = null,
    val hdr: Boolean = false,
    val language: String? = null,
    val captions: List<CaptionTrack> = emptyList(),
    val formats: List<FormatSize> = emptyList(),
    val description: String = "",
    val views: Long? = null,
    val likes: Long? = null,
    val comments: Long? = null,
    val subscribers: Long? = null,
    val handle: String = "",
    val uploadDate: String? = null,
    val tags: List<String> = emptyList(),
    val categories: List<String> = emptyList(),
    val chapters: List<Chapter> = emptyList(),
    val heatmap: List<Triple<Double, Double, Double>> = emptyList(),
    val codecs: List<String> = emptyList(),
    val rawJson: String? = null,
) {
    val durationText: String get() = Fmt.duration(duration)

    /** "Up to 1080p", "Up to 4K 60fps HDR". */
    val qualityText: String
        get() {
            val h = maxHeight ?: return ""
            val res = if (h >= 2160) "4K" else "${h}p"
            val fps = maxFps?.takeIf { it > 30 }?.let { " ${it.roundToLong()}fps" } ?: ""
            return "Up to $res$fps${if (hdr) " HDR" else ""}"
        }

    /** Rough size of a download with these options, or null when YouTube didn't say. */
    fun estimateSize(output: Output, quality: Quality, audio: AudioFormat): Long? {
        fun bestAudio(): Long? = formats.filter { it.audioOnly && it.acodec.startsWith("mp4a") }.mapNotNull { it.bytes }.maxOrNull()
            ?: formats.filter { it.audioOnly }.mapNotNull { it.bytes }.maxOrNull()
        return when (output) {
            Output.Transcript -> null
            Output.Audio -> if (audio == AudioFormat.Mp3) duration?.let { (it * 192_000 / 8).toLong() } else bestAudio()
            Output.Video -> {
                val cap = quality.maxHeight ?: Int.MAX_VALUE
                val video = formats.filter { it.videoOnly && (it.height ?: 0) in 1..cap }
                if (video.isEmpty()) {
                    formats.filter { it.both && (it.height ?: 0) <= cap }.maxByOrNull { it.height ?: 0 }?.bytes
                } else {
                    val top = video.maxOf { it.height ?: 0 }
                    val atTop = video.filter { it.height == top }
                    val pick = atTop.filter { it.vcodec.startsWith("avc") }.mapNotNull { it.bytes }.maxOrNull()
                        ?: atTop.mapNotNull { it.bytes }.maxOrNull()
                    pick?.let { it + (bestAudio() ?: 0) }
                }
            }
        }
    }
}

enum class JobState { Queued, Running, Completed, Failed, Canceled }

data class DownloadJob(
    val id: String,
    val url: String,
    val title: String,
    val channel: String,
    val videoId: String,
    val thumbnail: String?,
    val duration: Double?,
    val options: DownloadOptions,
    val state: JobState = JobState.Queued,
    val progress: Float = 0f,
    val indeterminate: Boolean = true,
    val status: String = "Waiting in queue…",
    val detail: String = "",
    val error: String? = null,
    val uri: String? = null,
    val mime: String? = null,
    val size: Long = 0,
) {
    val isActive get() = state == JobState.Queued || state == JobState.Running
    val canRetry get() = state == JobState.Failed || state == JobState.Canceled
    val subtitle get() = listOf(channel, Fmt.duration(duration), options.label).filter { it.isNotBlank() }.joinToString(" · ")
}

@Serializable
data class HistoryItem(
    val id: String,
    val title: String,
    val channel: String,
    val url: String,
    val videoId: String,
    val label: String,
    val uri: String,
    val mime: String,
    val size: Long,
    val date: Long,
    val thumbnail: String? = null,
    val isAudio: Boolean = false,
)

@Serializable
data class AppSettings(
    val theme: String = "System",
    val defaultOutput: String = "Video",
    val defaultQuality: String = "Best",
    val defaultAudio: String = "Mp3",
    val subtitles: Boolean = false,
    val embedThumbnail: Boolean = true,
    val embedMetadata: Boolean = true,
    val maxConcurrent: Int = 2,
    val updateChannel: String = "stable",
    val noticeAccepted: Boolean = false,
    val lastYtdlpUpdate: Long = 0,
)

class YtdlException(message: String, val details: String = "") : Exception(message)
