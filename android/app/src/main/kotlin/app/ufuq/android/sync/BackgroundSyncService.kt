package app.ufuq.android.sync

import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import app.ufuq.android.R
import app.ufuq.android.graph
import app.ufuq.android.live.LiveUpdate
import app.ufuq.android.ui.MainActivity

/**
 * Optional quiet foreground service that keeps [SyncController] connected when both the app and
 * the floating Island overlay are closed, so coding-agent and File Beam alerts arrive anytime.
 * Off by default (`backgroundSyncEnabled = false`).
 */
class BackgroundSyncService : Service() {
    private var syncHeld = false

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        LiveUpdate.ensureIslandChannel(this)
        val openIntent = PendingIntent.getActivity(
            this,
            NOTIFICATION_ID,
            Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val notification = NotificationCompat.Builder(this, LiveUpdate.ISLAND_CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setColor(ContextCompat.getColor(this, R.color.notification_accent))
            .setContentTitle("Ufuq background sync active")
            .setContentText("Listening for desktop agent & file alerts.")
            .setContentIntent(openIntent)
            .setShowWhen(false)
            .setOngoing(true)
            .setSilent(true)
            .setPriority(NotificationCompat.PRIORITY_MIN)
            .setCategory(NotificationCompat.CATEGORY_SERVICE)
            .build()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            startForeground(NOTIFICATION_ID, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(NOTIFICATION_ID, notification)
        }
        if (!syncHeld) {
            graph.sync.acquire()
            syncHeld = true
        }
        return START_STICKY
    }

    override fun onDestroy() {
        ServiceCompat.stopForeground(this, ServiceCompat.STOP_FOREGROUND_REMOVE)
        if (syncHeld) {
            graph.sync.release()
            syncHeld = false
        }
        super.onDestroy()
    }

    companion object {
        private const val NOTIFICATION_ID = 3

        fun sync(context: Context, wanted: Boolean) {
            val intent = Intent(context, BackgroundSyncService::class.java)
            if (wanted) {
                runCatching { ContextCompat.startForegroundService(context, intent) }
            } else {
                context.stopService(intent)
            }
        }
    }
}
