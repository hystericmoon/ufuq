import AppKit
import SwiftUI
import UfuqCore

struct PairingView: View {
    @ObservedObject var service: SyncService = .shared
    @ObservedObject var peerManager: SyncPeerManager = .shared
    var overrideShareEnabled: Bool? = nil
    @AppStorage(AppSettings.syncKey) private var shareEnabled = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var confirmingUnpair = false
    @State private var showPairingCode = false
    @State private var copiedCode = false
    @State private var peerCodeInput = ""
    @State private var linkingPeer = false
    @State private var peerFeedback: String? = nil
    @State private var peerFeedbackIsError = false

    private var isSharingOn: Bool {
        overrideShareEnabled ?? shareEnabled
    }

    static let forgottenMessage = "Phone unpaired. Scan the new code to pair again."

    /// Cross-fade only, so it suits Reduce Motion too; shorter when it is on.
    private var fade: Animation {
        reduceMotion ? .linear(duration: 0.15) : .easeInOut(duration: 0.25)
    }

    var body: some View {
        VStack(spacing: 16) {
            if !isSharingOn {
                sharingOffView
            } else if service.hasPairedPhone {
                pairedView
            } else {
                unpairedView
            }
            if overrideShareEnabled == nil {
                Divider()
                linkedComputersSection
            }
        }
        .controlSize(.large)
        .padding(24)
        .frame(width: 356)
        .animation(fade, value: service.pairingRevision)
        .animation(fade, value: service.isRunning)
        .animation(fade, value: service.hasPairedPhone)
        .animation(fade, value: service.phoneWasForgotten)
        .animation(fade, value: showPairingCode)
        .onChange(of: service.hasPairedPhone) { _, isPaired in
            if isPaired {
                showPairingCode = false
            }
        }
    }

    private var sharingOffView: some View {
        VStack(spacing: 14) {
            ZStack {
                Circle()
                    .fill(Color.secondary.opacity(0.14))
                    .frame(width: 56, height: 56)
                Image(systemName: "iphone.slash")
                    .font(.system(size: 24, weight: .semibold))
                    .foregroundStyle(.secondary)
            }
            VStack(spacing: 4) {
                Text("Phone sharing is off")
                    .font(.headline)
                Text("Turn on local network sharing to pair your Android phone and mirror Ufuq.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
            }
            Button {
                shareEnabled = true
                service.apply()
            } label: {
                Text("Turn on sharing")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
        }
    }

    private var pairedView: some View {
        VStack(spacing: 16) {
            VStack(spacing: 12) {
                ZStack(alignment: .bottomTrailing) {
                    Circle()
                        .fill(Color.green.opacity(0.16))
                        .frame(width: 60, height: 60)
                        .overlay(Circle().stroke(Color.green.opacity(0.35), lineWidth: 1))
                    Image(systemName: "iphone")
                        .font(.system(size: 26, weight: .medium))
                        .foregroundStyle(Color.green)
                        .frame(width: 60, height: 60)
                    Image(systemName: "checkmark.circle.fill")
                        .font(.system(size: 18, weight: .semibold))
                        .foregroundStyle(.white, Color.green)
                        .offset(x: 2, y: 2)
                }
                .accessibilityHidden(true)

                HStack(spacing: 5) {
                    Circle()
                        .fill(Color.green)
                        .frame(width: 7, height: 7)
                    Text("Connected")
                        .font(.caption.weight(.semibold))
                        .foregroundStyle(Color.green)
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 4)
                .background(Capsule().fill(Color.green.opacity(0.14)))

                VStack(spacing: 4) {
                    Text(service.connectedPhone ?? "Paired phone")
                        .font(.title3.weight(.semibold))
                        .multilineTextAlignment(.center)

                    TimelineView(.periodic(from: .now, by: 30)) { context in
                        let seen = service.lastSeen.map { PhoneStatusRow.seenText($0, now: context.date) } ?? "just now"
                        Text("Last seen \(seen) · Same Wi-Fi")
                            .font(.callout)
                            .foregroundStyle(.secondary)
                    }
                }
            }
            .padding(16)
            .frame(maxWidth: .infinity)
            .background(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .fill(Color.green.opacity(0.06))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 12, style: .continuous)
                    .stroke(Color.green.opacity(0.24), lineWidth: 1)
            )
            .accessibilityElement(children: .combine)

            Button(role: .destructive) {
                confirmingUnpair = true
            } label: {
                Label("Unpair phone…", systemImage: "link.badge.minus")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .tint(.red)
            .help("Disconnects this phone and rotates the pairing key.")
            .confirmationDialog(
                "Unpair \(service.connectedPhone ?? "this phone")? It will stop receiving updates until you pair again.",
                isPresented: $confirmingUnpair,
                titleVisibility: .visible
            ) {
                Button("Unpair", role: .destructive) { unpair() }
                Button("Cancel", role: .cancel) {}
            }

            Divider()

            VStack(spacing: 12) {
                Button {
                    showPairingCode.toggle()
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: "qrcode")
                            .foregroundStyle(.secondary)
                        Text(showPairingCode ? "Hide QR code" : "Pair another device")
                            .font(.callout.weight(.medium))
                        Spacer()
                        Image(systemName: showPairingCode ? "chevron.up" : "chevron.down")
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(.secondary)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(showPairingCode ? "Hide pairing QR code" : "Pair another device, show QR code")

                if showPairingCode {
                    pairingQRCodeSection(size: 184)
                        .transition(.opacity)
                }
            }
        }
    }

    private var unpairedView: some View {
        VStack(spacing: 16) {
            PhoneStatusRow(service: service)
            if service.phoneWasForgotten {
                Text(Self.forgottenMessage)
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                    .transition(.opacity)
            }
            Divider()
            pairingQRCodeSection(size: 224)
        }
    }

    @ViewBuilder
    private func pairingQRCodeSection(size: CGFloat) -> some View {
        if let payload = service.pairingPayload(), let text = try? payload.link() {
            VStack(spacing: 12) {
                Text("Scan with your phone's camera")
                    .font(.headline)
                Text("Ufuq opens and asks you to confirm. Or in Ufuq: Settings → Pair with your Mac.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                if let qr = QRCode.image(for: text) {
                    qr.resizable()
                        .frame(width: size, height: size)
                        .padding(12)
                        .background(Color.white)
                        .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 12, style: .continuous)
                                .stroke(Color.primary.opacity(0.14), lineWidth: 0.75)
                        )
                        // A new key is a new view, so the new code cross-fades in.
                        .id(service.pairingRevision)
                        .transition(.opacity)
                        .accessibilityLabel("Pairing code")
                        .accessibilityHint("Scan it with the phone's camera, or use Copy pairing code and paste it in Ufuq on the phone.")
                }
                Text("Both devices must be on the same Wi-Fi network.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                Button(copiedCode ? "Copied pairing code!" : "Copy pairing code") {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(text, forType: .string)
                    copiedCode = true
                    Task { @MainActor in
                        try? await Task.sleep(nanoseconds: 2_000_000_000)
                        copiedCode = false
                    }
                }
            }
        } else {
            ProgressView("Starting…")
                .transition(.opacity)
        }
    }

    private func unpair() {
        withAnimation(fade) {
            showPairingCode = false
            service.forgetPhone()
        }
        NSAccessibility.post(
            element: NSApp as Any,
            notification: .announcementRequested,
            userInfo: [
                .announcement: Self.forgottenMessage,
                .priority: NSAccessibilityPriorityLevel.high.rawValue,
            ])
    }

    private var linkedComputersSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Label("Linked Computers", systemImage: "laptopcomputer.and.iphone")
                    .font(.headline)
                Spacer()
                if !peerManager.peers.isEmpty {
                    Text("\(peerManager.livePeers.count)/\(peerManager.peers.count) live")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }

            if peerManager.peers.isEmpty {
                Text("Paste a pairing code from Ufuq on Windows or another Mac to link File Beam, clipboard, and tagged alerts in 1 step.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
            } else {
                VStack(spacing: 8) {
                    ForEach(peerManager.peers) { peer in
                        HStack(spacing: 10) {
                            Circle()
                                .fill(peer.status.isLive ? Color.green : Color.orange)
                                .frame(width: 8, height: 8)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(peer.displayName)
                                    .font(.callout.weight(.medium))
                                Text(peer.status.label)
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                            }
                            Spacer()
                            Button {
                                peerManager.refreshPeer(deviceId: peer.id)
                            } label: {
                                Image(systemName: "arrow.clockwise")
                            }
                            .buttonStyle(.borderless)
                            .help("Reconnect")

                            Button(role: .destructive) {
                                peerManager.disconnectPeer(deviceId: peer.id)
                            } label: {
                                Image(systemName: "xmark.circle.fill")
                            }
                            .buttonStyle(.borderless)
                            .help("Disconnect \(peer.displayName)")
                        }
                        .padding(10)
                        .background(
                            RoundedRectangle(cornerRadius: 10, style: .continuous)
                                .fill(Color.primary.opacity(0.045))
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 10, style: .continuous)
                                .stroke(Color.primary.opacity(0.09), lineWidth: 0.75)
                        )
                    }
                }
            }

            HStack(spacing: 8) {
                TextField("Paste ufuq://pair#… code", text: $peerCodeInput)
                    .textFieldStyle(.roundedBorder)
                    .disabled(linkingPeer)
                Button(linkingPeer ? "Linking…" : "Link") {
                    linkFromInput()
                }
                .buttonStyle(.borderedProminent)
                .disabled(linkingPeer || peerCodeInput.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }

            if let peerFeedback {
                Text(peerFeedback)
                    .font(.caption)
                    .foregroundStyle(peerFeedbackIsError ? Color.red : Color.green)
            }
        }
    }

    private func linkFromInput() {
        let code = peerCodeInput.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !code.isEmpty else { return }
        linkingPeer = true
        peerFeedback = nil
        if !shareEnabled {
            shareEnabled = true
            service.apply()
        }
        Task {
            let result = await peerManager.linkComputer(
                rawText: code,
                selfDeviceId: service.selfDeviceID,
                localPairing: { service.pairingPayload() }
            )
            linkingPeer = false
            switch result {
            case .success(let payload):
                peerCodeInput = ""
                peerFeedbackIsError = false
                peerFeedback = "Linked with \(payload.name ?? payload.host)!"
            case .failure(let err):
                peerFeedbackIsError = true
                peerFeedback = err.localizedDescription
            }
        }
    }
}

struct LinkedComputersSummaryRow: View {
    @ObservedObject var peerManager: SyncPeerManager = .shared
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "desktopcomputer")
                .foregroundStyle(peerManager.livePeers.isEmpty ? Color.secondary : Color.green)
            Text(summaryText)
                .font(.callout)
                .foregroundStyle(peerManager.peers.isEmpty ? .secondary : .primary)
            Spacer()
            Button("Manage…") {
                openWindow(id: "pair-phone")
                NSApp.activate(ignoringOtherApps: true)
            }
            .buttonStyle(.bordered)
            .controlSize(.small)
        }
    }

    private var summaryText: String {
        if peerManager.peers.isEmpty {
            return "No linked computers yet"
        }
        let names = peerManager.peers.map(\.displayName).joined(separator: ", ")
        return "Linked: \(names) (\(peerManager.livePeers.count)/\(peerManager.peers.count) live)"
    }
}

/// "Paired with Samsung SM-S928B · seen 2 minutes ago", or "No phone paired yet".
/// One accessibility element; refreshes every 30 s.
struct PhoneStatusRow: View {
    @ObservedObject var service: SyncService

    var body: some View {
        TimelineView(.periodic(from: .now, by: 30)) { context in
            let text = Self.text(phone: service.connectedPhone, lastSeen: service.lastSeen, now: context.date)
            HStack(spacing: 8) {
                Image(systemName: service.hasPairedPhone ? "checkmark.circle.fill" : "smartphone")
                    .foregroundStyle(service.hasPairedPhone ? Color.green : Color.secondary)
                Text(text)
                    .font(.callout)
                    .foregroundStyle(service.hasPairedPhone ? HierarchicalShapeStyle.primary : HierarchicalShapeStyle.secondary)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(text)
        }
    }

    static func text(phone: String?, lastSeen: Date?, now: Date) -> String {
        guard let lastSeen else { return "No phone paired yet" }
        return "Paired with \(phone ?? "a phone") · seen \(seenText(lastSeen, now: now))"
    }

    static func seenText(_ date: Date, now: Date) -> String {
        if now.timeIntervalSince(date) < 60 { return "just now" }
        let formatter = RelativeDateTimeFormatter()
        formatter.unitsStyle = .full
        return formatter.localizedString(for: date, relativeTo: now)
    }
}

/// The "Pair phone…" menu item. Opens the pairing window and brings the menu-bar app forward.
struct PairPhoneButton: View {
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        Button("Pair phone…") {
            openWindow(id: "pair-phone")
            NSApp.activate(ignoringOtherApps: true)
        }
    }
}
