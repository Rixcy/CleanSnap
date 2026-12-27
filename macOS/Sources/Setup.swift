import SwiftUI
import Carbon.HIToolbox

final class HotKey {
    private var registration: EventHotKeyRef?
    private var handler: EventHandlerRef?
    private var current: Shortcut?
    private let id: EventHotKeyID
    var action: (() -> Void)?

    init(id: UInt32) {
        self.id = EventHotKeyID(signature: 0x43534E50, id: id)
        var type = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, context in
            guard let context else { return OSStatus(eventNotHandledErr) }
            let key = Unmanaged<HotKey>.fromOpaque(context).takeUnretainedValue()
            var pressed = EventHotKeyID()
            GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
                              MemoryLayout<EventHotKeyID>.size, nil, &pressed)
            guard pressed.id == key.id.id else { return OSStatus(eventNotHandledErr) }
            key.action?()
            return noErr
        }, 1, &type, Unmanaged.passUnretained(self).toOpaque(), &handler)
    }

    func register(_ key: Shortcut) -> Bool {
        if current?.code == key.code && current?.modifiers == key.modifiers { return true }
        var next: EventHotKeyRef?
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

extension Color {
    static let ink = Color(rgb: 0x0b1120)
    static let snap = Color(rgb: 0x38bdf8)

    init(rgb: Int) {
        self.init(red: Double(rgb >> 16) / 255, green: Double(rgb >> 8 & 255) / 255, blue: Double(rgb & 255) / 255)
    }
}

struct SnapButton: ButtonStyle {
    @Environment(\.isEnabled) private var enabled
    var primary = false
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size: 13, weight: primary ? .semibold : .regular))
            .foregroundStyle(primary ? Color.ink : .white)
            .frame(minWidth: primary ? 76 : 0, minHeight: 17)
            .padding(.horizontal, 14).padding(.vertical, 8)
            .background(primary ? Color.snap : Color(rgb: 0x1e293b), in: RoundedRectangle(cornerRadius: 7))
            .overlay(RoundedRectangle(cornerRadius: 7).stroke(primary ? Color.snap : Color(rgb: 0x334155)))
            .opacity(!enabled ? 0.45 : configuration.isPressed ? 0.7 : 1)
    }
}

@MainActor
struct SetupView: View {
    @ObservedObject var model: SetupModel
    let firstRun: Bool
    private let steps = ["Capture", "Save folder", "Quick Access"]

    private func hint(_ text: String) -> some View {
        Text(text).font(.system(size: 12.5)).lineSpacing(3)
            .foregroundStyle(Color(rgb: 0xa6b5c9)).fixedSize(horizontal: false, vertical: true)
    }

    private var capture: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("Screenshot shortcut").font(.system(size: 16, weight: .semibold))
            hint("Press the shortcut or choose Capture Region from the CleanSnap menu bar icon. Then drag to select an area, or tap Space and click a window. To record instead, press \(Shortcut.record.label), and press it again to stop.")
            HStack(spacing: 6) {
                Text(model.recording ? "Press shortcut…" : model.draft.shortcut.label)
                    .font(.system(size: 17, weight: .semibold)).foregroundStyle(Color.snap)
                    .fixedSize(horizontal: false, vertical: true)
                Spacer()
                Button(model.recording ? "Cancel" : "Change…") {
                    if model.recording { model.stopRecording() } else { model.record() }
                }
                Button("Default") { model.stopRecording(); model.draft.shortcut = Shortcut(); model.message = "" }
            }
            .padding(12).background(Color.ink, in: RoundedRectangle(cornerRadius: 8))
            .padding(.vertical, 13)
            Label(model.allowed ? "Screen capture allowed" : "Allow screen capture",
                  systemImage: model.allowed ? "checkmark.circle.fill" : "lock")
                .font(.system(size: 15, weight: .semibold))
            if !model.allowed {
                hint("Turn on Screen Recording for CleanSnap in System Settings to take screenshots and record. Your captures stay on this Mac.")
                Button(model.message.isEmpty ? "Open System Settings…" : "Retry access") { model.requestAccess() }
                    .padding(.top, 8)
            } else {
                hint("Your captures stay on this Mac.")
            }
        }
    }

    private var storage: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Captures folder").font(.system(size: 16, weight: .semibold))
            HStack {
                Image(systemName: "folder").foregroundStyle(Color.snap)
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
            .padding(12).background(Color.ink, in: RoundedRectangle(cornerRadius: 8))
            Toggle("Save each screenshot to this folder", isOn: $model.draft.autoSave)
            Toggle("Copy each screenshot to the clipboard", isOn: $model.draft.autoCopy)
            Picker("Screenshot format", selection: $model.draft.jpeg) {
                Text("PNG").tag(false)
                Text("JPEG").tag(true)
            }.pickerStyle(.segmented).tint(Color(rgb: 0x0369a1))
        }
    }

    private var previews: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Preview corner").font(.system(size: 16, weight: .semibold))
            hint("Swipe to the edge to dismiss. Drag into another app or Command-drag to pin.")
            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())]) {
                ForEach(Corner.allCases, id: \.self) { corner in
                    Button { model.draft.corner = corner } label: { Text(corner.rawValue).frame(maxWidth: .infinity) }
                        .buttonStyle(SnapButton(primary: model.draft.corner == corner))
                        .accessibilityAddTraits(model.draft.corner == corner ? .isSelected : [])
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
            if let header = Bundle.main.image(forResource: "SettingsHeader") {
                Image(nsImage: header).resizable().scaledToFit().accessibilityHidden(true)
            }
            HStack(spacing: 8) {
                ForEach(steps.indices, id: \.self) { i in
                    if i > 0 { Rectangle().fill(Color(rgb: 0x334155)).frame(height: 1) }
                    Text("\(i + 1)").font(.system(size: 12, weight: .bold)).frame(width: 22, height: 22)
                        .foregroundStyle(model.page == i ? Color.ink : Color(rgb: 0xa6b5c9))
                        .background(model.page == i ? Color.snap : Color(rgb: 0x1e293b), in: Circle())
                    Text(steps[i]).font(.system(size: 13, weight: .semibold)).fixedSize()
                        .foregroundStyle(model.page == i ? .white : Color(rgb: 0xa6b5c9))
                        .accessibilityAddTraits(model.page == i ? .isSelected : [])
                }
            }.padding(.horizontal, 24).padding(.vertical, 16)
            VStack(alignment: .leading, spacing: 12) {
                if model.page == 0 { capture } else if model.page == 1 { storage } else { previews }
                if !model.message.isEmpty { Text(model.message).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true) }
            }
            .padding(19).frame(maxWidth: .infinity, minHeight: 264, alignment: .topLeading)
            .background(Color(rgb: 0x111827), in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color(rgb: 0x263348)))
            .padding(.horizontal, 18)
            HStack {
                if firstRun { Button("Use Defaults") { model.advance(defaults: true) } }
                Spacer()
                if model.page > 0 { Button("Back") { model.page -= 1 } }
                Button(model.page == 2 ? "Save" : "Next →") { model.advance() }.buttonStyle(SnapButton(primary: true))
            }.padding(18)
        }
        .buttonStyle(SnapButton()).foregroundStyle(.white).tint(.snap).preferredColorScheme(.dark)
        .frame(width: 560).fixedSize(horizontal: false, vertical: true).background(Color.ink)
        .onDisappear { model.stopRecording() }
    }
}
