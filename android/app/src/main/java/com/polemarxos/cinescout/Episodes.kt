package com.polemarxos.cinescout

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
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.format.FormatStyle

/** Seasons on top, the episodes of the chosen one below, all in order. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun EpisodesScreen(m: AppModel, item: MediaItem, all: List<Episode>, snack: SnackbarHostState, back: () -> Unit, choose: (Episode) -> Unit) {
    val seen = m.seen
    val next = remember(all, seen) { all.firstOrNull { it.season == item.season && it.number == item.episode && !m.watched(item, it) } ?: Catalog.nextEpisode(all, Instant.now()) { m.watched(item, it) } }
    var season by rememberSaveable(m.seriesKey(item)) { mutableIntStateOf(next?.season ?: all.first().season) }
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
        LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(bottom = 16.dp)) {
            item { Box(Modifier.padding(16.dp, 4.dp)) { About(m, item) } }
            stickyHeader {
                LazyRow(Modifier.fillMaxWidth().background(Back), contentPadding = PaddingValues(16.dp, 2.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(all.map { it.season }.distinct()) { s ->
                        FilterChip(season == s, { season = s }, { Text(if (s == 0) stringResource(R.string.specials) else stringResource(R.string.season) + " $s") })
                    }
                }
            }
            items(all.filter { it.season == season }, key = { "${it.season}x${it.number}" }) { e ->
                val done = remember(seen, e) { m.watched(item, e) }
                val at = remember(seen, e) { m.leftAt(item, e) }
                val soon = e.aired != null && e.aired > Instant.now()
                ListItem(
                    modifier = Modifier.clickable { choose(e) },
                    colors = ListItemDefaults.colors(containerColor = if (e == next) Panel else Back),
                    leadingContent = { Text("${e.number}", Modifier.widthIn(min = 28.dp), color = if (soon) Dim else Tan, textAlign = TextAlign.End, style = MaterialTheme.typography.titleMedium) },
                    headlineContent = { Text(e.title.ifEmpty { stringResource(R.string.episode) + " ${e.number}" }, color = if (soon) Dim else MaterialTheme.colorScheme.onSurface) },
                    supportingContent = {
                        val d = e.aired?.let(date::format) ?: ""
                        val t = if (at > 0) stringResource(R.string.left_at, at / 60) else ""
                        listOf(d, t).filter(String::isNotEmpty).joinToString(" · ").let { if (it.isNotEmpty()) Text(it, color = if (at > 0) Tan else Dim) }
                    },
                    trailingContent = if (done && at == 0) ({ Icon(Icons.Default.CheckCircle, stringResource(R.string.watched), tint = Good) }) else null,
                )
            }
        }
    }
}
