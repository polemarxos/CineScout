package com.polemarxos.cinescout

import androidx.compose.runtime.mutableStateListOf
import org.json.JSONArray
import org.json.JSONObject

/**
 * Signs in the list that a torrent may not be the movie. They are hints and not proof, so nothing is hidden or blocked. What the torrent
 * itself shows (the name of the video, programs, the length) is looked at by the engine. The Windows app has the same rules.
 */
object Fakes {
    /** Torrents that the person looked at and found to be something else, by their title, until the app ends. */
    val seen = mutableStateListOf<String>()
    /** Torrents that the person wants to play all the same. */
    val trusted = mutableSetOf<String>()

    /** "cinema" = a copy that can't exist yet, "small" = too few bytes for the quality in its name, "" = no sign. */
    fun sign(r: Release, series: Boolean, minutes: Int, onlyCinema: Boolean): String {
        if (series) return ""
        if (onlyCinema && !r.cam) return "cinema"
        // Megabytes for each minute that even the smallest real copies have.
        val least = when (r.resolution) { 2160 -> 12.0; 1080 -> 5.0; 720 -> 2.5; else -> 0.0 }
        return if (r.size > 0 && r.size / 1048576.0 < least * (if (minutes > 0) minutes else 80)) "small" else ""
    }

    private val reTime = Regex("^\\s*(?:(\\d{1,2})\\s*h\\D*)?(?:(\\d{1,3})\\s*(?:m|$))?", RegexOption.IGNORE_CASE)
    /** "153 min", "2h 33min" and "2h" in minutes, 0 = not known. */
    fun minutes(runtime: String): Int = reTime.find(runtime)?.let { (it.groupValues[1].toIntOrNull() ?: 0) * 60 + (it.groupValues[2].toIntOrNull() ?: 0) } ?: 0

    /** From TMDB: the film is in cinemas or not even there yet, and nobody can have it at home. */
    fun onlyInCinemas(movie: JSONObject, today: java.time.LocalDate): Boolean {
        fun list(a: JSONArray?) = if (a == null) emptyList() else (0 until a.length()).mapNotNull { a.optJSONObject(it) }
        var cinema: java.time.LocalDate? = null
        for (x in list(movie.optJSONObject("release_dates")?.optJSONArray("results")).flatMap { list(it.optJSONArray("release_dates")) }) {
            val d = try { java.time.LocalDate.parse(x.optString("release_date").take(10)) } catch (_: java.time.format.DateTimeParseException) { continue }
            when (x.optInt("type")) {
                4, 5, 6 -> if (d <= today.plusDays(1)) return false
                2, 3 -> if (cinema == null || d < cinema) cinema = d
            }
        }
        val services = movie.optJSONObject("watch/providers")?.optJSONObject("results")
        if (services != null && services.keys().asSequence().any { c -> services.optJSONObject(c)?.let { s -> s.keys().asSequence().any { k -> (s.optJSONArray(k)?.length() ?: 0) > 0 } } == true }) return false
        // After some months a missing date says more about the list than about the film.
        return cinema != null && cinema > today.minusDays(120)
    }

    fun text(sign: String): Int = when (sign) { "cinema" -> R.string.fake_cinema; "small" -> R.string.fake_small; "seen" -> R.string.fake_seen; "program" -> R.string.fake_program; else -> R.string.fake_name }
}
