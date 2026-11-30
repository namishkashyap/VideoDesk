package app.videodesk.core

import android.content.Context
import android.net.Uri
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.net.HttpURLConnection
import java.net.URL

/**
 * Saves a video's thumbnail at the largest size YouTube has (maxresdefault is 1280×720 when the
 * uploader provided an HD one; older videos only have smaller sizes) to Downloads/VideoDesk/Thumbnails.
 */
object ThumbnailSaver {
    suspend fun save(context: Context, info: MediaInfo): Pair<Uri, String> = withContext(Dispatchers.IO) {
        val candidates = buildList {
            if (info.id.length == 11) {
                listOf("maxresdefault", "sddefault", "hqdefault", "mqdefault").forEach { add("https://i.ytimg.com/vi/${info.id}/$it.jpg") }
            }
            info.thumbnail?.let { add(it) }
        }.distinct()

        for (url in candidates) {
            val bytes = fetch(url) ?: continue
            val ext = when {
                url.contains(".webp", true) -> "webp"
                url.contains(".png", true) -> "png"
                else -> "jpg"
            }
            val name = Fmt.safeFileName("${info.title} [${info.id}]") + ".$ext"
            val uri = MediaSaver.saveBytes(context, name, bytes, "Thumbnails")
            return@withContext uri to MediaSaver.mimeFor(name)
        }
        throw YtdlException("Couldn't download the thumbnail. Check the internet connection.")
    }

    /** The bytes of an image, or null if it doesn't exist (YouTube answers 404 for missing sizes). */
    private fun fetch(url: String): ByteArray? = runCatching {
        val conn = URL(url).openConnection() as HttpURLConnection
        conn.connectTimeout = 15_000
        conn.readTimeout = 30_000
        conn.setRequestProperty("User-Agent", "Mozilla/5.0 (Linux; Android) VideoDesk/1.1")
        try {
            if (conn.responseCode != 200) return@runCatching null
            val data = conn.inputStream.use { it.readBytes() }
            // YouTube's "no thumbnail" placeholder for maxres is a tiny 120×90 image: skip anything that small.
            data.takeIf { it.size > 5_000 }
        } finally {
            conn.disconnect()
        }
    }.getOrNull()
}
