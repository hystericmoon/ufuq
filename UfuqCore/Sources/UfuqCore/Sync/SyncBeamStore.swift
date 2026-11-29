import Foundation

/// In-memory ring of items beamed from Mac to the paired phone (newest first, capped at `capacity`).
public actor SyncBeamStore {
    public static let defaultCapacity = 30
    public static let maxFileBytes = 20 * 1024 * 1024

    private struct Entry {
        var item: SyncBeamItem
        var fileURL: URL?
        var fileData: Data?
    }

    private let capacity: Int
    private var entries: [Entry] = []

    public init(capacity: Int = defaultCapacity) {
        self.capacity = max(1, capacity)
    }

    public func add(_ item: SyncBeamItem, fileURL: URL? = nil, fileData: Data? = nil) {
        entries.removeAll { $0.item.id == item.id }
        entries.insert(Entry(item: item, fileURL: fileURL, fileData: fileData), at: 0)
        if entries.count > capacity {
            entries.removeLast(entries.count - capacity)
        }
    }

    public func list() -> [SyncBeamItem] {
        entries.map(\.item)
    }

    public func fileData(for id: String) -> Data? {
        guard let entry = entries.first(where: { $0.item.id == id }) else { return nil }
        if let data = entry.fileData { return data }
        guard let url = entry.fileURL,
              let attrs = try? FileManager.default.attributesOfItem(atPath: url.path),
              let size = attrs[.size] as? NSNumber,
              size.intValue <= Self.maxFileBytes else {
            return nil
        }
        return try? Data(contentsOf: url)
    }

    public func remove(id: String) {
        entries.removeAll { $0.item.id == id }
    }

    public func clear() {
        entries.removeAll()
    }
}
