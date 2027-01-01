package com.polemarxos.cinescout

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.MediaScannerConnection
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Environment
import android.os.IBinder
import android.os.PowerManager
import androidx.compose.runtime.mutableStateListOf
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.util.UUID

enum class Load { WAITING, FINDING, LOADING, PAUSED, DONE, FAILED }

data class Download(
    val id: String, val item: MediaItem, val release: String, val magnet: String, val folder: String, val name: String,
    val state: Load = Load.WAITING, val code: String = "", val detail: String = "", val file: String = "",
    val size: Long = 0, val have: Long = 0, val speed: Long = 0, val subs: List<String> = emptyList(), val tries: Int = 0, val nextTry: Long = 0,
    /** The address under which the others of this torrent see the phone, how many of them said so, and any other address that several said. */
    val seen: String = "", val seenBy: Int = 0, val seenElse: String = "",
    /** Why the video may not be the movie: name, program or empty. */
    val odd: String = "",
) {
    val active: Boolean get() = state <= Load.LOADING
    val percent: Int get() = if (state == Load.DONE) 100 else if (size > 0) (have * 100 / size).toInt().coerceAtMost(99) else 0
}

/**
 * Videos that are kept, in Download/CineScout. The engine may end or change network at any time;
 * whatever is not finished is given to it again and goes on from the parts that are on the phone.
 */
object Downloads {
    private const val AT_ONCE = 2
    val items = mutableStateListOf<Download>()
    var finished: (Download) -> Unit = {}
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var loop: Job? = null
    private var store: File? = null
    private lateinit var app: Context
    var root = File(""); private set
    val own = android.os.Build.VERSION.SDK_INT < 29
    /** Off in pictures and tests that have no Android service. */
    var service = true

    fun setUp(c: Context) {
        if (store != null) return
        app = c.applicationContext
        store = File(c.filesDir, "downloads.json")
        @Suppress("DEPRECATION")
        // Before Android 10 the shared folder stays closed to the engine even with the permission. The app's own folder needs none.
        root = if (own) File(c.getExternalFilesDir(null) ?: c.filesDir, "Videos") else File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "CineScout")
        try { store!!.takeIf { it.exists() }?.let { items += parse(it.readText()) } } catch (_: IOException) { } catch (_: JSONException) { }
    }

    fun parse(json: String): List<Download> {
        val a = JSONArray(json)
        return (0 until a.length()).map { a.getJSONObject(it) }.map { o ->
            Download(o.getString("id"), MediaItem(o.getString("t"), "", o.optInt("y"), o.optBoolean("s"), o.optString("i"), o.optInt("sn"), o.optInt("ep")), o.optString("r"), o.optString("m"), o.getString("d"), o.getString("n"),
                Load.entries.getOrElse(o.optInt("st")) { Load.WAITING }, o.optString("c"), o.optString("e"), o.optString("f"), o.optLong("z"), o.optLong("h"), 0,
                o.optJSONArray("sb")?.let { s -> (0 until s.length()).map(s::getString) } ?: emptyList(), o.optInt("k"))
        }
    }

    fun text(l: List<Download>): String = JSONArray().apply {
        l.forEach { put(JSONObject().put("id", it.id).put("t", it.item.title).put("y", it.item.year).put("s", it.item.series).put("i", it.item.imdb).put("sn", it.item.season).put("ep", it.item.episode).put("r", it.release).put("m", it.magnet)
            .put("d", it.folder).put("n", it.name).put("st", it.state.ordinal).put("c", it.code).put("e", it.detail).put("f", it.file).put("z", it.size).put("h", it.have).put("sb", JSONArray(it.subs)).put("k", it.tries)) }
    }.toString()

    private fun save() {
        val f = store ?: return
        try { val t = File(f.path + ".tmp"); t.writeText(text(items)); t.renameTo(f) } catch (_: IOException) { }
    }

    /** Names that every file system takes. */
    fun clean(s: String): String {
        val n = s.map { if (it in "<>:\"/\\|?*" || it.isISOControl()) ' ' else it }.joinToString("").split(' ').filter(String::isNotEmpty).joinToString(" ").take(120).trim(' ', '.')
        return n.ifEmpty { "Video" }
    }

    private fun torrent(id: String) = File(app.filesDir, "torrents/$id.torrent")
    /** Android 11, and only that, takes no subtitle files in the Download folder. There they go into the app's own folder; null = next to the video. */
    fun subFolder(d: Download): File? = if (android.os.Build.VERSION.SDK_INT == 30) File(app.getExternalFilesDir(null) ?: app.filesDir, "subtitles/${d.id}") else null
    private fun parts(d: Download) = File(d.folder, ".cinescout-${d.id}")

    fun find(it: MediaItem) = items.firstOrNull { d -> d.item.key == it.key && (d.active || d.state == Load.PAUSED || (d.state == Load.DONE && File(d.file).exists())) }

    suspend fun add(it: MediaItem, release: String, t: Target): Download {
        val d = Download(UUID.randomUUID().toString().replace("-", "").take(16), it, release, t.magnet,
            (if (it.series) File(root, clean(it.title)) else root).path, clean(if (it.series) it.title + " " + it.code else it.display))
        if (t.magnet.isEmpty()) withContext(Dispatchers.IO) { torrent(d.id).apply { parentFile?.mkdirs(); writeBytes(t.data!!) } }
        items.add(0, d); save(); start()
        return d
    }

    /** Runs only while there is something to do. */
    fun start() {
        if (items.any { it.active } && service) DownloadService.start(app)
        if (loop?.isActive == true) return
        loop = scope.launch {
            while (items.any { it.active || pendingSubs(it) }) {
                try { tick() } catch (e: CancellationException) { throw e } catch (_: Exception) { }
                delay(1000)
            }
        }
    }

    private fun pendingSubs(d: Download) = d.state == Load.DONE && d.tries < 6
    private fun set(id: String, f: (Download) -> Download): Download? {
        val i = items.indexOfFirst { it.id == id }
        if (i < 0) return null
        items[i] = f(items[i])
        return items[i]
    }

    fun pause(d: Download) { set(d.id) { it.copy(state = Load.PAUSED, speed = 0, seen = "", seenElse = "") }; save(); scope.launch { drop(d.id, "") } }
    fun resume(d: Download) { set(d.id) { it.copy(state = Load.WAITING, code = "", detail = "") }; save(); start() }

    /** Parts are deleted; a finished video only when asked. */
    fun remove(d: Download, files: Boolean) {
        items.removeAll { it.id == d.id }; save()
        scope.launch {
            drop(d.id, if (d.state == Load.DONE) "" else d.folder)
            withContext(Dispatchers.IO) {
                torrent(d.id).delete()
                if (d.state != Load.DONE) parts(d).deleteRecursively()
                if (files && d.state == Load.DONE) { (d.subs + d.file).forEach { File(it).delete() }; subFolder(d)?.delete() }
            }
            if (files && d.state == Load.DONE) MediaScannerConnection.scanFile(app, arrayOf(d.file), null, null)
        }
    }

    private suspend fun drop(id: String, folder: String) = try { NetEngine.drop(id, folder) } catch (_: IOException) { }

    /** Also used by the test on a real phone system. */
    suspend fun tick() {
        subtitles()
        val active = items.filter { it.active }.reversed() // the oldest first
        if (active.isEmpty()) return
        val jobs = NetEngine.jobs()
        var room = AT_ONCE
        for (d in active) {
            if (room == 0) { set(d.id) { it.copy(state = Load.WAITING, speed = 0) }; continue }
            val j = jobs[d.id]
            if (j == null) {
                try {
                    withContext(Dispatchers.IO) { File(d.folder).mkdirs() }
                    val t = if (d.magnet.isNotEmpty()) Target(magnet = d.magnet) else Target(data = withContext(Dispatchers.IO) { torrent(d.id).readBytes() })
                    val free = withContext(Dispatchers.IO) { if (parts(d).exists()) 0 else File(d.folder).usableSpace }
                    if (items.none { it.id == d.id && it.active }) continue // paused or removed meanwhile
                    NetEngine.add(d, t, free)
                    set(d.id) { it.copy(state = Load.FINDING) }
                    room--
                } catch (e: NetException) { throw e } catch (e: java.net.ConnectException) { throw e } catch (e: java.net.SocketTimeoutException) { throw e } catch (e: IOException) {
                    set(d.id) { it.copy(state = Load.FAILED, code = "disk", detail = e.message ?: "") }; save()
                }
                continue
            }
            val state = j.getString("state")
            val before = d.state
            j.optString("seen").let { s -> if (s.isNotEmpty() && s != d.seen) DebugLog.write("download", "${d.id}: ${j.optInt("seenBy")} others see this phone as $s ${j.optString("others")}, WireGuard ${NetEngine.on}") }
            val own = if (state == "done") takeSubs(j.optJSONArray("subs"), d.subs) else emptyList()
            val now = set(d.id) {
                val n = it.copy(size = j.getLong("size").takeIf { x -> x > 0 } ?: it.size, have = if (state == "finding") it.have else j.getLong("have"), speed = j.getLong("speed"), seen = j.optString("seen"), seenBy = j.optInt("seenBy"), seenElse = j.optString("others"), odd = j.optString("odd"))
                if (!it.active) it else when (state) {
                    "done" -> n.copy(state = Load.DONE, file = j.getString("file"), subs = n.subs + own, speed = 0)
                    "error" -> n.copy(state = Load.FAILED, code = j.getString("error"), detail = j.getString("detail"), speed = 0)
                    "loading" -> n.copy(state = Load.LOADING)
                    else -> n.copy(state = Load.FINDING)
                }
            } ?: continue
            if (now.state == Load.DONE || now.state == Load.FAILED) {
                drop(d.id, "")
                withContext(Dispatchers.IO) { if (now.state == Load.DONE) torrent(d.id).delete() }
                if (now.state == Load.DONE) { MediaScannerConnection.scanFile(app, arrayOf(now.file), null, null); finished(now) }
            } else room--
            if (now.state != before) { DebugLog.write("download", "${now.id} ${now.name}: ${now.state} ${now.code} ${now.detail}, ${formatSize(now.have)} of ${formatSize(now.size)}"); save() }
        }
    }

    /** Subtitles that came with the torrent. They are written again so that every player reads the letters. */
    private suspend fun takeSubs(a: org.json.JSONArray?, have: List<String>): List<String> = withContext(Dispatchers.IO) {
        (0 until (a?.length() ?: 0)).map { a!!.getJSONObject(it).getString("file") }.filter { it !in have }.filter { p ->
            try { File(p).let { it.writeText("\uFEFF" + SubSources.open(it.readBytes(), SubSources.ext(p), 0, 0).first) }; true } catch (_: IOException) { false }
        }
    }

    /** In the wanted languages, named like the video, so that every player and TV finds them. */
    private suspend fun subtitles() {
        val d = items.firstOrNull { pendingSubs(it) && it.nextTry < System.currentTimeMillis() } ?: return
        val video = File(d.file)
        val got = d.subs.toMutableList()
        var failed = false // they exist but did not come: asked for again later
        val ok = try {
            if (withContext(Dispatchers.IO) { video.exists() }) {
                fun base(l: String) = File(subFolder(d) ?: video.parentFile, video.nameWithoutExtension + "." + Languages.ext(l))
                val missing = Catalog.languages.filter { l -> got.none { it.startsWith(base(l).path + ".") } }
                val all = if (missing.isEmpty()) emptyList() else Catalog.subtitles(d.item, d.release)
                for (l in missing) {
                    val f = File(base(l).path + ".srt")
                    if (withContext(Dispatchers.IO) { f.exists() }) { got += f.path; continue }
                    // A broken file of one site is no reason to go without: the next best is tried.
                    val some = all.filter { it.lang == l }.take(3)
                    val file = some.firstNotNullOfOrNull { s -> try { Catalog.save(s, base(l)).path } catch (e: IOException) { DebugLog.error("download", "subtitles ${s.lang} from ${s.source}", e); null } }
                    if (file != null) got += file else if (some.isNotEmpty()) failed = true
                }
            }
            !failed
        } catch (_: IOException) { false } catch (_: JSONException) { false }
        DebugLog.write("download", "${d.id}: ${got.size} subtitles, looked up $ok")
        set(d.id) { it.copy(subs = got, tries = if (ok) 6 else it.tries + 1, nextTry = System.currentTimeMillis() + 20_000L * (it.tries + 1)) }
        save()
    }

    fun status(c: Context, d: Download): String = when (d.state) {
        Load.WAITING -> c.getString(R.string.dl_waiting)
        Load.FINDING -> c.getString(R.string.dl_finding)
        Load.PAUSED -> c.getString(R.string.dl_paused, d.percent)
        Load.FAILED -> when (d.code) { "disk", "folder" -> c.getString(R.string.dl_disk); else -> netText(c, NetException(d.code, d.detail)) }
        Load.DONE -> if (d.subs.isNotEmpty()) c.getString(R.string.dl_subs, d.subs.joinToString(", ") { Languages.ofFile(it) })
            else c.getString(if (d.tries < 6) R.string.dl_subs_wait else R.string.dl_subs_none)
        Load.LOADING -> {
            val left = if (d.speed > 20_000) (d.size - d.have) / d.speed / 60 + 1 else 0
            "${d.percent}% · " + (if (d.speed > 0) formatSize(d.speed) + "/s" else c.getString(R.string.dl_slow)) + when { left in 1..59 -> " · " + c.getString(R.string.dl_min, left); left in 60..2879 -> " · " + c.getString(R.string.dl_hour, left / 60, left % 60); else -> "" }
        }
    }
}

/** Keeps the app running while something downloads, and shows how far it is. */
class DownloadService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var wake: PowerManager.WakeLock? = null
    private var wifi: WifiManager.WifiLock? = null
    private var running = false

    companion object {
        fun start(c: Context) {
            try { c.startForegroundService(Intent(c, DownloadService::class.java)) } catch (_: IllegalStateException) { } // only allowed while the app is open; then it goes on without the notice
        }
    }

    override fun onBind(i: Intent?): IBinder? = null

    @Suppress("DEPRECATION")
    override fun onStartCommand(i: Intent?, flags: Int, id: Int): Int {
        getSystemService(NotificationManager::class.java).createNotificationChannel(NotificationChannel("downloads", getString(R.string.downloads), NotificationManager.IMPORTANCE_LOW))
        try {
            ServiceCompat.startForeground(this, 1, notice(), ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
        } catch (_: IllegalStateException) { stopSelf(); return START_NOT_STICKY }
        if (running) return START_NOT_STICKY
        running = true
        wake = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "CineScout:download").apply { acquire(12 * 3_600_000L) }
        wifi = (applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager).createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "CineScout:download").apply { acquire() }
        scope.launch {
            while (Downloads.items.any { it.active }) {
                delay(2000)
                getSystemService(NotificationManager::class.java).notify(1, notice())
            }
            stopSelf()
        }
        return START_NOT_STICKY
    }

    private fun notice(): Notification {
        val a = Downloads.items.filter { it.active }
        val d = a.firstOrNull { it.state == Load.LOADING } ?: a.firstOrNull()
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java).putExtra("downloads", true).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        return NotificationCompat.Builder(this, "downloads").setSmallIcon(android.R.drawable.stat_sys_download).setOngoing(true).setOnlyAlertOnce(true).setContentIntent(open)
            .setContentTitle(d?.item?.display ?: getString(R.string.downloads)).setContentText(d?.let { Downloads.status(this, it) } ?: "")
            .setProgress(100, d?.percent ?: 0, d == null || d.size == 0L).setSubText(if (a.size > 1) "+${a.size - 1}" else null).build()
    }

    /** Android ends long work after some hours. The rest goes on when the app is opened again. */
    override fun onTimeout(startId: Int, type: Int) { stopSelf() }

    override fun onDestroy() {
        scope.coroutineContext[Job]?.cancel()
        wake?.takeIf { it.isHeld }?.release(); wifi?.takeIf { it.isHeld }?.release()
        super.onDestroy()
    }
}
