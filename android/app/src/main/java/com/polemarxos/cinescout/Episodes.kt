package com.polemarxos.cinescout

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.PlaylistAdd
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Download
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle

/** Android's own questions before the first download. */
@Composable
fun rememberAllow(done: (Boolean) -> Unit): () -> Unit {
    val l = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { got -> done(got[Manifest.permission.WRITE_EXTERNAL_STORAGE] != false) }
    return { l.launch(if (Build.VERSION.SDK_INT >= 33) arrayOf(Manifest.permission.POST_NOTIFICATIONS) else if (Build.VERSION.SDK_INT == 29) arrayOf(Manifest.permission.WRITE_EXTERNAL_STORAGE) else emptyArray()) }
}

/** Seasons on top, the episodes of the chosen one below, all in order. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun EpisodesScreen(m: AppModel, item: MediaItem, all: List<Episode>, snack: SnackbarHostState, toSettings: () -> Unit, back: () -> Unit, choose: (Episode) -> Unit) {
    val seen = m.seen
    val next = remember(all, seen) { all.firstOrNull { it.season == item.season && it.number == item.episode && !m.watched(item, it) } ?: Catalog.nextEpisode(all, Instant.now()) { m.watched(item, it) } }
    var season by rememberSaveable(m.seriesKey(item)) { mutableIntStateOf(next?.season ?: all.first().season) }
    m.plan?.let { x ->
        val allow = rememberAllow { ok -> m.plan = null; if (ok) m.downloadPlan(x) else m.message = m.text(R.string.dl_allow) }
        AlertDialog({ m.plan = null }, title = { Text(x.name) }, text = {
            Text(listOfNotNull(stringResource(R.string.se_ask, x.parts.size, formatSize(x.size)), if (x.missing > 0) stringResource(R.string.se_missing, x.missing) else null,
                if (m.metered()) stringResource(R.string.dl_metered, formatSize(x.size)) else null, if (!m.wgOn && !m.noticeSeen) stringResource(R.string.notice) else null).joinToString("\n\n"))
        }, confirmButton = { TextButton({ m.noticeSeen = true; allow() }) { Text(stringResource(R.string.dl)) } }, dismissButton = { TextButton({ m.plan = null }) { Text(stringResource(R.string.cancel)) } })
    }
    var picture by remember { mutableIntStateOf(-1) }
    if (picture >= 0) PictureViewer(m.infos[m.seriesKey(item)]?.pictures.orEmpty(), picture) { picture = -1 }
    val list = androidx.compose.foundation.lazy.rememberLazyListState()
    val since = remember { Remote.keys }
    if (LocalTv.current) LaunchedEffect(all.size) { val i = all.filter { it.season == season }.indexOf(next); if (i >= 0 && m.titlePage == 0 && Remote.keys == since) list.scrollToItem(3 + i, -160) }
    val date = remember { DateTimeFormatter.ofLocalizedDate(FormatStyle.MEDIUM).withZone(ZoneId.systemDefault()) }
    Scaffold(
        snackbarHost = { SnackbarHost(snack) },
        topBar = {
            TopAppBar(
                navigationIcon = { IconButton(back) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) } },
                title = { Text(item.copy(season = 0, episode = 0).display, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                actions = {
                    if (m.items.any { it.key == item.key }) IconButton({ m.remove(item); back() }) { Icon(Icons.Default.Delete, stringResource(R.string.remove)) }
                    else IconButton({ m.keep(item) }) { Icon(Icons.AutoMirrored.Filled.PlaylistAdd, stringResource(R.string.keep)) }
                },
            )
        },
    ) { pad ->
        LazyColumn(Modifier.padding(pad).fillMaxSize(), list, contentPadding = if (m.titlePage == 0) PaddingValues(bottom = 16.dp) else PaddingValues(12.dp, 0.dp, 12.dp, 16.dp)) {
            item { Box(Modifier.padding(16.dp, 4.dp)) { TitleHead(m, item) } }
            if (m.titlePage != 0) { titlePage(m, item, toSettings) { picture = it }; return@LazyColumn }
            stickyHeader {
                LazyRow(Modifier.fillMaxWidth().background(Back), contentPadding = PaddingValues(16.dp, 2.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(all.map { it.season }.distinct()) { s ->
                        Chip(season == s, { season = s }, { Text(if (s == 0) stringResource(R.string.specials) else stringResource(R.string.season) + " $s") })
                    }
                }
            }
            item(key = "season") {
                val p = m.progress
                if (p == null) OutlinedButton({ m.planSeason(item, season) }, Modifier.fillMaxWidth().padding(16.dp, 4.dp), enabled = m.server != null) {
                    Icon(Icons.Default.Download, null); Spacer(Modifier.width(8.dp)); Text(stringResource(R.string.se_get))
                } else Column(Modifier.padding(16.dp, 8.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) { Text(m.progressText, Modifier.weight(1f), color = Dim, maxLines = 1, overflow = TextOverflow.Ellipsis); TextButton({ m.stop() }) { Text(stringResource(R.string.stop)) } }
                    LinearProgressIndicator({ p.first / p.second.toFloat() }, Modifier.fillMaxWidth())
                }
            }
            items(all.filter { it.season == season }, key = { "${it.season}x${it.number}" }) { e ->
                val done = remember(seen, e) { m.watched(item, e) }
                val at = remember(seen, e) { m.leftAt(item, e) }
                val soon = e.aired != null && e.aired > Instant.now()
                Framed { ListItem(
                    modifier = Modifier.startHere(e == next, since).tvFrame(grow = 1f).clickable { choose(e) },
                    colors = ListItemDefaults.colors(containerColor = if (e == next) Panel else Back),
                    leadingContent = { Text("${e.number}", Modifier.widthIn(min = 28.dp), color = if (soon) Dim else Tan, textAlign = TextAlign.End, style = MaterialTheme.typography.titleMedium) },
                    headlineContent = { Text(e.title.ifEmpty { stringResource(R.string.episode) + " ${e.number}" }, color = if (soon) Dim else MaterialTheme.colorScheme.onSurface) },
                    supportingContent = {
                        val d = e.aired?.let(date::format) ?: ""
                        val t = if (at > 0) stringResource(R.string.left_at, at / 60) else ""
                        listOf(d, t).filter(String::isNotEmpty).joinToString(" · ").let { if (it.isNotEmpty()) Text(it, color = if (at > 0) Tan else Dim) }
                    },
                    trailingContent = if (done && at == 0) ({ Icon(Icons.Default.CheckCircle, stringResource(R.string.watched), tint = Good) }) else null,
                ) }
            }
        }
    }
}
