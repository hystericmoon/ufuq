package app.ufuq.android.sync

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import app.ufuq.android.R
import app.ufuq.android.settings.AppSettings
import app.ufuq.android.ui.MainActivity
import app.ufuq.core.PeekEvent

/**
 * Event-driven companion alerts: posts dismissible Android notifications only when something
 * actionable happens on the paired desktop (coding agent needs input/finished, or AI quota hits a
 * threshold), rather than keeping an always-on notification in the shade.
 */
object CompanionAlerts {
    const val CHANNEL = "companion_alerts"

    fun ensureChannel(context: Context) {
        val nm = context.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(
            NotificationChannel(
                CHANNEL,
                context.getString(R.string.channel_companion_alerts),
                NotificationManager.IMPORTANCE_DEFAULT,
            ).apply {
                description = context.getString(R.string.channel_companion_alerts_description)
            },
        )
    }

    fun shouldNotify(event: PeekEvent, settings: AppSettings): Boolean = when (event.moduleId) {
        SyncMapper.AGENT_MODULE_ID -> settings.agentAlertsEnabled
        SyncMapper.USAGE_MODULE_ID -> settings.usageAlertsEnabled
        else -> false
    }

    fun postIfEnabled(context: Context, event: PeekEvent, settings: AppSettings) {
        if (!shouldNotify(event, settings)) return
        val nm = NotificationManagerCompat.from(context)
        if (!nm.areNotificationsEnabled()) return
        ensureChannel(context)
        val openIntent = PendingIntent.getActivity(
            context,
            event.id.hashCode(),
            Intent(context, MainActivity::class.java)
                .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val critical = event.priority == PeekEvent.Priority.CRITICAL
        val notification = NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setColor(ContextCompat.getColor(context, R.color.notification_accent))
            .setContentTitle(event.title)
            .setContentText(event.message)
            .setContentIntent(openIntent)
            .setAutoCancel(true)
            .setOnlyAlertOnce(true)
            .setSilent(!critical)
            .setPriority(if (critical) NotificationCompat.PRIORITY_HIGH else NotificationCompat.PRIORITY_DEFAULT)
            .setCategory(NotificationCompat.CATEGORY_STATUS)
            .build()
        try {
            nm.notify(event.id, event.id.hashCode(), notification)
        } catch (_: SecurityException) {
            // Permission revoked between check and notify.
        }
    }

    fun postBeamReceived(
        context: Context,
        title: String,
        kind: String,
        id: String,
        sourceName: String = "Desktop",
    ) {
        if (kind != "file" && kind != "link") return
        val nm = NotificationManagerCompat.from(context)
        if (!nm.areNotificationsEnabled()) return
        ensureChannel(context)
        val openTrayIntent = PendingIntent.getActivity(
            context,
            "beam-$id".hashCode(),
            Intent(context, MainActivity::class.java)
                .putExtra(MainActivity.EXTRA_OPEN_TRAY, true)
                .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val kindLabel = if (kind == "link") "link" else "file"
        val notification = NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setColor(ContextCompat.getColor(context, R.color.notification_accent))
            .setContentTitle("Received $kindLabel from $sourceName")
            .setContentText(title)
            .setContentIntent(openTrayIntent)
            .setAutoCancel(true)
            .setOnlyAlertOnce(true)
            .setPriority(NotificationCompat.PRIORITY_DEFAULT)
            .setCategory(NotificationCompat.CATEGORY_STATUS)
            .build()
        try {
            nm.notify("beam-$id", "beam-$id".hashCode(), notification)
        } catch (_: SecurityException) {
            // Permission revoked between check and notify.
        }
    }
}
