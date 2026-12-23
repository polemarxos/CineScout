package com.polemarxos.cinescout

import android.content.Context
import android.content.SharedPreferences
import androidx.compose.runtime.mutableStateListOf
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.security.GeneralSecurityException
import java.security.MessageDigest
import java.security.SecureRandom
import java.time.Instant
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/** A title that was started and not finished, or the next episode of a series. Times in seconds. */
data class ContinueEntry(val item: MediaItem, val at: Int = 0, val length: Int = 0, val time: Long = 0, val release: String = "", val magnet: String = "", val torrent: String = "") {
    val hasTarget: Boolean get() = magnet.isNotEmpty() || torrent.isNotEmpty()
}

/** What was watched and where it stopped. Same rules as in the Windows app. */
object Library {
    private const val MOST = 80
    private const val SEP = '\u001F'
    val entries = mutableStateListOf<ContinueEntry>()
    /** Called when something here changed, so that it is shown and goes to the computer. */
    var changed: () -> Unit = {}
    private var dir: File? = null
    private lateinit var prefs: SharedPreferences

    fun setUp(c: Context) {
        if (dir == c.filesDir) return
        dir = c.filesDir; entries.clear()
        prefs = c.getSharedPreferences("positions", 0)
        try { File(dir, "continue.json").takeIf { it.exists() }?.let { entries += parse(it.readText()) } } catch (_: IOException) { } catch (_: JSONException) { }
    }

    fun watched(key: String) = prefs.getBoolean("w:$key", false)
    fun position(key: String) = prefs.getInt(key, 0)

    fun parse(json: String): List<ContinueEntry> {
        val a = JSONArray(json)
        return (0 until a.length()).map { a.getJSONObject(it) }.mapNotNull { o -> unpack(o.getString("i"))?.let { ContinueEntry(it, o.optInt("a"), o.optInt("l"), o.optLong("t"), o.optString("r"), o.optString("m"), o.optString("f")) } }
    }

    private fun save() {
        val a = JSONArray()
        entries.forEach { a.put(JSONObject().put("i", pack(it.item)).put("a", it.at).put("l", it.length).put("t", it.time).put("r", it.release).put("m", it.magnet).put("f", it.torrent)) }
        try { val t = File(dir, "continue.json.tmp"); t.writeText(a.toString()); t.renameTo(File(dir, "continue.json")) } catch (_: IOException) { }
    }

    fun seriesKey(it: MediaItem) = it.imdb.ifEmpty { normalize(it.title) + "|" + it.year } + "|" + it.series

    /** Called when the player closes. following is the next episode, if there is one. */
    fun played(it: MediaItem, at: Int, length: Int, release: String, target: Target?, following: MediaItem?, now: Long = System.currentTimeMillis()) {
        if (length <= 0 || at <= 0) return
        val old = entries.firstOrNull { e -> e.item.key == it.key }
        val p = prefs.edit()
        if (at > length * 0.94) {
            p.putBoolean("w:" + it.key, true).remove(it.key); drop(old)
            if (following != null && !watched(following.key)) {
                drop(entries.firstOrNull { e -> e.item.key == following.key })
                entries.add(0, ContinueEntry(following.copy(status = Status.WAITING), position(following.key), 0, now))
            }
        } else if (at < 60) {
            p.remove(it.key)
            if (old != null) entries[entries.indexOf(old)] = old.copy(at = 0)
        } else {
            p.putInt(it.key, at); drop(old)
            var file = ""
            if (target?.data != null) try {
                file = "c-" + MessageDigest.getInstance("SHA-256").digest(target.data).take(8).joinToString("") { b -> "%02x".format(b) } + "-${it.season}-${it.episode}.torrent"
                File(dir, "torrents/$file").apply { parentFile?.mkdirs(); writeBytes(target.data) }
            } catch (_: IOException) { file = "" }
            entries.add(0, ContinueEntry(it.copy(status = Status.WAITING), at, length, now, release, target?.magnet ?: "", file))
        }
        p.commit()
        entries.sortedByDescending { e -> e.time }.drop(MOST).forEach(::drop)
        save(); changed()
    }

    private fun drop(e: ContinueEntry?) {
        if (e == null) return
        entries.remove(e)
        if (e.torrent.isNotEmpty()) File(dir, "torrents/${e.torrent}").delete()
    }

    fun target(e: ContinueEntry): Target? = if (e.magnet.isNotEmpty()) Target(magnet = e.magnet) else if (e.torrent.isEmpty()) null else try { Target(data = File(dir, "torrents/${e.torrent}").readBytes()) } catch (_: IOException) { null }

    /** One card per film or series, the newest first. */
    fun latest(): List<ContinueEntry> = entries.sortedByDescending { it.time }.distinctBy { seriesKey(it.item) }

    fun forget(it: MediaItem) {
        val p = prefs.edit()
        entries.filter { e -> seriesKey(e.item) == seriesKey(it) }.forEach { e -> p.remove(e.item.key); drop(e) }
        p.commit(); save(); changed()
    }

    // ---- for the sync with the computer, which writes exactly the same texts

    fun syncKey(it: MediaItem) = pcKey(it.key)
    private fun pcKey(k: String) = k.replace("|true|", "|1|").replace("|false|", "|0|")
    private val tail = Regex("\\|([01])\\|(\\d+)\\|(\\d+)$")
    private fun phoneKey(k: String) = tail.replace(k) { m -> "|${m.groupValues[1] == "1"}|${m.groupValues[2]}|${m.groupValues[3]}" }

    fun pack(it: MediaItem): String {
        fun c(s: String) = s.filterNot(Char::isISOControl)
        return listOf(c(it.title), c(it.altTitle), "${it.year}", if (it.series) "1" else "0", c(it.imdb), "${it.season}", "${it.episode}").joinToString("$SEP")
    }

    fun unpack(s: String): MediaItem? {
        val f = s.split(SEP)
        if (f.size < 7 || f[0].isEmpty()) return null
        return MediaItem(f[0], f[1], f[2].toIntOrNull() ?: return null, f[3] == "1", f[4], f[5].toIntOrNull() ?: return null, f[6].toIntOrNull() ?: return null)
    }

    fun snapshot(items: List<MediaItem>): Map<String, String> = buildMap {
        items.forEach { put("L:" + syncKey(it), pack(it)) }
        prefs.all.forEach { (k, v) -> if (k.startsWith("w:") && v == true) put("W:" + pcKey(k.substring(2)), "1") }
        this@Library.entries.forEach { put("C:" + syncKey(it.item), pack(it.item) + SEP + it.at + SEP + it.length) }
    }

    /** Makes this phone look like the table. items is changed in place. */
    fun apply(t: SyncTable, items: MutableList<MediaItem>) {
        items.removeAll { t.isGone("L:" + syncKey(it)) }
        val have = items.map { syncKey(it) }.toHashSet()
        val p = prefs.edit()
        for ((k, m) in t.entries.entries.sortedBy { it.value.time }) {
            val key = k.substring(2)
            when (k[0]) {
                'L' -> if (m.text.isNotEmpty()) unpack(m.text)?.let { if (have.add(key)) items.add(it) }
                'W' -> if (m.text.isEmpty()) p.remove("w:" + phoneKey(key)) else p.putBoolean("w:" + phoneKey(key), true)
                'C' -> {
                    val i = entries.indexOfFirst { syncKey(it.item) == key }
                    if (m.text.isEmpty()) { if (i >= 0) { p.remove(entries[i].item.key); drop(entries[i]) }; continue }
                    val it = unpack(m.text) ?: continue
                    val f = m.text.split(SEP)
                    val at = f.getOrNull(7)?.toIntOrNull() ?: continue
                    val length = f.getOrNull(8)?.toIntOrNull() ?: continue
                    if (i >= 0) entries[i] = entries[i].copy(at = at, length = length, time = m.time) else entries.add(ContinueEntry(it, at, length, m.time))
                    if (at >= 60) p.putInt(it.key, at) else p.remove(it.key)
                }
            }
        }
        p.commit(); save()
    }
}

/** When each shared thing last changed. The later change wins; "" = removed, and stays noted for half a year. */
class SyncTable {
    data class Mark(val time: Long, val text: String)
    val entries = HashMap<String, Mark>()

    fun isGone(k: String) = entries[k]?.text == ""

    fun track(state: Map<String, String>, now: Long): Boolean {
        var changed = false
        for ((k, v) in state) if (entries[k]?.text != v) { entries[k] = Mark(now, v); changed = true }
        for (k in entries.filter { it.value.text.isNotEmpty() && it.key !in state }.keys) { entries[k] = Mark(now, ""); changed = true }
        entries.filter { it.value.text.isEmpty() && it.value.time < now - 180L * 86_400_000 }.keys.forEach(entries::remove)
        return changed
    }

    fun merge(other: SyncTable, now: Long): Boolean {
        var changed = false
        for ((k, m) in other.entries) {
            if (k.length < 3 || k[1] != ':') continue
            val t = minOf(m.time, now + 60_000) // a wrong clock must not win for ever
            val mine = entries[k]
            if (mine != null && (mine.time > t || (mine.time == t && mine.text >= m.text))) continue
            entries[k] = Mark(t, m.text)
            if ((mine?.text ?: "") != m.text) changed = true
        }
        return changed
    }

    fun toJson(): String = JSONObject().put("v", 1).put("e", JSONObject().also { o -> entries.forEach { (k, m) -> o.put(k, JSONArray().put(m.time).put(m.text)) } }).toString()

    companion object {
        fun fromJson(s: String) = SyncTable().apply { JSONObject(s).getJSONObject("e").let { o -> o.keys().forEach { k -> o.optJSONArray(k)?.let { a -> entries[k] = Mark(a.getLong(0), a.getString(1)) } } } }
    }
}

/** AES-256-GCM: 12 random bytes, the text, 16 bytes of proof. The key came with the QR code. */
object SyncCrypt {
    const val ASK = "cinescout-sync-ask"
    const val ANSWER = "cinescout-sync-answer"

    private fun cipher(mode: Int, key: String, iv: ByteArray, purpose: String) = Cipher.getInstance("AES/GCM/NoPadding").apply {
        init(mode, SecretKeySpec(ByteArray(32) { key.substring(it * 2, it * 2 + 2).toInt(16).toByte() }, "AES"), GCMParameterSpec(128, iv)); updateAAD(purpose.toByteArray())
    }

    fun seal(key: String, text: String, purpose: String): ByteArray {
        val iv = ByteArray(12).also { SecureRandom().nextBytes(it) }
        return iv + cipher(Cipher.ENCRYPT_MODE, key, iv, purpose).doFinal(text.toByteArray())
    }

    @Throws(GeneralSecurityException::class)
    fun open(key: String, data: ByteArray, purpose: String): String {
        if (data.size < 28) throw GeneralSecurityException()
        return String(cipher(Cipher.DECRYPT_MODE, key, data.copyOf(12), purpose).doFinal(data, 12, data.size - 12))
    }
}

/** Which release to take when the app chooses by itself. */
object Chooser {
    private val one = Regex("\\bs\\d{1,2}\\s?e\\d{1,3}\\b|\\b\\d{1,2}x\\d{2,3}\\b")
    fun isPack(title: String) = !one.containsMatchIn(normalize(title))
    /** Only when the name says so: a single episode with an odd name would play again. */
    fun wholeSeason(title: String, season: Int) = isPack(title) && Regex("\\bs0*$season\\b|\\bseasons?\\b|\\bcomplete\\b|\\bs\\d{1,2}\\s?s?\\d{1,2}\\b").containsMatchIn(normalize(title))
    fun best(l: List<Release>, pack: Boolean) = l.firstOrNull { it.match == 2 && it.torrent && it.seeders > 0 && !it.cam && isPack(it.title) == pack }
}

/** Subtitle languages: the code of OpenSubtitles, the ending of the file name, the name. */
object Languages {
    class Lang(val code: String, val ext: String, val name: String)
    val all = listOf("ell el Ελληνικά", "eng en English", "sqi sq Shqip", "ara ar العربية", "bul bg Български", "hrv hr Hrvatski", "ces cs Čeština", "dan da Dansk", "nld nl Nederlands", "fin fi Suomi", "fra fr Français", "deu de Deutsch", "heb he עברית",
        "hun hu Magyar", "ita it Italiano", "jpn ja 日本語", "kor ko 한국어", "mkd mk Македонски", "nor no Norsk", "pol pl Polski", "por pt Português", "pob pt-BR Português (Brasil)", "ron ro Română", "rus ru Русский", "srp sr Srpski", "slk sk Slovenčina",
        "slv sl Slovenščina", "spa es Español", "swe sv Svenska", "tur tr Türkçe", "ukr uk Українська", "zho zh 中文").map { it.split(' ', limit = 3).let { (a, b, c) -> Lang(a, b, c) } }
    private val other = mapOf("gre" to "ell", "alb" to "sqi", "cze" to "ces", "dut" to "nld", "fre" to "fra", "ger" to "deu", "mac" to "mkd", "nob" to "nor", "rum" to "ron", "scc" to "srp", "scr" to "hrv", "slo" to "slk", "chi" to "zho", "zht" to "zho", "ptb" to "pob")
    fun same(c: String) = c.lowercase().let { other[it] ?: it }
    fun ext(c: String) = all.firstOrNull { it.code == c }?.ext ?: c
    fun name(c: String) = all.firstOrNull { it.code == c }?.name ?: c
    fun ofFile(path: String): String = path.substringBeforeLast('.').substringAfterLast('.').let { e -> all.firstOrNull { it.ext == e }?.name ?: "?" }
}

/** New episodes of the series that the user follows. */
object EpisodeAlerts {
    fun code(e: Episode) = "${e.season}|${e.number}"
    fun newest(all: List<Episode>, now: Instant) = all.filter { it.season > 0 && it.aired != null && it.aired <= now }.maxWithOrNull(compareBy({ it.season }, { it.number }))

    /** True when it is later than the last one told. The first time nothing is told. */
    fun isNews(e: Episode?, told: String): Boolean {
        val p = told.split('|').mapNotNull { it.toIntOrNull() }
        return e != null && p.size == 2 && (e.season > p[0] || (e.season == p[0] && e.number > p[1]))
    }
}

/** What is chosen once. */
class Choices(c: Context) {
    private val p = c.getSharedPreferences("cinescout", 0)
    var first: String get() = p.getString("sub1", "ell")!!; set(v) = p.edit().putString("sub1", v).apply()
    var second: String get() = p.getString("sub2", "eng")!!; set(v) = p.edit().putString("sub2", v).apply()
    var size: Int get() = p.getInt("subSize", 1).coerceIn(0, 3); set(v) = p.edit().putInt("subSize", v).apply()
    var color: Int get() = p.getInt("subColor", 0).coerceIn(0, 3); set(v) = p.edit().putInt("subColor", v).apply()
    var box: Boolean get() = p.getBoolean("subBox", false); set(v) = p.edit().putBoolean("subBox", v).apply()
    var alerts: Boolean get() = p.getBoolean("alerts", true); set(v) = p.edit().putBoolean("alerts", v).apply()
    var hideBlank: Boolean get() = p.getBoolean("hideBlank", true); set(v) = p.edit().putBoolean("hideBlank", v).apply()
    var autoUpdate: Boolean get() = p.getBoolean("autoUpdate", true); set(v) = p.edit().putBoolean("autoUpdate", v).apply()
    /** The person's own free key of themoviedb.org. */
    var tmdb: String get() = p.getString("tmdb", "")!!; set(v) { p.edit().putString("tmdb", v.trim()).apply(); DebugLog.hide(v.trim()) }
    /** The person's own free key of subdl.com. */
    var subdl: String get() = p.getString("subdl", "")!!; set(v) { p.edit().putString("subdl", v.trim()).apply(); DebugLog.hide(v.trim()); Catalog.subdl = v.trim(); Catalog.subdlRefused = false }
    var debug: Boolean get() = p.getBoolean("debug", true); set(v) = p.edit().putBoolean("debug", v).apply()
    val languages: List<String> get() = listOf(first, second).filter { it.isNotEmpty() }.distinct()

    companion object {
        val colors = listOf(0xFFFFFF, 0xFFE13C, 0xAAF0AA, 0xA0D7FF)
        val sizes = listOf(20, 16, 13, 10)
    }
}
