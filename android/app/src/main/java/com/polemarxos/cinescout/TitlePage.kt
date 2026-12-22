package com.polemarxos.cinescout

import android.content.ActivityNotFoundException
import android.content.Intent
import android.net.Uri
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import coil.compose.AsyncImage

/** Any picture from the internet, through the tunnel when it is on. */
@Composable
fun NetImage(url: String, modifier: Modifier = Modifier, scale: ContentScale = ContentScale.Crop) {
    val ctx = LocalContext.current
    val real by produceState<String?>(if (NetEngine.on) null else url, url) { value = try { NetEngine.route(url) } catch (_: java.io.IOException) { null } }
    real?.let { AsyncImage(remember(it) { coil.request.ImageRequest.Builder(ctx).data(it).diskCacheKey(url).memoryCacheKey(url).build() }, null, modifier, contentScale = scale) }
}

/** The browser and the YouTube app don't go through CineScout's tunnel, and that is said. */
fun outside(m: AppModel, ctx: android.content.Context, url: String) {
    try { ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)); if (m.wgOn) m.message = m.text(R.string.ti_outside) }
    catch (_: ActivityNotFoundException) { m.message = m.text(R.string.ti_no_app) }
}

/** Wide picture, poster and first lines of a title, with the four pages below. */
@Composable
fun TitleHead(m: AppModel, item: MediaItem) {
    val key = m.seriesKey(item)
    LaunchedEffect(key, m.choices.tmdb) { m.loadInfo(item) }
    val i = m.infos[key]; val e = m.about[item.imdb]; val ctx = LocalContext.current
    var all by remember(key) { mutableStateOf(false) }
    val id = item.imdb.ifEmpty { m.foundIds[key] ?: "" }
    Column {
        Box(Modifier.fillMaxWidth().clip(RoundedCornerShape(14.dp)).background(Panel)) {
            if (!m.offline && !i?.backdrop.isNullOrEmpty()) {
                NetImage(i!!.backdrop, Modifier.matchParentSize())
                Box(Modifier.matchParentSize().background(Brush.verticalGradient(listOf(Panel.copy(alpha = 0.55f), Panel.copy(alpha = 0.93f)))))
            }
            Row(Modifier.padding(12.dp)) {
                Box(Modifier.width(96.dp).aspectRatio(2f / 3).clip(RoundedCornerShape(9.dp)).background(Color(0xFF26313F))) { if (!m.offline && id.isNotEmpty()) PosterImage(id) }
                Column(Modifier.padding(start = 14.dp).weight(1f)) {
                    val rating = i?.rating?.ifEmpty { null } ?: e?.rating ?: ""
                    Text(listOf(if (rating.isEmpty()) "" else "★ $rating", i?.year?.ifEmpty { null } ?: if (item.year > 0) "${item.year}" else "", i?.runtime ?: "", i?.genres?.ifEmpty { null } ?: e?.genres ?: "").filter(String::isNotEmpty).joinToString(" · "),
                        color = Tan, style = MaterialTheme.typography.labelLarge)
                    Text(i?.description?.ifEmpty { null } ?: e?.description ?: "", Modifier.padding(top = 4.dp).clickable { all = !all }, maxLines = if (all) 40 else 4, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium)
                    i?.trailers?.firstOrNull()?.let { t ->
                        FilledTonalButton({ outside(m, ctx, t.url) }, Modifier.padding(top = 8.dp), contentPadding = PaddingValues(14.dp, 6.dp)) { Icon(Icons.Default.PlayArrow, null, Modifier.size(20.dp)); Spacer(Modifier.width(6.dp)); Text(stringResource(R.string.ti_trailer)) }
                    }
                }
            }
        }
        val names = listOf(if (item.series) R.string.ti_episodes else R.string.ti_watch, R.string.ti_details, R.string.ti_images, R.string.ti_reviews)
        ScrollableTabRow(m.titlePage, Modifier.padding(vertical = 6.dp), containerColor = Color.Transparent, edgePadding = 0.dp, divider = {}) {
            names.forEachIndexed { n, t -> Tab(m.titlePage == n, { m.titlePage = n }, text = { Text(stringResource(t), maxLines = 1) }, unselectedContentColor = Dim) }
        }
    }
}

/** Details, pictures or reviews, as part of the list that already holds the head. */
fun LazyListScope.titlePage(m: AppModel, item: MediaItem, toSettings: () -> Unit, open: (Int) -> Unit) {
    val i = m.infos[m.seriesKey(item)]
    val id = item.imdb.ifEmpty { m.foundIds[m.seriesKey(item)] ?: "" }
    if (i == null) { item(key = "wait") { Box(Modifier.fillMaxWidth().padding(40.dp), Alignment.Center) { CircularProgressIndicator() } }; return }
    when (m.titlePage) {
        1 -> item(key = "details") {
            val ctx = LocalContext.current
            Column(Modifier.fillMaxWidth().padding(horizontal = 4.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                if (i.description.isNotEmpty()) Text(i.description)
                for ((h, t) in listOf(R.string.ti_cast to i.cast, R.string.ti_director to i.director, R.string.ti_writer to i.writer, R.string.ti_awards to i.awards, R.string.ti_country to i.country)) if (t.isNotEmpty()) {
                    Text(stringResource(h), Modifier.padding(top = 10.dp), color = Tan, style = MaterialTheme.typography.labelLarge); Text(t)
                }
                if (listOf(i.description, i.cast, i.director).all(String::isEmpty)) Text(stringResource(R.string.ti_nothing), color = Dim)
                if (id.isNotEmpty()) OutlinedButton({ outside(m, ctx, "https://www.imdb.com/title/$id/") }, Modifier.padding(top = 12.dp)) { Text(stringResource(R.string.ti_imdb)) }
            }
        }
        2 -> {
            val count = i.trailers.size + i.pictures.size
            if (count == 0) item(key = "none") { Text(stringResource(R.string.ti_no_images), Modifier.fillMaxWidth().padding(24.dp, 40.dp), color = Dim, textAlign = TextAlign.Center) }
            items((0 until count).chunked(2), key = { "p${it[0]}" }) { row ->
                val ctx = LocalContext.current
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(bottom = 8.dp)) {
                    row.forEach { n ->
                        val t = i.trailers.getOrNull(n)
                        Box(Modifier.weight(1f).aspectRatio(16f / 9).clip(RoundedCornerShape(10.dp)).background(Panel).clickable { if (t != null) outside(m, ctx, t.url) else open(n - i.trailers.size) }, Alignment.Center) {
                            if (!m.offline) NetImage(t?.thumb ?: i.pictures[n - i.trailers.size].small, Modifier.fillMaxSize())
                            if (t != null) {
                                Icon(Icons.Default.PlayArrow, stringResource(R.string.ti_trailer), Modifier.size(46.dp).clip(CircleShape).background(Teal.copy(alpha = 0.85f)).padding(8.dp), tint = Color.White)
                                if (t.name.isNotEmpty()) Text(t.name, Modifier.align(Alignment.BottomStart).fillMaxWidth().background(Color(0xB90C1118)).padding(6.dp, 2.dp), maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.labelSmall)
                            }
                        }
                    }
                    if (row.size == 1) Spacer(Modifier.weight(1f))
                }
            }
        }
        3 -> {
            if (id.isNotEmpty()) item(key = "links") {
                val ctx = LocalContext.current
                Row(Modifier.horizontalScroll(rememberScrollState()).padding(bottom = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    for ((t, u) in listOf("IMDb" to "https://www.imdb.com/title/$id/reviews/", "Letterboxd" to "https://letterboxd.com/imdb/$id/", "Metacritic" to "https://www.metacritic.com/search/${Uri.encode(item.title)}/"))
                        AssistChip({ outside(m, ctx, u) }, { Text(t) }, trailingIcon = { Icon(Icons.Default.OpenInNew, null, Modifier.size(16.dp)) })
                }
            }
            items(i.reviews.size, key = { "r$it" }) { n ->
                val r = i.reviews[n]; var whole by remember { mutableStateOf(false) }
                Card({ whole = !whole }, Modifier.fillMaxWidth().padding(bottom = 8.dp), colors = CardDefaults.cardColors(Panel)) {
                    Column(Modifier.padding(14.dp)) {
                        Row { Text(r.author, Modifier.weight(1f), fontWeight = FontWeight.Bold); if (r.rating > 0) Text("★ ${r.rating}", color = Tan) }
                        if (r.written.isNotEmpty()) Text(r.written, color = Dim, style = MaterialTheme.typography.labelSmall)
                        Text(r.text, Modifier.padding(top = 6.dp), maxLines = if (whole) 400 else 7, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodyMedium)
                    }
                }
            }
            if (i.reviews.isEmpty()) item(key = "nokey") {
                val key = m.choices.tmdb.isNotEmpty()
                Column(Modifier.padding(4.dp, 8.dp)) {
                    Text(stringResource(if (i.badKey) R.string.ti_bad_key else if (key) R.string.ti_no_reviews else R.string.ti_need_key), color = Dim)
                    if (!key || i.badKey) Button(toSettings, Modifier.padding(top = 10.dp)) { Text(stringResource(R.string.ti_add_key)) }
                }
            }
        }
    }
}

/** One picture on the whole screen; a swipe goes to the next one. */
@Composable
fun PictureViewer(pictures: List<Picture>, at: Int, close: () -> Unit) = Dialog(close, DialogProperties(usePlatformDefaultWidth = false)) {
    val state = rememberPagerState(at) { pictures.size }
    Box(Modifier.fillMaxSize().background(Color.Black)) {
        HorizontalPager(state, Modifier.fillMaxSize()) { n -> NetImage(pictures[n].large, Modifier.fillMaxSize().clickable(onClick = close), ContentScale.Fit) }
        Text("${state.currentPage + 1} / ${pictures.size}", Modifier.align(Alignment.BottomCenter).navigationBarsPadding().padding(16.dp), color = Dim)
        IconButton(close, Modifier.align(Alignment.TopEnd).statusBarsPadding()) { Icon(Icons.Default.Close, stringResource(R.string.close), tint = Color.White) }
    }
}
