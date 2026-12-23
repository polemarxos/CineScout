package com.polemarxos.cinescout

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.util.zip.ZipException
import java.util.zip.ZipInputStream

/** The second site for subtitles, SubDL, and the zip files that such sites give. The same rules as in SubSources.vb. */
object SubSources {
    private val texts = setOf(".srt", ".ass", ".ssa", ".vtt")
    private const val MAX = 4 shl 20

    fun ext(name: String) = name.substringAfterLast('/').let { if ('.' in it) "." + it.substringAfterLast('.').lowercase() else "" }

    /** The language codes of SubDL. */
    fun code(lang: String) = if (lang == "pob") "BR_PT" else Languages.ext(lang).uppercase()

    fun words(s: String) = normalize(s).split(' ').filter { it.isNotEmpty() }.toSet()
    fun score(name: String, release: Set<String>) = words(name).count { it in release }

    /** SubDL says in words that it does not take the key. */
    fun refused(json: String): Boolean = try {
        val o = JSONObject(json)
        o.optString("status") == "false" && Regex("api.?key|unauthori[sz]ed|forbidden", RegexOption.IGNORE_CASE).containsMatchIn(o.optString("error") + " " + o.optString("message"))
    } catch (_: JSONException) { false }

    private fun JSONObject.text(k: String) = if (isNull(k)) "" else optString(k)
    private fun JSONObject.num(k: String) = text(k).toIntOrNull() ?: 0
    private fun JSONArray?.objects() = if (this == null) emptyList() else (0 until length()).mapNotNull { optJSONObject(it) }

    /** The answer for one language. From a whole season only the file of the wanted episode is taken. */
    fun parse(json: String, lang: String, season: Int, episode: Int, release: String): List<Subtitle> {
        val want = words(release); val res = mutableListOf<Subtitle>(); val code = code(lang)
        fun add(names: List<String>, url: String, ext: String) {
            if (!url.startsWith("/") || url.startsWith("//")) return
            val best = names.filter { it.isNotEmpty() }.ifEmpty { listOf("SubDL") }.maxBy { score(it, want) }
            res += Subtitle(lang, best, "https://dl.subdl.com$url", "SubDL", score(best, want), null, ext, season, episode)
        }
        for (s in JSONObject(json).optJSONArray("subtitles").objects()) {
            val more = s.optJSONArray("releases")
            val names = listOf(s.text("release_name"), s.text("name")) + if (more == null) emptyList() else (0 until more.length()).map { if (more.isNull(it)) "" else more.optString(it) }
            val files = s.optJSONArray("unpack_files").objects().filter { "." + it.text("format").lowercase() in texts }
            val from = s.num("episode_from"); val end = s.num("episode_end")
            if (episode > 0 && (s.text("full_season") == "true" || end > from || files.size > 1)) {
                files.filter { it.num("episode") == episode && (it.num("season") == season || it.num("season") == 0) && (it.text("language").isEmpty() || it.text("language").equals(code, true)) }
                    .forEach { add(listOf(it.text("release_name"), it.text("name")), it.text("url"), "." + it.text("format").lowercase()) }
                if (files.isNotEmpty() || (end > 0 && episode !in from..end)) continue
            }
            add(names, s.text("url"), "")
        }
        return res.distinctBy { it.url }
    }

    /** The file to take out of a zip: the wanted episode, otherwise the first one. Null when it surely holds other episodes. */
    fun pick(names: List<String>, season: Int, episode: Int): String? {
        val good = names.filter { ext(it) in texts && !it.startsWith("__MACOSX") }
        if (episode > 0 && good.isNotEmpty()) {
            val mine = Regex("(?:^|[^a-z0-9])(?:s0*$season\\W?e0*$episode|0*${season}x0*$episode)(?:\\D|$)", RegexOption.IGNORE_CASE)
            good.firstOrNull { mine.containsMatchIn(it.substringAfterLast('/')) }?.let { return it }
            if (good.size > 1) return null
        }
        return good.firstOrNull()
    }

    fun isZip(b: ByteArray) = b.size > 4 && b[0] == 'P'.code.toByte() && b[1] == 'K'.code.toByte() && b[2] == 3.toByte() && b[3] == 4.toByte()

    /** The subtitle itself, also when it comes in a zip: its text and its ending. */
    fun open(b: ByteArray, ext: String, season: Int, episode: Int): Pair<String, String> {
        var data = b; var end = ext
        if (isZip(b)) try {
            val names = mutableListOf<String>()
            ZipInputStream(b.inputStream()).use { z -> while (true) names += (z.nextEntry ?: break).name }
            val name = pick(names, season, episode) ?: throw IOException("no subtitles in the zip")
            ZipInputStream(b.inputStream()).use { z ->
                while (z.nextEntry?.name != name) { /* the next one */ }
                val out = ByteArrayOutputStream(); val part = ByteArray(65536)
                while (true) { val n = z.read(part); if (n < 0) break; out.write(part, 0, n); if (out.size() > MAX) throw IOException("too big") }
                data = out.toByteArray(); end = ext(name)
            }
        } catch (e: ZipException) { throw IOException("bad zip", e) } catch (e: IllegalArgumentException) { throw IOException("bad zip", e) }
        val text = ListParser.decode(data)
        if (text.isBlank()) throw IOException("empty")
        return text to (if (end in texts) end else ".srt")
    }
}
