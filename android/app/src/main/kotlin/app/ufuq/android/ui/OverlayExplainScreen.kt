package app.ufuq.android.ui

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Layers
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.ufuq.android.R
import app.ufuq.android.ui.components.OnboardingExplainScaffold

/** Explains the "Display over other apps" permission before sending the user to Android's screen for it. */
@Composable
fun OverlayExplainScreen(onContinue: () -> Unit, onCancel: () -> Unit, modifier: Modifier = Modifier) {
    val scheme = MaterialTheme.colorScheme
    OnboardingExplainScaffold(
        title = stringResource(R.string.overlay_title),
        lead = stringResource(R.string.overlay_what),
        bullets = listOf(
            stringResource(R.string.overlay_why),
            stringResource(R.string.overlay_privacy),
            stringResource(R.string.overlay_alternative),
        ),
        primaryLabel = stringResource(R.string.overlay_continue),
        secondaryLabel = stringResource(R.string.overlay_cancel),
        onPrimary = onContinue,
        onSecondary = onCancel,
        modifier = modifier,
    ) {
        Surface(
            shape = RoundedCornerShape(999.dp),
            color = Color(0xFF0B0B0F),
            border = BorderStroke(1.dp, scheme.primary.copy(alpha = 0.55f)),
        ) {
            Row(
                modifier = Modifier.padding(horizontal = 14.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Box(
                    modifier = Modifier
                        .size(8.dp)
                        .clip(CircleShape)
                        .background(scheme.primary),
                )
                Text(
                    text = "Claude · 42% · Floating Pill",
                    style = MaterialTheme.typography.labelMedium,
                    color = Color(0xFFF5F5F7),
                )
            }
        }
        Surface(
            shape = RoundedCornerShape(14.dp),
            color = scheme.surfaceContainerHigh,
            modifier = Modifier
                .fillMaxWidth()
                .height(44.dp),
        ) {
            Row(
                modifier = Modifier.padding(horizontal = 14.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Icon(Icons.Rounded.Layers, contentDescription = null, tint = scheme.primary, modifier = Modifier.size(16.dp))
                Text(
                    text = "Floats calmly over your active apps",
                    style = MaterialTheme.typography.bodySmall,
                    color = scheme.onSurfaceVariant,
                )
            }
        }
    }
}
