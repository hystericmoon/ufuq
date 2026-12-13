import SwiftUI
import UfuqCore

/// One alert. The controller posts the VoiceOver announcement when the peek appears
/// (see `NotchController.announce`), because this view is also rendered in snapshot tests.
struct PeekView: View {
    let event: PeekEvent
    let topInset: CGFloat
    var onAction: ((URL) -> Void)? = nil

    private var isCritical: Bool { event.priority == .critical }

    var body: some View {
        let tint = isCritical ? Tokens.stateCritical : Tokens.accent
        HStack(alignment: .center, spacing: 12) {
            SquircleIconBadge(
                systemName: isCritical ? "exclamationmark.circle.fill" : "bell.fill",
                tint: tint,
                size: 32,
                iconSize: 14
            )
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(event.title)
                        .font(Tokens.Typography.collapsed)
                        .foregroundStyle(Tokens.textPrimary)
                        .lineLimit(1)
                    if isCritical {
                        // Color never carries meaning alone: the word says it too.
                        Text("ALERT")
                            .font(Tokens.Typography.monoBadge)
                            .tracking(0.3)
                            .foregroundStyle(Tokens.stateCritical)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(Capsule().fill(Tokens.stateCritical.opacity(0.16)))
                            .overlay(Capsule().stroke(Tokens.stateCritical.opacity(0.32), lineWidth: 0.7))
                    }
                }
                Text(event.message)
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(Tokens.textSecondary)
                    .lineLimit(2)
            }
            Spacer(minLength: 0)
            if let actionTitle = event.actionTitle,
               let urlString = event.actionURL,
               let url = URL(string: urlString) {
                Button {
                    onAction?(url)
                } label: {
                    Text(actionTitle)
                        .font(.system(size: 11.5, weight: .semibold))
                        .foregroundStyle(Tokens.notchBg)
                        .padding(.horizontal, 12)
                        .frame(minHeight: 28)
                        .background(Capsule().fill(Tokens.textPrimary))
                }
                .buttonStyle(TactileButtonStyle())
                .accessibilityLabel("\(actionTitle), \(event.title)")
            }
        }
        .padding(.horizontal, 20)
        .padding(.top, topInset + 4)
        .padding(.bottom, 8)
        .frame(maxHeight: .infinity)
        .accessibilityElement(children: event.actionTitle == nil ? .ignore : .contain)
        .accessibilityLabel(event.announcement)
    }
}
