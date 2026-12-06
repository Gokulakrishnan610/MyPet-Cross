@file:OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class)

package dev.rova.app.ui

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.VolumeOff
import androidx.compose.material.icons.filled.VolumeUp
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.google.mlkit.vision.barcode.BarcodeScannerOptions
import com.google.mlkit.vision.barcode.BarcodeScanning
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.common.InputImage
import dev.rova.app.LinkViewModel
import dev.rova.app.PhoneAssistant
import dev.rova.app.R
import dev.rova.app.Route
import dev.rova.app.Speaker
import dev.rova.link.Action
import dev.rova.link.Job
import dev.rova.link.JobState
import dev.rova.link.ModelInfo
import dev.rova.link.Operation
import java.util.concurrent.Executors

@Composable
private fun MenuRow(label: String, detail: String, onClick: () -> Unit) {
    Card(onClick = onClick, Modifier.fillMaxWidth(), shape = MaterialTheme.shapes.medium,
         colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.7f))) {
        Column(Modifier.padding(16.dp)) {
            Text(label, style = MaterialTheme.typography.titleSmall, fontWeight = FontWeight.Bold)
            Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }
}

@Composable
fun ConnectionScreen(link: LinkViewModel, go: (Route) -> Unit, back: () -> Unit) {
    val context = LocalContext.current
    DisposableEffect(Unit) { link.discovery.start(); onDispose { if (!link.connected) link.discovery.stop() } }
    val computers by link.discovery.computers.collectAsState()
    var scanning by remember { mutableStateOf(false) }
    var code by remember { mutableStateOf("") }
    var address by remember { mutableStateOf("") }
    var chosen by remember { mutableStateOf<String?>(null) }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) scanning = true else link.dismissNotice("Camera access is needed to scan the QR code. You can type the code instead.")
    }
    if (scanning) {
        RovaPage("Scan the QR code", { scanning = false }) { m -> Box(m.fillMaxSize()) { QrScanner { text -> scanning = false; link.connect(text) } } }
        return
    }
    RovaPage("Computer Connection", back, subtitle = if (link.connected) "Connected to ${link.computer?.name}" else null) { m ->
        Column(m.fillMaxSize().padding(horizontal = 16.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            if (link.connected) {
                if (link.can("chat")) MenuRow("Chat with the computer", "Ask, dictate or send text from a photo") { go(Route.Chat) }
                if (link.can("search")) MenuRow("Public web search", "Search the web from the computer") { go(Route.Search) }
                if (link.can("agent")) MenuRow("Computer Agent (automation)", "Tell the computer what to do and watch it") { go(Route.Agent) }
                if (link.can("screen")) MenuRow("See the computer (live)", "A live view of the shared screen or window") { go(Route.Screen) }
                MenuRow("Tasks and activity", "Everything you sent, with Stop and Clear") { go(Route.Tasks) }
                if (link.can("models")) MenuRow("Computer models and runtime", "Download, delete and check the computer's models") { go(Route.Models) }
                OutlinedButton(onClick = { link.disconnect() }) { Text("Disconnect") }
            } else {
                Button(onClick = {
                    if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) scanning = true
                    else permission.launch(Manifest.permission.CAMERA)
                }, Modifier.fillMaxWidth()) { Icon(Icons.Filled.QrCodeScanner, null); Text("  Scan QR code from your computer") }
                Text("On the computer open Rova → Computer Connection → Start Sharing, then point the camera at the QR code.",
                     style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                SectionCard("Connection check") {
                    Text("Computers found on this Wi-Fi: ${computers.size}", style = MaterialTheme.typography.bodyLarge)
                    computers.forEach { c -> TextButton(onClick = { chosen = c.name }) { Text((if (chosen == c.name) "● " else "○ ") + c.name) } }
                    if (computers.isEmpty()) Text("None yet. Make sure sharing is on and both devices use the same Wi-Fi.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
                    OutlinedTextField(code, { code = it.trim() }, label = { Text("Or paste the pairing code") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    Button(onClick = {
                        val target = computers.firstOrNull { it.name == chosen } ?: computers.singleOrNull()
                        if (target == null) link.dismissNotice("Pick a computer first, or use the address below.") else link.connectTo(target, code)
                    }, enabled = code.isNotEmpty()) { Text("Connect") }
                    HorizontalDivider()
                    Text("Wi-Fi blocks discovery? Type the computer's address instead.", style = MaterialTheme.typography.titleSmall)
                    OutlinedTextField(address, { address = it.trim() }, label = { Text("Address, e.g. 192.168.1.20:50047") }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    OutlinedButton(onClick = { link.connectManually(address, code) }, enabled = code.isNotEmpty() && address.isNotEmpty()) { Text("Connect to this address") }
                }
            }
            if (link.notice.isNotEmpty()) Text(link.notice, color = MaterialTheme.colorScheme.error)
        }
    }
}

@Composable
fun QrScanner(onCode: (String) -> Unit) {
    val lifecycle = LocalLifecycleOwner.current
    val executor = remember { Executors.newSingleThreadExecutor() }
    var done by remember { mutableStateOf(false) }
    DisposableEffect(Unit) { onDispose { executor.shutdown() } }
    AndroidView(modifier = Modifier.fillMaxSize(), factory = { ctx ->
        val view = PreviewView(ctx)
        val future = ProcessCameraProvider.getInstance(ctx)
        future.addListener({
            val provider = future.get()
            val preview = Preview.Builder().build().also { it.surfaceProvider = view.surfaceProvider }
            val scanner = BarcodeScanning.getClient(BarcodeScannerOptions.Builder().setBarcodeFormats(Barcode.FORMAT_QR_CODE).build())
            val analysis = ImageAnalysis.Builder().setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST).build()
            analysis.setAnalyzer(executor) { proxy ->
                val media = proxy.image
                if (media == null || done) { proxy.close(); return@setAnalyzer }
                scanner.process(InputImage.fromMediaImage(media, proxy.imageInfo.rotationDegrees))
                    .addOnSuccessListener { codes -> val text = codes.firstOrNull()?.rawValue; if (text != null && !done) { done = true; onCode(text) } }
                    .addOnCompleteListener { proxy.close() }
            }
            provider.unbindAll()
            provider.bindToLifecycle(lifecycle, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
        }, ContextCompat.getMainExecutor(ctx))
        view
    })
}

@Composable
private fun JobBlock(job: Job, link: LinkViewModel, speak: ((String) -> Unit)? = null) {
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Bubble(job.prompt, mine = true)
        if (job.active && job.result.isEmpty()) Text(if (job.state == JobState.Queued) "Waiting in the computer's queue…" else if (job.state == JobState.AwaitingApproval) "Awaiting approval on the computer" else "The computer is thinking…",
                                                      style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        if (job.result.isNotEmpty()) Bubble(job.result, mine = false)
        Row(horizontalArrangement = Arrangement.spacedBy(4.dp), verticalAlignment = Alignment.CenterVertically) {
            if (job.active) TextButton(onClick = { link.cancel(job.id) }) { Text("Stop") }
            if (speak != null && job.result.isNotEmpty()) TextButton(onClick = { speak(job.result) }) { Icon(Icons.Filled.VolumeUp, null, Modifier.size(16.dp)); Text(" Read reply") }
            if (job.state == JobState.Failed || job.state == JobState.Cancelled) Pill(job.state.name, MaterialTheme.colorScheme.error)
        }
    }
}

@Composable
fun ChatScreen(link: LinkViewModel, back: () -> Unit) {
    val context = LocalContext.current
    val prefs = remember { PhoneAssistant.get(context).prefs }
    val speaker = remember(prefs.voiceId) { Speaker(context, prefs.voiceId) }
    val spoken = remember { mutableStateOf(setOf<String>()) }
    val voiceAsked = remember { mutableStateOf(setOf<String>()) }
    DisposableEffect(speaker) { onDispose { speaker.shutdown() } }
    LaunchedEffect(Unit) { link.poll() }
    val chats = link.jobs.filter { it.action == Action.Chat }
    val list = rememberLazyListState()
    LaunchedEffect(chats.size, chats.lastOrNull()?.result) { if (chats.isNotEmpty()) list.animateScrollToItem(chats.size - 1) }
    LaunchedEffect(chats.map { it.state to it.id }) {
        for (job in chats) if (job.state == JobState.Complete && job.id !in spoken.value) {
            spoken.value += job.id
            if (prefs.autoRead || job.id in voiceAsked.value) speaker.speak(job.result)
        }
    }
    RovaPage("Chat with the computer", back, subtitle = link.computer?.name, actions = {
        IconButton(onClick = { prefs.putAutoRead(!prefs.autoRead) }) {
            Icon(if (prefs.autoRead) Icons.Filled.VolumeUp else Icons.Filled.VolumeOff, "Read replies aloud",
                 tint = if (prefs.autoRead) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }) { m ->
        Column(m.fillMaxSize()) {
            LazyColumn(Modifier.weight(1f).padding(horizontal = 14.dp), state = list, verticalArrangement = Arrangement.spacedBy(14.dp)) {
                if (chats.isEmpty()) item { Text("Ask a question, dictate it, or send text from a photo. The computer's Rova answers.", Modifier.padding(top = 24.dp), color = MaterialTheme.colorScheme.onSurfaceVariant) }
                items(chats, key = { it.id }) { JobBlock(it, link) { text -> speaker.speak(text) } }
                if (link.notice.isNotEmpty()) item { Text(link.notice, color = MaterialTheme.colorScheme.error) }
            }
            Composer("Message the computer") { text, voice -> link.submitTracked(Action.Chat, text.take(1900)) { id -> if (voice) voiceAsked.value += id } }
        }
    }
}

@Composable
fun SearchScreen(link: LinkViewModel, back: () -> Unit) {
    LaunchedEffect(Unit) { link.poll() }
    val searches = link.jobs.filter { it.action == Action.Search }
    RovaPage("Public web search", back, subtitle = link.computer?.name) { m ->
        Column(m.fillMaxSize()) {
            LazyColumn(Modifier.weight(1f).padding(horizontal = 14.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
                if (searches.isEmpty()) item { Text("Search public websites. The computer does the searching and sends back the results.", Modifier.padding(top = 24.dp), color = MaterialTheme.colorScheme.onSurfaceVariant) }
                items(searches, key = { it.id }) { JobBlock(it, link) }
                if (link.notice.isNotEmpty()) item { Text(link.notice, color = MaterialTheme.colorScheme.error) }
            }
            Composer("Search public websites", actionLabel = "Search", allowPhoto = false) { text, _ -> link.submit(Action.Search, text.take(400)) }
        }
    }
}

@Composable
private fun LiveScreen(link: LinkViewModel) {
    LaunchedEffect(Unit) { link.watchScreen() }
    DisposableEffect(Unit) { onDispose { link.clearScreen() } }
    val bitmap = link.screen
    if (bitmap != null) Image(bitmap.asImageBitmap(), "Live view of the computer", Modifier.fillMaxWidth(), contentScale = ContentScale.FillWidth)
    else Text("On the computer choose Share Screen or Window in Rova’s Computer Connection window.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
}

@Composable
fun ScreenScreen(link: LinkViewModel, back: () -> Unit) {
    RovaPage("See the computer", back, subtitle = link.computer?.name) { m ->
        Column(m.padding(16.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(8.dp)) { LiveScreen(link) }
    }
}

@Composable
fun AgentScreen(link: LinkViewModel, back: () -> Unit) {
    LaunchedEffect(Unit) { link.poll() }
    val runs = link.jobs.filter { it.action == Action.Automate }.reversed()
    RovaPage("Computer Agent", back, subtitle = link.computer?.name) { m ->
        Column(m.fillMaxSize()) {
            Column(Modifier.weight(1f).padding(horizontal = 16.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Pill(if (link.allowsControl) "The computer allows control" else "Control is off on the computer",
                     if (link.allowsControl) MaterialTheme.colorScheme.tertiary else MaterialTheme.colorScheme.error)
                if (!link.allowsControl) Text("On the computer switch on “Allow my phone to control this computer” in Rova.", style = MaterialTheme.typography.bodySmall)
                Text("Tell the agent what to do. It runs on the computer with its safety checks, and anything that sends, deletes or buys asks there first.",
                     style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                LiveScreen(link)
                HorizontalDivider()
                runs.forEach { job ->
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Bubble(job.prompt, mine = true)
                        if (job.result.isNotEmpty()) Bubble(job.result, mine = false)
                        if (job.active) TextButton(onClick = { link.cancel(job.id) }) { Text("Stop the agent") }
                    }
                }
                if (link.notice.isNotEmpty()) Text(link.notice, color = MaterialTheme.colorScheme.error)
            }
            Composer("What should the computer do?", enabled = link.allowsControl, actionLabel = "Run", allowPhoto = false) { text, _ -> link.submit(Action.Automate, text.take(1900)) }
        }
    }
}

@Composable
fun TasksScreen(link: LinkViewModel, back: () -> Unit) {
    var menu by remember { mutableStateOf(false) }
    LaunchedEffect(Unit) { link.poll(everyMs = 2000) }
    RovaPage("Tasks and activity", back, actions = {
        Box {
            IconButton(onClick = { menu = true }, enabled = link.jobs.isNotEmpty()) { Icon(Icons.Filled.Delete, "Clear") }
            DropdownMenu(menu, { menu = false }) {
                DropdownMenuItem(text = { Text("Clear finished tasks") }, onClick = { menu = false; link.clear(false) })
                DropdownMenuItem(text = { Text("Stop everything and clear all") }, onClick = { menu = false; link.clear(true) })
            }
        }
    }) { m ->
        LazyColumn(m.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            if (link.jobs.isEmpty()) item { Text("No tasks yet.", Modifier.padding(top = 24.dp), color = MaterialTheme.colorScheme.onSurfaceVariant) }
            items(link.jobs.reversed(), key = { it.id }) { job ->
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Pill(when (job.action) { Action.Chat -> "Chat"; Action.Search -> "Web search"; Action.OpenApp -> "Open app"; Action.Automate -> "Agent" }, MaterialTheme.colorScheme.primary)
                    JobBlock(job, link)
                    TextButton(onClick = { link.remove(job.id) }) { Text("Delete") }
                    HorizontalDivider()
                }
            }
        }
    }
}

@Composable
fun ComputerModelsScreen(link: LinkViewModel, back: () -> Unit) {
    var confirm by remember { mutableStateOf<ModelInfo?>(null) }
    LaunchedEffect(Unit) { link.poll(Operation.Models, 1500) }
    fun size(bytes: Long) = if (bytes >= 1_000_000_000) "%.1f GB".format(bytes / 1e9) else "%d MB".format(bytes / 1_000_000)
    RovaPage("Computer models", back, subtitle = link.computer?.name) { m ->
        LazyColumn(m.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            link.runtime?.let { info ->
                item {
                    SectionCard("Runtime") {
                        Text(if (info.running) "Running · Ollama ${info.version}" else "Not running", fontWeight = FontWeight.Bold)
                        Text(info.endpoint, style = MaterialTheme.typography.bodySmall)
                        Text("Folder: ${info.modelsPath}", style = MaterialTheme.typography.bodySmall)
                        Text("${size(info.modelsBytes)} used · ${size(info.freeBytes)} free", style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
            items(link.models, key = { it.name }) { model ->
                Card(Modifier.fillMaxWidth(), shape = MaterialTheme.shapes.medium,
                     colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.7f))) {
                    Row(Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                            Text(model.name, fontFamily = FontFamily.Monospace, fontWeight = FontWeight.SemiBold)
                            Text(when {
                                model.error != null -> model.error!!
                                model.builtIn == true -> "Built in · ${model.details ?: ""}"
                                model.busy != null -> model.busy + (model.progress?.let { " · ${(it * 100).toInt()}%" } ?: "")
                                model.installed -> "${model.role} · Downloaded · ${size(model.bytes)}"
                                else -> "${model.role} · Not downloaded" + if (model.bytes > 0) " · ${size(model.bytes)}" else ""
                            }, style = MaterialTheme.typography.bodySmall)
                            model.fit?.let { Pill(it, fitColor(it)) }
                            model.fitNote?.let { Text(it, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                            model.progress?.let { LinearProgressIndicator(progress = { it.toFloat() }, Modifier.fillMaxWidth()) }
                        }
                        when {
                            model.builtIn == true -> Text("Built in", style = MaterialTheme.typography.labelSmall)
                            model.progress != null -> TextButton(onClick = { link.cancelModel(model.name) }) { Text("Cancel") }
                            model.busy != null -> Unit
                            model.installed -> TextButton(onClick = { confirm = model }) { Text("Delete") }
                            else -> TextButton(onClick = { link.pull(model.name) }) { Text("Download") }
                        }
                    }
                }
            }
            if (link.notice.isNotEmpty()) item { Text(link.notice, color = MaterialTheme.colorScheme.error) }
        }
    }
    confirm?.let { model ->
        AlertDialog(onDismissRequest = { confirm = null },
            confirmButton = { TextButton(onClick = { link.delete(model.name); confirm = null }) { Text("Delete") } },
            dismissButton = { TextButton(onClick = { confirm = null }) { Text("Cancel") } },
            title = { Text("Delete ${model.name} from the computer?") }, text = { Text("This frees disk space on the computer. You can download it again later.") })
    }
}
