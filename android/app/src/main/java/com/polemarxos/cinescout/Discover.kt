package com.polemarxos.cinescout

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Dns
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.*
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringArrayResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import coil.compose.AsyncImage

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun DiscoverScreen(m: AppModel, snack: SnackbarHostState, nav: @Composable () -> Unit, toNet: () -> Unit, toSettings: () -> Unit) {
    val ctx = androidx.compose.ui.platform.LocalContext.current
    val state = rememberLazyGridState()
    val focus = LocalFocusManager.current
    var genres by remember { mutableStateOf(false) }
    val names = stringArrayResource(R.array.genres)
    LaunchedEffect(Unit) { if (m.wall.isEmpty()) m.loadWall(true); m.lookForUpdate(false) }
    val near by remember { derivedStateOf { (state.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0) > state.layoutInfo.totalItemsCount - 12 } }
    LaunchedEffect(near, m.wall.size, m.blank.size) { if (near && m.wall.isNotEmpty()) m.loadWall(false) }
    val shown by remember { derivedStateOf { if (m.hideBlank) m.wall.filter { it.imdb !in m.blank } else m.wall.toList() } }
    LaunchedEffect(m.wallKey) { state.scrollToItem(0) }
    Scaffold(
        snackbarHost = { SnackbarHost(snack) }, bottomBar = nav,
        topBar = {
            TopAppBar(
                navigationIcon = { Image(painterResource(R.drawable.icon), null, Modifier.padding(horizontal = 10.dp).size(42.dp)) },
                title = { Text("CineScout", fontWeight = FontWeight.Bold) },
                actions = { NetIcon(m, toNet); IconButton(toSettings) { Icon(Icons.Default.Settings, stringResource(R.string.settings), tint = if (m.link == Link.ERROR) Bad else LocalContentColor.current) } },
            )
        },
    ) { pad ->
        Column(Modifier.padding(pad).fillMaxSize()) {
            UpdateCard(m)
            OutlinedTextField(
                m.wallSearch, { m.typed(it) }, Modifier.fillMaxWidth().padding(horizontal = 16.dp), singleLine = true,
                placeholder = { Text(stringResource(R.string.find)) }, leadingIcon = { Icon(Icons.Default.Search, null) },
                trailingIcon = if (m.wallSearch.isEmpty()) null else ({ IconButton({ m.typed("") }) { Icon(Icons.Default.Close, stringResource(R.string.clear_text)) } }),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { focus.clearFocus(); m.loadWall(true) }),
            )
            Row(Modifier.horizontalScroll(rememberScrollState()).padding(16.dp, 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                FilterChip(!m.wallSeries, { m.wallSeries = false; m.loadWall(true) }, { Text(stringResource(R.string.movies)) })
                FilterChip(m.wallSeries, { m.wallSeries = true; m.loadWall(true) }, { Text(stringResource(R.string.series_many)) })
                VerticalDivider(Modifier.height(24.dp))
                // A search has no numbers about popularity or stars, so it offers the orders that it can keep.
                if (m.wallSearch.isBlank()) listOf(R.string.popular, R.string.newest, R.string.best).forEachIndexed { i, t ->
                    FilterChip(m.wallList == i, { m.wallList = i; m.loadWall(true) }, { Text(stringResource(t)) })
                } else listOf(R.string.or_match, R.string.newest, R.string.or_oldest).forEachIndexed { i, t ->
                    FilterChip(m.foundOrder == i, { m.foundOrder = i; m.loadWall(true) }, { Text(stringResource(t)) })
                }
                if (m.wallSearch.isBlank()) Box {
                    FilterChip(m.wallGenre >= 0, { genres = true }, { Text(if (m.wallGenre < 0) stringResource(R.string.genre) else names[m.wallGenre]) }, trailingIcon = { Icon(Icons.Default.ArrowDropDown, null) })
                    DropdownMenu(genres, { genres = false }) {
                        DropdownMenuItem({ Text(stringResource(R.string.all_genres)) }, { genres = false; m.wallGenre = -1; m.loadWall(true) })
                        names.forEachIndexed { i, t -> DropdownMenuItem({ Text(t) }, { genres = false; m.wallGenre = i; m.loadWall(true) }) }
                    }
                }
            }
            val before = remember(m.seen, Library.entries.size) { Library.latest().take(12) }
            if (before.isNotEmpty() && m.wallSearch.isEmpty()) ContinueRow(m, before) { r -> PlayRequest.next = r; ctx.startActivity(android.content.Intent(ctx, PlayerActivity::class.java)) }
            if (shown.isEmpty()) Box(Modifier.fillMaxSize().padding(32.dp), Alignment.Center) {
                if (m.wallBusy) CircularProgressIndicator() else Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(stringResource(if (m.wallError) R.string.wall_error else if (m.wall.isNotEmpty()) R.string.blank_all else R.string.wall_none), color = Dim, textAlign = TextAlign.Center)
                    if (m.wallError) TextButton({ m.loadWall(true) }) { Text(stringResource(R.string.again)) }
                }
            } else LazyVerticalGrid(GridCells.Adaptive(108.dp), Modifier.weight(1f), state, PaddingValues(12.dp, 4.dp, 12.dp, 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                items(shown, key = { it.imdb }) { e -> Poster(e, !m.offline, blank = { m.blank[e.imdb] = true }) { m.openEntry(e) } }
            }
        }
    }
}

/** Tap goes on from the same minute, a long press takes the title away. */
@OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)
@Composable
private fun ContinueRow(m: AppModel, l: List<ContinueEntry>, start: (PlayRequest) -> Unit) {
    var gone by remember { mutableStateOf<ContinueEntry?>(null) }
    Text(stringResource(R.string.continue_row), Modifier.padding(16.dp, 4.dp, 16.dp, 6.dp), color = Dim, style = MaterialTheme.typography.labelLarge)
    androidx.compose.foundation.lazy.LazyRow(contentPadding = PaddingValues(16.dp, 0.dp, 16.dp, 10.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        items(l.size, key = { Library.seriesKey(l[it].item) }) { i ->
            val e = l[i]
            Row(Modifier.width(232.dp).height(84.dp).clip(RoundedCornerShape(10.dp)).background(Panel).combinedClickable(onLongClick = { gone = e }) { m.goOn(e, start) }, verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.width(56.dp).fillMaxHeight().background(Color(0xFF26313F))) { if (!m.offline && e.item.imdb.isNotEmpty()) PosterImage(e.item.imdb) }
                Column(Modifier.padding(10.dp, 6.dp).weight(1f)) {
                    Text(e.item.title, maxLines = 2, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium)
                    Text(listOf(e.item.code, if (e.at > 0 && e.length > 0) stringResource(R.string.left_min, maxOf(1, (e.length - e.at) / 60)) else stringResource(R.string.next_up)).filter(String::isNotEmpty).joinToString(" · "), color = Tan, maxLines = 1, style = MaterialTheme.typography.bodySmall)
                    if (e.length > 0 && e.at > 0) LinearProgressIndicator({ e.at.toFloat() / e.length }, Modifier.fillMaxWidth().padding(top = 5.dp), drawStopIndicator = {})
                }
            }
        }
    }
    gone?.let { e -> ForgetAsk(e.item.title, { gone = null }) { Library.forget(e.item) } }
}

@Composable
internal fun ForgetAsk(title: String, close: () -> Unit, forget: () -> Unit) {
    // With a remote control this opens while OK is still held down. Letting go of it must not press a button here.
    val fresh = remember { booleanArrayOf(false) }
    AlertDialog(close, modifier = Modifier.onPreviewKeyEvent {
        if (it.key == Key.DirectionCenter || it.key == Key.Enter || it.key == Key.NumPadEnter) {
            if (it.type == KeyEventType.KeyDown && it.nativeKeyEvent.repeatCount == 0) fresh[0] = true
            !fresh[0]
        } else false
    }, text = { Text(stringResource(R.string.forget_ask, title)) },
        confirmButton = { TextButton({ close(); forget() }) { Text(stringResource(R.string.remove)) } }, dismissButton = { TextButton(close) { Text(stringResource(R.string.cancel)) } })
}

@Composable
fun Poster(e: Entry, pictures: Boolean, note: String = if (e.year > 0) "${e.year}" else "", badge: String = "", badgeColor: Color = Dim, blank: () -> Unit = {}, go: () -> Unit) {
    Column(Modifier.clip(RoundedCornerShape(10.dp)).clickable(onClick = go)) {
        Box(Modifier.fillMaxWidth().aspectRatio(2f / 3).clip(RoundedCornerShape(10.dp)).background(Panel), Alignment.Center) {
            Text(e.title, Modifier.padding(8.dp), color = Dim, textAlign = TextAlign.Center, maxLines = 4, style = MaterialTheme.typography.labelLarge)
            var none by remember(e.imdb) { mutableStateOf(false) }
            if (pictures) PosterImage(e.imdb) { none = true; blank() }
            if (none) Text(stringResource(R.string.no_poster), Modifier.align(Alignment.BottomCenter).padding(bottom = 26.dp), color = Dim.copy(alpha = 0.7f), style = MaterialTheme.typography.labelSmall)
            if (badge.isNotEmpty()) Text(badge, Modifier.align(Alignment.TopStart).padding(5.dp).clip(RoundedCornerShape(6.dp)).background(Color(0xDD0C1118)).padding(6.dp, 1.dp), color = badgeColor, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.labelMedium)
            if (e.rating.isNotEmpty()) Text("★ ${e.rating}", Modifier.align(Alignment.BottomEnd).padding(5.dp).clip(RoundedCornerShape(6.dp)).background(Color(0xDD0C1118)).padding(6.dp, 1.dp), color = Tan, style = MaterialTheme.typography.labelMedium)
        }
        Text(e.title, Modifier.padding(4.dp, 5.dp, 4.dp, 0.dp), maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall)
        Text(note, Modifier.padding(horizontal = 4.dp), color = Dim, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.labelSmall)
    }
}

/** The poster from the first source, or from the second when the first has none. Through the tunnel when it is on. */
@Composable
fun PosterImage(imdb: String, none: () -> Unit = {}) {
    val ctx = androidx.compose.ui.platform.LocalContext.current
    var second by remember(imdb) { mutableStateOf(false) }
    val real by produceState<Pair<String, String>?>(if (NetEngine.on) null else Catalog.poster(imdb).let { it to it }, imdb, second) {
        if (value != null && !second) return@produceState
        value = try {
            val u = if (second) Catalog.otherPoster(imdb) else Catalog.poster(imdb)
            if (u.isEmpty()) { none(); null } else u to NetEngine.route(u)
        } catch (_: java.io.IOException) { null }
    }
    real?.let { (name, url) ->
        AsyncImage(remember(url) { coil.request.ImageRequest.Builder(ctx).data(url).diskCacheKey(name).memoryCacheKey(name).build() }, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop,
            onError = { if (!second && (it.result.throwable as? coil.network.HttpException)?.response?.code == 404) second = true })
    }
}

@Composable
fun UpdateCard(m: AppModel) {
    val u = m.update ?: return
    Card(Modifier.fillMaxWidth().padding(16.dp, 0.dp, 16.dp, 10.dp), colors = CardDefaults.cardColors(Color(0xFF24535B))) {
        Row(Modifier.padding(16.dp, 6.dp, 8.dp, 6.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(stringResource(R.string.up_new, u.version), Modifier.weight(1f), color = Color.White)
            val p = m.updating
            if (p == null) TextButton({ m.install(u) }) { Text(stringResource(R.string.up_install)) } else CircularProgressIndicator({ p }, Modifier.padding(10.dp).size(28.dp))
        }
    }
}
