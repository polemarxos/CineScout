package com.polemarxos.cinescout

import android.content.Intent
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.launch
import java.io.File

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun DownloadsScreen(m: AppModel, snack: SnackbarHostState, nav: @Composable () -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    /** "" = not asked yet, null = no answer. Asked through the very same way that the torrents take. */
    var address by remember { mutableStateOf<String?>(if (m.offline) m.demoAddress else "") }
    val some = Downloads.items.any { it.active }
    LaunchedEffect(some, m.wgOn) { if (!m.offline) while (some) { address = try { NetEngine.check() } catch (_: java.io.IOException) { null }; kotlinx.coroutines.delay(if (address == null) 8000 else 30_000) } }
    var gone by remember { mutableStateOf<Download?>(null) }
    Scaffold(snackbarHost = { SnackbarHost(snack) }, topBar = { TopAppBar(title = { Text(stringResource(R.string.downloads)) }) }, bottomBar = nav) { pad ->
        if (Downloads.items.isEmpty()) Column(Modifier.padding(pad).fillMaxSize().padding(40.dp), Arrangement.Center, Alignment.CenterHorizontally) {
            Icon(Icons.Default.Download, null, Modifier.size(64.dp), tint = Dim)
            Text(stringResource(R.string.dl_none), Modifier.padding(top = 16.dp), color = Dim, textAlign = TextAlign.Center)
        } else LazyColumn(Modifier.padding(pad).fillMaxSize()) {
            if (Downloads.items.any { it.active }) item(key = "ip") { AddressCard(m, address) }
            items(Downloads.items, key = { it.id }) { d ->
                val ready = d.state == Load.DONE
                fun play() {
                    if (!File(d.file).exists()) { m.message = m.text(R.string.dl_gone); return }
                    scope.launch {
                        PlayRequest.next = PlayRequest(d.item, Release("", 0, "", d.release, 0, 0, 0), null, d.file, d.subs, m.following(d.item))
                        ctx.startActivity(Intent(ctx, PlayerActivity::class.java))
                    }
                }
                ListItem(
                    modifier = Modifier.tvFrame(grow = 1f).clickable(ready) { play() },
                    colors = ListItemDefaults.colors(containerColor = Back),
                    headlineContent = { Text(d.item.display, maxLines = 2, overflow = TextOverflow.Ellipsis) },
                    supportingContent = {
                        Column {
                            Text(Downloads.status(ctx, d), color = if (ready) Good else if (d.state == Load.FAILED) Bad else Dim)
                            if (d.odd.isNotEmpty()) Text("⚠ " + stringResource(R.string.fake_maybe) + " " + stringResource(Fakes.text(d.odd)), color = Tan, style = MaterialTheme.typography.bodySmall)
                            if (d.active && d.state != Load.WAITING) {
                                val same = address.isNullOrEmpty() || address!!.startsWith(d.seen + " ")
                                Text(if (d.seen.isEmpty()) stringResource(R.string.ip_nobody) else "IP " + listOf(d.seen, d.seenElse).filter(String::isNotEmpty).joinToString(", ") + " · " + stringResource(R.string.ip_by, d.seenBy),
                                    color = if (d.seen.isEmpty()) Dim else if (m.wgOn && same && d.seenElse.isEmpty()) Good else Tan, style = MaterialTheme.typography.bodySmall)
                            }
                            if (d.state == Load.LOADING || (d.state == Load.PAUSED && d.percent > 0)) LinearProgressIndicator({ d.percent / 100f }, Modifier.fillMaxWidth().padding(top = 8.dp))
                        }
                    },
                    leadingContent = {
                        if (ready) IconButton({ play() }) { Icon(Icons.Default.PlayCircle, stringResource(R.string.watch), tint = Tan) }
                        else if (d.active) IconButton({ Downloads.pause(d) }) { Icon(Icons.Default.Pause, stringResource(R.string.pause), tint = Tan) }
                        else IconButton({ Downloads.resume(d) }) { Icon(if (d.state == Load.FAILED) Icons.Default.Refresh else Icons.Default.PlayArrow, stringResource(R.string.dl_continue), tint = Tan) }
                    },
                    trailingContent = { IconButton({ gone = d }) { Icon(Icons.Default.Delete, stringResource(R.string.remove)) } },
                )
            }
            item { Text(stringResource(if (Downloads.own) R.string.dl_where_own else R.string.dl_where), Modifier.padding(16.dp), color = Dim, style = MaterialTheme.typography.bodySmall) }
        }
    }
    gone?.let { d ->
        AlertDialog({ gone = null }, title = { Text(d.item.display) }, text = { Text(stringResource(if (d.state == Load.DONE) R.string.dl_del_done else R.string.dl_del_part)) },
            confirmButton = { TextButton({ gone = null; Downloads.remove(d, true) }) { Text(stringResource(R.string.dl_delete)) } },
            dismissButton = {
                Row {
                    if (d.state == Load.DONE) TextButton({ gone = null; Downloads.remove(d, false) }) { Text(stringResource(R.string.dl_only_list)) }
                    TextButton({ gone = null }) { Text(stringResource(R.string.cancel)) }
                }
            })
    }
}

/** Under which address the torrents go out, and what that means. */
@Composable
private fun AddressCard(m: AppModel, address: String?) {
    val c = if (address == "") Dim else if (address == null) Bad else if (m.wgOn) Good else Tan
    Row(Modifier.fillMaxWidth().padding(16.dp, 0.dp, 16.dp, 8.dp).clip(RoundedCornerShape(12.dp)).background(Panel).padding(14.dp, 10.dp), verticalAlignment = Alignment.CenterVertically) {
        Icon(if (m.wgOn) Icons.Default.VpnLock else Icons.Default.Public, null, tint = c); Spacer(Modifier.width(12.dp))
        Column {
            Text(if (address == "") stringResource(R.string.ip_checking) else if (address == null) stringResource(R.string.ip_silent) else stringResource(R.string.ip_torrents, address), style = MaterialTheme.typography.titleSmall)
            Text(stringResource(if (!m.wgOn) R.string.ip_normal else if (address == null) R.string.ip_waits else R.string.ip_only_wg), color = Dim, style = MaterialTheme.typography.bodySmall)
        }
    }
}
