import SwiftUI

/// Single-line text that smoothly scrolls like a marquee only when its rendered width overflows
/// the available horizontal space (and Reduce Motion is off).
struct MarqueeText: View {
    let text: String
    let font: Font
    var color: Color = Tokens.textPrimary
    var alignment: Alignment = .leading
    var speed: CGFloat = 28
    var pauseDuration: Double = 1.5
    var gap: CGFloat = 28
    var monospacedDigits: Bool = false

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var containerWidth: CGFloat = 0
    @State private var textWidth: CGFloat = 0
    @State private var offset: CGFloat = 0
    @State private var isAnimatingScroll = false

    private var overflows: Bool {
        containerWidth > 1 && textWidth > containerWidth + 1
    }

    private var shouldScroll: Bool {
        overflows && !reduceMotion
    }

    private var taskKey: MarqueeAnimationKey {
        MarqueeAnimationKey(
            text: text,
            containerWidth: Int(containerWidth.rounded()),
            textWidth: Int(textWidth.rounded()),
            reduceMotion: reduceMotion
        )
    }

    var body: some View {
        Text(text.isEmpty ? " " : text)
            .font(font)
            .lineLimit(1)
            .hidden()
            .frame(minWidth: 0, idealWidth: 0, maxWidth: .infinity, alignment: alignment)
            .background(
                GeometryReader { proxy in
                    Color.clear
                        .onAppear { containerWidth = proxy.size.width }
                        .onChange(of: proxy.size.width) { _, width in
                            containerWidth = width
                        }
                }
            )
            .background(
                singleLineText
                    .fixedSize(horizontal: true, vertical: false)
                    .hidden()
                    .background(
                        GeometryReader { proxy in
                            Color.clear
                                .onAppear { textWidth = proxy.size.width }
                                .onChange(of: proxy.size.width) { _, width in
                                    textWidth = width
                                }
                        }
                    )
            )
            .overlay(alignment: shouldScroll ? .leading : alignment) {
                if shouldScroll {
                    scrollingContent
                } else {
                    singleLineText
                        .truncationMode(.tail)
                        .frame(maxWidth: .infinity, alignment: alignment)
                }
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(text)
            .task(id: taskKey) {
                snapToStart()
                guard shouldScroll else { return }

                let distance = textWidth + gap
                let duration = max(1.5, Double(distance / max(speed, 10)))

                while !Task.isCancelled {
                    snapToStart()
                    try? await Task.sleep(nanoseconds: UInt64(pauseDuration * 1_000_000_000))
                    guard !Task.isCancelled else { break }

                    isAnimatingScroll = true
                    withAnimation(.linear(duration: duration)) {
                        offset = -distance
                    }
                    try? await Task.sleep(nanoseconds: UInt64(duration * 1_000_000_000))
                }
            }
            .onChange(of: text) { _, _ in
                snapToStart()
            }
    }

    private func snapToStart() {
        var transaction = Transaction()
        transaction.disablesAnimations = true
        withTransaction(transaction) {
            offset = 0
            isAnimatingScroll = false
        }
    }

    private var scrollingContent: some View {
        let fadeLead = min(0.06, 6 / max(containerWidth, 1))
        let fadeTrail = max(0.86, 1 - 12 / max(containerWidth, 1))
        return HStack(spacing: gap) {
            singleLineText
            singleLineText
                .accessibilityHidden(true)
        }
        .fixedSize(horizontal: true, vertical: false)
        .offset(x: offset)
        .frame(width: containerWidth, alignment: .leading)
        .clipped()
        .mask(
            LinearGradient(
                stops: [
                    .init(color: isAnimatingScroll ? .clear : .black, location: 0),
                    .init(color: .black, location: fadeLead),
                    .init(color: .black, location: fadeTrail),
                    .init(color: .clear, location: 1),
                ],
                startPoint: .leading,
                endPoint: .trailing
            )
        )
    }

    @ViewBuilder
    private var singleLineText: some View {
        if monospacedDigits {
            Text(text)
                .font(font)
                .monospacedDigit()
                .foregroundStyle(color)
                .lineLimit(1)
        } else {
            Text(text)
                .font(font)
                .foregroundStyle(color)
                .lineLimit(1)
        }
    }
}

private struct MarqueeAnimationKey: Equatable {
    let text: String
    let containerWidth: Int
    let textWidth: Int
    let reduceMotion: Bool
}
