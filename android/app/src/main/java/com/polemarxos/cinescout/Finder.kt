package com.polemarxos.cinescout

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.os.Build
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.withContext
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.net.SocketTimeoutException
import java.net.URL
import java.security.GeneralSecurityException
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.spec.ECGenParameterSpec
import java.security.spec.X509EncodedKeySpec
import java.util.Base64
import javax.crypto.KeyAgreement
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/** A computer in the home network. server and sync are ports, 0 = not there. trusted = it proved that it has our key. */
data class Computer(val name: String, val address: String, val server: Int, val sync: Int, val trusted: Boolean)

/** The home network of the phone, also when a VPN or a firewall app stands in front of it. */
object Lan {
    private var cm: ConnectivityManager? = null
    fun setUp(c: Context) { cm = c.applicationContext.getSystemService(ConnectivityManager::class.java) }

    private fun has(n: Network?, t: Int) = n != null && cm?.getNetworkCapabilities(n)?.hasTransport(t) == true

    @Suppress("DEPRECATION")
    fun network(): Network? = cm?.allNetworks?.firstOrNull { (has(it, NetworkCapabilities.TRANSPORT_WIFI) || has(it, NetworkCapabilities.TRANSPORT_ETHERNET)) && !has(it, NetworkCapabilities.TRANSPORT_VPN) }
    fun vpn(): Boolean = has(cm?.activeNetwork, NetworkCapabilities.TRANSPORT_VPN)
    fun home(): Boolean = network() != null

    /** Set when the normal way to a home address was blocked and the direct one worked. */
    @Volatile private var direct = false

    /** Opens the connection. With a VPN on, a home address is also tried straight over the Wi-Fi. */
    fun open(url: String, connectTimeout: Int, set: HttpURLConnection.() -> Unit): HttpURLConnection {
        val u = URL(url)
        fun go(n: Network?) = ((if (n != null) n.openConnection(u) else u.openConnection()) as HttpURLConnection).apply { this.connectTimeout = connectTimeout; set(); connect() }
        val wifi = if (NetEngine.isHome(u.host) && u.host != "127.0.0.1" && !u.host.startsWith("100.") && !u.host.endsWith(".ts.net") && vpn()) network() else null
        if (wifi == null) return go(null)
        val first = direct
        return try { go(if (first) wifi else null) } catch (e: IOException) {
            DebugLog.error("home", "with a VPN on, ${if (first) "straight" else "normal"} way to ${u.host} failed, trying the other", e)
            go(if (first) null else wifi).also { direct = !first }
        }
    }
}

object Finder {
    private const val PORT = 9796
    private const val SYNC = 9797
    private const val PROWLARR = 9696

    fun question(nonce: String): ByteArray = JSONObject().put("cinescout", "find").put("x", nonce).toString().toByteArray()

    fun proof(key: String, text: String): String = Mac.getInstance("HmacSHA256").run {
        init(SecretKeySpec(ByteArray(32) { key.substring(it * 2, it * 2 + 2).toInt(16).toByte() }, "HmacSHA256")); doFinal(text.toByteArray()).joinToString("") { "%02x".format(it) }
    }

    fun read(answer: String, from: String, nonce: String, key: String): Computer? = try {
        val o = JSONObject(answer)
        val server = o.optInt("server"); val sync = o.optInt("sync")
        if (o.optString("cinescout") != "here" || !NetEngine.isHome(from) || server !in 0..65535 || sync !in 0..65535) null
        else Computer(o.optString("name").filterNot(Char::isISOControl).take(40), from, server, sync, key.isNotEmpty() && proof(key, "$nonce|$server|$sync") == o.optString("proof"))
    } catch (_: JSONException) { null }

    private fun addresses(): List<Pair<Inet4Address, InetAddress?>> = try {
        NetworkInterface.getNetworkInterfaces()?.toList().orEmpty().filter { it.isUp && !it.isLoopback && !it.name.startsWith("tun") && !it.name.startsWith("rmnet") && !it.name.startsWith("ccmni") }
            .flatMap { i -> i.interfaceAddresses.mapNotNull { a -> (a.address as? Inet4Address)?.takeIf { NetEngine.isHome(it.hostAddress ?: "") && !it.isLinkLocalAddress }?.let { it to a.broadcast } } }
    } catch (_: IOException) { emptyList() }

    /**
     * Calls into the home network. When nobody answers (some routers don't pass such calls on), it knocks on every
     * address of the home, where it also sees a Prowlarr without CineScout.
     */
    suspend fun find(key: String, extra: List<InetAddress> = emptyList(), knocks: Boolean = true): List<Computer> {
        val mine = addresses()
        DebugLog.write("home", "looking for the computer from ${mine.joinToString { it.first.hostAddress ?: "?" }}, VPN ${Lan.vpn()}")
        val called = runInterruptible(Dispatchers.IO) { call(key, mine.mapNotNull { it.second } + extra) }
        val all = called.ifEmpty { if (knocks) knock(key, mine.map { it.first }) else emptyList() }
        DebugLog.write("home", "found " + if (all.isEmpty()) "nothing" else all.joinToString { "${it.name} at ${it.address}, Prowlarr ${it.server}, sync ${it.sync}, ours ${it.trusted}" })
        return all.sortedByDescending { it.trusted }
    }

    private fun nonce() = ByteArray(12).also { SecureRandom().nextBytes(it) }.joinToString("") { "%02x".format(it) }

    private fun call(key: String, to: List<InetAddress>): List<Computer> {
        val x = nonce(); val q = question(x)
        val found = LinkedHashMap<String, Computer>()
        val s = try { DatagramSocket() } catch (_: IOException) { return emptyList() }
        s.use {
            try { Lan.network()?.bindSocket(s) } catch (e: IOException) { DebugLog.error("home", "the call goes the normal way", e) }
            s.broadcast = true; s.soTimeout = 150
            val all = (to + InetAddress.getByName("255.255.255.255")).distinct()
            val b = ByteArray(1500); val began = System.nanoTime(); var next = 0L
            while (true) {
                val t = (System.nanoTime() - began) / 1_000_000
                if (t > 1800 || (found.isNotEmpty() && t > 700)) break
                if (t >= next) { all.forEach { a -> try { s.send(DatagramPacket(q, q.size, a, PORT)) } catch (e: IOException) { if (next == 0L) DebugLog.error("home", "call to ${a.hostAddress}", e) } }; next = t + 400 }
                try {
                    val p = DatagramPacket(b, b.size); s.receive(p)
                    read(String(b, 0, p.length), p.address.hostAddress ?: "", x, key)?.let { c -> found[c.address] = c }
                } catch (_: SocketTimeoutException) { } catch (_: IOException) { }
            }
        }
        // a computer with two cards can answer twice
        return found.values.distinctBy { it.name + it.server + it.sync }
    }

    private suspend fun knock(key: String, mine: List<Inet4Address>): List<Computer> = coroutineScope {
        val wifi = Lan.network()
        val io = Dispatchers.IO.limitedParallelism(48)
        val hosts = mine.take(2).flatMap { a -> val b = a.address; (1..254).map { InetAddress.getByAddress(byteArrayOf(b[0], b[1], b[2], it.toByte())).hostAddress!! } }.distinct()
        fun opens(h: String, port: Int): Boolean = try { Socket().use { s -> try { wifi?.bindSocket(s) } catch (_: IOException) { }; s.connect(InetSocketAddress(h, port), 400); true } } catch (_: IOException) { false }
        hosts.map { h -> async(io) {
            if (opens(h, SYNC)) ask(h, SYNC, key)?.let { return@async it }
            if (opens(h, PROWLARR) && isProwlarr(h)) Computer("Prowlarr", h, PROWLARR, 0, false) else null
        } }.awaitAll().filterNotNull()
    }

    /** Is the computer that has our key at its home address now? */
    fun knows(p: Peer): Boolean = ask(p.address.substringBefore(':'), p.address.substringAfter(':').toIntOrNull() ?: SYNC, p.key)?.trusted == true

    private fun ask(h: String, port: Int, key: String): Computer? = try {
        val x = nonce(); val (code, b) = post("http://$h:$port/find", question(x), 3000)
        if (code == 200) read(String(b), h, x, key) else null
    } catch (_: IOException) { null }

    private fun isProwlarr(h: String): Boolean = try {
        val c = Lan.open("http://$h:$PROWLARR/login", 1500) { readTimeout = 4000 }
        try { c.responseCode == 200 && c.inputStream.use { String(it.readNBytes2(20_000)) }.contains("Prowlarr") } finally { c.disconnect() }
    } catch (_: IOException) { false }

    private fun java.io.InputStream.readNBytes2(most: Int): ByteArray { val b = ByteArray(most); var n = 0; while (n < most) { val k = read(b, n, most - n); if (k < 0) break; n += k }; return b.copyOf(n) }

    private fun post(url: String, body: ByteArray, wait: Int): Pair<Int, ByteArray> {
        val c = Lan.open(url, 4000) { requestMethod = "POST"; doOutput = true; readTimeout = wait; setFixedLengthStreamingMode(body.size) }
        try {
            c.outputStream.use { it.write(body) }
            val code = c.responseCode
            return code to (if (code == 200) c.inputStream.use { it.readBytes() } else ByteArray(0))
        } finally { c.disconnect() }
    }

    fun digits(phone: ByteArray, computer: ByteArray): String {
        val h = MessageDigest.getInstance("SHA-256").digest("digits".toByteArray() + phone + computer)
        return "%06d".format(((h[0].toLong() and 255 shl 24) or (h[1].toLong() and 255 shl 16) or (h[2].toLong() and 255 shl 8) or (h[3].toLong() and 255)) % 1_000_000)
    }

    fun codeProof(key: String, digits: String) = proof(key, "code|$digits")

    /** Connects with the four digits that the computer shows. They never travel: only the proof that this side knows them does. */
    suspend fun byCode(c: Computer, digits: String): String = withContext(Dispatchers.IO) {
        val mine = KeyPairGenerator.getInstance("EC").apply { initialize(ECGenParameterSpec("secp256r1")) }.generateKeyPair()
        val base = "http://${c.address}:${c.sync}"
        fun ask(path: String, o: JSONObject): ByteArray {
            val (code, b) = post("$base/$path", o.toString().toByteArray(), 15_000)
            when (code) { 200 -> return b; 403 -> throw CodeWrong(); 410 -> throw CodeGone(); else -> throw IOException("HTTP $code") }
        }
        try {
            val o = JSONObject(String(ask("code1", JSONObject().put("n", Build.MODEL ?: "Android").put("p", Base64.getEncoder().encodeToString(mine.public.encoded)))))
            val their = KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(Base64.getDecoder().decode(o.getString("p"))))
            val z = KeyAgreement.getInstance("ECDH").run { init(mine.private); doPhase(their, true); generateSecret() }
            val key = MessageDigest.getInstance("SHA-256").digest(z + "cinescout-code".toByteArray()).joinToString("") { "%02x".format(it) }
            SyncCrypt.open(key, ask("code2", JSONObject().put("id", o.getString("id")).put("m", codeProof(key, digits))), "cinescout-code")
        } catch (e: JSONException) { throw IOException(e) } catch (e: GeneralSecurityException) { throw IOException(e) } catch (e: IllegalArgumentException) { throw IOException(e) }
    }

    /**
     * Connects without a QR code. Both screens show the same six digits; the person compares them and says yes on the
     * computer. Returns the text of the QR code, null when the answer was no.
     */
    suspend fun pair(c: Computer, show: (String) -> Unit): String? = withContext(Dispatchers.IO) {
        val b64 = Base64.getEncoder()
        val mine = KeyPairGenerator.getInstance("EC").apply { initialize(ECGenParameterSpec("secp256r1")) }.generateKeyPair()
        val my = mine.public.encoded; val salt = ByteArray(16).also { SecureRandom().nextBytes(it) }
        val promise = MessageDigest.getInstance("SHA-256").digest(my + salt).joinToString("") { "%02x".format(it) }
        val base = "http://${c.address}:${c.sync}"
        val (code, a) = post("$base/pair1", JSONObject().put("n", Build.MODEL ?: "Android").put("c", promise).toString().toByteArray(), 10_000)
        if (code == 429) throw PairBusy()
        if (code != 200) throw IOException("HTTP $code")
        try {
            val o = JSONObject(String(a)); val their = Base64.getDecoder().decode(o.getString("p"))
            ensureActive()
            show(digits(my, their))
            val (code2, b) = post("$base/pair2", JSONObject().put("id", o.getString("id")).put("p", b64.encodeToString(my)).put("r", salt.joinToString("") { "%02x".format(it) }).toString().toByteArray(), 110_000)
            if (code2 == 403) return@withContext null
            if (code2 != 200) throw IOException("HTTP $code2")
            val z = KeyAgreement.getInstance("ECDH").run { init(mine.private); doPhase(KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(their)), true); generateSecret() }
            val key = MessageDigest.getInstance("SHA-256").digest(z + "cinescout-pair".toByteArray()).joinToString("") { "%02x".format(it) }
            SyncCrypt.open(key, b, "cinescout-pair")
        } catch (e: JSONException) { throw IOException(e) } catch (e: GeneralSecurityException) { throw IOException(e) } catch (e: IllegalArgumentException) { throw IOException(e) }
    }
}

class PairBusy : IOException()
class CodeWrong : IOException()
/** The computer shows no digits, or they are too old or used. */
class CodeGone : IOException()
