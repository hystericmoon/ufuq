package app.ufuq.android.system

import android.app.ActivityManager
import android.app.NotificationManager
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.media.AudioManager
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.BatteryManager
import android.os.Build
import android.os.Environment
import android.os.StatFs
import android.os.SystemClock

data class DeviceTelemetry(
    val deviceName: String = "${Build.MANUFACTURER} ${Build.MODEL}",
    val androidVersion: String = "Android ${Build.VERSION.RELEASE}",
    val batteryPercent: Int = 0,
    val isCharging: Boolean = false,
    val batteryTempC: Float = 0f,
    val ramUsedGb: Float = 0f,
    val ramTotalGb: Float = 0f,
    val storageUsedGb: Float = 0f,
    val storageTotalGb: Float = 0f,
    val networkLabel: String = "Offline",
    val isWifiConnected: Boolean = false,
    val uptimeLabel: String = "0m",
    val isDndEnabled: Boolean = false,
    val hasDndPermission: Boolean = false,
    val isMediaMuted: Boolean = false,
    val mediaVolumeFraction: Float = 0.5f,
) {
    val ramFraction: Float
        get() = if (ramTotalGb > 0f) (ramUsedGb / ramTotalGb).coerceIn(0f, 1f) else 0f

    val storageFraction: Float
        get() = if (storageTotalGb > 0f) (storageUsedGb / storageTotalGb).coerceIn(0f, 1f) else 0f
}

/**
 * Reads real Android hardware, battery, memory, storage, network, audio, and DND state.
 */
object SystemMonitor {
    fun sample(context: Context): DeviceTelemetry {
        val app = context.applicationContext
        val batteryIntent = app.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val level = batteryIntent?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = batteryIntent?.getIntExtra(BatteryManager.EXTRA_SCALE, 100)?.coerceAtLeast(1) ?: 100
        val batteryPct = if (level >= 0) ((level * 100f) / scale).toInt().coerceIn(0, 100) else 0
        val status = batteryIntent?.getIntExtra(BatteryManager.EXTRA_STATUS, -1) ?: -1
        val isCharging = status == BatteryManager.BATTERY_STATUS_CHARGING ||
            status == BatteryManager.BATTERY_STATUS_FULL
        val tempTenths = batteryIntent?.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, 0) ?: 0

        val am = app.getSystemService(Context.ACTIVITY_SERVICE) as? ActivityManager
        val memInfo = ActivityManager.MemoryInfo()
        am?.getMemoryInfo(memInfo)
        val totalRamGb = memInfo.totalMem / (1024f * 1024f * 1024f)
        val usedRamGb = ((memInfo.totalMem - memInfo.availMem).coerceAtLeast(0L)) / (1024f * 1024f * 1024f)

        val stat = StatFs(Environment.getDataDirectory().path)
        val totalStorageBytes = stat.blockCountLong * stat.blockSizeLong
        val availStorageBytes = stat.availableBlocksLong * stat.blockSizeLong
        val totalStorageGb = totalStorageBytes / (1024f * 1024f * 1024f)
        val usedStorageGb = ((totalStorageBytes - availStorageBytes).coerceAtLeast(0L)) / (1024f * 1024f * 1024f)

        val cm = app.getSystemService(Context.CONNECTIVITY_SERVICE) as? ConnectivityManager
        val activeNetwork = cm?.activeNetwork
        val caps = activeNetwork?.let { cm.getNetworkCapabilities(it) }
        val isWifi = caps?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true
        val netLabel = when {
            isWifi -> "Wi-Fi LAN Ready"
            caps?.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) == true -> "Cellular (Switch to Wi-Fi for Sync)"
            caps?.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) == true -> "Ethernet LAN"
            else -> "Offline"
        }

        val nm = app.getSystemService(Context.NOTIFICATION_SERVICE) as? NotificationManager
        val hasDnd = nm?.isNotificationPolicyAccessGranted == true
        val isDndOn = hasDnd && nm?.currentInterruptionFilter != NotificationManager.INTERRUPTION_FILTER_ALL

        val audio = app.getSystemService(Context.AUDIO_SERVICE) as? AudioManager
        val maxVol = audio?.getStreamMaxVolume(AudioManager.STREAM_MUSIC)?.coerceAtLeast(1) ?: 15
        val curVol = audio?.getStreamVolume(AudioManager.STREAM_MUSIC) ?: 0

        val uptimeSec = SystemClock.elapsedRealtime() / 1000L
        val upH = uptimeSec / 3600L
        val upM = (uptimeSec % 3600L) / 60L
        val uptimeLabel = if (upH > 0) "${upH}h ${upM}m" else "${upM}m"

        val roundedRamUsed = (usedRamGb * 10f).toInt() / 10f
        val roundedStorageUsed = (usedStorageGb * 10f).toInt() / 10f

        return DeviceTelemetry(
            batteryPercent = batteryPct,
            isCharging = isCharging,
            batteryTempC = tempTenths / 10f,
            ramUsedGb = roundedRamUsed,
            ramTotalGb = totalRamGb,
            storageUsedGb = roundedStorageUsed,
            storageTotalGb = totalStorageGb,
            networkLabel = netLabel,
            isWifiConnected = isWifi,
            uptimeLabel = uptimeLabel,
            isDndEnabled = isDndOn,
            hasDndPermission = hasDnd,
            isMediaMuted = curVol == 0,
            mediaVolumeFraction = (curVol.toFloat() / maxVol.toFloat()).coerceIn(0f, 1f),
        )
    }

    fun toggleDnd(context: Context): Boolean? {
        val nm = context.getSystemService(Context.NOTIFICATION_SERVICE) as? NotificationManager ?: return null
        if (!nm.isNotificationPolicyAccessGranted) return null
        val currentlyOn = nm.currentInterruptionFilter != NotificationManager.INTERRUPTION_FILTER_ALL
        val nextFilter = if (currentlyOn) {
            NotificationManager.INTERRUPTION_FILTER_ALL
        } else {
            NotificationManager.INTERRUPTION_FILTER_PRIORITY
        }
        nm.setInterruptionFilter(nextFilter)
        return !currentlyOn
    }

    fun toggleMuteMedia(context: Context): Boolean {
        val audio = context.getSystemService(Context.AUDIO_SERVICE) as? AudioManager ?: return false
        val current = audio.getStreamVolume(AudioManager.STREAM_MUSIC)
        return if (current > 0) {
            audio.setStreamVolume(AudioManager.STREAM_MUSIC, 0, 0)
            true
        } else {
            val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC).coerceAtLeast(1)
            audio.setStreamVolume(AudioManager.STREAM_MUSIC, (max * 0.5f).toInt().coerceAtLeast(1), 0)
            false
        }
    }

    fun setMediaVolume(context: Context, fraction: Float) {
        val audio = context.getSystemService(Context.AUDIO_SERVICE) as? AudioManager ?: return
        val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC).coerceAtLeast(1)
        val target = (fraction.coerceIn(0f, 1f) * max).toInt()
        audio.setStreamVolume(AudioManager.STREAM_MUSIC, target, 0)
    }
}
