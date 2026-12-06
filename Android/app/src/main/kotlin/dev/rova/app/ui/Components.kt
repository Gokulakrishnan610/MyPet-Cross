@file:OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class)

package dev.rova.app.ui

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Image
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextFieldDefaults
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import com.google.mlkit.vision.common.InputImage
import com.google.mlkit.vision.text.TextRecognition
import com.google.mlkit.vision.text.latin.TextRecognizerOptions
import dev.rova.app.Dictation

/** Every screen uses this frame: a soft gradient, a small top bar and an optional back arrow. */
@Composable
fun RovaPage(title: String, back: (() -> Unit)?, subtitle: String? = null, actions: @Composable () -> Unit = {},
             content: @Composable (Modifier) -> Unit) {
    val bg = Brush.verticalGradient(listOf(MaterialTheme.colorScheme.background, MaterialTheme.colorScheme.surfaceContainer))
    // The content colour must be set here. A transparent Scaffold would otherwise leave text black on the dark background.
    Scaffold(containerColor = Color.Transparent, contentColor = MaterialTheme.colorScheme.onBackground, modifier = Modifier.background(bg), topBar = {
        TopAppBar(
            colors = TopAppBarDefaults.topAppBarColors(containerColor = Color.Transparent, titleContentColor = MaterialTheme.colorScheme.onBackground,
                navigationIconContentColor = MaterialTheme.colorScheme.onBackground, actionIconContentColor = MaterialTheme.colorScheme.onBackground),
            title = {
                Column {
                    Text(title, fontWeight = FontWeight.Bold)
                    if (subtitle != null) Text(subtitle, style = MaterialTheme.typography.labelSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            },
            navigationIcon = { if (back != null) IconButton(onClick = back) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "Back") } },
            actions = { actions() },
        )
    }) { padding -> content(Modifier.padding(padding)) }
}

@Composable
fun SectionCard(title: String, modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) {
    Column(modifier.fillMaxWidth()) {
        Text(title.uppercase(), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.primary,
             modifier = Modifier.padding(start = 6.dp, bottom = 6.dp), fontWeight = FontWeight.Bold)
        Card(Modifier.fillMaxWidth(), shape = MaterialTheme.shapes.large,
             colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.7f))) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp), content = content)
        }
    }
}

@Composable
fun ModeCard(title: String, detail: String, footer: String, icon: ImageVector, tint: Color, onClick: () -> Unit) {
    Card(onClick = onClick, Modifier.fillMaxWidth(), shape = MaterialTheme.shapes.large, border = BorderStroke(1.dp, tint.copy(alpha = 0.45f)),
         colors = CardDefaults.cardColors(containerColor = tint.copy(alpha = 0.12f))) {
        Column(Modifier.padding(18.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Icon(icon, null, tint = tint, modifier = Modifier.size(30.dp))
            Text(title, style = MaterialTheme.typography.titleMedium, fontWeight = FontWeight.Bold)
            Text(detail, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            Text(footer, style = MaterialTheme.typography.labelLarge, color = tint, fontWeight = FontWeight.Bold)
        }
    }
}

@Composable
fun Bubble(text: String, mine: Boolean, modifier: Modifier = Modifier) {
    Box(modifier.fillMaxWidth(), contentAlignment = if (mine) Alignment.CenterEnd else Alignment.CenterStart) {
        Surface(
            shape = RoundedCornerShape(topStart = 20.dp, topEnd = 20.dp, bottomStart = if (mine) 20.dp else 6.dp, bottomEnd = if (mine) 6.dp else 20.dp),
            color = if (mine) MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surfaceVariant,
            contentColor = if (mine) MaterialTheme.colorScheme.onPrimaryContainer else MaterialTheme.colorScheme.onSurfaceVariant,
        ) { SelectionContainer { Text(text, Modifier.padding(horizontal = 14.dp, vertical = 10.dp).widthIn(max = 520.dp), style = MaterialTheme.typography.bodyLarge) } }
    }
}

@Composable
fun Pill(text: String, color: Color) {
    Text(text, style = MaterialTheme.typography.labelSmall, color = color, fontWeight = FontWeight.Bold,
         modifier = Modifier.background(color.copy(alpha = 0.14f), CircleShape).padding(horizontal = 10.dp, vertical = 4.dp))
}

fun fitColor(fit: String?): Color = when (fit) {
    "Fits comfortably" -> Color(0xFF3DDC84); "May not fit" -> Color(0xFFFF6B6B); null -> Color.Gray; else -> Color(0xFFFFB74D)
}

/** Text, photo text, dictation and send. The reply to dictated messages is read aloud by the caller. */
@Composable
fun Composer(placeholder: String, busy: Boolean = false, enabled: Boolean = true, actionLabel: String = "Send",
             onStop: (() -> Unit)? = null, allowPhoto: Boolean = true, prefill: String? = null, onSend: (String, Boolean) -> Unit) {
    val context = LocalContext.current
    val dictation = remember { Dictation(context) }
    var text by remember(prefill) { mutableStateOf(prefill ?: "") }
    var photoText by remember { mutableStateOf("") }
    var fromVoice by remember { mutableStateOf(false) }
    var listening by remember { mutableStateOf(false) }
    var problem by remember { mutableStateOf("") }
    DisposableEffect(Unit) { onDispose { dictation.stop() } }
    fun startDictation() { listening = true; dictation.start({ text = it; fromVoice = true }, { listening = false }, { problem = it }) }
    val mic = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) startDictation() else problem = "Allow the microphone to dictate."
    }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri: Uri? ->
        if (uri != null) readText(context, uri, { photoText = it.take(1600); problem = if (it.isBlank()) "No readable text was found in that photo." else "" }, { problem = it })
    }
    Column(Modifier.fillMaxWidth().navigationBarsPadding().imePadding().padding(horizontal = 12.dp, vertical = 8.dp),
           verticalArrangement = Arrangement.spacedBy(6.dp)) {
        if (problem.isNotEmpty()) Text(problem, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error)
        if (photoText.isNotEmpty()) Row(verticalAlignment = Alignment.CenterVertically) {
            Pill("Photo text ready", MaterialTheme.colorScheme.tertiary)
            IconButton(onClick = { photoText = "" }) { Icon(Icons.Filled.Close, "Remove photo text", Modifier.size(18.dp)) }
        }
        Surface(shape = RoundedCornerShape(28.dp), color = MaterialTheme.colorScheme.surfaceVariant, tonalElevation = 2.dp) {
            Row(Modifier.padding(start = 4.dp, end = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                if (allowPhoto) IconButton(onClick = { picker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) }) {
                    Icon(Icons.Filled.Image, "Add photo text", tint = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                OutlinedTextField(text, { text = it; fromVoice = false }, placeholder = { Text(placeholder) }, modifier = Modifier.weight(1f), maxLines = 5,
                    colors = TextFieldDefaults.colors(focusedContainerColor = Color.Transparent, unfocusedContainerColor = Color.Transparent,
                        focusedIndicatorColor = Color.Transparent, unfocusedIndicatorColor = Color.Transparent, disabledIndicatorColor = Color.Transparent))
                IconButton(onClick = {
                    problem = ""
                    if (listening) { dictation.stop(); listening = false }
                    else if (ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED) startDictation()
                    else mic.launch(Manifest.permission.RECORD_AUDIO)
                }) { Icon(if (listening) Icons.Filled.Stop else Icons.Filled.Mic, if (listening) "Finish dictation" else "Dictate",
                          tint = if (listening) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant) }
                if (busy && onStop != null) {
                    IconButton(onClick = onStop) { Icon(Icons.Filled.Stop, "Stop", tint = MaterialTheme.colorScheme.error) }
                } else {
                    val ready = enabled && text.isNotBlank() && !listening && !busy
                    IconButton(onClick = {
                        val full = if (photoText.isEmpty()) text.trim() else text.trim() + "\n\nText from photo:\n" + photoText
                        onSend(full, fromVoice); text = ""; photoText = ""; fromVoice = false
                    }, enabled = ready) {
                        Icon(Icons.AutoMirrored.Filled.Send, actionLabel, tint = if (ready) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.outline)
                    }
                }
            }
        }
    }
}

private fun readText(context: Context, uri: Uri, onText: (String) -> Unit, onError: (String) -> Unit) {
    try {
        val image = InputImage.fromFilePath(context, uri)
        TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS).process(image)
            .addOnSuccessListener { onText(it.text) }.addOnFailureListener { onError(it.message ?: "Could not read the photo.") }
    } catch (e: Exception) { onError(e.message ?: "Could not open the photo.") }
}
