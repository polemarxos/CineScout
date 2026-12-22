package com.polemarxos.cinescout

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.ContentPaste
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.VpnLock
import androidx.compose.material3.*
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions

/** Grey: normal connection. Green: everything goes through WireGuard. Red: it is down and nothing is sent. */
@Composable
fun NetIcon(m: AppModel, go: () -> Unit) = IconButton(go) {
    Icon(Icons.Default.VpnLock, stringResource(R.string.network), tint = if (!m.wgOn) Dim else when (m.netUp) { true -> Good; false -> Bad; null -> Tan })
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun NetworkScreen(m: AppModel, snack: SnackbarHostState, back: () -> Unit) {
    val file = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { if (it != null) m.loadWg(it) }
    val scan = rememberLauncherForActivityResult(ScanContract()) { r -> r.contents?.let { m.takeWg(it) } }
    val clip = LocalClipboardManager.current
    Scaffold(snackbarHost = { SnackbarHost(snack) }, topBar = {
        TopAppBar(navigationIcon = { IconButton(back) { Icon(Icons.AutoMirrored.Filled.ArrowBack, stringResource(R.string.back)) } }, title = { Text(stringResource(R.string.network)) })
    }) { pad ->
        Column(Modifier.padding(pad).verticalScroll(rememberScrollState()).padding(20.dp, 8.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(stringResource(R.string.wg_only), Modifier.weight(1f), style = MaterialTheme.typography.titleMedium)
                Switch(m.wgOn, { m.switchNet(it) }, enabled = !m.netBusy)
            }
            Text(stringResource(R.string.net_info), color = Dim)
            HorizontalDivider()
            val host = Regex("(?im)^\\s*Endpoint\\s*=\\s*(\\S+)").find(m.wgText)?.groupValues?.get(1)
            Text(if (m.wgText.isEmpty()) stringResource(R.string.wg_none) else stringResource(R.string.wg_loaded, host ?: "?"), color = if (m.wgText.isEmpty()) Dim else Good)
            Line(Icons.Default.FolderOpen, R.string.wg_file, !m.netBusy) { file.launch(arrayOf("*/*")) }
            Line(Icons.Default.QrCodeScanner, R.string.scan, !m.netBusy) { scan.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setBeepEnabled(false).setOrientationLocked(false).setPrompt("")) }
            Line(Icons.Default.ContentPaste, R.string.paste, !m.netBusy) { m.takeWg(clip.getText()?.text ?: "") }
            if (m.wgOn) Button({ m.switchNet(true) }, Modifier.fillMaxWidth(), enabled = !m.netBusy) { Text(stringResource(R.string.net_test)) }
            if (m.netBusy) LinearProgressIndicator(Modifier.fillMaxWidth())
            if (m.netNote.isNotEmpty()) Text(m.netNote, color = if (m.netGood) Good else if (m.netBusy) Dim else Bad)
        }
    }
}

@Composable
private fun Line(icon: ImageVector, text: Int, on: Boolean, go: () -> Unit) = OutlinedButton(go, Modifier.fillMaxWidth(), enabled = on) {
    Icon(icon, null); Spacer(Modifier.width(8.dp)); Text(stringResource(text))
}
