package com.polemarxos.cinescout

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.json.JSONTokener
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset
import java.text.Normalizer
import java.util.Calendar
import java.util.Locale
import kotlin.math.abs
import kotlin.math.ln
import kotlin.math.min

enum class Status { WAITING, FOUND, NOT_FOUND, SENT, FAILED, READY }

/** One line of the user's list. */
data class MediaItem(
    val title: String,
    val altTitle: String = "",
    val year: Int = 0,
    val series: Boolean = false,
    val imdb: String = "",
    val season: Int = 0,
    val episode: Int = 0,
    val status: Status = Status.WAITING,
) {
    val key: String get() = "${imdb.ifEmpty { normalize(title) + "|" + year }}|$series|$season|$episode"
    val code: String get() = if (season <= 0) "" else "S%02d".format(Locale.ROOT, season) + if (episode > 0) "E%02d".format(Locale.ROOT, episode) else ""
    val display: String get() = title + (if (year > 0) " ($year)" else "") + (if (season > 0) " $code" else "")
}

/** Lower case, no accents, no punctuation. Apostrophes vanish, everything else becomes a space. */
fun normalize(s: String): String {
    val sb = StringBuilder()
    for (c in Normalizer.normalize(s.replace("&", " and "), Normalizer.Form.NFD)) {
        if (Character.getType(c) == Character.NON_SPACING_MARK.toInt() || c == '\'' || c == '\u2019' || c == '`') continue
        sb.append(if (c.isLetterOrDigit()) c.lowercaseChar().let { if (it == 'ς') 'σ' else it } else ' ')
    }
    return sb.split(' ').filter { it.isNotEmpty() }.joinToString(" ")
}

fun formatSize(bytes: Long): String {
    if (bytes <= 0) return "–"
    var v = bytes.toDouble()
    val units = listOf("B", "KB", "MB", "GB", "TB")
    var i = 0
    while (v >= 1024 && i < units.size - 1) { v /= 1024; i++ }
    return (if (i >= 3) "%.1f" else "%.0f").format(Locale.ROOT, v) + " " + units[i]
}

/** Reads IMDb, Letterboxd and Trakt exports, any CSV with a title column, and plain text. Same rules as the Windows app. */
object ListParser {
    private val titleCols = listOf("title", "name", "movie", "film", "show", "τιτλοσ", "ονομα", "ταινια", "σειρα")
    private val altCols = listOf("original title", "originaltitle", "original name")
    private val yearCols = listOf("year", "release year", "released year", "ετοσ", "χρονια")
    private val typeCols = listOf("title type", "type", "media type", "kind", "τυποσ", "ειδοσ")
    private val imdbCols = listOf("const", "imdb id", "imdb", "imdbid", "tconst")
    private val seasonCols = listOf("season", "season number", "σεζον", "κυκλοσ")
    private val episodeCols = listOf("episode", "episode number", "επεισοδιο")

    private val reImdb = Regex("\\btt\\d{7,9}\\b", RegexOption.IGNORE_CASE)
    private val reUrl = Regex("https?://\\S*tt\\d{7,9}\\S*", RegexOption.IGNORE_CASE)
    private val reBullet = Regex("^\\s*(?:(?:[-*•·]|\\d{1,4}[.)])\\s+)?(?:\\[[ xX]?\\]\\s*)?")
    private val reYearBr = Regex("[(\\[]\\s*((?:18|19|20)\\d\\d)\\s*(?:[-–]\\s*(?:\\d{4})?\\s*)?[)\\]]")
    private val reYearEnd = Regex("(?<=\\S)[\\s,;|–-]+((?:19|20)\\d\\d)\\s*$")
    private val reEp = Regex("\\bS(\\d{1,2})\\s*(?:E(\\d{1,3}))?\\b", RegexOption.IGNORE_CASE)
    private val reEpX = Regex("\\b(\\d{1,2})x(\\d{2,3})\\b", RegexOption.IGNORE_CASE)
    private val reSeason = Regex("(?:^|\\s)(?:season|σεζόν|σεζον|κύκλος|κυκλος)\\s+(\\d{1,2})\\b", RegexOption.IGNORE_CASE)
    private val reEpisode = Regex("(?:^|\\s)(?:episode|επεισόδιο|επεισοδιο)\\s+(\\d{1,3})\\b", RegexOption.IGNORE_CASE)

    fun decode(b: ByteArray): String {
        if (b.size >= 2 && b[0] == 0xFF.toByte() && b[1] == 0xFE.toByte()) return String(b, 2, b.size - 2, Charsets.UTF_16LE)
        if (b.size >= 2 && b[0] == 0xFE.toByte() && b[1] == 0xFF.toByte()) return String(b, 2, b.size - 2, Charsets.UTF_16BE)
        return try {
            Charsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(b)).toString().removePrefix("\uFEFF")
        } catch (_: CharacterCodingException) {
            String(b, Charset.forName("windows-1253"))
        }
    }

    fun parse(text: String): List<MediaItem> {
        val t = text.trim()
        var items: List<MediaItem>? = null
        if (t.startsWith("[") || t.startsWith("{")) items = try { parseJson(JSONTokener(t).nextValue()) } catch (_: JSONException) { null }
        if (items == null) items = parseCsv(t) ?: t.lines().filter { it.isNotBlank() && !it.trimStart().startsWith("#") }.map(::parseLine)
        return items.filter { it.title.isNotEmpty() }.distinctBy { it.key }
    }

    fun parseLine(line: String): MediaItem {
        var s = reBullet.replaceFirst(line.trim(), "")
        val imdb = reImdb.find(s)?.value?.lowercase(Locale.ROOT) ?: ""
        if (imdb.isNotEmpty()) s = reImdb.replace(reUrl.replace(s, " "), " ")
        var series = false; var season = 0; var episode = 0; var year = 0
        val ep = reEp.find(s) ?: reEpX.find(s)
        if (ep != null) {
            series = true; season = num(ep.groupValues[1]); episode = num(ep.groupValues[2]); s = s.removeRange(ep.range)
        } else reSeason.find(s)?.let { m ->
            series = true; season = num(m.groupValues[1]); s = s.removeRange(m.range)
            reEpisode.find(s)?.let { e -> episode = num(e.groupValues[1]); s = s.removeRange(e.range) }
        }
        (reYearBr.find(s) ?: reYearEnd.find(s.trimEnd()))?.let { m ->
            val y = num(m.groupValues[1])
            if (y <= Calendar.getInstance().get(Calendar.YEAR) + 3) { year = y; s = s.removeRange(m.range) }
        }
        val title = s.replace(Regex("\\s+"), " ").trim(' ', ',', ';', '|', '-', '–', '\t', '"')
        return MediaItem(title.ifEmpty { imdb }, "", year, series, imdb, season, episode)
    }

    private fun num(s: String): Int = Regex("\\d+").find(s)?.value?.toIntOrNull() ?: 0

    private fun isSeries(s: String): Boolean {
        val t = normalize(s).replace(" ", "")
        return "series" in t || "episode" in t || "show" in t || "season" in t || t == "tv" || t.startsWith("σειρ")
    }

    private fun parseCsv(t: String): List<MediaItem>? {
        val first = t.lineSequence().firstOrNull() ?: return null
        for (d in listOf(',', ';', '\t')) {
            val h = csvRows(first, d).firstOrNull()?.map(::normalize) ?: continue
            fun col(names: List<String>) = names.map { h.indexOf(it) }.firstOrNull { it >= 0 } ?: -1
            val ti = col(titleCols)
            if (ti < 0 || (h.size == 1 && d != ',')) continue
            val ai = col(altCols); val yi = col(yearCols); val ki = col(typeCols); val ii = col(imdbCols); val si = col(seasonCols); val ei = col(episodeCols)
            return csvRows(t, d).drop(1).mapNotNull { r ->
                fun cell(i: Int) = r.getOrNull(i)?.trim() ?: ""
                if (cell(ti).isEmpty()) return@mapNotNull null
                val season = num(cell(si))
                val it = MediaItem(
                    cell(ti), if (normalize(cell(ai)) != normalize(cell(ti))) cell(ai) else "", num(cell(yi)),
                    season > 0 || isSeries(cell(ki)), reImdb.find(cell(ii))?.value?.lowercase(Locale.ROOT) ?: "", season, num(cell(ei)),
                )
                if (yi >= 0 || si >= 0) it else parseLine(it.title).let { p ->
                    it.copy(title = p.title, year = p.year, series = it.series || p.series, season = p.season, episode = p.episode)
                }
            }
        }
        return null
    }

    private fun csvRows(t: String, d: Char): List<List<String>> {
        val rows = ArrayList<List<String>>(); var row = ArrayList<String>(); val sb = StringBuilder(); var q = false; var i = 0
        while (i < t.length) {
            val c = t[i]
            when {
                q -> if (c != '"') sb.append(c) else if (t.getOrNull(i + 1) == '"') { sb.append(c); i++ } else q = false
                c == '"' && sb.isEmpty() -> q = true
                c == d -> { row.add(sb.toString()); sb.clear() }
                c == '\n' || c == '\r' -> if (sb.isNotEmpty() || row.isNotEmpty()) { row.add(sb.toString()); sb.clear(); rows.add(row); row = ArrayList() }
                else -> sb.append(c)
            }
            i++
        }
        if (sb.isNotEmpty() || row.isNotEmpty()) { row.add(sb.toString()); rows.add(row) }
        return rows
    }

    private fun parseJson(n: Any?): List<MediaItem> {
        val arr = n as? JSONArray ?: (n as? JSONObject)?.let { o -> o.keys().asSequence().mapNotNull { o.optJSONArray(it) }.firstOrNull() } ?: return emptyList()
        return (0 until arr.length()).mapNotNull { i ->
            val e = arr.get(i)
            if (e is String) return@mapNotNull parseLine(e)
            val o = e as? JSONObject ?: return@mapNotNull null
            val show = o.optJSONObject("show")
            val src = o.optJSONObject("movie") ?: show ?: o
            fun part(name: String) = num(o.optJSONObject(name)?.optString("number") ?: o.optString(name))
            val season = o.optJSONObject("episode")?.let { num(it.optString("season")) } ?: part("season")
            val ids = src.optJSONObject("ids")?.optString("imdb") ?: listOf("imdb", "imdb_id", "imdbId").joinToString(" ") { src.optString(it) }
            MediaItem(
                src.optString("title").ifEmpty { src.optString("name") }, "", num(src.optString("year")),
                show != null || season > 0 || isSeries(o.optString("type")), reImdb.find(ids)?.value?.lowercase(Locale.ROOT) ?: "", season, part("episode"),
            )
        }
    }
}

/** A search result from Prowlarr. match: 2 = surely the title of the list, 1 = maybe, 0 = something else. */
data class Release(
    val guid: String, val indexerId: Int, val indexer: String, val title: String, val size: Long, val seeders: Int, val ageDays: Int,
    val torrent: Boolean = true, val downloadUrl: String = "", val magnetUrl: String = "", val infoUrl: String = "", val match: Int = 0,
) {
    val cam: Boolean get() = reCam.containsMatchIn(title)
    val resolution: Int get() = reRes.find(title)?.let { it.groupValues[1].toIntOrNull() ?: 2160 } ?: 0
    val quality: String get() = when { cam -> "CAM"; resolution == 0 -> "?"; resolution == 2160 -> "4K"; else -> "${resolution}p" }

    companion object {
        private val reRes = Regex("\\b(2160|1080|720|576|480)[pi]\\b|\\b(?:4k|uhd)\\b", RegexOption.IGNORE_CASE)
        private val reCam = Regex("\\b(cam|camrip|hdcam|ts|hdts|telesync|telecine|hdtc)\\b", RegexOption.IGNORE_CASE)
    }
}

object Matcher {
    private val reYear = Regex("\\b((?:19|20)\\d\\d)\\b")
    private val reEp = Regex("\\bs(\\d{1,2})\\s?(?:e(\\d{1,3}))?\\b")
    private val reEpX = Regex("\\b(\\d{1,2})x(\\d{2,3})\\b")
    private val reSeason = Regex("\\bseason (\\d{1,2})\\b")
    private val reStop = Regex("^(?:(?:19|20)\\d\\d|s\\d{1,2}(?:e\\d{1,3})?|\\d{1,2}x\\d{2,3}|season|complete|\\d{3,4}[pi]|4k|uhd|bluray|blu|brrip|bdrip|webrip|web|webdl|hdtv|dvdrip|dvd|remastered|extended|unrated|directors|multi|x26[45]|h26[45]|hevc|proper|repack|imax|remux|cam|hdcam|ts|hdts|xvid)$")

    fun score(item: MediaItem, releaseTitle: String): Int {
        val r = normalize(releaseTitle)
        return listOf(item.title, item.altTitle).map(::normalize).filter { it.isNotEmpty() }.maxOfOrNull { n ->
            if (r == n) return@maxOfOrNull 1
            if (!r.startsWith("$n ")) return@maxOfOrNull 0
            val rest = r.substring(n.length + 1)
            val exact = reStop.matches(rest.substringBefore(' '))
            if (item.series) return@maxOfOrNull if (!episodeFits(item, rest)) 0 else if (exact) 2 else 1
            if (item.year == 0 && reEp.containsMatchIn(rest)) return@maxOfOrNull if (exact) 1 else 0
            val ys = reYear.findAll(rest).map { it.value.toInt() }.toList()
            when {
                item.year == 0 || ys.isEmpty() -> if (!exact) 0 else if (item.year == 0) 2 else 1
                ys.any { abs(it - item.year) <= 1 } -> if (exact) 2 else 1
                else -> 0
            }
        } ?: 0
    }

    private fun episodeFits(item: MediaItem, rest: String): Boolean {
        if (item.season <= 0) return true
        reEpX.find(rest)?.let { return it.groupValues[1].toInt() == item.season && (item.episode <= 0 || it.groupValues[2].toInt() == item.episode) }
        reEp.find(rest)?.let {
            if (it.groupValues[1].toInt() != item.season) return false
            return item.episode <= 0 || it.groupValues[2].isEmpty() || it.groupValues[2].toInt() == item.episode
        }
        return reSeason.find(rest)?.let { it.groupValues[1].toInt() == item.season } ?: false
    }

    /** Orders results: right title first, then the wanted quality, then seeders. */
    fun rank(r: Release, preferred: Int): Double {
        val steps = listOf(0, 480, 576, 720, 1080, 2160)
        val i = steps.indexOf(r.resolution)
        var s = r.match * 10000.0
        s += if (preferred > 0) 600.0 - abs(steps.indexOf(preferred) - i) * 150 else i * 60.0
        if (r.cam) s -= 1500
        if (r.torrent) s += if (r.seeders <= 0) -1200.0 else min(200.0, ln(1.0 + r.seeders) / ln(2.0) * 20)
        return s
    }
}
