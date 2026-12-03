import Foundation
import UfuqCore

enum DownloadsMonitor {
    private static let scanQueue = DispatchQueue(label: "app.ufuq.downloads.scan", qos: .utility)
    private static let lock = NSLock()
    private static var inFlight = false
    private static var cached: [ActiveDownload]? = nil
    private static var lastDirMtime: Date? = nil
    private static var hasActivePartials = false

    static func scan(directory: URL? = nil) -> [ActiveDownload] {
        if let directory {
            return scanSync(directory: directory) ?? []
        }
        return scanIfReady() ?? []
    }

    static func scanIfReady() -> [ActiveDownload]? {
        guard let dir = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first else {
            return nil
        }

        lock.lock()
        let shouldStart = !inFlight
        if shouldStart { inFlight = true }
        let snapshot = cached
        lock.unlock()

        if shouldStart {
            scanQueue.async {
                let dirMtime = (try? FileManager.default.attributesOfItem(atPath: dir.path))?[.modificationDate] as? Date
                lock.lock()
                let canSkip = cached != nil && !hasActivePartials && dirMtime != nil && dirMtime == lastDirMtime
                lock.unlock()

                if canSkip {
                    lock.lock()
                    inFlight = false
                    lock.unlock()
                    return
                }

                let items = scanSync(directory: dir)
                lock.lock()
                if let items {
                    cached = items
                    lastDirMtime = dirMtime
                    hasActivePartials = items.contains(where: \.isInProgress)
                }
                inFlight = false
                lock.unlock()
            }
        }
        return snapshot
    }

    private static func scanSync(directory dir: URL) -> [ActiveDownload]? {
        let keys: [URLResourceKey] = [.isRegularFileKey, .fileSizeKey, .contentModificationDateKey]
        guard let urls = try? FileManager.default.contentsOfDirectory(
            at: dir,
            includingPropertiesForKeys: keys,
            options: [.skipsHiddenFiles, .skipsPackageDescendants]
        ) else {
            return nil
        }

        var items: [ActiveDownload] = []
        for url in urls {
            guard let values = try? url.resourceValues(forKeys: Set(keys)),
                  values.isRegularFile == true else { continue }
            let name = url.lastPathComponent
            let partial = DownloadsModule.isPartialFile(name)
            items.append(ActiveDownload(
                path: url.path,
                fileName: partial ? DownloadsModule.displayName(for: name) : name,
                byteCount: Int64(values.fileSize ?? 0),
                modifiedAt: values.contentModificationDate ?? Date(),
                isInProgress: partial
            ))
        }
        return items
    }
}
