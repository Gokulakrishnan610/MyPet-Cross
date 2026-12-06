package dev.rova.app.ui

import android.graphics.BitmapFactory
import androidx.compose.foundation.Image
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.delay

enum class PetMode(val prefix: String, val frames: Int, val loops: Boolean) {
    Idle("idle", 1, false), Hop("hop", 10, false), Walk("walk", 8, true), Wiggle("wiggle", 8, true), Type("type", 8, true)
}

/** Frames of the pet drawn by Mac Rova, so the pet looks the same on every device. */
object PetFrames {
    private val cache = HashMap<String, ImageBitmap>()

    fun frame(context: android.content.Context, pet: String, mode: PetMode, index: Int): ImageBitmap {
        val name = if (mode == PetMode.Idle) "${pet}_idle" else "${pet}_${mode.prefix}${index % mode.frames}"
        return cache.getOrPut(name) {
            val id = context.resources.getIdentifier(name, "drawable", context.packageName)
            BitmapFactory.decodeResource(context.resources, id).asImageBitmap()
        }
    }
}

@Composable
fun PetView(pet: String, mode: PetMode, size: Dp, modifier: Modifier = Modifier, onFinished: () -> Unit = {}) {
    val context = LocalContext.current
    var index by remember(mode) { mutableIntStateOf(0) }
    LaunchedEffect(mode) {
        index = 0
        if (mode.frames > 1) {
            var n = 0
            while (true) {
                delay(if (mode == PetMode.Hop) 76L else 62L)
                n++
                if (!mode.loops && n >= mode.frames) { onFinished(); break }
                index = n
            }
        }
    }
    Image(PetFrames.frame(context, pet, mode, index), "Rova pet", modifier.size(size))
}

/** A pet that rests, hops when tapped and wiggles, and types on a laptop while Rova works. */
@Composable
fun TappablePet(pet: String, working: Boolean, size: Dp, modifier: Modifier = Modifier) {
    var mode by remember { mutableStateOf<PetMode?>(null) }
    val current = mode
    val shown: PetMode = current ?: if (working) PetMode.Type else PetMode.Idle
    PetView(pet, shown, size, modifier.pointerInput(Unit) {
        detectTapGestures(onTap = { mode = PetMode.Hop })
    }) { mode = null }
}
