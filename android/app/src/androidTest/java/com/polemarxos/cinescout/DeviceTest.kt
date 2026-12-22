package com.polemarxos.cinescout

import android.net.Uri
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.videolan.libvlc.LibVLC
import org.videolan.libvlc.Media
import org.videolan.libvlc.MediaPlayer
import java.io.File

/** Runs on a real Android system: things that a computer can't tell. */
@RunWith(AndroidJUnit4::class)
class DeviceTest {
    private val app = InstrumentationRegistry.getInstrumentation().targetContext

    @Test fun engineRunsOnAndroid() = runBlocking {
        NetEngine.setUp(app)
        NetEngine.use("")
        assertTrue(NetEngine.up())
        try { NetEngine.open(Target(data = byteArrayOf(1, 2, 3)), 0, 0); fail() } catch (e: NetException) { assertEquals("torrent", e.code) }
        val seen = NetEngine.check()
        assertTrue(seen, Regex("\\S+ \\(..\\)").matches(seen))
        // a tunnel to nowhere starts, but lets nothing out
        val k = java.util.Base64.getEncoder().encodeToString(ByteArray(32) { 7 })
        NetEngine.use("[Interface]\nPrivateKey = $k\nAddress = 10.0.0.2/32\nDNS = 1.1.1.1\n[Peer]\nPublicKey = $k\nAllowedIPs = 0.0.0.0/0\nEndpoint = 127.0.0.1:9")
        assertFalse(NetEngine.up())
        try { NetEngine.check(); fail("left outside the tunnel") } catch (_: java.io.IOException) { }
        NetEngine.use("")
    }

    /** The real way of a download: the engine writes into Download/CineScout, the app names it and saves the subtitles. */
    @Test fun downloadsAreKept() = runBlocking {
        if (android.os.Build.VERSION.SDK_INT < 30) InstrumentationRegistry.getInstrumentation().uiAutomation.grantRuntimePermission(app.packageName, android.Manifest.permission.WRITE_EXTERNAL_STORAGE)
        val video = ByteArray(3_000_000).also { java.util.Random(5).nextBytes(it) }
        val piece = 262144
        val sha = java.security.MessageDigest.getInstance("SHA-1")
        val hashes = (video.indices step piece).map { sha.digest(video.copyOfRange(it, minOf(it + piece, video.size))) }.reduce { x, y -> x + y }
        val server = java.net.ServerSocket(0, 50, java.net.InetAddress.getByName("127.0.0.1"))
        kotlin.concurrent.thread(isDaemon = true) {
            while (true) {
                val c = try { server.accept() } catch (_: java.io.IOException) { return@thread }
                kotlin.concurrent.thread(isDaemon = true) {
                    try {
                        val r = c.getInputStream().bufferedReader(); var range = 0 to video.size - 1
                        while (true) {
                            val l = r.readLine() ?: break
                            Regex("(?i)range: bytes=(\\d+)-(\\d*)").find(l)?.let { m -> range = m.groupValues[1].toInt() to (m.groupValues[2].toIntOrNull() ?: (video.size - 1)) }
                            if (l.isEmpty()) break
                        }
                        c.getOutputStream().apply {
                            write("HTTP/1.1 206 Partial Content\r\nContent-Length: ${range.second - range.first + 1}\r\nContent-Range: bytes ${range.first}-${range.second}/${video.size}\r\nConnection: close\r\n\r\n".toByteArray())
                            write(video, range.first, range.second - range.first + 1); flush()
                        }
                    } catch (_: java.io.IOException) { }
                    c.close()
                }
            }
        }
        val seed = "http://127.0.0.1:${server.localPort}/film.mkv"
        val torrent = "d4:infod6:lengthi${video.size}e4:name8:film.mkv12:piece lengthi${piece}e6:pieces${hashes.size}:".toByteArray() + hashes + "e8:url-list${seed.length}:${seed}e".toByteArray()
        NetEngine.setUp(app); NetEngine.use("")
        Downloads.setUp(app)
        withContext(Dispatchers.Main) {
            Downloads.items.toList().forEach { Downloads.remove(it, true) }
            val d = Downloads.add(MediaItem("Metropolis", year = 1927, imdb = "tt0017136"), "Metropolis.1927.1080p", Target(data = torrent))
            var end = d
            for (i in 1..120) {
                delay(500)
                end = Downloads.items.first { it.id == d.id }
                if (end.state == Load.FAILED || (end.state == Load.DONE && end.tries >= 6)) break
            }
            android.util.Log.i("CineScoutTest", end.toString())
            assertEquals(end.toString(), Load.DONE, end.state)
            val f = File(end.file)
            assertTrue(end.file, f.path.contains("/Download/CineScout/Metropolis (1927)") && f.readBytes().contentEquals(video))
            assertFalse(File(end.folder, ".cinescout-${end.id}").exists())
            assertTrue(end.toString(), end.subs.isNotEmpty() && end.subs.all { File(it).readText().contains("-->") })
            Downloads.remove(end, true)
            delay(1500)
            assertFalse(f.exists())
        }
        server.close()
    }

    @Test fun playerPlays() {
        val f = File(app.cacheDir, "sample.mp4")
        InstrumentationRegistry.getInstrumentation().context.assets.open("sample.mp4").use { i -> f.outputStream().use { i.copyTo(it) } }
        val v = LibVLC(app, arrayListOf("--no-audio", "--vout=none"))
        val seen = ArrayList<String>()
        // A slow emulator can skip from under a second straight to the end, so the end itself is what counts.
        repeat(3) {
            val p = MediaPlayer(v)
            val ended = java.util.concurrent.CountDownLatch(1)
            var best = 0L; var error = false
            p.setEventListener { e ->
                when (e.type) {
                    MediaPlayer.Event.TimeChanged -> best = maxOf(best, e.timeChanged)
                    MediaPlayer.Event.EndReached -> ended.countDown()
                    MediaPlayer.Event.EncounteredError -> { error = true; ended.countDown() }
                }
            }
            Media(v, Uri.fromFile(f)).let { m -> p.media = m; m.release() }
            p.play()
            val end = ended.await(40, java.util.concurrent.TimeUnit.SECONDS)
            seen += "end=$end error=$error time=$best"
            p.setEventListener(null); p.stop(); p.release()
            android.util.Log.i("CineScoutTest", seen.last())
            assertTrue(seen.toString(), end && !error && best > 0)
        }
        v.release()
    }

    @Test fun appOpens() {
        ActivityScenario.launch(MainActivity::class.java).use { s ->
            Thread.sleep(4000)
            s.onActivity { assertFalse(it.isFinishing) }
        }
    }
}
