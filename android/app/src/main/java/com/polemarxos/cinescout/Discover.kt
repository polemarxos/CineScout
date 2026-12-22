package com.polemarxos.cinescout

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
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
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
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
fun DiscoverScreen(m: AppModel, snack: SnackbarHostState, nav: @Composable () -> Unit, toNet: () -> Unit, toServer: () -> Unit) {
    val state = rememberLazyGridState()
    val focus = LocalFocusManager.current
    var genres by remember { mutableStateOf(false) }
    val names = stringArrayResource(R.array.genres)
    LaunchedEffect(Unit) { if (m.wall.isEmpty()) m.loadWall(true); m.lookForUpdate(false) }
    val near by remember { derivedStateOf { (state.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0) > state.layoutInfo.totalItemsCount - 12 } }
    LaunchedEffect(near, m.wall.size) { if (near && m.wall.isNotEmpty()) m.loadWall(false) }
    LaunchedEffect(m.wallKey) { state.scrollToItem(0) }
    Scaffold(
        snackbarHost = { SnackbarHost(snack) }, bottomBar = nav,
        topBar = {
            TopAppBar(
                navigationIcon = { Image(painterResource(R.drawable.icon), null, Modifier.padding(horizontal = 10.dp).size(42.dp)) },
                title = { Text("CineScout", fontWeight = FontWeight.Bold) },
                actions = { NetIcon(m, toNet); IconButton(toServer) { Icon(Icons.Default.Dns, stringResource(R.string.server), tint = m.link.color) } },
            )
        },
    ) { pad ->
        Column(Modifier.padding(pad).fillMaxSize()) {
            UpdateCard(m)
            OutlinedTextField(
                m.wallSearch, { m.wallSearch = it; if (it.isEmpty()) m.loadWall(true) }, Modifier.fillMaxWidth().padding(horizontal = 16.dp), singleLine = true,
                placeholder = { Text(stringResource(R.string.find)) }, leadingIcon = { Icon(Icons.Default.Search, null) },
                trailingIcon = if (m.wallSearch.isEmpty()) null else ({ IconButton({ m.wallSearch = ""; m.loadWall(true) }) { Icon(Icons.Default.Close, stringResource(R.string.clear_text)) } }),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { focus.clearFocus(); m.loadWall(true) }),
            )
            Row(Modifier.horizontalScroll(rememberScrollState()).padding(16.dp, 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                FilterChip(!m.wallSeries, { m.wallSeries = false; m.loadWall(true) }, { Text(stringResource(R.string.movies)) })
                FilterChip(m.wallSeries, { m.wallSeries = true; m.loadWall(true) }, { Text(stringResource(R.string.series_many)) })
                VerticalDivider(Modifier.height(24.dp))
                listOf(R.string.popular, R.string.newest, R.string.recommended).forEachIndexed { i, t ->
                    FilterChip(m.wallList == i, { m.wallList = i; m.loadWall(true) }, { Text(stringResource(t)) })
                }
                Box {
                    FilterChip(m.wallGenre >= 0, { genres = true }, { Text(if (m.wallGenre < 0) stringResource(R.string.genre) else names[m.wallGenre]) }, enabled = m.wallList != 1, trailingIcon = { Icon(Icons.Default.ArrowDropDown, null) })
                    DropdownMenu(genres, { genres = false }) {
                        DropdownMenuItem({ Text(stringResource(R.string.all_genres)) }, { genres = false; m.wallGenre = -1; m.loadWall(true) })
                        names.forEachIndexed { i, t -> DropdownMenuItem({ Text(t) }, { genres = false; m.wallGenre = i; m.loadWall(true) }) }
                    }
                }
            }
            if (m.wall.isEmpty()) Box(Modifier.fillMaxSize().padding(32.dp), Alignment.Center) {
                if (m.wallBusy) CircularProgressIndicator() else Column(horizontalAlignment = Alignment.CenterHorizontally) {
                    Text(stringResource(if (m.wallError) R.string.wall_error else R.string.wall_none), color = Dim, textAlign = TextAlign.Center)
                    if (m.wallError) TextButton({ m.loadWall(true) }) { Text(stringResource(R.string.again)) }
                }
            } else LazyVerticalGrid(GridCells.Adaptive(108.dp), Modifier.weight(1f), state, PaddingValues(12.dp, 4.dp, 12.dp, 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                items(m.wall, key = { it.imdb }) { e -> Poster(e, !m.offline) { m.openEntry(e) } }
            }
        }
    }
}

@Composable
private fun Poster(e: Entry, pictures: Boolean, go: () -> Unit) {
    Column(Modifier.clip(RoundedCornerShape(10.dp)).clickable(onClick = go)) {
        Box(Modifier.fillMaxWidth().aspectRatio(2f / 3).clip(RoundedCornerShape(10.dp)).background(Panel), Alignment.Center) {
            Text(e.title, Modifier.padding(8.dp), color = Dim, textAlign = TextAlign.Center, maxLines = 4, style = MaterialTheme.typography.labelLarge)
            if (pictures) AsyncImage(poster(e.imdb), null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
            if (e.rating.isNotEmpty()) Text("★ ${e.rating}", Modifier.align(Alignment.BottomEnd).padding(5.dp).clip(RoundedCornerShape(6.dp)).background(Color(0xDD0C1118)).padding(6.dp, 1.dp), color = Tan, style = MaterialTheme.typography.labelMedium)
        }
        Text(e.title, Modifier.padding(4.dp, 5.dp, 4.dp, 0.dp), maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall)
        Text(if (e.year > 0) "${e.year}" else "", Modifier.padding(horizontal = 4.dp), color = Dim, style = MaterialTheme.typography.labelSmall)
    }
}

/** Poster and description at the top of a title's page. */
@Composable
fun About(m: AppModel, item: MediaItem) {
    if (item.imdb.isEmpty()) return
    LaunchedEffect(item.imdb) { m.loadAbout(item) }
    val e = m.about[item.imdb]
    var all by remember { mutableStateOf(false) }
    Row(Modifier.fillMaxWidth().padding(bottom = 10.dp).clickable { all = !all }) {
        Box(Modifier.width(92.dp).aspectRatio(2f / 3).clip(RoundedCornerShape(8.dp)).background(Panel)) { if (!m.offline) AsyncImage(poster(item.imdb), null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop) }
        Column(Modifier.padding(start = 14.dp).weight(1f)) {
            Text(listOf(if (e?.rating.isNullOrEmpty()) "" else "★ ${e?.rating}", e?.genres ?: "").filter(String::isNotEmpty).joinToString(" · "), color = Tan, style = MaterialTheme.typography.labelLarge)
            Text(e?.description ?: "", Modifier.padding(top = 4.dp), color = Dim, maxLines = if (all) 40 else 5, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium)
        }
    }
}

/** A poster's request, through the tunnel when it is on. */
@Composable
private fun poster(imdb: String): Any? {
    val url = Catalog.poster(imdb)
    val ctx = androidx.compose.ui.platform.LocalContext.current
    val real by produceState<String?>(if (NetEngine.on) null else url, url) {
        if (value == null) value = try { NetEngine.route(url) } catch (_: java.io.IOException) { null }
    }
    return real?.let { coil.request.ImageRequest.Builder(ctx).data(it).diskCacheKey(url).memoryCacheKey(url).build() }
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
