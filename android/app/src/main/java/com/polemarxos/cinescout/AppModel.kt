package com.polemarxos.cinescout

import android.app.Application
import android.content.Intent
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.FileProvider
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.net.SocketTimeoutException

enum class Link { NONE, BUSY, OK, WARN, ERROR }

class AppModel(app: Application) : AndroidViewModel(app) {
    private val ctx get() = getApplication<Application>()
    private val file = File(app.filesDir, "list.json")
    private val prefs = app.getSharedPreferences("cinescout", 0)

    val items = mutableStateListOf<MediaItem>()
    val results = mutableStateMapOf<String, List<Release>>()
    var server by mutableStateOf<Server?>(null)
    var link by mutableStateOf(Link.NONE)
    var linkText by mutableStateOf("")
    var quality by mutableStateOf(prefs.getInt("quality", 1080)); private set
    var progress by mutableStateOf<Pair<Int, Int>?>(null)
    var progressText by mutableStateOf("")
    private var msg by mutableStateOf<String?>(null)
    var message: String?
        get() = msg
        set(v) { if (v != null) DebugLog.write("told", v); msg = v }
    var working by mutableStateOf(false)
    /** The title whose page is open. It may or may not be in the list. */
    var opened by mutableStateOf<MediaItem?>(null)
    val about = mutableStateMapOf<String, Entry>()
    /** By title, see seriesKey. */
    val infos = mutableStateMapOf<String, TitleInfo>()
    val foundIds = mutableStateMapOf<String, String>()
    /** 0 = what can be watched, 1 = details, 2 = pictures, 3 = reviews */
    var titlePage by mutableStateOf(0)

    suspend fun idOf(it: MediaItem): String = it.imdb.ifEmpty {
        val k = seriesKey(it)
        foundIds[k] ?: try { Catalog.findImdb(it).also { x -> foundIds[k] = x } } catch (_: IOException) { "" } catch (_: JSONException) { "" }
    }

    /** How long the film is, 0 = not known, -1 = the length doesn't count. */
    fun minutes(it: MediaItem) = if (it.series) -1 else Fakes.minutes(infos[seriesKey(it)]?.runtime ?: "")
    fun fake(it: MediaItem, r: Release) = if (r.title in Fakes.seen) "seen" else Fakes.sign(r, it.series, minutes(it), infos[seriesKey(it)]?.onlyCinema == true)

    suspend fun loadInfo(it: MediaItem) {
        val k = seriesKey(it)
        if (offline || k in infos) return
        try {
            val id = it.imdb.ifEmpty { foundIds[k] ?: Catalog.findImdb(it).also { x -> foundIds[k] = x } }
            infos[k] = if (id.isEmpty()) TitleInfo() else TitleInfos.load(it.series, id, ctx.getString(R.string.lang) == "el", choices.tmdb)
        } catch (_: IOException) { if (titlePage != 0) message = text(R.string.e_net) } catch (_: JSONException) { infos[k] = TitleInfo() }
    }

    fun changeTmdb(key: String) { if (key.trim() != choices.tmdb) { choices.tmdb = key; infos.clear() } }
    val wall = mutableStateListOf<Entry>()
    var wallSeries by mutableStateOf(false)
    var wallList by mutableStateOf(0)
    var wallGenre by mutableStateOf(-1)
    var wallSearch by mutableStateOf("")
    var wallBusy by mutableStateOf(false)
    var wallError by mutableStateOf(false)
    var wallKey by mutableStateOf(0)
    var offline = false

    val version: String = app.packageManager.getPackageInfo(app.packageName, 0).versionName ?: "0"
    var update by mutableStateOf<Update?>(null)
    var updating by mutableStateOf<Float?>(null)
    private var looked = 0L

    fun lookForUpdate(asked: Boolean) {
        val now = android.os.SystemClock.elapsedRealtime()
        if (offline || (looked > 0 && now - looked < 1_800_000 && !asked)) return
        looked = now
        viewModelScope.launch {
            try { update = Updater.check(version); if (asked && update == null) message = text(R.string.up_newest) }
            catch (e: CancellationException) { throw e } catch (e: Exception) { looked = 0; DebugLog.error("update", "check", e); if (asked) message = explain(e) }
        }
    }

    fun install(u: Update) {
        if (updating != null) return
        updating = 0f
        viewModelScope.launch {
            UpdateReceiver.told = { message = it }
            try {
                Updater.tidy(ctx)
                if (Updater.narrow(ctx)) { NetEngine.sweep(); withContext(Dispatchers.IO) { coil.Coil.imageLoader(ctx).diskCache?.clear() } }
                if (!Updater.narrow(ctx)) ctx.startActivity(Updater.download(ctx, u) { updating = it })
                else { Updater.install(ctx, u, true, { updating = it }); message = text(R.string.up_closes) }
            }
            catch (e: CancellationException) { throw e } catch (e: Exception) { DebugLog.error("update", "install of ${u.version}", e); message = if ("space" in (e.message ?: "") || ctx.cacheDir.usableSpace < 300_000_000) text(R.string.up_space) else text(R.string.up_failed, e.message ?: "") }
            updating = null
        }
    }

    fun changeAuto(on: Boolean) { choices.autoUpdate = on; UpdateWorker.plan(ctx, on) }

    private val netPrefs = app.getSharedPreferences("network", 0)
    var wgText by mutableStateOf(netPrefs.getString("wg", "") ?: ""); private set
    var wgOn by mutableStateOf(netPrefs.getBoolean("on", false)); private set
    /** null = not known yet */
    var netUp by mutableStateOf<Boolean?>(null)
    var netBusy by mutableStateOf(false)
    var netNote by mutableStateOf("")
    var netGood by mutableStateOf(false)

    fun takeWg(t: String): Boolean {
        val ok = t.contains("[Interface]", true) && t.contains("[Peer]", true)
        netGood = false
        if (ok) { wgText = t.trim(); netPrefs.edit().putString("wg", wgText).apply(); netNote = ""; if (wgOn) switchNet(true) } else netNote = text(R.string.wg_not)
        return ok
    }

    fun loadWg(uri: Uri) {
        viewModelScope.launch {
            val t = try { withContext(Dispatchers.IO) { ctx.contentResolver.openInputStream(uri)?.use { s -> val b = ByteArray(100_000); var n = 0; while (n < b.size) { val k = s.read(b, n, b.size - n); if (k < 0) break; n += k }; String(b, 0, n) } } } catch (_: IOException) { null }
            takeWg(t ?: "")
        }
    }

    /** The choice stays on even if the tunnel fails, so nothing leaves outside it. */
    fun switchNet(on: Boolean) {
        if (on && wgText.isEmpty()) { netNote = text(R.string.wg_first); netGood = false; return }
        if (netBusy) return
        wgOn = on; netUp = null; netBusy = true; netGood = false; netNote = text(R.string.connecting)
        netPrefs.edit().putBoolean("on", on).commit()
        viewModelScope.launch {
            NetEngine.use(if (on) wgText else "")
            try {
                netNote = text(R.string.net_ok, NetEngine.check()); netGood = true; if (on) netUp = true
                loadWall(true)
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                netNote = (if (e is NetException && e.code.length in 1..11 && e.code != "start") netText(ctx, e) else text(R.string.net_fail)) + if (on) "\n" + text(R.string.net_closed) else ""
            }
            netBusy = false
        }
    }
    private var wallPart = 0
    private var wallEnd = false
    private var wallJob: Job? = null
    private var job: Job? = null
    private var linkJob: Job? = null

    /** When the app comes back: what did not load is tried again. */
    fun wake() {
        seen++; awake = true
        if (offline) return
        if (!swept) viewModelScope.launch { NetEngine.sweep() }
        swept = true
        syncSoon(300)
        lookByItself()
        lookForUpdate(false)
        EpisodeWorker.plan(getApplication(), choices.alerts); UpdateWorker.plan(ctx, choices.autoUpdate)
        if (link == Link.ERROR) connect() else moved(0)
        if (wallError && wall.isEmpty()) loadWall(true)
        Downloads.start()
    }

    fun metered(): Boolean = ctx.getSystemService(android.net.ConnectivityManager::class.java).isActiveNetworkMetered

    fun download(item: MediaItem, r: Release) = act { p ->
        if (Downloads.find(item) != null) return@act text(R.string.dl_already)
        Downloads.add(item, r.title, p.resolve(r))
        markSent(item); text(R.string.dl_started)
    }

    val choices = Choices(app)
    companion object {
        fun parseList(json: String): List<MediaItem> {
            val a = JSONArray(json)
            return (0 until a.length()).map { a.getJSONObject(it) }.map {
                MediaItem(it.getString("t"), it.optString("a"), it.optInt("y"), it.optBoolean("s"), it.optString("i"), it.optInt("sn"), it.optInt("ep"), Status.entries.getOrElse(it.optInt("st")) { Status.WAITING })
            }
        }
    }

    // ---- the computer in the home network
    val computers = mutableStateListOf<Computer>()
    var finding by mutableStateOf(false)
    var searched by mutableStateOf(false)
    /** Asks "is this your computer?" once, when one was found by itself. */
    var offer by mutableStateOf<Computer?>(null)
    /** The six digits while the computer waits for an answer; "" = still connecting. */
    var digits by mutableStateOf<String?>(null)
    private var pairJob: Job? = null
    @Volatile private var pairTurn = 0
    private var followed = 0L
    private var offered = false

    /** A Prowlarr answers, but CineScout is not open on that computer, so there is nobody who could hand over the settings. */
    var closed by mutableStateOf<Computer?>(null)
    private var told = false
    private var seeking: Job? = null

    /**
     * Without a server the app keeps looking while it is open, until a computer was offered. One try is not enough: the Wi-Fi may
     * still connect, or CineScout is opened on the computer only afterwards. Every address is asked only now and then.
     */
    private fun lookByItself() {
        if (server != null || offered || seeking?.isActive == true) return
        seeking = viewModelScope.launch {
            var n = 0
            while (awake && server == null && !offered) {
                if (Lan.home() && !finding && !coding && digits == null) {
                    val l = Finder.find(peer?.key ?: "", knocks = n % 4 == 0)
                    if (!awake || server != null || digits != null || coding) { delay(3000); continue }
                    val c = l.firstOrNull { it.sync > 0 }
                    if (c != null) { offered = true; closed = null; computers.clear(); computers.addAll(l); offer = c }
                    else if (!told) l.firstOrNull { it.server > 0 }?.let { told = true; closed = it }
                    n++
                }
                delay(if (n < 8) 6_000 else 30_000)
            }
        }
    }

    fun look() {
        if (finding || offline) return
        finding = true
        viewModelScope.launch {
            try {
                val l = Finder.find(peer?.key ?: "")
                computers.clear(); computers.addAll(l)
            } finally { finding = false; searched = true }
        }
    }

    private var moving: Job? = null

    /** Wi-Fi went away or came back: home address or the one from outside? */
    fun moved(wait: Long = 1500) {
        if (offline || !awake || (server?.out.isNullOrEmpty() && peer?.out.isNullOrEmpty())) return
        moving?.cancel()
        moving = viewModelScope.launch {
            delay(wait)
            val other = Way.decide(server, peer)
            if (other || link == Link.ERROR) { connect(); syncSoon(300) }
        }
    }

    /** The router can give the computer another address. Only one that proves it has our key is followed by itself. */
    private fun follow() {
        val p = peer
        if (finding || offline || !awake || !Lan.home() || System.currentTimeMillis() - followed < 45_000) return
        followed = System.currentTimeMillis(); finding = true
        viewModelScope.launch {
            try {
                val l = Finder.find(p?.key ?: ""); computers.clear(); computers.addAll(l)
                val c = l.firstOrNull { it.trusted }
                val host = server?.let { runCatching { java.net.URI(it.url).host }.getOrNull() } ?: ""
                if (c != null && p != null) {
                    if (c.sync > 0 && p.address != "${c.address}:${c.sync}") { DebugLog.write("home", "the computer is now at ${c.address}"); pair(p.copy(address = "${c.address}:${c.sync}")) }
                    // the server moves along only when it was on that same computer
                    val s = server
                    if (s != null && c.server > 0 && host == p.address.substringBefore(':') && (host != c.address || link == Link.ERROR)) {
                        val path = runCatching { java.net.URI(s.url).path }.getOrNull() ?: ""
                        val fresh = s.copy(url = "http://${c.address}:${c.server}$path")
                        if (fresh != s) connect(fresh)
                    }
                } else if (server != null && link == Link.ERROR && NetEngine.isHome(host) && !offered) {
                    l.firstOrNull { it.server > 0 && it.address != host }?.let { offered = true; offer = it }
                }
            } finally { finding = false; searched = true }
        }
    }

    /** With CineScout on the computer: six digits and a yes there. With a bare Prowlarr: the key that we already have. */
    fun join(c: Computer) {
        offer = null
        if (c.sync == 0) { server?.let { connect(it.copy(url = "http://${c.address}:${c.server}")) }; return }
        digits = ""
        val turn = ++pairTurn
        pairJob?.cancel()
        pairJob = viewModelScope.launch {
            try {
                val t = Finder.pair(c) { if (turn == pairTurn) digits = it }
                if (t == null) message = text(R.string.fi_no)
                else {
                    val srv = Server.fromCode(t); val p = Peer.fromCode(t)
                    DebugLog.hide(srv?.key ?: ""); DebugLog.hide(p?.key ?: "")
                    takeTmdb(t)
                    if (p != null) pair(p)
                    if (srv != null) connect(srv)
                    message = text(R.string.fi_yes, c.name)
                }
            } catch (e: CancellationException) { throw e } catch (_: PairBusy) { message = text(R.string.fi_busy) } catch (e: IOException) { DebugLog.error("home", "connecting to ${c.address}", e); message = text(R.string.fi_failed); offered = false; lookByItself() } finally { if (turn == pairTurn) digits = null }
        }
    }

    /** The dialog for the four digits: open, busy, what went wrong, and whether the address of the computer is needed. */
    var coding by mutableStateOf(false)
    var codeBusy by mutableStateOf(false)
    var codeNote by mutableStateOf("")
    var codeAddress by mutableStateOf(false)

    /** Finds the computers of the home network by itself and shows them the four digits that the person read on one of them. */
    fun joinCode(digits: String, address: String) {
        if (codeBusy || digits.length != 4) return
        codeBusy = true; codeNote = ""
        viewModelScope.launch {
            try {
                val typed = address.trim()
                val all = if (typed.isNotEmpty()) listOf(Computer(typed, typed.substringBefore(':'), 0, typed.substringAfter(':', "").toIntOrNull() ?: 9797, false)) else Finder.find(peer?.key ?: "").filter { it.sync > 0 }
                if (all.isEmpty()) { codeAddress = true; codeNote = text(R.string.co_none); return@launch }
                var note = R.string.fi_failed
                for (c in all) try {
                    val t = Finder.byCode(c, digits)
                    val srv = Server.fromCode(t); val p = Peer.fromCode(t)
                    DebugLog.hide(srv?.key ?: ""); DebugLog.hide(p?.key ?: "")
                    takeTmdb(t); if (p != null) pair(p); if (srv != null) connect(srv)
                    coding = false; offer = null; message = text(R.string.fi_yes, c.name)
                    return@launch
                } catch (_: CodeWrong) { note = R.string.co_wrong } catch (_: CodeGone) { if (note != R.string.co_wrong) note = R.string.co_gone } catch (e: IOException) { DebugLog.error("home", "four digits at ${c.address}", e) }
                codeNote = text(note)
            } finally { codeBusy = false }
        }
    }

    /** The computer's keys of TMDB and SubDL come along with the connection. */
    fun takeTmdb(code: String) {
        Regex("[?&]b=([^&]+)").find(code)?.let { choices.subdl = java.net.URLDecoder.decode(it.groupValues[1], "UTF-8") }
        Regex("[?&]t=([^&]+)").find(code)?.let { changeTmdb(java.net.URLDecoder.decode(it.groupValues[1], "UTF-8")) }
    }

    fun stopJoin() { pairTurn++; pairJob?.cancel(); digits = null }

    fun about() = listOf("server ${server?.url ?: "none"} · outside ${server?.out} · away ${Way.away} · $linkText", "sync ${peer?.address ?: "none"} · $syncText", "WireGuard $wgOn up $netUp · VPN on the phone ${Lan.vpn()} · home network ${Lan.home()}",
        "list ${items.size} · continue ${Library.entries.size} · downloads " + Downloads.items.joinToString { "${it.state} ${it.percent}% ${it.code} ${it.detail}" }, "found: " + computers.joinToString { "${it.name} ${it.address}" }).joinToString("\n")

    // ---- sync with the computer
    var peer by mutableStateOf(prefs.getString("peer", "")!!.let { if (it.isEmpty()) null else Peer(it, prefs.getString("peerKey", "")!!, prefs.getString("peerOut", "")!!) }); private set
    var syncText by mutableStateOf("")
    var syncGood by mutableStateOf(false)
    private var syncLoop: Job? = null
    private var syncing = false

    fun pair(p: Peer?) {
        peer = p; syncText = ""
        prefs.edit().putString("peer", p?.address ?: "").putString("peerKey", p?.key ?: "").putString("peerOut", p?.out ?: "").apply()
        if (p != null) syncSoon(0)
    }

    fun syncSoon(wait: Long = 3000) {
        if (peer == null || offline || !awake) return
        syncLoop?.cancel()
        syncLoop = viewModelScope.launch { delay(wait); while (true) { syncNow(); delay(60_000) } }
    }

    private suspend fun syncNow() {
        val p = peer ?: return
        if (syncing) return
        syncing = true
        try {
            if (Sync.trade(p, items)) { seen++; writeList() }
            syncGood = true; syncText = text(R.string.sy_done, java.time.LocalTime.now().format(java.time.format.DateTimeFormatter.ofLocalizedTime(java.time.format.FormatStyle.SHORT)))
        } catch (_: SyncRefused) { DebugLog.write("sync", "refused"); syncGood = false; syncText = text(R.string.sy_refused) } catch (e: IOException) { DebugLog.error("sync", "no answer from ${p.address}", e); syncGood = false; syncText = text(R.string.sy_away); if (p.out.isEmpty()) follow() else moved(0) } finally { syncing = false }
    }

    private var awake = false
    fun sleep() { awake = false; syncLoop?.cancel() }

    // ---- continue watching

    /** Plays the downloaded file, or the same release as last time; otherwise opens the results. */
    fun goOn(e: ContinueEntry, start: (PlayRequest) -> Unit) {
        val kept = Downloads.find(e.item)
        viewModelScope.launch {
            val next = following(e.item)
            if (kept?.state == Load.DONE) { start(PlayRequest(e.item, Release("", 0, "", kept.release, 0, 0, 0), null, kept.file, kept.subs, next)); return@launch }
            val t = withContext(Dispatchers.IO) { Library.target(e) }
            if (t != null && wgOn && netUp != true) message = text(R.string.net_down)
            else if (t != null) start(PlayRequest(e.item, Release("", 0, "", e.release, 0, 0, 0), t, following = next))
            else { opened = items.firstOrNull { it.key == e.item.key } ?: e.item; direct(opened!!) }
        }
    }
    /** The episode after the one that was playing (was.following). From the same torrent when that is a whole season, otherwise the best release is looked for. */
    fun playNext(was: PlayRequest, start: (PlayRequest) -> Unit) {
        val n = was.following ?: return
        viewModelScope.launch {
            val after = following(n); val kept = Downloads.find(n)
            fun by(title: String) = Release("", 0, "", title, 0, 0, 0)
            fun page() { opened = items.firstOrNull { it.key == n.key } ?: n; direct(opened!!) }
            when {
                kept?.state == Load.DONE && java.io.File(kept.file).exists() -> start(PlayRequest(n, by(kept.release), null, kept.file, kept.subs, after))
                wgOn && netUp != true -> message = text(R.string.net_down)
                was.target != null && n.season == was.item.season && Chooser.wholeSeason(was.release.title, n.season) -> start(PlayRequest(n, was.release, was.target, following = after))
                server == null -> page()
                else -> try {
                    message = text(R.string.nx_looking, n.display)
                    val p = Prowlarr(server!!)
                    val l = results[n.key] ?: p.search(n, quality).also { results[n.key] = it }
                    val r = Chooser.best(l, false) ?: Chooser.best(l, true)
                    if (r == null) page() else start(PlayRequest(n, r, p.resolve(r), following = after))
                } catch (e: CancellationException) { throw e } catch (e: Exception) { DebugLog.error("player", "next episode", e); page() }
            }
        }
    }

    /** The series whose page opens at the results of one episode and not at the list of episodes. */
    var directFor = ""; private set
    var directCount by mutableStateOf(0); private set
    fun direct(it: MediaItem) { titlePage = 0; directFor = seriesKey(it); directCount++ }
    fun closeTitle() { opened = null; titlePage = 0; directFor = "" }

    suspend fun following(it: MediaItem): MediaItem? {
        if (!it.series) return null
        kotlinx.coroutines.withTimeoutOrNull(6000) { loadEpisodes(it) }
        return Catalog.following(episodes[seriesKey(it)].orEmpty(), it.season, it.episode, java.time.Instant.now())?.let { e -> it.copy(season = e.season, episode = e.number, status = Status.WAITING) }
    }

    // ---- a whole season

    class SeasonPlan(val name: String, val parts: List<Pair<MediaItem, Release>>, val pack: Target?, val missing: Int, val size: Long)
    var plan by mutableStateOf<SeasonPlan?>(null)

    fun planSeason(item: MediaItem, season: Int) {
        val s = server ?: run { message = text(R.string.no_server); return }
        if (job?.isActive == true) return
        val now = java.time.Instant.now()
        val todo = episodes[seriesKey(item)].orEmpty().filter { it.season == season && (it.aired == null || it.aired <= now) }.map { item.copy(season = it.season, episode = it.number, status = Status.WAITING) }.filter { Downloads.find(it) == null }
        if (todo.isEmpty()) { message = text(R.string.se_have); return }
        job = viewModelScope.launch {
            try {
                val p = Prowlarr(s); val whole = item.copy(season = season, episode = 0)
                progress = 0 to todo.size + 1; progressText = text(R.string.se_looking)
                val pack = if (todo.size > 1) Chooser.best(p.search(whole, quality), true) else null
                val parts = if (pack != null) todo.map { it to pack } else todo.mapIndexedNotNull { i, e ->
                    progress = i + 1 to todo.size + 1; progressText = text(R.string.searching, i + 1, todo.size, e.display)
                    Chooser.best(p.search(e, quality), false)?.let { e to it }
                }
                if (parts.isEmpty()) message = text(R.string.se_none)
                else plan = SeasonPlan(whole.display, parts, pack?.let { p.resolve(it) }, todo.size - parts.size, pack?.size ?: parts.sumOf { it.second.size })
            } catch (e: CancellationException) { throw e } catch (e: Exception) { message = explain(e) } finally { progress = null }
        }
    }

    fun downloadPlan(x: SeasonPlan) = act { p ->
        var bad = 0
        for ((e, r) in x.parts) try { Downloads.add(e, r.title, x.pack ?: p.resolve(r)) } catch (_: IOException) { bad++ } catch (_: ProwlarrException) { bad++ }
        text(R.string.se_started, x.parts.size - bad) + if (bad > 0) " " + text(R.string.se_bad, bad) else ""
    }

    private val watcher = object : android.net.ConnectivityManager.NetworkCallback() {
        override fun onAvailable(n: android.net.Network) { viewModelScope.launch { moved() } }
        override fun onLost(n: android.net.Network) { viewModelScope.launch { moved() } }
    }
    override fun onCleared() { getApplication<Application>().getSystemService(android.net.ConnectivityManager::class.java).unregisterNetworkCallback(watcher) }

    init {
        NetEngine.setUp(app)
        listOf(prefs.getString("key", ""), prefs.getString("peerKey", ""), prefs.getString("tmdb", ""), prefs.getString("subdl", "")).forEach { DebugLog.hide(it ?: "") }
        Regex("(?im)^\\s*(?:PrivateKey|PresharedKey|PublicKey)\\s*=\\s*(\\S+)").findAll(wgText).forEach { DebugLog.hide(it.groupValues[1]) }
        Downloads.setUp(app)
        app.getSystemService(android.net.ConnectivityManager::class.java).registerDefaultNetworkCallback(watcher)
        Library.setUp(app); Sync.setUp(app)
        Catalog.languages = choices.languages; Catalog.subdl = choices.subdl
        Library.changed = { seen++; Sync.track(items); syncSoon() }
        Downloads.finished = { d -> update(d.item.key) { it.copy(status = Status.READY) }; save(); message = text(R.string.dl_ready, d.item.display) }
        viewModelScope.launch {
            while (true) {
                if (NetEngine.on) netUp = try { NetEngine.up() } catch (e: CancellationException) { throw e } catch (_: Exception) { false }
                delay(if (netUp == true) 8000 else 2500)
            }
        }
        try {
            if (file.exists()) {
                items += parseList(file.readText())
            }
        } catch (_: JSONException) { } catch (_: IOException) { }
        val u = prefs.getString("url", "") ?: ""
        if (u.isNotEmpty()) { server = Server(u, prefs.getString("key", "") ?: "", prefs.getString("out", "") ?: ""); connect() }
    }

    private fun save() { writeList(); Sync.track(items); syncSoon() }

    private fun writeList() {
        val a = JSONArray()
        items.forEach { a.put(JSONObject().put("t", it.title).put("a", it.altTitle).put("y", it.year).put("s", it.series).put("i", it.imdb).put("sn", it.season).put("ep", it.episode).put("st", it.status.ordinal)) }
        val tmp = File(file.path + ".tmp")
        try { tmp.writeText(a.toString()); tmp.renameTo(file) } catch (e: IOException) { message = e.message }
    }

    fun text(id: Int, vararg a: Any): String = ctx.getString(id, *a)

    fun explain(e: Exception): String = when (e) {
        is NetException -> netText(ctx, e)
        is ProwlarrException -> when (e.code) {
            0 -> text(R.string.e_link)
            401, 403 -> text(R.string.e_key)
            404 -> text(R.string.e_404)
            else -> text(R.string.e_code, e.code)
        } + if (e.message.isNullOrBlank()) "" else " (${e.message})"
        is SocketTimeoutException -> text(R.string.e_slow)
        is IOException -> text(R.string.e_net)
        else -> e.message ?: e.javaClass.simpleName
    }

    fun connect(s: Server? = server, done: (Boolean) -> Unit = {}) {
        if (s == null) return
        linkJob?.cancel()
        link = Link.BUSY; linkText = text(R.string.connecting)
        linkJob = viewModelScope.launch {
            try {
                if (s.out.isNotEmpty()) Way.decide(s, peer)
                val p = Prowlarr(s)
                val v = p.version(); val n = p.count("indexer")
                server = s
                prefs.edit().putString("url", s.url).putString("key", s.key).putString("out", s.out).apply()
                link = if (n == 0) Link.WARN else Link.OK
                linkText = if (n == 0) text(R.string.no_indexers, v) else text(R.string.connected, v, n)
                if (Way.away && s.out.isNotEmpty()) linkText += " · " + text(R.string.out_now)
                done(true)
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                DebugLog.error("prowlarr", "not connected", e)
                link = Link.ERROR; linkText = explain(e); done(false)
                if (e is IOException && e !is NetException) follow()
            }
        }
    }

    fun changeQuality(q: Int) {
        quality = q; prefs.edit().putInt("quality", q).apply()
        results.keys.toList().forEach { k -> results[k] = results.getValue(k).sortedByDescending { Matcher.rank(it, q) } }
    }

    fun loadUri(uri: Uri) {
        viewModelScope.launch {
            try {
                val found = withContext(Dispatchers.IO) {
                    val b = ctx.contentResolver.openInputStream(uri)?.use { s ->
                        val out = ByteArrayOutputStream(); val buf = ByteArray(16384)
                        while (true) {
                            val n = s.read(buf); if (n < 0) break
                            out.write(buf, 0, n)
                            if (out.size() > 20_000_000) throw IOException()
                        }
                        out.toByteArray()
                    } ?: throw IOException()
                    ListParser.parse(ListParser.decode(b))
                }
                add(found)
            } catch (e: CancellationException) { throw e } catch (_: Exception) { message = text(R.string.cant_read) }
        }
    }

    fun add(found: List<MediaItem>) {
        if (found.isEmpty()) { message = text(R.string.nothing_read); return }
        val keys = items.map { it.key }.toHashSet()
        val fresh = found.filter { keys.add(it.key) }
        items.addAll(fresh); save()
        message = text(R.string.added, fresh.size, found.size - fresh.size)
    }

    /** "Remove blank movies": titles that nobody has a poster for are left out of Discover, never of the own list. */
    var hideBlank by mutableStateOf(choices.hideBlank); private set
    fun changeBlank(on: Boolean) { choices.hideBlank = on; hideBlank = on }
    /** Known to have no poster, by IMDb number. */
    val blank = mutableStateMapOf<String, Boolean>()

    /** The order of a search: 0 = best match, 1 = newest first, 2 = oldest first. */
    var foundOrder by mutableStateOf(0)
    private var typing: Job? = null

    /** The search starts by itself when the typing pauses. */
    fun typed(t: String) {
        if (wallSearch.isEmpty() && t.isNotEmpty()) foundOrder = if (wallList == 1) 1 else 0
        wallSearch = t; typing?.cancel()
        typing = viewModelScope.launch { delay(if (t.isBlank()) 0 else 500); loadWall(true) }
    }

    /** Without waiting for more letters. */
    fun findNow() { typing?.cancel(); loadWall(true) }

    fun loadWall(fresh: Boolean) {
        if (offline || (!fresh && (wallBusy || wallEnd))) return
        if (fresh) { wallJob?.cancel(); wall.clear(); wallPart = 0; wallEnd = false; wallKey++ }
        wallBusy = true; wallError = false
        val find = wallSearch.trim()
        wallJob = viewModelScope.launch {
            try {
                val many = wall.size + 40
                do { // a genre has few titles in one year: then the next year comes at once
                    val (l, more) = Catalog.list(wallSeries, if (find.isEmpty()) wallList else foundOrder, Catalog.genres.getOrElse(wallGenre) { "" }, find, wallPart)
                    wallPart++; wallEnd = !more
                    val have = wall.map { it.imdb }.toHashSet()
                    wall.addAll(l.filter { have.add(it.imdb) })
                } while (more && wall.size < many)
                wallBusy = false
            } catch (e: CancellationException) { throw e } catch (_: Exception) { wallBusy = false; wallEnd = true; wallError = true }
        }
    }

    fun openEntry(e: Entry) {
        about[e.imdb] = e
        val n = e.toItem()
        val it = items.firstOrNull { x -> x.key == n.key } ?: n
        directFor = ""; titlePage = 0
        opened = it
    }

    /** By series, see seriesKey. */
    val episodes = mutableStateMapOf<String, List<Episode>>()
    /** Changes when the player closes, so that the ticks are read again. */
    private var swept = false
    var seen by mutableStateOf(0)

    fun seriesKey(it: MediaItem) = it.imdb.ifEmpty { normalize(it.title) + "|" + it.year }
    private fun key(it: MediaItem, e: Episode) = it.copy(season = e.season, episode = e.number).key
    fun watched(it: MediaItem, e: Episode) = Library.watched(key(it, e))
    fun leftAt(it: MediaItem, e: Episode) = Library.position(key(it, e))

    suspend fun loadEpisodes(it: MediaItem) {
        val k = seriesKey(it)
        if (offline || k in episodes) return
        try { episodes[k] = Catalog.episodes(it) } catch (_: IOException) { } catch (_: JSONException) { }
    }

    fun keep(it: MediaItem) { if (items.none { x -> x.key == it.key }) { items.add(it); save(); message = text(R.string.kept) } }

    var askedNotices: Boolean
        get() = prefs.getBoolean("askedNotices", false)
        set(v) = prefs.edit().putBoolean("askedNotices", v).apply()

    /** What CineScout is for and who answers for its use: asked once, before anything else. */
    var agreed by mutableStateOf(prefs.getBoolean("terms", false)); private set
    fun agree() { agreed = true; prefs.edit().putBoolean("terms", true).apply() }

    var noticeSeen: Boolean
        get() = prefs.getBoolean("notice", false)
        set(v) = prefs.edit().putBoolean("notice", v).apply()

    fun remove(it: MediaItem) { items.removeAll { x -> x.key == it.key }; results.remove(it.key); save() }

    fun clear() { stop(); items.clear(); results.clear(); save() }

    private fun update(key: String, f: (MediaItem) -> MediaItem) {
        val i = items.indexOfFirst { it.key == key }
        if (i >= 0) items[i] = f(items[i])
        opened?.let { if (it.key == key) opened = f(it) }
    }

    fun setEpisode(it: MediaItem, season: Int, episode: Int) {
        val n = it.copy(season = season, episode = if (season > 0) episode else 0, status = Status.WAITING)
        if (items.any { x -> x.key == n.key }) { opened = n; return }
        update(it.key) { n }; opened = n; save()
    }

    /** The title that is searched now, by key, and what went wrong with the last one. */
    var looking by mutableStateOf(""); internal set
    var lookError by mutableStateOf<Pair<String, String>?>(null); private set
    /** What the search of the open title has found so far. */
    var soFar by mutableStateOf<Prowlarr.Part?>(null); internal set
    /** The indexers that did not work in the last search of a title, by its key. */
    var broken by mutableStateOf<Pair<String, List<String>>?>(null); internal set
    private var lookJob: Job? = null
    private val lookedAt = HashMap<String, Long>()

    /**
     * Searches the open title when its results are not known yet or are older than half an hour. It waits a moment, so that going quickly
     * through many titles asks the indexers only for the last one. Another title ends the search of the one before.
     */
    fun auto(it: MediaItem, again: Boolean = false) {
        val s = server; val key = it.key
        if (s == null || offline || (it.series && (it.season <= 0 || it.episode <= 0))) { lookJob?.cancel(); looking = ""; soFar = null; return }
        if (!again && (looking == key || (key in results && System.currentTimeMillis() - (lookedAt[key] ?: 0) < 1_800_000))) return
        lookJob?.cancel(); looking = key; lookError = null; soFar = null
        lookJob = viewModelScope.launch {
            try {
                delay(if (again) 0 else 300)
                val r = Prowlarr(s).search(it, quality) { p -> if (looking == key) { soFar = p; broken = key to p.broken } }
                results[key] = r; lookedAt[key] = System.currentTimeMillis()
                val ok = r.any { x -> x.match > 0 }
                update(key) { x -> if (x.status == Status.SENT || x.status == Status.READY) x else x.copy(status = if (ok) Status.FOUND else Status.NOT_FOUND) }
                save()
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                lookError = key to explain(e)
                update(key) { x -> if (x.status == Status.SENT || x.status == Status.READY) x else x.copy(status = Status.FAILED) }
            }
            looking = ""; soFar = null
        }
    }

    /** Only for the pictures. */
    var demoAddress: String? = ""
    internal fun wgOn1() { wgOn = true }

    fun stop() { job?.cancel() }

    fun act(block: suspend (Prowlarr) -> String?) {
        val s = server ?: return
        if (working) return
        working = true
        viewModelScope.launch {
            try { message = block(Prowlarr(s)) } catch (e: CancellationException) { throw e } catch (e: Exception) { message = explain(e) } finally { working = false }
        }
    }

    fun grab(item: MediaItem, r: Release) = act { p ->
        if (p.count("downloadclient") == 0) return@act text(R.string.no_client)
        p.grab(r); markSent(item); text(R.string.sent)
    }

    fun markSent(item: MediaItem) { update(item.key) { it.copy(status = Status.SENT) }; save() }

    suspend fun openIntent(p: Prowlarr, r: Release): Intent {
        val t = p.resolve(r)
        val i = Intent(Intent.ACTION_VIEW).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (t.magnet.isNotEmpty()) return i.setData(Uri.parse(t.magnet))
        val f = withContext(Dispatchers.IO) {
            val dir = File(ctx.cacheDir, "downloads").apply { mkdirs() }
            dir.listFiles()?.filter { System.currentTimeMillis() - it.lastModified() > 86_400_000 }?.forEach { it.delete() }
            File(dir, r.title.replace(Regex("[^\\p{L}\\p{N} ._()\\[\\]-]"), "_").take(100) + if (r.torrent) ".torrent" else ".nzb").apply { writeBytes(t.data!!) }
        }
        return i.setDataAndType(FileProvider.getUriForFile(ctx, ctx.packageName + ".files", f), if (r.torrent) "application/x-bittorrent" else "application/x-nzb")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    }
}

fun netText(c: android.content.Context, e: NetException): String = when (e.code) {
    "wgconfig" -> c.getString(R.string.wg_bad, e.message)
    "wgendpoint" -> c.getString(R.string.wg_host, e.message)
    "novideo" -> c.getString(R.string.play_novideo)
    "space" -> c.getString(R.string.play_space)
    "torrent" -> c.getString(R.string.play_torrent)
    else -> c.getString(R.string.net_start) + if (e.message.isNullOrBlank()) "" else " (${e.message})"
}
