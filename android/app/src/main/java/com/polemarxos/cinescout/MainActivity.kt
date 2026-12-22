package com.polemarxos.cinescout

import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.graphics.Color as AColor
import android.net.Uri
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.PlaylistAdd
import androidx.compose.material.icons.filled.*
import android.Manifest
import android.os.Build
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions

internal val Back = Color(0xFF121820)
internal val Panel = Color(0xFF1C2530)
internal val Teal = Color(0xFF148692)
internal val Tan = Color(0xFFE7AC60)
internal val Good = Color(0xFF5EC98C)
internal val Bad = Color(0xFFF07A70)
internal val Dim = Color(0xFF9FB0C2)
private val scheme = darkColorScheme(
    primary = Color(0xFF4FC3CF), onPrimary = Color(0xFF00252A), primaryContainer = Teal, onPrimaryContainer = Color.White,
    secondaryContainer = Color(0xFF24535B), onSecondaryContainer = Color.White, background = Back, onBackground = Color(0xFFE9EEF4),
    surface = Back, onSurface = Color(0xFFE9EEF4), surfaceVariant = Panel, onSurfaceVariant = Dim, surfaceContainer = Panel,
    surfaceContainerHigh = Panel, surfaceContainerHighest = Color(0xFF26313F), surfaceContainerLow = Panel, outline = Color(0xFF5B6B7E), outlineVariant = Color(0xFF303D4E),
)

class MainActivity : ComponentActivity() {
    private val model: AppModel by viewModels()
    private var toDownloads by mutableIntStateOf(0)
    private var pending by mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(SystemBarStyle.dark(AColor.TRANSPARENT), SystemBarStyle.dark(AColor.TRANSPARENT))
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) take(intent)
        setContent { App(model, pending, toDownloads) { pending = it } }
    }

    override fun onResume() { super.onResume(); model.wake() }

    override fun onStop() { super.onStop(); model.sleep() }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); take(intent) }

    private fun take(i: Intent?) {
        i?.getStringExtra("title")?.let(Library::unpack)?.let { t -> i.removeExtra("title"); model.opened = t; model.direct(t); if (model.server != null) model.search(listOf(t)) }
        if (i?.getBooleanExtra("downloads", false) == true) { model.opened = null; toDownloads++ }
        when (i?.action) {
            Intent.ACTION_VIEW -> pending = i.dataString
            Intent.ACTION_SEND -> {
                @Suppress("DEPRECATION") val u = i.getParcelableExtra<Uri>(Intent.EXTRA_STREAM)
                val t = i.getStringExtra(Intent.EXTRA_TEXT)
                if (u != null) { if (u.scheme == "content") model.loadUri(u) } else if (t != null) model.add(ListParser.parse(t))
            }
        }
    }
}

@Composable
fun AppTheme(content: @Composable () -> Unit) = MaterialTheme(colorScheme = scheme, content = content)

@Composable
fun App(m: AppModel, pending: String? = null, toDownloads: Int = 0, setPending: (String?) -> Unit = {}) {
    AppTheme {
        var tab by rememberSaveable { mutableStateOf(0) }
        var settings by rememberSaveable { mutableStateOf(false) }
        var server by rememberSaveable { mutableStateOf(false) }
        var net by rememberSaveable { mutableStateOf(false) }
        LaunchedEffect(toDownloads) { if (toDownloads > 0) { tab = 2; server = false; net = false; settings = false } }
        var firstSize by remember { mutableIntStateOf(-1) }
        val snack = remember { SnackbarHostState() }
        val msg = m.message
        LaunchedEffect(msg) { if (msg != null) { snack.showSnackbar(msg, duration = SnackbarDuration.Long); if (m.message == msg) m.message = null } }
        val item = m.opened
        LaunchedEffect(m.items.size) { if (firstSize >= 0 && m.items.size > firstSize && m.opened == null) tab = 1; firstSize = m.items.size }
        BackHandler(net || server || settings || item != null || tab != 0) { if (net) net = false else if (server) server = false else if (settings) settings = false else if (item != null) m.closeTitle() else tab = 0 }
        val nav: @Composable () -> Unit = {
            NavigationBar(containerColor = Panel) {
                NavigationBarItem(tab == 0, { tab = 0 }, { Icon(Icons.Default.Explore, null) }, label = { Text(stringResource(R.string.discover)) })
                NavigationBarItem(tab == 1, { tab = 1 }, { Icon(Icons.AutoMirrored.Filled.PlaylistAdd, null) }, label = { Text(stringResource(R.string.my_list)) })
                val busy = Downloads.items.count { it.active }
                NavigationBarItem(tab == 2, { tab = 2 }, { BadgedBox({ if (busy > 0) Badge { Text("$busy") } }) { Icon(Icons.Default.Download, null) } }, label = { Text(stringResource(R.string.downloads)) })
            }
        }
        when {
            net -> NetworkScreen(m, snack) { net = false }
            server -> ServerScreen(m, snack, { setPending(it) }) { server = false }
            settings -> SettingsScreen(m, snack, { setPending(it) }, { server = true }, { net = true }) { settings = false }
            item != null -> DetailScreen(m, item, snack, { settings = true }) { m.closeTitle() }
            tab == 2 -> DownloadsScreen(m, snack, nav)
            tab == 0 -> DiscoverScreen(m, snack, nav, { net = true }) { settings = true }
            else -> ListScreen(m, snack, nav, { net = true }, { server = true }, { settings = true }) { m.opened = it }
        }
        // One code can bring the server, the sync, or both.
        if (pending != null) {
            val srv = Server.fromCode(pending); val peer = Peer.fromCode(pending)
            if (srv == null && peer == null) LaunchedEffect(pending) { m.message = m.text(R.string.bad_code); setPending(null) }
            else AlertDialog(
                onDismissRequest = { setPending(null) },
                text = { Text(listOfNotNull(srv?.let { stringResource(R.string.pair_ask, it.url) }, peer?.let { stringResource(R.string.sy_ask, it.address.substringBefore(':')) }).joinToString("\n\n")) },
                confirmButton = { TextButton({ m.takeTmdb(pending); if (srv != null) m.connect(srv); if (peer != null) m.pair(peer); setPending(null); server = false }) { Text(stringResource(R.string.connect)) } },
                dismissButton = { TextButton({ setPending(null) }) { Text(stringResource(R.string.cancel)) } },
            )
        }
        m.offer?.let { c -> if (pending == null) AlertDialog({ m.offer = null }, title = { Text(stringResource(if (c.sync > 0) R.string.fi_offer else R.string.fi_moved)) }, text = { Text(if (c.sync > 0) stringResource(R.string.fi_offer_text, c.name, c.address) else stringResource(R.string.fi_moved_text, c.address)) },
            confirmButton = { TextButton({ m.join(c) }) { Text(stringResource(R.string.connect)) } }, dismissButton = { TextButton({ m.offer = null }) { Text(stringResource(R.string.not_now)) } }) }
        m.digits?.let { d -> AlertDialog({ }, title = { Text(if (d.isEmpty()) stringResource(R.string.connecting) else d.take(3) + " " + d.drop(3), Modifier.fillMaxWidth(), textAlign = TextAlign.Center, style = MaterialTheme.typography.displaySmall) }, text = {
            Column(horizontalAlignment = Alignment.CenterHorizontally) { Text(stringResource(R.string.fi_digits)); LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 16.dp)) }
        }, confirmButton = { }, dismissButton = { TextButton({ m.stopJoin() }) { Text(stringResource(R.string.cancel)) } }) }
        // Android asks once whether the notices about new episodes may be shown.
        if (Build.VERSION.SDK_INT >= 33 && !m.offline && m.items.any { it.series }) {
            val ask = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { }
            LaunchedEffect(Unit) { if (m.choices.alerts && !m.askedNotices) { m.askedNotices = true; ask.launch(Manifest.permission.POST_NOTIFICATIONS) } }
        }
    }
}

internal val Link.color get() = when (this) { Link.OK -> Good; Link.ERROR -> Bad; Link.BUSY -> Dim; else -> Tan }

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ListScreen(m: AppModel, snack: SnackbarHostState, nav: @Composable () -> Unit, toNet: () -> Unit, toServer: () -> Unit, toSettings: () -> Unit, open: (MediaItem) -> Unit) {
    var adding by rememberSaveable { mutableStateOf(false) }
    var clearing by rememberSaveable { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    var filter by rememberSaveable { mutableStateOf("") }
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { if (it != null) m.loadUri(it) }
    Scaffold(
        snackbarHost = { SnackbarHost(snack) },
        topBar = {
            TopAppBar(
                navigationIcon = { Image(painterResource(R.drawable.icon), null, Modifier.padding(horizontal = 10.dp).size(42.dp)) },
                title = { Text("CineScout", fontWeight = FontWeight.Bold) },
                actions = {
                    NetIcon(m, toNet)
                    IconButton(toSettings) { Icon(Icons.Default.Settings, stringResource(R.string.settings)) }
                    IconButton({ menu = true }) { Icon(Icons.Default.MoreVert, stringResource(R.string.more)) }
                    DropdownMenu(menu, { menu = false }) {
                        DropdownMenuItem({ Text(stringResource(R.string.load)) }, { menu = false; pick.launch(arrayOf("*/*")) }, leadingIcon = { Icon(Icons.Default.FolderOpen, null) })
                        DropdownMenuItem({ Text(stringResource(R.string.add)) }, { menu = false; adding = true }, leadingIcon = { Icon(Icons.AutoMirrored.Filled.PlaylistAdd, null) })
                        DropdownMenuItem({ Text(stringResource(R.string.clear)) }, { menu = false; clearing = true }, enabled = m.items.isNotEmpty(), leadingIcon = { Icon(Icons.Default.DeleteSweep, null) })
                    }
                },
            )
        },
        bottomBar = {
            Column { if (m.items.isNotEmpty()) Column(Modifier.background(Panel).padding(16.dp, 10.dp, 16.dp, 0.dp)) {
                m.progress?.let { (i, n) ->
                    Text(m.progressText, color = Dim, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall)
                    LinearProgressIndicator({ i / n.toFloat() }, Modifier.fillMaxWidth().padding(vertical = 8.dp))
                }
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedButton({ pick.launch(arrayOf("*/*")) }, Modifier.weight(1f)) { Text(stringResource(R.string.load), maxLines = 1) }
                    if (m.progress != null) FilledTonalButton({ m.stop() }, Modifier.weight(1f)) { Text(stringResource(R.string.stop)) }
                    else Button({ m.searchAll() }, Modifier.weight(1f), enabled = m.server != null) { Text(stringResource(R.string.search_all), maxLines = 1) }
                }
            }
            nav() }
        },
    ) { pad ->
        Column(Modifier.padding(pad).fillMaxSize()) {
            Text(
                if (m.link == Link.NONE) stringResource(R.string.no_server) else m.linkText,
                Modifier.fillMaxWidth().clickable { if (m.link == Link.ERROR && m.server != null) m.connect() else toServer() }.padding(20.dp, 6.dp, 20.dp, 10.dp),
                color = m.link.color, style = MaterialTheme.typography.bodyMedium,
            )
            if (m.items.isEmpty()) Column(Modifier.fillMaxSize().padding(32.dp), Arrangement.Center, Alignment.CenterHorizontally) {
                Image(painterResource(R.drawable.icon), null, Modifier.size(150.dp))
                Spacer(Modifier.height(20.dp))
                Text(stringResource(R.string.empty_title), style = MaterialTheme.typography.titleLarge)
                Text(stringResource(R.string.empty_text), Modifier.padding(vertical = 12.dp), color = Dim, textAlign = TextAlign.Center)
                Button({ pick.launch(arrayOf("*/*")) }) { Text(stringResource(R.string.load)) }
                TextButton({ adding = true }) { Text(stringResource(R.string.add)) }
            } else {
                if (m.items.size > 8) OutlinedTextField(filter, { filter = it }, Modifier.fillMaxWidth().padding(16.dp, 0.dp, 16.dp, 8.dp), singleLine = true,
                    placeholder = { Text(stringResource(R.string.filter)) }, leadingIcon = { Icon(Icons.Default.FilterList, null) })
                val f = if (m.items.size > 8) normalize(filter) else ""
                LazyColumn(Modifier.weight(1f)) {
                    items(m.items.filter { f.isEmpty() || f in normalize(it.title + " " + it.altTitle) }, key = { it.key }) { it ->
                        ListItem(
                            modifier = Modifier.clickable { open(it) },
                            colors = ListItemDefaults.colors(containerColor = Back),
                            leadingContent = {
                                Box(Modifier.size(44.dp, 64.dp).clip(RoundedCornerShape(7.dp)).background(Panel), Alignment.Center) {
                                    Icon(if (it.series) Icons.Default.Tv else Icons.Default.Movie, stringResource(if (it.series) R.string.series else R.string.movie), tint = Tan)
                                    if (!m.offline && it.imdb.isNotEmpty()) PosterImage(it.imdb)
                                }
                            },
                            headlineContent = { Text(it.title, maxLines = 2, overflow = TextOverflow.Ellipsis) },
                            supportingContent = { listOf(if (it.year > 0) "${it.year}" else "", it.code).filter(String::isNotEmpty).joinToString(" · ").let { s -> if (s.isNotEmpty()) Text(s) } },
                            trailingContent = { StatusText(it.status) },
                        )
                    }
                }
            }
        }
    }
    if (adding) {
        var t by rememberSaveable { mutableStateOf("") }
        AlertDialog({ adding = false }, title = { Text(stringResource(R.string.add)) },
            text = { Column { Text(stringResource(R.string.add_hint), color = Dim); OutlinedTextField(t, { t = it }, Modifier.fillMaxWidth().padding(top = 12.dp), minLines = 3, maxLines = 8) } },
            confirmButton = { TextButton({ adding = false; m.add(ListParser.parse(t)) }, enabled = t.isNotBlank()) { Text(stringResource(R.string.add_ok)) } },
            dismissButton = { TextButton({ adding = false }) { Text(stringResource(R.string.cancel)) } })
    }
    if (clearing) AlertDialog({ clearing = false }, text = { Text(stringResource(R.string.clear_ask)) },
        confirmButton = { TextButton({ clearing = false; m.clear() }) { Text(stringResource(R.string.remove)) } },
        dismissButton = { TextButton({ clearing = false }) { Text(stringResource(R.string.cancel)) } })
}

@Composable
private fun StatusText(s: Status) {
    val (id, c) = when (s) {
        Status.WAITING -> R.string.st_waiting to Dim
        Status.FOUND -> R.string.st_found to Good
        Status.NOT_FOUND -> R.string.st_none to Tan
        Status.SENT -> R.string.st_sent to Good
        Status.FAILED -> R.string.st_failed to Bad
        Status.READY -> R.string.st_ready to Good
    }
    Text(stringResource(id), color = c, style = MaterialTheme.typography.labelMedium)
}

@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun DetailScreen(m: AppModel, item: MediaItem, snack: SnackbarHostState, toSettings: () -> Unit, back: () -> Unit) {
    var chosen by remember { mutableStateOf<Release?>(null) }
    val all = m.results[item.key]
    val shown = all?.filter { !m.onlyMatch || it.match > 0 }
    val busy = m.progress != null
    val eps = if (item.series) m.episodes[m.seriesKey(item)].orEmpty() else emptyList()
    if (item.series) LaunchedEffect(m.seriesKey(item)) { m.loadEpisodes(item) }
    // A series opens with its episodes; choosing one goes on to its results.
    var browsing by rememberSaveable(m.seriesKey(item), m.directCount) { mutableStateOf(item.series && m.directFor != m.seriesKey(item)) }
    if (eps.isNotEmpty() && browsing) {
        EpisodesScreen(m, item, eps, snack, toSettings, back) { e -> m.setEpisode(item, e.season, e.number); browsing = false; m.opened?.let { if (it.key !in m.results && m.server != null && !m.offline) m.search(listOf(it)) } }
        return
    }
    if (eps.isNotEmpty()) BackHandler { browsing = true; m.titlePage = 0 }
    var picture by remember { mutableIntStateOf(-1) }
    if (picture >= 0) PictureViewer(m.infos[m.seriesKey(item)]?.pictures.orEmpty(), picture) { picture = -1 }
    val now = eps.indexOfFirst { it.season == item.season && it.number == item.episode }
    Scaffold(
        snackbarHost = { SnackbarHost(snack) },
        topBar = {
            TopAppBar(
                navigationIcon = { IconButton({ if (eps.isNotEmpty()) browsing = true else back() }) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) } },
                title = { Text(item.display, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                actions = {
                    if (m.items.any { it.key == item.key }) IconButton({ m.remove(item); back() }, enabled = !busy) { Icon(Icons.Default.Delete, stringResource(R.string.remove)) }
                    else IconButton({ m.keep(item) }) { Icon(Icons.AutoMirrored.Filled.PlaylistAdd, stringResource(R.string.keep)) }
                },
            )
        },
        bottomBar = {
            if (m.titlePage == 0) Column(Modifier.background(Panel).navigationBarsPadding().padding(16.dp, 10.dp)) {
                if (busy) LinearProgressIndicator(Modifier.fillMaxWidth().padding(bottom = 10.dp))
                if (busy) FilledTonalButton({ m.stop() }, Modifier.fillMaxWidth()) { Text(stringResource(R.string.stop)) }
                else Button({ m.search(listOf(item)) }, Modifier.fillMaxWidth(), enabled = m.server != null) {
                    Icon(Icons.Default.Search, null); Spacer(Modifier.width(8.dp)); Text(stringResource(R.string.search))
                }
            }
        },
    ) { pad ->
        LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(16.dp, 4.dp, 16.dp, 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            item(key = "head") { TitleHead(m, item) }
            if (m.titlePage != 0) { titlePage(m, item, toSettings) { picture = it }; return@LazyColumn }
            item(key = "controls") {
                Column {
                    if (eps.isNotEmpty()) Row(verticalAlignment = Alignment.CenterVertically) {
                        fun go(i: Int) { val e = eps[i]; m.setEpisode(item, e.season, e.number); m.opened?.let { if (it.key !in m.results && m.server != null && !m.offline) m.search(listOf(it)) } }
                        IconButton({ go(now - 1) }, enabled = !busy && now > 0) { Icon(Icons.Default.SkipPrevious, stringResource(R.string.ep_before)) }
                        Text(eps.getOrNull(now)?.title ?: "", Modifier.weight(1f), textAlign = TextAlign.Center, style = MaterialTheme.typography.titleMedium)
                        IconButton({ go(now + 1) }, enabled = !busy && now >= 0 && now < eps.size - 1) { Icon(Icons.Default.SkipNext, stringResource(R.string.ep_next)) }
                    } else if (item.series) Row(horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                        Stepper(stringResource(R.string.season), item.season, 99, !busy, Modifier.weight(1f)) { m.setEpisode(item, it, item.episode) }
                        Stepper(stringResource(R.string.episode), item.episode, 999, !busy && item.season > 0, Modifier.weight(1f)) { m.setEpisode(item, item.season, it) }
                    }
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        for ((q, t) in listOf(0 to stringResource(R.string.any), 2160 to "4K", 1080 to "1080p", 720 to "720p"))
                            FilterChip(m.quality == q, { m.changeQuality(q) }, { Text(t) })
                    }
                    Row(Modifier.fillMaxWidth().clickable { m.changeOnly(!m.onlyMatch) }, verticalAlignment = Alignment.CenterVertically) {
                        Text(stringResource(R.string.only_match), Modifier.weight(1f)); Switch(m.onlyMatch, { m.changeOnly(it) })
                    }
                }
            }
            if (shown.isNullOrEmpty()) item(key = "empty") {
                Text(
                    when {
                        m.server == null -> stringResource(R.string.no_server)
                        all == null -> stringResource(R.string.press_search)
                        all.isNotEmpty() -> stringResource(R.string.hidden, all.size)
                        else -> stringResource(R.string.none)
                    }, Modifier.fillMaxWidth().padding(24.dp, 60.dp), color = Dim, textAlign = TextAlign.Center,
                )
            } else items(shown) { r ->
                Card({ chosen = r }, Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(Panel)) {
                    Column(Modifier.padding(14.dp)) {
                        Text(r.title, color = if (r.match < 2) Dim else MaterialTheme.colorScheme.onSurface, style = MaterialTheme.typography.bodyMedium)
                        Spacer(Modifier.height(8.dp))
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                            Text(r.quality, Modifier.clip(RoundedCornerShape(6.dp)).background(if (r.cam) Color(0xFF7A2E29) else Teal).padding(8.dp, 2.dp), color = Color.White, style = MaterialTheme.typography.labelMedium)
                            Text(formatSize(r.size), style = MaterialTheme.typography.bodySmall)
                            Text(if (r.torrent) "▲ ${r.seeders}" else "NZB", color = if (!r.torrent || r.seeders >= 5) Good else if (r.seeders == 0) Bad else Tan, style = MaterialTheme.typography.bodySmall)
                            Text(r.indexer, Modifier.weight(1f), color = Dim, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall)
                            Text(stringResource(R.string.days, r.ageDays), color = Dim, style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }
        }
    }
    var watch by remember { mutableStateOf<Release?>(null) }
    val ctx = LocalContext.current
    fun play(r: Release) = m.act { p ->
        PlayRequest.next = PlayRequest(item, r, p.resolve(r), following = m.following(item))
        ctx.startActivity(Intent(ctx, PlayerActivity::class.java)); null
    }
    // First what the person should know, then Android's own questions, then the download.
    var save by remember { mutableStateOf<Release?>(null) }
    var asked by remember { mutableStateOf<Release?>(null) }
    val allow = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { got ->
        val r = asked; asked = null
        if (r != null) if (got[Manifest.permission.WRITE_EXTERNAL_STORAGE] == false) m.message = m.text(R.string.dl_allow) else m.download(item, r)
    }
    fun begin(r: Release) {
        asked = r
        allow.launch(if (Build.VERSION.SDK_INT >= 33) arrayOf(Manifest.permission.POST_NOTIFICATIONS) else if (Build.VERSION.SDK_INT < 30) arrayOf(Manifest.permission.WRITE_EXTERNAL_STORAGE) else emptyArray())
    }
    save?.let { r -> AlertDialog({ save = null }, text = { Text(listOfNotNull(if (m.metered()) stringResource(R.string.dl_metered, formatSize(r.size)) else null, if (!m.wgOn && !m.noticeSeen) stringResource(R.string.notice) else null).joinToString("\n\n")) },
        confirmButton = { TextButton({ save = null; m.noticeSeen = true; begin(r) }) { Text(stringResource(R.string.go_on)) } },
        dismissButton = { TextButton({ save = null }) { Text(stringResource(R.string.cancel)) } }) }
    chosen?.let { r -> ModalBottomSheet({ chosen = null }) {
        Actions(m, item, r, {
            if (item.series && (item.season == 0 || item.episode == 0)) m.message = m.text(R.string.need_episode)
            else if (m.metered() || (!m.wgOn && !m.noticeSeen)) save = r else begin(r)
        }, {
            if (item.series && (item.season == 0 || item.episode == 0)) m.message = m.text(R.string.need_episode)
            else if (m.wgOn && m.netUp != true) m.message = m.text(R.string.net_down)
            else if (m.wgOn || m.noticeSeen) play(r) else watch = r
        }) { chosen = null }
    } }
    watch?.let { r -> AlertDialog({ watch = null }, text = { Text(stringResource(R.string.notice)) },
        confirmButton = { TextButton({ watch = null; m.noticeSeen = true; play(r) }) { Text(stringResource(R.string.go_on)) } },
        dismissButton = { TextButton({ watch = null }) { Text(stringResource(R.string.cancel)) } }) }
}

@Composable
fun Actions(m: AppModel, item: MediaItem, r: Release, download: () -> Unit, watch: () -> Unit, close: () -> Unit) {
    val ctx = LocalContext.current
    Column(Modifier.verticalScroll(rememberScrollState()).navigationBarsPadding().padding(bottom = 12.dp)) {
        Text(r.title, Modifier.padding(20.dp, 0.dp, 20.dp, 12.dp), style = MaterialTheme.typography.titleSmall)
        @Composable fun line(icon: androidx.compose.ui.graphics.vector.ImageVector, t: Int, sub: Int?, go: () -> Unit) = ListItem(
            { Text(stringResource(t)) }, Modifier.clickable { close(); go() }, supportingContent = sub?.let { { Text(stringResource(it)) } },
            leadingContent = { Icon(icon, null, tint = Tan) }, colors = ListItemDefaults.colors(containerColor = Color.Transparent))
        if (r.torrent) line(Icons.Default.PlayCircle, R.string.watch, R.string.watch_sub, watch)
        if (r.torrent) line(Icons.Default.Download, R.string.dl, R.string.dl_sub, download)
        var more by remember { mutableStateOf(!r.torrent) }
        if (!more) { TextButton({ more = true }, Modifier.padding(horizontal = 12.dp)) { Text(stringResource(R.string.dl_more)) }; return@Column }
        line(Icons.Default.Computer, R.string.grab, R.string.grab_sub) { m.grab(item, r) }
        line(Icons.Default.PhoneAndroid, R.string.open, R.string.open_sub) {
            m.act { p ->
                val i = m.openIntent(p, r)
                try { ctx.startActivity(i); m.markSent(item); null } catch (_: ActivityNotFoundException) { m.text(R.string.no_app) }
            }
        }
        line(Icons.Default.ContentCopy, R.string.copy, null) {
            m.act { p ->
                val t = p.resolve(r)
                if (t.magnet.isEmpty()) m.text(R.string.is_file) else {
                    ctx.getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("magnet", t.magnet)); m.text(R.string.copied)
                }
            }
        }
        if (r.infoUrl.startsWith("http", true)) line(Icons.Default.Language, R.string.page, null) {
            try { ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(r.infoUrl))) } catch (_: ActivityNotFoundException) { }
        }
    }
}

@Composable
private fun Stepper(label: String, value: Int, max: Int, enabled: Boolean, modifier: Modifier, set: (Int) -> Unit) {
    Column(modifier) {
        Text(label, color = Dim, style = MaterialTheme.typography.labelMedium)
        Row(verticalAlignment = Alignment.CenterVertically) {
            IconButton({ set(value - 1) }, enabled = enabled && value > 0) { Icon(Icons.Default.Remove, "$label −") }
            Text(if (value == 0) "–" else "$value", Modifier.weight(1f), textAlign = TextAlign.Center, style = MaterialTheme.typography.titleMedium)
            IconButton({ set(value + 1) }, enabled = enabled && value < max) { Icon(Icons.Default.Add, "$label +") }
        }
    }
}

/** Searches the home by itself while there is no connection. */
@Composable
fun FindComputer(m: AppModel) {
    LaunchedEffect(Unit) { if (m.link != Link.OK && m.link != Link.WARN && !m.offline) m.look() }
    Button({ m.look() }, Modifier.fillMaxWidth(), enabled = !m.finding) {
        Icon(Icons.Default.Computer, null); Spacer(Modifier.width(8.dp)); Text(stringResource(if (m.finding) R.string.fi_looking else R.string.fi_find))
    }
    if (m.finding) LinearProgressIndicator(Modifier.fillMaxWidth())
    m.computers.forEach { c ->
        ListItem({ Text(c.name) }, Modifier.clip(RoundedCornerShape(12.dp)).clickable(enabled = c.sync > 0 || m.server != null) { m.join(c) },
            supportingContent = { Text(c.address + if (c.sync == 0) "\n" + stringResource(R.string.fi_bare, c.server) else if (c.trusted) " · " + stringResource(R.string.fi_ours) else "") },
            leadingContent = { Icon(if (c.sync > 0) Icons.Default.Computer else Icons.Default.Dns, null, tint = if (c.trusted) Good else Tan) },
            trailingContent = if (c.sync > 0) ({ Text(stringResource(R.string.connect), color = MaterialTheme.colorScheme.primary) }) else null, colors = ListItemDefaults.colors(containerColor = Panel))
    }
    if (m.searched && !m.finding && m.computers.isEmpty()) Text(stringResource(R.string.fi_none), color = Tan)
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ServerScreen(m: AppModel, snack: SnackbarHostState, ask: (String) -> Unit, back: () -> Unit) {
    var url by rememberSaveable { mutableStateOf(m.server?.url ?: "") }
    var key by rememberSaveable { mutableStateOf(m.server?.key ?: "") }
    var out by rememberSaveable { mutableStateOf(m.server?.out ?: "") }
    LaunchedEffect(m.computers.size) { if (url.isEmpty()) m.computers.firstOrNull { it.sync == 0 }?.let { url = "http://${it.address}:${it.server}" } }
    val scan = rememberLauncherForActivityResult(ScanContract()) { r ->
        r.contents?.let(ask)
    }
    Scaffold(snackbarHost = { SnackbarHost(snack) }, topBar = {
        TopAppBar(navigationIcon = { IconButton(back) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) } }, title = { Text(stringResource(R.string.server)) })
    }) { pad ->
        Column(Modifier.padding(pad).imePadding().verticalScroll(rememberScrollState()).padding(20.dp, 8.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            FindComputer(m)
            Text(stringResource(R.string.server_how), color = Dim)
            OutlinedButton({ scan.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setBeepEnabled(false).setOrientationLocked(false).setPrompt("")) }, Modifier.fillMaxWidth()) {
                Icon(Icons.Default.QrCodeScanner, null); Spacer(Modifier.width(8.dp)); Text(stringResource(R.string.scan))
            }
            HorizontalDivider(Modifier.padding(vertical = 6.dp))
            Text(stringResource(R.string.or_type), style = MaterialTheme.typography.titleMedium)
            OutlinedTextField(url, { v -> Server.fromCode(v)?.let { url = it.url; key = it.key; out = it.out } ?: run { url = v } }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.address)) }, placeholder = { Text("http://192.168.1.10:9696") }, singleLine = true)
            OutlinedTextField(key, { key = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.api_key)) }, singleLine = true, visualTransformation = PasswordVisualTransformation())
            OutlinedTextField(out, { out = it }, Modifier.fillMaxWidth(), label = { Text(stringResource(R.string.out_label)) }, placeholder = { Text("https://") }, supportingText = { Text(stringResource(R.string.out_hint)) }, singleLine = true)
            Button({ m.connect(Server(Server.clean(url), key.trim(), Server.clean(out).takeIf(Server::good) ?: "")) }, Modifier.fillMaxWidth(), enabled = url.isNotBlank() && key.isNotBlank() && m.link != Link.BUSY) { Text(stringResource(R.string.test_save)) }
            if (m.link != Link.NONE) Text(m.linkText, color = m.link.color)
        }
    }
}
