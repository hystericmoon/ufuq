import Foundation

/// Recent peek events with increasing sequence numbers, for `GET /v1/events` long-polls.
public actor SyncEventLog {
    private struct Waiter {
        var since: Int
        var continuation: CheckedContinuation<[SyncEvent], Never>
    }

    private var events: [SyncEvent] = []
    private var nextSeq = 1
    private let capacity: Int
    private var waiters: [UUID: Waiter] = [:]

    public init(capacity: Int = 200, pollInterval: Duration = .milliseconds(200)) {
        self.capacity = capacity
    }

    public var latestSeq: Int { nextSeq - 1 }

    @discardableResult
    public func append(id: String, moduleId: String, title: String, message: String,
                       priority: SyncEventPriority, at date: Date) -> SyncEvent {
        let event = SyncEvent(seq: nextSeq, id: id, moduleId: moduleId, title: title, message: message,
                              priority: priority, createdAt: date)
        nextSeq += 1
        events.append(event)
        if events.count > capacity { events.removeFirst(events.count - capacity) }

        let readyIDs = waiters.compactMap { id, waiter in
            event.seq > waiter.since ? id : nil
        }
        for waiterID in readyIDs {
            finishWaiter(id: waiterID)
        }
        return event
    }

    @discardableResult
    public func append(_ peek: PeekEvent, at date: Date) -> SyncEvent {
        append(id: peek.id, moduleId: peek.moduleID, title: peek.title, message: peek.message,
               priority: peek.priority == .critical ? .critical : .normal, at: date)
    }

    public func events(since seq: Int) -> [SyncEvent] {
        events.filter { $0.seq > seq }
    }

    /// Returns as soon as an event newer than `seq` exists, or an empty list after `timeout` seconds.
    public func wait(since seq: Int, timeout: TimeInterval) async -> [SyncEvent] {
        let immediate = events(since: seq)
        if !immediate.isEmpty || timeout <= 0 || Task.isCancelled { return immediate }

        let id = UUID()
        let timeoutTask = Task { [weak self] in
            let ns = UInt64(max(0, timeout) * 1_000_000_000)
            try? await Task.sleep(nanoseconds: ns)
            await self?.finishWaiter(id: id)
        }
        defer { timeoutTask.cancel() }

        return await withTaskCancellationHandler {
            await withCheckedContinuation { continuation in
                let current = events(since: seq)
                if !current.isEmpty || Task.isCancelled {
                    continuation.resume(returning: current)
                    return
                }
                waiters[id] = Waiter(since: seq, continuation: continuation)
            }
        } onCancel: {
            Task { await self.finishWaiter(id: id) }
        }
    }

    private func finishWaiter(id: UUID) {
        guard let waiter = waiters.removeValue(forKey: id) else { return }
        waiter.continuation.resume(returning: events(since: waiter.since))
    }
}
