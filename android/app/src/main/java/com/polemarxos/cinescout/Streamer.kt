package com.polemarxos.cinescout

import kotlinx.coroutines.delay
import org.libtorrent4j.AlertListener
import org.libtorrent4j.Priority
import org.libtorrent4j.SessionManager
import org.libtorrent4j.SessionParams
import org.libtorrent4j.SettingsPack
import org.libtorrent4j.TorrentFlags
import org.libtorrent4j.TorrentHandle
import org.libtorrent4j.TorrentInfo
import org.libtorrent4j.alerts.AddTorrentAlert
import org.libtorrent4j.alerts.Alert
import org.libtorrent4j.alerts.AlertType
import java.io.File
import java.io.IOException
import java.io.OutputStream
import java.io.RandomAccessFile
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.Locale
import java.util.UUID
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread
import kotlin.math.max
import kotlin.math.min

/** reason: novideo or space */
class StreamException(val reason: String) : Exception(reason)

object VideoFiles {
    private val ext = setOf("mkv", "mp4", "avi", "m4v", "mov", "ts", "m2ts", "webm", "wmv", "mpg", "mpeg", "flv", "ogv")

    /** The file to play: the asked episode, otherwise the biggest video. -1 when there is none. */
    fun pick(files: List<Pair<String, Long>>, season: Int, episode: Int): Int {
        val vids = files.indices.filter { files[it].first.substringAfterLast('.', "").lowercase(Locale.ROOT) in ext }.sortedByDescending { files[it].second }
        if (vids.isEmpty()) return -1
        if (vids.size > 1 && episode > 0) {
            val re = Regex("(?:^|[^a-z0-9])(?:s0*$season\\W?e0*$episode|0*${season}x0*$episode)(?!\\d)", RegexOption.IGNORE_CASE)
            vids.firstOrNull { re.containsMatchIn(files[it].first.substringAfterLast('/')) }?.let { return it }
            val loose = Regex("(?:^|[^a-z0-9])(?:e|ep|episode)?[ ._-]*0*$episode(?!\\d)", RegexOption.IGNORE_CASE)
            return vids.filter { loose.containsMatchIn(files[it].first.substringAfterLast('/').substringBeforeLast('.')) }.singleOrNull() ?: -1
        }
        return vids[0]
    }
}

/** Downloads a torrent in playing order and serves the video to the player on 127.0.0.1. */
class StreamSession(folder: File) {
    private val dir = File(folder, UUID.randomUUID().toString())
    private val session = SessionManager()
    private val secret = UUID.randomUUID().toString()
    private val newest = AtomicInteger()
    @Volatile private var handle: TorrentHandle? = null
    @Volatile private var closed = false
    private var server: ServerSocket? = null
    private var info: TorrentInfo? = null
    private var index = 0
    private var offset = 0L
    private var length = 0L
    var fileName = ""; private set

    val torrent: TorrentHandle? get() = handle

    @Synchronized fun prepare(target: Target) {
        if (closed) return
        dir.mkdirs()
        session.addListener(object : AlertListener {
            override fun types() = intArrayOf(AlertType.ADD_TORRENT.swig())
            // The handle inside an alert dies together with the alert, so ask the session for one that lasts.
            override fun alert(a: Alert<*>) { handle = session.find((a as AddTorrentAlert).handle().infoHash()) }
        })
        val sp = SettingsPack().listenInterfaces("0.0.0.0:0").uploadRateLimit(512 * 1024).connectionsLimit(100)
        session.start(SessionParams(sp))
        if (target.magnet.isNotEmpty()) session.download(target.magnet, dir, TorrentFlags.SEQUENTIAL_DOWNLOAD)
        else session.download(TorrentInfo(target.data!!), dir, null, null, null, TorrentFlags.SEQUENTIAL_DOWNLOAD)
    }

    /** Speed in bytes, connections, percent of the video that is here. */
    fun stats(): Triple<Int, Int, Int> {
        val h = handle ?: return Triple(0, 0, 0)
        return try {
            if (closed || !h.isValid) return Triple(0, 0, 0)
            val s = h.status()
            Triple(s.downloadPayloadRate(), s.numPeers(), if (length > 0) min(100, (s.totalWantedDone() * 100 / max(1, s.totalWanted())).toInt()) else 0)
        } catch (_: RuntimeException) { Triple(0, 0, 0) }
    }

    /** Waits for the file list, picks the video and returns the address to play. */
    suspend fun open(season: Int, episode: Int): String {
        var ti: TorrentInfo? = null
        while (ti == null) { delay(200); ti = handle?.takeIf { it.isValid }?.torrentFile() }
        val fs = ti.files()
        index = VideoFiles.pick((0 until fs.numFiles()).map { fs.filePath(it) to fs.fileSize(it) }, season, episode)
        if (index < 0) throw StreamException("novideo")
        length = fs.fileSize(index); offset = fs.fileOffset(index); info = ti
        fileName = fs.filePath(index).substringAfterLast('/')
        if (dir.usableSpace < length + 200_000_000) throw StreamException("space")
        val h = handle!!
        h.prioritizeFiles(Array(fs.numFiles()) { if (it == index) Priority.DEFAULT else Priority.IGNORE })
        val s = ServerSocket(0, 20, InetAddress.getByName("127.0.0.1"))
        server = s
        thread(isDaemon = true, name = "stream") {
            while (!closed) {
                val c = try { s.accept() } catch (_: IOException) { break }
                thread(isDaemon = true) { // libtorrent answers with a RuntimeException when the session closes meanwhile.
                    try { c.use(::serve) } catch (_: IOException) { } catch (_: RuntimeException) { } }
            }
        }
        return "http://127.0.0.1:${s.localPort}/$secret/video.${fileName.substringAfterLast('.').lowercase(Locale.ROOT)}"
    }

    private fun serve(c: Socket) {
        c.soTimeout = 10_000
        val rd = c.getInputStream().bufferedReader(Charsets.ISO_8859_1)
        val head = ArrayList<String>()
        while (head.size < 100) { val l = rd.readLine() ?: return; if (l.isEmpty()) break; head += l }
        val out = c.getOutputStream()
        val first = head.firstOrNull()?.split(' ') ?: return
        if (first.size < 2 || !first[1].startsWith("/$secret/")) { out.write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray()); return }
        var from = 0L; var last = length - 1
        val m = head.firstNotNullOfOrNull { Regex("^Range:\\s*bytes=(\\d*)-(\\d*)", RegexOption.IGNORE_CASE).find(it) }
        if (m != null) {
            val (a, b) = m.destructured
            if (a.isNotEmpty()) { from = a.toLong(); if (b.isNotEmpty()) last = min(last, b.toLong()) } else if (b.isNotEmpty()) from = max(0, length - b.toLong())
        }
        val bad = from > last
        val reply = if (bad) "416 Range Not Satisfiable\r\nContent-Range: bytes */$length" else if (m != null) "206 Partial Content\r\nContent-Range: bytes $from-$last/$length" else "200 OK"
        out.write("HTTP/1.1 $reply\r\nContent-Type: application/octet-stream\r\nAccept-Ranges: bytes\r\nContent-Length: ${if (bad) 0 else last - from + 1}\r\nConnection: close\r\n\r\n".toByteArray())
        if (!bad && first[0] != "HEAD") pump(out, from, last)
    }

    /** The newest request wins: when the player jumps, the read that waits for the old place is dropped. */
    private fun pump(out: OutputStream, from: Long, last: Long) {
        val me = newest.incrementAndGet()
        val h = handle ?: return
        val ti = info ?: return
        val size = ti.pieceLength().toLong()
        val lastPiece = ((offset + length - 1) / size).toInt()
        val ahead = max(4, (16_000_000 / size).toInt())
        val file = File(ti.files().filePath(index, dir.path))
        val buf = ByteArray(65536)
        var pos = from; var piece = -1; var raf: RandomAccessFile? = null
        h.clearPieceDeadlines()
        try {
            while (pos <= last) {
                val p = ((offset + pos) / size).toInt()
                if (p != piece) {
                    piece = p
                    for (i in p..min(lastPiece, p + ahead)) if (!h.havePiece(i)) h.setPieceDeadline(i, 300 * (i - p))
                    while (!h.havePiece(p)) { if (closed || me != newest.get()) return; Thread.sleep(40) }
                }
                if (closed || me != newest.get()) return
                val end = min(last + 1, (p + 1) * size - offset)
                val f = raf ?: RandomAccessFile(file, "r").also { raf = it }
                f.seek(pos)
                val n = f.read(buf, 0, min(buf.size.toLong(), end - pos).toInt())
                if (n <= 0) { Thread.sleep(40); continue }
                out.write(buf, 0, n); pos += n
            }
        } finally { raf?.close() }
    }

    /** Stops everything and removes what was downloaded for watching. Slow: not for the main thread. */
    @Synchronized fun close() {
        if (closed) return
        closed = true
        try { server?.close() } catch (_: IOException) { }
        Thread.sleep(100)
        session.stop()
        dir.deleteRecursively()
    }
}
