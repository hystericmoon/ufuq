import Foundation
import UfuqCore

/// Persists linked peer computers (`~/Library/Application Support/Ufuq/sync-peers.json`, mode 0600)
/// so their pairing keys stay out of `UserDefaults`.
struct SyncPeerStore {
    static let fileName = "sync-peers.json"

    static let standard = SyncPeerStore(directory: SyncKeyStore.defaultDirectory)

    let directory: URL

    init(directory: URL) {
        self.directory = directory
    }

    var fileURL: URL { directory.appendingPathComponent(Self.fileName) }

    func loadPeers() -> [PairingPayload] {
        guard let data = try? Data(contentsOf: fileURL),
              let decoded = try? SyncCoding.decode([PairingPayload].self, from: data) else {
            return []
        }
        return decoded.compactMap { try? $0.validated() }
    }

    @discardableResult
    func savePeers(_ peers: [PairingPayload]) -> Bool {
        let fm = FileManager.default
        do {
            try fm.createDirectory(at: directory, withIntermediateDirectories: true,
                                   attributes: [.posixPermissions: 0o700])
            let data = try SyncCoding.encode(peers)
            try data.write(to: fileURL, options: .atomic)
            try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: fileURL.path)
            return true
        } catch {
            NSLog("Ufuq sync: could not save linked computers: \(error)")
            return false
        }
    }

    @discardableResult
    func upsert(_ payload: PairingPayload) -> [PairingPayload] {
        var peers = loadPeers().filter { $0.deviceId != payload.deviceId }
        peers.append(payload)
        savePeers(peers)
        return peers
    }

    @discardableResult
    func remove(deviceId: String) -> [PairingPayload] {
        let peers = loadPeers().filter { $0.deviceId != deviceId }
        savePeers(peers)
        return peers
    }
}
