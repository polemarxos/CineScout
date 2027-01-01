package com.polemarxos.cinescout

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.net.URLEncoder

data class Picture(val small: String, val large: String)
data class Trailer(val id: String, val name: String) {
    val url get() = "https://www.youtube.com/watch?v=$id"
    val thumb get() = "https://i.ytimg.com/vi/$id/mqdefault.jpg"
}
/** rating 0 = none given */
data class Review(val author: String, val rating: Int, val written: String, val text: String)

/** Everything the page of a title shows. The Windows app fills the same fields by the same rules. */
data class TitleInfo(
    val description: String = "", val genres: String = "", val rating: String = "", val runtime: String = "", val year: String = "", val cast: String = "",
    val director: String = "", val writer: String = "", val country: String = "", val awards: String = "", val backdrop: String = "",
    val trailers: List<Trailer> = emptyList(), val pictures: List<Picture> = emptyList(), val reviews: List<Review> = emptyList(), val badKey: Boolean = false,
    /** The film is not out for home viewing yet. Only TMDB tells this. */
    val onlyCinema: Boolean = false,
)

/** Without a key from Cinemeta and TVmaze; with the person's own free TMDB key also from there. */
object TitleInfos {
    private const val TMDB = "https://api.themoviedb.org/3"
    private const val PICS = "https://image.tmdb.org/t/p/"

    suspend fun load(series: Boolean, imdb: String, greek: Boolean, key: String): TitleInfo {
        var i = TitleInfo(); var problem: IOException? = null
        try { i = meta(i, Catalog.text("${Catalog.BASE}/meta/${if (series) "series" else "movie"}/$imdb.json")) } catch (e: IOException) { problem = e } catch (e: JSONException) { problem = IOException(e) }
        if (key.isNotEmpty()) try {
            val id = JSONObject(ask("/find/$imdb?external_source=imdb_id", key)).optJSONArray(if (series) "tv_results" else "movie_results")?.optJSONObject(0)?.optString("id") ?: ""
            if (id.isNotEmpty()) {
                val path = "/${if (series) "tv" else "movie"}/$id"
                i = tmdb(i, ask("$path?append_to_response=videos,images,credits${if (series) "" else ",release_dates,watch/providers"}&language=${if (greek) "el-GR" else "en-US"}&include_image_language=en,null&include_video_language=el,en", key))
                i = reviews(i, ask("$path/reviews", key))
            }
            problem = null
        } catch (e: IOException) { if (e.message == "HTTP 401") i = i.copy(badKey = true) } catch (_: JSONException) { }
        if (series && i.pictures.size < 2) try {
            val show = JSONObject(Catalog.text("https://api.tvmaze.com/lookup/shows?imdb=$imdb")).optString("id")
            if (show.isNotEmpty()) i = maze(i, Catalog.text("https://api.tvmaze.com/shows/$show/images"))
        } catch (_: IOException) { } catch (_: JSONException) { }
        problem?.let { throw it }
        return i
    }

    // The short key goes into the address, the long "read access token" into a header.
    private suspend fun ask(path: String, key: String): String =
        if (key.length > 60) Catalog.text(TMDB + path, "Bearer $key") else Catalog.text(TMDB + path + (if ('?' in path) "&" else "?") + "api_key=" + URLEncoder.encode(key, "UTF-8"))

    private fun JSONObject?.s(k: String): String = this?.opt(k).let { if (it == null || it == JSONObject.NULL || it is JSONObject || it is JSONArray) "" else it.toString().trim() }
    private fun JSONObject?.l(k: String): List<JSONObject> = this?.optJSONArray(k).objects()
    private fun JSONArray?.objects(): List<JSONObject> = if (this == null) emptyList() else (0 until length()).mapNotNull { optJSONObject(it) }
    private fun JSONObject.names(k: String): String {
        val a = optJSONArray(k) ?: return s(k)
        return (0 until a.length()).filter { !a.isNull(it) }.map { a.optString(it) }.filter(String::isNotEmpty).joinToString(", ")
    }

    private fun List<Trailer>.with(id: String, name: String): List<Trailer> =
        if (id.isEmpty() || !Regex("[A-Za-z0-9_-]+").matches(id) || any { it.id == id } || size >= 8) this else this + Trailer(id, name)

    fun meta(i: TitleInfo, json: String): TitleInfo {
        val m = JSONObject(json).optJSONObject("meta") ?: return i
        val back = m.s("background")
        return i.copy(
            description = m.s("description"), rating = m.s("imdbRating"), runtime = m.s("runtime"), year = m.s("releaseInfo").ifEmpty { m.s("year") },
            genres = m.names(if (m.has("genres") && !m.isNull("genres")) "genres" else "genre"), cast = m.names("cast"), director = m.names("director"), writer = m.names("writer"),
            country = m.s("country"), awards = m.s("awards"), backdrop = back,
            pictures = if (back.isEmpty()) i.pictures else i.pictures + Picture(back.replace("/background/medium/", "/background/small/"), back),
            trailers = m.l("trailers").fold(i.trailers) { l, t -> l.with(t.s("source"), "") },
        )
    }

    fun tmdb(i: TitleInfo, json: String): TitleInfo {
        val m = JSONObject(json)
        val g = m.l("genres").map { it.s("name") }.filter(String::isNotEmpty)
        val people = m.optJSONObject("credits").l("cast").take(12).map { it.s("name") + if (it.s("character").isEmpty()) "" else " (${it.s("character")})" }
        // Official trailers first, then the ones that were known already.
        var t = m.optJSONObject("videos").l("results").filter { it.s("site") == "YouTube" && (it.s("type") == "Trailer" || it.s("type") == "Teaser") }
            .sortedBy { (if (it.s("type") == "Trailer") 0 else 2) + if (it.s("official") == "true") 0 else 1 }.fold(emptyList<Trailer>()) { l, x -> l.with(x.s("key"), x.s("name")) }
        t = i.trailers.fold(t) { l, x -> l.with(x.id, x.name) }
        val pics = m.optJSONObject("images").l("backdrops").map { it.s("file_path") }.filter { it.startsWith("/") }.take(24).map { Picture(PICS + "w300" + it, PICS + "w1280" + it) }
        return i.copy(
            description = m.s("overview").ifEmpty { i.description }, genres = if (g.isEmpty()) i.genres else g.joinToString(", "), cast = if (people.isEmpty()) i.cast else people.joinToString(", "),
            trailers = t, pictures = pics.ifEmpty { i.pictures }, backdrop = i.backdrop.ifEmpty { pics.firstOrNull()?.large ?: "" },
            onlyCinema = Fakes.onlyInCinemas(m, java.time.LocalDate.now(java.time.ZoneOffset.UTC)), runtime = i.runtime.ifEmpty { m.optInt("runtime").let { if (it > 0) "$it min" else "" } },
        )
    }

    fun reviews(i: TitleInfo, json: String) = i.copy(reviews = i.reviews + JSONObject(json).l("results").take(20).filter { it.s("content").isNotEmpty() }.map { r ->
        Review(r.s("author"), (r.optJSONObject("author_details").s("rating").toDoubleOrNull() ?: 0.0).toInt(), r.s("created_at").let { if (it.length >= 10) it.take(10) else "" },
            r.s("content").replace("\r\n", "\n").replace('\r', '\n').replace("**", "").replace("__", ""))
    })

    /** Scenes of a series first, posters after them. */
    fun maze(i: TitleInfo, json: String): TitleInfo {
        val a = if (json.trimStart().startsWith("[")) JSONArray(json).objects() else return i
        return i.copy(pictures = i.pictures + a.filter { it.s("type") == "background" || it.s("type") == "poster" }.sortedBy { if (it.s("type") == "background") 0 else 1 }.take(23).mapNotNull { p ->
            val r = p.optJSONObject("resolutions"); val big = r?.optJSONObject("original").s("url")
            if (big.startsWith("https://")) Picture(r?.optJSONObject("medium").s("url").ifEmpty { big }, big) else null
        })
    }

    /** One text with everything, to compare both apps in the tests. */
    fun flat(i: TitleInfo) = (listOf(i.description, i.genres, i.rating, i.runtime, i.year, i.cast, i.director, i.writer, i.country, i.awards, i.backdrop) +
        i.trailers.map { "T ${it.id} ${it.name}" } + i.pictures.map { "P ${it.small} ${it.large}" } + i.reviews.map { "R ${it.author} ${it.rating} ${it.written} ${it.text.replace("\n", "/")}" }).joinToString("\n")
}
