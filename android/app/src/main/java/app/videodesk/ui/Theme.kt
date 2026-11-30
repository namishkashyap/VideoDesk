package app.videodesk.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color

/** VideoDesk's palette: the same indigo brand and surfaces as the Windows app. */
@Immutable
data class VdColors(
    val page: Color,
    val surface: Color,
    val surfaceAlt: Color,
    val stroke: Color,
    val strokeStrong: Color,
    val text: Color,
    val textSecondary: Color,
    val textTertiary: Color,
    val brand: Color,
    val brandSoft: Color,
    val brandText: Color,
    val success: Color,
    val successSoft: Color,
    val danger: Color,
    val dangerSoft: Color,
)

private val Light = VdColors(
    page = Color(0xFFF7F8FC), surface = Color.White, surfaceAlt = Color(0xFFF3F4F8),
    stroke = Color(0xFFE2E4EC), strokeStrong = Color(0xFFCDD0DB),
    text = Color(0xFF14152B), textSecondary = Color(0xFF5E6176), textTertiary = Color(0xFF8B8EA0),
    brand = Color(0xFF3525E6), brandSoft = Color(0xFFEFEEFE), brandText = Color(0xFF2F20D6),
    success = Color(0xFF16A34A), successSoft = Color(0xFFDCFCE7), danger = Color(0xFFDC2626), dangerSoft = Color(0xFFFEE7E7),
)

private val Dark = VdColors(
    page = Color(0xFF141519), surface = Color(0xFF1E1F25), surfaceAlt = Color(0xFF272830),
    stroke = Color(0xFF353641), strokeStrong = Color(0xFF4A4B57),
    text = Color(0xFFF1F1F5), textSecondary = Color(0xFFA9ABB8), textTertiary = Color(0xFF7D8090),
    brand = Color(0xFF7C72FF), brandSoft = Color(0xFF26244A), brandText = Color(0xFFB4AEFF),
    success = Color(0xFF4ADE80), successSoft = Color(0xFF173A27), danger = Color(0xFFF87171), dangerSoft = Color(0xFF3F1D20),
)

val LocalVd = staticCompositionLocalOf { Light }

object Vd {
    val colors: VdColors @Composable get() = LocalVd.current
}

@Composable
fun VideoDeskTheme(theme: String, content: @Composable () -> Unit) {
    val dark = when (theme) { "Light" -> false; "Dark" -> true; else -> isSystemInDarkTheme() }
    val c = if (dark) Dark else Light
    val scheme = if (dark) darkColorScheme(
        primary = c.brand, onPrimary = Color.White, primaryContainer = c.brandSoft, onPrimaryContainer = c.brandText,
        secondary = c.brand, background = c.page, onBackground = c.text, surface = c.surface, onSurface = c.text,
        surfaceVariant = c.surfaceAlt, onSurfaceVariant = c.textSecondary, outline = c.strokeStrong, outlineVariant = c.stroke,
        error = c.danger, errorContainer = c.dangerSoft, surfaceContainer = c.surface, surfaceContainerHigh = c.surfaceAlt,
        surfaceContainerLow = c.surface, surfaceContainerHighest = c.surfaceAlt,
    ) else lightColorScheme(
        primary = c.brand, onPrimary = Color.White, primaryContainer = c.brandSoft, onPrimaryContainer = c.brandText,
        secondary = c.brand, background = c.page, onBackground = c.text, surface = c.surface, onSurface = c.text,
        surfaceVariant = c.surfaceAlt, onSurfaceVariant = c.textSecondary, outline = c.strokeStrong, outlineVariant = c.stroke,
        error = c.danger, errorContainer = c.dangerSoft, surfaceContainer = c.surface, surfaceContainerHigh = c.surfaceAlt,
        surfaceContainerLow = c.surface, surfaceContainerHighest = c.surfaceAlt,
    )
    CompositionLocalProvider(LocalVd provides c) {
        MaterialTheme(colorScheme = scheme, content = content)
    }
}
