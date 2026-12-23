package com.polemarxos.cinescout

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.PlaylistAdd
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.unit.dp

/** The list as a wall of posters, like Discover. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ListScreen(m: AppModel, snack: SnackbarHostState, nav: @Composable () -> Unit, toNet: () -> Unit, toServer: () -> Unit, toSettings: () -> Unit, open: (MediaItem) -> Unit) {
    var adding by rememberSaveable { mutableStateOf(false) }
    var clearing by rememberSaveable { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    var filter by rememberSaveable { mutableStateOf("") }
    var kind by rememberSaveable { mutableIntStateOf(0) }
    var order by rememberSaveable { mutableIntStateOf(0) }
    val tv = LocalTv.current
    var place by rememberSaveable { mutableStateOf("") }
    val back = remember { place }; val since = remember { Remote.keys }
    val here = remember { androidx.compose.ui.focus.FocusRequester() }
    val pick = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { if (it != null) m.loadUri(it) }
    Scaffold(
        snackbarHost = { SnackbarHost(snack) }, bottomBar = nav,
        topBar = {
            TopAppBar(
                navigationIcon = { if (!tv) Image(painterResource(R.drawable.icon), null, Modifier.padding(horizontal = 10.dp).size(42.dp)) },
                title = { Text(stringResource(R.string.my_list), fontWeight = FontWeight.Bold) },
                actions = {
                    Box {
                        IconButton({ menu = true }) { Icon(Icons.Default.Add, stringResource(R.string.add)) }
                        DropdownMenu(menu, { menu = false }) {
                            DropdownMenuItem({ Text(stringResource(R.string.add)) }, { menu = false; adding = true }, leadingIcon = { Icon(Icons.AutoMirrored.Filled.PlaylistAdd, null) })
                            DropdownMenuItem({ Text(stringResource(R.string.load)) }, { menu = false; pick.launch(arrayOf("*/*")) }, leadingIcon = { Icon(Icons.Default.FolderOpen, null) })
                            DropdownMenuItem({ Text(stringResource(R.string.clear)) }, { menu = false; clearing = true }, enabled = m.items.isNotEmpty(), leadingIcon = { Icon(Icons.Default.DeleteSweep, null) })
                        }
                    }
                    if (!tv) { NetIcon(m, toNet); IconButton(toSettings) { Icon(Icons.Default.Settings, stringResource(R.string.settings)) } }
                },
            )
        },
    ) { pad ->
        Column(Modifier.padding(pad).fillMaxSize()) {
            if (m.link != Link.OK) Text(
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
                if (m.items.size > 8) OutlinedTextField(filter, { filter = it }, Modifier.fillMaxWidth().padding(16.dp, 0.dp, 16.dp, 4.dp), singleLine = true,
                    placeholder = { Text(stringResource(R.string.filter)) }, leadingIcon = { Icon(Icons.Default.Search, null) })
                Row(Modifier.horizontalScroll(rememberScrollState()).padding(16.dp, 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    listOf(R.string.all, R.string.movies, R.string.series_many).forEachIndexed { i, t -> Chip(kind == i, { kind = i }, { Text(stringResource(t)) }) }
                    VerticalDivider(Modifier.height(24.dp))
                    listOf(R.string.or_added, R.string.newest, R.string.or_title).forEachIndexed { i, t -> Chip(order == i, { order = i }, { Text(stringResource(t)) }) }
                }
                val f = if (m.items.size > 8) normalize(filter) else ""
                val some = m.items.filter { (kind == 0 || it.series == (kind == 2)) && (f.isEmpty() || f in normalize(it.title + " " + it.altTitle)) }
                val shown = when (order) { 0 -> some.reversed(); 1 -> some.sortedByDescending { it.year }; else -> some.sortedBy { it.title.lowercase() } }
                LazyVerticalGrid(GridCells.Adaptive(if (tv) 118.dp else 108.dp), Modifier.weight(1f).then(if (tv) Modifier.backTo(here) else Modifier), contentPadding = if (tv) PaddingValues(26.dp, 10.dp, 26.dp, 28.dp) else PaddingValues(12.dp, 4.dp, 12.dp, 16.dp), horizontalArrangement = Arrangement.spacedBy(if (tv) 16.dp else 10.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    items(shown, key = { it.key }) { it ->
                        val id by produceState(it.imdb, it.key) { if (value.isEmpty() && !m.offline) value = m.idOf(it) }
                        val badge = stateOf(it.status)
                        Poster(Entry(id, it.title, it.year, it.series), !m.offline && id.isNotEmpty(), listOf(if (it.year > 0) "${it.year}" else "", it.code).filter(String::isNotEmpty).joinToString(" · "),
                            badge?.let { b -> stringResource(b.first) } ?: "", badge?.second ?: Dim, start = (if (it.key == place) Modifier.focusRequester(here) else Modifier).startHere(it.key == back.ifEmpty { shown[0].key }, since), seen = { place = it.key }) { open(it) }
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

private fun stateOf(s: Status): Pair<Int, Color>? = when (s) {
    Status.WAITING -> null
    Status.FOUND -> R.string.st_found to Good
    Status.NOT_FOUND -> R.string.st_none to Tan
    Status.SENT -> R.string.st_sent to Good
    Status.FAILED -> R.string.st_failed to Bad
    Status.READY -> R.string.st_ready to Good
}
