package com.polemarxos.cinescout

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.os.Build
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

data class Update(val version: String, val notes: String, val apk: String, val sums: String)

/** New versions from the GitHub releases of the project. Android itself checks that the signature is the same. */
object Updater {
    private const val REPO = "polemarxos/CineScout"
    private const val ASSET = "CineScout.apk"
    /** Half the size, for devices that only have a 32 bit Android, as most TVs do. */
    private const val SMALL = "CineScout-armeabi-v7a.apk"
    private val small get() = Build.SUPPORTED_ABIS?.let { "armeabi-v7a" in it && "arm64-v8a" !in it } ?: false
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

    fun parse(json: String, current: String, small: Boolean = this.small): Update? {
        val o = JSONObject(json)
        val v = o.optString("tag_name").removePrefix("v")
        if (!newer(v, current)) return null
        val a = o.optJSONArray("assets") ?: return null
        fun url(name: String) = (0 until a.length()).map { a.getJSONObject(it) }.firstOrNull { it.optString("name") == name }?.optString("browser_download_url") ?: ""
        val u = Update(v, o.optString("body"), url(SMALL).takeIf { small && it.isNotEmpty() } ?: url(ASSET), url("SHA256SUMS.txt"))
        return u.takeIf { it.apk.startsWith(HOME) && it.sums.startsWith(HOME) }
    }

    fun sumOf(sums: String, name: String): String =
        sums.lines().map { it.trim().split(Regex("[ *]+")) }.firstOrNull { it.size == 2 && it[1] == name && it[0].length == 64 }?.get(0) ?: ""

    /** The usual way, with a file for Android's own installer. Some makers (Xiaomi) block the other one, so it stays wherever there is room. */
    suspend fun download(c: Context, u: Update, progress: (Float) -> Unit): Intent =
        Intent(Intent.ACTION_VIEW).setDataAndType(FileProvider.getUriForFile(c, c.packageName + ".files", fetch(c, u, progress)), "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)

    /** Downloads the APK and compares it with the published SHA-256. */
    suspend fun fetch(c: Context, u: Update, progress: (Float) -> Unit): File {
        val s = open(u.sums)
        val want = withContext(Dispatchers.IO) { try { sumOf(s.inputStream.use { String(it.readBytes()) }, u.apk.substringAfterLast('/')) } finally { s.disconnect() } }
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

    /** The usual way needs the new version three times, and its parts. */
    fun narrow(c: Context) = c.cacheDir.usableSpace < 900_000_000

    /**
     * Gives the new version straight to Android's installer and compares it with the published SHA-256 before it asks to install it.
     * It is never kept as a file of ours: a TV has no room for the same 60 MB two or three times.
     */
    suspend fun install(c: Context, u: Update, asked: Boolean, progress: (Float) -> Unit, ready: () -> Boolean = { true }): Boolean {
        val s = open(u.sums)
        val want = withContext(Dispatchers.IO) { try { sumOf(s.inputStream.use { String(it.readBytes()) }, u.apk.substringAfterLast('/')) } finally { s.disconnect() } }
        if (want.isEmpty()) throw IOException("SHA256SUMS.txt")
        val d = open(u.apk)
        return withContext(Dispatchers.IO) {
            try {
                if (d.responseCode != 200) throw IOException("HTTP ${d.responseCode}")
                val job = coroutineContext
                give(c, d.inputStream, d.contentLengthLong, want, u.version, asked, { job.ensureActive(); progress(it) }, ready)
            } finally { d.disconnect() }
        }
    }

    /** What is left of earlier tries takes room too. */
    fun tidy(c: Context) {
        File(c.cacheDir, "downloads/CineScout-update.apk").delete()
        val pi = c.packageManager.packageInstaller
        for (x in pi.mySessions) try { pi.abandonSession(x.sessionId) } catch (_: SecurityException) { }
    }

    /** False when it was not the right moment any more. Android checks the signature itself, and ends the app while it replaces it. */
    fun give(c: Context, from: InputStream, size: Long, sum: String, version: String, asked: Boolean, progress: (Float) -> Unit, ready: () -> Boolean = { true }): Boolean {
        tidy(c)
        DebugLog.write("update", "$version: ${size shr 20} MB, ${c.cacheDir.usableSpace shr 20} MB free")
        val pi = c.packageManager.packageInstaller
        val id = pi.createSession(PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(c.packageName); if (size > 0) setSize(size)
            if (Build.VERSION.SDK_INT >= 31 && !asked) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        })
        var given = false
        try {
            pi.openSession(id).use { s ->
                val md = MessageDigest.getInstance("SHA-256")
                s.openWrite("CineScout.apk", 0, size).use { o ->
                    val b = ByteArray(65536); var done = 0L
                    from.use { while (true) { val n = it.read(b); if (n < 0) break; o.write(b, 0, n); md.update(b, 0, n); done += n; if (size > 0) progress(done / size.toFloat()) } }
                    s.fsync(o)
                }
                if (!md.digest().joinToString("") { "%02x".format(it) }.equals(sum, true)) throw IOException("SHA-256")
                if (!ready()) return false
                val i = Intent(c, UpdateReceiver::class.java).putExtra("version", version).putExtra("asked", asked)
                s.commit(PendingIntent.getBroadcast(c, id, i, PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0).intentSender)
                given = true
            }
        } finally { if (!given) try { pi.abandonSession(id) } catch (_: SecurityException) { } }
        return true
    }
}
