package app.ufuq.android.ramadan

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.ufuq.android.live.LiveUpdateContent

/**
 * The Live Update's content as a card, from the same [LiveUpdateContent] the notification is built
 * from. The system notification cannot be rendered in a unit test, so screenshots use this.
 */
@Composable
fun RamadanLiveCard(content: LiveUpdateContent, modifier: Modifier = Modifier) {
    val scheme = MaterialTheme.colorScheme
    Column(
        modifier.fillMaxWidth().clip(RoundedCornerShape(24.dp)).background(scheme.surfaceContainerLow).padding(16.dp),
    ) {
        Text(content.title, color = scheme.onSurface, fontSize = 22.sp, fontWeight = FontWeight.SemiBold)
        Text(content.text, color = scheme.onSurfaceVariant, fontSize = 14.sp)
    }
}
