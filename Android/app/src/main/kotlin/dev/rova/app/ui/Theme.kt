package dev.rova.app.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp

val Ember = Color(0xFFFF6E57)
val Sunset = Color(0xFFFFCF8A)
val Mint = Color(0xFFC4FFEF)
val Pip = Color(0xFF8590FF)

// Dark: the bright Ember is used for accents and buttons with dark text on top, so everything stays readable.
private val Dark = darkColorScheme(
    primary = Ember, onPrimary = Color(0xFF3A0D05),
    primaryContainer = Color(0xFF8A2A1B), onPrimaryContainer = Color(0xFFFFE9E4),
    secondary = Sunset, onSecondary = Color(0xFF3B2A00), tertiary = Mint, onTertiary = Color(0xFF00372C),
    background = Color(0xFF14121F), onBackground = Color(0xFFF2EEFF),
    surface = Color(0xFF14121F), onSurface = Color(0xFFF2EEFF),
    surfaceVariant = Color(0xFF2A2640), onSurfaceVariant = Color(0xFFCFC8EA),
    surfaceContainer = Color(0xFF1B1829), surfaceContainerHigh = Color(0xFF26223A),
    outline = Color(0xFF8C86AB), outlineVariant = Color(0xFF3A3558), error = Color(0xFFFF8A80), onError = Color(0xFF3B0A06),
)
private val Light = lightColorScheme(
    primary = Color(0xFFC73E27), onPrimary = Color.White,
    primaryContainer = Color(0xFFFFDAD3), onPrimaryContainer = Color(0xFF3A0D05),
    secondary = Color(0xFF8A5A00), onSecondary = Color.White, tertiary = Color(0xFF00695C), onTertiary = Color.White,
    background = Color(0xFFFFF8F5), onBackground = Color(0xFF211A17),
    surface = Color(0xFFFFF8F5), onSurface = Color(0xFF211A17),
    surfaceVariant = Color(0xFFF5E3DD), onSurfaceVariant = Color(0xFF5B4640),
    surfaceContainer = Color(0xFFFFEEE8), surfaceContainerHigh = Color(0xFFFFE3DA),
    outline = Color(0xFF85736D), outlineVariant = Color(0xFFD8C2BA), error = Color(0xFFB3261E), onError = Color.White,
)

@Composable
fun RovaTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = if (isSystemInDarkTheme()) Dark else Light,
        shapes = Shapes(small = androidx.compose.foundation.shape.RoundedCornerShape(12.dp),
                        medium = androidx.compose.foundation.shape.RoundedCornerShape(18.dp),
                        large = androidx.compose.foundation.shape.RoundedCornerShape(24.dp)),
        content = content,
    )
}

fun petColor(name: String): Color = if (name == "pip") Pip else Ember
