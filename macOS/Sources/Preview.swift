import AVFoundation
import SwiftUI

@MainActor
final class Capture: NSObject {
    let image: NSImage
    let label: String
    let source: CGImage
    let format: ImageExport
    let movie: Bool
    private(set) var file: URL?

    init(_ cg: CGImage, jpeg: Bool) {
        source = cg
        format = jpeg ? .jpeg(92) : .png
        image = NSImage(cgImage: cg, size: CGSize(width: cg.width, height: cg.height))
        label = "\(Date().formatted(date: .omitted, time: .standard))  ·  \(cg.width) × \(cg.height)"
        movie = false
    }

    init(movie url: URL, poster: CGImage, length: String) {
        source = poster
        format = .png
        image = NSImage(cgImage: poster, size: CGSize(width: poster.width, height: poster.height))
        label = "\(Date().formatted(date: .omitted, time: .standard))  ·  Recording, \(length)"
        movie = true
        file = url
    }

    func copyToClipboard() {
        let board = NSPasteboard.general
        board.clearContents()
        if !movie { board.writeObjects([image]) } else if let file { board.writeObjects([file as NSURL]) }
    }

    func save(to folder: URL) throws -> URL {
        if let file, FileManager.default.fileExists(atPath: file.path) { return file }
        if movie { throw CocoaError(.fileNoSuchFile) }
        let url = try Storage.save(format.encode(source), folder: folder, jpeg: format != .png)
        file = url
        return url
    }
}

@MainActor
final class Previews: NSObject, NSWindowDelegate {
    private var cards: [KeyPanel] = []
    private var pins: [KeyPanel] = []
    private var editors: [Capture: NSWindow] = [:]
    private(set) var recent: [Capture] = []
    var settings = Settings() { didSet { arrange() } }

    func add(_ image: CGImage) {
        let capture = Capture(image, jpeg: settings.jpeg)
        if settings.autoCopy { capture.copyToClipboard() }
        show(capture)
        if settings.autoSave { _ = file(for: capture) }
    }

    func add(movie file: URL) async throws {
        let asset = AVURLAsset(url: file)
        let poster = try await AVAssetImageGenerator(asset: asset).image(at: .zero).image
        let length = Duration.seconds(try await asset.load(.duration).seconds).formatted(.time(pattern: .minuteSecond))
        show(Capture(movie: file, poster: poster, length: length), badge: length)
    }

    private func show(_ capture: Capture, badge: String? = nil) {
        recent.insert(capture, at: 0)
        recent = Array(recent.prefix(10))
        let panel = makePanel(size: fit(image: capture.image, inside: CGSize(width: 210, height: 130)))
        let size = panel.frame.size
        let card = Card(frame: CGRect(origin: .zero, size: size))
        card.image = capture.image
        card.imageScaling = .scaleProportionallyUpOrDown
        card.toolTip = "Scroll to resize preview • Click to copy • Drag into apps"
            + (capture.movie ? "" : " • ⌘-drag to pin") + " • Right-click for more"
        card.badge = badge
        card.wantsLayer = true
        card.layer?.cornerRadius = 8
        card.layer?.masksToBounds = true
        card.layer?.borderWidth = 1
        card.layer?.borderColor = NSColor.white.withAlphaComponent(0.55).cgColor
        card.menu = actions(for: capture, preview: true)
        card.corner = { [weak self] in self?.settings.corner ?? .bottomLeft }
        card.file = { [weak self] in self?.file(for: capture) }
        if !capture.movie { card.pin = { [weak self] point in self?.pin(capture, at: point) } }
        card.resize = { [weak self, weak panel] scale in
            panel?.setContentSize(CGSize(width: max(44, (size.width * scale).rounded()),
                                         height: max(44, (size.height * scale).rounded())))
            self?.arrange()
        }
        card.dismiss = { [weak self] in self?.dismiss(capture) }
        card.copyCapture = { capture.copyToClipboard() }
        panel.contentView = card
        cards.insert(panel, at: 0)
        if cards.count > 4 { cards.removeLast().orderOut(nil) }
        arrange()
        panel.orderFrontRegardless()
        if settings.timeout > 0 {
            DispatchQueue.main.asyncAfter(deadline: .now() + .seconds(settings.timeout)) { [weak card] in
                card?.dismissIfIdle()
            }
        }
    }

    private func makePanel(size: CGSize) -> KeyPanel {
        let panel = KeyPanel(contentRect: CGRect(origin: .zero, size: size),
                             styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .floating
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        return panel
    }

    private func fit(image: NSImage, inside size: CGSize) -> CGSize {
        let factor = min(size.width / image.size.width, size.height / image.size.height)
        return CGSize(width: max(44, image.size.width * factor), height: max(44, image.size.height * factor))
    }

    func arrange() {
        guard let area = NSScreen.main?.visibleFrame else { return }
        let corner = settings.corner
        var inset: CGFloat = 12, offset: CGFloat = 12, columnWidth: CGFloat = 0
        for card in cards {
            let size = card.frame.size
            if offset + size.height > area.height - 12 && columnWidth > 0 {
                inset += columnWidth + 6
                offset = 12
                columnWidth = 0
            }
            let margin = min(inset, area.width - size.width - 12)
            let x = corner.left ? area.minX + margin : area.maxX - size.width - margin
            let y = corner.top ? area.maxY - offset - size.height : area.minY + offset
            card.setFrameOrigin(CGPoint(x: x, y: y))
            columnWidth = max(columnWidth, size.width)
            offset += size.height + 6
        }
    }

    private func file(for capture: Capture) -> URL? {
        do { return try capture.save(to: settings.folder) }
        catch { NSAlert(error: error).runModal(); return nil }
    }

    func actions(for capture: Capture, preview: Bool = false, pinned: Bool = false) -> NSMenu {
        let menu = NSMenu()
        func item(_ label: String, _ selector: Selector) {
            let action = menu.addItem(withTitle: label, action: selector, keyEquivalent: "")
            action.target = self
            action.representedObject = capture
        }
        if capture.movie {
            item("Open", #selector(openItem))
            item("Copy File", #selector(copyItem))
        } else {
            item("Copy Image", #selector(copyItem))
            item("Mark Up & Export…", #selector(editItem))
            item("Save", #selector(saveItem))
        }
        item("Show in Finder", #selector(revealItem))
        if !pinned && !capture.movie { item("Pin to Screen", #selector(pinItem)) }
        if preview { item("Dismiss", #selector(dismissItem)) }
        return menu
    }

    @objc private func editItem(_ item: NSMenuItem) {
        guard let capture = item.representedObject as? Capture else { return }
        if editors[capture] == nil {
            let editor = MarkupEditor(capture: capture, folder: settings.folder)
            let window = NSWindow(contentViewController: NSHostingController(rootView: editor))
            window.title = "CleanSnap · Mark Up & Export"
            window.isReleasedWhenClosed = false
            window.delegate = self
            window.setContentSize(CGSize(width: 852, height: 606))
            window.center()
            editors[capture] = window
        }
        NSApp.activate()
        editors[capture]?.makeKeyAndOrderFront(nil)
    }

    func windowDidBecomeKey(_ notification: Notification) { (notification.object as? NSWindow)?.level = .floating }
    func windowDidResignKey(_ notification: Notification) { (notification.object as? NSWindow)?.level = .normal }
    func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? NSWindow else { return }
        editors = editors.filter { $0.value !== window }
    }

    @objc private func copyItem(_ item: NSMenuItem) { (item.representedObject as? Capture)?.copyToClipboard() }
    @objc private func openItem(_ item: NSMenuItem) {
        if let capture = item.representedObject as? Capture, let url = file(for: capture) { NSWorkspace.shared.open(url) }
    }
    @objc private func saveItem(_ item: NSMenuItem) {
        if let capture = item.representedObject as? Capture { _ = file(for: capture) }
    }
    @objc private func revealItem(_ item: NSMenuItem) {
        if let capture = item.representedObject as? Capture, let url = file(for: capture) {
            NSWorkspace.shared.activateFileViewerSelecting([url])
        }
    }
    @objc private func pinItem(_ item: NSMenuItem) {
        if let capture = item.representedObject as? Capture { pin(capture, at: NSEvent.mouseLocation) }
    }
    @objc private func dismissItem(_ item: NSMenuItem) {
        if let capture = item.representedObject as? Capture { dismiss(capture) }
    }

    private func dismiss(_ capture: Capture) {
        cards.removeAll { panel in
            guard (panel.contentView as? Card)?.image === capture.image else { return false }
            panel.orderOut(nil)
            return true
        }
        arrange()
    }

    @objc func dismissAll() {
        cards.forEach { $0.orderOut(nil) }
        cards.removeAll()
    }

    @objc func closePins() {
        pins.forEach { $0.orderOut(nil) }
        pins.removeAll()
    }

    private func pin(_ capture: Capture, at point: CGPoint) {
        guard let area = (NSScreen.screens.first { $0.frame.contains(point) } ?? NSScreen.main)?.visibleFrame else { return }
        dismiss(capture)
        let image = capture.image
        let size = fit(image: image, inside: CGSize(width: min(image.size.width, area.width * 0.65),
                                                   height: min(image.size.height, area.height * 0.65)))
        let panel = makePanel(size: size)
        let pin = Pin(frame: CGRect(origin: .zero, size: size))
        pin.image = image
        let menu = actions(for: capture, pinned: true)
        menu.addItem(withTitle: "Close Pin", action: #selector(Pin.closeFromMenu), keyEquivalent: "").target = pin
        pin.menu = menu
        pin.closePin = { [weak panel, weak self] in
            panel?.orderOut(nil)
            self?.pins.removeAll { $0 === panel }
        }
        pin.toolTip = "Scroll to zoom • Drag to move • Option-drag to pan • Shift-scroll for opacity • Esc to close"
        panel.contentView = pin
        panel.setFrameOrigin(CGPoint(x: min(area.maxX - size.width, max(area.minX, point.x - size.width / 2)),
                                     y: min(area.maxY - size.height, max(area.minY, point.y - size.height / 2))))
        pins.append(panel)
        panel.makeKeyAndOrderFront(nil)
        panel.makeFirstResponder(pin)
    }
}

private final class Card: NSImageView, NSDraggingSource {
    var corner: () -> Corner = { .bottomLeft }
    var file: () -> URL? = { nil }
    var dismiss: () -> Void = {}
    var pin: ((CGPoint) -> Void)?
    var badge: String?
    var resize: (CGFloat) -> Void = { _ in }
    var copyCapture: () -> Void = {}
    private var start = CGPoint.zero
    private var origin = CGPoint.zero
    private var swipe: CGFloat = 0
    private var zoom: CGFloat = 1
    private var dragMode: DragAction = .none

    override func draw(_ dirtyRect: NSRect) {
        super.draw(dirtyRect)
        guard let badge else { return }
        let text = NSAttributedString(string: badge, attributes: [
            .font: NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .semibold), .foregroundColor: NSColor.white])
        let size = text.size()
        let pill = CGRect(x: bounds.maxX - size.width - 18, y: bounds.minY + 6, width: size.width + 12, height: size.height + 4)
        NSColor.black.withAlphaComponent(0.75).setFill()
        NSBezierPath(roundedRect: pill, xRadius: 5, yRadius: 5).fill()
        text.draw(at: CGPoint(x: pill.minX + 6, y: pill.minY + 2))
    }

    func dismissIfIdle() {
        if dragMode == .none { dismiss() }
    }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) {
        start = NSEvent.mouseLocation
        origin = window?.frame.origin ?? .zero
        dragMode = .none
    }

    override func mouseDragged(with event: NSEvent) {
        if dragMode == .external { return }
        let p = NSEvent.mouseLocation
        let dx = p.x - start.x
        let dy = p.y - start.y
        if dragMode == .none {
            let action = corner().dragAction(dx: dx, dy: dy, pinModifier: pin != nil && event.modifierFlags.contains(.command))
            guard action != .none else { return }
            dragMode = action
            if action == .external {
                window?.setFrameOrigin(origin)
                if let url = file(), let image {
                    let item = NSDraggingItem(pasteboardWriter: url as NSURL)
                    item.setDraggingFrame(bounds, contents: image)
                    beginDraggingSession(with: [item], event: event, source: self)
                } else {
                    dragMode = .none
                }
                return
            }
        }
        if dragMode == .swipe {
            let push = max(0, corner().edgePush(dx))
            let clampedDx = corner().left ? -push : push
            window?.setFrameOrigin(CGPoint(x: origin.x + clampedDx, y: origin.y + dy * 0.2))
        } else if dragMode == .pin {
            window?.setFrameOrigin(CGPoint(x: origin.x + dx, y: origin.y + dy))
        }
    }
    func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation { .copy }
    func draggingSession(_ session: NSDraggingSession, endedAt screenPoint: NSPoint, operation: NSDragOperation) {
        dragMode = .none
        if !operation.isEmpty { dismiss() }
    }

    override func mouseUp(with event: NSEvent) {
        let mode = dragMode
        dragMode = .none
        let p = NSEvent.mouseLocation
        let dx = p.x - start.x
        switch mode {
        case .external:
            break
        case .swipe:
            if corner().dismisses(dx) { dismiss() }
            else { window?.setFrameOrigin(origin) }
        case .pin:
            if corner().dismisses(dx) { dismiss() }
            else if hypot(dx, p.y - start.y) > 6 { pin?(p) }
            else { window?.setFrameOrigin(origin) }
        case .none:
            copyCapture()
            dismiss()
        }
    }
    override func scrollWheel(with event: NSEvent) {
        guard dragMode == .none else { return }
        if event.phase.contains(.began) { swipe = 0 }
        if abs(event.scrollingDeltaY) > abs(event.scrollingDeltaX) {
            swipe = 0
            let delta = event.scrollingDeltaY * (event.hasPreciseScrollingDeltas ? 0.01 : 0.1)
            zoom = min(3, max(0.75, zoom * exp(delta)))
            resize(zoom)
        } else {
            swipe += event.scrollingDeltaX
            if corner().dismisses(swipe) { dismiss() }
        }
    }
}

private final class Pin: NSView {
    var image: NSImage?
    var closePin: () -> Void = {}
    private var zoom: CGFloat = 1
    private var offset = CGPoint.zero
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        guard let image else { return }
        let scale = min(bounds.width / image.size.width, bounds.height / image.size.height) * zoom
        let w = image.size.width * scale, h = image.size.height * scale
        let dx = abs(w - bounds.width) / 2, dy = abs(h - bounds.height) / 2
        offset.x = max(-dx, min(dx, offset.x))
        offset.y = max(-dy, min(dy, offset.y))
        NSColor.windowBackgroundColor.setFill()
        bounds.fill()
        NSGraphicsContext.current?.imageInterpolation = scale > 2 ? .none : .high
        image.draw(in: CGRect(x: bounds.midX + offset.x - w / 2, y: bounds.midY + offset.y - h / 2,
                              width: w, height: h))
    }

    override func mouseDown(with event: NSEvent) {
        window?.makeKey()
        window?.makeFirstResponder(self)
        if event.clickCount == 2 { zoom = zoom == 1 ? 2 : 1; offset = .zero; needsDisplay = true }
        else if !event.modifierFlags.contains(.option) { window?.performDrag(with: event) }
    }
    override func mouseDragged(with event: NSEvent) {
        offset.x += event.deltaX
        offset.y -= event.deltaY
        needsDisplay = true
    }
    override func scrollWheel(with event: NSEvent) {
        let delta = event.scrollingDeltaY * (event.hasPreciseScrollingDeltas ? 0.01 : 0.1)
        if event.modifierFlags.contains(.shift), let window {
            window.alphaValue = max(0.2, min(1, window.alphaValue + delta))
        } else {
            zoom = min(8, max(0.2, zoom * exp(delta)))
            needsDisplay = true
        }
    }
    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { closePin() } else { super.keyDown(with: event) }
    }
    @objc func closeFromMenu() { closePin() }
}
