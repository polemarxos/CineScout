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
        val p = MediaPlayer(v)
        Media(v, Uri.fromFile(f)).let { p.media = it; it.release() }
        p.play()
        val until = System.currentTimeMillis() + 30_000
        var best = 0L
        while (best < 1000 && System.currentTimeMillis() < until) { best = maxOf(best, p.time); Thread.sleep(50) }
        p.stop(); p.release(); v.release()
        assertTrue("reached $best ms", best >= 1000)
    }

    @Test fun appOpens() {
        ActivityScenario.launch(MainActivity::class.java).use { s ->
            Thread.sleep(4000)
            s.onActivity { assertFalse(it.isFinishing) }
        }
    }
}
