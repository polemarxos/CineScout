package com.polemarxos.cinescout

import android.net.Uri
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.runBlocking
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
