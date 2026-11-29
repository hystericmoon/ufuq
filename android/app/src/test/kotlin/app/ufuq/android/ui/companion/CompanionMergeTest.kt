package app.ufuq.android.ui.companion

import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import app.ufuq.android.data.ClipboardEntity
import app.ufuq.android.data.CompanionDatabase
import app.ufuq.android.data.CompanionRepository
import app.ufuq.android.data.QuickNoteEntity
import app.ufuq.android.data.ShelfItemEntity
import app.ufuq.android.media.LyricsState
import app.ufuq.android.media.SyncedLyricsClient
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.settings.ColorThemeOption
import app.ufuq.android.settings.SettingsRepository
import app.ufuq.android.settings.ThemeMode
import app.ufuq.android.sync.SyncData
import app.ufuq.android.sync.SyncState
import app.ufuq.android.system.DeviceTelemetry
import app.ufuq.android.ui.theme.UfuqCompanionTheme
import app.ufuq.android.update.UpdateUiState
import app.ufuq.core.prayer.AsrMethod
import app.ufuq.core.prayer.PrayerLocation
import app.ufuq.core.prayer.PrayerModule
import app.ufuq.core.sync.PairingPayload
import app.ufuq.core.sync.SyncAgent
import app.ufuq.core.sync.SyncEvent
import app.ufuq.core.sync.SyncReading
import app.ufuq.core.sync.SyncSnapshot
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.nio.file.Files
import java.time.Instant
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
@Config(qualifiers = "w400dp-h900dp-xhdpi")
class CompanionMergeTest {
    @get:Rule
    val compose = createComposeRule()

    @Test
    fun syncedLyricsParsesTimestampsAndTracksActiveLine() {
        val lrc = """
            [00:12.50]First line
            [00:20.00]Second line
            [00:35.250]Third line
        """.trimIndent()
        val lines = SyncedLyricsClient.parseLrc(lrc)
        assertEquals(3, lines.size)
        assertEquals(12_500L, lines[0].timestampMs)
        assertEquals("First line", lines[0].text)
        assertEquals(0, SyncedLyricsClient.activeLineIndex(lines, 15_000L))
        assertEquals(1, SyncedLyricsClient.activeLineIndex(lines, 20_000L))
        assertEquals(2, SyncedLyricsClient.activeLineIndex(lines, 40_000L))
    }

    @Test
    fun roomCompanionRepositoryPersistsTrayAndSyncEvents() = runTest {
        val db = Room.inMemoryDatabaseBuilder(
            ApplicationProvider.getApplicationContext(),
            CompanionDatabase::class.java,
        ).allowMainThreadQueries().build()
        try {
            val repo = CompanionRepository(db.dao())
            repo.addShelfItem(title = "notes.md", mimeType = "text/markdown", byteSize = 120L)
            repo.addClipboardClip("https://github.com/hystericmoon/ufuq")
            repo.addClipboardClip("fun main() { println(1) }")
            repo.saveNote(id = null, title = "Sprint", body = "Merge Android")
            repo.recordSyncEvent(
                SyncEvent(
                    seq = 1L,
                    id = "evt-1",
                    moduleId = "ai.usage",
                    title = "Claude 80%",
                    message = "Session limit reached 80%",
                    priority = "critical",
                    createdAt = Instant.parse("2026-11-29T04:00:00Z"),
                ),
            )

            val shelf = repo.shelfItems.first()
            assertEquals(1, shelf.size)
            assertEquals("notes.md", shelf.first().title)

            val clips = repo.clipboardItems.first()
            assertEquals(2, clips.size)
            assertTrue(clips.any { it.kind == "LINK" })
            assertTrue(clips.any { it.kind == "CODE" })

            val notes = repo.quickNotes.first()
            assertEquals("Sprint", notes.first().title)

            val events = repo.syncEvents.first()
            assertEquals("Claude 80%", events.first().title)
            assertTrue(events.first().isCritical)
        } finally {
            db.close()
        }
    }

    @Test
    fun settingsRepositoryPersistsThemeAsrAndAlerts() = runTest {
        val file = Files.createTempFile("ufuq-companion", ".preferences_pb").also { Files.delete(it) }.toFile()
        val repo = SettingsRepository(PreferenceDataStoreFactory.create { file })
        repo.update {
            it.copy(
                themeMode = ThemeMode.OBSIDIAN_DARK,
                colorTheme = ColorThemeOption.COBALT_BLUE,
                asrMethod = AsrMethod.HANAFI,
                prayerAlertsEnabled = false,
                agentAlertsEnabled = false,
                usageAlertsEnabled = true,
            )
        }
        val saved = repo.current()
        assertEquals(ThemeMode.OBSIDIAN_DARK, saved.themeMode)
        assertEquals(ColorThemeOption.COBALT_BLUE, saved.colorTheme)
        assertEquals(AsrMethod.HANAFI, saved.asrMethod)
        assertFalse(saved.prayerAlertsEnabled)
        assertFalse(saved.agentAlertsEnabled)
        assertTrue(saved.usageAlertsEnabled)
    }

    @Test
    fun hubAndPulseRenderLiveSyncedSnapshot() {
        val now = Instant.parse("2026-11-29T08:00:00Z")
        val prayer = PrayerModule(PrayerLocation.JAKARTA, clock = { now })
        val prayerState = assertNotNull(buildCompanionPrayerState(now, prayer, AppSettings()))

        val pairing = PairingPayload(1, "192.168.1.10", 49152, "dev-1", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "Mac mini")
        val snapshot = SyncSnapshot(
            version = 1,
            generatedAt = now,
            readings = listOf(SyncReading("acc-1", "Personal", "claude", "session5h", null, 0.72, now)),
            agents = listOf(SyncAgent("a-1", "Merge Android", "waiting", now)),
        )
        val syncUi = SyncState.Live(SyncData(snapshot, now)).toCompanionUi(pairing)

        compose.setContent {
            UfuqCompanionTheme {
                HubScreen(
                    syncState = syncUi,
                    prayerState = prayerState,
                    shelfItems = listOf(ShelfItemEntity(id = 1, title = "spec.pdf", mimeType = "application/pdf", byteSize = 2048L)),
                    clipboardItems = listOf(ClipboardEntity(id = 1, content = "ufuq", kind = "TEXT")),
                    focusTimer = FocusTimerState(),
                    telemetry = DeviceTelemetry(),
                    updateState = UpdateUiState(),
                    onOpenPairing = {},
                    onRefreshSync = {},
                    onNavigateTab = {},
                    onNavigateTrayPane = {},
                    onNavigatePulsePane = {},
                    onCaptureClipboard = {},
                    onToggleFocusTimer = {},
                    onToggleDnd = {},
                    onOpenUpdates = {},
                    onDismissUpdate = {},
                )
            }
        }

        compose.onNodeWithTag("hub_prayer_card").assertIsDisplayed()
        compose.onNodeWithText("Personal").assertIsDisplayed()
        compose.onNodeWithText("Merge Android").assertIsDisplayed()
        compose.onNodeWithText("spec.pdf").assertIsDisplayed()
    }

    @Test
    fun trayAndPrayerScreensSupportInteractions() {
        var captured = false
        val now = Instant.parse("2026-11-29T08:00:00Z")
        val prayerState = assertNotNull(
            buildCompanionPrayerState(now, PrayerModule(PrayerLocation.JAKARTA, clock = { now }), AppSettings()),
        )

        compose.setContent {
            UfuqCompanionTheme {
                TrayScreen(
                    syncState = CompanionSyncUiState.Unpaired,
                    activePaneIndex = 1,
                    onSelectPane = {},
                    shelfItems = emptyList(),
                    clipboardItems = listOf(ClipboardEntity(id = 1, content = "https://ufuq.app", kind = "LINK")),
                    notes = listOf(QuickNoteEntity(id = 1, title = "Checklist", body = "Ship v0.6.0")),
                    onStageUris = {},
                    onStageText = {},
                    onToggleShelfPin = {},
                    onDeleteShelfItem = {},
                    onClearUnpinnedShelf = {},
                    onCaptureClipboard = { captured = true },
                    onAddManualClip = {},
                    onCopyText = {},
                    onToggleClipPin = {},
                    onDeleteClip = {},
                    onClearUnpinnedClips = {},
                    onSaveNote = { _, _, _, _ -> },
                    onToggleNotePin = {},
                    onDeleteNote = {},
                )
            }
        }

        compose.onNodeWithText("https://ufuq.app").assertIsDisplayed()
        compose.onNodeWithTag("capture_clipboard_button").performClick()
        assertTrue(captured)
        assertEquals(6, prayerState.entries.size)
    }

    @Test
    fun pulseScreenRendersLyricsAndDroplets() {
        compose.setContent {
            UfuqCompanionTheme {
                PulseScreen(
                    activeSegmentIndex = 2,
                    onSelectSegment = {},
                    syncState = CompanionSyncUiState.Unpaired,
                    events = emptyList(),
                    nowPlaying = CompanionNowPlayingState(hasMediaAccess = true, isActive = false),
                    mediaPositionMs = 0L,
                    lyricsState = LyricsState.Idle,
                    telemetry = DeviceTelemetry(batteryPercent = 88, isWifiConnected = true),
                    focusTimer = FocusTimerState(),
                    ramadanMode = false,
                    onOpenPairing = {},
                    onRefreshSync = {},
                    onClearEvents = {},
                    onOpenMediaAccess = {},
                    onTogglePlayPause = {},
                    onSkipPrevious = {},
                    onSkipNext = {},
                    onSeekTo = {},
                    onExpandNowPlaying = {},
                    onToggleDnd = {},
                    onToggleMuteMedia = {},
                    onToggleFocusTimer = {},
                    onResetFocusTimer = {},
                    onCaptureClipboard = {},
                    onToggleRamadan = {},
                    onNavigateTab = {},
                )
            }
        }

        compose.onNodeWithTag("droplet_dnd").assertIsDisplayed()
        compose.onNodeWithTag("droplet_focus_timer").assertIsDisplayed()
        compose.onNodeWithText("88%").assertIsDisplayed()
    }
}
