import CoreLocation
import Foundation
import UfuqCore

/// On-demand CoreLocation fetcher for Prayer Settings ("Use Current Location").
/// Never prompts at launch; only requests access when the user taps the button.
@MainActor
final class PrayerLocationHelper: NSObject, ObservableObject, CLLocationManagerDelegate {
    @Published var isFetching = false
    @Published var statusMessage: String?

    private let manager = CLLocationManager()
    private var completion: ((Result<PrayerLocationRecord, Error>) -> Void)?

    enum FetchError: LocalizedError {
        case denied
        case unavailable

        var errorDescription: String? {
            switch self {
            case .denied:
                return "Location permission denied. Enable Ufuq in System Settings → Privacy & Security → Location Services."
            case .unavailable:
                return "Could not determine your current location."
            }
        }
    }

    override init() {
        super.init()
        manager.delegate = self
        manager.desiredAccuracy = kCLLocationAccuracyKilometer
    }

    func fetchCurrentLocation(completion: @escaping (Result<PrayerLocationRecord, Error>) -> Void) {
        self.completion = completion
        statusMessage = nil
        let status = manager.authorizationStatus
        switch status {
        case .denied, .restricted:
            let err = FetchError.denied
            statusMessage = err.localizedDescription
            completion(.failure(err))
            self.completion = nil
        case .notDetermined:
            isFetching = true
            manager.requestWhenInUseAuthorization()
        case .authorizedAlways:
            isFetching = true
            manager.requestLocation()
        @unknown default:
            isFetching = true
            manager.requestLocation()
        }
    }

    nonisolated func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        Task { @MainActor [weak self] in
            guard let self, self.isFetching else { return }
            let status = manager.authorizationStatus
            if status == .authorizedAlways {
                manager.requestLocation()
            } else if status == .denied || status == .restricted {
                self.finish(with: .failure(FetchError.denied))
            }
        }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        guard let latest = locations.last else { return }
        Task { @MainActor [weak self] in
            guard let self, self.isFetching else { return }
            let placemark = try? await CLGeocoder().reverseGeocodeLocation(latest).first
            let city = placemark?.locality
                ?? placemark?.administrativeArea
                ?? placemark?.country
                ?? "Current Location"
            let tz = placemark?.timeZone?.identifier ?? TimeZone.current.identifier
            let record = PrayerLocationRecord(
                name: city,
                latitude: (latest.coordinate.latitude * 10_000).rounded() / 10_000,
                longitude: (latest.coordinate.longitude * 10_000).rounded() / 10_000,
                timeZoneIdentifier: tz,
                elevation: max(0, Int(latest.altitude.rounded()))
            )
            self.statusMessage = "Updated to \(record.name)"
            self.finish(with: .success(record))
        }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didFailWithError error: Error) {
        Task { @MainActor [weak self] in
            guard let self, self.isFetching else { return }
            self.statusMessage = FetchError.unavailable.localizedDescription
            self.finish(with: .failure(error))
        }
    }

    private func finish(with result: Result<PrayerLocationRecord, Error>) {
        isFetching = false
        let handler = completion
        completion = nil
        handler?(result)
    }
}
