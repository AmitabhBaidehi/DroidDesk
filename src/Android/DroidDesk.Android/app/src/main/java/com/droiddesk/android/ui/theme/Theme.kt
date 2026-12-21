package com.droiddesk.android.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Shapes
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

enum class ThemeMode {
    Light, Dark, System
}

// Vibrant Aurora Brand & Semantic Tokens (extending Color.kt)
val CobaltBlueDark = Color(0xFF3B82F6)
val AuroraViolet = Color(0xFF7C3AED)
val AuroraVioletDark = Color(0xFF8B5CF6)
val AuroraCyan = Color(0xFF06B6D4)
val AuroraCyanDark = Color(0xFF22D3EE)

val DarkSurface1 = Color(0xFF111827)
val DarkSurface2 = Color(0xFF1E293B)
val DarkOutline = Color(0xFF2A364F)

val LightCanvas = Color(0xFFF3F5FC)
val LightSurface2 = Color(0xFFEEF2FF)
val LightOutline = Color(0xFFE2E8F0)

val StatusOnlineDark = Color(0xFF34D399)
val StatusWarningDark = Color(0xFFFBBF24)
val StatusErrorDark = Color(0xFFF87171)

object AuroraSpacing {
    val xs = 4.dp
    val sm = 8.dp
    val md = 12.dp
    val lg = 16.dp
    val xl = 24.dp
    val xxl = 32.dp
}

object AuroraGradients {
    fun heroBrush(darkTheme: Boolean): Brush = Brush.linearGradient(
        colors = if (darkTheme) {
            listOf(Color(0xFF1E3A8A), Color(0xFF5B21B6), Color(0xFF0E7490))
        } else {
            listOf(CobaltBlue, AuroraViolet, AuroraCyan)
        }
    )
}

private val AuroraLightColorScheme = lightColorScheme(
    primary = CobaltBlue,
    onPrimary = PureWhite,
    primaryContainer = LightSurface2,
    onPrimaryContainer = Color(0xFF1E3A8A),
    secondary = AuroraViolet,
    onSecondary = PureWhite,
    tertiary = AuroraCyan,
    onTertiary = PureWhite,
    background = LightCanvas,
    onBackground = Color(0xFF0F172A),
    surface = PureWhite,
    onSurface = Color(0xFF0F172A),
    surfaceVariant = LightSurface2,
    onSurfaceVariant = Color(0xFF475569),
    outline = LightOutline,
    error = StatusError,
    onError = PureWhite
)

private val AuroraDarkColorScheme = darkColorScheme(
    primary = CobaltBlueDark,
    onPrimary = PureWhite,
    primaryContainer = Color(0xFF1E3A8A),
    onPrimaryContainer = Color(0xFFDBEAFE),
    secondary = AuroraVioletDark,
    onSecondary = PureWhite,
    tertiary = AuroraCyanDark,
    onTertiary = DarkNavy950,
    background = DarkNavy950,
    onBackground = Color(0xFFF8FAFC),
    surface = DarkSurface1,
    onSurface = Color(0xFFF8FAFC),
    surfaceVariant = DarkSurface2,
    onSurfaceVariant = Color(0xFF94A3B8),
    outline = DarkOutline,
    error = StatusErrorDark,
    onError = DarkNavy950
)

private val AuroraTypography = Typography(
    headlineMedium = TextStyle(fontSize = 24.sp, fontWeight = FontWeight.SemiBold, lineHeight = 32.sp),
    titleMedium = TextStyle(fontSize = 16.sp, fontWeight = FontWeight.SemiBold, lineHeight = 24.sp),
    bodyMedium = TextStyle(fontSize = 14.sp, fontWeight = FontWeight.Normal, lineHeight = 20.sp),
    labelMedium = TextStyle(fontSize = 12.sp, fontWeight = FontWeight.Medium, lineHeight = 16.sp)
)

private val AuroraShapes = Shapes(
    small = RoundedCornerShape(8.dp),
    medium = RoundedCornerShape(12.dp),
    large = RoundedCornerShape(16.dp)
)

@Composable
fun DroidDeskTheme(
    themeMode: ThemeMode = ThemeMode.System,
    content: @Composable () -> Unit
) {
    val darkTheme = when (themeMode) {
        ThemeMode.Light -> false
        ThemeMode.Dark -> true
        ThemeMode.System -> isSystemInDarkTheme()
    }
    MaterialTheme(
        colorScheme = if (darkTheme) AuroraDarkColorScheme else AuroraLightColorScheme,
        typography = AuroraTypography,
        shapes = AuroraShapes,
        content = content
    )
}
