package com.polemarxos.cinescout

import android.content.Context
import android.content.Intent
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

data class Update(val version: String, val notes: String, val apk: String, val sums: String)

/** New versions from the GitHub releases of the project. Android itself checks that the signature is the same. */
object Updater {
    private const val REPO = "polemarxos/CineScout"
    private const val ASSET = "CineScout.apk"
    private const val HOME = "https://github.com/$REPO/releases/download/"

    private suspend fun open(url: String): HttpURLConnection {
        val u = NetEngine.route(url)
        return withContext(Dispatchers.IO) {
            (URL(u).openConnection() as HttpURLConnection).apply { connectTimeout = 15_000; readTimeout = 60_000; setRequestProperty("User-Agent", "CineScout") }
        }
    }

    private fun parts(v: String) = v.trim().removePrefix("v").split('.').map { it.toIntOrNull() ?: 0 }
    fun newer(a: String, b: String): Boolean {
        val x = parts(a); val y = parts(b)
        for (i in 0..2) { val d = x.getOrElse(i) { 0 } - y.getOrElse(i) { 0 }; if (d != 0) return d > 0 }
        return false
    }

    /** null when this is the newest version or there is no release yet. */
    suspend fun check(current: String): Update? {
        val c = open("https://api.github.com/repos/$REPO/releases/latest")
        return withContext(Dispatchers.IO) {
            try {
                if (c.responseCode == 404) return@withContext null
                if (c.responseCode != 200) throw IOException("HTTP ${c.responseCode}")
                parse(c.inputStream.use { String(it.readBytes()) }, current)
            } finally { c.disconnect() }
        }
    }

    fun parse(json: String, current: String): Update? {
        val o = JSONObject(json)
        val v = o.optString("tag_name").removePrefix("v")
        if (!newer(v, current)) return null
        val a = o.optJSONArray("assets") ?: return null
        fun url(name: String) = (0 until a.length()).map { a.getJSONObject(it) }.firstOrNull { it.optString("name") == name }?.optString("browser_download_url") ?: ""
        val u = Update(v, o.optString("body"), url(ASSET), url("SHA256SUMS.txt"))
        return u.takeIf { it.apk.startsWith(HOME) && it.sums.startsWith(HOME) }
    }

    fun sumOf(sums: String, name: String): String =
        sums.lines().map { it.trim().split(Regex("[ *]+")) }.firstOrNull { it.size == 2 && it[1] == name && it[0].length == 64 }?.get(0) ?: ""

    suspend fun download(c: Context, u: Update, progress: (Float) -> Unit): Intent =
        Intent(Intent.ACTION_VIEW).setDataAndType(FileProvider.getUriForFile(c, c.packageName + ".files", fetch(c, u, progress)), "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)

    /** Downloads the APK and compares it with the published SHA-256. */
    suspend fun fetch(c: Context, u: Update, progress: (Float) -> Unit): File {
        val s = open(u.sums)
        val want = withContext(Dispatchers.IO) { try { sumOf(s.inputStream.use { String(it.readBytes()) }, ASSET) } finally { s.disconnect() } }
        if (want.isEmpty()) throw IOException("SHA256SUMS.txt")
        val d = open(u.apk)
        return withContext(Dispatchers.IO) {
            val f = File(File(c.cacheDir, "downloads").apply { mkdirs() }, "CineScout-update.apk")
            val md = MessageDigest.getInstance("SHA-256")
            try {
                if (d.responseCode != 200) throw IOException("HTTP ${d.responseCode}")
                val total = d.contentLengthLong; var done = 0L; val b = ByteArray(65536)
                d.inputStream.use { i -> f.outputStream().use { o ->
                    while (true) { ensureActive(); val n = i.read(b); if (n < 0) break; o.write(b, 0, n); md.update(b, 0, n); done += n; if (total > 0) progress(done / total.toFloat()) }
                } }
            } finally { d.disconnect() }
            if (!md.digest().joinToString("") { "%02x".format(it) }.equals(want, true)) { f.delete(); throw IOException("SHA-256") }
            f
        }
    }
}
