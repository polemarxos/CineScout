package com.polemarxos.cinescout

import android.content.pm.ActivityInfo
import android.net.Uri
import android.net.wifi.WifiManager
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.focusRequester
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.focusGroup
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.videolan.libvlc.LibVLC
import org.videolan.libvlc.Media
import org.videolan.libvlc.MediaPlayer
import org.videolan.libvlc.interfaces.IMedia
import org.videolan.libvlc.util.VLCVideoLayout
import java.io.File
import java.io.IOException
import java.util.Locale
import kotlin.concurrent.thread

class PlayRequest(val item: MediaItem, val release: Release, val target: Target?, val file: String = "", val subs: List<String> = emptyList(), val following: MediaItem? = null,
    /** The torrent is looked at, whether it can be the movie, and how long that is: 0 = not known, -1 = the length doesn't count. */
    val look: Boolean = false, val minutes: Int = -1) {
    /** The titles for the engine to compare, none when nothing has to be looked at. */
    val titles get() = if (!look || release.title in Fakes.trusted) emptyList() else listOf(item.title, item.altTitle).filter(String::isNotEmpty)
    companion object {
        var next: PlayRequest? = null
        /** The player closed because the next episode was asked for: that one, and what was playing. */
        var then: PlayRequest? = null
    }
}

/** Watch while it downloads. Everything is removed when the player closes. */
class PlayerActivity : ComponentActivity() {
    private lateinit var req: PlayRequest
    private var vlc: LibVLC? = null
    private var player by mutableStateOf<MediaPlayer?>(null)
    internal var time by mutableLongStateOf(0)
    private var length by mutableLongStateOf(0)
    private var lastTime = 0L
    private var lastLength = 0L
    internal var playing by mutableStateOf(false)
    /** The address that the other side sees; null = no answer. */
    private var seen by mutableStateOf<String?>("")
    private var stats by mutableStateOf(Stats())
    private var name by mutableStateOf("")
    private var error by mutableStateOf<String?>(null)
    private var subs by mutableStateOf<List<Subtitle>>(emptyList())
    private var engineId = ""
    /** Why this may not be the movie. While it is not empty, playing waits for an answer. */
    internal var doubt by mutableStateOf("")
    private var answer: kotlinx.coroutines.CompletableDeferred<Boolean>? = null
    private var shortAsked = false
    private var refused = false

    /** True = play anyway. */
    private suspend fun ask(why: String): Boolean {
        DebugLog.write("player", "may not be the movie: $why")
        val a = kotlinx.coroutines.CompletableDeferred<Boolean>(); answer = a; doubt = why
        return a.await()
    }

    internal fun answer(play: Boolean) {
        DebugLog.write("player", if (play) "plays it anyway" else "looks for another one")
        doubt = ""
        if (play) Fakes.trusted += req.release.title else { Fakes.seen += req.release.title; refused = true }
        answer?.complete(play)
        if (!play) finish()
    }

    /** The length is known only when the video opens. */
    private suspend fun askShort() {
        if (shortAsked || time <= 0 || req.titles.isEmpty()) return
        shortAsked = true
        player?.pause()
        val last = (lastLength / 60000).coerceAtLeast(1).toInt()
        if (ask(if (req.minutes > 0) getString(R.string.fake_short, last, req.minutes) else getString(R.string.fake_short_only, last))) player?.play()
    }
    private var opened = 0L
    private val prefs by lazy { getSharedPreferences("positions", 0) }
    private val folder by lazy { File(cacheDir, "stream") }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        Library.setUp(this)
        val r = PlayRequest.next
        if (r == null) { finish(); return }
        PlayRequest.next = null
        req = r; opened = android.os.SystemClock.elapsedRealtime()
        requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.getInsetsController(window, window.decorView).apply {
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(WindowInsetsCompat.Type.systemBars())
        }
        setContent { AppTheme { Screen() } }
        lifecycleScope.launch { run() }
        // Asked through the very same way that the video comes.
        if (req.target != null) lifecycleScope.launch {
            while (true) {
                val before = seen
                seen = try { NetEngine.check() } catch (_: IOException) { null }
                if (seen != before) DebugLog.write("player", "seen from outside as $seen, WireGuard ${NetEngine.on}")
                delay(30_000)
            }
        }
        lifecycleScope.launch {
            while (true) {
                delay(1000)
                if (req.target != null) try { if (name.isNotEmpty() || time <= 0) { val tell = still; still = false; stats = NetEngine.stats(lastLength / 1000, tell); if (stats.tooShort) askShort() } } catch (_: IOException) { }
            }
        }
    }

    private suspend fun run() {
        val found = lifecycleScope.async { try { Catalog.subtitles(req.item, req.release.title) } catch (e: CancellationException) { throw e } catch (_: Exception) { emptyList() } }
        try {
            val t = req.target
            val (url, file, odd) = if (t == null) Triple(Uri.fromFile(File(req.file)).toString(), File(req.file).name, "") else NetEngine.open(t, req.item.season, req.item.episode, req.titles, req.minutes)
            engineId = if (t == null) "" else NetEngine.watching
            name = file
            address = url
            if (odd.isNotEmpty() && !ask(getString(Fakes.text(odd)))) return
            start(prefs.getInt(req.item.key, 0).let { if (it > 60) it - 5 else 0 })
            if (t != null) lifecycleScope.launch {
                // Files that came with the torrent fit best, so they go before the others as soon as they are here.
                try { val inside = NetEngine.subs(); if (inside.isNotEmpty()) { subs = inside + subs; autoSub() } } catch (_: IOException) { } catch (_: org.json.JSONException) { }
            }
            subs = subs + found.await()
            autoSub()
        } catch (e: CancellationException) { throw e } catch (e: NetException) {
            DebugLog.write("player", "did not open: ${e.code} ${e.message}"); error = netText(this, e)
        } catch (e: Exception) { DebugLog.error("player", "did not open", e); error = e.message ?: e.javaClass.simpleName }
    }

    // ---- one player at a time: on the phone or on the TV, with the chosen look of the subtitles
    private var address = ""
    private var shownSub = ""
    private var look = ""
    private val choices by lazy { Choices(this) }
    private var tv by mutableStateOf<Tv?>(null)
    private val tvs = mutableStateListOf<Tv>()
    /** The picture just stopped: the engine is told once, and collects more before it goes on. */
    @Volatile private var still = false
    private var multicast: WifiManager.MulticastLock? = null
    private var switching = false

    /** The last one is the one that shows, so the first choice goes last. */
    private fun own() = req.subs.map(::File).filter { it.exists() }.reversed()

    private fun start(at: Int) {
        val now = "${choices.size}|${choices.color}|${choices.box}"
        if (vlc != null && look != now) { vlc?.release(); vlc = null }
        look = now
        val v = vlc ?: LibVLC(this, arrayListOf("--network-caching=2500", "--subsdec-encoding=UTF-8", "--sout-chromecast-show-perf-warning=0", if (applicationInfo.flags and android.content.pm.ApplicationInfo.FLAG_DEBUGGABLE != 0) "-vv" else if (DebugLog.on) "-v" else "--verbose=0", "--freetype-rel-fontsize=${Choices.sizes[choices.size]}", "--freetype-color=${Choices.colors[choices.color]}", "--freetype-background-opacity=${if (choices.box) 170 else 0}")).also { vlc = it }
        val p = MediaPlayer(v)
        p.setEventListener { e ->
            when (e.type) {
                MediaPlayer.Event.TimeChanged -> if (e.timeChanged > 0) { if (time == 0L) DebugLog.write("player", "first picture after ${(android.os.SystemClock.elapsedRealtime() - opened) / 1000.0} s, ${stats.peers} of ${stats.known} people, ${formatSize(stats.got)}"); time = e.timeChanged; if (length > 0) { lastTime = time; lastLength = length } }
                MediaPlayer.Event.LengthChanged -> length = e.lengthChanged
                MediaPlayer.Event.Playing -> playing = true
                MediaPlayer.Event.Paused, MediaPlayer.Event.Stopped -> playing = false
                MediaPlayer.Event.EndReached -> {
                    DebugLog.write("player", "end at ${lastTime / 1000} of ${lastLength / 1000} s")
                    // A broken connection also looks like the end, so the position tells which one it is.
                    if (req.target != null && lastLength > 0 && lastTime < lastLength * 0.9) error = getString(if (stats.full) R.string.play_space else R.string.play_cut) else { lastTime = lastLength; if (req.following != null && tv == null) { shown = false; ended = true } else finish() }
                }
                MediaPlayer.Event.EncounteredError -> { DebugLog.write("player", "can't play, at ${lastTime / 1000} s"); error = getString(R.string.play_bad) }
            }
        }
        val m = Media(v, Uri.parse(address))
        m.setHWDecoderEnabled(true, false)
        if (req.target == null) m.addOption(":no-sub-autodetect-file")
        if (at > 0) m.addOption(":start-time=$at")
        tv?.let { m.addOption(":sout=#chromecast{ip=${it.address},port=${it.port}}"); m.addOption(":demux-filter=demux_chromecast") }
        DebugLog.write("player", "play ${if (req.target == null) "file" else "stream"} $name from $at s, TV ${tv?.address}")
        p.media = m; m.release()
        player = p
        if (tv != null) p.play() // otherwise the video view attaches itself and starts it
        val auto = prefs.getBoolean("auto", true)
        if (shownSub.isNotEmpty()) p.addSlave(IMedia.Slave.Type.Subtitle, Uri.fromFile(File(shownSub)), true)
        else own().forEach { p.addSlave(IMedia.Slave.Type.Subtitle, Uri.fromFile(it), auto) }
    }

    /** Stops, and goes on from the same second: on another screen or with another look. */
    internal fun again(change: () -> Unit) {
        val old = player ?: return
        if (switching) return
        switching = true
        val at = (lastTime / 1000).toInt()
        player = null; time = 0; playing = false
        old.setEventListener(null)
        lifecycleScope.launch {
            delay(50) // the video view goes first
            old.detachViews()
            withContext(Dispatchers.IO) { old.stop(); old.release() }
            change()
            start((at - 2).coerceAtLeast(0))
            CastService.show(this@PlayerActivity, tv?.let { it.name })
            switching = false
        }
    }

    /** Looks for as long as the menu is open. */
    private suspend fun findTvs() {
        multicast = multicast ?: (applicationContext.getSystemService(WIFI_SERVICE) as WifiManager).createMulticastLock("CineScout:tv").apply { setReferenceCounted(false) }
        multicast?.acquire()
        try {
            while (true) { NetEngine.tvs().forEach { t -> if (tvs.none { it.name == t.name }) tvs += t } }
        } catch (_: IOException) { } finally { multicast?.release() }
    }

    /** For the check on a real Android system. */
    internal fun playerForTest() = player
    internal fun castTo(t: Tv) = again { tv = t }

    /** Something was picked by hand, so nothing changes by itself any more. */
    private var picked = false
    private var autoRank = Int.MAX_VALUE

    /** Shows the best one: the first language, and there the torrent's own file. Changes only for something better. */
    private suspend fun autoSub() {
        if (picked || own().isNotEmpty() || !prefs.getBoolean("auto", true)) return
        val order = Catalog.languages
        fun rank(s: Subtitle) = order.indexOf(s.lang) * 2 + if (s.data == null) 1 else 0
        for (s in subs.sortedBy(::rank).take(4)) {
            if (rank(s) >= autoRank) return
            if (show(s)) { autoRank = rank(s); return }
        }
    }

    /** The file that shows now, null for a track of the video. */
    private var mine by mutableStateOf<Subtitle?>(null)

    private suspend fun show(s: Subtitle): Boolean = try {
        val f = Catalog.download(s, File(folder, "subs"))
        shownSub = f.path; mine = s; player?.addSlave(IMedia.Slave.Type.Subtitle, Uri.fromFile(f), true)
        DebugLog.write("player", "subtitles ${s.lang} from ${s.source.ifEmpty { "the torrent" }}")
        true
    } catch (_: IOException) { false }

    private fun use(s: Subtitle) { picked = true; lifecycleScope.launch { if (!show(s)) android.widget.Toast.makeText(this@PlayerActivity, R.string.sub_bad, android.widget.Toast.LENGTH_LONG).show() } }

    /** This site keeps programs out, so the person looks there in the browser. */
    private fun subs4free() {
        (getSystemService(CLIPBOARD_SERVICE) as android.content.ClipboardManager).setPrimaryClip(android.content.ClipData.newPlainText("CineScout", req.item.title))
        try { startActivity(android.content.Intent(android.content.Intent.ACTION_VIEW, Uri.parse("https://www.subs4free.club/"))); android.widget.Toast.makeText(this, R.string.sub_copied, android.widget.Toast.LENGTH_LONG).show() } catch (_: android.content.ActivityNotFoundException) { }
    }

    private fun useFile(u: Uri) {
        lifecycleScope.launch {
            try {
                val f = withContext(Dispatchers.IO) {
                    File(folder, "subs").mkdirs()
                    val (t, ext) = SubSources.open(contentResolver.openInputStream(u)!!.use { it.readBytes() }, "", if (req.item.series) req.item.season else 0, if (req.item.series) req.item.episode else 0)
                    File(folder, "subs/own-${System.nanoTime()}$ext").apply { writeText("\uFEFF" + t) }
                }
                picked = true
                shownSub = f.path
                player?.addSlave(IMedia.Slave.Type.Subtitle, Uri.fromFile(f), true)
            } catch (_: IOException) { android.widget.Toast.makeText(this@PlayerActivity, R.string.sub_bad, android.widget.Toast.LENGTH_LONG).show() }
        }
    }

    override fun onStop() { super.onStop(); if (tv == null) player?.pause() }

    override fun onDestroy() {
        super.onDestroy()
        if (!::req.isInitialized) return
        if (!refused) Library.played(req.item, (lastTime / 1000).toInt(), (lastLength / 1000).toInt(), req.release.title, req.target, req.following)
        CastService.show(this, null)
        val p = player; val v = vlc; val id = engineId
        p?.setEventListener(null); p?.detachViews()
        thread { p?.stop(); p?.release(); v?.release(); if (id.isNotEmpty()) NetEngine.stopWatching(id) }
    }

    internal var shown by mutableStateOf(true)
    private var touched by mutableLongStateOf(0)
    /** Keys were used, so the focus has to be on a button. */
    private var remote by mutableStateOf(false)

    /** The end was reached and there is a next episode. */
    internal var ended by mutableStateOf(false)
    /** The list beside the picture: subtitles and audio. */
    internal var side by mutableStateOf(false)
    /** It was opened with the button for the audio, so it holds nothing else. */
    internal var onlyAudio by mutableStateOf(false)
    /** Where the focus is in the bar. */
    private var onLine = false
    private var onRow = false
    private var toLine by mutableStateOf(false)
    internal val nextUp get() = req.following != null && tv == null && (ended || Remote.nearEnd(time, length))

    // ---- moving with the arrows: the place is only marked, and the video jumps there when the arrow is let go
    private var aim by mutableLongStateOf(-1)
    private var aimFrom by mutableLongStateOf(0)
    private var held = 0
    private var stepped = 0L
    private var going: kotlinx.coroutines.Job? = null

    private fun slide(way: Int, repeat: Int) {
        val p = player ?: return
        if (length <= 0) return
        going?.cancel()
        going = lifecycleScope.launch { delay(600); land() }
        val now = android.os.SystemClock.elapsedRealtime()
        if (repeat == 0) held = 0 else if (now - stepped < 220) return else held++
        stepped = now
        if (aim < 0) { aimFrom = p.time; aim = p.time }
        aim = (aim + way * Remote.step(held) * 1000L).coerceIn(0, (length - 1000).coerceAtLeast(0))
    }

    private fun land() {
        val p = player; val to = aim
        aim = -1
        if (p == null || to < 0) return
        DebugLog.write("player", "jump from ${aimFrom / 1000} s to ${to / 1000} s")
        p.time = to; time = maxOf(to, 1)
    }

    /** Closes, and the first screen opens the next episode. */
    private fun next() { PlayRequest.then = req; if (lastTime > lastLength * 94 / 100) lastTime = lastLength; finish() }

    /**
     * The remote control of a TV, a keyboard or a headset. Without the bar on the screen the arrows move in the video, OK stops and goes on, and down opens the
     * subtitles. With the bar the arrows go from button to button, and on the time line they move in the video.
     */
    @android.annotation.SuppressLint("RestrictedApi") // a mistake of the check: this is a normal method of every activity
    override fun dispatchKeyEvent(e: android.view.KeyEvent): Boolean {
        Remote.key(e)
        val p = player; val k = e.keyCode; val down = e.action == android.view.KeyEvent.ACTION_DOWN
        val ok = k == android.view.KeyEvent.KEYCODE_DPAD_CENTER || k == android.view.KeyEvent.KEYCODE_ENTER || k == android.view.KeyEvent.KEYCODE_NUMPAD_ENTER
        val arrow = k in android.view.KeyEvent.KEYCODE_DPAD_UP..android.view.KeyEvent.KEYCODE_DPAD_RIGHT
        val media = when (k) { android.view.KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE, android.view.KeyEvent.KEYCODE_MEDIA_PLAY, android.view.KeyEvent.KEYCODE_MEDIA_PAUSE, android.view.KeyEvent.KEYCODE_MEDIA_FAST_FORWARD, android.view.KeyEvent.KEYCODE_MEDIA_REWIND -> true; else -> false }
        if (doubt.isNotEmpty()) return super.dispatchKeyEvent(e) // the question has the focus
        if (ok || arrow) { touched++; remote = true }
        if (p == null || time <= 0 || !(ok || arrow || media) || ended || (side && !media)) return super.dispatchKeyEvent(e)
        if (nextUp && ok && !shown) return super.dispatchKeyEvent(e) // the button of the next episode has the focus
        val way = when (k) {
            android.view.KeyEvent.KEYCODE_MEDIA_REWIND -> -1
            android.view.KeyEvent.KEYCODE_MEDIA_FAST_FORWARD -> 1
            android.view.KeyEvent.KEYCODE_DPAD_LEFT -> if (!shown || onLine) -1 else 0
            android.view.KeyEvent.KEYCODE_DPAD_RIGHT -> if (!shown || onLine) 1 else 0
            else -> 0
        }
        if (way != 0) { if (down) { if (!shown) { toLine = true; shown = true }; slide(way, e.repeatCount) }; touched++; remote = true; return true }
        val list = k == android.view.KeyEvent.KEYCODE_DPAD_DOWN && Remote.on(this) && tv == null && (!shown || onRow)
        if (list) { if (down && e.repeatCount == 0) { onlyAudio = false; side = true; shown = false }; return true }
        if (!media && shown && !(ok && onLine)) return super.dispatchKeyEvent(e)
        if (!down || e.repeatCount > 0) return true
        when (k) {
            android.view.KeyEvent.KEYCODE_DPAD_UP, android.view.KeyEvent.KEYCODE_DPAD_DOWN -> { }
            android.view.KeyEvent.KEYCODE_MEDIA_PLAY -> p.play()
            android.view.KeyEvent.KEYCODE_MEDIA_PAUSE -> p.pause()
            else -> if (playing) p.pause() else p.play()
        }
        remote = true; touched++
        if (!shown) { toLine = false; shown = true }
        return true
    }

    @Composable
    private fun Screen() {
        var subMenu by remember { mutableStateOf(false) }
        var tvMenu by remember { mutableStateOf(false) }
        var lookMenu by remember { mutableStateOf(false) }
        var audioMenu by remember { mutableStateOf(false) }
        var drag by remember { mutableStateOf<Float?>(null) }
        val middle = remember { androidx.compose.ui.focus.FocusRequester() }
        val line = remember { androidx.compose.ui.focus.FocusRequester() }
        val big = LocalTv.current
        LaunchedEffect(shown, remote, toLine) { if (shown && remote) try { (if (toLine) line else middle).requestFocus() } catch (_: IllegalStateException) { } }
        LaunchedEffect(shown) { if (!shown) { onLine = false; onRow = false } }
        // Back first takes away what lies over the picture.
        androidx.activity.compose.BackHandler(side || (shown && remote && playing && time > 0)) { if (side) side = false else shown = false }
        LaunchedEffect(ended) { if (ended) { side = false; delay(120_000); finish() } }
        val p = player
        val file = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { if (it != null) useFile(it) }
        LaunchedEffect(shown, touched, playing, subMenu, audioMenu, tvMenu, tv, aim < 0) { if (shown && tv == null && !tvMenu && playing && !subMenu && !audioMenu && aim < 0) { delay(4000); shown = false } }
        var waits by remember { mutableStateOf(false) }
        LaunchedEffect(p, tv) {
            var at = -1L; var since = android.os.SystemClock.elapsedRealtime()
            waits = false
            while (p != null && tv == null && req.target != null) {
                delay(400)
                val now = android.os.SystemClock.elapsedRealtime()
                if (time != at || !playing || time <= 0 || error != null) {
                    if (waits) DebugLog.write("player", "picture stood still for ${(now - since) / 1000} s at ${at / 1000} s, now ${time / 1000} s, ${speed()}")
                    at = time; since = now; waits = false
                } else if (now - since > 1500) { if (!waits) still = true; waits = true }
            }
        }
        if (lookMenu) Look { lookMenu = false }
        Box(Modifier.fillMaxSize().background(Color.Black).pointerInput(Unit) {
            detectTapGestures(onTap = { shown = !shown }, onDoubleTap = { o -> jump(if (o.x > size.width / 2) 10 else -10) })
        }) {
            if (p != null && tv == null) key(p) { AndroidView({ c -> VLCVideoLayout(c).also { p.attachViews(it, null, true, false); p.play() } }, Modifier.fillMaxSize()) }
            tv?.let { t -> if (time > 0) Column(Modifier.align(Alignment.Center), horizontalAlignment = Alignment.CenterHorizontally) {
                Icon(Icons.Default.Cast, null, Modifier.size(64.dp), tint = Color.White)
                Text(stringResource(R.string.tv_on, t.name), Modifier.padding(top = 12.dp), color = Color.White)
            } }
            if (error != null || time <= 0) Column(Modifier.align(Alignment.Center).padding(40.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                if (error == null) CircularProgressIndicator()
                Text(error ?: stringResource(if (name.isEmpty()) R.string.play_looking else R.string.play_filling), Modifier.padding(top = 18.dp), color = Color.White, textAlign = TextAlign.Center)
                // Nothing can be seen yet, so it says what happens: how many people answered and how much has come.
                if (error == null && req.target != null) Text(if (stats.known == 0 && stats.peers == 0) stringResource(R.string.play_people) else
                    stringResource(R.string.play_progress, stats.peers, maxOf(stats.known, stats.peers), formatSize(stats.got).replace("–", "0 KB"), String.format(Locale.ROOT, "%.1f MB/s", stats.speed / 1048576.0)), color = Color.LightGray, textAlign = TextAlign.Center)
            }
            // A picture that waits for its data looks frozen, so it says what happens.
            if (waits) Column(Modifier.align(Alignment.Center), horizontalAlignment = Alignment.CenterHorizontally) {
                CircularProgressIndicator()
                Text(speed(), Modifier.padding(top = 12.dp).background(Color(0x99000000)).padding(8.dp, 2.dp), color = Color.White)
            }
            if ((shown || time <= 0) && !ended) {
                Row(Modifier.align(Alignment.TopStart).fillMaxWidth().background(Color(0x99000000)).displayCutoutPadding().padding(8.dp, 4.dp), verticalAlignment = Alignment.CenterVertically) {
                    IconButton({ finish() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back), tint = Color.White) }
                    Text(req.item.display, Modifier.weight(1f), color = Color.White, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (req.target != null) Text(speed() + if (stats.percent > 0) " · ${stats.percent}%" else "", color = Color.LightGray, style = MaterialTheme.typography.bodySmall)
                }
                if (p != null) Column(Modifier.align(Alignment.BottomStart).fillMaxWidth().background(Color(0x99000000)).displayCutoutPadding().padding(16.dp, 0.dp, 16.dp, 6.dp)) {
                    if (req.target != null && seen != "") Text(seen?.let { stringResource(if (NetEngine.on) R.string.ip_wg else R.string.ip_direct, it) } ?: stringResource(if (NetEngine.on) R.string.ip_wg_down else R.string.ip_none),
                        Modifier.padding(top = 6.dp), color = if (seen == null) Bad else if (NetEngine.on) Good else Tan, style = MaterialTheme.typography.bodySmall)
                    Slider(drag ?: if (length > 0) ((if (aim >= 0) aim else time).toFloat() / length).coerceIn(0f, 1f) else 0f, { drag = it; touched++ },
                        Modifier.focusRequester(line).onFocusChanged { onLine = it.hasFocus }.tvFrame(RoundedCornerShape(24.dp), 1f), enabled = length > 0,
                        onValueChangeFinished = { drag?.let { p.time = (it * length).toLong() }; drag = null })
                    Framed { Row(Modifier.onFocusChanged { onRow = it.hasFocus }, verticalAlignment = Alignment.CenterVertically) {
                        IconButton({ jump(-10); touched++ }, Modifier.tvFrame(CircleShape)) { Icon(Icons.Default.Replay10, stringResource(R.string.play_back), tint = Color.White) }
                        IconButton({ if (playing) p.pause() else p.play(); touched++ }, Modifier.focusRequester(middle).tvFrame(CircleShape)) { Icon(if (playing) Icons.Default.Pause else Icons.Default.PlayArrow, stringResource(if (playing) R.string.pause else R.string.watch), tint = Color.White) }
                        IconButton({ jump(10); touched++ }, Modifier.tvFrame(CircleShape)) { Icon(Icons.Default.Forward10, stringResource(R.string.play_forward), tint = Color.White) }
                        Text(clock(drag?.let { (it * length).toLong() } ?: if (aim >= 0) aim else time) + " / " + clock(length), Modifier.weight(1f).padding(start = 8.dp), color = Color.White)
                        if (big) Text(stringResource(R.string.tv_keys), Modifier.padding(end = 12.dp), color = Color.LightGray, style = MaterialTheme.typography.bodySmall)
                        Box {
                            if (tvMenu) LaunchedEffect(Unit) { findTvs() }
                            if (!big) IconButton({ tvMenu = true }) { Icon(if (tv != null) Icons.Default.CastConnected else Icons.Default.Cast, stringResource(R.string.tv), tint = Color.White) }
                            DropdownMenu(tvMenu, { tvMenu = false }) {
                                Pick(stringResource(R.string.tv_phone), tv == null) { tvMenu = false; if (tv != null) again { tv = null } }
                                tvs.forEach { t -> Pick(t.name, tv?.name == t.name) { tvMenu = false; if (tv?.name != t.name) again { tv = t } } }
                                DropdownMenuItem({ Text(stringResource(R.string.tv_looking)) }, { }, enabled = false)
                            }
                        }
                        Box {
                            IconButton({ if (big) { onlyAudio = true; side = true; shown = false } else audioMenu = true }, Modifier.tvFrame(CircleShape)) { Icon(Icons.Default.Audiotrack, stringResource(R.string.audio), tint = Color.White) }
                            DropdownMenu(audioMenu, { audioMenu = false }) {
                                val sounds = p.audioTracks?.filter { it.id != -1 }.orEmpty()
                                if (sounds.isEmpty()) DropdownMenuItem({ Text(stringResource(R.string.audio_none)) }, { }, enabled = false)
                                sounds.forEach { t -> Pick(t.name, p.audioTrack == t.id) { audioMenu = false; p.setAudioTrack(t.id) } }
                            }
                        }
                        Box {
                            IconButton({ if (big) { onlyAudio = false; side = true; shown = false } else subMenu = true }, Modifier.tvFrame(CircleShape)) { Icon(Icons.Default.Subtitles, stringResource(R.string.subtitles), tint = Color.White) }
                            val fromTorrent = stringResource(R.string.sub_inside)
                            DropdownMenu(subMenu, { subMenu = false }) {
                                Pick(stringResource(R.string.sub_off), p.spuTrack == -1) { subMenu = false; picked = true; mine = null; p.setSpuTrack(-1) }
                                p.spuTracks?.filter { it.id != -1 }?.forEach { t -> Pick(t.name, p.spuTrack == t.id) { subMenu = false; picked = true; mine = null; p.setSpuTrack(t.id) } }
                                Pick(stringResource(R.string.sub_file), false) { subMenu = false; file.launch(arrayOf("*/*")) }
                                if ("ell" in Catalog.languages) Pick(stringResource(R.string.sub_4free), false) { subMenu = false; subs4free() }
                                if (Catalog.subdlRefused) Text(stringResource(R.string.sub_refused), Modifier.padding(16.dp, 8.dp), color = Dim)
                                Pick(stringResource(R.string.sub_earlier), false) { p.setSpuDelay(p.spuDelay - 500_000) }
                                Pick(stringResource(R.string.sub_later), false) { p.setSpuDelay(p.spuDelay + 500_000) }
                                Pick(stringResource(R.string.sub_look), false) { subMenu = false; lookMenu = true }
                                subs.forEach { s -> Pick(Languages.ext(s.lang).uppercase() + " · " + s.source.ifEmpty { fromTorrent } + " · " + s.name, false) { subMenu = false; use(s) } }
                            }
                        }
                    } }
                }
            }
            // How far the arrows went, large enough for the sofa.
            if (aim >= 0) Column(Modifier.align(Alignment.Center).background(Color(0xCC0C1118), RoundedCornerShape(16.dp)).padding(26.dp, 14.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Text((if (aim < aimFrom) "−" else "+") + clock(kotlin.math.abs(aim - aimFrom)), color = Ring, style = MaterialTheme.typography.headlineMedium)
                Text(clock(aim), color = Color.White, style = MaterialTheme.typography.titleLarge)
            }
            if (nextUp && !side) NextCard(Modifier.align(if (ended) Alignment.Center else Alignment.BottomEnd).padding(32.dp, 32.dp, 32.dp, if (shown && !ended) 150.dp else 32.dp))
            if (doubt.isNotEmpty()) Doubt(Modifier.align(Alignment.Center))
            if (side && p != null) Side(p, Modifier.align(Alignment.CenterEnd)) { side = false; lookMenu = true }
        }
    }

    @Composable
    private fun Doubt(modifier: Modifier) {
        val since = remember { Remote.keys }
        androidx.activity.compose.BackHandler { answer(false) }
        Column(modifier.padding(12.dp).widthIn(max = 520.dp).background(Color(0xFA1A2431), RoundedCornerShape(16.dp)).pointerInput(Unit) { detectTapGestures { } }.verticalScroll(rememberScrollState()).padding(22.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text("⚠ " + stringResource(R.string.fake_head), color = Tan, style = MaterialTheme.typography.titleLarge)
            Text(doubt, color = Color.White)
            if (name.isNotEmpty()) Text(stringResource(R.string.fake_file, name), color = Color.LightGray, style = MaterialTheme.typography.bodySmall)
            Text(stringResource(R.string.fake_care), color = Color.LightGray, style = MaterialTheme.typography.bodySmall)
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Framed { Button({ answer(false) }, Modifier.startHere(true, since).tvFrame(RoundedCornerShape(24.dp), 1f)) { Text(stringResource(R.string.fake_other)) } }
                Framed { OutlinedButton({ answer(true) }, Modifier.tvFrame(RoundedCornerShape(24.dp), 1f)) { Text(stringResource(R.string.fake_play)) } }
            }
        }
    }

    @Composable
    private fun NextCard(modifier: Modifier) {
        val n = req.following ?: return
        val here = remember { androidx.compose.ui.focus.FocusRequester() }
        val quiet = !shown || ended
        LaunchedEffect(quiet) { if (quiet) try { here.requestFocus() } catch (_: IllegalStateException) { } }
        Column(modifier.width(340.dp).background(Color(0xF01A2431), RoundedCornerShape(16.dp)).padding(18.dp)) {
            Text(n.display, color = Color.White, maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.titleMedium)
            Framed { Button({ next() }, Modifier.padding(top = 12.dp).fillMaxWidth().focusRequester(here).tvFrame(RoundedCornerShape(24.dp), 1f)) { Icon(Icons.Default.SkipNext, null); Spacer(Modifier.width(8.dp)); Text(stringResource(R.string.nx_play)) } }
            if (LocalTv.current) Text(stringResource(R.string.nx_hint), Modifier.padding(top = 8.dp), color = Dim, style = MaterialTheme.typography.bodySmall)
        }
    }

    /** Subtitles and audio in one large list at the right side, for the remote control. With onlyAudio just the audio tracks of the video. */
    @Composable
    private fun Side(p: MediaPlayer, modifier: Modifier, look: () -> Unit) {
        var round by remember { mutableIntStateOf(0) } // asks the player again after each press
        val spu = remember(round, mine, subs) { p.spuTrack }; val texts = remember(round, mine, subs) { p.spuTracks?.filter { it.id != -1 }.orEmpty() }
        val sound = remember(round) { p.audioTrack }; val sounds = remember(round) { p.audioTracks?.filter { it.id != -1 }.orEmpty() }
        var late by remember { mutableLongStateOf(p.spuDelay) }
        val since = remember { Remote.keys }
        val inside = stringResource(R.string.sub_inside)
        fun off() { picked = true; mine = null; p.setSpuTrack(-1); round++ }
        fun delay(by: Long) { late += by; p.setSpuDelay(late) }
        Column(modifier.width(400.dp).fillMaxHeight().background(Color(0xF2121A24)).padding(20.dp, 18.dp)) {
            androidx.compose.foundation.lazy.LazyColumn(Modifier.focusGroup(), verticalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(4.dp)) {
                if (onlyAudio) {
                    item { Text(stringResource(R.string.audio), color = Ring, style = MaterialTheme.typography.titleLarge) }
                    if (sounds.isEmpty()) item { Text(stringResource(R.string.audio_none), color = Dim) }
                    items(sounds.size) { i -> val t = sounds[i]; SideLine(t.name, sound == t.id, Modifier.startHere(sound == t.id || (i == 0 && sounds.none { it.id == sound }), since)) { p.setAudioTrack(t.id); round++ } }
                    return@LazyColumn
                }
                item { Text(stringResource(R.string.subtitles), color = Ring, style = MaterialTheme.typography.titleLarge) }
                item { SideLine(stringResource(R.string.sub_off), spu == -1, Modifier.startHere(spu == -1, since)) { off() } }
                items(texts.size) { i -> val t = texts[i]; SideLine(t.name, spu == t.id, Modifier.startHere(spu == t.id, since)) { picked = true; mine = null; p.setSpuTrack(t.id); round++ } }
                items(subs.size) { i -> val s = subs[i]; SideLine(Languages.name(s.lang) + " · " + s.source.ifEmpty { inside }, false, sub = s.name) { use(s); round++ } }
                item { Text(stringResource(R.string.sp_delay, String.format(Locale.ROOT, "%+.1f", late / 1_000_000.0)), Modifier.padding(top = 8.dp), color = Dim) }
                item { SideLine(stringResource(R.string.sub_earlier), false) { delay(-500_000) } }
                item { SideLine(stringResource(R.string.sub_later), false) { delay(500_000) } }
                item { SideLine(stringResource(R.string.sub_look), false) { look() } }
                if (sounds.isNotEmpty()) item { Text(stringResource(R.string.audio), Modifier.padding(top = 12.dp), color = Ring, style = MaterialTheme.typography.titleLarge) }
                items(sounds.size) { i -> val t = sounds[i]; SideLine(t.name, sound == t.id) { p.setAudioTrack(t.id); round++ } }
            }
        }
    }

    @Composable
    private fun Look(close: () -> Unit) {
        var size by remember { mutableIntStateOf(choices.size) }
        var color by remember { mutableIntStateOf(choices.color) }
        var box by remember { mutableStateOf(choices.box) }
        AlertDialog({ close() }, title = { Text(stringResource(R.string.subtitles)) },
            text = { Column(Modifier.verticalScroll(rememberScrollState())) { SubtitleLook(size, color, box, { size = it }, { color = it }, { box = it }) } },
            confirmButton = { TextButton({ close(); again { choices.size = size; choices.color = color; choices.box = box } }) { Text(stringResource(R.string.ok)) } },
            dismissButton = { TextButton({ close() }) { Text(stringResource(R.string.cancel)) } })
    }

    @Composable
    private fun Pick(t: String, on: Boolean, go: () -> Unit) = DropdownMenuItem({ Text(t, maxLines = 2) }, go, trailingIcon = if (on) ({ Icon(Icons.Default.Check, null) }) else null)

    private fun jump(s: Int) { val p = player ?: return; if (length > 0) DebugLog.write("player", "jump of $s s at ${time / 1000} s"); if (length > 0) p.time = (p.time + s * 1000L).coerceIn(0, length - 1000) }

    private fun speed() = String.format(Locale.ROOT, "%.1f MB/s", stats.speed / 1048576.0) + " · " + getString(R.string.peers, stats.peers)

    private fun clock(ms: Long): String { val s = ms / 1000; return if (s >= 3600) "%d:%02d:%02d".format(Locale.ROOT, s / 3600, s / 60 % 60, s % 60) else "%d:%02d".format(Locale.ROOT, s / 60, s % 60) }

}
