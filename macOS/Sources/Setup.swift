import SwiftUI
import Carbon.HIToolbox

final class HotKey {
    private var registration: EventHotKeyRef?
    private var handler: EventHandlerRef?
    private var current: Shortcut?
    var action: (() -> Void)?

    init() {
        var type = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, _, context in
            guard let context else { return OSStatus(eventNotHandledErr) }
            let key = Unmanaged<HotKey>.fromOpaque(context).takeUnretainedValue()
            key.action?()
            return noErr
        }, 1, &type, Unmanaged.passUnretained(self).toOpaque(), &handler)
    }

    func register(_ key: Shortcut) -> Bool {
        if current?.code == key.code && current?.modifiers == key.modifiers { return true }
        var next: EventHotKeyRef?
        let id = EventHotKeyID(signature: 0x43534E50, id: 1)
        guard handler != nil, RegisterEventHotKey(key.code, key.modifiers, id, GetApplicationEventTarget(),
                                                OptionBits(kEventHotKeyExclusive), &next) == noErr else { return false }
        if let registration { UnregisterEventHotKey(registration) }
        registration = next
        current = key
        return true
    }

    deinit {
        if let registration { UnregisterEventHotKey(registration) }
        if let handler { RemoveEventHandler(handler) }
    }
}

@MainActor
final class SetupModel: ObservableObject {
    @Published var draft: Settings
    @Published var page = 0
    @Published var message = ""
    @Published var allowed = CGPreflightScreenCaptureAccess()
    @Published var recording = false
    private var monitor: Any?
    var save: ((Settings) -> String?)?

    init(settings: Settings) { draft = settings }

    func stopRecording() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        recording = false
    }

    func record() {
        stopRecording()
        recording = true
        message = ""
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self else { return event }
            if event.keyCode == 53 { self.stopRecording(); return nil }
            let flags: [(NSEvent.ModifierFlags, Int, String)] = [
                (.control, controlKey, "Control"), (.option, optionKey, "Option"),
                (.shift, shiftKey, "Shift"), (.command, cmdKey, "Command")
            ]
            let active = flags.filter { event.modifierFlags.contains($0.0) }
            guard !event.modifierFlags.intersection([.control, .option, .command]).isEmpty,
                  let letter = event.charactersIgnoringModifiers?.uppercased(), letter.count == 1,
                  letter.first?.isLetter == true || letter.first?.isNumber == true else {
                self.message = "Use Control, Option or Command with a letter or number."
                return nil
            }
            self.draft.shortcut = Shortcut(code: UInt32(event.keyCode),
                modifiers: active.reduce(UInt32(0)) { $0 | UInt32($1.1) },
                label: (active.map { $0.2 } + [letter]).joined(separator: " + "))
            self.message = ""
            self.stopRecording()
            return nil
        }
    }

    func requestAccess() {
        allowed = CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess()
        if !allowed {
            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture")!)
            message = "Allow CleanSnap, then retry. If macOS asks, quit and reopen CleanSnap."
        } else { message = "" }
    }

    func advance(defaults: Bool = false) {
        stopRecording()
        message = ""
        if !CGPreflightScreenCaptureAccess() {
            page = 0
            requestAccess()
            guard allowed else { return }
        }
        if !defaults && page < 2 { page += 1; return }
        if defaults { draft = Settings() }
        if let error = save?(draft) { page = 0; message = error }
    }
}

private extension Color {
    init(rgb: Int) {
        self.init(red: Double(rgb >> 16) / 255, green: Double(rgb >> 8 & 255) / 255, blue: Double(rgb & 255) / 255)
    }
}

private struct SetupButton: ButtonStyle {
    var primary = false
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size: 13, weight: primary ? .semibold : .regular))
            .frame(minWidth: primary ? 90 : 0, minHeight: 16)
            .padding(.horizontal, 14).padding(.vertical, 8)
            .background(Color(rgb: primary ? 0x0369a1 : 0x1e293b), in: RoundedRectangle(cornerRadius: 7))
            .overlay(RoundedRectangle(cornerRadius: 7).stroke(Color(rgb: primary ? 0x38bdf8 : 0x334155)))
            .opacity(configuration.isPressed ? 0.7 : 1)
    }
}

@MainActor
struct SetupView: View {
    @ObservedObject var model: SetupModel
    let firstRun: Bool
    private let steps = ["1. Capture", "2. Save Folder", "3. Quick Access"]
    private let accent = Color(rgb: 0x38bdf8)

    private func hint(_ text: String) -> some View {
        Text(text).font(.system(size: 12.5)).lineSpacing(3)
            .foregroundStyle(Color(rgb: 0xa6b5c9)).fixedSize(horizontal: false, vertical: true)
    }

    private var capture: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("Choose your capture shortcut").font(.system(size: 16, weight: .semibold))
            hint("Press this shortcut or choose Capture Region from the CleanSnap menu bar icon. Then drag to select an area.")
            HStack(spacing: 6) {
                Text(model.recording ? "Press shortcut…" : model.draft.shortcut.label)
                    .font(.system(size: 18, weight: .bold)).foregroundStyle(accent).minimumScaleFactor(0.7)
                Spacer()
                Button(model.recording ? "Cancel" : "Change…") {
                    if model.recording { model.stopRecording() } else { model.record() }
                }
                Button("Default") { model.stopRecording(); model.draft.shortcut = Shortcut(); model.message = "" }
            }
            .padding(14).background(Color(rgb: 0x1e293b), in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color(rgb: 0x334155)))
            .padding(.vertical, 13)
            Text(model.allowed ? "Screen capture allowed" : "Allow screen capture").font(.system(size: 16, weight: .semibold))
            if !model.allowed {
                hint("macOS needs your permission before CleanSnap can take screenshots. Turn on Screen Recording for CleanSnap in System Settings. Your captures stay on this Mac.")
                Button(model.message.isEmpty ? "Open System Settings…" : "Retry access") { model.requestAccess() }
                    .padding(.top, 8)
            } else {
                hint("Your captures stay on this Mac.")
            }
        }
    }

    private var storage: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Save your screenshots").font(.system(size: 16, weight: .semibold))
            HStack {
                Text(model.draft.folder.path).lineLimit(2).truncationMode(.middle)
                Spacer()
                Button("Choose…") {
                    let panel = NSOpenPanel()
                    panel.canChooseDirectories = true
                    panel.canChooseFiles = false
                    panel.canCreateDirectories = true
                    panel.directoryURL = model.draft.folder
                    if panel.runModal() == .OK, let folder = panel.url { model.draft.folder = folder }
                }
            }
            Toggle("Save each capture to this folder", isOn: $model.draft.autoSave)
            Toggle("Copy each capture to the clipboard", isOn: $model.draft.autoCopy)
            Picker("File format", selection: $model.draft.jpeg) {
                Text("PNG").tag(false)
                Text("JPEG").tag(true)
            }.pickerStyle(.segmented)
        }
    }

    private var previews: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Choose a preview corner").font(.system(size: 16, weight: .semibold))
            hint("Swipe toward the edge to dismiss. Drag inward into another app. Command-drag to pin.")
            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())]) {
                ForEach(Corner.allCases, id: \.self) { corner in
                    Button { model.draft.corner = corner } label: { Text(corner.rawValue).frame(maxWidth: .infinity) }
                        .buttonStyle(SetupButton(primary: model.draft.corner == corner))
                }
            }
            Picker("Dismiss previews", selection: $model.draft.timeout) {
                Text("Manually").tag(0)
                ForEach([5, 10, 30, 60], id: \.self) { Text("\($0) seconds").tag($0) }
            }
            Toggle("Open CleanSnap at login", isOn: $model.draft.login)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 14) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 46, height: 46)
                VStack(alignment: .leading, spacing: 2) {
                    Text(firstRun ? "Welcome to CleanSnap" : "CleanSnap Settings").font(.system(size: 22, weight: .bold))
                    hint("Set up your shortcut, save folder and preview corner.")
                }
            }.padding(.bottom, 16)
            HStack(spacing: 8) {
                ForEach(steps.indices, id: \.self) { i in
                    Text(steps[i]).font(.system(size: 12, weight: .semibold)).frame(maxWidth: .infinity, minHeight: 30)
                        .background(Color(rgb: model.page == i ? 0x0369a1 : 0x1e293b), in: RoundedRectangle(cornerRadius: 6))
                        .overlay(RoundedRectangle(cornerRadius: 6).stroke(model.page == i ? accent : Color(rgb: 0x334155)))
                }
            }.padding(.bottom, 18)
            VStack(alignment: .leading, spacing: 12) {
                if model.page == 0 { capture } else if model.page == 1 { storage } else { previews }
                if !model.message.isEmpty { Text(model.message).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true) }
            }
            .padding(19).frame(maxWidth: .infinity, minHeight: 304, alignment: .topLeading)
            .background(Color(rgb: 0x111827), in: RoundedRectangle(cornerRadius: 10))
            .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color(rgb: 0x1f2937)))
            HStack {
                if firstRun { Button("Use Defaults") { model.advance(defaults: true) } }
                Spacer()
                if model.page > 0 { Button("Back") { model.page -= 1 } }
                Button(model.page == 2 ? "Save" : "Next →") { model.advance() }.buttonStyle(SetupButton(primary: true))
            }.padding(.top, 18)
        }
        .buttonStyle(SetupButton()).foregroundStyle(.white).preferredColorScheme(.dark)
        .padding(.horizontal, 26).padding(.top, 22).padding(.bottom, 24)
        .frame(width: 560).background(Color(rgb: 0x0b1120))
        .onDisappear { model.stopRecording() }
    }
}
