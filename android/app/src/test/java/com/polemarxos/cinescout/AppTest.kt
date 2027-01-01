package com.polemarxos.cinescout

import android.app.Application
import android.graphics.Bitmap
import android.graphics.Canvas
import androidx.compose.ui.test.assert
import androidx.compose.ui.test.performKeyPress
import androidx.compose.ui.test.performSemanticsAction
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.assertCountEquals
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.test.ext.junit.runners.AndroidJUnit4
import kotlinx.coroutines.async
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

    @Test fun fakesLikeWindows() {
        File(dir, "fakes.txt").readLines().forEach { l ->
            val p = l.split("|")
            assertEquals(l, p[0], Fakes.sign(Release("", 0, "", p[5], p[3].toLong() shl 20, 1, 1), p[2] == "1", p[4].toInt(), p[1] == "1"))
        }
        val a = org.json.JSONArray(File(dir, "title/cinema.json").readText())
        for (i in 0 until a.length()) a.getJSONObject(i).let { assertEquals(it.getString("name"), it.getBoolean("want"), Fakes.onlyInCinemas(it.getJSONObject("movie"), java.time.LocalDate.of(2027, 1, 1))) }
        assertEquals(listOf(153, 153, 120, 0, 0), listOf("153 min", "2h 33min", "2h", "", "N/A").map(Fakes::minutes))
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
            assertEquals(listOf("/api/v1/indexer", "Metropolis 1927", "Metropolis"), seen)
            assertEquals("magnet:?xt=urn:btih:abc", Prowlarr(Server(url, "k")).resolve(r).magnet)
            try { Prowlarr(Server(url, "x")).version(); fail() } catch (e: ProwlarrException) { assertEquals(401, e.code) }
        } finally { s.close() }
    }

    /** One slow and one broken indexer: the results of the quick one are there at once. The same check as on Windows. */
    @Test fun slowIndexersHoldNobodyUp(): Unit = runBlocking {
        val s = ServerSocket(0, 10, InetAddress.getByName("127.0.0.1")); var slow = java.util.concurrent.CountDownLatch(1); var onlyBroken = false; val asked = java.util.concurrent.CopyOnWriteArrayList<String>()
        thread(isDaemon = true) { while (!s.isClosed) { val c = try { s.accept() } catch (_: java.io.IOException) { break }; thread(isDaemon = true) { c.use {
            val rd = c.getInputStream().bufferedReader(); val path = rd.readLine().split(" ")[1]; while (!rd.readLine().isNullOrEmpty()) { }
            val id = path.substringAfter("&indexerIds=", ""); if (id.isNotEmpty()) asked += "$id " + URLDecoder.decode(path.substringAfter("query=").substringBefore("&"), "UTF-8"); var status = "200 OK"
            val body = if (path == "/api/v1/indexer") if (onlyBroken) """[{"id":3,"name":"Broken"}]""" else """[{"id":1,"name":"Quick","enable":true},{"id":2,"name":"Slow"},{"id":3,"name":"Broken"},{"id":4,"name":"Off","enable":false}]"""
            else if (id == "3") { status = "400 Bad Request"; """{"message":"unavailable"}""" }
            else { if (id == "2") slow.await(20, java.util.concurrent.TimeUnit.SECONDS); """[{"guid":"g$id","indexerId":$id,"title":"Metropolis.1927.${if (id == "2") "1080p" else "720p"}","size":1,"seeders":7,"protocol":"torrent"}]""" }
            c.getOutputStream().write("HTTP/1.1 $status\r\nContent-Length: ${body.length}\r\nConnection: close\r\n\r\n$body".toByteArray())
        } } } }
        try {
            val p = Prowlarr(Server("http://127.0.0.1:${s.localPort}", "k")); val film = MediaItem("Metropolis", year = 1927); var early: Prowlarr.Part? = null
            val all = p.search(film, 1080) { x -> if (x.list.size == 1 && x.waiting.size == 1 && x.broken.size == 1) { early = x; slow.countDown() } }
            assertEquals("g1", early!!.list.single().guid); assertEquals(listOf("Slow"), early!!.waiting); assertEquals(listOf("Broken"), early!!.broken)
            assertEquals(listOf("g2", "g1"), all.map { it.guid })
            // nothing fits: the quick one goes on to its other queries while the slow one still sits at its first
            slow = java.util.concurrent.CountDownLatch(1); asked.clear()
            val job = async(kotlinx.coroutines.Dispatchers.IO) { p.search(MediaItem("Nosferatu", year = 1922), 1080) }
            val until = System.currentTimeMillis() + 15000; while (("1 Nosferatu" !in asked || "2 Nosferatu 1922" !in asked) && System.currentTimeMillis() < until) Thread.sleep(20)
            assertTrue("$asked", "1 Nosferatu" in asked && "2 Nosferatu 1922" in asked && "2 Nosferatu" !in asked)
            slow.countDown(); job.await(); assertTrue("$asked", "2 Nosferatu" in asked && "3 Nosferatu" !in asked)
            onlyBroken = true
            try { p.search(film, 1080); fail() } catch (e: ProwlarrException) { assertEquals(400, e.code) }
        } finally { s.close() }
    }

    @Test fun catalogAndSubtitles() {
        val (l, raw) = Catalog.parse("""{"metas":[{"imdb_id":"tt1","name":"Future","released":"2999-01-01T00:00:00.000Z"},{"imdb_id":"tt2","name":"None","released":null},{"imdb_id":"tt0017136","name":"Metropolis","released":"1927-01-10T00:00:00.000Z","year":"1927","imdbRating":"8.3","genres":["Drama","Sci-Fi"]}]}""", false, java.time.Instant.now())
        assertEquals(3, raw); assertEquals("Metropolis", l.single().title); assertEquals("Drama, Sci-Fi", l.single().genres)
        assertTrue(Catalog.listUrl(true, 0, "Sci-Fi", "", 50).endsWith("/catalog/series/top/genre=Sci-Fi&skip=50.json"))
        val s = Catalog.parseSubtitles("""{"subtitles":[{"lang":"eng","url":"https://x/1"},{"lang":"ell","url":"https://x/2","subtitleFileName":"Metropolis.DVDRip"},{"lang":"ell","url":"https://x/3","subtitleFileName":"Metropolis.1927.1080p.BluRay"},{"lang":"fre","url":"https://x/4"}]}""", "Metropolis 1927 1080p BluRay")
        assertEquals(listOf("https://x/3", "https://x/2", "https://x/1"), s.map { it.url })
    }

    /** The same file as in the Windows tests. */
    @Test fun subtitlesFromMoreSites() {
        val n = org.json.JSONObject(java.io.File(System.getProperty("fixtures"), "subs/subdl.json").readText())
        fun say(l: List<Subtitle>) = l.joinToString(" ") { it.url.removePrefix("https://dl.subdl.com") + "|" + it.score }
        assertEquals(n.getString("movieWant"), say(SubSources.parse(n.getJSONObject("movie").toString(), "ell", 0, 0, "Night Train 1931 1080p BluRay")))
        assertEquals(n.getString("seriesWant"), say(SubSources.parse(n.getJSONObject("series").toString(), "ell", 2, 3, "Show S02E03 1080p WEB")))
        n.getJSONArray("refused").let { a -> for (i in 0 until a.length()) assertTrue(a.getString(i), SubSources.refused(a.getString(i))) }
        n.getJSONArray("notRefused").let { a -> for (i in 0 until a.length()) assertFalse(a.getString(i), SubSources.refused(a.getString(i))) }
        assertEquals("EL", SubSources.code("ell")); assertEquals("BR_PT", SubSources.code("pob"))
        assertEquals("a/Show.2x03.srt", SubSources.pick(listOf("read.txt", "Show.S02E02.srt", "a/Show.2x03.srt"), 2, 3))
        assertNull(SubSources.pick(listOf("Show.S02E02.srt", "Show.S02E04.srt"), 2, 3)); assertEquals("film.ass", SubSources.pick(listOf("a.nfo", "film.ass", "b.srt"), 0, 0))
        val out = java.io.ByteArrayOutputStream()
        java.util.zip.ZipOutputStream(out).use { z ->
            z.putNextEntry(java.util.zip.ZipEntry("info.txt")); z.write(65)
            z.putNextEntry(java.util.zip.ZipEntry("Τρένο.srt")); z.write(byteArrayOf(0xEA.toByte(), 0xE1.toByte(), 0xE9.toByte()))
        }
        val zip = out.toByteArray()
        assertEquals("και" to ".srt", SubSources.open(zip, "", 0, 0))
        for (bad in listOf(zip.copyOf(40), ByteArray(0), "  ".toByteArray())) try { SubSources.open(bad, "", 0, 0); fail() } catch (_: java.io.IOException) { }
    }

    /** The same file as in the Windows tests: the lists keep the order that their name promises. */
    @Test fun catalogOrder() {
        val n = org.json.JSONObject(java.io.File(System.getProperty("fixtures"), "order.json").readText()); val now = java.time.Instant.parse("2026-06-01T00:00:00Z")
        val all = Catalog.parse(n.getJSONObject("list").toString(), false, now).first; val found = Catalog.parse(n.getJSONObject("found").toString(), false, now).first
        fun ids(l: List<Entry>) = l.joinToString(" ") { it.imdb.drop(2) }
        assertEquals(n.getString("popular"), ids(Catalog.sort(all, 0, "", 0))); assertEquals(n.getString("newest"), ids(Catalog.sort(all, 1, "", 2026)))
        assertEquals(n.getString("newestHorror"), ids(Catalog.sort(all, 1, "Horror", 2026))); assertEquals(n.getString("best"), ids(Catalog.sort(all, 2, "", 0)))
        listOf("foundMatch", "foundNewest", "foundOldest").forEachIndexed { i, k -> assertEquals(n.getString(k), ids(Catalog.sortFound(found, n.getString("search"), i))) }
        assertTrue(Catalog.listUrl(false, 1, "Horror", "", 50, 2025).endsWith("/catalog/movie/year/genre=2025&skip=50.json"))
    }

    /** The same engine as in the phone, built for this computer. Its own tests cover the tunnel and torrents. */
    @Test fun engine() = runBlocking {
        NetEngine.program = System.getProperty("engine")!!
        NetEngine.folder = java.nio.file.Files.createTempDirectory("cs").toFile()
        fun code(f: suspend () -> Unit) = try { runBlocking { f() }; "" } catch (e: NetException) { e.code }
        assertTrue(NetEngine.up())
        assertEquals(Stats(), NetEngine.stats())
        assertEquals("torrent", code { NetEngine.open(Target(data = byteArrayOf(1, 2, 3)), 0, 0) })
        assertEquals("https://example.org/a", NetEngine.route("https://example.org/a"))
        NetEngine.use("[Interface]\n[Peer]")
        assertEquals("wgconfig", code { NetEngine.route("https://example.org/a") })
        assertEquals("http://192.168.1.5:9696/x", NetEngine.route("http://192.168.1.5:9696/x"))
        // a tunnel to nowhere: it starts, is not up, and lets nothing out
        val k = java.util.Base64.getEncoder().encodeToString(ByteArray(32) { 7 })
        NetEngine.use("[Interface]\nPrivateKey = $k\nAddress = 10.0.0.2/32\n[Peer]\nPublicKey = $k\nAllowedIPs = 0.0.0.0/0\nEndpoint = 127.0.0.1:9")
        assertTrue(NetEngine.route("https://example.org/a").contains("/fetch?url=https%3A%2F%2Fexample.org%2Fa"))
        assertFalse(NetEngine.up())
        NetEngine.use("")
        assertTrue(listOf("127.0.0.1", "nas", "pc.local", "172.20.0.1", "[::1]").all(NetEngine::isHome))
        assertTrue(listOf("1.1.1.1", "172.32.0.1", "example.org").none(NetEngine::isHome))
    }

    @Test fun episodesAreInOrder() {
        val l = Catalog.parseEpisodes("""{"meta":{"videos":[{"season":0,"number":1,"name":"Extra"},{"season":2,"episode":1,"name":"C","released":"2999-01-01T00:00:00.000Z"},{"season":1,"episode":10,"name":"B"},{"season":1,"episode":2,"name":"A2"},{"season":1,"episode":1,"name":"A1"},{"season":1,"episode":1,"name":"again"},{"season":1,"name":"no number"}]}}""")
        assertEquals(listOf("1x1 A1", "1x2 A2", "1x10 B", "2x1 C", "0x1 Extra"), l.map { "${it.season}x${it.number} ${it.title}" })
        val now = java.time.Instant.now()
        assertEquals("A2", Catalog.nextEpisode(l, now) { it.title == "A1" }!!.title)
        assertEquals("A1", Catalog.nextEpisode(l, now) { it.season == 1 }!!.title)
    }

    /** The Windows app has the same test with the same texts: both must write the same thing. */
    @Test fun syncTextIsTheSameOnBothApps() {
        val it = MediaItem("Στέλλα", "Stella", 1955, true, "", 2, 7)
        assertEquals("Στέλλα|Stella|1955|1||2|7", Library.pack(it).replace('\u001F', '|'))
        assertEquals("στελλα|1955|1|2|7", Library.syncKey(it))
        assertEquals(it, Library.unpack(Library.pack(it)))
        val key = "0".repeat(62) + "ff"
        assertEquals("Στέλλα ok", SyncCrypt.open(key, java.util.Base64.getDecoder().decode("AAECAwQFBgcICQoLbOZlkLXiRYDPJMwxc4r5ifzFUIf9ibSHANh+wYINkQ=="), "test"))
        assertEquals("x", SyncCrypt.open(key, SyncCrypt.seal(key, "x", "a"), "a"))
        try { SyncCrypt.open(key, SyncCrypt.seal(key, "x", "a"), "b"); fail() } catch (_: java.security.GeneralSecurityException) { }
        val k = "ab".repeat(32)
        assertEquals(Peer("192.168.1.5:9797", k), Peer.fromCode("cinescout://pair?s=192.168.1.5%3A9797&sk=$k"))
        assertNull(Peer.fromCode("cinescout://pair?s=8.8.8.8%3A9797&sk=$k"))
        assertNull(Server.fromCode("cinescout://pair?s=192.168.1.5%3A9797&sk=$k"))
    }

    @Test fun continueAndSync() {
        val app = RuntimeEnvironment.getApplication()
        app.getSharedPreferences("positions", 0).edit().clear().commit()
        Library.setUp(app); Library.entries.clear(); Library.changed = {}
        val film = MediaItem("Metropolis", year = 1927, imdb = "tt0017136")
        fun ep(n: Int) = MediaItem("The Lone Ranger", series = true, season = 1, episode = n)
        Library.played(film, 40, 9000, "r", Target("m"), null, 1); assertTrue(Library.entries.isEmpty())
        Library.played(film, 3000, 9000, "r", Target(data = byteArrayOf(1, 2, 3)), null, 2)
        assertEquals(3000, Library.position(film.key)); assertArrayEquals(byteArrayOf(1, 2, 3), Library.target(Library.entries[0])!!.data)
        Library.played(ep(2), 1490, 1500, "e", null, ep(3), 3)
        assertTrue(Library.watched(ep(2).key)); assertEquals(listOf("The Lone Ranger S01E03", "Metropolis (1927)"), Library.latest().map { it.item.display })
        assertEquals(Library.entries.toList().map { it.item to it.at }, Library.parse(org.json.JSONArray(Library.entries.map { org.json.JSONObject().put("i", Library.pack(it.item)).put("a", it.at) }).toString()).map { it.item to it.at })
        val items = mutableListOf(film, ep(1))
        val t = SyncTable(); assertTrue(t.track(Library.snapshot(items), 1000)); assertFalse(t.track(Library.snapshot(items), 1001))
        // the computer finished the film, dropped the series from the list and added another one
        val pc = SyncTable.fromJson(t.toJson())
        pc.entries["C:" + Library.syncKey(film)] = SyncTable.Mark(2000, ""); pc.entries["W:" + Library.syncKey(film)] = SyncTable.Mark(2000, "1")
        pc.entries["L:" + Library.syncKey(ep(1))] = SyncTable.Mark(2000, "")
        val other = MediaItem("Στέλλα", year = 1955); pc.entries["L:" + Library.syncKey(other)] = SyncTable.Mark(2000, Library.pack(other))
        assertTrue(t.merge(pc, 3000)); Library.apply(t, items)
        assertEquals(listOf(film, other), items); assertTrue(Library.watched(film.key)); assertEquals(0, Library.position(film.key)); assertEquals(1, Library.entries.size)
        assertFalse(t.track(Library.snapshot(items), 4000)); assertFalse(t.merge(pc, 4000))
        Library.forget(ep(3)); assertTrue(Library.entries.isEmpty())
        assertTrue(Chooser.isPack("Show.S01.1080p")); assertFalse(Chooser.isPack("Show.S01E02.1080p"))
        assertEquals("fra", Languages.same("fre")); assertEquals("Ελληνικά", Languages.ofFile("/a/b (1).el.srt")); assertEquals(32, Languages.all.map { it.ext }.distinct().size)
        val now = java.time.Instant.now(); val l = listOf(Episode(1, 1, "", now.minusSeconds(99)), Episode(1, 2, "", now.minusSeconds(9)), Episode(1, 3, "", now.plusSeconds(999)))
        assertEquals("1|2", EpisodeAlerts.code(EpisodeAlerts.newest(l, now)!!)); assertTrue(EpisodeAlerts.isNews(l[1], "1|1")); assertFalse(EpisodeAlerts.isNews(l[1], "")); assertEquals(2, Catalog.following(l, 1, 1, now)!!.number)
    }

    /** By hand: against the real server of the Windows app (its test "SyncWithThePhoneApp"). */
    @Test fun syncWithTheWindowsApp() = runBlocking {
        val code = System.getProperty("syncPeer") ?: ""
        org.junit.Assume.assumeTrue(code.isNotEmpty())
        Sync.setUp(RuntimeEnvironment.getApplication()); Library.setUp(RuntimeEnvironment.getApplication())
        val items = mutableListOf(MediaItem("Στέλλα", year = 1955), MediaItem("From the phone"))
        Library.played(MediaItem("Metropolis", year = 1927, imdb = "tt0017136"), 777, 9000, "", null, null)
        val p = Peer.fromCode(code)!!
        assertTrue(Sync.trade(p, items))
        assertEquals(listOf("From the phone", "From the computer", "Στέλλα").sorted(), items.map { it.title }.sorted())
        assertTrue(Library.watched(MediaItem("Seen", year = 2000).key))
        assertFalse(Sync.trade(p, items))
        // found by calling into the network; only the right key tells that it is ours
        val here = listOf(InetAddress.getByName("127.0.0.1"))
        val c = Finder.find(p.key, here).single()
        assertEquals(Computer("PC", "127.0.0.1", 9696, c.sync, true), c); assertTrue(p.address.endsWith(":${c.sync}"))
        assertFalse(Finder.find("0".repeat(64), here).single().trusted)
        assertFalse(Finder.find("", here).single().trusted)
        // connecting without a QR code: the computer sends back the digits that it showed
        var digits = ""
        val text = Finder.pair(c) { digits = it }
        assertTrue(digits, Regex("\\d{6}").matches(digits)); assertEquals(digits, Server.fromCode(text!!)!!.key)
        // the four digits of a TV: a wrong try, the right one, and then they are used up
        val four = code.substringAfter("&d=")
        try { Finder.byCode(c, if (four == "1234") "4321" else "1234"); fail() } catch (_: CodeWrong) { }
        assertEquals("four", Server.fromCode(Finder.byCode(c, four))!!.key)
        try { Finder.byCode(c, four); fail() } catch (_: CodeGone) { }
        try { Sync.trade(p.copy(key = "0".repeat(64)), items); fail() } catch (_: SyncRefused) { }
    }

    /** The same numbers as in the Windows tests. */
    @Test fun findsLikeWindows() {
        val key = "0".repeat(62) + "ff"
        val proof = "ce1250c1f3ce88e781f057888cf11fdaa7c5184e87921ec1a4ad3d5599663bcf"
        assertEquals(proof, Finder.proof(key, "abcdefgh|9696|9797"))
        assertEquals("827750", Finder.digits(byteArrayOf(1, 2), byteArrayOf(3)))
        val a = """{"cinescout":"here","name":"PC\n","server":9696,"sync":9797,"proof":"$proof"}"""
        assertEquals(Computer("PC", "192.168.1.5", 9696, 9797, true), Finder.read(a, "192.168.1.5", "abcdefgh", key))
        assertFalse(Finder.read(a, "192.168.1.5", "abcdefgX", key)!!.trusted)
        assertFalse(Finder.read(a, "192.168.1.5", "abcdefgh", "")!!.trusted)
        assertNull(Finder.read(a, "8.8.8.8", "abcdefgh", key))
        for (x in listOf("nonsense", "{}", a.replace("9797", "99999"))) assertNull(Finder.read(x, "192.168.1.5", "abcdefgh", key))
    }

    @Test fun titleDetailsLikeWindows() {
        fun f(n: String) = File(dir, "title/$n").readText()
        val a = TitleInfos.maze(TitleInfos.meta(TitleInfo(), f("meta.json")), f("maze.json"))
        val b = TitleInfos.reviews(TitleInfos.tmdb(TitleInfos.meta(TitleInfo(), f("meta.json")), f("tmdb.json")), f("reviews.json"))
        assertEquals(f("expected.txt").trimEnd(), TitleInfos.flat(a) + "\n====\n" + TitleInfos.flat(b))
        assertTrue(TitleInfos.maze(TitleInfos.reviews(TitleInfos.tmdb(TitleInfos.meta(TitleInfo(), "{}"), "{}"), "{}"), "{}").pictures.isEmpty())
    }

    @Test fun postersFromTheSecondSource() {
        val j = """{"d":[{"id":"tt1","i":{"imageUrl":"https://m.media-amazon.com/images/M/A@._V1_.jpg"}},{"id":"tt2"}]}"""
        assertEquals("https://m.media-amazon.com/images/M/A@._V1_UX300_.jpg", Catalog.parseOther(j, "tt1"))
        for (x in listOf("tt2", "tt3")) assertEquals("", Catalog.parseOther(j, x))
        assertEquals("", Catalog.parseOther("<html>", "tt1")); assertEquals("", Catalog.parseOther(j.replace("m.media-amazon.com", "example.org"), "tt1"))
    }

    @Test fun homeAndOutside() {
        val s = Server.fromCode("cinescout://pair?u=http%3A%2F%2F192.168.1.10%3A9696&k=k1&s=192.168.1.10%3A9797&sk=${"ab".repeat(32)}&o=https%3A%2F%2Fa.example.com&os=https%3A%2F%2Fa.example.com%2Fsync")!!
        val p = Peer.fromCode("cinescout://pair?s=192.168.1.10%3A9797&sk=${"ab".repeat(32)}&os=https%3A%2F%2Fa.example.com%2Fsync")!!
        assertEquals("https://a.example.com", s.out)
        try {
            assertEquals("http://192.168.1.10:9696", Way.base(s)); assertEquals("http://192.168.1.10:9797/sync", Way.sync(p))
            assertEquals("http://192.168.1.10:9696/1/download?a=%20b", Way.link(s, "https://a.example.com/1/download?a=%20b"))
            Way.away = true
            assertEquals("https://a.example.com", Way.base(s)); assertEquals("https://a.example.com/sync", Way.sync(p))
            assertEquals("https://a.example.com/1/download?a=%20b", Way.link(s, "http://192.168.1.10:9696/1/download?a=%20b"))
            assertEquals("https://a.example.com/1/x", Way.link(s, "http://a.example.com/1/x")) // a proxy in front that hides https
            assertEquals("https://other.example/x", Way.link(s, "https://other.example/x"))
            assertEquals("http://192.168.1.10:9696", Way.base(s.copy(out = "")))
        } finally { Way.away = false }
        assertEquals("", Server.fromCode("cinescout://pair?u=http%3A%2F%2F192.168.1.10%3A9696&k=k1&o=file%3A%2F%2Fx")!!.out)
        assertTrue(NetEngine.isHome("100.101.102.103")); assertFalse(NetEngine.isHome("100.128.0.1"))
        assertFalse(runBlocking { Way.decide(s.copy(out = ""), null) })
        // nobody answers at home, somebody does outside
        val l = ServerSocket(0, 10, InetAddress.getByName("127.0.0.1"))
        thread(isDaemon = true) { while (!l.isClosed) try { l.accept().use { c -> val r = c.getInputStream().bufferedReader(); while (!r.readLine().isNullOrEmpty()) { }; c.getOutputStream().write("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}".toByteArray()) } } catch (_: java.io.IOException) { } }
        try { runBlocking { Way.decide(Server("http://127.0.0.1:9", "k", "http://127.0.0.1:${l.localPort}"), null) }; assertTrue(Way.away) } finally { l.close(); Way.away = false }
    }

    @Test fun logHasNoSecrets() {
        val c = RuntimeEnvironment.getApplication()
        DebugLog.setUp(c); DebugLog.on = true
        DebugLog.hide("my secret word")
        DebugLog.write("test", "GET http://1.2.3.4:9696/1/download?apikey=abc123&link=xyz X-Api-Key: 0123abcd")
        DebugLog.write("test", "PrivateKey = AAAABBBBCCCC= magnet:?xt=urn:btih:ABCDEF0123456789&dn=x my secret word 0123456789abcdef0123456789abcdef")
        DebugLog.error("test", "broke", java.io.IOException("one", java.io.IOException("token=two22")))
        val t = File(c.filesDir, "logs/cinescout.log").readText()
        for (x in listOf("abc123", "0123abcd", "AAAABBBB", "0123456789", "my secret word", "two22")) assertFalse(x, t.contains(x))
        assertTrue(t, t.contains("link=xyz") && t.contains("magnet:***ABCDEF") && t.contains("broke: IOException: one <- IOException: token=***"))
    }

    /** Continue watching opens the results of the episode, and they stay; the list of episodes is one step back. */
    @Test fun episodeOpensAtItsResults() {
        val m = androidx.lifecycle.ViewModelProvider(rule.activity)[AppModel::class.java]
        val e = MediaItem("Show", series = true, season = 1, episode = 4)
        rule.activity.runOnUiThread { m.agree(); m.direct(e); m.opened = e }
        rule.waitForIdle(); rule.mainClock.advanceTimeBy(2000); rule.waitForIdle()
        shot("direct"); assertEquals(m.seriesKey(e), m.directFor)
    }

    @Test fun downloadsAreRemembered() {
        assertEquals("Face Off (1997)", Downloads.clean("Face/Off (1997)"))
        assertEquals("Video", Downloads.clean("../.."))
        assertEquals("Στέλλα (1955)", Downloads.clean("Στέλλα (1955)"))
        val d = Download("abc123", MediaItem("Metropolis", year = 1927, imdb = "tt0017136"), "Metropolis.1080p", "", "/a", "Metropolis (1927)", Load.LOADING, size = 1000, have = 995)
        val back = Downloads.parse(Downloads.text(listOf(d, d.copy(id = "abc124", state = Load.DONE, file = "/a/b.mkv", subs = listOf("/a/b.el.srt"), tries = 6))))
        assertEquals(d, back[0]); assertEquals(99, back[0].percent); assertEquals(d.item.key, back[1].item.key)
        assertEquals(listOf("/a/b.el.srt"), back[1].subs); assertEquals(100, back[1].percent); assertFalse(back[1].active)
    }

    /** On a TV the question opens while OK is held down: letting go of it is not an answer. */
    @OptIn(androidx.compose.ui.test.ExperimentalTestApi::class)
    /** Nothing of the app is there before the terms are agreed to, and they are asked only once. */
    @Test @Config(sdk = [35], qualifiers = "el-w411dp-h891dp-xxhdpi")
    fun termsComeFirst() {
        val m = AppModel(RuntimeEnvironment.getApplication() as Application); m.offline = true
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        rule.onNodeWithText("Νόμιμη χρήση και ευθύνη").assertExists(); rule.onNodeWithText("Ανακάλυψη").assertDoesNotExist(); shot("terms")
        rule.onNodeWithText("Συμφωνώ").performClick(); rule.waitForIdle()
        rule.onNodeWithText("Νόμιμη χρήση και ευθύνη").assertDoesNotExist(); rule.onAllNodesWithText("Ανακάλυψη")[0].assertExists()
        assertTrue(AppModel(RuntimeEnvironment.getApplication() as Application).agreed)
    }

    @Test fun lettingGoOfOkIsNoAnswer() {
        var closed = 0; var forgot = 0
        androidx.test.platform.app.InstrumentationRegistry.getInstrumentation().setInTouchMode(false)
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { ForgetAsk("Metropolis", { closed++ }) { forgot++ } } }) }
        fun press(on: String, action: Int, repeat: Int = 0) = rule.onNodeWithText(rule.activity.getString(if (on == "yes") R.string.remove else R.string.cancel)).let {
            it.performSemanticsAction(androidx.compose.ui.semantics.SemanticsActions.RequestFocus)
            it.performKeyPress(androidx.compose.ui.input.key.KeyEvent(android.view.KeyEvent(0, 0, action, android.view.KeyEvent.KEYCODE_DPAD_CENTER, repeat))); rule.waitForIdle()
        }
        for (b in listOf("no", "yes")) { press(b, 0, 3); press(b, 1) }
        assertEquals(0, closed); assertEquals(0, forgot)
        press("yes", 0); press("yes", 1)
        assertEquals(1, closed); assertEquals(1, forgot)
    }

    @Test fun updates() {
        fun j(v: String, host: String = "https://github.com/polemarxos/CineScout/releases/download/v$v") = """{"tag_name":"v$v","body":"x","assets":[{"name":"CineScout.apk","browser_download_url":"$host/CineScout.apk"},{"name":"SHA256SUMS.txt","browser_download_url":"$host/SHA256SUMS.txt"}]}"""
        assertEquals("1.10.0", Updater.parse(j("1.10.0"), "1.9.2")!!.version)
        assertNull(Updater.parse(j("1.2.0"), "1.2.0")); assertNull(Updater.parse(j("1.1.9"), "1.2.0"))
        assertNull(Updater.parse(j("9.0.0", "https://example.org"), "1.2.0"))
        val two = j("9.0.0").replace("[{", """[{"name":"CineScout-armeabi-v7a.apk","browser_download_url":"https://github.com/polemarxos/CineScout/releases/download/v9.0.0/CineScout-armeabi-v7a.apk"},{""")
        assertTrue(Updater.parse(two, "1.0.0", small = true)!!.apk.endsWith("/CineScout-armeabi-v7a.apk")); assertTrue(Updater.parse(two, "1.0.0", small = false)!!.apk.endsWith("/CineScout.apk"))
        assertTrue(Updater.parse(j("9.0.0"), "1.0.0", small = true)!!.apk.endsWith("/CineScout.apk"))
        val h = "a".repeat(64)
        assertEquals(h, Updater.sumOf("${"b".repeat(64)}  other.zip\n$h  CineScout.apk\n", "CineScout.apk")); assertEquals("", Updater.sumOf("zz CineScout.apk", "CineScout.apk"))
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
        m.offline = true; m.agree()
        m.wall.addAll(ListParser.parse("Metropolis (1927)\nNight of the Living Dead (1968)\nNosferatu (1922)\nThe General (1926)\nThe Kid (1921)\nSafety Last! (1923)\nThe Gold Rush (1925)\nWings (1927)\nFaust (1926)\nThe Lost World (1925)\nBen-Hur (1925)\nSherlock, Jr. (1924)")
            .mapIndexed { i, x -> Entry("tt${1000000 + i}", x.title, x.year, false, "%.1f".format(java.util.Locale.ROOT, 8.3 - i * 0.1), "Σε μια πόλη του μέλλοντος, ο γιος του άρχοντα γνωρίζει τη ζωή των εργατών κάτω από τη γη.", "Drama, Sci-Fi") })
        m.results[m.wall[0].toItem().key] = m.results.getValue(m.items[0].key)
        return m
    }

    /** Only with the keys of a remote control, on the screen of a television. */
    @Test @Config(sdk = [35], qualifiers = "el-w960dp-h540dp-land-television-xhdpi")
    fun remoteControl() {
        androidx.test.platform.app.InstrumentationRegistry.getInstrumentation().setInTouchMode(false)
        val m = demo()
        fun rest() { repeat(3) { org.robolectric.Shadows.shadowOf(android.os.Looper.getMainLooper()).idleFor(java.time.Duration.ofMillis(400)); rule.mainClock.advanceTimeBy(400); rule.waitForIdle() } }
        Library.entries.clear(); Library.entries += listOf(ContinueEntry(MediaItem("Night of the Living Dead", year = 1968), 2900, 5760, 3), ContinueEntry(MediaItem("The Lone Ranger", series = true, season = 1, episode = 4), 0, 0, 2))
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        fun press(vararg k: Int) { for (c in k) { rule.activity.runOnUiThread { for (a in 0..1) rule.activity.dispatchKeyEvent(android.view.KeyEvent(a, c)) }; rest(); rule.waitForIdle() } }
        val up = 19; val down = 20; val left = 21; val right = 22; val ok = 23
        fun at(t: String) = rule.onNode(androidx.compose.ui.test.isFocused()).assert(androidx.compose.ui.test.hasText(t, substring = true).or(androidx.compose.ui.test.hasAnyDescendant(androidx.compose.ui.test.hasText(t, substring = true))))
        rest()
        shot("tv-start"); at("Night of the Living Dead")
        press(right); at("The Lone Ranger")
        press(down, down); shot("tv-poster")
        val name = rule.onNode(androidx.compose.ui.test.isFocused()).fetchSemanticsNode().config.toString()
        press(right, right); val there = rule.onNode(androidx.compose.ui.test.isFocused()).fetchSemanticsNode().config.toString(); assertNotEquals(name, there)
        press(ok); assertNotNull(m.opened); val opened = m.opened!!.title
        rule.activity.runOnUiThread { rule.activity.onBackPressedDispatcher.onBackPressed() }; rest()
        at(opened)
        // the menu at the left: one lands on the open page, and comes back to the same picture
        press(left, left, left, left, left, left, left); at("Ανακάλυψη"); shot("tv-menu")
        press(right); at("The Gold Rush"); shot("tv-back")
        press(left, left, left, left, left, left, left, down); at("Η λίστα μου"); press(ok); shot("tv-list")
        assertEquals("tab", 0, rule.onAllNodesWithText("Συνέχισε να βλέπεις").fetchSemanticsNodes().size)
        rule.onAllNodesWithText("Metropolis")[0].performClick(); rest(); shot("tv-title")
        at("Metropolis.1927.RESTORED")
        Library.entries.clear()
    }

    @Test fun screens() {
        org.robolectric.Shadows.shadowOf(RuntimeEnvironment.getApplication().packageManager).setSystemFeature(android.content.pm.PackageManager.FEATURE_CAMERA_ANY, true)
        val m = demo()
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        rule.activity.runOnUiThread { m.update = Update("1.3.0", "", "", "") }; shot("update")
        rule.activity.runOnUiThread { m.update = null; Library.entries.clear(); Library.entries += listOf(ContinueEntry(MediaItem("Night of the Living Dead", year = 1968), 2900, 5760, 3), ContinueEntry(MediaItem("The Lone Ranger", series = true, season = 1, episode = 4), 0, 0, 2)) }; shot("discover")
        rule.onNodeWithText("ακόμα 47 λ").assertExists(); rule.onNodeWithText("S01E04 · επόμενο").assertExists()
        rule.activity.runOnUiThread { Library.entries.clear() }
        // a title that nobody has a poster for is not shown, unless the setting is off
        rule.activity.runOnUiThread { m.blank["tt1000002"] = true }; rule.waitForIdle(); rule.onAllNodesWithText("Nosferatu").assertCountEquals(0)
        rule.activity.runOnUiThread { m.changeBlank(false) }; rule.waitForIdle(); assertTrue(rule.onAllNodesWithText("Nosferatu").fetchSemanticsNodes().isNotEmpty())
        rule.activity.runOnUiThread { m.changeBlank(true); m.blank.clear() }; rule.waitForIdle()
        rule.onAllNodesWithText("Metropolis")[0].performClick(); shot("results")
        rule.activity.runOnUiThread { val k = m.opened!!.key; m.looking = k; m.soFar = Prowlarr.Part(m.results.getValue(k), listOf("Example C"), listOf("Example D")); m.broken = k to listOf("Example D") }; shot("results-waiting")
        rule.activity.runOnUiThread { m.looking = ""; m.soFar = null; m.broken = null }
        rule.activity.runOnUiThread { m.infos[m.seriesKey(m.opened!!)] = TitleInfo(runtime = "153 min", onlyCinema = true) }
        assertTrue(rule.onAllNodesWithText("⚠ Ίσως ψεύτικο: η ταινία δεν έχει βγει ακόμα για το σπίτι").fetchSemanticsNodes().isNotEmpty()); shot("results-marked")
        rule.activity.runOnUiThread { m.infos.remove(m.seriesKey(m.opened!!)) }; rule.waitForIdle()
        rule.onNodeWithText("Metropolis.1927.RESTORED.1080p.BluRay.x264").performClick(); rule.onNodeWithText("Προβολή").assertExists()
        rule.activity.runOnUiThread { m.infos[m.seriesKey(m.opened!!)] = TitleInfo("Σε μια πόλη του μέλλοντος, ο γιος του άρχοντα γνωρίζει τη ζωή των εργατών κάτω από τη γη.", "Δράμα", "8.3", "153 min", "1927", "Brigitte Helm, Alfred Abel", "Fritz Lang", "Thea von Harbou", "Germany",
            trailers = listOf(Trailer("demo", "Trailer")), pictures = List(5) { Picture("a$it", "a$it") }, reviews = listOf(Review("Example A", 9, "2026-11-02", "Παράδειγμα κριτικής. Οι εικόνες της πόλης εντυπωσιάζουν ακόμα."), Review("Example B", 7, "2026-08-19", "Άλλο ένα παράδειγμα."))) }
        rule.activity.runOnUiThread { m.closeTitle() }; rule.waitForIdle()
        rule.onAllNodesWithText("Metropolis")[0].performClick(); rule.waitForIdle()
        rule.onNodeWithText("Πληροφορίες").performClick(); rule.onNodeWithText("Fritz Lang").assertExists(); shot("details")
        rule.onNodeWithText("Εικόνες").performClick(); shot("images")
        rule.onNodeWithText("Κριτικές").performClick(); rule.onNodeWithText("Example A").assertExists(); shot("reviews")
        m.closeTitle(); rule.waitForIdle()
        rule.onNodeWithText("Η λίστα μου").performClick(); shot("list")
        val show = m.items[4]
        val names = listOf("Η ενέδρα", "Το άσπρο άλογο", "Ο κρυμμένος θησαυρός", "Οι δύο ξένοι", "Η γέφυρα", "Το παλιό ορυχείο", "Ο σερίφης", "Η επιστροφή")
        val prefs = RuntimeEnvironment.getApplication().getSharedPreferences("positions", 0)
        prefs.edit().putBoolean("w:" + show.copy(season = 1, episode = 1).key, true).putBoolean("w:" + show.copy(season = 1, episode = 2).key, true).putInt(show.key, 1390).commit()
        m.episodes[m.seriesKey(show)] = (1..4).flatMap { s -> names.mapIndexed { i, t -> Episode(s, i + 1, t, java.time.Instant.parse("${1948 + s}-09-15T12:00:00Z").plusSeconds(604800L * i)) } }
        rule.onNodeWithText("Σειρές").performClick(); rule.onNodeWithText("Nosferatu").assertDoesNotExist(); rule.onNodeWithText("Όλα").performClick()
        rule.onAllNodesWithText("The Lone Ranger")[0].performClick(); shot("episodes")
        rule.onNodeWithText("Σεζόν 2").performClick(); rule.onNodeWithText("Σεζόν 1").performClick()
        rule.onNodeWithText("Ο κρυμμένος θησαυρός").performClick(); shot("series")
        rule.onNodeWithContentDescription("Επόμενο επεισόδιο").performClick(); rule.onNodeWithText("The Lone Ranger S01E04").assertExists()
        rule.onNodeWithContentDescription("Προηγούμενο επεισόδιο").performClick()
        val before = m.items[4].key
        rule.activity.runOnUiThread { m.setEpisode(m.items[4], 1, 4) }; rule.waitForIdle(); assertNotEquals(before, m.items[4].key); rule.onNodeWithText("The Lone Ranger S01E04").assertExists(); m.opened = null
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        rule.waitForIdle()
        rule.onNodeWithContentDescription("Ρυθμίσεις").performClick()
        rule.onNodeWithText("Συγχρονισμός με τον υπολογιστή").assertExists(); shot("settings")
        rule.onNodeWithText("Διακομιστής").performClick(); shot("server")
        rule.activity.runOnUiThread { rule.activity.onBackPressedDispatcher.onBackPressed() }; rule.waitForIdle()
        rule.activity.runOnUiThread { rule.activity.onBackPressedDispatcher.onBackPressed() }
        rule.onNodeWithContentDescription("Δίκτυο").performClick()
        rule.onNodeWithText("Μόνο μέσω WireGuard").assertExists(); shot("network")
        rule.activity.runOnUiThread { m.clear() }
        rule.activity.runOnUiThread { rule.activity.setContentView(androidx.compose.ui.platform.ComposeView(rule.activity).apply { setContent { App(m) } }) }
        rule.onNodeWithText("Η λίστα μου").performClick()
        rule.onNodeWithText("Η λίστα σου είναι άδεια").assertExists(); shot("empty")
        rule.onNodeWithText("Λήψεις").performClick()
        rule.onNodeWithText("Τίποτα ακόμα", substring = true).assertExists()
        fun d(id: String, t: String, y: Int, st: Load, z: Double, p: Double, sp: Double = 0.0, subs: List<String> = emptyList()) = Download(id, MediaItem(t, year = y), t, "", "", t, st, size = (z * 1073741824).toLong(), have = (z * p * 1073741824).toLong(), speed = (sp * 1048576).toLong(), subs = subs, tries = 6)
        rule.activity.runOnUiThread {
            m.wgOn1(); m.demoAddress = "203.0.113.24 (NL)"
            Downloads.items += listOf(d("a", "Nosferatu", 1922, Load.WAITING, 0.0, 0.0), d("b", "Metropolis", 1927, Load.LOADING, 9.8, 0.62, 6.4).copy(seen = "203.0.113.24", seenBy = 17), d("c", "The General", 1926, Load.PAUSED, 4.1, 0.27), d("e", "The Kid", 1921, Load.FAILED, 1.0, 0.0).copy(code = "space"), d("f", "Night of the Living Dead", 1968, Load.DONE, 5.5, 1.0, subs = listOf("x.el.srt", "x.en.srt")))
        }
        rule.waitForIdle(); rule.onNodeWithText("τη βλέπουν 17", substring = true).assertExists(); shot("downloads")
        rule.activity.runOnUiThread { Downloads.items.clear() }
    }
}
