package app.ufuq.android.silence

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.DoNotDisturbOn
import androidx.compose.material.icons.rounded.LocationOn
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.ufuq.android.R
import app.ufuq.android.ui.components.OnboardingExplainScaffold

/** Explains Do Not Disturb access before sending the user to Android's screen for it. */
@Composable
fun SilenceExplainScreen(onContinue: () -> Unit, onCancel: () -> Unit, modifier: Modifier = Modifier) =
    ExplainScreen(
        icon = Icons.Rounded.DoNotDisturbOn,
        heroTitle = "Auto-Silence During Prayer",
        heroSubtitle = "Restores your previous mode right afterward",
        title = R.string.silence_explain_title,
        paragraphs = listOf(R.string.silence_explain_what, R.string.silence_explain_why, R.string.silence_explain_safe),
        continueLabel = R.string.silence_explain_continue,
        cancelLabel = R.string.silence_explain_cancel,
        onContinue = onContinue,
        onCancel = onCancel,
        modifier = modifier,
    )

/** Explains "Allow all the time" location, separately from fine location and optional. */
@Composable
fun BackgroundLocationExplainScreen(onContinue: () -> Unit, onCancel: () -> Unit, modifier: Modifier = Modifier) =
    ExplainScreen(
        icon = Icons.Rounded.LocationOn,
        heroTitle = "Follows Your Travel City",
        heroSubtitle = "Optional background updates for prayer schedule",
        title = R.string.background_explain_title,
        paragraphs = listOf(R.string.background_explain_what, R.string.background_explain_why),
        continueLabel = R.string.background_explain_continue,
        cancelLabel = R.string.background_explain_cancel,
        onContinue = onContinue,
        onCancel = onCancel,
        modifier = modifier,
    )

@Composable
private fun ExplainScreen(
    icon: ImageVector,
    heroTitle: String,
    heroSubtitle: String,
    title: Int,
    paragraphs: List<Int>,
    continueLabel: Int,
    cancelLabel: Int,
    onContinue: () -> Unit,
    onCancel: () -> Unit,
    modifier: Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    OnboardingExplainScaffold(
        title = stringResource(title),
        lead = stringResource(paragraphs.first()),
        bullets = paragraphs.drop(1).map { stringResource(it) },
        primaryLabel = stringResource(continueLabel),
        secondaryLabel = stringResource(cancelLabel),
        onPrimary = onContinue,
        onSecondary = onCancel,
        modifier = modifier,
    ) {
        Surface(
            shape = RoundedCornerShape(16.dp),
            color = scheme.surfaceContainerHigh,
            modifier = Modifier.fillMaxWidth(),
        ) {
            Row(
                modifier = Modifier.padding(12.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Box(
                    modifier = Modifier
                        .size(40.dp)
                        .clip(RoundedCornerShape(12.dp))
                        .background(scheme.primaryContainer),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(icon, contentDescription = null, tint = scheme.onPrimaryContainer)
                }
                Column {
                    Text(heroTitle, style = MaterialTheme.typography.titleSmall, color = scheme.onSurface)
                    Text(heroSubtitle, style = MaterialTheme.typography.bodySmall, color = scheme.onSurfaceVariant)
                }
            }
        }
    }
}
