package app.ufuq.android.ui.theme

import android.app.Activity
import android.os.Build
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.dynamicDarkColorScheme
import androidx.compose.material3.dynamicLightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.core.view.WindowCompat
import androidx.compose.ui.unit.dp
import app.ufuq.android.settings.ColorThemeOption
import app.ufuq.android.settings.ThemeMode

@Immutable
data class UfuqExtendedColors(
    val isDark: Boolean,
    val glassSurface: Color,
    val glassControl: Color,
    val glassBorder: Color,
    val glassHighlight: Color,
    val glassSpecularTop: Color,
    val glassSpecularBottom: Color,
    val track: Color,
    val mutedText: Color,
    val selectionBlue: Color,
    val prayerAccent: Color,
    val prayerContainer: Color,
    val claudeAccent: Color,
    val codexAccent: Color,
    val antigravityAccent: Color,
    val horizonCyan: Color,
    val warning: Color,
    val critical: Color,
)

private val M3Shapes = Shapes(
    extraSmall = RoundedCornerShape(4.dp),
    small = RoundedCornerShape(8.dp),
    medium = RoundedCornerShape(12.dp),
    large = RoundedCornerShape(16.dp),
    extraLarge = RoundedCornerShape(28.dp),
)

fun previewColorsForTheme(option: ColorThemeOption, isDark: Boolean): Pair<Color, Color> {
    val scheme = when (option) {
        ColorThemeOption.BASELINE_INDIGO -> if (isDark) BaselineDarkScheme else BaselineLightScheme
        ColorThemeOption.COBALT_BLUE -> if (isDark) CobaltDarkScheme else CobaltLightScheme
        ColorThemeOption.SLATE_NEUTRAL -> if (isDark) SlateDarkScheme else SlateLightScheme
        ColorThemeOption.WARM_AMBER -> if (isDark) AmberDarkScheme else AmberLightScheme
        ColorThemeOption.ROSE_QUARTZ -> if (isDark) RoseDarkScheme else RoseLightScheme
        ColorThemeOption.DYNAMIC -> if (isDark) BaselineDarkScheme else BaselineLightScheme
    }
    return scheme.primary to scheme.primaryContainer
}

private fun buildExtendedFromScheme(
    scheme: ColorScheme,
    isDark: Boolean,
): UfuqExtendedColors = UfuqExtendedColors(
    isDark = isDark,
    glassSurface = scheme.surfaceContainerLow,
    glassControl = scheme.surfaceContainerHigh,
    glassBorder = scheme.outlineVariant,
    glassHighlight = scheme.outlineVariant,
    glassSpecularTop = Color.Transparent,
    glassSpecularBottom = Color.Transparent,
    track = scheme.surfaceContainerHighest,
    mutedText = scheme.onSurfaceVariant,
    selectionBlue = scheme.primary,
    prayerAccent = scheme.primary,
    prayerContainer = scheme.primaryContainer,
    claudeAccent = scheme.tertiary,
    codexAccent = scheme.secondary,
    antigravityAccent = scheme.primary,
    horizonCyan = scheme.secondary,
    warning = scheme.tertiary,
    critical = scheme.error,
)

val LocalUfuqColors = staticCompositionLocalOf {
    buildExtendedFromScheme(BaselineDarkScheme, isDark = true)
}

@Composable
fun UfuqCompanionTheme(
    themeMode: ThemeMode = ThemeMode.DYNAMIC,
    colorTheme: ColorThemeOption = ColorThemeOption.BASELINE_INDIGO,
    content: @Composable () -> Unit,
) {
    val systemDark = isSystemInDarkTheme()
    val useDark = when (themeMode) {
        ThemeMode.OBSIDIAN_DARK -> true
        ThemeMode.LIGHT_STUDIO -> false
        ThemeMode.DYNAMIC -> systemDark
    }

    val context = LocalContext.current
    val colorScheme = remember(colorTheme, useDark) {
        when (colorTheme) {
            ColorThemeOption.DYNAMIC -> {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                    if (useDark) dynamicDarkColorScheme(context) else dynamicLightColorScheme(context)
                } else {
                    if (useDark) BaselineDarkScheme else BaselineLightScheme
                }
            }
            ColorThemeOption.BASELINE_INDIGO -> if (useDark) BaselineDarkScheme else BaselineLightScheme
            ColorThemeOption.COBALT_BLUE -> if (useDark) CobaltDarkScheme else CobaltLightScheme
            ColorThemeOption.SLATE_NEUTRAL -> if (useDark) SlateDarkScheme else SlateLightScheme
            ColorThemeOption.WARM_AMBER -> if (useDark) AmberDarkScheme else AmberLightScheme
            ColorThemeOption.ROSE_QUARTZ -> if (useDark) RoseDarkScheme else RoseLightScheme
        }
    }

    val view = LocalView.current
    if (!view.isInEditMode) {
        SideEffect {
            val window = (view.context as? Activity)?.window ?: return@SideEffect
            val controller = WindowCompat.getInsetsController(window, view)
            controller.isAppearanceLightStatusBars = !useDark
            controller.isAppearanceLightNavigationBars = !useDark
        }
    }

    val extended = remember(colorScheme, useDark) {
        buildExtendedFromScheme(colorScheme, useDark)
    }

    CompositionLocalProvider(LocalUfuqColors provides extended) {
        MaterialTheme(
            colorScheme = colorScheme,
            typography = UfuqTypography,
            shapes = M3Shapes,
            content = content,
        )
    }
}
