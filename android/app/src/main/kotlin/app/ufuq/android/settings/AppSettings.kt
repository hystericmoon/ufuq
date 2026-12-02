package app.ufuq.android.settings

import app.ufuq.core.prayer.AsrMethod
import app.ufuq.core.prayer.CalcMethod
import app.ufuq.core.prayer.CalculationSettings
import app.ufuq.core.prayer.PrayerLocation
import java.time.ZoneId

enum class ThemeMode(val label: String) {
    DYNAMIC("System"),
    OBSIDIAN_DARK("Dark"),
    LIGHT_STUDIO("Light"),
}

enum class ColorThemeOption(val label: String) {
    BASELINE_INDIGO("M3 Baseline"),
    COBALT_BLUE("Ocean Blue"),
    SLATE_NEUTRAL("Graphite"),
    WARM_AMBER("Sandstone"),
    ROSE_QUARTZ("Rose"),
    DYNAMIC("Wallpaper"),
}

/** Everything the user can change. Defaults: Jakarta, Kemenag, Live Update on, island off. */
data class AppSettings(
    val cityName: String = Cities.DEFAULT.name,
    val latitude: Double = Cities.DEFAULT.latitude,
    val longitude: Double = Cities.DEFAULT.longitude,
    val zoneId: String = Cities.DEFAULT.zone.id,
    /** True when the place came from "Use my location" rather than the city list. */
    val usesDeviceLocation: Boolean = false,
    val method: CalcMethod = CalcMethod.KEMENAG,
    val asrMethod: AsrMethod = AsrMethod.STANDARD,
    /** The island overlay is OFF by default; it needs the "display over other apps" permission. */
    val overlayEnabled: Boolean = false,
    /** Prayer Live Update chip is off by default; notifications are event-driven. */
    val liveUpdateEnabled: Boolean = false,
    val adhanLeadMinutes: Int = DEFAULT_LEAD_MINUTES,
    /** The island's mute-adhan button. */
    val adhanMuted: Boolean = false,
    /** Beta: other apps' ongoing notifications in the island. Off by default. */
    val otherAppsEnabled: Boolean = false,
    /** Package names the user allowed; the only thing of this feature that is stored. */
    val otherAppsAllowed: Set<String> = emptySet(),
    /** Prayer silence (Do Not Disturb after the adhan). Off by default; needs Do Not Disturb access. */
    val silenceEnabled: Boolean = false,
    val silenceMinutes: Int = DEFAULT_SILENCE_MINUTES,
    /** Travel mode: the city, coordinates and time zone follow the phone. */
    val followLocation: Boolean = false,
    /** Prayer times are optional and off by default for all users. */
    val prayerEnabled: Boolean = false,
    val onboardingCompleted: Boolean = false,
    /** Companion Material 3 theme preferences. */
    val themeMode: ThemeMode = ThemeMode.DYNAMIC,
    val colorTheme: ColorThemeOption = ColorThemeOption.DYNAMIC,
    val prayerAlertsEnabled: Boolean = true,
    val agentAlertsEnabled: Boolean = true,
    val usageAlertsEnabled: Boolean = true,
    /** Opt-in: keep LAN sync alive in background when both app and Island are closed. */
    val backgroundSyncEnabled: Boolean = false,
) {
    val location: PrayerLocation
        get() = PrayerLocation(placeName, latitude, longitude, runCatching { ZoneId.of(zoneId) }.getOrDefault(ZoneId.systemDefault()))

    /**
     * The name shown with the times. A device location names its nearest listed city ("Near
     * Jakarta" beyond 10 km, so it never looks like the city's own times), offline; [cityName]
     * ("My location") only when no listed city is within 50 km.
     */
    val placeName: String
        get() = if (usesDeviceLocation) app.ufuq.android.travel.TravelLogic.placeName(latitude, longitude, Cities.ALL, cityName) else cityName

    val calculation: CalculationSettings get() = CalculationSettings(method = method, asr = asrMethod)

    companion object {
        const val DEFAULT_LEAD_MINUTES = 10
        val LEAD_CHOICES = listOf(5, 10, 15, 20)
        const val DEFAULT_SILENCE_MINUTES = 15
        val SILENCE_RANGE = 5..45
        val SILENCE_CHOICES = listOf(5, 10, 15, 20, 30, 45)
        val METHODS = listOf(CalcMethod.KEMENAG, CalcMethod.MWL, CalcMethod.UMM_AL_QURA)
    }
}

/** The manual city list. Jakarta first and the default. */
object Cities {
    val DEFAULT = PrayerLocation.JAKARTA

    val ALL: List<PrayerLocation> = listOf(
        PrayerLocation.JAKARTA,
        PrayerLocation("Bandung", -6.9175, 107.6191, ZoneId.of("Asia/Jakarta"), elevation = 768),
        PrayerLocation("Surabaya", -7.2575, 112.7521, ZoneId.of("Asia/Jakarta")),
        PrayerLocation("Yogyakarta", -7.7956, 110.3695, ZoneId.of("Asia/Jakarta")),
        PrayerLocation("Medan", 3.5952, 98.6722, ZoneId.of("Asia/Jakarta")),
        PrayerLocation("Makassar", -5.1477, 119.4327, ZoneId.of("Asia/Makassar")),
        PrayerLocation("Denpasar", -8.6705, 115.2126, ZoneId.of("Asia/Makassar")),
        PrayerLocation("Jayapura", -2.5337, 140.7181, ZoneId.of("Asia/Jayapura")),
        PrayerLocation("Kuala Lumpur", 3.1390, 101.6869, ZoneId.of("Asia/Kuala_Lumpur")),
        PrayerLocation("Singapore", 1.3521, 103.8198, ZoneId.of("Asia/Singapore")),
        PrayerLocation("Makkah", 21.4225, 39.8262, ZoneId.of("Asia/Riyadh")),
        PrayerLocation("Madinah", 24.4672, 39.6111, ZoneId.of("Asia/Riyadh")),
    )

    fun byName(name: String): PrayerLocation? = ALL.firstOrNull { it.name == name }
}
