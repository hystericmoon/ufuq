package app.ufuq.android

import android.app.Application
import app.ufuq.android.island.IslandService
import app.ufuq.android.sync.BackgroundSyncService
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.launch

class UfuqApp : Application() {
    val graph: AppGraph by lazy { AppGraph(this) }
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    override fun onCreate() {
        super.onCreate()
        graph.bindOtherApps(scope)
        // Keep prayer module, optional Live Update, Island overlay, and opt-in background sync in step.
        scope.launch {
            combine(graph.settings.settings, graph.pairings.pairing) { s, pairing -> s to (pairing != null) }
                .distinctUntilChanged()
                .collect { (s, isPaired) ->
                    graph.apply(s)
                    graph.liveUpdate.refresh(s)
                    IslandService.sync(this@UfuqApp, s.overlayEnabled)
                    BackgroundSyncService.sync(this@UfuqApp, s.backgroundSyncEnabled && !s.overlayEnabled && isPaired)
                }
        }
    }
}

val android.content.Context.graph: AppGraph get() = (applicationContext as UfuqApp).graph
