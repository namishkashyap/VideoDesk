package app.videodesk.core

import android.content.ContentValues
import android.content.Context
import android.media.MediaScannerConnection
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.webkit.MimeTypeMap
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.serialization.builtins.ListSerializer
import kotlinx.serialization.json.Json
import java.io.File

private val storeJson = Json { ignoreUnknownKeys = true; prettyPrint = true; encodeDefaults = true }

/** Writes to a temp file and swaps it in, so a crash mid-save can't corrupt the data. */
private fun atomicWrite(file: File, text: String) {
    val tmp = File(file.parentFile, file.name + ".tmp")
    tmp.writeText(text)
    if (!tmp.renameTo(file)) { file.delete(); tmp.renameTo(file) }
}

class SettingsStore(context: Context) {
    private val file = File(context.filesDir, "settings.json")
    private val _state = MutableStateFlow(load())
    val state: StateFlow<AppSettings> = _state.asStateFlow()
    val current get() = _state.value

    private fun load(): AppSettings = runCatching { storeJson.decodeFromString(AppSettings.serializer(), file.readText()) }.getOrDefault(AppSettings())

    fun update(change: (AppSettings) -> AppSettings) {
        _state.update(change)
        runCatching { atomicWrite(file, storeJson.encodeToString(AppSettings.serializer(), _state.value)) }
    }

    fun defaultOptions() = current.let {
        DownloadOptions(
            output = runCatching { Output.valueOf(it.defaultOutput) }.getOrDefault(Output.Video),
            quality = runCatching { Quality.valueOf(it.defaultQuality) }.getOrDefault(Quality.Best),
            audioFormat = runCatching { AudioFormat.valueOf(it.defaultAudio) }.getOrDefault(AudioFormat.Mp3),
            subtitles = it.subtitles, embedThumbnail = it.embedThumbnail, embedMetadata = it.embedMetadata,
        )
    }
}

class HistoryStore(context: Context) {
    private val file = File(context.filesDir, "history.json")
    private val serializer = ListSerializer(HistoryItem.serializer())
    private val _items = MutableStateFlow(load())
    val items: StateFlow<List<HistoryItem>> = _items.asStateFlow()

    private fun load(): List<HistoryItem> = runCatching { storeJson.decodeFromString(serializer, file.readText()) }.getOrDefault(emptyList())

    private fun save() = runCatching { atomicWrite(file, storeJson.encodeToString(serializer, _items.value)) }

    fun add(item: HistoryItem) { _items.update { listOf(item) + it.filter { x -> x.uri != item.uri } }; save() }
    fun remove(id: String) { _items.update { it.filter { x -> x.id != id } }; save() }
    fun clear() { _items.value = emptyList(); save() }
}

/**
 * Puts finished files where people look for them: Downloads/VideoDesk/{Video,Audio,Transcripts}.
 * Android 10+ uses MediaStore (no permission); Android 8-9 write the file directly.
 */
object MediaSaver {
    const val FOLDER = "VideoDesk"

    fun mimeFor(name: String): String {
        val ext = name.substringAfterLast('.', "").lowercase()
        return when (ext) {
            "mp4", "m4v" -> "video/mp4"
            "webm" -> "video/webm"
            "mkv" -> "video/x-matroska"
            "jpg", "jpeg" -> "image/jpeg"
            "png" -> "image/png"
            "webp" -> "image/webp"
            "mp3" -> "audio/mpeg"
            "m4a" -> "audio/mp4"
            "opus" -> "audio/ogg"
            "srt" -> "application/x-subrip"
            "vtt" -> "text/vtt"
            "txt" -> "text/plain"
            "json" -> "application/json"
            else -> MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext) ?: "application/octet-stream"
        }
    }

    /** Copies [source] into Downloads/VideoDesk/[subfolder] and returns the content Uri. */
    fun saveFile(context: Context, source: File, subfolder: String): Uri {
        val mime = mimeFor(source.name)
        return save(context, source.name, mime, subfolder) { out -> source.inputStream().use { it.copyTo(out) } }
    }

    fun saveBytes(context: Context, name: String, bytes: ByteArray, subfolder: String): Uri =
        save(context, name, mimeFor(name), subfolder) { out -> out.write(bytes) }

    fun saveText(context: Context, name: String, text: String, subfolder: String): Uri =
        save(context, name, mimeFor(name), subfolder) { out -> out.write(text.toByteArray(Charsets.UTF_8)) }

    private fun save(context: Context, name: String, mime: String, subfolder: String, write: (java.io.OutputStream) -> Unit): Uri {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            val resolver = context.contentResolver
            val values = ContentValues().apply {
                put(MediaStore.MediaColumns.DISPLAY_NAME, name)
                put(MediaStore.MediaColumns.MIME_TYPE, mime)
                put(MediaStore.MediaColumns.RELATIVE_PATH, "${Environment.DIRECTORY_DOWNLOADS}/$FOLDER/$subfolder")
                put(MediaStore.MediaColumns.IS_PENDING, 1)
            }
            val uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)
                ?: throw YtdlException("Android refused to create the file in Downloads.")
            try {
                resolver.openOutputStream(uri)?.use(write) ?: throw YtdlException("Couldn't write to Downloads.")
                values.clear()
                values.put(MediaStore.MediaColumns.IS_PENDING, 0)
                resolver.update(uri, values, null, null)
            } catch (e: Exception) {
                resolver.delete(uri, null, null)
                throw e
            }
            return uri
        }
        @Suppress("DEPRECATION")
        val dir = File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "$FOLDER/$subfolder").apply { mkdirs() }
        var target = File(dir, name)
        var n = 1
        while (target.exists()) target = File(dir, "${name.substringBeforeLast('.')} ($n).${name.substringAfterLast('.')}").also { n++ }
        target.outputStream().use(write)
        MediaScannerConnection.scanFile(context, arrayOf(target.absolutePath), arrayOf(mime), null)
        return Uri.fromFile(target)
    }

    fun delete(context: Context, uri: String): Boolean = runCatching {
        val u = Uri.parse(uri)
        if (u.scheme == "file") File(u.path!!).delete() else context.contentResolver.delete(u, null, null) > 0
    }.getOrDefault(false)

    fun exists(context: Context, uri: String): Boolean = runCatching {
        val u = Uri.parse(uri)
        if (u.scheme == "file") File(u.path!!).exists()
        else context.contentResolver.query(u, arrayOf(MediaStore.MediaColumns._ID), null, null, null)?.use { it.moveToFirst() } ?: false
    }.getOrDefault(false)
}
