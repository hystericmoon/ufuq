import AppKit
import ImageIO
import SwiftUI
import UfuqCore
import UniformTypeIdentifiers

/// Focus id of the empty drop zone, so the keyboard can land on a tray with nothing in it.
enum TrayFocus {
    static let zoneID = UUID(uuidString: "00000000-0000-0000-0000-000000000001")!
}

/// Accepts dropped files into the tray; used by the open panel and the floating tray.
struct TrayDropModifier: ViewModifier {
    @ObservedObject var tray: TrayController
    @State private var targeted = false

    func body(content: Content) -> some View {
        content
            .onDrop(of: [UTType.fileURL], isTargeted: $targeted) { providers in
                tray.handleDrop(providers)
            }
            .onChange(of: targeted) { _, value in tray.dropTargeted = value }
    }
}

extension View {
    func trayDrop(_ tray: TrayController) -> some View { modifier(TrayDropModifier(tray: tray)) }
}

/// The row under the bento tiles: pinned folders, then the items, with a drop-zone state.
struct TrayRow: View {
    @ObservedObject var tray: TrayController
    var focus: FocusState<UUID?>.Binding
    var focusable = true
    var accent: Color = Tokens.accentPrayer

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: BentoLayout.tileRadius, style: .continuous)
        HStack(spacing: BentoLayout.gap) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 6) {
                    ForEach(tray.pinned, id: \.self) { PinnedChip(path: $0, tray: tray) }
                    if tray.items.isEmpty {
                        emptyZone
                    } else {
                        ForEach(tray.items) { item in
                            TrayItemView(item: item, tray: tray, focus: focus, focusable: focusable)
                        }
                    }
                }
                .padding(.horizontal, 4)
            }
            trailing
        }
        .padding(.horizontal, BentoLayout.tilePadding - 2)
        .frame(maxWidth: .infinity)
        .frame(height: BentoLayout.trayRowHeight)
        .background(
            shape.fill(Tokens.Fill.tile)
                .overlay(shape.fill(accent.opacity(tray.dropTargeted ? 0.10 : 0)))
        )
        .overlay(
            shape.stroke(Tokens.Border.hairline, lineWidth: 0.8)
                .opacity(tray.items.isEmpty || tray.dragActive || tray.dropTargeted ? 0 : 1))
        .overlay(
            shape.strokeBorder(
                tray.dropTargeted ? accent : Tokens.textSecondary,
                style: StrokeStyle(lineWidth: tray.dropTargeted ? 2 : 1, dash: [4, 3]))
                .opacity(tray.items.isEmpty || tray.dragActive || tray.dropTargeted ? 1 : 0))
        .contentShape(shape)
        .accessibilityElement(children: .contain)
        .accessibilityLabel("File shelf")
    }

    private var emptyZone: some View {
        HStack(spacing: 8) {
            Image(systemName: "tray.and.arrow.down")
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(tray.dropTargeted ? accent : Tokens.textSecondary)
            Text("Drop files here or click Add")
                .font(Tokens.Typography.caption)
                .foregroundStyle(tray.dropTargeted ? Tokens.textPrimary : Tokens.textSecondary)
        }
        .frame(maxWidth: .infinity, minHeight: 68)
        .padding(.horizontal, 12)
        .modifier(ZoneFocus(enabled: focusable, focus: focus))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("File shelf, empty")
        .accessibilityHint("Drop files here, click Add, or use Add to Ufuq Tray from the Services menu")
    }

    @ViewBuilder
    private var trailing: some View {
        VStack(alignment: .trailing, spacing: 6) {
            if let text = tray.errorText {
                Text(text)
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(Tokens.stateCritical)
                    .lineLimit(2)
                    .multilineTextAlignment(.trailing)
                    .frame(maxWidth: 180, alignment: .trailing)
                    .onTapGesture { tray.clearError() }
                    .accessibilityLabel("Error: \(text)")
            } else if let status = tray.statusText {
                Text(status)
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(accent)
                    .lineLimit(1)
                    .frame(maxWidth: 180, alignment: .trailing)
                    .accessibilityLabel(status)
            } else if !tray.items.isEmpty {
                Text("\(tray.items.count) \(tray.items.count == 1 ? "item" : "items")")
                    .font(.system(size: 10, weight: .semibold))
                    .monospacedDigit()
                    .foregroundStyle(Tokens.textMuted)
            }
            HStack(spacing: 6) {
                shelfActionButton("Add", symbol: "plus", tinted: true) {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    tray.browseFilesToAdd()
                }
                .accessibilityLabel("Add files to shelf")

                shelfActionButton("OCR", symbol: "text.viewfinder") {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    tray.captureScreenOCR()
                }
                .accessibilityLabel("Capture text from screen")

                if tray.canCombineTrayToPDF {
                    shelfActionButton("PDF", symbol: "doc.richtext", tinted: true) {
                        FeedbackEngine.shared.trigger(.widgetToggle)
                        tray.combineTrayToPDF()
                    }
                    .accessibilityLabel("Combine shelf items to PDF")
                }

                if !tray.items.isEmpty {
                    shelfActionButton("Clear", symbol: "trash") {
                        FeedbackEngine.shared.trigger(.widgetToggle)
                        tray.clear()
                    }
                    .accessibilityLabel("Clear shelf")
                }
            }
        }
    }

    private func shelfActionButton(
        _ title: String,
        symbol: String,
        tinted: Bool = false,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            HStack(spacing: 4) {
                Image(systemName: symbol)
                    .font(.system(size: 10, weight: .semibold))
                Text(title)
                    .font(Tokens.Typography.caption)
            }
            .foregroundStyle(tinted ? accent : Tokens.textSecondary)
            .padding(.horizontal, 8)
            .frame(height: 28)
            .background(
                Capsule()
                    .fill(tinted ? accent.opacity(0.16) : Tokens.Fill.pill)
            )
            .overlay(
                Capsule()
                    .stroke(tinted ? accent.opacity(0.32) : Tokens.Border.hairline, lineWidth: 0.65)
            )
            .contentShape(Capsule())
        }
        .buttonStyle(TactileButtonStyle())
    }
}

private struct ZoneFocus: ViewModifier {
    let enabled: Bool
    var focus: FocusState<UUID?>.Binding

    func body(content: Content) -> some View {
        if enabled {
            content
                .focusable()
                .focusEffectDisabled()
                .focused(focus, equals: TrayFocus.zoneID)
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(Tokens.textPrimary, lineWidth: 2)
                        .opacity(focus.wrappedValue == TrayFocus.zoneID ? 1 : 0))
        } else {
            content
        }
    }
}

/// A pinned folder: one click opens it in Finder.
private struct PinnedChip: View {
    let path: String
    @ObservedObject var tray: TrayController

    var body: some View {
        let name = (path as NSString).lastPathComponent
        Button { tray.openPinned(path) } label: {
            HStack(spacing: 4) {
                Image(nsImage: TrayThumbnailCache.icon(forPath: path))
                    .resizable()
                    .frame(width: 16, height: 16)
                Text(name)
                    .font(Tokens.Typography.caption)
                    .foregroundStyle(Tokens.textPrimary)
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .frame(maxWidth: 80)
            }
            .padding(.horizontal, 8)
            .frame(minHeight: 28)
            .background(Capsule().fill(Tokens.Fill.tile))
        }
        .buttonStyle(.plain)
        .contextMenu { Button("Unpin Folder") { tray.unpin(path) } }
        .accessibilityLabel("Open pinned folder \(name)")
        .accessibilityAction(named: Text("Unpin Folder")) { tray.unpin(path) }
    }
}

/// Lightweight in-memory thumbnail and file-icon cache for shelf items.
private enum TrayThumbnailCache {
    private static let thumbnailCache: NSCache<NSString, NSImage> = {
        let cache = NSCache<NSString, NSImage>()
        cache.countLimit = 64
        return cache
    }()

    private static let iconCache: NSCache<NSString, NSImage> = {
        let cache = NSCache<NSString, NSImage>()
        cache.countLimit = 64
        return cache
    }()

    static func icon(forPath path: String) -> NSImage {
        let key = iconCacheKey(forPath: path)
        if let cached = iconCache.object(forKey: key) {
            return cached
        }
        let icon = NSWorkspace.shared.icon(forFile: path)
        iconCache.setObject(icon, forKey: key)
        return icon
    }

    static func cachedThumbnailOrIcon(for item: TrayItem) -> NSImage {
        if TrayAction.isImage(item), let cached = thumbnailCache.object(forKey: item.path as NSString) {
            return cached
        }
        return icon(forPath: item.path)
    }

    static func loadThumbnail(for item: TrayItem) async -> NSImage? {
        guard TrayAction.isImage(item) else { return nil }
        let key = item.path as NSString
        if let cached = thumbnailCache.object(forKey: key) {
            return cached
        }
        let path = item.path
        let image = await Task.detached(priority: .utility) {
            downsampleImage(atPath: path, maxPixelSize: 96)
        }.value
        if let image {
            thumbnailCache.setObject(image, forKey: key)
        }
        return image
    }

    private static func iconCacheKey(forPath path: String) -> NSString {
        let ext = (path as NSString).pathExtension.lowercased()
        if !ext.isEmpty && ext != "app" {
            return "ext:\(ext)" as NSString
        }
        return "path:\(path)" as NSString
    }

    private static func downsampleImage(atPath path: String, maxPixelSize: CGFloat) -> NSImage? {
        let url = URL(fileURLWithPath: path)
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceShouldCacheImmediately: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: Int(maxPixelSize)
        ]
        guard let cgImage = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary) else {
            return nil
        }
        return NSImage(cgImage: cgImage, size: NSSize(width: cgImage.width, height: cgImage.height))
    }
}

/// One tray item: icon/thumbnail, name, size caption, hover quick-remove, and drag-out.
struct TrayItemView: View {
    let item: TrayItem
    @ObservedObject var tray: TrayController
    var focus: FocusState<UUID?>.Binding
    var focusable = true
    @FocusState private var renameFocus: Bool
    @State private var isHovered = false
    @State private var thumbnail: NSImage? = nil

    var body: some View {
        let actions = TrayAction.available(for: item)
        let sizeText = TrayController.formattedSize(item)
        let displayedImage = thumbnail ?? TrayThumbnailCache.cachedThumbnailOrIcon(for: item)
        ZStack(alignment: .topTrailing) {
            VStack(spacing: 3) {
                Image(nsImage: displayedImage)
                    .resizable()
                    .scaledToFill()
                    .frame(width: 30, height: 30)
                    .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
                if tray.renamingID == item.id {
                    TextField("Name", text: $tray.renameText)
                        .textFieldStyle(.plain)
                        .font(Tokens.Typography.caption)
                        .foregroundStyle(Tokens.textPrimary)
                        .multilineTextAlignment(.center)
                        .focused($renameFocus)
                        .onSubmit { tray.commitRename(item) }
                        .onExitCommand { tray.cancelRename() }
                        .onAppear { renameFocus = true }
                        .accessibilityLabel("New name for \(item.name)")
                } else {
                    Text(item.name)
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Tokens.textPrimary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                }
                if !sizeText.isEmpty && tray.renamingID != item.id {
                    Text(sizeText)
                        .font(.system(size: 9))
                        .foregroundStyle(Tokens.textMuted)
                        .lineLimit(1)
                }
            }
            .padding(.horizontal, 6)
            .padding(.vertical, 5)
            .frame(width: 84, height: 70)
            .background(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .fill(Color.white.opacity(isHovered ? 0.11 : 0.06))
            )

            if isHovered && tray.renamingID != item.id {
                Button {
                    FeedbackEngine.shared.trigger(.widgetToggle)
                    moveFocusAway()
                    tray.remove(item)
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 13))
                        .foregroundStyle(Tokens.textSecondary)
                        .background(Circle().fill(Tokens.notchBg))
                }
                .buttonStyle(.plain)
                .offset(x: -3, y: 3)
                .accessibilityLabel("Remove \(item.name) from shelf")
            }
        }
        .contentShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        .onHover { isHovered = $0 }
        .onTapGesture(count: 2) { tray.perform(.open, on: item) }
        .onDrag { NSItemProvider(contentsOf: item.url) ?? NSItemProvider() }
        .contextMenu {
            ForEach(actions) { action in
                Button(action.title) { tray.perform(action, on: item) }
            }
        }
        .modifier(ItemFocus(enabled: focusable, id: item.id, focus: focus))
        .onKeyPress(.return) {
            guard tray.renamingID == nil else { return .ignored }
            tray.perform(.open, on: item)
            return .handled
        }
        .onKeyPress(.delete) {
            guard tray.renamingID == nil else { return .ignored }
            moveFocusAway()
            tray.remove(item)
            return .handled
        }
        .onKeyPress(.leftArrow) { move(-1) }
        .onKeyPress(.rightArrow) { move(1) }
        .onKeyPress(characters: CharacterSet(charactersIn: "rsazpjhcdobntfRSAZPJHCDOBNTF"), phases: .down) { press in
            guard tray.renamingID == nil, press.modifiers.isEmpty,
                  let character = press.characters.first,
                  let action = TrayAction.forKey(character), actions.contains(action) else { return .ignored }
            tray.perform(action, on: item)
            return .handled
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(item.name)
        .accessibilityValue(TrayController.spokenDetail(item))
        .accessibilityHint("Return opens. Delete removes. Drag to move it out.")
        .accessibilityAddTraits(.isButton)
        .accessibilityAction { tray.perform(.open, on: item) }
        .accessibilityActions {
            ForEach(actions.filter { $0 != .open }) { action in
                Button(action.title) { tray.perform(action, on: item) }
            }
        }
        .task(id: item.path) {
            thumbnail = nil
            thumbnail = await TrayThumbnailCache.loadThumbnail(for: item)
        }
    }

    private func move(_ delta: Int) -> KeyPress.Result {
        guard tray.renamingID == nil,
              let index = tray.items.firstIndex(where: { $0.id == item.id }) else { return .ignored }
        let target = index + delta
        guard tray.items.indices.contains(target) else { return .handled }
        focus.wrappedValue = tray.items[target].id
        return .handled
    }

    /// Keeps keyboard focus in the row when the focused item goes away.
    private func moveFocusAway() {
        guard let index = tray.items.firstIndex(where: { $0.id == item.id }) else { return }
        let others = tray.items.filter { $0.id != item.id }
        if others.isEmpty {
            focus.wrappedValue = TrayFocus.zoneID
        } else {
            focus.wrappedValue = others[min(index, others.count - 1)].id
        }
    }
}

private struct ItemFocus: ViewModifier {
    let enabled: Bool
    let id: UUID
    var focus: FocusState<UUID?>.Binding

    func body(content: Content) -> some View {
        if enabled {
            content
                .focusable()
                .focusEffectDisabled()
                .focused(focus, equals: id)
                .overlay(
                    RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .stroke(Tokens.textPrimary, lineWidth: 2)
                        .opacity(focus.wrappedValue == id ? 1 : 0))
        } else {
            content
        }
    }
}
