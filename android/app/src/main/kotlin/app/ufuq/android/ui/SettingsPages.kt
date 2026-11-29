package app.ufuq.android.ui

import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import app.ufuq.android.R
import app.ufuq.android.activities.SeenApp
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.silence.ExtrasActions
import app.ufuq.android.silence.ExtrasState
import app.ufuq.android.silence.MosquesSection
import app.ufuq.android.silence.SilenceSection
import app.ufuq.core.prayer.CalcMethod
import app.ufuq.core.prayer.PrayerLocation

enum class SettingsPage { LOCATION, METHOD, LEAD, SILENCE, OTHER_APPS, MAC }

data class SettingsActions(
    val onBack: () -> Unit = {},
    val onOpen: (SettingsPage) -> Unit = {},
    val onCity: (PrayerLocation) -> Unit = {},
    val onUseMyLocation: () -> Unit = {},
    val onMethod: (CalcMethod) -> Unit = {},
    val onOverlay: (Boolean) -> Unit = {},
    val onMediaAccess: () -> Unit = {},
    val onLiveUpdate: (Boolean) -> Unit = {},
    val onLead: (Int) -> Unit = {},
    val onOtherApps: (Boolean) -> Unit = {},
    val onOtherAppAllow: (String, Boolean) -> Unit = { _, _ -> },
    val onOtherAppsLearnMore: () -> Unit = {},
    val onOtherAppsGrant: () -> Unit = {},
    val onPairMac: () -> Unit = {},
    val onForgetMac: () -> Unit = {},
    val onUpdates: () -> Unit = {},
    val onRamadan: (Boolean) -> Unit = {},
    val onFollowLocation: (Boolean) -> Unit = {},
)

/** Silence at prayer: the timed silence after the adhan, and saved mosques. */
@Composable
fun SilencePage(settings: AppSettings, extras: ExtrasState, extrasActions: ExtrasActions, onBack: () -> Unit, modifier: Modifier = Modifier) {
    SubScreen(stringResource(R.string.silence_title), onBack, modifier, spacing = 12.dp) {
        SilenceSection(settings, extras, extrasActions)
        MosquesSection(extras, extrasActions)
    }
}

@Composable
fun OtherAppsPage(settings: AppSettings, actions: SettingsActions, accessGranted: Boolean, apps: List<SeenApp>, modifier: Modifier = Modifier) {
    SubScreen(stringResource(R.string.other_title_short), actions.onBack, modifier) {
        OtherAppsSection(
            enabled = settings.otherAppsEnabled,
            accessGranted = accessGranted,
            apps = apps,
            allowed = settings.otherAppsAllowed,
            onToggle = actions.onOtherApps,
            onAllow = actions.onOtherAppAllow,
            onLearnMore = actions.onOtherAppsLearnMore,
            onGrantAccess = actions.onOtherAppsGrant,
        )
    }
}
