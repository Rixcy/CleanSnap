import SwiftUI
import ServiceManagement

@MainActor
final class CleanSnap: NSObject, NSApplicationDelegate, NSMenuDelegate, NSWindowDelegate {
    private let hotKey = HotKey()
    private let capture = RegionCapture()
    private let previews = Previews()
    private var busy = false
    private var status: NSStatusItem!
    private var setup: NSWindow?
    private var model: SetupModel?
    private let preferences = "CleanSnap.settings"

    func applicationDidFinishLaunching(_ notification: Notification) {
        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let mark = NSApp.applicationIconImage.copy() as? NSImage
        mark?.size = NSSize(width: 18, height: 18)
        mark?.accessibilityDescription = "CleanSnap"
        status.button?.image = mark
        let menu = NSMenu()
        menu.delegate = self
        status.menu = menu

        let saved = UserDefaults.standard.data(forKey: preferences).flatMap { try? JSONDecoder().decode(Settings.self, from: $0) }
        previews.settings = saved ?? Settings()
        hotKey.action = { [weak self] in self?.startCapture() }
        if !hotKey.register(previews.settings.shortcut) {
            openSetup(message: "This shortcut is unavailable. Choose another shortcut.")
        } else if saved == nil { openSetup() }
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func add(_ label: String, _ action: Selector, target: AnyObject) {
            menu.addItem(withTitle: label, action: action, keyEquivalent: "").target = target
        }
        add("Capture Region    \(previews.settings.shortcut.label)", #selector(fromMenu), target: self)
        let recent = NSMenu()
        for capture in previews.recent {
            recent.addItem(withTitle: capture.label, action: nil, keyEquivalent: "").submenu = previews.actions(for: capture)
        }
        if previews.recent.isEmpty { recent.addItem(withTitle: "No captures this session", action: nil, keyEquivalent: "") }
        menu.addItem(withTitle: "Recent Captures", action: nil, keyEquivalent: "").submenu = recent
        add("Open Screenshots Folder", #selector(openFolder), target: self)
        menu.addItem(.separator())
        add("Dismiss Previews", #selector(Previews.dismissAll), target: previews)
        add("Close All Pins", #selector(Previews.closePins), target: previews)
        menu.addItem(.separator())
        add("Settings…", #selector(settings), target: self)
        add("Quit CleanSnap", #selector(NSApplication.terminate(_:)), target: NSApp)
    }

    @objc private func openFolder() {
        let folder = previews.settings.folder
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            NSWorkspace.shared.open(folder)
        } catch { NSAlert(error: error).runModal() }
    }

    @objc private func fromMenu() {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { self.startCapture() }
    }

    private func startCapture() {
        guard !busy, model?.recording != true else { return }
        guard CGPreflightScreenCaptureAccess() else {
            openSetup(message: "Allow screen access to capture a region.")
            return
        }
        setup?.orderOut(nil)
        busy = true
        Task {
            do {
                try await capture.start { [weak self] image in
                    self?.busy = false
                    if let image { self?.previews.add(image) }
                }
            } catch {
                busy = false
                if !CGPreflightScreenCaptureAccess() { openSetup(message: "Check screen access, then retry.") }
                else { NSAlert(error: error).runModal() }
            }
        }
    }

    func applicationDidChangeScreenParameters(_ notification: Notification) {
        capture.close()
        previews.arrange()
    }

    @objc private func settings() { openSetup() }

    private func openSetup(message: String = "") {
        if setup == nil {
            var draft = previews.settings
            draft.login = SMAppService.mainApp.status == .enabled
            let state = SetupModel(settings: draft)
            state.save = { [weak self] in self?.apply($0) }
            let first = UserDefaults.standard.data(forKey: preferences) == nil
            let host = NSHostingController(rootView: SetupView(model: state, firstRun: first))
            let window = NSWindow(contentViewController: host)
            window.styleMask = [.titled, .closable]
            window.title = first ? "Welcome to CleanSnap" : "CleanSnap Settings"
            window.isReleasedWhenClosed = false
            window.delegate = self
            window.setContentSize(host.view.fittingSize)
            window.center()
            setup = window
            model = state
        }
        if !message.isEmpty { model?.page = 0; model?.message = message }
        model?.allowed = CGPreflightScreenCaptureAccess()
        NSApp.activate(ignoringOtherApps: true)
        setup?.makeKeyAndOrderFront(nil)
    }

    func windowWillClose(_ notification: Notification) {
        model?.stopRecording()
        setup = nil
        model = nil
    }

    private func apply(_ new: Settings) -> String? {
        guard hotKey.register(new.shortcut) else { return "Shortcut already in use. Choose another shortcut." }
        do {
            let encoded = try JSONEncoder().encode(new)
            let service = SMAppService.mainApp
            if new.login && service.status != .enabled {
                try service.register()
                if service.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
            } else if !new.login && (service.status == .enabled || service.status == .requiresApproval) {
                try service.unregister()
            }
            UserDefaults.standard.set(encoded, forKey: preferences)
            previews.settings = new
            setup?.close()
            return nil
        } catch {
            _ = hotKey.register(previews.settings.shortcut)
            return error.localizedDescription
        }
    }
}

@main
struct Launcher {
    @MainActor static func main() {
        let app = NSApplication.shared
        let delegate = CleanSnap()
        app.setActivationPolicy(.accessory)
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }
}
