package app.videodesk.core

import java.util.Locale
import kotlin.math.abs
import kotlin.math.roundToLong

object Fmt {
    fun duration(seconds: Double?): String {
        if (seconds == null || seconds <= 0) return ""
        val s = seconds.roundToLong()
        val h = s / 3600
        val m = (s % 3600) / 60
        val sec = s % 60
        return if (h > 0) String.format(Locale.US, "%d:%02d:%02d", h, m, sec) else String.format(Locale.US, "%d:%02d", m, sec)
    }

    /** 02:34 or 1:02:34, for transcript timestamps. */
    fun clock(seconds: Double): String {
        val s = seconds.coerceAtLeast(0.0).toLong()
        val h = s / 3600
        val m = (s % 3600) / 60
        val sec = s % 60
        return if (h > 0) String.format(Locale.US, "%d:%02d:%02d", h, m, sec) else String.format(Locale.US, "%02d:%02d", m, sec)
    }

    fun bytes(b: Long): String {
        if (b <= 0) return "—"
        val units = listOf("B", "KB", "MB", "GB", "TB")
        var v = b.toDouble()
        var i = 0
        while (v >= 1024 && i < units.lastIndex) { v /= 1024; i++ }
        return if (i == 0) "$b B" else String.format(Locale.US, if (v >= 100) "%.0f %s" else "%.1f %s", v, units[i])
    }

    /** YouTube-style 950, 12.3K, 4.5M, 1.2B. */
    fun count(n: Long): String {
        val a = abs(n).toDouble()
        return when {
            a < 1_000 -> n.toString()
            a < 1_000_000 -> String.format(Locale.US, if (a < 10_000) "%.1fK" else "%.0fK", n / 1_000.0)
            a < 1_000_000_000 -> String.format(Locale.US, if (a < 100_000_000) "%.1fM" else "%.0fM", n / 1_000_000.0)
            else -> String.format(Locale.US, "%.2fB", n / 1_000_000_000.0)
        }.replace(".0K", "K").replace(".0M", "M")
    }

    fun percent(ratio: Double?): String =
        ratio?.let { String.format(Locale.US, if (it < 0.1) "%.2f%%" else "%.1f%%", it * 100) } ?: "—"

    fun safeFileName(name: String, max: Int = 120): String {
        val cleaned = name.replace(Regex("""[\\/:*?"<>|\p{Cntrl}]"""), "_").trim().trimEnd('.')
        val cut = if (cleaned.length > max) cleaned.take(max).trim() else cleaned
        return cut.ifEmpty { "untitled" }
    }
}

object UrlTools {
    private val httpUrl = Regex("""https?://[^\s"'<>]+""", RegexOption.IGNORE_CASE)
    private val bareYouTube = Regex("""^(www\.|m\.|music\.)?(youtube\.com|youtu\.be)/""", RegexOption.IGNORE_CASE)
    private val videoId = Regex("""^[A-Za-z0-9_-]{11}$""")

    /** Pull a usable link out of whatever was shared (the YouTube app shares "Title https://youtu.be/…"). */
    fun normalize(text: String?): String? {
        val t = text?.trim().orEmpty()
        if (t.isEmpty()) return null
        val found = httpUrl.find(t)?.value
            ?: if (bareYouTube.containsMatchIn(t)) "https://$t"
            else if (videoId.matches(t)) "https://www.youtube.com/watch?v=$t"
            else return null
        val uri = runCatching { java.net.URI(found) }.getOrNull() ?: return null
        if (uri.scheme !in listOf("http", "https") || uri.host?.contains('.') != true) return null
        return found
    }

    /** A link to one video (watch?v=, youtu.be, shorts, live, embed), even if it also has list=. */
    fun isSingleVideo(url: String): Boolean {
        val uri = runCatching { java.net.URI(url) }.getOrNull() ?: return false
        val host = uri.host?.lowercase().orEmpty()
        if (host.endsWith("youtu.be")) return true
        val path = uri.path?.lowercase().orEmpty()
        if (path.startsWith("/shorts/") || path.startsWith("/live/") || path.startsWith("/embed/")) return true
        return Regex("""(^|&)v=""").containsMatchIn(uri.rawQuery.orEmpty())
    }

    fun isChannelOrPlaylist(url: String): Boolean = !isSingleVideo(url)
}

object Errors {
    const val UPDATE_HINT = "Go to Settings → Update yt-dlp, then try again."

    /** Turns yt-dlp's stderr into one sentence a person can act on. */
    fun friendly(output: String?): String {
        val o = output.orEmpty().lowercase()
        fun has(vararg s: String) = s.any { o.contains(it) }
        return when {
            has("is not a valid url", "unsupported url") -> "That link isn't supported. Paste a YouTube video, Shorts or playlist link."
            has("private video") -> "This video is private."
            has("sign in to confirm your age", "age-restricted", "inappropriate for some users") ->
                "This video is age-restricted. YouTube requires a signed-in account for it, so VideoDesk can't download it."
            has("confirm you're not a bot", "confirm you’re not a bot") ->
                "YouTube is asking to confirm this isn't a bot. Wait a while and try again, or switch networks."
            has("members-only", "join this channel") -> "This video is for channel members only."
            has("premieres in", "this live event will begin") -> "This video hasn't been released yet."
            has("video unavailable", "video is unavailable", "this video has been removed", "not available in your country") ->
                "This video is unavailable (removed, blocked in your country, or deleted)."
            has("http error 404") -> "YouTube says this page doesn't exist (404)."
            has("http error 429", "too many requests") -> "YouTube is rate-limiting this device (HTTP 429). Wait a while and try again."
            has("requested format is not available", "no video formats") -> "That quality isn't available for this video. Pick another one."
            has("unable to download webpage", "network is unreachable", "timed out", "name or service not known", "failed to resolve", "connection reset") ->
                "Network problem. Check the internet connection and try again."
            has("no space left") -> "The phone is out of storage space."
            has("nsig", "signature extraction", "http error 403", "unable to extract", "challenge") ->
                "YouTube changed something. $UPDATE_HINT"
            else -> lastErrorLine(output) ?: "Something went wrong. $UPDATE_HINT"
        }
    }

    fun lastErrorLine(output: String?): String? =
        output?.lines()?.lastOrNull { it.trim().startsWith("ERROR:") }?.substringAfter("ERROR:")?.trim()?.take(300)
}
