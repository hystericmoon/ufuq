import Foundation

extension CalcMethod {
    public var displayName: String {
        switch self {
        case .kemenag: return "Kemenag RI (Indonesia)"
        case .mwl: return "Muslim World League"
        case .ummAlQura: return "Umm al-Qura (Makkah)"
        case .custom: return "Custom Angles"
        }
    }
}

extension AsrMethod {
    public var displayName: String {
        switch self {
        case .standard: return "Standard (Shafi'i / Majority)"
        case .hanafi: return "Hanafi"
        }
    }
}

/// Codable persistence wrapper for `PrayerLocation` (whose `TimeZone` is stored by identifier).
public struct PrayerLocationRecord: Codable, Equatable, Sendable {
    public var name: String
    public var latitude: Double
    public var longitude: Double
    public var timeZoneIdentifier: String
    public var elevation: Int

    public init(
        name: String,
        latitude: Double,
        longitude: Double,
        timeZoneIdentifier: String,
        elevation: Int = 0
    ) {
        self.name = name
        self.latitude = latitude
        self.longitude = longitude
        self.timeZoneIdentifier = timeZoneIdentifier
        self.elevation = elevation
    }

    public init(from location: PrayerLocation) {
        self.name = location.name
        self.latitude = location.latitude
        self.longitude = location.longitude
        self.timeZoneIdentifier = location.timeZone.identifier
        self.elevation = location.elevation
    }

    public func toLocation() -> PrayerLocation {
        PrayerLocation(
            name: name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ? "Custom" : name,
            latitude: min(90, max(-90, latitude)),
            longitude: min(180, max(-180, longitude)),
            timeZone: TimeZone(identifier: timeZoneIdentifier) ?? .current,
            elevation: max(0, elevation)
        )
    }

    public static let jakarta = PrayerLocationRecord(from: .jakarta)
}

public struct PrayerCityPreset: Identifiable, Equatable, Sendable {
    public let id: String
    public let location: PrayerLocationRecord
    public let recommendedMethod: CalcMethod

    public init(id: String, location: PrayerLocationRecord, recommendedMethod: CalcMethod) {
        self.id = id
        self.location = location
        self.recommendedMethod = recommendedMethod
    }

    public static let all: [PrayerCityPreset] = [
        PrayerCityPreset(
            id: "jakarta",
            location: PrayerLocationRecord(name: "Jakarta", latitude: -6.2088, longitude: 106.8456, timeZoneIdentifier: "Asia/Jakarta", elevation: 8),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "bandung",
            location: PrayerLocationRecord(name: "Bandung", latitude: -6.9175, longitude: 107.6191, timeZoneIdentifier: "Asia/Jakarta", elevation: 768),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "surabaya",
            location: PrayerLocationRecord(name: "Surabaya", latitude: -7.2575, longitude: 112.7521, timeZoneIdentifier: "Asia/Jakarta", elevation: 5),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "yogyakarta",
            location: PrayerLocationRecord(name: "Yogyakarta", latitude: -7.7956, longitude: 110.3695, timeZoneIdentifier: "Asia/Jakarta", elevation: 113),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "semarang",
            location: PrayerLocationRecord(name: "Semarang", latitude: -6.9667, longitude: 110.4167, timeZoneIdentifier: "Asia/Jakarta", elevation: 4),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "medan",
            location: PrayerLocationRecord(name: "Medan", latitude: 3.5952, longitude: 98.6722, timeZoneIdentifier: "Asia/Jakarta", elevation: 25),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "makassar",
            location: PrayerLocationRecord(name: "Makassar", latitude: -5.1477, longitude: 119.4327, timeZoneIdentifier: "Asia/Makassar", elevation: 5),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "denpasar",
            location: PrayerLocationRecord(name: "Denpasar", latitude: -8.6705, longitude: 115.2126, timeZoneIdentifier: "Asia/Makassar", elevation: 4),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "singapore",
            location: PrayerLocationRecord(name: "Singapore", latitude: 1.3521, longitude: 103.8198, timeZoneIdentifier: "Asia/Singapore", elevation: 15),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "kuala-lumpur",
            location: PrayerLocationRecord(name: "Kuala Lumpur", latitude: 3.1390, longitude: 101.6869, timeZoneIdentifier: "Asia/Kuala_Lumpur", elevation: 22),
            recommendedMethod: .kemenag),
        PrayerCityPreset(
            id: "makkah",
            location: PrayerLocationRecord(name: "Makkah", latitude: 21.4225, longitude: 39.8262, timeZoneIdentifier: "Asia/Riyadh", elevation: 277),
            recommendedMethod: .ummAlQura),
        PrayerCityPreset(
            id: "madinah",
            location: PrayerLocationRecord(name: "Madinah", latitude: 24.4672, longitude: 39.6112, timeZoneIdentifier: "Asia/Riyadh", elevation: 608),
            recommendedMethod: .ummAlQura),
        PrayerCityPreset(
            id: "istanbul",
            location: PrayerLocationRecord(name: "Istanbul", latitude: 41.0082, longitude: 28.9784, timeZoneIdentifier: "Europe/Istanbul", elevation: 40),
            recommendedMethod: .mwl),
        PrayerCityPreset(
            id: "cairo",
            location: PrayerLocationRecord(name: "Cairo", latitude: 30.0444, longitude: 31.2357, timeZoneIdentifier: "Africa/Cairo", elevation: 23),
            recommendedMethod: .mwl),
        PrayerCityPreset(
            id: "london",
            location: PrayerLocationRecord(name: "London", latitude: 51.5072, longitude: -0.1276, timeZoneIdentifier: "Europe/London", elevation: 11),
            recommendedMethod: .mwl),
        PrayerCityPreset(
            id: "tokyo",
            location: PrayerLocationRecord(name: "Tokyo", latitude: 35.6762, longitude: 139.6503, timeZoneIdentifier: "Asia/Tokyo", elevation: 40),
            recommendedMethod: .mwl),
        PrayerCityPreset(
            id: "sydney",
            location: PrayerLocationRecord(name: "Sydney", latitude: -33.8688, longitude: 151.2093, timeZoneIdentifier: "Australia/Sydney", elevation: 19),
            recommendedMethod: .mwl),
        PrayerCityPreset(
            id: "new-york",
            location: PrayerLocationRecord(name: "New York", latitude: 40.7128, longitude: -74.0060, timeZoneIdentifier: "America/New_York", elevation: 10),
            recommendedMethod: .mwl),
    ]

    public static func matching(_ location: PrayerLocation) -> PrayerCityPreset? {
        all.first {
            abs($0.location.latitude - location.latitude) < 0.02
                && abs($0.location.longitude - location.longitude) < 0.02
                && $0.location.timeZoneIdentifier == location.timeZone.identifier
        }
    }
}
