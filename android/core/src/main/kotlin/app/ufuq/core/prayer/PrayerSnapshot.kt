package app.ufuq.core.prayer

import java.time.DayOfWeek
import java.time.Duration
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId

data class SlotTime(val slot: PrayerTimeSlot, val time: Instant)

/** The next obligatory prayer. On Fridays Dhuhr is shown as Jumu'ah. */
data class NextPrayer(val prayer: Prayer, val time: Instant, val iqamah: Instant?) {
    /** Name to show: "Jumat" for Friday's Dhuhr, otherwise the prayer's name. */
    val displayName: String get() = prayer.displayName

    /** Time left until the prayer, never negative. */
    fun remaining(from: Instant): Duration = Duration.between(from, time).coerceAtLeast(Duration.ZERO)
}

/** What glanceable surfaces (widgets, the lock-screen notification) show at a moment. */
data class PrayerSnapshot(
    val locationName: String,
    val zone: ZoneId,
    val date: LocalDate,
    /** Today's six times, in order. */
    val today: List<SlotTime>,
    val next: NextPrayer,
) {
    /** The slot in [today] that [next] refers to, or null when the next prayer is tomorrow's Fajr. */
    val nextSlot: PrayerTimeSlot?
        get() = today.firstOrNull { it.time == next.time }?.slot
}

object PrayerSnapshots {
    private data class ScheduleKey(
        val date: LocalDate,
        val location: PrayerLocation,
        val settings: CalculationSettings,
    )

    private class CachedDay(
        val today: PrayerSchedule,
        val tomorrow: PrayerSchedule,
        val slots: List<SlotTime>,
    )

    private const val MAX_CACHE_ENTRIES = 16
    private val scheduleCache = object : LinkedHashMap<ScheduleKey, CachedDay?>(MAX_CACHE_ENTRIES, 0.75f, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<ScheduleKey, CachedDay?>?): Boolean =
            size > MAX_CACHE_ENTRIES
    }

    /**
     * Null when no location is set, or when the calculator cannot produce times for the place
     * (polar regions).
     */
    fun at(
        now: Instant,
        location: PrayerLocation?,
        settings: CalculationSettings = CalculationSettings(),
        calculator: PrayerCalculator = PrayerCalculator(),
        iqamahOffsets: Map<Prayer, Int> = emptyMap(),
    ): PrayerSnapshot? {
        location ?: return null
        val zone = location.zone
        val date = now.atZone(zone).toLocalDate()
        val key = ScheduleKey(date, location, settings)
        val cached = synchronized(scheduleCache) {
            if (scheduleCache.containsKey(key)) return@synchronized scheduleCache[key]
            val computed = computeDay(date, location, settings, calculator)
            scheduleCache[key] = computed
            computed
        } ?: return null
        val next = nextPrayer(now, listOf(cached.today, cached.tomorrow), iqamahOffsets)
        return PrayerSnapshot(
            locationName = location.name,
            zone = zone,
            date = date,
            today = cached.slots,
            next = next,
        )
    }

    private fun computeDay(
        date: LocalDate,
        location: PrayerLocation,
        settings: CalculationSettings,
        calculator: PrayerCalculator,
    ): CachedDay? = runCatching {
        val zone = location.zone
        val today = calculator.schedule(date, location.latitude, location.longitude, zone, settings, location.elevation)
        val tomorrow = calculator.schedule(date.plusDays(1), location.latitude, location.longitude, zone, settings, location.elevation)
        val slots = PrayerTimeSlot.entries.map { SlotTime(it, today.time(it)) }
        CachedDay(today, tomorrow, slots)
    }.getOrNull()

    /** The first of the five prayers strictly after [now], across the given consecutive days. */
    fun nextPrayer(now: Instant, days: List<PrayerSchedule>, iqamahOffsets: Map<Prayer, Int> = emptyMap()): NextPrayer {
        for (day in days) {
            for (prayer in FIVE_PRAYERS) {
                val time = day.time(prayer)
                if (time.isAfter(now)) {
                    val shown = if (prayer == Prayer.DHUHR && day.date.dayOfWeek == DayOfWeek.FRIDAY) Prayer.JUMUAH else prayer
                    val iqamah = iqamahOffsets[prayer]?.takeIf { it > 0 }?.let { time.plus(Duration.ofMinutes(it.toLong())) }
                    return NextPrayer(shown, time, iqamah)
                }
            }
        }
        // Callers always pass today and tomorrow, so Fajr tomorrow is always after now.
        val last = days.last()
        return NextPrayer(Prayer.FAJR, last.fajr, null)
    }

    /**
     * When the glanceable surfaces next need redrawing: the next of today's six times (the
     * highlighted slot moves), or the start of tomorrow.
     */
    fun nextRefresh(now: Instant, snapshot: PrayerSnapshot): Instant =
        snapshot.today.map { it.time }.firstOrNull { it.isAfter(now) }
            ?: snapshot.date.plusDays(1).atStartOfDay(snapshot.zone).toInstant()
}
