package app.videodesk.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonObject

/** Reads yt-dlp's "-J" JSON into MediaInfo (same rules as the Windows app's MediaParser). */
object Parser {
    private val json = Json { ignoreUnknownKeys = true; isLenient = true }

    fun parse(text: String, requestedUrl: String): MediaInfo {
        val root = json.parseToJsonElement(text).jsonObject
        val type = root.str("_type") ?: "video"
        return if (type == "playlist" || type == "multi_video") parsePlaylist(root, requestedUrl)
        else parseVideo(root, requestedUrl, text)
    }

    private fun parsePlaylist(root: JsonObject, requestedUrl: String): MediaInfo {
        val pageUrl = root.str("webpage_url") ?: requestedUrl
        val youtube = isYouTube(pageUrl)
        val channel = root.str("channel") ?: root.str("uploader") ?: ""
        val entries = mutableListOf<PlaylistEntry>()
        root.arr("entries")?.forEach { el ->
            val e = el as? JsonObject ?: return@forEach
            val id = e.str("id")
            var url = e.str("url") ?: e.str("webpage_url")
            if ((url == null || !url.startsWith("http")) && youtube && id != null) url = "https://www.youtube.com/watch?v=$id"
            if (url == null) return@forEach
            val title = e.str("title") ?: if (id != null) "Untitled video ($id)" else "Untitled video"
            val available = !(title.startsWith("[Private", true) || title.startsWith("[Deleted", true) || title.startsWith("[Unavailable", true))
            entries += PlaylistEntry(
                index = entries.size + 1, id = id ?: "", url = url, title = title,
                channel = e.str("channel") ?: e.str("uploader") ?: channel,
                duration = e.num("duration"), thumbnail = thumbnail(e, id, youtube, small = true), available = available,
            )
        }
        return MediaInfo(
            url = pageUrl, id = root.str("id") ?: "", title = root.str("title") ?: "Playlist", channel = channel,
            duration = null, thumbnail = entries.firstOrNull()?.thumbnail ?: thumbnail(root, null, false, false),
            isPlaylist = true, entries = entries,
        )
    }

    private fun parseVideo(root: JsonObject, requestedUrl: String, raw: String): MediaInfo {
        val id = root.str("id") ?: ""
        val youtube = (root.str("extractor_key") ?: root.str("extractor") ?: "").lowercase().startsWith("youtube")
        val duration = root.num("duration")
        var maxHeight: Int? = null
        var maxFps: Double? = null
        var hdr = false
        val sizes = mutableListOf<FormatSize>()
        val codecMax = linkedMapOf<String, Int>()
        root.arr("formats")?.forEach { el ->
            val f = el as? JsonObject ?: return@forEach
            val vcodec = f.str("vcodec") ?: "none"
            val acodec = f.str("acodec") ?: "none"
            val h = f.num("height")?.toInt()
            val bytes = f.num("filesize") ?: f.num("filesize_approx")
                ?: f.num("tbr")?.let { tbr -> duration?.let { tbr * 1000 / 8 * it } }
            sizes += FormatSize(h, vcodec, acodec, bytes?.toLong())
            if (vcodec == "none") return@forEach
            val side = qualitySide(f) ?: return@forEach
            if (maxHeight == null || side > maxHeight!!) { maxHeight = side; maxFps = null; hdr = false }
            if (side == maxHeight) {
                f.num("fps")?.let { if (maxFps == null || it > maxFps!!) maxFps = it }
                if ((f.str("dynamic_range") ?: "SDR") != "SDR") hdr = true
            }
            val codec = when {
                vcodec.startsWith("avc") -> "H.264"
                vcodec.startsWith("vp9") || vcodec.startsWith("vp09") -> "VP9"
                vcodec.startsWith("av01") -> "AV1"
                else -> null
            }
            if (codec != null) codecMax[codec] = maxOf(codecMax[codec] ?: 0, side)
        }

        val chapters = root.arr("chapters")?.mapNotNull { (it as? JsonObject)?.let { c -> Chapter(c.num("start_time") ?: 0.0, c.str("title") ?: "") } }.orEmpty()
        val heatmap = root.arr("heatmap")?.mapNotNull {
            (it as? JsonObject)?.let { h -> Triple(h.num("start_time") ?: 0.0, h.num("end_time") ?: 0.0, h.num("value") ?: 0.0) }
        }.orEmpty()

        return MediaInfo(
            url = root.str("webpage_url") ?: requestedUrl,
            id = id,
            title = root.str("title") ?: "Untitled",
            channel = root.str("channel") ?: root.str("uploader") ?: "",
            duration = duration,
            thumbnail = thumbnail(root, id, youtube, small = false),
            isPlaylist = false,
            maxHeight = maxHeight, maxFps = maxFps, hdr = hdr,
            language = root.str("language"),
            captions = Transcripts.parseTracks(root),
            formats = sizes,
            description = root.str("description") ?: "",
            views = root.num("view_count")?.toLong(),
            likes = root.num("like_count")?.toLong(),
            comments = root.num("comment_count")?.toLong(),
            subscribers = root.num("channel_follower_count")?.toLong(),
            handle = root.str("uploader_id")?.takeIf { it.startsWith("@") } ?: "",
            uploadDate = root.str("upload_date"),
            tags = root.arr("tags")?.mapNotNull { (it as? JsonPrimitive)?.contentOrNullSafe() }.orEmpty(),
            categories = root.arr("categories")?.mapNotNull { (it as? JsonPrimitive)?.contentOrNullSafe() }.orEmpty(),
            chapters = chapters,
            heatmap = heatmap,
            codecs = codecMax.map { (c, h) -> "$c up to ${h}p" },
            rawJson = raw,
        )
    }

    /** The quality YouTube names a format ("1080p"), falling back to the shorter side. */
    private fun qualitySide(f: JsonObject): Int? {
        f.str("format_note")?.let { note -> Regex("""^(\d{3,4})p""").find(note)?.groupValues?.get(1)?.toIntOrNull()?.let { return it } }
        val w = f.num("width")?.toInt()
        val h = f.num("height")?.toInt()
        return when {
            w != null && h != null -> minOf(w, h)
            else -> h
        }
    }

    /** YouTube's JPEG thumbnail (Android decodes WebP too, but JPEG is always present and smaller). */
    private fun thumbnail(e: JsonObject, id: String?, youtube: Boolean, small: Boolean): String? {
        if (youtube && id != null && id.length == 11) return "https://i.ytimg.com/vi/$id/${if (small) "mqdefault" else "hqdefault"}.jpg"
        e.str("thumbnail")?.let { return it }
        return e.arr("thumbnails")?.mapNotNull { (it as? JsonObject)?.str("url") }?.lastOrNull()
    }

    private fun isYouTube(url: String) = url.contains("youtube.com") || url.contains("youtu.be")
}

internal fun JsonObject.str(key: String): String? = (this[key] as? JsonPrimitive)?.takeIf { it.isString }?.content
internal fun JsonObject.num(key: String): Double? = (this[key] as? JsonPrimitive)?.takeIf { !it.isString }?.doubleOrNull
internal fun JsonObject.arr(key: String): JsonArray? = this[key] as? JsonArray
internal fun JsonObject.obj(key: String): JsonObject? = this[key] as? JsonObject
internal fun JsonPrimitive.contentOrNullSafe(): String? = if (this.isString) content else null
@Suppress("unused") internal fun JsonElement.asObj(): JsonObject? = this as? JsonObject
