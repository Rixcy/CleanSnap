import SwiftUI
import ServiceManagement

@MainActor
final class CleanSnap: NSObject, NSApplicationDelegate, NSMenuDelegate, NSWindowDelegate {
    private let hotKey = HotKey(id: 1)
    private let recordKey = HotKey(id: 2)
    private let capture = RegionCapture()
    private let previews = Previews()
    private var busy = false
    private var recorder: Recorder?
    private var saving = false
    private var quitting = false
    private var menu: NSMenu!
    private var mark: NSImage?
    private var status: NSStatusItem!
    private var setup: NSWindow?
    private var model: SetupModel?
    private let preferences = "CleanSnap.settings"

    func applicationDidFinishLaunching(_ notification: Notification) {
        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        mark = NSApp.applicationIconImage.copy() as? NSImage
        mark?.size = NSSize(width: 18, height: 18)
        mark?.accessibilityDescription = "CleanSnap"
        status.button?.image = mark
        menu = NSMenu()
        menu.delegate = self
        status.menu = menu

        let saved = UserDefaults.standard.data(forKey: preferences).flatMap { try? JSONDecoder().decode(Settings.self, from: $0) }
        previews.settings = saved ?? Settings()
        // Registered shortcuts go to Carbon instead of the setup window's key-down monitor.
        hotKey.action = { [weak self] in
            guard let self else { return }
            if let model, model.recording { model.accept(previews.settings.shortcut) }
            else { startCapture() }
        }
        recordKey.action = { [weak self] in
            guard let self else { return }
            if let model, model.recording && recorder == nil { model.accept(.record) }
            else { record() }
        }
        if !hotKey.register(previews.settings.shortcut) {
            openSetup(message: "This shortcut is unavailable. Choose another shortcut.")
        } else if saved == nil { openSetup() }
        _ = recordKey.register(.record)
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func add(_ label: String, _ action: Selector, target: AnyObject) {
            menu.addItem(withTitle: label, action: action, keyEquivalent: "").target = target
        }
        add("Capture Region    \(previews.settings.shortcut.label)", #selector(fromMenu), target: self)
        // A screenshot shortcut chosen in an earlier version can hold these keys.
        let recordable = recordKey.register(.record)
        add("Record Region" + (recordable ? "    \(Shortcut.record.label)" : ""), #selector(recordFromMenu), target: self)
        let recent = NSMenu()
        for capture in previews.recent {
            recent.addItem(withTitle: capture.label, action: nil, keyEquivalent: "").submenu = previews.actions(for: capture)
        }
        if previews.recent.isEmpty { recent.addItem(withTitle: "No captures this session", action: nil, keyEquivalent: "") }
        menu.addItem(withTitle: "Recent Captures", action: nil, keyEquivalent: "").submenu = recent
        add("Open Captures Folder", #selector(openFolder), target: self)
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

    @objc private func recordFromMenu() {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { self.record() }
    }

    private func record() {
        if recorder != nil { stopRecording() } else { startCapture(recording: true) }
    }

    private func startCapture(recording: Bool = false) {
        guard !busy, model?.recording != true else { return }
        guard CGPreflightScreenCaptureAccess() else {
            openSetup(message: "Allow screen access to capture or record.")
            return
        }
        setup?.orderOut(nil)
        busy = true
        Task {
            do {
                let target = try await capture.select(recording: recording, shadow: previews.settings.windowShadow)
                busy = false
                if case .image(let image) = target { previews.add(image) }
                else if let target { try await record(target) }
            } catch {
                busy = false
                if !CGPreflightScreenCaptureAccess() { openSetup(message: "Check screen access, then retry.") }
                else { NSAlert(error: error).runModal() }
            }
            if quitting { NSApp.reply(toApplicationShouldTerminate: true) }
        }
    }

    private func record(_ target: CaptureTarget) async throws {
        let recorder = Recorder()
        self.recorder = recorder
        showRecording()
        defer {
            self.recorder = nil
            saving = false
            showRecording()
        }
        // Let the selection overlay leave the screen first.
        try await Task.sleep(for: .milliseconds(100))
        if let file = try await recorder.record(target, to: previews.settings.folder, shadow: previews.settings.windowShadow), !quitting {
            try await previews.add(movie: file)
        }
    }

    @objc private func stopRecording() {
        guard let recorder, !saving else { return }
        saving = true
        showRecording()
        recorder.stop()
    }

    // While recording, the menu bar icon turns red and one click stops.
    private func showRecording() {
        let label = recorder == nil ? "CleanSnap" : saving ? "Saving recording…" : "Stop recording"
        let red = NSImage(systemSymbolName: "stop.circle.fill", accessibilityDescription: label)?
            .withSymbolConfiguration(.init(pointSize: 16, weight: .semibold).applying(.init(paletteColors: [.white, .systemRed])))
        status.button?.image = recorder == nil ? mark : red
        status.button?.toolTip = label
        status.button?.isEnabled = !saving
        status.menu = recorder == nil ? menu : nil
        status.button?.target = self
        status.button?.action = recorder == nil ? nil : #selector(stopRecording)
    }

    // Finish the file before quitting.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard recorder != nil else { return .terminateNow }
        quitting = true
        stopRecording()
        return .terminateLater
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
