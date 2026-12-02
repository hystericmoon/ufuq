package app.ufuq.android.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.widget.RemoteViews
import app.ufuq.android.R
import app.ufuq.android.UfuqApp
import app.ufuq.android.sync.SyncState
import app.ufuq.android.ui.MainActivity
import java.time.Duration
import java.time.Instant
import java.time.format.DateTimeFormatter
import kotlin.math.roundToInt

/** Home Screen widget showing the next prayer countdown and paired Mac AI usage. */
class UfuqWidgetProvider : AppWidgetProvider() {
    override fun onUpdate(
        context: Context,
        appWidgetManager: AppWidgetManager,
        appWidgetIds: IntArray,
    ) {
        val app = context.applicationContext as? UfuqApp
        val graph = app?.graph
        val now = Instant.now()
        val snap = graph?.prayer?.snapshot(now)

        val prayerTitle = snap?.next?.displayName ?: context.getString(R.string.app_name)
        val prayerDetail = if (snap != null) {
            val timeText = TIME_FORMAT.format(snap.next.time.atZone(snap.zone))
            val mins = Duration.between(now, snap.next.time).toMinutes().coerceAtLeast(0)
            val countdown = if (mins >= 60) "${mins / 60}h ${mins % 60}m" else "${mins}m"
            "$timeText · in $countdown"
        } else {
            context.getString(R.string.tile_no_location)
        }

        val aiText = when (val state = graph?.sync?.state?.value) {
            is SyncState.Live -> {
                val maxPct = state.data.snapshot.readings.maxOfOrNull { (it.fraction * 100).roundToInt() }
                if (maxPct != null) "AI $maxPct%" else "Desktop Live"
            }
            is SyncState.Unpaired, null -> "Unpaired"
            else -> "Desktop Offline"
        }

        val launchIntent = Intent(context, MainActivity::class.java)
        val pendingIntent = PendingIntent.getActivity(
            context,
            0,
            launchIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

        appWidgetIds.forEach { widgetId ->
            val views = RemoteViews(context.packageName, R.layout.widget_ufuq).apply {
                setTextViewText(R.id.widget_prayer_name, prayerTitle)
                setTextViewText(R.id.widget_prayer_detail, prayerDetail)
                setTextViewText(R.id.widget_ai, aiText)
                setOnClickPendingIntent(R.id.widget_root, pendingIntent)
            }
            appWidgetManager.updateAppWidget(widgetId, views)
        }
    }

    private companion object {
        val TIME_FORMAT: DateTimeFormatter = DateTimeFormatter.ofPattern("HH:mm")
    }
}
