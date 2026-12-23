package com.polemarxos.cinescout

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SettingsScreen(m: AppModel, snack: SnackbarHostState, code: (String) -> Unit, toServer: () -> Unit, toNet: () -> Unit, back: () -> Unit) {
    val c = m.choices
    val scan = rememberLauncherForActivityResult(ScanContract()) { r -> r.contents?.let(code) }
    var first by remember { mutableStateOf(c.first) }
    var second by remember { mutableStateOf(c.second) }
    var size by remember { mutableIntStateOf(c.size) }
    var color by remember { mutableIntStateOf(c.color) }
    var box by remember { mutableStateOf(c.box) }
    var alerts by remember { mutableStateOf(c.alerts) }
    Scaffold(snackbarHost = { SnackbarHost(snack) }, topBar = {
        TopAppBar(navigationIcon = { IconButton(back) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) } }, title = { Text(stringResource(R.string.settings)) })
    }) { pad ->
        Column(Modifier.padding(pad).verticalScroll(rememberScrollState()).padding(20.dp, 4.dp, 20.dp, 24.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            FindComputer(m)
            if (hasCamera()) OutlinedButton({ scan.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setBeepEnabled(false).setOrientationLocked(false).setPrompt("")) }, Modifier.fillMaxWidth()) {
                Icon(Icons.Default.QrCodeScanner, null); Spacer(Modifier.width(8.dp)); Text(stringResource(R.string.scan))
            }
            Text(stringResource(R.string.set_scan), color = Dim, style = MaterialTheme.typography.bodySmall)
            Go(Icons.Default.Dns, stringResource(R.string.server), if (m.link == Link.NONE) stringResource(R.string.set_none) else m.linkText, m.link.color, toServer)
            Go(Icons.Default.VpnLock, stringResource(R.string.network), stringResource(if (!m.wgOn) R.string.set_direct else R.string.wg_only), if (!m.wgOn) Dim else if (m.netUp == true) Good else Bad, toNet)
            Head(R.string.sync)
            val peer = m.peer
            if (peer == null) Text(stringResource(R.string.sy_how), color = Dim)
            else {
                Text(m.syncText.ifEmpty { stringResource(R.string.sy_wait) }, color = if (m.syncText.isEmpty()) Dim else if (m.syncGood) Good else Tan)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    OutlinedButton({ m.syncSoon(0) }) { Text(stringResource(R.string.sy_now)) }
                    TextButton({ m.pair(null) }) { Text(stringResource(R.string.sy_stop)) }
                }
            }
            Head(R.string.subtitles)
            Lang(R.string.sub_first, first, false) { first = it; c.first = it; Catalog.languages = c.languages }
            Lang(R.string.sub_second, second, true) { second = it; c.second = it; Catalog.languages = c.languages }
            SubtitleLook(size, color, box, { size = it; c.size = it }, { color = it; c.color = it }, { box = it; c.box = it })
            var subdl by remember { mutableStateOf(c.subdl) }
            var seen by remember { mutableStateOf(false) }
            val here = androidx.compose.ui.platform.LocalContext.current
            Text(stringResource(R.string.sub_key_how), color = Dim, style = MaterialTheme.typography.bodySmall)
            OutlinedTextField(subdl, { subdl = it; c.subdl = it }, Modifier.fillMaxWidth().onFocusChanged { seen = it.isFocused },
                visualTransformation = if (seen) androidx.compose.ui.text.input.VisualTransformation.None else androidx.compose.ui.text.input.PasswordVisualTransformation(), label = { Text(stringResource(R.string.sub_key)) }, singleLine = true)
            TextButton({ outside(m, here, "https://subdl.com/api-doc") }) { Text(stringResource(R.string.ti_get_key)) }
            Head(R.string.series_many)
            Row(Modifier.fillMaxWidth().clickable { alerts = !alerts; c.alerts = alerts; EpisodeWorker.plan(m.getApplication(), alerts) }, verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.al_on), Modifier.weight(1f)); Switch(alerts, null)
            }
            Head(R.string.discover)
            Row(Modifier.fillMaxWidth().clickable { m.changeBlank(!m.hideBlank) }, verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) { Text(stringResource(R.string.blank)); Text(stringResource(R.string.blank_note), color = Dim, style = MaterialTheme.typography.bodySmall) }
                Switch(m.hideBlank, null)
            }
            Head(R.string.ti_more)
            var tmdb by remember { mutableStateOf(c.tmdb) }
            val site = androidx.compose.ui.platform.LocalContext.current
            Text(stringResource(R.string.ti_key_how), color = Dim, style = MaterialTheme.typography.bodySmall)
            var typing by remember { mutableStateOf(false) } // hidden otherwise, so that the key is not in a screenshot
            OutlinedTextField(tmdb, { tmdb = it; m.changeTmdb(it) }, Modifier.fillMaxWidth().onFocusChanged { typing = it.isFocused },
                visualTransformation = if (typing) androidx.compose.ui.text.input.VisualTransformation.None else androidx.compose.ui.text.input.PasswordVisualTransformation(), label = { Text(stringResource(R.string.ti_key)) }, singleLine = true)
            TextButton({ outside(m, site, "https://www.themoviedb.org/settings/api") }) { Text(stringResource(R.string.ti_get_key)) }
            HorizontalDivider(Modifier.padding(vertical = 8.dp))
            var debug by remember { mutableStateOf(c.debug) }
            val ctx = androidx.compose.ui.platform.LocalContext.current
            val scope = rememberCoroutineScope()
            Row(Modifier.fillMaxWidth().clickable { debug = !debug; c.debug = debug; DebugLog.on = debug }, verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.log_on), Modifier.weight(1f)); Switch(debug, null)
            }
            OutlinedButton({ scope.launch { try { ctx.startActivity(DebugLog.share(ctx, m.about())) } catch (e: java.io.IOException) { m.message = e.message } } }, Modifier.fillMaxWidth()) {
                Icon(Icons.Default.BugReport, null); Spacer(Modifier.width(8.dp)); Text(stringResource(R.string.log_share))
            }
            Text(stringResource(R.string.log_note), color = Dim, style = MaterialTheme.typography.bodySmall)
            Text("CineScout ${m.version}", color = Dim)
            UpdateCard(m)
            var auto by remember { mutableStateOf(c.autoUpdate) }
            Row(Modifier.fillMaxWidth().clickable { auto = !auto; m.changeAuto(auto) }, verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.up_auto), Modifier.weight(1f)); Switch(auto, null)
            }
            val may = ctx.packageManager.canRequestPackageInstalls()
            if (auto && !may && android.os.Build.VERSION.SDK_INT >= 31) {
                Text(stringResource(R.string.up_allow_how), color = Dim, style = MaterialTheme.typography.bodySmall)
                TextButton({ try { ctx.startActivity(android.content.Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, android.net.Uri.parse("package:" + ctx.packageName))) } catch (_: android.content.ActivityNotFoundException) { } }) { Text(stringResource(R.string.up_allow)) }
            }
            OutlinedButton({ m.lookForUpdate(true) }, Modifier.fillMaxWidth()) { Text(stringResource(R.string.up_check)) }
        }
    }
}

@Composable
private fun Head(t: Int) = Text(stringResource(t), Modifier.padding(top = 14.dp), style = MaterialTheme.typography.titleMedium)

@Composable
private fun Go(icon: androidx.compose.ui.graphics.vector.ImageVector, title: String, note: String, color: Color, go: () -> Unit) = ListItem(
    { Text(title) }, Modifier.tvFrame(RoundedCornerShape(12.dp), 1f).clip(RoundedCornerShape(12.dp)).clickable(onClick = go), supportingContent = { Text(note, color = color) },
    leadingContent = { Icon(icon, null, tint = Tan) }, trailingContent = { Icon(Icons.Default.ChevronRight, null) }, colors = ListItemDefaults.colors(containerColor = Panel))

@Composable
private fun Lang(label: Int, code: String, none: Boolean, set: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    Row(Modifier.fillMaxWidth().clickable { open = true }.padding(vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(stringResource(label), Modifier.weight(1f))
        Box {
            Row { Text(if (code.isEmpty()) stringResource(R.string.sub_none) else Languages.name(code), color = Tan); Icon(Icons.Default.ArrowDropDown, null) }
            DropdownMenu(open, { open = false }) {
                if (none) DropdownMenuItem({ Text(stringResource(R.string.sub_none)) }, { open = false; set("") })
                Languages.all.forEach { l -> DropdownMenuItem({ Text(l.name) }, { open = false; set(l.code) }) }
            }
        }
    }
}

/** Size, colour and box, with a sample. */
@Composable
fun SubtitleLook(size: Int, color: Int, box: Boolean, setSize: (Int) -> Unit, setColor: (Int) -> Unit, setBox: (Boolean) -> Unit) {
    val c = Color(0xFF000000 or Choices.colors[color].toLong())
    Box(Modifier.fillMaxWidth().height(84.dp).clip(RoundedCornerShape(12.dp)).background(Brush.linearGradient(listOf(Color(0xFF466076), Color(0xFF1E2632)))), Alignment.Center) {
        Text(stringResource(R.string.sub_sample), Modifier.background(if (box) Color(0xAA000000) else Color.Transparent).padding(8.dp, 3.dp), textAlign = TextAlign.Center,
            style = TextStyle(color = c, fontSize = listOf(13, 16, 20, 25)[size].sp, shadow = Shadow(Color.Black, Offset(2f, 2f), 5f)))
    }
    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        listOf(R.string.size_0, R.string.size_1, R.string.size_2, R.string.size_3).forEachIndexed { i, t -> Chip(size == i, { setSize(i) }, { Text(stringResource(t)) }) }
    }
    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        listOf(R.string.col_0, R.string.col_1, R.string.col_2, R.string.col_3).forEachIndexed { i, t ->
            FilterChip(color == i, { setColor(i) }, { Text(stringResource(t)) }, leadingIcon = { Box(Modifier.size(14.dp).clip(RoundedCornerShape(7.dp)).background(Color(0xFF000000 or Choices.colors[i].toLong()))) })
        }
    }
    Row(Modifier.fillMaxWidth().clickable { setBox(!box) }, verticalAlignment = Alignment.CenterVertically) { Text(stringResource(R.string.sub_box), Modifier.weight(1f)); Switch(box, null) }
}
