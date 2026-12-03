package app.ufuq.android

import android.app.Application
import app.ufuq.android.island.IslandService
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.sync.BackgroundSyncService
import app.ufuq.core.prayer.AsrMethod
import app.ufuq.core.prayer.CalcMethod
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.launch

class UfuqApp : Application() {
    val graph: AppGraph by lazy { AppGraph(this) }
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    override fun onCreate() {
        super.onCreate()
        graph.bindOtherApps(scope)
        // Keep prayer module, optional Live Update, Island overlay, and opt-in background sync in step.
        scope.launch {
            var lastPrayerKey: PrayerRefreshKey? = null
            var lastOverlayEnabled: Boolean? = null
            var lastBackgroundSync: Boolean? = null

            combine(graph.settings.settings, graph.pairings.pairing) { s, pairing ->
                val isPaired = pairing != null
                SyncProjection(
                    settings = s,
                    prayerKey = PrayerRefreshKey(
                        prayerEnabled = s.prayerEnabled,
                        cityName = s.cityName,
                        latitude = s.latitude,
                        longitude = s.longitude,
                        zoneId = s.zoneId,
                        usesDeviceLocation = s.usesDeviceLocation,
                        method = s.method,
                        asrMethod = s.asrMethod,
                        adhanLeadMinutes = s.adhanLeadMinutes,
                        liveUpdateEnabled = s.liveUpdateEnabled,
                        silenceEnabled = s.silenceEnabled,
                        silenceMinutes = s.silenceMinutes,
                        followLocation = s.followLocation,
                    ),
                    overlayEnabled = s.overlayEnabled,
                    backgroundSyncActive = s.backgroundSyncEnabled && !s.overlayEnabled && isPaired,
                )
            }
                .distinctUntilChangedBy { Triple(it.prayerKey, it.overlayEnabled, it.backgroundSyncActive) }
                .collect { proj ->
                    if (proj.prayerKey != lastPrayerKey) {
                        lastPrayerKey = proj.prayerKey
                        graph.apply(proj.settings)
                        graph.liveUpdate.refresh(proj.settings)
                    }
                    if (proj.overlayEnabled != lastOverlayEnabled) {
                        lastOverlayEnabled = proj.overlayEnabled
                        IslandService.sync(this@UfuqApp, proj.overlayEnabled)
                    }
                    if (proj.backgroundSyncActive != lastBackgroundSync) {
                        lastBackgroundSync = proj.backgroundSyncActive
                        BackgroundSyncService.sync(this@UfuqApp, proj.backgroundSyncActive)
                    }
                }
        }
    }

    private data class PrayerRefreshKey(
        val prayerEnabled: Boolean,
        val cityName: String,
        val latitude: Double,
        val longitude: Double,
        val zoneId: String,
        val usesDeviceLocation: Boolean,
        val method: CalcMethod,
        val asrMethod: AsrMethod,
        val adhanLeadMinutes: Int,
        val liveUpdateEnabled: Boolean,
        val silenceEnabled: Boolean,
        val silenceMinutes: Int,
        val followLocation: Boolean,
    )

    private data class SyncProjection(
        val settings: AppSettings,
        val prayerKey: PrayerRefreshKey,
        val overlayEnabled: Boolean,
        val backgroundSyncActive: Boolean,
    )
}

val android.content.Context.graph: AppGraph get() = (applicationContext as UfuqApp).graph
