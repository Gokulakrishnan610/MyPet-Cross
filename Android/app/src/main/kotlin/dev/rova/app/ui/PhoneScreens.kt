@file:OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class, androidx.compose.foundation.layout.ExperimentalLayoutApi::class)

package dev.rova.app.ui

import android.Manifest
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.CheckCircle
import androidx.compose.material.icons.filled.VolumeOff
import androidx.compose.material.icons.filled.VolumeUp
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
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
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import dev.rova.app.PhoneAssistant
import dev.rova.app.Speaker
import dev.rova.app.llm.Catalog
import dev.rova.app.llm.LocalModel
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private val suggestions = listOf("Set an alarm for 6:30 am", "Remind me to drink water in 20 minutes", "Timer for 10 minutes",
                                 "What's on my calendar today?", "Tell me a fun fact")

@Composable
fun PhoneChatScreen(go: (dev.rova.app.Route) -> Unit, back: () -> Unit) {
    val context = LocalContext.current
    val assistant = remember { PhoneAssistant.get(context) }
    val prefs = assistant.prefs
    val speaker = remember(prefs.voiceId) { Speaker(context, prefs.voiceId) }
    DisposableEffect(speaker) { onDispose { speaker.shutdown() } }
    val model = assistant.activeModel()
    val list = rememberLazyListState()
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { result ->
        assistant.resumePending(result.values.all { it })
    }
    LaunchedEffect(assistant.permissionRequest) { if (assistant.permissionRequest.isNotEmpty()) permission.launch(assistant.permissionRequest.toTypedArray()) }
    LaunchedEffect(assistant.turns.size, assistant.turns.lastOrNull()?.answer) { if (assistant.turns.isNotEmpty()) list.animateScrollToItem(assistant.turns.size - 1) }
    var prefill by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(assistant.incoming) { assistant.incoming?.let { prefill = it; assistant.incoming = null } }
    val dayFormat = remember { SimpleDateFormat("EEEE · d MMM", Locale.getDefault()) }

    RovaPage("On this phone", back, subtitle = model?.title ?: "No chat model yet", actions = {
        IconButton(onClick = { prefs.putAutoRead(!prefs.autoRead); if (prefs.autoRead.not()) speaker.stop() }) {
            Icon(if (prefs.autoRead) Icons.Filled.VolumeUp else Icons.Filled.VolumeOff, "Read replies aloud",
                 tint = if (prefs.autoRead) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }) { m ->
        Column(m.fillMaxSize()) {
            if (model == null) Card(Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp), colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer)) {
                Row(Modifier.padding(14.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                        Text("No chat model yet", fontWeight = FontWeight.Bold, color = MaterialTheme.colorScheme.onPrimaryContainer)
                        Text("Alarms, timers, reminders and calendar work without one.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onPrimaryContainer)
                    }
                    Button(onClick = { go(dev.rova.app.Route.PhoneModels) }) { Text("Get one") }
                }
            }
            LazyColumn(Modifier.weight(1f).padding(horizontal = 14.dp), state = list, verticalArrangement = Arrangement.spacedBy(10.dp)) {
                if (assistant.turns.isEmpty()) item {
                    Column(Modifier.fillMaxWidth().padding(top = 24.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (prefs.petShown) TappablePet(prefs.pet, assistant.generating, 110.dp)
                        Text("Try asking", style = MaterialTheme.typography.titleMedium)
                        androidx.compose.foundation.layout.FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally),
                                                                   verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            suggestions.forEach { s -> AssistChip(onClick = { prefill = s }, label = { Text(s) }) }
                        }
                    }
                }
                items(assistant.turns, key = { it.id }) { turn ->
                    val first = assistant.turns.firstOrNull { sameDay(it.time, turn.time) }?.id == turn.id
                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        if (first) Text(dayFormat.format(Date(turn.time)), style = MaterialTheme.typography.labelMedium,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 6.dp))
                        Bubble(turn.question, mine = true)
                        turn.actions.forEach { a ->
                            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                Icon(Icons.Filled.CheckCircle, null, tint = Color3DDC84, modifier = Modifier.padding(end = 2.dp))
                                Text(a, style = MaterialTheme.typography.bodyMedium, color = Color3DDC84)
                            }
                        }
                        if (turn.answer.isNotEmpty()) {
                            Bubble(turn.answer, mine = false)
                            TextButton(onClick = { speaker.speak(turn.answer) }) { Icon(Icons.Filled.VolumeUp, null, Modifier.padding(end = 4.dp)); Text("Read reply") }
                        } else if (assistant.generating) Text("Thinking…", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
                if (assistant.notice.isNotEmpty()) item { Text(assistant.notice, color = MaterialTheme.colorScheme.error) }
            }
            val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
                if (uri != null) {
                    val name = context.contentResolver.query(uri, arrayOf(android.provider.OpenableColumns.DISPLAY_NAME), null, null, null)
                        ?.use { if (it.moveToFirst()) it.getString(0) else null } ?: "document"
                    assistant.attachment = uri to name
                }
            }
            Row(Modifier.fillMaxWidth().padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                TextButton(onClick = { picker.launch(arrayOf("application/pdf", "text/*", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")) }) {
                    Text(assistant.attachment?.let { "📎 ${it.second} — ask about it" } ?: "📎 Attach a PDF, Word or text file")
                }
                if (assistant.attachment != null) TextButton(onClick = { assistant.attachment = null }) { Text("Remove") }
            }
            Composer("Message Rova", busy = assistant.generating, onStop = { assistant.stop() }, prefill = prefill) { text, voice ->
                prefill = null
                assistant.send(text, voice) { reply, wasVoice -> if (prefs.autoRead || wasVoice) speaker.speak(reply) }
            }
        }
    }
}

private val Color3DDC84 = androidx.compose.ui.graphics.Color(0xFF3DDC84)
private fun sameDay(a: Long, b: Long) = java.util.Calendar.getInstance().apply { timeInMillis = a }.let { x ->
    java.util.Calendar.getInstance().apply { timeInMillis = b }.let { y -> x.get(java.util.Calendar.YEAR) == y.get(java.util.Calendar.YEAR) && x.get(java.util.Calendar.DAY_OF_YEAR) == y.get(java.util.Calendar.DAY_OF_YEAR) }
}

@Composable
fun PhoneModelsScreen(back: () -> Unit) {
    val context = LocalContext.current
    val assistant = remember { PhoneAssistant.get(context) }
    val store = assistant.store
    val prefs = assistant.prefs
    val states by store.states.collectAsState()
    var confirm by remember { mutableStateOf<LocalModel?>(null) }
    val active = assistant.activeModel()
    fun gb(bytes: Long) = if (bytes >= 1_000_000_000) "%.2f GB".format(bytes / 1e9) else "%d MB".format(bytes / 1_000_000)

    RovaPage("On-device models", back, subtitle = "Run entirely on this phone") { m ->
        LazyColumn(m.fillMaxSize().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            item {
                SectionCard("Storage") {
                    Text("${gb(store.usedBytes)} used by models · ${gb(store.freeBytes)} free", style = MaterialTheme.typography.bodyLarge)
                    Text("Models are open-source (Apache 2.0 or MIT), come from Hugging Face, and are checked with a SHA-256 safety check after download. Nothing you type is sent anywhere.",
                         style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
            items(Catalog.models, key = { it.id }) { model ->
                val state = states[model.id]
                val fit = store.fit(model)
                Card(Modifier.fillMaxWidth(), shape = MaterialTheme.shapes.large,
                     colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.7f))) {
                    Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Column(Modifier.weight(1f)) {
                                Text(model.title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
                                Text(model.note, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            if (active?.id == model.id) Pill("In use", MaterialTheme.colorScheme.primary)
                        }
                        Text("${gb(model.bytes)} · ${if (state?.installed == true) "Downloaded" else "Not downloaded"}", style = MaterialTheme.typography.bodyMedium)
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            Pill(fit.first, fitColor(fit.first))
                            Text(fit.second, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                        state?.progress?.let { p ->
                            LinearProgressIndicator(progress = { p }, Modifier.fillMaxWidth())
                            Text(if (p >= 1f) "Checking the file…" else "Downloading ${(p * 100).toInt()}%", style = MaterialTheme.typography.labelSmall)
                        }
                        state?.error?.let { Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            when {
                                state?.progress != null -> OutlinedButton(onClick = { store.cancel(model.id) }) { Text("Cancel") }
                                state?.installed == true -> {
                                    if (active?.id != model.id) Button(onClick = { prefs.putActiveModel(model.id) }) { Text("Use") }
                                    OutlinedButton(onClick = { confirm = model }) { Text("Delete") }
                                }
                                else -> Button(onClick = { store.download(model) }) { Text("Download") }
                            }
                        }
                    }
                }
            }
            item { Box(Modifier.padding(bottom = 24.dp)) }
        }
    }
    confirm?.let { model ->
        AlertDialog(onDismissRequest = { confirm = null },
            confirmButton = { TextButton(onClick = { store.delete(model); if (prefs.activeModel == model.id) prefs.putActiveModel(""); confirm = null }) { Text("Delete") } },
            dismissButton = { TextButton(onClick = { confirm = null }) { Text("Cancel") } },
            title = { Text("Delete ${model.title} from this phone?") }, text = { Text("This frees ${gb(model.bytes)}. You can download it again later.") })
    }
}
