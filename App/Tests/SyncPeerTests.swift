import XCTest
@testable import Ufuq
import UfuqCore

private final class MockPeerTransport: SyncPeerTransport, @unchecked Sendable {
    private let lock = NSLock()
    var handler: ((PairingPayload, Data) async throws -> HTTPResponse)?
    private(set) var requests: [HTTPRequest] = []

    func send(pairing: PairingPayload, requestData: Data, readTimeout: TimeInterval) async throws -> HTTPResponse {
        if case .request(let req) = HTTPRequestParser.parse(requestData) {
            lock.lock()
            requests.append(req)
            lock.unlock()
        }
        guard let handler else {
            return HTTPResponse(status: 500)
        }
        return try await handler(pairing, requestData)
    }
}

final class SyncPeerTests: XCTestCase {
    func testPeerStoreRoundTripAndRemove() throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("ufuq-peer-store-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }

        let store = SyncPeerStore(directory: dir)
        XCTAssertEqual(store.loadPeers(), [])

        let p1 = PairingPayload(host: "pc-1.local", port: 50001, deviceId: "win-1", keyData: Data(0..<32), name: "Windows PC")
        let p2 = PairingPayload(host: "mac-2.local", port: 50002, deviceId: "mac-2", keyData: Data(repeating: 7, count: 32), name: "Studio Mac")
        _ = store.upsert(p1)
        _ = store.upsert(p2)
        XCTAssertEqual(store.loadPeers().map(\.deviceId), ["win-1", "mac-2"])

        _ = store.remove(deviceId: "win-1")
        XCTAssertEqual(store.loadPeers(), [p2])
    }

    @MainActor
    func testLinkComputerMutualRegistrationAndEnvironmentSeparation() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("ufuq-peer-mgr-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }

        let store = SyncPeerStore(directory: dir)
        let remoteKey = Data(0..<32)
        let remoteSealer = try CryptoKitSealer(keyData: remoteKey)
        let remotePayload = PairingPayload(host: "192.168.1.50", port: 55111, deviceId: "win-pc", keyData: remoteKey, name: "Windows PC")
        let localPayload = PairingPayload(host: "mac.local", port: 55112, deviceId: "mac-1", keyData: Data(repeating: 9, count: 32), name: "Mac mini")

        let now = Date()
        let router = SyncRouter(
            sealer: remoteSealer,
            log: SyncEventLog(),
            content: {
                SyncSnapshotContent(
                    readings: [
                        SyncReading(accountId: "claude-win", accountName: "Claude PC", provider: .claude,
                                    kind: "session5h", fraction: 0.42, capturedAt: now),
                    ],
                    agents: [
                        SyncAgent(id: "a-win", title: "Fix build", state: .waiting, updatedAt: now, projectName: "Ufuq")
                    ]
                )
            },
            now: { now },
            onPeerReceived: { payload in
                SyncPeerAck(accepted: payload.deviceId == "mac-1", deviceId: "win-pc", generatedAt: now, name: "Windows PC")
            }
        )

        let transport = MockPeerTransport()
        transport.handler = { _, wire in
            guard case .request(let req) = HTTPRequestParser.parse(wire) else {
                return HTTPResponse(status: 400)
            }
            return await router.handle(req)
        }

        let manager = SyncPeerManager(store: store, clientName: "Mac mini", transport: transport)
        let result = await manager.linkComputer(
            rawText: try remotePayload.link(),
            selfDeviceId: "mac-1",
            localPairing: { localPayload }
        )
        let linked = try result.get()
        XCTAssertEqual(linked.deviceId, "win-pc")
        XCTAssertEqual(manager.peers.count, 1)
        XCTAssertEqual(manager.livePeers.first?.displayName, "Windows PC")
        XCTAssertTrue(transport.requests.contains(where: { $0.path == "/v1/peer" && $0.method == "POST" }))

        let rows = SyncPeerManager.aiRows(from: manager.peers.first?.snapshot, now: now)
        XCTAssertEqual(rows.count, 1)
        XCTAssertEqual(rows.first?.name, "Claude PC")

        let sessions = SyncPeerManager.agentSessions(from: manager.peers.first?.snapshot)
        XCTAssertEqual(sessions.map(\.title), ["Fix build"])
        XCTAssertEqual(sessions.first?.state, .waiting)

        // Self-linking is rejected cleanly.
        let selfResult = await manager.linkComputer(
            rawText: try localPayload.link(),
            selfDeviceId: "mac-1",
            localPairing: { localPayload }
        )
        if case .failure(let err) = selfResult {
            XCTAssertEqual(err, .selfDevice)
        } else {
            XCTFail("Expected selfDevice error")
        }
    }
}
