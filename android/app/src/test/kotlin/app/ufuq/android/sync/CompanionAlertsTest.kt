package app.ufuq.android.sync

import android.app.Notification
import android.content.Context
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import app.ufuq.android.island.PillMapper
import app.ufuq.android.live.LiveUpdate
import app.ufuq.android.settings.AppSettings
import app.ufuq.core.PeekEvent
import app.ufuq.core.UsageLevel
import app.ufuq.core.WingLayout
import org.junit.Test
import org.junit.runner.RunWith
import java.time.Instant
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class CompanionAlertsTest {
    private val context: Context get() = ApplicationProvider.getApplicationContext()

    @Test fun agentAndUsageAlertsRespectSettings() {
        val agentPeek = PeekEvent("a1", SyncMapper.AGENT_MODULE_ID, "Claude needs input", "Fix build", PeekEvent.Priority.CRITICAL)
        val usagePeek = PeekEvent("u1", SyncMapper.USAGE_MODULE_ID, "Claude 82%", "Approaching limit")
        val prayerPeek = PeekEvent("p1", "prayer", "Ashar", "in 10 min")

        assertTrue(CompanionAlerts.shouldNotify(agentPeek, AppSettings(agentAlertsEnabled = true)))
        assertFalse(CompanionAlerts.shouldNotify(agentPeek, AppSettings(agentAlertsEnabled = false)))
        assertTrue(CompanionAlerts.shouldNotify(usagePeek, AppSettings(usageAlertsEnabled = true)))
        assertFalse(CompanionAlerts.shouldNotify(usagePeek, AppSettings(usageAlertsEnabled = false)))
        assertFalse(CompanionAlerts.shouldNotify(prayerPeek, AppSettings(agentAlertsEnabled = true, usageAlertsEnabled = true)))
    }

    @Test fun islandFallbackUsesQuietIslandChannelAndCompanionCopy() {
        val n = LiveUpdate.fallback(context)
        assertEquals(LiveUpdate.ISLAND_CHANNEL, n.channelId)
        assertEquals("Ufuq Island is active", n.extras.getCharSequence(Notification.EXTRA_TITLE).toString())
        assertTrue(n.flags and Notification.FLAG_ONGOING_EVENT != 0)
    }

    @Test fun companionPillFallbackWorksWhenPrayerIsOff() {
        val fallback = PillMapper.companionFallback(isPaired = true, isLive = true, waitingAgents = 2)
        val pill = PillMapper.from(WingLayout(null, null, null), Instant.now(), defaultLeft = "Ufuq", fallback = fallback)
        assertEquals("Ufuq", pill?.left)
        assertEquals("2 wait", pill?.right)
        assertEquals(UsageLevel.WARNING, pill?.rightLevel)
        assertTrue(pill?.isAlert == true)
    }
}
