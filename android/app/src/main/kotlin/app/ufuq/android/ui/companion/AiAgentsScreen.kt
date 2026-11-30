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
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.AutoAwesome
import androidx.compose.material.icons.rounded.NotificationsActive
import androidx.compose.material.icons.rounded.QrCodeScanner
import androidx.compose.material.icons.rounded.SmartToy
import androidx.compose.material.icons.rounded.WarningAmber
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import app.ufuq.android.R
import app.ufuq.android.data.SyncEventEntity
import app.ufuq.android.ui.components.UfuqFilterOption
import app.ufuq.android.ui.components.UfuqPillFilterRow
import app.ufuq.android.ui.components.EmptyGlassState
import app.ufuq.android.ui.components.GlassCard
import app.ufuq.android.ui.components.SectionHeader
import app.ufuq.android.ui.components.StatusDot
import app.ufuq.android.ui.components.UsageArcRing
import app.ufuq.android.ui.components.formatRelativeTime
import app.ufuq.android.ui.components.formatResetCountdown
import app.ufuq.android.ui.components.providerColor
import app.ufuq.android.ui.theme.LocalUfuqColors
import app.ufuq.core.UsageProvider
import app.ufuq.core.sync.SyncAgent
import app.ufuq.core.sync.SyncAgentState
import app.ufuq.core.sync.SyncReading

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AiAgentsScreen(
    syncState: CompanionSyncUiState,
    events: List<SyncEventEntity>,
    onOpenPairing: () -> Unit,
    onRefreshSync: () -> Unit,
    onClearEvents: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val ufuq = LocalUfuqColors.current
    var selectedProvider by rememberSaveable { mutableStateOf<UsageProvider?>(null) }

    val snapshot = syncState.snapshotOrNull
    val allReadings = snapshot?.readings.orEmpty()
    val filteredReadings = remember(allReadings, selectedProvider) {
        if (selectedProvider == null) allReadings else allReadings.filter { it.domainProvider() == selectedProvider }
    }
    val agents = snapshot?.agents.orEmpty()

    val providerOptions = remember {
        buildList {
            add(UfuqFilterOption<UsageProvider?>(null, "All", "filter_provider_all"))
            UsageProvider.entries.forEach { p ->
                val label = when (p) {
                    UsageProvider.CLAUDE -> "Claude"
                    UsageProvider.CODEX -> "Codex"
                    UsageProvider.ANTIGRAVITY -> "Antigravity"
                }
                add(UfuqFilterOption<UsageProvider?>(p, label, "filter_provider_${p.name.lowercase()}"))
            }
        }
    }

    PullToRefreshBox(
        isRefreshing = syncState is CompanionSyncUiState.Connecting,
        onRefresh = {
            if (syncState is CompanionSyncUiState.Unpaired) onOpenPairing() else onRefreshSync()
        },
        modifier = modifier.fillMaxSize(),
    ) {
        LazyColumn(
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 24.dp),
            verticalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            if (syncState is CompanionSyncUiState.Unpaired) {
                item(key = "unpaired_prompt") {
                    EmptyGlassState(
                        icon = Icons.Rounded.QrCodeScanner,
                        title = "Connect to Ufuq Desktop",
                        description = "Pair with your Mac or Windows Ufuq app to monitor live Claude, Codex, and Antigravity quotas plus Coding Agent sessions over AES-256-GCM LAN sync.",
                        accent = ufuq.selectionBlue,
                        actionLabel = stringResource(R.string.action_pair_desktop),
                        actionTestTag = "agents_pair_button",
                        onAction = onOpenPairing,
                    )
                }
            }

            item(key = "provider_filters") {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    SectionHeader(
                        title = "AI Usage Quotas (${filteredReadings.size})",
                        trailingLabel = if (syncState !is CompanionSyncUiState.Unpaired) "Refresh" else null,
                        onTrailingClick = onRefreshSync,
                    )
                    UfuqPillFilterRow(
                        options = providerOptions,
                        selected = selectedProvider,
                        onSelect = { selectedProvider = it },
                    )
                }
            }

            if (filteredReadings.isEmpty() && syncState !is CompanionSyncUiState.Unpaired) {
                item(key = "no_readings") {
                    EmptyGlassState(
                        icon = Icons.Rounded.AutoAwesome,
                        title = "No Quota Readings Yet",
                        description = when (syncState) {
                            is CompanionSyncUiState.Unreachable -> syncState.reason
                            is CompanionSyncUiState.PairAgain -> "Desktop sync key rotated. Pair again to resume."
                            else -> "Waiting for /v1/snapshot data from your paired Ufuq desktop."
                        },
                        accent = ufuq.claudeAccent,
                        actionLabel = if (syncState is CompanionSyncUiState.PairAgain) "Pair Again" else "Refresh Now",
                        onAction = if (syncState is CompanionSyncUiState.PairAgain) onOpenPairing else onRefreshSync,
                    )
                }
            } else {
                items(filteredReadings, key = { "${it.accountId}-${it.provider}-${it.kind}-${it.group.orEmpty()}" }) { reading ->
                    DetailedUsageCard(reading = reading)
                }
            }

            item(key = "agents_header") {
                Spacer(Modifier.height(4.dp))
                SectionHeader(title = "Coding Agents (${agents.size})")
            }

            if (agents.isEmpty()) {
                item(key = "agents_empty") {
                    GlassCard {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.SmartToy,
                                contentDescription = null,
                                tint = ufuq.antigravityAccent,
                            )
                            Column {
                                Text(
                                    text = "No Active Agent Sessions",
                                    style = MaterialTheme.typography.titleSmall,
                                )
                                Text(
                                    text = "Running, waiting, and recently finished Claude Code & Codex tasks appear here in real time.",
                                    style = MaterialTheme.typography.bodySmall,
                                    color = ufuq.mutedText,
                                )
                            }
                        }
                    }
                }
            } else {
                items(agents, key = { it.id }) { agent ->
                    DetailedAgentCard(agent = agent)
                }
            }

            item(key = "events_header") {
                Spacer(Modifier.height(4.dp))
                SectionHeader(
                    title = "Desktop Event Stream (${events.size})",
                    trailingLabel = if (events.isNotEmpty()) "Clear" else null,
                    onTrailingClick = onClearEvents,
                )
            }

            if (events.isEmpty()) {
                item(key = "events_empty") {
                    GlassCard {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.NotificationsActive,
                                contentDescription = null,
                                tint = ufuq.mutedText,
                            )
                            Text(
                                text = "Real-time /v1/events peeks (80%/95% usage limits and agent alerts) will be logged here.",
                                style = MaterialTheme.typography.bodySmall,
                                color = ufuq.mutedText,
                            )
                        }
                    }
                }
            } else {
                items(events, key = { it.eventKey }) { event ->
                    EventLogCard(event = event)
                }
            }
        }
    }
}

@Composable
private fun DetailedUsageCard(reading: SyncReading) {
    val ufuq = LocalUfuqColors.current
    val domainProvider = reading.domainProvider() ?: UsageProvider.CLAUDE
    val baseAccent = providerColor(domainProvider)
    val statusColor = when {
        reading.fraction >= 0.95 -> ufuq.critical
        reading.fraction >= 0.80 -> ufuq.warning
        else -> baseAccent
    }
    val providerTitle = when (domainProvider) {
        UsageProvider.CLAUDE -> "Claude"
        UsageProvider.CODEX -> "Codex"
        UsageProvider.ANTIGRAVITY -> "Antigravity"
    }

    GlassCard(accentGlow = statusColor) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(14.dp),
        ) {
            UsageArcRing(
                fraction = reading.fraction.toFloat(),
                color = statusColor,
                size = 64.dp,
            )
            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Text(
                        text = reading.accountName,
                        style = MaterialTheme.typography.titleMedium,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    if (reading.isEstimated) {
                        Surface(
                            shape = RoundedCornerShape(999.dp),
                            color = ufuq.glassControl,
                        ) {
                            Text(
                                text = "EST",
                                style = MaterialTheme.typography.labelSmall,
                                color = ufuq.mutedText,
                                modifier = Modifier.padding(horizontal = 7.dp, vertical = 2.dp),
                            )
                        }
                    }
                }
                Text(
                    text = "$providerTitle · ${reading.kindDisplayLabel()}",
                    style = MaterialTheme.typography.bodySmall,
                    color = baseAccent,
                )
                LinearProgressIndicator(
                    progress = { reading.fraction.toFloat().coerceIn(0f, 1f) },
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(5.dp)
                        .clip(RoundedCornerShape(999.dp)),
                    color = statusColor,
                    trackColor = ufuq.track,
                )
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Text(
                        text = formatResetCountdown(reading.resetsAt?.toEpochMilli()) ?: "Active window",
                        style = MaterialTheme.typography.labelSmall,
                        color = ufuq.mutedText,
                    )
                    Text(
                        text = "Updated ${formatRelativeTime(reading.capturedAt.toEpochMilli())}",
                        style = MaterialTheme.typography.labelSmall,
                        color = ufuq.mutedText,
                    )
                }
            }
        }
    }
}

@Composable
private fun DetailedAgentCard(agent: SyncAgent) {
    val ufuq = LocalUfuqColors.current
    val resolved = agent.resolvedState
    val (color, pulse) = when (resolved) {
        SyncAgentState.RUNNING -> ufuq.antigravityAccent to true
        SyncAgentState.WAITING -> ufuq.warning to true
        SyncAgentState.DONE -> ufuq.prayerAccent to false
    }
    val stateLabel = when (resolved) {
        SyncAgentState.RUNNING -> "Running"
        SyncAgentState.WAITING -> "Needs Input"
        SyncAgentState.DONE -> "Done"
    }

    GlassCard(accentGlow = if (resolved == SyncAgentState.WAITING) ufuq.warning else null) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            StatusDot(color = color, pulse = pulse, size = 10.dp)
            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(
                    text = agent.title,
                    style = MaterialTheme.typography.titleSmall,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                val subtitle = listOfNotNull(
                    agent.projectName?.takeIf { it.isNotBlank() },
                    agent.detail?.takeIf { it.isNotBlank() },
                    "Updated ${formatRelativeTime(agent.updatedAt.toEpochMilli())}",
                ).joinToString(" · ")
                Text(
                    text = subtitle,
                    style = MaterialTheme.typography.labelSmall,
                    color = if (resolved == SyncAgentState.WAITING) ufuq.warning else ufuq.mutedText,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Surface(
                shape = RoundedCornerShape(999.dp),
                color = color.copy(alpha = 0.16f),
                border = BorderStroke(0.6.dp, color.copy(alpha = 0.4f)),
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    if (resolved == SyncAgentState.WAITING) {
                        Icon(
                            imageVector = Icons.Rounded.WarningAmber,
                            contentDescription = null,
                            tint = color,
                            modifier = Modifier.size(13.dp),
                        )
                    }
                    Text(
                        text = stateLabel,
                        style = MaterialTheme.typography.labelSmall,
                        color = color,
                    )
                }
            }
        }
    }
}

@Composable
private fun EventLogCard(event: SyncEventEntity) {
    val ufuq = LocalUfuqColors.current
    val accent = if (event.isCritical) ufuq.critical else ufuq.antigravityAccent
    GlassCard(accentGlow = if (event.isCritical) accent else null) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = event.title,
                style = MaterialTheme.typography.titleSmall,
                color = if (event.isCritical) accent else MaterialTheme.colorScheme.onSurface,
            )
            Text(
                text = formatRelativeTime(event.createdAtMillis),
                style = MaterialTheme.typography.labelSmall,
                color = ufuq.mutedText,
            )
        }
        Spacer(Modifier.height(4.dp))
        Text(
            text = event.message,
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}
