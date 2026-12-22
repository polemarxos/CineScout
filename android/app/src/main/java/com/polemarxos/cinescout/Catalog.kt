package com.polemarxos.cinescout

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runInterruptible
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.time.Instant
import java.time.format.DateTimeParseException
import java.util.Calendar
import kotlin.math.abs

data class Entry(
    val imdb: String, val title: String, val year: Int, val series: Boolean,
    val rating: String = "", val description: String = "", val genres: String = "",
) {
    val poster: String get() = Catalog.poster(imdb)
    fun toItem() = MediaItem(title, year = year, series = series, imdb = imdb)
}

data class Episode(val season: Int, val number: Int, val title: String, val aired: Instant?)

data class Subtitle(val lang: String, val name: String, val url: String)

/** Popular titles, posters and subtitles from Stremio's open add-ons. No account and no key. */
object Catalog {
    const val BASE = "https://v3-cinemeta.strem.io"
    private const val SUBS = "https://opensubtitles-v3.strem.io"
    val lists = listOf("top", "year", "imdbRating")
    val genres = listOf("Action", "Adventure", "Animation", "Biography", "Comedy", "Crime", "Documentary", "Drama", "Family", "Fantasy", "History", "Horror", "Mystery", "Romance", "Sci-Fi", "Sport", "Thriller", "War", "Western")

    fun poster(imdb: String) = "https://images.metahub.space/poster/small/$imdb/img"

    private val others = java.util.concurrent.ConcurrentHashMap<String, String>()

    /** For titles that the first source has no poster of: IMDb's picture in a small size, "" when there is none either. */
    suspend fun otherPoster(imdb: String): String = others[imdb] ?: parseOther(String(get("https://v3.sg.media-imdb.com/suggestion/x/$imdb.json")), imdb).also { others[imdb] = it }

    fun parseOther(json: String, imdb: String): String = try {
        val d = org.json.JSONObject(json).optJSONArray("d")
        val u = (0 until (d?.length() ?: 0)).mapNotNull { d!!.optJSONObject(it) }.firstOrNull { it.optString("id") == imdb }?.optJSONObject("i")?.optString("imageUrl") ?: ""
        if (u.startsWith("https://m.media-amazon.com/")) u.replace("._V1_.jpg", "._V1_UX300_.jpg") else ""
    } catch (_: org.json.JSONException) { "" }

    suspend fun text(url: String, auth: String = ""): String = String(get(url, auth))

    private suspend fun get(url: String, auth: String = ""): ByteArray = NetEngine.route(url).let { u -> runInterruptible(Dispatchers.IO) {
        val c = URL(u).openConnection() as HttpURLConnection
        try {
            c.connectTimeout = 10_000; c.readTimeout = 25_000
            if (auth.isNotEmpty()) c.setRequestProperty("Authorization", auth)
            if (c.responseCode != 200) throw IOException("HTTP ${c.responseCode}")
            c.inputStream.use { it.readBytes() }
        } catch (e: IOException) { DebugLog.error("http", url, e); throw e } finally { c.disconnect() }
    } }

    fun listUrl(series: Boolean, list: Int, genre: String, search: String, skip: Int): String {
        val type = if (series) "series" else "movie"
        fun enc(s: String) = URLEncoder.encode(s, "UTF-8").replace("+", "%20")
        if (search.isNotEmpty()) return "$BASE/catalog/$type/top/search=${enc(search)}.json"
        val extra = ArrayList<String>()
        if (list == 1) extra += "genre=${Calendar.getInstance().get(Calendar.YEAR)}" else if (genre.isNotEmpty()) extra += "genre=${enc(genre)}"
        if (skip > 0) extra += "skip=$skip"
        return "$BASE/catalog/$type/${lists[list]}" + (if (extra.isEmpty()) "" else "/" + extra.joinToString("&")) + ".json"
    }

    /** The number is how many the server sent, which is what the next page skips. */
    suspend fun list(series: Boolean, list: Int, genre: String, search: String, skip: Int): Pair<List<Entry>, Int> =
        parse(String(get(listUrl(series, list, genre, search, skip))), series, Instant.now())

    fun parse(json: String, series: Boolean, now: Instant): Pair<List<Entry>, Int> {
        val a = JSONObject(json).optJSONArray("metas") ?: return emptyList<Entry>() to 0
        val r = (0 until a.length()).mapNotNull { i ->
            val o = a.optJSONObject(i) ?: return@mapNotNull null
            // Films that are not out yet can't be found anywhere, so they are left out.
            if (!series && o.has("released")) {
                val d = try { Instant.parse(o.optString("released")) } catch (_: DateTimeParseException) { return@mapNotNull null }
                if (d > now) return@mapNotNull null
            }
            entry(o, series).takeIf { it.title.isNotEmpty() && it.imdb.startsWith("tt") }
        }
        return r to a.length()
    }

    private fun entry(o: JSONObject, series: Boolean): Entry {
        fun s(k: String) = if (o.isNull(k)) "" else o.optString(k)
        val g = o.optJSONArray("genres") ?: o.optJSONArray("genre") ?: JSONArray()
        return Entry(
            s("imdb_id").ifEmpty { s("id") }, s("name"), Regex("\\d{4}").find(s("year").ifEmpty { s("releaseInfo") })?.value?.toInt() ?: 0, series,
            s("imdbRating"), s("description"), (0 until g.length()).joinToString(", ") { g.optString(it) },
        )
    }

    suspend fun meta(series: Boolean, imdb: String): Entry? = try {
        JSONObject(String(get("$BASE/meta/${if (series) "series" else "movie"}/$imdb.json"))).optJSONObject("meta")?.let { entry(it, series) }
    } catch (_: JSONException) { null }

    /** All episodes in order: season 1, 2, 3 … and the specials (season 0) last. */
    suspend fun episodes(it: MediaItem): List<Episode> {
        val id = findImdb(it)
        return if (id.isEmpty()) emptyList() else parseEpisodes(String(get("$BASE/meta/series/$id.json")))
    }

    fun parseEpisodes(json: String): List<Episode> {
        val a = JSONObject(json).optJSONObject("meta")?.optJSONArray("videos") ?: return emptyList()
        return (0 until a.length()).mapNotNull { i ->
            val o = a.optJSONObject(i) ?: return@mapNotNull null
            fun s(k: String) = if (o.isNull(k)) "" else o.optString(k)
            val season = s("season").toIntOrNull() ?: return@mapNotNull null
            val n = s("episode").ifEmpty { s("number") }.toIntOrNull()?.takeIf { it > 0 } ?: return@mapNotNull null
            Episode(season, n, s("name").ifEmpty { s("title") }, try { Instant.parse(s("released").ifEmpty { s("firstAired") }) } catch (_: DateTimeParseException) { null })
        }.distinctBy { it.season to it.number }.sortedWith(compareBy({ if (it.season == 0) Int.MAX_VALUE else it.season }, { it.number }))
    }

    /** The first aired episode that was not watched. Specials are never chosen by themselves. */
    fun nextEpisode(all: List<Episode>, now: Instant, watched: (Episode) -> Boolean): Episode? {
        val main = all.filter { it.season > 0 && (it.aired == null || it.aired <= now) }
        return main.firstOrNull { !watched(it) } ?: main.firstOrNull()
    }

    /** The episode after this one that is already on the air. */
    fun following(all: List<Episode>, season: Int, number: Int, now: Instant): Episode? =
        all.firstOrNull { it.season > 0 && (it.aired == null || it.aired <= now) && (it.season > season || (it.season == season && it.number > number)) }

    /** Finds the IMDb number of a title that came from a plain text list. Only a sure match counts. */
    suspend fun findImdb(it: MediaItem): String {
        if (it.imdb.isNotEmpty()) return it.imdb
        val t = normalize(it.title)
        return list(it.series, 0, "", it.title, 0).first.firstOrNull { e -> normalize(e.title) == t && (it.year == 0 || abs(e.year - it.year) <= 1) }?.imdb ?: ""
    }

    /** The wanted languages in order; the first one shows by itself. */
    @Volatile var languages = listOf("ell", "eng")

    /** In the wanted languages. Those made for the same release come first. */
    suspend fun subtitles(it: MediaItem, release: String): List<Subtitle> {
        if (it.series && (it.season <= 0 || it.episode <= 0)) return emptyList()
        val id = findImdb(it)
        if (id.isEmpty()) return emptyList()
        return parseSubtitles(String(get("$SUBS/subtitles/" + (if (it.series) "series/$id:${it.season}:${it.episode}" else "movie/$id") + ".json")), release)
    }

    fun parseSubtitles(json: String, release: String): List<Subtitle> {
        val a = JSONObject(json).optJSONArray("subtitles") ?: return emptyList()
        val want = normalize(release).split(' ').toSet()
        val all = (0 until a.length()).mapNotNull { a.optJSONObject(it) }.map { Subtitle(Languages.same(it.optString("lang")), it.optString("subtitleFileName"), it.optString("url")) }.filter { it.url.startsWith("https://") }
        return languages.flatMap { l -> all.filter { it.lang == l }.sortedByDescending { s -> normalize(s.name).split(' ').toSet().count { it in want } }.take(12) }
    }

    suspend fun download(s: Subtitle, dir: File): File {
        val f = File(dir, "sub-${System.nanoTime()}.${s.lang}.srt")
        save(s, f)
        return f
    }

    /** Always UTF-8 with a mark, which old players and televisions need for Greek. */
    suspend fun save(s: Subtitle, f: File) {
        val text = ListParser.decode(get(s.url))
        if (text.isBlank()) throw IOException("empty")
        runInterruptible(Dispatchers.IO) { f.parentFile?.mkdirs(); f.writeText("\uFEFF" + text) }
    }
}
