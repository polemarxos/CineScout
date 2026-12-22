package com.polemarxos.cinescout

import android.Manifest
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import androidx.core.app.NotificationCompat
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.NetworkType
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runInterruptible
import org.json.JSONArray
import org.json.JSONException
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLDecoder
import java.security.GeneralSecurityException
import java.time.Instant
import java.util.concurrent.TimeUnit

/** The computer to sync with. It comes from the same QR code as the server. */
data class Peer(val address: String, val key: String) {
    companion object {
        fun fromCode(code: String): Peer? {
            if (!code.trim().startsWith("cinescout://pair?")) return null
            val q = code.trim().substringAfter('?').split('&').associate { it.substringBefore('=') to runCatching { URLDecoder.decode(it.substringAfter('=', ""), "UTF-8") }.getOrDefault("") }
            val a = q["s"] ?: ""; val k = q["sk"] ?: ""
            // only an address inside the home
            return if (!Regex("[0-9.]+:\\d{2,5}").matches(a) || !NetEngine.isHome(a.substringBefore(':')) || !Regex("[0-9a-f]{64}").matches(k)) null else Peer(a, k)
        }
    }
}

class SyncRefused : IOException()

object Sync {
    private var file: File? = null
    private lateinit var table: SyncTable

    fun setUp(c: Context) {
        val f = File(c.filesDir, "sync.json")
        if (file == f) return
        file = f
        table = try { file!!.takeIf { it.exists() }?.let { SyncTable.fromJson(it.readText()) } } catch (_: IOException) { null } catch (_: JSONException) { null } ?: SyncTable()
    }

    private fun save() = try { val t = File(file!!.path + ".tmp"); t.writeText(table.toJson()); t.renameTo(file!!); Unit } catch (_: IOException) { }

    /** Notes the changes of this phone with their time, also when the computer is off. Main thread. */
    fun track(items: List<MediaItem>) { if (file != null && table.track(Library.snapshot(items), System.currentTimeMillis())) save() }

    /** Trades the tables. True when something changed here. Main thread, except the network. */
    suspend fun trade(p: Peer, items: MutableList<MediaItem>): Boolean {
        track(items)
        val mine = table.toJson()
        val theirs = runInterruptible(Dispatchers.IO) {
            val c = URL("http://${p.address}/sync").openConnection() as HttpURLConnection
            try {
                val b = SyncCrypt.seal(p.key, mine, SyncCrypt.ASK)
                c.requestMethod = "POST"; c.connectTimeout = 4000; c.readTimeout = 20_000; c.doOutput = true; c.setFixedLengthStreamingMode(b.size)
                c.outputStream.use { it.write(b) }
                if (c.responseCode == 403) throw SyncRefused()
                if (c.responseCode != 200) throw IOException("${c.responseCode}")
                try { SyncTable.fromJson(SyncCrypt.open(p.key, c.inputStream.use { it.readBytes() }, SyncCrypt.ANSWER)) } catch (_: GeneralSecurityException) { throw SyncRefused() } catch (e: JSONException) { throw IOException(e) }
            } finally { c.disconnect() }
        }
        track(items) // something may have changed meanwhile
        if (!table.merge(theirs, System.currentTimeMillis())) return false
        Library.apply(table, items)
        save()
        return true
    }
}

/** Twice a day: are there new episodes? Runs also when the app is closed. */
class EpisodeWorker(c: Context, p: WorkerParameters) : CoroutineWorker(c, p) {
    override suspend fun doWork(): Result = try { check(applicationContext); Result.success() } catch (_: IOException) { Result.retry() }

    companion object {
        fun plan(c: Context, on: Boolean) {
            if (!WorkManager.isInitialized()) return // only in tests on a computer
            val w = WorkManager.getInstance(c)
            if (!on) { w.cancelUniqueWork("episodes"); return }
            w.enqueueUniquePeriodicWork("episodes", ExistingPeriodicWorkPolicy.KEEP, PeriodicWorkRequestBuilder<EpisodeWorker>(12, TimeUnit.HOURS)
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()).setInitialDelay(1, TimeUnit.MINUTES).build())
        }

        /** The series of the list and of "Continue watching". Returns what is new. */
        suspend fun check(c: Context): List<Pair<MediaItem, Episode>> {
            if (!Choices(c).alerts) return emptyList()
            NetEngine.setUp(c); Library.setUp(c)
            val list = try { AppModel.parseList(File(c.filesDir, "list.json").takeIf { it.exists() }?.readText() ?: "[]") } catch (_: JSONException) { emptyList() }
            val told = c.getSharedPreferences("told", 0)
            val found = ArrayList<Pair<MediaItem, Episode>>()
            for (it in (list + Library.entries.map { e -> e.item }).filter { x -> x.series }.distinctBy(Library::seriesKey)) {
                val k = Library.seriesKey(it)
                val e = try { EpisodeAlerts.newest(Catalog.episodes(it), Instant.now()) } catch (_: JSONException) { null } ?: continue
                if (EpisodeAlerts.isNews(e, told.getString(k, "") ?: "")) found += it.copy(season = e.season, episode = e.number, status = Status.WAITING) to e
                told.edit().putString(k, EpisodeAlerts.code(e)).apply()
            }
            found.forEach { (it, e) -> tell(c, it, e) }
            return found
        }

        private fun tell(c: Context, it: MediaItem, e: Episode) {
            if (android.os.Build.VERSION.SDK_INT >= 33 && c.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) return
            val m = c.getSystemService(NotificationManager::class.java)
            m.createNotificationChannel(NotificationChannel("episodes", c.getString(R.string.al_channel), NotificationManager.IMPORTANCE_DEFAULT))
            val id = Library.seriesKey(it).hashCode()
            val open = PendingIntent.getActivity(c, id, Intent(c, MainActivity::class.java).putExtra("title", Library.pack(it)).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
            m.notify("episode", id, NotificationCompat.Builder(c, "episodes").setSmallIcon(android.R.drawable.ic_media_play).setAutoCancel(true).setContentIntent(open)
                .setContentTitle(c.getString(R.string.al_new, it.title)).setContentText(it.code + if (e.title.isEmpty()) "" else " · " + e.title).build())
        }
    }
}
