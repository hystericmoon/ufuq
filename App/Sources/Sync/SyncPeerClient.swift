import Foundation
import Network
import UfuqCore

enum SyncPeerResult<T: Sendable>: Sendable {
    case available(T)
    case pairAgain
    case unreachable(String)
}

protocol SyncPeerTransport: Sendable {
    func send(
        pairing: PairingPayload,
        requestData: Data,
        readTimeout: TimeInterval
    ) async throws -> HTTPResponse
}

/// Plain HTTP/1.1 over `Network.framework` TCP (`NWConnection`), avoiding ATS restrictions while
/// keeping all bodies encrypted via AES-256-GCM (`CryptoKitSealer`).
final class NetworkSyncPeerTransport: SyncPeerTransport, @unchecked Sendable {
    private let queue = DispatchQueue(label: "app.ufuq.sync.client", qos: .utility)

    func send(
        pairing: PairingPayload,
        requestData: Data,
        readTimeout: TimeInterval
    ) async throws -> HTTPResponse {
        let serviceEndpoint = NWEndpoint.service(
            name: "ufuq-\(pairing.deviceId)",
            type: SyncProtocol.bonjourType,
            domain: "local.",
            interface: nil
        )
        do {
            return try await perform(
                endpoint: serviceEndpoint,
                requestData: requestData,
                connectTimeout: 2.5,
                readTimeout: readTimeout
            )
        } catch {
            guard let port = NWEndpoint.Port(rawValue: UInt16(pairing.port)) else {
                throw error
            }
            let hostEndpoint = NWEndpoint.hostPort(
                host: NWEndpoint.Host(pairing.host),
                port: port
            )
            return try await perform(
                endpoint: hostEndpoint,
                requestData: requestData,
                connectTimeout: 5.0,
                readTimeout: readTimeout
            )
        }
    }

    private func perform(
        endpoint: NWEndpoint,
        requestData: Data,
        connectTimeout: TimeInterval,
        readTimeout: TimeInterval
    ) async throws -> HTTPResponse {
        try await withCheckedThrowingContinuation { continuation in
            let queue = self.queue
            let conn = NWConnection(to: endpoint, using: .tcp)
            let state = ConnectionAttemptState(continuation: continuation, connection: conn)

            let connectTimer = DispatchSource.makeTimerSource(queue: queue)
            connectTimer.schedule(deadline: .now() + connectTimeout)
            connectTimer.setEventHandler {
                state.failIfNotConnected(URLError(.timedOut))
            }
            connectTimer.resume()

            let readTimer = DispatchSource.makeTimerSource(queue: queue)
            readTimer.schedule(deadline: .now() + connectTimeout + readTimeout)
            readTimer.setEventHandler {
                state.finish(with: .failure(URLError(.timedOut)))
            }
            readTimer.resume()

            state.timers = [connectTimer, readTimer]

            conn.stateUpdateHandler = { connState in
                switch connState {
                case .ready:
                    state.markConnected()
                    connectTimer.cancel()
                    conn.send(content: requestData, completion: .contentProcessed { sendErr in
                        if let sendErr {
                            state.finish(with: .failure(sendErr))
                            return
                        }
                        Self.receiveLoop(conn: conn, buffer: Data(), state: state)
                    })
                case .failed(let err):
                    state.finish(with: .failure(err))
                case .cancelled:
                    state.finish(with: .failure(CancellationError()))
                default:
                    break
                }
            }
            conn.start(queue: queue)
        }
    }

    private static func receiveLoop(conn: NWConnection, buffer: Data, state: ConnectionAttemptState) {
        conn.receive(minimumIncompleteLength: 1, maximumLength: 65536) { data, _, isComplete, error in
            var next = buffer
            if let data { next.append(data) }
            switch HTTPResponseParser.parse(next, streamClosed: isComplete || error != nil) {
            case .response(let response):
                state.finish(with: .success(response))
            case .invalid:
                state.finish(with: .failure(URLError(.badServerResponse)))
            case .incomplete:
                if let error {
                    state.finish(with: .failure(error))
                } else if isComplete {
                    state.finish(with: .failure(URLError(.cannotParseResponse)))
                } else {
                    receiveLoop(conn: conn, buffer: next, state: state)
                }
            }
        }
    }
}

private final class ConnectionAttemptState: @unchecked Sendable {
    private let lock = NSLock()
    private var continuation: CheckedContinuation<HTTPResponse, Error>?
    private let connection: NWConnection
    private var isConnected = false
    var timers: [DispatchSourceTimer] = []

    init(continuation: CheckedContinuation<HTTPResponse, Error>, connection: NWConnection) {
        self.continuation = continuation
        self.connection = connection
    }

    func markConnected() {
        lock.lock()
        isConnected = true
        lock.unlock()
    }

    func failIfNotConnected(_ error: Error) {
        lock.lock()
        let shouldFail = !isConnected
        lock.unlock()
        if shouldFail { finish(with: .failure(error)) }
    }

    func finish(with result: Result<HTTPResponse, Error>) {
        lock.lock()
        let cont = continuation
        continuation = nil
        let activeTimers = timers
        timers = []
        lock.unlock()

        guard let cont else { return }
        for t in activeTimers { t.cancel() }
        connection.cancel()
        cont.resume(with: result)
    }
}

/// Encrypted LAN client talking to another Ufuq desktop (`ufuq-sync-v1`).
final class SyncPeerClient: @unchecked Sendable {
    let pairing: PairingPayload
    private let sealer: CryptoKitSealer
    private let clientName: String?
    private let transport: SyncPeerTransport
    private let clock: @Sendable () -> Date

    init?(
        pairing: PairingPayload,
        clientName: String?,
        transport: SyncPeerTransport = NetworkSyncPeerTransport(),
        clock: @escaping @Sendable () -> Date = { Date() }
    ) {
        guard let keyData = pairing.keyData,
              let sealer = try? CryptoKitSealer(keyData: keyData) else {
            return nil
        }
        self.pairing = pairing
        self.sealer = sealer
        self.clientName = Self.sanitizeClientName(clientName)
        self.transport = transport
        self.clock = clock
    }

    func snapshot() async -> SyncPeerResult<SyncSnapshot> {
        await request(method: "GET", target: "/v1/snapshot", body: nil, timeout: 10) { data in
            let snap = try SyncCoding.decode(SyncSnapshot.self, from: data)
            return (snap, snap.version, snap.generatedAt)
        }
    }

    func events(since seq: Int) async -> SyncPeerResult<SyncEventBatch> {
        await request(method: "GET", target: "/v1/events?since=\(seq)", body: nil, timeout: 35) { data in
            let batch = try SyncCoding.decode(SyncEventBatch.self, from: data)
            return (batch, batch.version, batch.generatedAt)
        }
    }

    func beamItems() async -> SyncPeerResult<SyncBeamList> {
        await request(method: "GET", target: "/v1/beam", body: nil, timeout: 10) { data in
            let list = try SyncCoding.decode(SyncBeamList.self, from: data)
            return (list, list.version, list.generatedAt)
        }
    }

    func beamFile(id: String) async -> SyncPeerResult<Data> {
        let encoded = id.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? id
        let now = clock()
        let response: HTTPResponse
        do {
            let wire = try buildWireRequest(method: "GET", target: "/v1/beam/file?id=\(encoded)", body: nil, now: now)
            response = try await transport.send(pairing: pairing, requestData: wire, readTimeout: 60)
        } catch {
            return .unreachable("Computer not reachable")
        }
        if response.status == 401 { return .pairAgain }
        guard response.status == 200 else { return .unreachable("HTTP \(response.status)") }
        guard let plain = try? sealer.open(response.body) else { return .pairAgain }
        return .available(plain)
    }

    func sendBeam(_ payload: SyncBeamPayload) async -> SyncPeerResult<SyncBeamAck> {
        guard let plain = try? SyncCoding.encode(payload) else {
            return .unreachable("Could not encode beam")
        }
        return await request(method: "POST", target: "/v1/beam", body: plain, timeout: 60) { data in
            let ack = try SyncCoding.decode(SyncBeamAck.self, from: data)
            return (ack, ack.version, ack.generatedAt)
        }
    }

    func registerPeer(_ myPayload: PairingPayload) async -> SyncPeerResult<SyncPeerAck> {
        let req = SyncPeerRequest(createdAt: clock(), payload: myPayload)
        guard let plain = try? SyncCoding.encode(req) else {
            return .unreachable("Could not encode pairing")
        }
        return await request(method: "POST", target: "/v1/peer", body: plain, timeout: 10) { data in
            let ack = try SyncCoding.decode(SyncPeerAck.self, from: data)
            return (ack, ack.version, ack.generatedAt)
        }
    }

    private func request<T>(
        method: String,
        target: String,
        body: Data?,
        timeout: TimeInterval,
        decode: (Data) throws -> (T, Int, Date)
    ) async -> SyncPeerResult<T> {
        let now = clock()
        let response: HTTPResponse
        do {
            let sealedBody = try body.map { try sealer.seal($0) }
            let wire = try buildWireRequest(method: method, target: target, body: sealedBody, now: now)
            response = try await transport.send(pairing: pairing, requestData: wire, readTimeout: timeout)
        } catch {
            return .unreachable("Computer not reachable")
        }

        if response.status == 401 { return .pairAgain }
        guard response.status == 200 else { return .unreachable("HTTP \(response.status)") }
        guard let plain = try? sealer.open(response.body) else { return .pairAgain }
        guard let (value, version, generatedAt) = try? decode(plain) else {
            return .unreachable("Unexpected reply")
        }
        guard version <= SyncProtocol.version else {
            return .unreachable("Update Ufuq on this Mac")
        }
        guard abs(clock().timeIntervalSince(generatedAt)) <= SyncProtocol.maxClockSkew else {
            return .unreachable("Clocks differ by more than 5 minutes")
        }
        return .available(value)
    }

    private func buildWireRequest(method: String, target: String, body: Data?, now: Date) throws -> Data {
        var headers: [String: String] = [
            SyncProtocol.authHeader: try SyncAuth.token(sealer: sealer, now: now)
        ]
        if let clientName {
            headers[SyncProtocol.clientHeader] = clientName
        }
        return HTTPResponseParser.serializeRequest(
            method: method,
            target: target,
            host: "\(pairing.host):\(pairing.port)",
            headers: headers,
            body: body
        )
    }

    private static func sanitizeClientName(_ raw: String?) -> String? {
        guard let raw else { return nil }
        let cleaned = String(raw.unicodeScalars.filter { !CharacterSet.controlCharacters.contains($0) && $0.value <= 0x7E })
            .trimmingCharacters(in: .whitespacesAndNewlines)
        guard !cleaned.isEmpty else { return nil }
        return String(cleaned.prefix(SyncProtocol.maxClientNameLength))
    }
}
