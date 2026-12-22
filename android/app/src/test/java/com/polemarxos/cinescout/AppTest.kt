package com.polemarxos.cinescout

import android.app.Application
import android.graphics.Bitmap
import android.graphics.Canvas
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.test.ext.junit.runners.AndroidJUnit4
import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File
import java.net.InetAddress
import java.net.ServerSocket
import java.net.URLDecoder
import kotlin.concurrent.thread

@RunWith(AndroidJUnit4::class)
@Config(sdk = [35], qualifiers = "el-w411dp-h891dp-xxhdpi")
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class AppTest {
    @get:Rule val rule = createAndroidComposeRule<MainActivity>()
    private val dir = File(System.getProperty("fixtures")!!)

    /** The same files and the same expected answers as the Windows tests. */
    @Test fun listsParseLikeWindows() {
        val got = listOf("imdb.csv", "letterboxd.csv", "trakt.json", "list.txt").flatMap { f ->
            ListParser.parse(ListParser.decode(File(dir, f).readBytes())).map { "$f|${it.title}|${it.year}|${if (it.series) "S" else "M"}|${it.season}|${it.episode}|${it.imdb}" }
        }
        assertEquals(File(dir, "expected.txt").readLines().joinToString("\n"), got.joinToString("\n"))
    }

    @Test fun matchesLikeWindows() = File(dir, "matches.txt").readLines().forEach { l ->
        val p = l.split("|")
        assertEquals(l, p[0].toInt(), Matcher.score(MediaItem(p[1], "", p[2].toInt(), p[3] == "S", "", p[4].toInt(), p[5].toInt()), p[6]))
    }

    @Test fun pairingCode() {
        assertEquals(Server("http://192.168.1.10:9696", "a+b"), Server.fromCode("cinescout://pair?u=http%3A%2F%2F192.168.1.10%3A9696&k=a%2Bb"))
        assertNull(Server.fromCode("https://example.org/pair?u=x&k=y"))
        assertNull(Server.fromCode("cinescout://pair?u=file%3A%2F%2F%2Fx&k=y"))
    }

    @Test fun searchFallsBackAndResolvesMagnet() = runBlocking {
        val seen = ArrayList<String>()
        val s = ServerSocket(0, 10, InetAddress.getByName("127.0.0.1"))
        thread(isDaemon = true) {
            while (!s.isClosed) {
                val c = try { s.accept() } catch (_: java.io.IOException) { break }
                val head = ArrayList<String>(); val rd = c.getInputStream().bufferedReader()
                while (true) { val l = rd.readLine() ?: break; if (l.isEmpty()) break; head += l }
                val path = head[0].split(" ")[1]
                val q = path.substringAfter("?", "").split("&").firstOrNull { it.startsWith("query=") }?.substring(6)?.let { URLDecoder.decode(it, "UTF-8") }
                seen += q ?: path
                var body = "[]"; var status = "200 OK"
                if (head.none { it.equals("X-Api-Key: k", true) }) status = "401 Unauthorized"
                else if (path == "/dl") status = "301 Moved\r\nLocation: magnet:?xt=urn:btih:abc"
                else if (q == "Metropolis") body = """[{"guid":"g","indexerId":3,"title":"Metropolis.1927.1080p","size":2147483648,"seeders":7,"protocol":"torrent","magnetUrl":null,"downloadUrl":"http://127.0.0.1:${s.localPort}/dl"}]"""
                c.getOutputStream().apply { write("HTTP/1.1 $status\r\nContent-Length: ${body.length}\r\nConnection: close\r\n\r\n$body".toByteArray()); flush() }
                c.close()
            }
        }
        try {
            val url = "http://127.0.0.1:${s.localPort}"
            val r = Prowlarr(Server(url, "k")).search(MediaItem("Metropolis", year = 1927), 1080).single()
            assertEquals(2, r.match)
            assertEquals(listOf("Metropolis 1927", "Metropolis"), seen)
            assertEquals("magnet:?xt=urn:btih:abc", Prowlarr(Server(url, "k")).resolve(r).magnet)
            try { Prowlarr(Server(url, "x")).version(); fail() } catch (e: ProwlarrException) { assertEquals(401, e.code) }
        } finally { s.close() }
    }

    private fun shot(name: String) {
        rule.waitForIdle()
        val out = System.getProperty("shots").orEmpty(); if (out.isEmpty()) return
        val v = rule.activity.window.decorView
        val b = Bitmap.createBitmap(v.width, v.height, Bitmap.Config.ARGB_8888); v.draw(Canvas(b))
        File(out).mkdirs(); File(out, "$name.png").outputStream().use { b.compress(Bitmap.CompressFormat.PNG, 100, it) }
    }

    private fun demo(): AppModel {
        val m = AppModel(RuntimeEnvironment.getApplication() as Application)
        m.items.addAll(ListParser.parse("Metropolis (1927)\nNight of the Living Dead (1968)\nNosferatu (1922)\nThe General (1926)\nThe Lone Ranger S01E03\nSherlock, Jr. (1924)\nThe Twilight Zone S02\nΣτέλλα (1955)"))
        listOf(Status.FOUND, Status.FOUND, Status.SENT, Status.FOUND, Status.FOUND, Status.NOT_FOUND).forEachIndexed { i, s -> m.items[i] = m.items[i].copy(status = s) }
        m.server = Server("http://192.168.1.10:9696", "example"); m.link = Link.OK; m.linkText = m.text(R.string.connected, "3.2.1.5871", 5)
        fun r(t: String, gb: Double, s: Int, x: String, a: Int) = Release(t, 1, x, t, (gb * 1073741824).toLong(), s, a, infoUrl = "https://example.org")
        for (k in listOf(m.items[0])) m.results[k.key] = listOf(r("Metropolis.1927.RESTORED.1080p.BluRay.x264", 9.8, 84, "Indexer A", 37), r("Metropolis.1927.1080p.WEB-DL.H264", 5.1, 37, "Indexer B", 74),
            r("Metropolis.1927.2160p.UHD.BluRay.HEVC", 41.6, 22, "Indexer A", 111), r("Metropolis 1927 720p BluRay", 3.4, 61, "Indexer C", 148), r("Metropolis.1927.DVDRip.XviD", 1.4, 3, "Indexer B", 185))
            .map { it.copy(match = Matcher.score(k, it.title)) }.sortedByDescending { Matcher.rank(it, 1080) }
        return m
    }

    @Test fun screens() {
        val m = demo()
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        shot("list")
        rule.onNodeWithText("Metropolis").performClick(); shot("results")
        rule.activity.runOnUiThread { rule.activity.onBackPressedDispatcher.onBackPressed() }
        rule.onNodeWithText("The Lone Ranger").performClick(); shot("series")
        val before = m.items[4].key
        rule.onNodeWithText("3").assertExists()
        m.setEpisode(m.items[4], 1, 4); assertNotEquals(before, m.items[4].key); rule.onNodeWithText("The Lone Ranger S01E04").assertDoesNotExist()
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        rule.waitForIdle()
        rule.onNodeWithContentDescription("Διακομιστής").performClick()
        shot("server")
        m.clear()
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        rule.onNodeWithText("Η λίστα σου είναι άδεια").assertExists(); shot("empty")
    }
}
