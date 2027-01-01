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

    /** Android takes the new version straight from the network and asks the person; nothing is left behind when it is wrong. */
    @Test fun updateIsHandedOver() {
        val pi = app.packageManager.packageInstaller
        val apk = File(app.applicationInfo.sourceDir)
        val sum = java.security.MessageDigest.getInstance("SHA-256").let { m -> apk.inputStream().use { i -> val b = ByteArray(65536); while (true) { val n = i.read(b); if (n < 0) break; m.update(b, 0, n) } }; m.digest().joinToString("") { "%02x".format(it) } }
        try { Updater.give(app, apk.inputStream(), apk.length(), "0".repeat(64), "9.9.9", true, { }); fail() } catch (e: java.io.IOException) { assertEquals("SHA-256", e.message) }
        fun none() { for (i in 1..20) { if (pi.mySessions.isEmpty()) return; Thread.sleep(500) }; fail("a session is left") } // Android takes a moment
        none()
        assertFalse(Updater.give(app, apk.inputStream(), apk.length(), sum, "9.9.9", false, { }) { false })
        none()
        assertTrue(Updater.give(app, apk.inputStream(), apk.length(), sum, "9.9.9", true, { }))
        fun said() = File(File(DebugLog.engineFile()).parentFile, "cinescout.log").let { it.exists() && "Android says -1" in it.readText() }
        for (i in 1..60) { if (said()) break; Thread.sleep(500) }
        assertTrue(said())
        Updater.tidy(app)
        none()
    }

    /** The real way of a download: the engine writes into Download/CineScout, the app names it and saves the subtitles. */
    @Test fun downloadsAreKept() = runBlocking {
        if (android.os.Build.VERSION.SDK_INT == 29) InstrumentationRegistry.getInstrumentation().uiAutomation.executeShellCommand("pm grant ${app.packageName} ${android.Manifest.permission.WRITE_EXTERNAL_STORAGE}").use { android.os.ParcelFileDescriptor.AutoCloseInputStream(it).readBytes() }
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
            if (end.subs.isEmpty()) end = end.copy(detail = File(app.filesDir, "logs").listFiles().orEmpty().flatMap { it.readLines() }.filter { "subtitles" in it || "[http]" in it }.takeLast(8).joinToString("\n"))
            assertEquals(end.toString(), Load.DONE, end.state)
            val f = File(end.file)
            assertTrue(end.file, f.path.contains((if (Downloads.own) "/Videos" else "/Download/CineScout") + "/Metropolis (1927)") && f.readBytes().contentEquals(video))
            assertFalse(File(end.folder, ".cinescout-${end.id}").exists())
            assertTrue(end.toString(), end.subs.isNotEmpty() && end.subs.all { File(it).readText().contains("-->") })
            Downloads.remove(end, true)
            delay(1500)
            assertFalse(f.exists())
        }
        server.close()
    }

    /** Nobody answers the call here, so the phone knocks on every address of the home, straight over its own network. */
    @Test fun findsTheComputerByKnocking() = runBlocking {
        Lan.setUp(app)
        assertTrue(Lan.home())
        val key = "0".repeat(62) + "ff"
        val server = java.net.ServerSocket(9797)
        kotlin.concurrent.thread(isDaemon = true) {
            while (true) {
                val c = try { server.accept() } catch (_: java.io.IOException) { return@thread }
                kotlin.concurrent.thread(isDaemon = true) {
                    try {
                        c.soTimeout = 3000
                        val i = c.getInputStream(); val b = ByteArray(4000); var t = ""
                        while (!t.contains("\"}")) { val n = i.read(b); if (n < 0) break; t += String(b, 0, n) }
                        val x = Regex("\"x\":\"(\\w+)\"").find(t)?.groupValues?.get(1)
                        if (x != null) {
                            val a = """{"cinescout":"here","name":"PC","server":9696,"sync":9797,"proof":"${Finder.proof(key, "$x|9696|9797")}"}"""
                            c.getOutputStream().apply { write("HTTP/1.1 200 OK\r\nContent-Length: ${a.length}\r\nConnection: close\r\n\r\n$a".toByteArray()); flush() }
                        }
                    } catch (_: java.io.IOException) { }
                    c.close()
                }
            }
        }
        val began = System.currentTimeMillis()
        val l = Finder.find(key)
        android.util.Log.i("CineScoutTest", "found $l in ${System.currentTimeMillis() - began} ms")
        server.close()
        assertTrue(l.toString(), l.isNotEmpty() && l.all { it.trusted && it.server == 9696 && it.sync == 9797 })
    }

    /** The debug log can be made ready for sharing, with Android's own notes, and has no keys. */
    @Test fun logIsShared() = runBlocking {
        DebugLog.setUp(app); DebugLog.on = true
        DebugLog.write("test", "url?apikey=topsecret99")
        android.util.Log.i("CineScoutTest", "url?apikey=topsecret99")
        DebugLog.share(app, "test")
        java.util.zip.ZipFile(File(app.cacheDir, "downloads/CineScout-phone-log.zip")).use { z ->
            val all = z.entries().toList().associate { it.name to z.getInputStream(it).bufferedReader().readText() }
            assertTrue(all.keys.toString(), all.keys.containsAll(listOf("about.txt", "cinescout.log", "android.txt")))
            assertTrue(all["android.txt"]!!.contains("CineScoutTest"))
            assertFalse(all.values.any { it.contains("topsecret99") })
        }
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

    /** The whole player: plays a kept file, starts again with another look of the subtitles, remembers the place. */
    @Test fun playerRemembers() {
        val f = File(app.cacheDir, "long.mp4")
        InstrumentationRegistry.getInstrumentation().context.assets.open("sample.mp4").use { i -> f.outputStream().use { i.copyTo(it) } }
        val sub = File(app.cacheDir, "long.el.srt").apply { writeText("\uFEFF1\n00:00:00,000 --> 00:00:09,000\nΓεια σου\n") }
        Library.setUp(app)
        val seen = MediaItem("Seen to the end", year = 2001)
        PlayRequest.next = PlayRequest(seen, Release("", 0, "", "Seen", 0, 0, 0), null, f.path, listOf(sub.path), MediaItem("The next one", series = true, season = 1, episode = 2))
        fun wait(what: String, ok: () -> Boolean) { for (i in 1..160) { if (ok()) return; Thread.sleep(250) }; fail(what) }
        ActivityScenario.launch<PlayerActivity>(android.content.Intent(app, PlayerActivity::class.java)).use { s ->
            var t = 0L
            wait("does not play") { s.onActivity { t = it.time }; t > 500 }
            s.onActivity { it.again { Choices(app).size = 3; Choices(app).color = 1; Choices(app).box = true } }
            Thread.sleep(1500)
            wait("does not go on") { var gone = false; try { s.onActivity { t = it.time; gone = it.isFinishing } } catch (_: IllegalStateException) { gone = true }; gone || t > 1500 }
            wait("does not end") { var done = false; try { s.onActivity { done = it.ended } } catch (_: IllegalStateException) { done = true }; done }
            try { s.onActivity { it.finish() } } catch (_: IllegalStateException) { } // it would wait for an answer about the next episode
            wait("not remembered") { Library.watched(seen.key) }
        }
        Choices(app).apply { size = 1; color = 0; box = false }
        android.util.Log.i("CineScoutTest", "after the end: " + Library.latest())
        assertEquals("The next one", Library.latest().first().item.title)
        Library.forget(Library.latest().first().item)
    }

    /** The keys of a remote control in a video of 200 seconds. */
    @Test fun remoteInThePlayer() {
        val ins = InstrumentationRegistry.getInstrumentation()
        val f = File(app.cacheDir, "keys.mp4")
        ins.context.assets.open("keys.mp4").use { i -> f.outputStream().use { i.copyTo(it) } }
        val sub = File(app.cacheDir, "keys.el.srt").apply { writeText("\uFEFF1\n00:00:00,000 --> 00:03:00,000\nΓεια σου\n") }
        Library.setUp(app)
        val show = MediaItem("An example", series = true, season = 1, episode = 1)
        PlayRequest.then = null
        PlayRequest.next = PlayRequest(show, Release("", 0, "", "An.Example.S01.1080p", 0, 0, 0), null, f.path, listOf(sub.path), show.copy(episode = 2))
        fun key(k: Int, held: Int = 0) {
            val t = android.os.SystemClock.uptimeMillis()
            ins.sendKeySync(android.view.KeyEvent(t, t, 0, k, 0))
            for (n in 1..held) { Thread.sleep(230); ins.sendKeySync(android.view.KeyEvent(t, android.os.SystemClock.uptimeMillis(), 0, k, n)) }
            ins.sendKeySync(android.view.KeyEvent(t, android.os.SystemClock.uptimeMillis(), 1, k, 0)); Thread.sleep(150)
        }
        fun picture(name: String) { Thread.sleep(400); ins.uiAutomation.takeScreenshot()?.let { b -> File(app.getExternalFilesDir(null), "$name.png").outputStream().use { b.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, it) } } }
        android.os.ParcelFileDescriptor.AutoCloseInputStream(ins.uiAutomation.executeShellCommand("settings put secure immersive_mode_confirmations confirmed")).use { it.readBytes() }
        ActivityScenario.launch<PlayerActivity>(android.content.Intent(app, PlayerActivity::class.java)).use { s ->
            fun <T> get(what: (PlayerActivity) -> T): T { var x: T? = null; s.onActivity { x = what(it) }; return x!! }
            fun wait(what: String, ok: () -> Boolean) { for (i in 1..120) { if (ok()) return; Thread.sleep(250) }; picture("failed"); fail(what + ", at " + get { it.time }) }
            wait("does not play") { get { it.time } > 500 }
            // A window of the system over the video, like its hint about the full screen, would get the keys.
            fun shell(c: String) = android.os.ParcelFileDescriptor.AutoCloseInputStream(ins.uiAutomation.executeShellCommand(c)).use { String(it.readBytes()) }
            for (i in 1..20) { if (get { it.hasWindowFocus() }) break; if (i == 8) shell("input keyevent 111"); if (i == 14) shell("input tap 5 5"); Thread.sleep(500) }
            if (!get { it.hasWindowFocus() }) fail("another window has the keys: " + shell("dumpsys window").lines().filter { "mCurrentFocus" in it || "mFocusedApp" in it }.joinToString())
            Thread.sleep(5500) // the bar goes away
            assertFalse(get { it.shown })
            // The question about a fake: the keys go to its buttons and not to the video.
            s.onActivity { it.doubt = "It lasts 24 min, and the movie 120 min." }; picture("tv-fake")
            val asked = get { it.time }
            // On a TV a button has the focus from the start. On a phone one touches it.
            if (Remote.on(app)) { Thread.sleep(800); key(22); key(23) } else s.onActivity { it.answer(true) }
            wait("the question stays") { get { it.doubt }.isEmpty() }
            assertTrue("the keys went to the video", get { it.time } < asked + 8000); assertTrue("An.Example.S01.1080p" in Fakes.trusted)
            Thread.sleep(5500)
            // three short presses are one jump of half a minute
            val before = get { it.time }
            key(22); key(22); key(22); picture("tv-jump")
            Thread.sleep(2500)
            get { it.time }.let { assertTrue("three presses: from $before to $it", it in before + 29_000..before + 45_000) }
            // held down the steps grow: far more than 10 s, and only one jump at the end
            Thread.sleep(5500)
            val from = get { it.time }
            key(21, 7)
            wait("held to the left from $from") { get { it.time } < from - 25_000 }
            Thread.sleep(5000)
            if (Remote.on(app)) {
                key(20); wait("no list") { get { it.side } }; picture("tv-list")
                key(20); key(20); key(4); wait("the list stays") { !get { it.side } }
                assertFalse(get { it.isFinishing })
            }
            // OK stops and shows the bar, OK again goes on; Back takes the bar away and not the video
            key(23); wait("does not stop") { !get { it.playing } }; assertTrue(get { it.shown }); picture("tv-bar")
            key(23); wait("does not go on") { get { it.playing } }
            key(4); wait("the bar stays") { !get { it.shown } }; assertFalse(get { it.isFinishing })
            if (Remote.on(app)) {
                // the button for the audio: only the two audio tracks of the video, and OK takes the other one
                val was = get { it.playerForTest()!!.audioTrack }
                key(23); wait("does not stop") { !get { it.playing } }; Thread.sleep(500)
                key(22); key(22); picture("tv-audio-button"); key(23)
                wait("no list of the audio") { get { it.side && it.onlyAudio } }; Thread.sleep(500); picture("tv-audio")
                key(20); key(23); wait("the audio stays") { get { it.playerForTest()!!.audioTrack } != was }; picture("tv-audio-other")
                key(4); wait("the audio list stays") { !get { it.side } }
                key(20); wait("no full list") { get { it.side && !it.onlyAudio } }
                key(4); wait("the list stays") { !get { it.side } }
                key(23); wait("does not go on") { get { it.playing } }
                if (get { it.shown }) { key(4); wait("the bar stays") { !get { it.shown } } }
            }
            // near the end
            s.onActivity { it.playerForTest()!!.time = 191_000 }
            wait("no offer") { get { it.nextUp } }; Thread.sleep(700); picture("tv-next")
            key(23)
            wait("does not close") { PlayRequest.then != null }
        }
        assertEquals(2, PlayRequest.then!!.following!!.episode); PlayRequest.then = null
        for (i in 1..40) { if (Library.watched(show.key)) break; Thread.sleep(250) }
        assertTrue(Library.watched(show.key))
        Library.latest().forEach { Library.forget(it.item) }
    }

    /** The search ends without trouble where there is no TV. The program windows/tests/cast/fake_tv.py on the computer plays the TV; its report tells whether the video was offered to it. */
    @Test fun castsToATv() {
        NetEngine.setUp(app)
        android.util.Log.i("CineScoutTest", "TVs: " + runBlocking { NetEngine.tvs() })
        val f = File(app.cacheDir, "cast.mp4")
        InstrumentationRegistry.getInstrumentation().context.assets.open("sample.mp4").use { i -> f.outputStream().use { i.copyTo(it) } }
        PlayRequest.next = PlayRequest(MediaItem("Cast"), Release("", 0, "", "Cast", 0, 0, 0), null, f.path)
        ActivityScenario.launch<PlayerActivity>(android.content.Intent(app, PlayerActivity::class.java)).use { s ->
            var t = 0L
            for (i in 1..120) { s.onActivity { t = it.time }; if (t > 300) break; Thread.sleep(250) }
            s.onActivity { it.castTo(Tv("Test", "10.0.2.2", 8009)) }
            Thread.sleep(12_000)
            try { s.onActivity { it.finish() } } catch (_: IllegalStateException) { }
        }
    }

    @Test fun newEpisodesAreChecked() = runBlocking {
        Library.setUp(app)
        File(app.filesDir, "list.json").writeText("""[{"t":"The Simpsons","y":1989,"s":true,"i":"tt0096697"}]""")
        assertTrue(EpisodeWorker.check(app).isEmpty()) // the first time nothing is told
        val told = app.getSharedPreferences("told", 0); val k = "tt0096697|true"
        assertTrue(told.getString(k, "")!!.isNotEmpty())
        told.edit().putString(k, "1|1").commit()
        val news = EpisodeWorker.check(app)
        android.util.Log.i("CineScoutTest", "news: $news")
        assertEquals(1, news.size)
        File(app.filesDir, "list.json").delete(); told.edit().clear().commit(); Unit
    }

    @Test fun appOpens() {
        ActivityScenario.launch(MainActivity::class.java).use { s ->
            Thread.sleep(4000)
            s.onActivity { assertFalse(it.isFinishing) }
        }
    }
}
