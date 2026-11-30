package app.videodesk.core

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.put
import java.util.Locale

/** One caption track YouTube offers for a video. */
data class CaptionTrack(val lang: String, val name: String, val isAuto: Boolean, val isTranslation: Boolean) {
    val label get() = name + if (isAuto) (if (isTranslation) " (auto-translated)" else " (auto-generated)") else ""
    val kindLabel get() = if (!isAuto) "Creator" else if (isTranslation) "Auto-translated" else "Auto-generated"
}

data class TranscriptCue(val start: Double, val end: Double, val text: String)

/** A readable transcript row: a few cues merged into about a sentence. */
data class TranscriptSegment(val index: Int, val start: Double, val end: Double, val text: String) {
    val startText get() = Fmt.clock(start)
}

enum class TranscriptExport(val ext: String, val mime: String) {
    TXT(".txt", "text/plain"), SRT(".srt", "application/x-subrip"), VTT(".vtt", "text/vtt"), JSON(".json", "application/json")
}

object Transcripts {
    private val json = Json { ignoreUnknownKeys = true; isLenient = true }

    /** Creator tracks first, then the automatic track in the spoken language, then machine translations. */
    fun parseTracks(root: JsonObject): List<CaptionTrack> {
        val tracks = mutableListOf<CaptionTrack>()
        val language = root.str("language")
        root.obj("subtitles")?.forEach { (lang, formats) ->
            if (!lang.equals("live_chat", true)) tracks += CaptionTrack(lang, trackName(formats as? JsonArray, lang), isAuto = false, isTranslation = false)
        }
        val auto = root.obj("automatic_captions")
        if (auto != null) {
            val keys = auto.keys.toList()
            val original = keys.firstOrNull { it.endsWith("-orig", true) } ?: keys.firstOrNull { language != null && it.equals(language, true) }
            if (original != null) tracks += CaptionTrack(original, cleanName(trackName(auto[original] as? JsonArray, original)), isAuto = true, isTranslation = false)
            keys.filter { it != original && !it.endsWith("-orig", true) }
                .map { CaptionTrack(it, cleanName(trackName(auto[it] as? JsonArray, it)), isAuto = true, isTranslation = true) }
                .sortedBy { it.name.lowercase(Locale.ROOT) }
                .forEach { tracks += it }
        }
        return tracks
    }

    /** The track to show first: the creator's in the video's language (or English), else the automatic one. */
    fun defaultTrack(tracks: List<CaptionTrack>, language: String?): CaptionTrack? {
        fun matches(t: CaptionTrack, l: String?) = l != null && (t.lang.equals(l, true) || t.lang.startsWith("$l-", true))
        return tracks.firstOrNull { !it.isAuto && matches(it, language) }
            ?: tracks.firstOrNull { !it.isAuto && matches(it, "en") }
            ?: tracks.firstOrNull { it.isAuto && !it.isTranslation }
            ?: tracks.firstOrNull { !it.isAuto }
            ?: tracks.firstOrNull()
    }

    private fun trackName(formats: JsonArray?, lang: String): String {
        formats?.forEach { f -> (f as? JsonObject)?.str("name")?.takeIf { it.isNotBlank() }?.let { return it } }
        return runCatching { Locale.forLanguageTag(lang.removeSuffix("-orig")).getDisplayName(Locale.ENGLISH) }.getOrNull()?.ifBlank { lang } ?: lang
    }

    private fun cleanName(name: String) = name.replace(Regex("""\s*\((auto-generated|Original|original)\)\s*$"""), "").trim()

    fun languageName(code: String?): String =
        if (code.isNullOrBlank()) "" else runCatching { Locale.forLanguageTag(code).getDisplayName(Locale.ENGLISH) }.getOrNull()?.ifBlank { code } ?: code

    // ------------------------------------------------------------ parsing caption files

    fun parseJson3(text: String): List<TranscriptCue> {
        val root = json.parseToJsonElement(text).jsonObject
        val cues = mutableListOf<TranscriptCue>()
        root.arr("events")?.forEach { el ->
            val e = el as? JsonObject ?: return@forEach
            val segs = e.arr("segs") ?: return@forEach
            val t = clean(segs.joinToString("") { (it as? JsonObject)?.str("utf8").orEmpty() })
            if (t.isEmpty()) return@forEach
            val start = (e.num("tStartMs") ?: 0.0) / 1000
            val dur = (e.num("dDurationMs") ?: 2000.0) / 1000
            cues += TranscriptCue(start, start + dur, t)
        }
        // Automatic captions overlap (a line stays up until the next one ends); clip so cues don't overlap.
        for (i in 0 until cues.size - 1) {
            if (cues[i].end > cues[i + 1].start && cues[i + 1].start > cues[i].start) cues[i] = cues[i].copy(end = cues[i + 1].start)
        }
        return cues
    }

    private val timeLine = Regex("""(?:(\d+):)?(\d{1,2}):(\d{2})[.,](\d{3})\s*-->\s*(?:(\d+):)?(\d{1,2}):(\d{2})[.,](\d{3})""")

    fun parseSrtOrVtt(text: String): List<TranscriptCue> {
        val cues = mutableListOf<TranscriptCue>()
        var last: String? = null
        text.replace("\r\n", "\n").split(Regex("""\n\s*\n""")).forEach { block ->
            val lines = block.split('\n')
            val ti = lines.indexOfFirst { timeLine.containsMatchIn(it) }
            if (ti < 0) return@forEach
            val m = timeLine.find(lines[ti])!!.groupValues
            fun t(g: Int) = (m[g].toIntOrNull() ?: 0) * 3600.0 + m[g + 1].toInt() * 60 + m[g + 2].toInt() + m[g + 3].toInt() / 1000.0
            val body = clean(lines.drop(ti + 1).joinToString(" "))
            if (body.isEmpty() || body == last) return@forEach // .vtt automatic captions repeat the previous line
            last = body
            cues += TranscriptCue(t(1), t(5), body)
        }
        return cues
    }

    private fun clean(s: String): String {
        val noTags = s.replace(Regex("<[^>]+>"), "")
        val decoded = android.text.Html.fromHtml(noTags, android.text.Html.FROM_HTML_MODE_LEGACY).toString()
        return decoded.replace('\n', ' ').replace(Regex("""\s+"""), " ").trim()
    }

    /** Joins short cues into readable rows: about a sentence, at most ~8 seconds each. */
    fun merge(cues: List<TranscriptCue>): List<TranscriptSegment> {
        val result = mutableListOf<TranscriptSegment>()
        val sb = StringBuilder()
        var start = 0.0
        var end = 0.0
        fun flush() {
            if (sb.isEmpty()) return
            result += TranscriptSegment(result.size, start, end, sb.toString())
            sb.setLength(0)
        }
        for (c in cues) {
            if (sb.isEmpty()) start = c.start else sb.append(' ')
            sb.append(c.text)
            end = c.end
            val sentenceEnd = ".?!…♪])\"".contains(c.text.last())
            if ((sentenceEnd && sb.length >= 20) || sb.length >= 100 || end - start >= 8) flush()
        }
        flush()
        return result
    }

    // ------------------------------------------------------------ export

    fun toText(segments: List<TranscriptSegment>, timestamps: Boolean): String {
        val sb = StringBuilder()
        if (timestamps) {
            segments.forEach { sb.append('[').append(it.startText).append("] ").append(it.text).append('\n') }
            return sb.toString()
        }
        var paragraphStart = -1.0
        for (s in segments) {
            if (paragraphStart < 0) paragraphStart = s.start else sb.append(' ')
            sb.append(s.text)
            if (s.start - paragraphStart >= 30 && s.text.isNotEmpty() && ".?!".contains(s.text.last())) {
                sb.append("\n\n")
                paragraphStart = -1.0
            }
        }
        return sb.toString().trim() + "\n"
    }

    fun toSrt(cues: List<TranscriptCue>): String = buildString {
        cues.forEachIndexed { i, c ->
            append(i + 1).append('\n').append(stamp(c.start, ',')).append(" --> ").append(stamp(c.end, ',')).append('\n')
            append(c.text).append("\n\n")
        }
    }

    fun toVtt(cues: List<TranscriptCue>): String = buildString {
        append("WEBVTT\n\n")
        cues.forEach { c -> append(stamp(c.start, '.')).append(" --> ").append(stamp(c.end, '.')).append('\n').append(c.text).append("\n\n") }
    }

    private val prettyJson = Json { prettyPrint = true }

    fun toJson(segments: List<TranscriptSegment>): String {
        val arr = buildJsonArray {
            segments.forEach { s -> add(buildJsonObject { put("start", s.start); put("end", s.end); put("text", s.text) }) }
        }
        return prettyJson.encodeToString(JsonArray.serializer(), arr)
    }

    fun export(format: TranscriptExport, cues: List<TranscriptCue>, segments: List<TranscriptSegment>, timestamps: Boolean, header: String): String =
        when (format) {
            TranscriptExport.SRT -> toSrt(cues)
            TranscriptExport.VTT -> toVtt(cues)
            TranscriptExport.JSON -> toJson(segments)
            TranscriptExport.TXT -> header + toText(segments, timestamps)
        }

    private fun stamp(seconds: Double, ms: Char): String {
        val total = Math.round(seconds.coerceAtLeast(0.0) * 1000)
        val h = total / 3_600_000
        val m = (total / 60_000) % 60
        val s = (total / 1000) % 60
        val milli = total % 1000
        return String.format(Locale.US, "%02d:%02d:%02d%c%03d", h, m, s, ms, milli)
    }

    @Suppress("unused") private fun JsonPrimitive.text() = content
}
