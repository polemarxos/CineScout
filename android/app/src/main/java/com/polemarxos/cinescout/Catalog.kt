package com.polemarxos.cinescout

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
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
    /** When it came out, if the source knows the day, and how much it is looked at now (TMDB's numbers). */
    val released: Instant? = null, val popularity: Double = 0.0,
) {
    val poster: String get() = Catalog.poster(imdb)
    fun toItem() = MediaItem(title, year = year, series = series, imdb = imdb)
}

data class Episode(val season: Int, val number: Int, val title: String, val aired: Instant?)

class HttpException(val code: Int) : IOException("HTTP $code")

/** [source] is empty for a file that came with the torrent; then [data] is already here. [score]: how many words of its name are in the name of the release. */
class Subtitle(val lang: String, val name: String, val url: String, val source: String = "", val score: Int = 0, val data: ByteArray? = null, val ext: String = ".srt", val season: Int = 0, val episode: Int = 0)

/** Popular titles, posters and subtitles from Stremio's open add-ons. No account and no key. */
object Catalog {
    const val BASE = "https://v3-cinemeta.strem.io"
    private const val SUBS = "https://opensubtitles-v3.strem.io"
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
            if (c.responseCode != 200) throw HttpException(c.responseCode)
            c.inputStream.use { it.readBytes() }
        } catch (e: IOException) { DebugLog.error("http", url, e); throw e } finally { c.disconnect() }
    } }

    private const val PAGE = 50
    const val POPULAR = 0
    const val NEWEST = 1

    fun listUrl(series: Boolean, list: Int, genre: String, search: String, skip: Int, year: Int = 0): String {
        val type = if (series) "series" else "movie"
        fun enc(s: String) = URLEncoder.encode(s, "UTF-8").replace("+", "%20")
        if (search.isNotEmpty()) return "$BASE/catalog/$type/top/search=${enc(search)}.json"
        val extra = ArrayList<String>()
        if (list == NEWEST) extra += "genre=$year" else if (genre.isNotEmpty()) extra += "genre=${enc(genre)}"
        if (skip > 0) extra += "skip=$skip"
        return "$BASE/catalog/$type/${if (list == NEWEST) "year" else "top"}" + (if (extra.isEmpty()) "" else "/" + extra.joinToString("&")) + ".json"
    }

    /**
     * One part of a list, really in order, and whether there is more. The source sends its pages in an order of its own, so enough pages are read
     * together and sorted here: popular in parts of 200, best rated among the 500 most watched, newest one whole year after the other.
     */
    suspend fun list(series: Boolean, list: Int, genre: String, search: String, part: Int): Pair<List<Entry>, Boolean> = coroutineScope {
        if (search.isNotEmpty()) return@coroutineScope sortFound(page(listUrl(series, list, "", search, 0), series).first, search, list) to false
        val year = Calendar.getInstance().get(Calendar.YEAR) - part
        val count = intArrayOf(4, 12, 10)[list]
        val first = if (list == POPULAR) part * count else 0
        val all = ArrayList<Entry>(); var more = true
        // Four at a time; a page with nothing in it is the end.
        for (some in (first until first + count).chunked(4)) {
            for ((l, raw) in some.map { async { page(listUrl(series, list, genre, "", it * PAGE, year), series) } }.awaitAll()) { all += l; if (raw == 0) more = false }
            if (!more) break
        }
        sort(all, list, genre, year) to when (list) { POPULAR -> more; NEWEST -> part < 40; else -> false }
    }

    /** The order that the name of the list promises. */
    fun sort(all: List<Entry>, list: Int, genre: String, year: Int): List<Entry> {
        val one = all.distinctBy { it.imdb }
        fun stars(e: Entry) = e.rating.toDoubleOrNull() ?: 0.0
        return when (list) {
            POPULAR -> one.sortedByDescending { it.popularity }
            // The source also sends a few of other years. What has no day comes last in its year.
            NEWEST -> one.filter { it.year == year && (genre.isEmpty() || genre in it.genres.split(", ")) }.sortedWith(compareByDescending<Entry> { it.released ?: Instant.MIN }.thenByDescending { it.popularity })
            else -> one.filter { stars(it) > 0 }.sortedWith(compareByDescending<Entry> { stars(it) }.thenByDescending { it.popularity })
        }
    }

    /** A search: as the source sends it (best match first), newest first, or oldest first. What only resembles the words comes last. */
    fun sortFound(all: List<Entry>, search: String, list: Int): List<Entry> {
        if (list == POPULAR) return all
        val q = normalize(search).replace(" ", "")
        val hit = compareBy<Entry> { if (q in normalize(it.title).replace(" ", "")) 0 else 1 }
        return all.sortedWith(if (list == NEWEST) hit.thenByDescending { it.year } else hit.thenBy { if (it.year == 0) 9999 else it.year })
    }

    private val pages = java.util.concurrent.ConcurrentHashMap<String, Pair<Long, Pair<List<Entry>, Int>>>()

    /** The number is how many the server sent. A page is kept for half an hour, so changing between lists is quick. */
    private suspend fun page(url: String, series: Boolean): Pair<List<Entry>, Int> {
        val t = System.currentTimeMillis()
        pages[url]?.let { (at, p) -> if (t - at < 1_800_000) return p }
        val text = String(get(url))
        val p = kotlinx.coroutines.withContext(Dispatchers.Default) { parse(text, series, Instant.now()) }
        if (pages.size > 150) pages.clear()
        pages[url] = t to p
        return p
    }

    fun parse(json: String, series: Boolean, now: Instant): Pair<List<Entry>, Int> {
        val a = JSONObject(json).optJSONArray("metas") ?: return emptyList<Entry>() to 0
        val year = now.atZone(java.time.ZoneOffset.UTC).year
        val r = (0 until a.length()).mapNotNull { i ->
            val o = a.optJSONObject(i) ?: return@mapNotNull null
            val e = entry(o, series)
            // What is not out yet can't be found anywhere, so it is left out.
            if ((e.released != null && e.released > now) || e.year > year || (!series && o.has("released") && e.released == null)) return@mapNotNull null
            e.takeIf { it.title.isNotEmpty() && it.imdb.startsWith("tt") }
        }
        return r to a.length()
    }

    private fun entry(o: JSONObject, series: Boolean): Entry {
        fun s(k: String) = if (o.isNull(k)) "" else o.optString(k)
        val g = o.optJSONArray("genres") ?: o.optJSONArray("genre") ?: JSONArray()
        return Entry(
            s("imdb_id").ifEmpty { s("id") }, s("name"), Regex("\\d{4}").find(s("year").ifEmpty { s("releaseInfo") })?.value?.toInt() ?: 0, series,
            s("imdbRating"), s("description"), (0 until g.length()).joinToString(", ") { g.optString(it) },
            try { Instant.parse(s("released")) } catch (_: DateTimeParseException) { null }, o.optJSONObject("popularities")?.optDouble("moviedb", 0.0) ?: 0.0,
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

    /** The person's own free key of subdl.com, a second place to look. */
    @Volatile var subdl = ""
    /** SubDL did not take the key. */
    @Volatile var subdlRefused = false

    /** In the wanted languages, from every site. Those made for the same release come first. One site that is down does not matter. */
    suspend fun subtitles(it: MediaItem, release: String): List<Subtitle> {
        if (it.series && (it.season <= 0 || it.episode <= 0)) return emptyList()
        val id = findImdb(it)
        if (id.isEmpty()) return emptyList()
        var failed: IOException? = null
        suspend fun site(f: suspend () -> List<Subtitle>): List<Subtitle> = try { f() } catch (e: IOException) { failed = failed ?: e; emptyList() } catch (e: JSONException) { failed = failed ?: IOException(e); emptyList() }
        val key = subdl
        val all = coroutineScope {
            val first = async { site { parseSubtitles(String(get("$SUBS/subtitles/" + (if (it.series) "series/$id:${it.season}:${it.episode}" else "movie/$id") + ".json")), release) } }
            val more = if (key.isEmpty()) emptyList() else languages.map { l -> async { site { subdl(key, id, it, l, release) } } }
            first.await() + more.awaitAll().flatten()
        }
        // Told only when nothing was found, so that a download asks again later.
        if (all.isEmpty()) failed?.let { e -> throw e }
        return sorted(all)
    }

    private fun sorted(all: List<Subtitle>) = languages.flatMap { l -> all.filter { it.lang == l }.sortedByDescending { it.score }.take(20) }

    private suspend fun subdl(key: String, id: String, it: MediaItem, lang: String, release: String): List<Subtitle> {
        val u = "https://api.subdl.com/api/v1/subtitles?api_key=" + URLEncoder.encode(key, "UTF-8") + "&imdb_id=$id&type=" + (if (it.series) "tv&season_number=${it.season}&episode_number=${it.episode}&unpack=1" else "movie") +
            "&languages=${SubSources.code(lang)}&subs_per_page=30&releases=1&client=custom_integration"
        val json = try { String(get(u)) } catch (e: HttpException) {
            when (e.code) { 401, 403 -> { subdlRefused = true; return emptyList() }; 404 -> return emptyList(); else -> throw e }
        }
        subdlRefused = SubSources.refused(json)
        return if (subdlRefused) emptyList() else SubSources.parse(json, lang, if (it.series) it.season else 0, if (it.series) it.episode else 0, release)
    }

    fun parseSubtitles(json: String, release: String): List<Subtitle> {
        val a = JSONObject(json).optJSONArray("subtitles") ?: return emptyList()
        val want = SubSources.words(release)
        return sorted((0 until a.length()).mapNotNull { a.optJSONObject(it) }.map { o -> o.optString("subtitleFileName").let { Subtitle(Languages.same(o.optString("lang")), it, o.optString("url"), "OpenSubtitles", SubSources.score(it, want)) } }.filter { it.url.startsWith("https://") })
    }

    suspend fun download(s: Subtitle, dir: File): File = save(s, File(dir, "sub-${System.nanoTime()}.${Languages.ext(s.lang)}"))

    /** Always UTF-8 with a mark, which old players and televisions need for Greek. Adds the ending and returns the whole name. */
    suspend fun save(s: Subtitle, base: File): File {
        val b = s.data ?: get(s.url)
        return runInterruptible(Dispatchers.IO) {
            val (text, ext) = SubSources.open(b, s.ext, s.season, s.episode)
            File(base.path + ext).apply { parentFile?.mkdirs(); writeText("\uFEFF" + text) }
        }
    }
}
