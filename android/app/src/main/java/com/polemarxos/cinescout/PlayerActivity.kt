package com.polemarxos.cinescout

import android.content.pm.ActivityInfo
import android.net.Uri
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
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

class PlayRequest(val item: MediaItem, val release: Release, val target: Target?, val file: String = "", val subs: List<String> = emptyList()) {
    companion object { var next: PlayRequest? = null }
}

/** Watch while it downloads. Everything is removed when the player closes. */
class PlayerActivity : ComponentActivity() {
    private lateinit var req: PlayRequest
    private var vlc: LibVLC? = null
    private var player by mutableStateOf<MediaPlayer?>(null)
    private var time by mutableLongStateOf(0)
    private var length by mutableLongStateOf(0)
    private var playing by mutableStateOf(false)
    private var stats by mutableStateOf(Triple(0, 0, 0))
    private var name by mutableStateOf("")
    private var error by mutableStateOf<String?>(null)
    private var subs by mutableStateOf<List<Subtitle>>(emptyList())
    private var engineId = ""
    private val prefs by lazy { getSharedPreferences("positions", 0) }
    private val folder by lazy { File(cacheDir, "stream") }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        val r = PlayRequest.next
        if (r == null) { finish(); return }
        PlayRequest.next = null
        req = r
        requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.getInsetsController(window, window.decorView).apply {
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(WindowInsetsCompat.Type.systemBars())
        }
        setContent { AppTheme { Screen() } }
        lifecycleScope.launch { run() }
        lifecycleScope.launch {
            while (true) {
                delay(1000)
                if (req.target != null) try { if (name.isNotEmpty() || time <= 0) stats = NetEngine.stats() } catch (_: IOException) { }
            }
        }
    }

    private suspend fun run() {
        val found = lifecycleScope.async { try { Catalog.subtitles(req.item, req.release.title) } catch (e: CancellationException) { throw e } catch (_: Exception) { emptyList() } }
        try {
            val t = req.target
            val (url, file) = if (t == null) Uri.fromFile(File(req.file)).toString() to File(req.file).name else NetEngine.open(t, req.item.season, req.item.episode)
            engineId = if (t == null) "" else NetEngine.watching
            name = file
            val v = LibVLC(this, arrayListOf("--network-caching=2500", "--subsdec-encoding=UTF-8"))
            vlc = v
            val p = MediaPlayer(v)
            p.setEventListener { e ->
                when (e.type) {
                    MediaPlayer.Event.TimeChanged -> time = e.timeChanged
                    MediaPlayer.Event.LengthChanged -> length = e.lengthChanged
                    MediaPlayer.Event.Playing -> playing = true
                    MediaPlayer.Event.Paused, MediaPlayer.Event.Stopped -> playing = false
                    MediaPlayer.Event.EndReached -> {
                        // A broken connection also looks like the end, so the position tells which one it is.
                        if (req.target != null && length > 0 && time < length * 0.9) error = getString(R.string.play_cut) else { time = length; finish() }
                    }
                    MediaPlayer.Event.EncounteredError -> error = getString(R.string.play_bad)
                }
            }
            val m = Media(v, Uri.parse(url))
            m.setHWDecoderEnabled(true, false)
            if (t == null) m.addOption(":no-sub-autodetect-file")
            val start = prefs.getInt(req.item.key, 0)
            if (start > 60) m.addOption(":start-time=${start - 5}")
            p.media = m; m.release()
            player = p // the video view attaches itself and starts it
            val auto = prefs.getBoolean("auto", true)
            // The last one is the one that shows: Greek when there is one.
            val own = req.subs.map(::File).filter { it.exists() }.sortedBy { it.name.endsWith(".el.srt") }
            own.forEach { p.addSlave(IMedia.Slave.Type.Subtitle, Uri.fromFile(it), auto) }
            subs = found.await()
            if (own.isEmpty() && subs.isNotEmpty() && prefs.getBoolean("auto", true)) use(subs[0])
        } catch (e: CancellationException) { throw e } catch (e: NetException) {
            error = netText(this, e)
        } catch (e: Exception) { error = e.message ?: e.javaClass.simpleName }
    }

    private fun use(s: Subtitle) {
        lifecycleScope.launch {
            try {
                val f = Catalog.download(s, File(folder, "subs"))
                player?.addSlave(IMedia.Slave.Type.Subtitle, Uri.fromFile(f), true)
            } catch (_: IOException) { }
        }
    }

    private fun useFile(u: Uri) {
        lifecycleScope.launch {
            try {
                val f = withContext(Dispatchers.IO) {
                    File(folder, "subs").mkdirs()
                    val t = ListParser.decode(contentResolver.openInputStream(u)!!.use { it.readBytes() })
                    File(folder, "subs/own-${System.nanoTime()}.srt").apply { writeText("\uFEFF" + t) }
                }
                player?.addSlave(IMedia.Slave.Type.Subtitle, Uri.fromFile(f), true)
            } catch (_: IOException) { }
        }
    }

    override fun onStop() { super.onStop(); player?.pause() }

    override fun onDestroy() {
        super.onDestroy()
        if (!::req.isInitialized) return
        if (length > 0 && time > 0) prefs.edit().apply { if (time > length * 0.94) putBoolean("w:" + req.item.key, true); if (time > length * 0.94 || time < 60_000) remove(req.item.key) else putInt(req.item.key, (time / 1000).toInt()) }.apply()
        val p = player; val v = vlc; val id = engineId
        p?.setEventListener(null); p?.detachViews()
        thread { p?.stop(); p?.release(); v?.release(); if (id.isNotEmpty()) NetEngine.stopWatching(id) }
    }

    @Composable
    private fun Screen() {
        var shown by remember { mutableStateOf(true) }
        var subMenu by remember { mutableStateOf(false) }
        var audioMenu by remember { mutableStateOf(false) }
        var drag by remember { mutableStateOf<Float?>(null) }
        var touched by remember { mutableLongStateOf(0) }
        val p = player
        val file = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { if (it != null) useFile(it) }
        LaunchedEffect(shown, touched, playing, subMenu, audioMenu) { if (shown && playing && !subMenu && !audioMenu) { delay(4000); shown = false } }
        Box(Modifier.fillMaxSize().background(Color.Black).pointerInput(Unit) {
            detectTapGestures(onTap = { shown = !shown }, onDoubleTap = { o -> jump(if (o.x > size.width / 2) 10 else -10) })
        }) {
            if (p != null) AndroidView({ c -> VLCVideoLayout(c).also { p.attachViews(it, null, true, false); p.play() } }, Modifier.fillMaxSize())
            if (error != null || time <= 0) Column(Modifier.align(Alignment.Center).padding(40.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                if (error == null) CircularProgressIndicator()
                Text(error ?: stringResource(if (name.isEmpty()) R.string.play_looking else R.string.play_filling), Modifier.padding(top = 18.dp), color = Color.White, textAlign = TextAlign.Center)
                if (error == null && req.target != null) Text(speed(), color = Color.LightGray)
            }
            if (shown || time <= 0) {
                Row(Modifier.align(Alignment.TopStart).fillMaxWidth().background(Color(0x99000000)).displayCutoutPadding().padding(8.dp, 4.dp), verticalAlignment = Alignment.CenterVertically) {
                    IconButton({ finish() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back), tint = Color.White) }
                    Text(req.item.display, Modifier.weight(1f), color = Color.White, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (req.target != null) Text(speed() + if (stats.third > 0) " · ${stats.third}%" else "", color = Color.LightGray, style = MaterialTheme.typography.bodySmall)
                }
                if (p != null) Column(Modifier.align(Alignment.BottomStart).fillMaxWidth().background(Color(0x99000000)).displayCutoutPadding().padding(16.dp, 0.dp, 16.dp, 6.dp)) {
                    Slider(drag ?: if (length > 0) (time.toFloat() / length).coerceIn(0f, 1f) else 0f, { drag = it; touched++ }, enabled = length > 0,
                        onValueChangeFinished = { drag?.let { p.time = (it * length).toLong() }; drag = null })
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        IconButton({ jump(-10); touched++ }) { Icon(Icons.Default.Replay10, stringResource(R.string.play_back), tint = Color.White) }
                        IconButton({ if (playing) p.pause() else p.play(); touched++ }) { Icon(if (playing) Icons.Default.Pause else Icons.Default.PlayArrow, stringResource(if (playing) R.string.pause else R.string.watch), tint = Color.White) }
                        IconButton({ jump(10); touched++ }) { Icon(Icons.Default.Forward10, stringResource(R.string.play_forward), tint = Color.White) }
                        Text(clock(drag?.let { (it * length).toLong() } ?: time) + " / " + clock(length), Modifier.weight(1f).padding(start = 8.dp), color = Color.White)
                        Box {
                            IconButton({ audioMenu = true }) { Icon(Icons.Default.Audiotrack, stringResource(R.string.audio), tint = Color.White) }
                            DropdownMenu(audioMenu, { audioMenu = false }) {
                                p.audioTracks?.forEach { t -> Pick(t.name, p.audioTrack == t.id) { audioMenu = false; p.setAudioTrack(t.id) } }
                            }
                        }
                        Box {
                            IconButton({ subMenu = true }) { Icon(Icons.Default.Subtitles, stringResource(R.string.subtitles), tint = Color.White) }
                            DropdownMenu(subMenu, { subMenu = false }) {
                                Pick(stringResource(R.string.sub_off), p.spuTrack == -1) { subMenu = false; p.setSpuTrack(-1) }
                                p.spuTracks?.filter { it.id != -1 }?.forEach { t -> Pick(t.name, p.spuTrack == t.id) { subMenu = false; p.setSpuTrack(t.id) } }
                                Pick(stringResource(R.string.sub_file), false) { subMenu = false; file.launch(arrayOf("*/*")) }
                                Pick(stringResource(R.string.sub_earlier), false) { p.setSpuDelay(p.spuDelay - 500_000) }
                                Pick(stringResource(R.string.sub_later), false) { p.setSpuDelay(p.spuDelay + 500_000) }
                                subs.forEach { s -> Pick((if (s.lang == "ell") "ΕΛ  " else "EN  ") + s.name, false) { subMenu = false; use(s) } }
                            }
                        }
                    }
                }
            }
        }
    }

    @Composable
    private fun Pick(t: String, on: Boolean, go: () -> Unit) = DropdownMenuItem({ Text(t, maxLines = 2) }, go, trailingIcon = if (on) ({ Icon(Icons.Default.Check, null) }) else null)

    private fun jump(s: Int) { val p = player ?: return; if (length > 0) p.time = (p.time + s * 1000L).coerceIn(0, length - 1000) }

    private fun speed() = String.format(Locale.ROOT, "%.1f MB/s", stats.first / 1048576.0) + " · " + getString(R.string.peers, stats.second)

    private fun clock(ms: Long): String { val s = ms / 1000; return if (s >= 3600) "%d:%02d:%02d".format(Locale.ROOT, s / 3600, s / 60 % 60, s % 60) else "%d:%02d".format(Locale.ROOT, s / 60, s % 60) }

}
