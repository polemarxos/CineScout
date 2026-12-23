package com.polemarxos.cinescout

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.speech.RecognizerIntent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.border
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.PlaylistAdd
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.*
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.zIndex
import kotlinx.coroutines.delay

/** What is different on a television: seen from the sofa, and used with a remote control. */
object Remote {
    fun on(c: Context) = c.resources.configuration.uiMode and Configuration.UI_MODE_TYPE_MASK == Configuration.UI_MODE_TYPE_TELEVISION ||
        c.packageManager.hasSystemFeature(PackageManager.FEATURE_LEANBACK)

    /** How many keys were pressed. Who already moves around is not taken somewhere else. */
    @Volatile var keys = 0; private set
    fun key(e: android.view.KeyEvent) { if (e.action == android.view.KeyEvent.ACTION_DOWN) keys++ }

    /** Seconds of one step while an arrow is held down: small ones first, then bigger. */
    fun step(held: Int) = if (held < 5) 10 else if (held < 15) 30 else 60

    /** Near the end, where the names go by: the next episode is offered. */
    fun nearEnd(time: Long, length: Long) = length > 120_000 && time >= maxOf(length * 945 / 1000, length - 90_000)
}

val LocalTv = staticCompositionLocalOf { false }
internal val Ring = Color(0xFFFFC86B)

/** A bright frame, and a little bigger, where the remote control is. Goes before clip and clickable. */
fun Modifier.tvFrame(shape: Shape = RoundedCornerShape(10.dp), grow: Float = 1.07f, seen: () -> Unit = {}): Modifier = composed {
    if (!LocalTv.current) return@composed Modifier
    var on by remember { mutableStateOf(false) }
    val size by animateFloatAsState(if (on) grow else 1f, label = "focus")
    Modifier.onFocusChanged { if (it.hasFocus && !on) seen(); on = it.hasFocus }.zIndex(if (on) 1f else 0f)
        .graphicsLayer { scaleX = size; scaleY = size }.border(3.dp, if (on) Ring else Color.Transparent, shape)
}

/** Coming back from the menu one lands where one was, and not at the first thing beside it. */
fun Modifier.backTo(here: FocusRequester) = focusProperties {
    onEnter = { if (requestedFocusDirection == FocusDirection.Right) try { here.requestFocus() } catch (_: IllegalStateException) { } }
}.focusGroup()

/** The remote control starts here, unless a key was pressed since then. */
@Composable
fun Modifier.startHere(on: Boolean, since: Int): Modifier {
    if (!LocalTv.current || !on) return this
    val r = remember { FocusRequester() }
    val mode = androidx.compose.ui.platform.LocalInputModeManager.current
    LaunchedEffect(Unit) {
        mode.requestInputMode(androidx.compose.ui.input.InputMode.Keyboard) // while Android thinks of fingers, buttons take no focus
        for (i in 1..12) {
            if (Remote.keys != since) return@LaunchedEffect
            try { if (r.requestFocus()) return@LaunchedEffect } catch (_: IllegalStateException) { }
            delay(60)
        }
    }
    return focusRequester(r)
}

/** The menu on the left side. Coming from the pictures one lands on the page that is open. */
@Composable
fun SideMenu(tab: Int, busy: Int, link: Link, net: ImageVector, netColor: Color, go: (Int) -> Unit, toNet: () -> Unit, toSettings: () -> Unit) = Framed {
    val here = remember { FocusRequester() }
    Column(Modifier.width(112.dp).fillMaxHeight().background(Panel).padding(10.dp, 18.dp)
        .focusProperties { onEnter = { here.requestFocus() } }.focusGroup(), verticalArrangement = Arrangement.spacedBy(8.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        androidx.compose.foundation.Image(androidx.compose.ui.res.painterResource(R.drawable.icon), "CineScout", Modifier.size(54.dp))
        Spacer(Modifier.height(2.dp))
        @Composable fun one(i: ImageVector, t: String, on: Boolean, tint: Color, badge: Int = 0, press: () -> Unit) {
            Column(Modifier.fillMaxWidth().then(if (on) Modifier.focusRequester(here) else Modifier).tvFrame(RoundedCornerShape(12.dp), 1f).clip(RoundedCornerShape(12.dp))
                .background(if (on) Color(0xFF24535B) else Color.Transparent).clickable(role = Role.Tab, onClick = press).padding(4.dp, 9.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                BadgedBox({ if (badge > 0) Badge { Text("$badge") } }) { Icon(i, null, tint = tint) }
                Text(t, Modifier.padding(top = 4.dp), color = Color.White, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center, style = MaterialTheme.typography.labelMedium)
            }
        }
        one(Icons.Default.Explore, stringResource(R.string.discover), tab == 0, Color.White) { go(0) }
        one(Icons.AutoMirrored.Filled.PlaylistAdd, stringResource(R.string.my_list), tab == 1, Color.White) { go(1) }
        one(Icons.Default.Download, stringResource(R.string.downloads), tab == 2, Color.White, busy) { go(2) }
        Spacer(Modifier.weight(1f))
        one(net, stringResource(R.string.network), false, netColor, press = toNet)
        one(Icons.Default.Settings, stringResource(R.string.settings), false, if (link == Link.ERROR) Bad else Color.White, press = toSettings)
    }
}

/** Asks the device to listen. null where nothing on it can. */
@Composable
fun rememberVoice(heard: (String) -> Unit): (() -> Unit)? {
    val c = LocalContext.current
    val ask = remember { Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH).putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_WEB_SEARCH).putExtra(RecognizerIntent.EXTRA_PROMPT, c.getString(R.string.voice_say)) }
    val can = remember { ask.resolveActivity(c.packageManager) != null }
    val l = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        r.data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull { it.isNotBlank() }?.let(heard)
    }
    return if (can) ({ try { l.launch(ask) } catch (_: ActivityNotFoundException) { } }) else null
}

/** A button until OK is pressed: a text field would open the keyboard each time that one only passes by. */
@Composable
fun TvSearch(text: String, change: (String) -> Unit, done: () -> Unit, modifier: Modifier) {
    var writing by remember { mutableStateOf(false) }
    var was by remember { mutableStateOf(false) }
    if (writing) {
        val r = remember { FocusRequester() }
        LaunchedEffect(Unit) { r.requestFocus() }
        OutlinedTextField(text, change, modifier.focusRequester(r).onFocusChanged { if (it.isFocused) was = true else if (was) { writing = false; was = false } }, singleLine = true,
            placeholder = { Text(stringResource(R.string.find)) }, leadingIcon = { Icon(Icons.Default.Search, null) },
            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = { writing = false; was = false; done() }))
    } else Framed { Row(modifier.tvFrame(RoundedCornerShape(24.dp), 1.02f).clip(RoundedCornerShape(24.dp)).background(Panel).clickable { writing = true }.padding(16.dp, 11.dp), verticalAlignment = Alignment.CenterVertically) {
        Icon(Icons.Default.Search, null, tint = Dim); Spacer(Modifier.width(10.dp))
        Text(text.ifEmpty { stringResource(R.string.find) }, color = if (text.isEmpty()) Dim else Color.White, maxLines = 1, overflow = TextOverflow.Ellipsis)
    } }
}

/** What has the frame needs no veil over its picture. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun Framed(content: @Composable () -> Unit) = if (!LocalTv.current) content() else CompositionLocalProvider(LocalRippleConfiguration provides null, content = content)

/** On a television what has the focus stays in the middle, so nothing is cut off and one sees what comes next. */
@OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)
internal val Middle = object : androidx.compose.foundation.gestures.BringIntoViewSpec {
    override fun calculateScrollDistance(offset: Float, size: Float, containerSize: Float) = if (size >= containerSize) offset else offset - (containerSize - size) / 2
}

@Composable
fun Chip(on: Boolean, press: () -> Unit, label: @Composable () -> Unit, trailingIcon: (@Composable () -> Unit)? = null) = Framed {
    FilterChip(on, press, label, Modifier.tvFrame(RoundedCornerShape(8.dp)), trailingIcon = trailingIcon)
}

/** A round button with the frame of the television. */
@Composable
fun RoundButton(icon: ImageVector, text: String, modifier: Modifier = Modifier, tint: Color = Color.White, press: () -> Unit) =
    Framed { IconButton(press, modifier.tvFrame(CircleShape, 1.1f)) { Icon(icon, text, tint = tint) } }

/** One line of the list beside the picture. */
@Composable
fun SideLine(text: String, on: Boolean, modifier: Modifier = Modifier, sub: String = "", press: () -> Unit) = Framed {
    Row(modifier.fillMaxWidth().tvFrame(RoundedCornerShape(10.dp), 1f).clip(RoundedCornerShape(10.dp)).background(if (on) Color(0xFF24535B) else Color(0xFF26313F)).clickable(onClick = press).padding(16.dp, 12.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(text, color = Color.White, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.titleMedium)
            if (sub.isNotEmpty()) Text(sub, color = Dim, maxLines = 1, overflow = TextOverflow.Ellipsis, style = MaterialTheme.typography.bodySmall)
        }
        if (on) Icon(Icons.Default.Check, null, tint = Color.White)
    }
}
