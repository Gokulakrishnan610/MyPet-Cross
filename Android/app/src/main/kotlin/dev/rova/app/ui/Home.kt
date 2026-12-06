@file:OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class)

package dev.rova.app.ui

import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.AlarmClock
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Computer
import androidx.compose.material.icons.filled.PhoneAndroid
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import dev.rova.app.LinkViewModel
import dev.rova.app.PhoneAssistant
import dev.rova.app.Route
import dev.rova.app.Speaker
import dev.rova.app.service.PetOverlayService
import dev.rova.app.service.WakeService

@Composable
fun HomeScreen(link: LinkViewModel, go: (Route) -> Unit) {
    val context = LocalContext.current
    val assistant = remember { PhoneAssistant.get(context) }
    val prefs = assistant.prefs
    val model = assistant.activeModel()
    RovaPage("Rova", null, actions = {
        IconButton(onClick = { go(Route.Settings) }) { Icon(Icons.Filled.Settings, "Settings") }
    }) { m ->
        Column(m.fillMaxSize().padding(horizontal = 18.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(16.dp),
               horizontalAlignment = Alignment.CenterHorizontally) {
            if (prefs.petShown) TappablePet(prefs.pet, working = assistant.generating, size = 132.dp)
            Text("Choose where Rova works", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            ModeCard("On this phone", "Chat with a model that runs on this phone. Set alarms, timers, reminders and calendar events. Dictate, read text from photos and hear replies.",
                     if (model != null) "Private · works offline · ${model.title}" else "Alarms and reminders ready · download a model to chat",
                     Icons.Filled.PhoneAndroid, petColor(prefs.pet)) { go(Route.OnPhone) }
            ModeCard("Computer Connection", "Pair with Rova on a Mac or Windows PC to chat, search the web, run its agent and see its screen.",
                     if (link.connected) "Connected to ${link.computer?.name}" else "Not connected",
                     Icons.Filled.Computer, petColor(prefs.pet)) { go(Route.Connection) }
        }
    }
}

@Composable
private fun <T> Choice(label: String, options: List<Pair<String, T>>, selected: T, onSelect: (T) -> Unit) {
    var open by remember { mutableStateOf(false) }
    ExposedDropdownMenuBox(open, { open = it }) {
        OutlinedTextField(options.firstOrNull { it.second == selected }?.first ?: "", {}, readOnly = true, label = { Text(label) },
            trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(open) }, modifier = Modifier.fillMaxWidth().menuAnchor())
        ExposedDropdownMenu(open, { open = false }) {
            options.forEach { (text, value) -> DropdownMenuItem(text = { Text(text) }, onClick = { onSelect(value); open = false }) }
        }
    }
}

@Composable
private fun ToggleRow(title: String, detail: String? = null, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyLarge)
            if (detail != null) Text(detail, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Switch(checked, onChange)
    }
}

@Composable
fun SettingsScreen(link: LinkViewModel, go: (Route) -> Unit, back: () -> Unit) {
    val context = LocalContext.current
    val assistant = remember { PhoneAssistant.get(context) }
    val prefs = assistant.prefs
    val speaker = remember(prefs.voiceId) { Speaker(context, prefs.voiceId) }
    DisposableEffect(speaker) { onDispose { speaker.shutdown() } }
    var confirmClear by remember { mutableStateOf(false) }
    var message by remember { mutableStateOf("") }
    val model = assistant.activeModel()

    val micAndNotify = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { result ->
        val mic = result[android.Manifest.permission.RECORD_AUDIO] != false
        if (mic) { prefs.putWake(true); WakeService.start(context) } else message = "Allow the microphone to use “Hey Rova”."
    }
    val overlay = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        if (Settings.canDrawOverlays(context)) { prefs.putFloatingPet(true); PetOverlayService.start(context) }
        else message = "Allow “Display over other apps” for Rova to float the pet."
    }

    RovaPage("Settings", back) { m ->
        Column(m.fillMaxSize().padding(horizontal = 16.dp).verticalScroll(rememberScrollState()), verticalArrangement = Arrangement.spacedBy(18.dp)) {
            SectionCard("Pet") {
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    listOf("ember" to "Ember · Sunset cat", "pip" to "Pip · Cloud dragon").forEach { (id, label) ->
                        val chosen = prefs.pet == id
                        Card(Modifier.weight(1f).clickable { prefs.putPet(id) }, shape = MaterialTheme.shapes.medium,
                             border = BorderStroke(if (chosen) 2.dp else 1.dp, petColor(id).copy(alpha = if (chosen) 0.95f else 0.35f)),
                             colors = CardDefaults.cardColors(containerColor = petColor(id).copy(alpha = 0.12f))) {
                            Column(Modifier.padding(10.dp).fillMaxWidth(), horizontalAlignment = Alignment.CenterHorizontally) {
                                PetView(id, PetMode.Idle, 84.dp)
                                Text(label, style = MaterialTheme.typography.labelMedium, fontWeight = FontWeight.SemiBold)
                                Text(if (chosen) "Selected" else "Choose", style = MaterialTheme.typography.labelSmall, color = petColor(id), fontWeight = FontWeight.Bold)
                            }
                        }
                    }
                }
                ToggleRow("Show the pet inside Rova", checked = prefs.petShown) { prefs.putPetShown(it) }
                ToggleRow("Float the pet over other apps", "Tap it to jump, double-tap to wander, drag it anywhere.", prefs.floatingPet) { on ->
                    if (!on) { prefs.putFloatingPet(false); PetOverlayService.stop(context) }
                    else if (Settings.canDrawOverlays(context)) { prefs.putFloatingPet(true); PetOverlayService.start(context) }
                    else overlay.launch(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:${context.packageName}")))
                }
            }
            SectionCard("On this phone") {
                Text(model?.let { "Chat model: ${it.title}" } ?: "No chat model downloaded yet", style = MaterialTheme.typography.bodyLarge)
                OutlinedButton(onClick = { go(Route.PhoneModels) }) { Text("On-device models") }
                Text("Creativity %.2f".format(prefs.creativity), style = MaterialTheme.typography.bodyMedium)
                Slider(prefs.creativity, { prefs.putCreativity(it) }, valueRange = 0f..1f)
                OutlinedTextField(prefs.memory, { prefs.putMemory(it) }, label = { Text("Local memory (preferences Rova remembers)") }, modifier = Modifier.fillMaxWidth(), minLines = 2, maxLines = 5,
                    supportingText = { Text("${prefs.memory.length} / 500 · stays on this phone") })
            }
            SectionCard("Everyday") {
                val store = remember { context.getSharedPreferences("rova", 0) }
                var city by remember { mutableStateOf(store.getString("city", "") ?: "") }
                var topics by remember { mutableStateOf(store.getString("topics", "technology, India") ?: "") }
                var briefing by remember { mutableStateOf(store.getBoolean("briefing", false)) }
                var briefingTime by remember { mutableStateOf(store.getString("briefingTime", "08:00") ?: "08:00") }
                var copyBack by remember { mutableStateOf(store.getBoolean("copyResults", true)) }
                fun applyBriefing() {
                    val schedules = dev.rova.agent.ScheduleStore(context.filesDir)
                    schedules.remove("morning briefing")
                    if (briefing) runCatching { schedules.add("task", "morning briefing", "every day at $briefingTime"); dev.rova.app.agent.BackgroundJobs.ensure(context) }
                }
                OutlinedTextField(city, { city = it; store.edit().putString("city", it).apply() }, label = { Text("Weather city") }, modifier = Modifier.fillMaxWidth(), singleLine = true)
                OutlinedTextField(topics, { topics = it; store.edit().putString("topics", it).apply() }, label = { Text("News topics (comma separated)") }, modifier = Modifier.fillMaxWidth(), singleLine = true)
                ToggleRow("Morning briefing notification", "Weather, today's calendar, reminders and headlines every day.", briefing) { briefing = it; store.edit().putBoolean("briefing", it).apply(); applyBriefing() }
                OutlinedTextField(briefingTime, { briefingTime = it; store.edit().putString("briefingTime", it).apply() }, label = { Text("Briefing time (HH:mm)") }, singleLine = true,
                    modifier = Modifier.fillMaxWidth().onFocusChanged { if (!it.isFocused) applyBriefing() })
                ToggleRow("Copy translations and fixes back to the clipboard", checked = copyBack) { copyBack = it; store.edit().putBoolean("copyResults", it).apply() }
                Text("Say “morning briefing”, “remind me to call Amma at 6 pm”, “tell me when AirPods Pro drop below 20k”, or copy text and say “translate this to Tamil”.",
                     style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            SectionCard("Voice") {
                ToggleRow("Read every reply aloud", "Replies to messages you dictate are always read aloud.", prefs.autoRead) { prefs.putAutoRead(it) }
                val voices = remember(speaker) { speaker.voices() }
                Choice("Voice", listOf("System default" to "") + voices.map { it.name to it.name }, prefs.voiceId) { prefs.putVoiceId(it) }
                OutlinedButton(onClick = { speaker.speak("Hi, I'm Rova. This is how I sound.") }) { Text("Preview voice") }
                ToggleRow("Listen for “Hey Rova”", "Keeps listening in the background. A notification shows it is on, with a Stop button.", prefs.wake) { on ->
                    if (!on) { prefs.putWake(false); WakeService.stop(context) }
                    else micAndNotify.launch(buildList { add(android.Manifest.permission.RECORD_AUDIO); if (Build.VERSION.SDK_INT >= 33) add(android.Manifest.permission.POST_NOTIFICATIONS) }.toTypedArray())
                }
            }
            SectionCard("Chat history") {
                Choice("Keep chats for", listOf("Don’t save" to -1, "1 day" to 1, "3 days" to 3, "7 days" to 7, "30 days" to 30, "Never delete" to 0), prefs.historyDays) {
                    prefs.putHistoryDays(it); assistant.applyRetention()
                }
                Text("${assistant.turns.size} message${if (assistant.turns.size == 1) "" else "s"} saved on this phone", style = MaterialTheme.typography.bodyMedium)
                OutlinedButton(onClick = { confirmClear = true }, enabled = assistant.turns.isNotEmpty()) { Text("Clear chat history") }
                Text("Older chats are deleted automatically. History never leaves this phone.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            SectionCard("Alarms and timers") {
                Text("Rova sets real alarms and timers in your Clock app, so you can see, change or delete them there.", style = MaterialTheme.typography.bodyMedium)
                OutlinedButton(onClick = { context.startActivity(Intent(AlarmClock.ACTION_SHOW_ALARMS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }) { Text("Open the Clock app") }
            }
            SectionCard("Computer") {
                Text(if (link.connected) "Connected to ${link.computer?.name}" else "Not connected", style = MaterialTheme.typography.bodyLarge)
                OutlinedButton(onClick = { go(Route.Connection) }) { Text("Computer Connection") }
            }
            if (message.isNotEmpty()) Text(message, color = MaterialTheme.colorScheme.error)
            Text("Rova for Android 0.2.0 · RovaLink protocol 3", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                 modifier = Modifier.padding(bottom = 24.dp))
        }
    }
    if (confirmClear) AlertDialog(
        onDismissRequest = { confirmClear = false },
        confirmButton = { TextButton(onClick = { assistant.clearHistory(); confirmClear = false }) { Text("Delete chats") } },
        dismissButton = { TextButton(onClick = { confirmClear = false }) { Text("Cancel") } },
        title = { Text("Delete all saved chats on this phone?") }, text = { Text("This cannot be undone.") })
}
