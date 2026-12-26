package com.polemarxos.cinescout

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.json.JSONTokener
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.net.URLDecoder
import java.net.URLEncoder
import java.util.Locale
import kotlin.coroutines.coroutineContext

class ProwlarrException(val code: Int, message: String = "") : Exception(message)

data class Target(val magnet: String = "", val data: ByteArray? = null)

/** out = the address from outside the home, "" when there is none. */
data class Server(val url: String, val key: String, val out: String = "") {
    companion object {
        fun clean(u: String): String = u.trim().trimEnd('/').let { if (it.isNotEmpty() && "://" !in it) "http://$it" else it }

        fun good(u: String) = runCatching { java.net.URI(u).let { (it.scheme == "http" || it.scheme == "https") && !it.host.isNullOrEmpty() } }.getOrDefault(false)

        /** cinescout://pair?u=address&k=key, the code shown by the Windows app. */
        fun fromCode(code: String): Server? {
            if (!code.trim().startsWith("cinescout://pair?")) return null
            val q = code.trim().substringAfter('?').split('&').associate {
                it.substringBefore('=') to runCatching { URLDecoder.decode(it.substringAfter('=', "").replace("+", "%2B"), "UTF-8") }.getOrDefault("")
            }
            val u = q["u"] ?: ""; val k = q["k"] ?: ""
            return if (k.isEmpty() || !(u.startsWith("http://") || u.startsWith("https://"))) null else Server(clean(u), k, clean(q["o"] ?: "").takeIf(::good) ?: "")
        }
    }
}

class Prowlarr(private val server: Server) {
    private class Reply(val code: Int, val location: String?, val body: ByteArray)

    private suspend fun call(method: String, url: String, body: String? = null, withKey: Boolean = true): Reply = NetEngine.route(url, false).let { u -> runInterruptible(Dispatchers.IO) {
        val began = System.nanoTime()
        fun ms() = (System.nanoTime() - began) / 1_000_000
        val c = try { Lan.open(u, 10_000) {
            requestMethod = method
            instanceFollowRedirects = false
            readTimeout = 150_000
            if (withKey) setRequestProperty("X-Api-Key", server.key)
            if (body != null) { doOutput = true; setRequestProperty("Content-Type", "application/json") }
        } } catch (e: IOException) { DebugLog.error("prowlarr", "$method $url failed after ${ms()} ms", e); throw e }
        try {
            if (body != null) {
                c.outputStream.use { it.write(body.toByteArray()) }
            }
            val code = c.responseCode
            DebugLog.write("prowlarr", "$method $url -> $code in ${ms()} ms")
            val bytes = (if (code >= 400) c.errorStream else c.inputStream)?.use { s ->
                val out = ByteArrayOutputStream(); val buf = ByteArray(16384)
                while (true) {
                    val n = s.read(buf); if (n < 0) break
                    out.write(buf, 0, n)
                    if (out.size() > 50_000_000) throw ProwlarrException(0)
                }
                out.toByteArray()
            } ?: ByteArray(0)
            Reply(code, c.getHeaderField("Location"), bytes)
        } catch (e: IOException) {
            DebugLog.error("prowlarr", "$method $url broke after ${ms()} ms", e); throw e
        } finally {
            c.disconnect()
        }
    } }

    private suspend fun api(method: String, path: String, body: String? = null): String {
        val r = call(method, Way.base(server) + path, body)
        if (r.code !in 200..299) throw ProwlarrException(r.code, errorText(String(r.body)))
        return String(r.body)
    }

    private fun errorText(s: String): String = try {
        when (val n = JSONTokener(s).nextValue()) {
            is JSONArray -> n.optJSONObject(0)?.optString("errorMessage") ?: ""
            is JSONObject -> n.optString("message")
            else -> ""
        }
    } catch (_: JSONException) { "" }

    suspend fun version(): String = try { JSONObject(api("GET", "/api/v1/system/status")).getString("version") } catch (_: JSONException) { throw ProwlarrException(404) }

    suspend fun count(what: String): Int = JSONArray(api("GET", "/api/v1/$what")).let { a -> (0 until a.length()).count { a.getJSONObject(it).optBoolean("enable", true) } }

    /** What a search has so far: the results in order, the indexers that are still asked, and those that gave only an error. */
    class Part(val list: List<Release>, val waiting: List<String>, val broken: List<String>)

    private suspend fun indexers(): List<Pair<Int, String>> = JSONArray(api("GET", "/api/v1/indexer")).let { a ->
        (0 until a.length()).map { a.getJSONObject(it) }.filter { it.optBoolean("enable", true) }.map { it.optInt("id") to it.optString("name") }
    }

    /**
     * Every indexer is asked by itself, because Prowlarr answers a question to all of them only after the slowest one. Each goes through
     * the queries at its own speed, until one of them all has brought a good result. What has come so far goes to part.
     * An indexer that fails is left out; the search fails only when all of them do.
     */
    suspend fun search(item: MediaItem, preferred: Int, part: ((Part) -> Unit)? = null): List<Release> {
        val all = LinkedHashMap<String, Release>()
        fun sorted() = all.values.sortedByDescending { Matcher.rank(it, preferred) }
        val whom = indexers().ifEmpty { listOf(0 to "") } // 0 = one question to all
        val waiting = whom.toMutableList(); val broken = ArrayList<String>(); var failed: Exception? = null
        fun tell() { part?.invoke(Part(sorted(), waiting.map { it.second }, broken.toList())) }
        val turns = Semaphore(16); val cat = if (item.series) 5000 else 2000
        tell()
        coroutineScope {
            whom.map { w -> async {
                var answered = false
                for ((type, query) in queries(item)) {
                    val path = "/api/v1/search?query=${URLEncoder.encode(query, "UTF-8")}&type=$type&categories=$cat&limit=100&offset=0"
                    var began = 0L
                    val got = try { turns.withPermit { began = System.nanoTime(); parse(api("GET", if (w.first == 0) path else "$path&indexerIds=${w.first}")) } } catch (e: CancellationException) { throw e } catch (e: Exception) {
                        coroutineContext.ensureActive()
                        if (!answered) { broken += w.second; if (failed == null) failed = e }
                        null
                    }
                    DebugLog.write("search", "${w.second}: ${got?.size?.let { "$it results" } ?: "no answer"} after ${(System.nanoTime() - began) / 1_000_000} ms")
                    if (got == null) break
                    answered = true
                    for (r in got) {
                        var m = Matcher.score(item, r.title)
                        if (type != "search" && m == 0) m = 1
                        val k = "${r.indexerId}|${r.guid}"
                        if ((all[k]?.match ?: -1) < m) all[k] = r.copy(match = m)
                    }
                    if (all.values.any { it.match == 2 && (it.seeders > 0 || !it.torrent) }) break
                    if (got.isNotEmpty()) tell()
                }
                waiting.remove(w); tell()
            } }.awaitAll()
        }
        failed?.let { if (broken.size == whom.size) throw it }
        DebugLog.write("search", "${all.size} results, ${all.values.count { it.match > 0 }} of them fit")
        return sorted()
    }

    /** Prowlarr hands the release to its own download client (qBittorrent, Transmission…). */
    suspend fun grab(r: Release) {
        api("POST", "/api/v1/search", JSONObject().put("guid", r.guid).put("indexerId", r.indexerId).toString())
    }

    /** Follows Prowlarr's link by hand, because it often ends in a magnet: address. */
    suspend fun resolve(r: Release): Target {
        var u = Way.link(server, r.magnetUrl.ifEmpty { r.downloadUrl })
        repeat(7) {
            if (u.startsWith("magnet:", true)) return Target(magnet = u)
            if (!u.startsWith("http://", true) && !u.startsWith("https://", true)) throw ProwlarrException(0)
            val a = call("GET", u, withKey = u.startsWith(Way.base(server) + "/", true))
            if (a.code in 300..399 && a.location != null) {
                u = if (a.location.startsWith("magnet:", true)) a.location else URI(u).resolve(a.location).toString()
            } else if (a.code !in 200..299) throw ProwlarrException(a.code)
            else return Target(data = a.body)
        }
        throw ProwlarrException(0)
    }

    companion object {
        /** The queries tried for an item, in order, until one brings a matching result. */
        fun queries(it: MediaItem): List<Pair<String, String>> {
            val q = ArrayList<Pair<String, String>>()
            val names = listOf(it.title, it.altTitle).filter { t -> t.isNotBlank() && t != it.imdb }
            for (t in names) q += "search" to if (it.series) "$t ${it.code}".trim() else if (it.year > 0) "$t ${it.year}" else t
            if (it.imdb.isNotEmpty()) {
                val x = "{ImdbId:${it.imdb}}"
                q += if (it.series) "tvsearch" to x + (if (it.season > 0) "{Season:${it.season}}" else "") + (if (it.episode > 0) "{Episode:${it.episode}}" else "") else "movie" to x
            }
            if (names.isNotEmpty()) {
                if (it.series && it.episode > 0) q += "search" to names[0] + " S%02d".format(Locale.ROOT, it.season)
                if (!it.series && it.year > 0) q += "search" to names[0]
            }
            return q.distinct()
        }

        fun parse(json: String): List<Release> {
            val a = JSONArray(json)
            return (0 until a.length()).map { i ->
                val o = a.getJSONObject(i)
                fun s(k: String) = if (o.isNull(k)) "" else o.optString(k)
                val guid = s("guid")
                Release(
                    guid, o.optInt("indexerId"), s("indexer"), s("title"), o.optLong("size"), o.optInt("seeders"), o.optInt("age"),
                    s("protocol") != "usenet", s("downloadUrl"), s("magnetUrl").ifEmpty { if (guid.startsWith("magnet:", true)) guid else "" }, s("infoUrl"),
                )
            }
        }
    }
}
