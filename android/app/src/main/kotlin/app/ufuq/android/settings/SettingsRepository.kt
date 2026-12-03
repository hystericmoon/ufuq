package app.ufuq.android.settings

import android.content.Context
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.doublePreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import app.ufuq.core.prayer.AsrMethod
import app.ufuq.core.prayer.CalcMethod
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.onEach
import kotlinx.coroutines.flow.stateIn

private val Context.settingsStore: DataStore<Preferences> by preferencesDataStore(name = "ufuq_settings")

/** Settings in a DataStore (Preferences). One instance per process, held by the app graph. */
class SettingsRepository(
    private val store: DataStore<Preferences>,
    scope: CoroutineScope = CoroutineScope(SupervisorJob() + Dispatchers.IO),
) {
    constructor(context: Context) : this(context.applicationContext.settingsStore)

    private val upstream: Flow<AppSettings> = store.data.map(::read)

    @Volatile
    private var cached: AppSettings? = null

    val settings: StateFlow<AppSettings> = upstream
        .onEach { cached = it }
        .stateIn(scope, SharingStarted.Eagerly, AppSettings())

    suspend fun current(): AppSettings = cached ?: upstream.first().also { cached = it }

    suspend fun update(transform: (AppSettings) -> AppSettings) {
        val prefs = store.edit { write(it, transform(read(it))) }
        cached = read(prefs)
    }

    private fun read(p: Preferences): AppSettings {
        val d = AppSettings()
        return AppSettings(
            cityName = p[CITY] ?: d.cityName,
            latitude = p[LAT] ?: d.latitude,
            longitude = p[LON] ?: d.longitude,
            zoneId = p[ZONE] ?: d.zoneId,
            usesDeviceLocation = p[DEVICE_LOCATION] ?: d.usesDeviceLocation,
            method = p[METHOD]?.let { name -> CalcMethod.entries.firstOrNull { it.name == name } } ?: d.method,
            asrMethod = p[ASR_METHOD]?.let { name -> AsrMethod.entries.firstOrNull { it.name == name } } ?: d.asrMethod,
            overlayEnabled = p[OVERLAY] ?: d.overlayEnabled,
            liveUpdateEnabled = p[LIVE_UPDATE] ?: d.liveUpdateEnabled,
            adhanLeadMinutes = p[LEAD] ?: d.adhanLeadMinutes,
            adhanMuted = p[MUTED] ?: d.adhanMuted,
            otherAppsEnabled = p[OTHER_APPS] ?: d.otherAppsEnabled,
            otherAppsAllowed = p[OTHER_ALLOWED] ?: d.otherAppsAllowed,
            silenceEnabled = p[SILENCE] ?: d.silenceEnabled,
            silenceMinutes = (p[SILENCE_MIN] ?: d.silenceMinutes).coerceIn(AppSettings.SILENCE_RANGE),
            followLocation = p[FOLLOW] ?: d.followLocation,
            prayerEnabled = p[PRAYER_ENABLED] ?: d.prayerEnabled,
            onboardingCompleted = p[ONBOARDING_COMPLETED] ?: d.onboardingCompleted,
            themeMode = p[THEME_MODE]?.let { name -> ThemeMode.entries.firstOrNull { it.name == name } } ?: d.themeMode,
            colorTheme = p[COLOR_THEME]?.let { name -> ColorThemeOption.entries.firstOrNull { it.name == name } } ?: d.colorTheme,
            prayerAlertsEnabled = p[PRAYER_ALERTS] ?: d.prayerAlertsEnabled,
            agentAlertsEnabled = p[AGENT_ALERTS] ?: d.agentAlertsEnabled,
            usageAlertsEnabled = p[USAGE_ALERTS] ?: d.usageAlertsEnabled,
            backgroundSyncEnabled = p[BACKGROUND_SYNC] ?: d.backgroundSyncEnabled,
        )
    }

    private fun write(p: androidx.datastore.preferences.core.MutablePreferences, s: AppSettings) {
        p[CITY] = s.cityName
        p[LAT] = s.latitude
        p[LON] = s.longitude
        p[ZONE] = s.zoneId
        p[DEVICE_LOCATION] = s.usesDeviceLocation
        p[METHOD] = s.method.name
        p[ASR_METHOD] = s.asrMethod.name
        p[OVERLAY] = s.overlayEnabled
        p[LIVE_UPDATE] = s.liveUpdateEnabled
        p[LEAD] = s.adhanLeadMinutes
        p[MUTED] = s.adhanMuted
        p[OTHER_APPS] = s.otherAppsEnabled
        p[OTHER_ALLOWED] = s.otherAppsAllowed
        p[SILENCE] = s.silenceEnabled
        p[SILENCE_MIN] = s.silenceMinutes.coerceIn(AppSettings.SILENCE_RANGE)
        p[FOLLOW] = s.followLocation
        p[PRAYER_ENABLED] = s.prayerEnabled
        p[ONBOARDING_COMPLETED] = s.onboardingCompleted
        p[THEME_MODE] = s.themeMode.name
        p[COLOR_THEME] = s.colorTheme.name
        p[PRAYER_ALERTS] = s.prayerAlertsEnabled
        p[AGENT_ALERTS] = s.agentAlertsEnabled
        p[USAGE_ALERTS] = s.usageAlertsEnabled
        p[BACKGROUND_SYNC] = s.backgroundSyncEnabled
    }

    private companion object {
        val CITY = stringPreferencesKey("city")
        val LAT = doublePreferencesKey("lat")
        val LON = doublePreferencesKey("lon")
        val ZONE = stringPreferencesKey("zone")
        val DEVICE_LOCATION = booleanPreferencesKey("device_location")
        val METHOD = stringPreferencesKey("method")
        val ASR_METHOD = stringPreferencesKey("asr_method")
        val OVERLAY = booleanPreferencesKey("overlay")
        val LIVE_UPDATE = booleanPreferencesKey("live_update")
        val LEAD = intPreferencesKey("adhan_lead")
        val MUTED = booleanPreferencesKey("adhan_muted")
        val OTHER_APPS = booleanPreferencesKey("other_apps")
        val OTHER_ALLOWED = androidx.datastore.preferences.core.stringSetPreferencesKey("other_apps_allowed")
        val SILENCE = booleanPreferencesKey("silence")
        val SILENCE_MIN = intPreferencesKey("silence_minutes")
        val FOLLOW = booleanPreferencesKey("follow_location")
        val PRAYER_ENABLED = booleanPreferencesKey("prayer_enabled")
        val ONBOARDING_COMPLETED = booleanPreferencesKey("onboarding_completed")
        val THEME_MODE = stringPreferencesKey("theme_mode")
        val COLOR_THEME = stringPreferencesKey("color_theme")
        val PRAYER_ALERTS = booleanPreferencesKey("prayer_alerts")
        val AGENT_ALERTS = booleanPreferencesKey("agent_alerts")
        val USAGE_ALERTS = booleanPreferencesKey("usage_alerts")
        val BACKGROUND_SYNC = booleanPreferencesKey("background_sync")
    }
}
