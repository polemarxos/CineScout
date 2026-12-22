package com.polemarxos.cinescout

import android.app.Application
import android.graphics.Bitmap
import android.graphics.Canvas
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onAllNodesWithText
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

    @Test fun catalogAndSubtitles() {
        val (l, raw) = Catalog.parse("""{"metas":[{"imdb_id":"tt1","name":"Future","released":"2999-01-01T00:00:00.000Z"},{"imdb_id":"tt2","name":"None","released":null},{"imdb_id":"tt0017136","name":"Metropolis","released":"1927-01-10T00:00:00.000Z","year":"1927","imdbRating":"8.3","genres":["Drama","Sci-Fi"]}]}""", false, java.time.Instant.now())
        assertEquals(3, raw); assertEquals("Metropolis", l.single().title); assertEquals("Drama, Sci-Fi", l.single().genres)
        assertTrue(Catalog.listUrl(true, 0, "Sci-Fi", "", 50).endsWith("/catalog/series/top/genre=Sci-Fi&skip=50.json"))
        val s = Catalog.parseSubtitles("""{"subtitles":[{"lang":"eng","url":"https://x/1"},{"lang":"ell","url":"https://x/2","subtitleFileName":"Metropolis.DVDRip"},{"lang":"ell","url":"https://x/3","subtitleFileName":"Metropolis.1927.1080p.BluRay"},{"lang":"fre","url":"https://x/4"}]}""", "Metropolis 1927 1080p BluRay")
        assertEquals(listOf("https://x/3", "https://x/2", "https://x/1"), s.map { it.url })
        val f = listOf("Show/Show.S01E03.mkv" to 5L, "Show/Show.S01E13.mkv" to 9L, "Show/Show.S01E01.mkv" to 7L, "Show/readme.txt" to 99L)
        assertEquals(listOf(0, 2, 1, -1), listOf(1 to 3, 1 to 1, 0 to 0, 1 to 7).map { (a, b) -> VideoFiles.pick(f, a, b) })
    }

    /** A real transfer between two torrent sessions on this computer, read through the player's address. */
    @Test fun streamsFromAnotherPeer() {
        val root = java.nio.file.Files.createTempDirectory("cs").toFile()
        val so = File(root, "libtorrent4j.so")
        javaClass.getResourceAsStream("/lib/x86_64/libtorrent4j.so")!!.use { i -> so.outputStream().use { i.copyTo(it) } }
        System.setProperty("libtorrent4j.jni.path", so.path)
        val video = ByteArray(12_345_679).also { java.util.Random(5).nextBytes(it) }
        File(root, "seed/Film").mkdirs(); File(root, "seed/Film/film.mkv").writeBytes(video); File(root, "seed/Film/info.txt").writeText("hello")
        val torrent = org.libtorrent4j.TorrentBuilder().path(File(root, "seed/Film")).generate().entry().bencode()
        val seed = org.libtorrent4j.SessionManager()
        seed.start(org.libtorrent4j.SessionParams(org.libtorrent4j.SettingsPack().listenInterfaces("127.0.0.1:0").also { it.setEnableDht(false); it.setEnableLsd(false) }))
        val ti = org.libtorrent4j.TorrentInfo(torrent)
        seed.download(ti, File(root, "seed"))
        for (magnet in listOf(false, true)) {
            val s = StreamSession(File(root, "play"))
            s.prepare(if (magnet) Target(magnet = "magnet:?xt=urn:btih:" + ti.infoHash().toHex()) else Target(data = torrent))
            val until = System.currentTimeMillis() + 20_000
            while (s.torrent == null && System.currentTimeMillis() < until) Thread.sleep(50)
            Thread.sleep(1500)
            s.torrent!!.swig().connect_peer(org.libtorrent4j.TcpEndpoint("127.0.0.1", seed.swig().listen_port()).swig())
            val url = runBlocking { kotlinx.coroutines.withTimeout(60_000) { s.open(0, 0) } }
            assertEquals("film.mkv", s.fileName)
            val c = java.net.URL(url).openConnection() as java.net.HttpURLConnection
            c.setRequestProperty("Range", "bytes=${video.size - 70000}-"); c.readTimeout = 60_000
            assertEquals(206, c.responseCode); assertArrayEquals(video.copyOfRange(video.size - 70000, video.size), c.inputStream.readBytes())
            assertArrayEquals(video, java.net.URL(url).readBytes())
            assertEquals(404, (java.net.URL(url.replace("/video", "x/video")).openConnection() as java.net.HttpURLConnection).responseCode)
            s.close()
            assertEquals(0, File(root, "play").listFiles()!!.size)
        }
        seed.stop(); root.deleteRecursively()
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
        m.offline = true
        m.wall.addAll(ListParser.parse("Metropolis (1927)\nNight of the Living Dead (1968)\nNosferatu (1922)\nThe General (1926)\nThe Kid (1921)\nSafety Last! (1923)\nThe Gold Rush (1925)\nWings (1927)\nFaust (1926)\nThe Lost World (1925)\nBen-Hur (1925)\nSherlock, Jr. (1924)")
            .mapIndexed { i, x -> Entry("tt${1000000 + i}", x.title, x.year, false, "%.1f".format(java.util.Locale.ROOT, 8.3 - i * 0.1), "Σε μια πόλη του μέλλοντος, ο γιος του άρχοντα γνωρίζει τη ζωή των εργατών κάτω από τη γη.", "Drama, Sci-Fi") })
        m.results[m.wall[0].toItem().key] = m.results.getValue(m.items[0].key)
        return m
    }

    @Test fun screens() {
        val m = demo()
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        shot("discover")
        rule.onAllNodesWithText("Metropolis")[0].performClick(); shot("results")
        rule.onNodeWithText("Metropolis.1927.RESTORED.1080p.BluRay.x264").performClick(); rule.onNodeWithText("Προβολή").assertExists()
        m.opened = null; rule.waitForIdle()
        rule.onNodeWithText("Η λίστα μου").performClick(); shot("list")
        rule.onNodeWithText("The Lone Ranger").performClick(); shot("series")
        val before = m.items[4].key
        rule.onNodeWithText("3").assertExists()
        rule.activity.runOnUiThread { m.setEpisode(m.items[4], 1, 4) }; rule.waitForIdle(); assertNotEquals(before, m.items[4].key); rule.onNodeWithText("The Lone Ranger S01E04").assertExists(); m.opened = null
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        rule.waitForIdle()
        rule.onNodeWithContentDescription("Διακομιστής").performClick()
        shot("server")
        rule.activity.runOnUiThread { m.clear() }
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        rule.onNodeWithText("Η λίστα μου").performClick()
        rule.onNodeWithText("Η λίστα σου είναι άδεια").assertExists(); shot("empty")
    }
}
