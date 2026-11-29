package app.ufuq.android.ui.companion

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.KeyboardArrowRight
import androidx.compose.material.icons.rounded.Check
import androidx.compose.material.icons.rounded.DoNotDisturbOn
import androidx.compose.material.icons.rounded.LocationOn
import androidx.compose.material.icons.rounded.MyLocation
import androidx.compose.material.icons.rounded.NightsStay
import androidx.compose.material.icons.rounded.NotificationsActive
import androidx.compose.material.icons.rounded.Tune
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.settings.Cities
import app.ufuq.android.ui.components.CelestialHorizonArc
import app.ufuq.android.ui.components.DroppyCapsuleButton
import app.ufuq.android.ui.components.DroppyFilterOption
import app.ufuq.android.ui.components.DroppyPillFilterRow
import app.ufuq.android.ui.components.GlassCard
import app.ufuq.android.ui.components.LiquidGlassSwitch
import app.ufuq.android.ui.components.RollingText
import app.ufuq.android.ui.components.SectionHeader
import app.ufuq.android.ui.theme.LocalUfuqColors
import app.ufuq.core.prayer.AsrMethod
import app.ufuq.core.prayer.CalcMethod
import app.ufuq.core.prayer.PrayerLocation
import app.ufuq.core.prayer.PrayerTimeSlot

@Composable
fun CompanionPrayerScreen(
    prayerState: CompanionPrayerState?,
    settings: AppSettings,
    hasDndPermission: Boolean,
    locationMessage: String?,
    onSelectCity: (PrayerLocation) -> Unit,
    onUseMyLocation: () -> Unit,
    onSelectMethod: (CalcMethod) -> Unit,
    onSelectAsrMethod: (AsrMethod) -> Unit,
    onToggleRamadan: (Boolean) -> Unit,
    onToggleFollowLocation: (Boolean) -> Unit,
    onTogglePrayerAlerts: (Boolean) -> Unit,
    onSelectLeadMinutes: (Int) -> Unit,
    onOpenSilenceSettings: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val ufuq = LocalUfuqColors.current
    val scheme = MaterialTheme.colorScheme
    var showCityDialog by rememberSaveable { mutableStateOf(false) }
    var showMethodDialog by rememberSaveable { mutableStateOf(false) }

    val leadTimeOptions = remember {
        AppSettings.LEAD_CHOICES.map { mins ->
            DroppyFilterOption(mins, "${mins}m before", "lead_time_${mins}m_chip")
        }
    }

    LazyColumn(
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 24.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        if (prayerState != null) {
            item(key = "prayer_hero_m3_glass") {
                GlassCard(
                    cornerRadius = 28.dp,
                    accentGlow = scheme.primary,
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Surface(
                            shape = RoundedCornerShape(999.dp),
                            color = scheme.primaryContainer,
                        ) {
                            Row(
                                modifier = Modifier.padding(horizontal = 11.dp, vertical = 5.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(5.dp),
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.NightsStay,
                                    contentDescription = null,
                                    tint = scheme.onPrimaryContainer,
                                    modifier = Modifier.size(14.dp),
                                )
                                Text(
                                    text = "NEXT · ${prayerState.nextName.uppercase()}",
                                    style = MaterialTheme.typography.labelSmall,
                                    fontWeight = FontWeight.SemiBold,
                                    color = scheme.onPrimaryContainer,
                                )
                            }
                        }
                        Surface(
                            shape = RoundedCornerShape(999.dp),
                            color = ufuq.glassControl,
                            border = BorderStroke(0.8.dp, ufuq.glassBorder),
                        ) {
                            Text(
                                text = prayerState.hijriFormatted,
                                style = MaterialTheme.typography.labelSmall,
                                color = scheme.onSurfaceVariant,
                                modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
                            )
                        }
                    }

                    Spacer(Modifier.height(12.dp))
                    RollingText(
                        text = prayerState.countdownLabel,
                        style = MaterialTheme.typography.displayLarge,
                        color = scheme.onSurface,
                        modifier = Modifier.testTag("prayer_countdown_text"),
                    )
                    Text(
                        text = "${prayerState.locationName} · ${prayerState.methodName}",
                        style = MaterialTheme.typography.bodySmall,
                        color = scheme.onSurfaceVariant,
                    )

                    Spacer(Modifier.height(14.dp))
                    CelestialHorizonArc(
                        progress = prayerState.progressFraction,
                        accentColor = scheme.primary,
                        secondaryColor = scheme.tertiary,
                        strokeWidth = 3.2.dp,
                        compact = false,
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(68.dp),
                    )

                    Spacer(Modifier.height(6.dp))
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        val first = prayerState.entries.firstOrNull()
                        val last = prayerState.entries.lastOrNull()
                        Text(
                            text = if (first != null) "${first.name} ${first.formattedTime}" else "",
                            style = MaterialTheme.typography.labelSmall,
                            color = scheme.onSurfaceVariant,
                        )
                        Text(
                            text = if (last != null) "${last.name} ${last.formattedTime}" else "",
                            style = MaterialTheme.typography.labelSmall,
                            color = scheme.onSurfaceVariant,
                        )
                    }
                }
            }

            if (prayerState.ramadanActive) {
                item(key = "ramadan_banner") {
                    GlassCard(accentGlow = ufuq.warning) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Column {
                                Text(
                                    text = "RAMADAN MODE",
                                    style = MaterialTheme.typography.labelSmall,
                                    fontWeight = FontWeight.SemiBold,
                                    color = ufuq.warning,
                                )
                                Text(
                                    text = "Imsak & Iftar",
                                    style = MaterialTheme.typography.titleMedium,
                                )
                            }
                            Row(horizontalArrangement = Arrangement.spacedBy(18.dp)) {
                                Column(horizontalAlignment = Alignment.End) {
                                    Text("Imsak", style = MaterialTheme.typography.labelSmall, color = scheme.onSurfaceVariant)
                                    Text(prayerState.imsakFormatted, style = MaterialTheme.typography.titleMedium)
                                }
                                Column(horizontalAlignment = Alignment.End) {
                                    Text("Iftar", style = MaterialTheme.typography.labelSmall, color = scheme.onSurfaceVariant)
                                    Text(
                                        prayerState.iftarFormatted,
                                        style = MaterialTheme.typography.titleMedium,
                                        color = ufuq.warning,
                                    )
                                }
                            }
                        }
                    }
                }
            }

            item(key = "timetable_card") {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    SectionHeader(title = "Today's Six Times")
                    GlassCard {
                        Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            prayerState.entries.forEach { entry ->
                                val rowBg = if (entry.isNext) scheme.primaryContainer else Color.Transparent
                                val rowBorder = if (entry.isNext) BorderStroke(1.dp, scheme.primary.copy(alpha = 0.45f)) else null
                                Surface(
                                    shape = RoundedCornerShape(16.dp),
                                    color = rowBg,
                                    border = rowBorder,
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Row(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .padding(horizontal = 12.dp, vertical = 11.dp),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Column {
                                            Text(
                                                text = entry.name,
                                                style = MaterialTheme.typography.titleMedium,
                                                color = when {
                                                    entry.isNext -> scheme.onPrimaryContainer
                                                    entry.isPassed -> scheme.onSurfaceVariant.copy(alpha = 0.72f)
                                                    else -> scheme.onSurface
                                                },
                                            )
                                            Text(
                                                text = entry.slot.englishSubtitle(),
                                                style = MaterialTheme.typography.labelSmall,
                                                color = if (entry.isNext) scheme.onPrimaryContainer.copy(alpha = 0.80f) else scheme.onSurfaceVariant,
                                            )
                                        }
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                                        ) {
                                            if (entry.isNext) {
                                                Surface(
                                                    shape = RoundedCornerShape(999.dp),
                                                    color = scheme.primary.copy(alpha = 0.18f),
                                                ) {
                                                    Text(
                                                        text = "NEXT",
                                                        style = MaterialTheme.typography.labelSmall,
                                                        fontWeight = FontWeight.SemiBold,
                                                        color = scheme.onPrimaryContainer,
                                                        modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
                                                    )
                                                }
                                            }
                                            Text(
                                                text = entry.formattedTime,
                                                style = MaterialTheme.typography.titleLarge,
                                                color = when {
                                                    entry.isNext -> scheme.onPrimaryContainer
                                                    entry.isPassed -> scheme.onSurfaceVariant.copy(alpha = 0.72f)
                                                    else -> scheme.onSurface
                                                },
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        item(key = "prayer_controls") {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                SectionHeader(title = "Location & Calculation")
                GlassCard {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        DroppyCapsuleButton(
                            label = settings.placeName,
                            icon = Icons.Rounded.LocationOn,
                            primary = false,
                            onClick = { showCityDialog = true },
                            modifier = Modifier
                                .weight(1f)
                                .testTag("choose_city_button"),
                        )
                        DroppyCapsuleButton(
                            label = null,
                            icon = Icons.Rounded.MyLocation,
                            contentDescription = "Use my location",
                            primary = false,
                            onClick = onUseMyLocation,
                            modifier = Modifier.testTag("use_gps_button"),
                        )
                    }
                    if (!locationMessage.isNullOrBlank()) {
                        Spacer(Modifier.height(6.dp))
                        Text(
                            text = locationMessage,
                            style = MaterialTheme.typography.labelSmall,
                            color = scheme.onSurfaceVariant,
                        )
                    }

                    Spacer(Modifier.height(10.dp))
                    DroppyCapsuleButton(
                        label = "${settings.method.displayName()} · ${settings.asrMethod.displayName()}",
                        icon = Icons.Rounded.Tune,
                        primary = false,
                        onClick = { showMethodDialog = true },
                        modifier = Modifier
                            .fillMaxWidth()
                            .testTag("choose_method_button"),
                    )

                    Spacer(Modifier.height(14.dp))
                    HorizontalDivider(color = scheme.outlineVariant.copy(alpha = 0.5f))
                    Spacer(Modifier.height(10.dp))

                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 56.dp)
                            .clip(RoundedCornerShape(12.dp))
                            .toggleable(
                                value = settings.ramadanManual,
                                role = Role.Switch,
                                onValueChange = onToggleRamadan,
                            )
                            .testTag("ramadan_mode_switch"),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
                            Text("Ramadan Mode", style = MaterialTheme.typography.titleSmall)
                            Text(
                                text = "Show Imsak & Iftar schedule card",
                                style = MaterialTheme.typography.bodySmall,
                                color = scheme.onSurfaceVariant,
                            )
                        }
                        LiquidGlassSwitch(
                            checked = settings.ramadanManual,
                            onCheckedChange = null,
                        )
                    }

                    HorizontalDivider(color = scheme.outlineVariant.copy(alpha = 0.5f))

                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 56.dp)
                            .clip(RoundedCornerShape(12.dp))
                            .toggleable(
                                value = settings.followLocation,
                                role = Role.Switch,
                                onValueChange = onToggleFollowLocation,
                            )
                            .testTag("travel_mode_switch"),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f).padding(end = 12.dp)) {
                            Text("Travel Mode", style = MaterialTheme.typography.titleSmall)
                            Text(
                                text = "Update prayer city when you travel",
                                style = MaterialTheme.typography.bodySmall,
                                color = scheme.onSurfaceVariant,
                            )
                        }
                        LiquidGlassSwitch(
                            checked = settings.followLocation,
                            onCheckedChange = null,
                        )
                    }
                }
            }
        }

        item(key = "pre_adhan_auto_silence") {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                SectionHeader(title = "Alerts & Prayer Silence")
                GlassCard(accentGlow = if (settings.silenceEnabled) scheme.tertiary else null) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .heightIn(min = 56.dp)
                            .clip(RoundedCornerShape(12.dp))
                            .toggleable(
                                value = settings.prayerAlertsEnabled,
                                role = Role.Switch,
                                onValueChange = onTogglePrayerAlerts,
                            )
                            .testTag("prayer_alerts_switch"),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Row(
                            modifier = Modifier.weight(1f).padding(end = 12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.NotificationsActive,
                                contentDescription = null,
                                tint = scheme.tertiary,
                                modifier = Modifier.size(20.dp),
                            )
                            Column {
                                Text("Pre-Adhan Reminders", style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = "Notify before each obligatory prayer",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = scheme.onSurfaceVariant,
                                )
                            }
                        }
                        LiquidGlassSwitch(
                            checked = settings.prayerAlertsEnabled,
                            onCheckedChange = null,
                        )
                    }

                    Spacer(Modifier.height(10.dp))
                    Text(
                        text = "LEAD TIME BEFORE ADHAN",
                        style = MaterialTheme.typography.labelSmall,
                        color = scheme.onSurfaceVariant,
                    )
                    DroppyPillFilterRow(
                        options = leadTimeOptions,
                        selected = settings.adhanLeadMinutes,
                        onSelect = onSelectLeadMinutes,
                        activeColor = scheme.tertiary,
                    )

                    Spacer(Modifier.height(10.dp))
                    HorizontalDivider(color = scheme.outlineVariant.copy(alpha = 0.5f))
                    Spacer(Modifier.height(10.dp))

                    Surface(
                        onClick = onOpenSilenceSettings,
                        shape = RoundedCornerShape(14.dp),
                        color = scheme.surfaceContainerHigh,
                        modifier = Modifier
                            .fillMaxWidth()
                            .testTag("open_silence_settings_row"),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 12.dp, vertical = 12.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.DoNotDisturbOn,
                                contentDescription = null,
                                tint = if (settings.silenceEnabled) ufuq.warning else scheme.onSurfaceVariant,
                                modifier = Modifier.size(20.dp),
                            )
                            Column(modifier = Modifier.weight(1f)) {
                                Text("Prayer Silence & Mosques", style = MaterialTheme.typography.titleSmall)
                                Text(
                                    text = when {
                                        settings.silenceEnabled && hasDndPermission -> "On · ${settings.silenceMinutes}m auto-DND & saved mosques"
                                        settings.silenceEnabled -> "Needs Do Not Disturb access"
                                        else -> "Auto-DND after adhan & mosque geofencing"
                                    },
                                    style = MaterialTheme.typography.bodySmall,
                                    color = scheme.onSurfaceVariant,
                                )
                            }
                            Icon(
                                imageVector = Icons.AutoMirrored.Rounded.KeyboardArrowRight,
                                contentDescription = null,
                                tint = scheme.onSurfaceVariant,
                            )
                        }
                    }
                }
            }
        }
    }

    if (showCityDialog) {
        AlertDialog(
            onDismissRequest = { showCityDialog = false },
            containerColor = scheme.surfaceContainerHigh,
            title = { Text("Select Prayer City") },
            text = {
                LazyColumn(
                    modifier = Modifier.heightIn(max = 360.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    items(Cities.ALL, key = { it.name }) { city ->
                        val selected = !settings.usesDeviceLocation && city.name == settings.cityName
                        Surface(
                            shape = RoundedCornerShape(14.dp),
                            color = if (selected) scheme.tertiaryContainer else ufuq.glassControl,
                            border = if (selected) BorderStroke(1.dp, scheme.tertiary.copy(alpha = 0.55f)) else null,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 52.dp)
                                .clip(RoundedCornerShape(14.dp))
                                .selectable(
                                    selected = selected,
                                    role = Role.RadioButton,
                                    onClick = {
                                        onSelectCity(city)
                                        showCityDialog = false
                                    },
                                ),
                        ) {
                            Row(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .padding(horizontal = 14.dp, vertical = 12.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Column {
                                    Text(
                                        city.name,
                                        style = MaterialTheme.typography.titleSmall,
                                        color = if (selected) scheme.onTertiaryContainer else scheme.onSurface,
                                    )
                                    Text(
                                        city.zone.id,
                                        style = MaterialTheme.typography.labelSmall,
                                        color = if (selected) scheme.onTertiaryContainer.copy(alpha = 0.8f) else scheme.onSurfaceVariant,
                                    )
                                }
                                if (selected) {
                                    Icon(Icons.Rounded.Check, contentDescription = null, tint = scheme.onTertiaryContainer)
                                }
                            }
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { showCityDialog = false }) { Text("Done") }
            },
        )
    }

    if (showMethodDialog) {
        AlertDialog(
            onDismissRequest = { showMethodDialog = false },
            containerColor = scheme.surfaceContainerHigh,
            title = { Text("Calculation Method & Madhab") },
            text = {
                LazyColumn(
                    modifier = Modifier.heightIn(max = 380.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    item {
                        Text("CALCULATION METHOD", style = MaterialTheme.typography.labelMedium, color = scheme.onSurfaceVariant)
                    }
                    items(AppSettings.METHODS, key = { it.name }) { method ->
                        val selected = method == settings.method
                        Surface(
                            shape = RoundedCornerShape(14.dp),
                            color = if (selected) scheme.tertiaryContainer else ufuq.glassControl,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp)
                                .clip(RoundedCornerShape(14.dp))
                                .selectable(
                                    selected = selected,
                                    role = Role.RadioButton,
                                    onClick = { onSelectMethod(method) },
                                ),
                        ) {
                            Row(
                                modifier = Modifier.padding(horizontal = 14.dp, vertical = 12.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    method.displayName(),
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = if (selected) scheme.onTertiaryContainer else scheme.onSurface,
                                )
                                if (selected) Icon(Icons.Rounded.Check, contentDescription = null, tint = scheme.onTertiaryContainer)
                            }
                        }
                    }
                    item {
                        Spacer(Modifier.height(8.dp))
                        Text("ASR MADHAB", style = MaterialTheme.typography.labelMedium, color = scheme.onSurfaceVariant)
                    }
                    items(AsrMethod.entries, key = { it.name }) { madhab ->
                        val selected = madhab == settings.asrMethod
                        Surface(
                            shape = RoundedCornerShape(14.dp),
                            color = if (selected) scheme.tertiaryContainer else ufuq.glassControl,
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(min = 48.dp)
                                .clip(RoundedCornerShape(14.dp))
                                .selectable(
                                    selected = selected,
                                    role = Role.RadioButton,
                                    onClick = { onSelectAsrMethod(madhab) },
                                ),
                        ) {
                            Row(
                                modifier = Modifier.padding(horizontal = 14.dp, vertical = 12.dp),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    madhab.displayName(),
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = if (selected) scheme.onTertiaryContainer else scheme.onSurface,
                                )
                                if (selected) Icon(Icons.Rounded.Check, contentDescription = null, tint = scheme.onTertiaryContainer)
                            }
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { showMethodDialog = false }) { Text("Done") }
            },
        )
    }
}

private fun PrayerTimeSlot.englishSubtitle(): String = when (this) {
    PrayerTimeSlot.FAJR -> "Fajr"
    PrayerTimeSlot.SUNRISE -> "Sunrise"
    PrayerTimeSlot.DHUHR -> "Dhuhr"
    PrayerTimeSlot.ASR -> "Asr"
    PrayerTimeSlot.MAGHRIB -> "Maghrib"
    PrayerTimeSlot.ISHA -> "Isha"
}

private fun CalcMethod.displayName(): String = when (this) {
    CalcMethod.KEMENAG -> "Kemenag RI (Default)"
    CalcMethod.MWL -> "Muslim World League"
    CalcMethod.UMM_AL_QURA -> "Umm al-Qura (Makkah)"
    CalcMethod.CUSTOM -> "Custom"
}

private fun AsrMethod.displayName(): String = when (this) {
    AsrMethod.STANDARD -> "Shafi'i / Standard"
    AsrMethod.HANAFI -> "Hanafi"
}
