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
        if recording { message = "" }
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
            self.accept(Shortcut(code: UInt32(event.keyCode),
                modifiers: active.reduce(UInt32(0)) { $0 | UInt32($1.1) },
                label: (active.map { $0.2 } + [letter]).joined(separator: " + ")))
            return nil
        }
    }

    func accept(_ shortcut: Shortcut) {
        guard shortcut.code != Shortcut.record.code || shortcut.modifiers != Shortcut.record.modifiers else {
            message = "That shortcut starts and stops recordings. Choose another one."
            return
        }
        draft.shortcut = shortcut
        stopRecording()
    }

    func requestAccess() {
        stopRecording()
        allowed = CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess()
        if !allowed {
            NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture")!)
            message = "Allow CleanSnap, then retry. If macOS asks, quit and reopen CleanSnap."
        } else { message = "" }
    }

    func advance(defaults: Bool = false) {
        stopRecording()
        message = ""
        allowed = CGPreflightScreenCaptureAccess()
        if !allowed {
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

// Keep keyboard navigation, but follow the button's rounded edge instead of the rectangular system ring.
private struct SetupButton: ViewModifier {
    var primary = false
    @FocusState private var focused: Bool
    @State private var hovered = false
    @Environment(\.isEnabled) private var enabled

    func body(content: Content) -> some View {
        content
            .buttonStyle(SnapButton(primary: primary))
            .focused($focused)
            .focusEffectDisabled()
            .overlay {
                RoundedRectangle(cornerRadius: 7)
                    .fill(.white.opacity(enabled && hovered ? 0.08 : 0))
                    .strokeBorder(primary ? Color.white : Color.snap, lineWidth: focused ? 2 : 0)
                    .allowsHitTesting(false)
            }
            .onHover { hovered = $0 }
    }
}

@MainActor
struct SetupView: View {
    @ObservedObject var model: SetupModel
    let firstRun: Bool
    private let steps = ["Capture", "Save folder", "Quick Access"]
    private let muted = Color(rgb: 0xa6b5c9)
    private let divider = Color(rgb: 0x2b394f)

    private func hint(_ text: String) -> some View {
        Text(text).font(.system(size: 13)).lineSpacing(2)
            .foregroundStyle(muted).fixedSize(horizontal: false, vertical: true)
    }

    private func heading(_ title: String, _ detail: String) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(title).font(.system(size: 17, weight: .semibold)).accessibilityAddTraits(.isHeader)
            if model.message.isEmpty {
                hint(detail)
            } else {
                Label(model.message, systemImage: "exclamationmark.circle")
                    .foregroundStyle(Color(rgb: 0xfbbf67)).fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    private func shortcutRow(_ title: String, icon: String, shortcut: Shortcut, listening: Bool = false) -> some View {
        HStack(spacing: 8) {
            Image(systemName: icon).foregroundStyle(Color.snap).frame(width: 18).accessibilityHidden(true)
            Text(title).fontWeight(.medium).frame(width: 86, alignment: .leading)
            if listening {
                Text("Press new shortcut…").foregroundStyle(Color.snap)
            } else {
                let keys = shortcut.label.components(separatedBy: " + ")
                let symbols = ["Control": "⌃", "Option": "⌥", "Shift": "⇧", "Command": "⌘"]
                HStack(spacing: 4) {
                    ForEach(keys, id: \.self) { key in
                        Text(keys.count > 3 ? symbols[key] ?? key : key).font(.system(size: 12, weight: .medium))
                            .padding(.horizontal, 7).frame(minWidth: 25, minHeight: 25)
                            .background(Color(rgb: 0x202e43), in: RoundedRectangle(cornerRadius: 5))
                            .overlay(RoundedRectangle(cornerRadius: 5).stroke(Color(rgb: 0x3b4b63)))
                    }
                }.fixedSize().accessibilityElement(children: .ignore).accessibilityLabel(shortcut.label)
            }
        }
    }

    private var capture: some View {
        VStack(alignment: .leading, spacing: 16) {
            heading("Capture shortcuts", model.recording ? "Press a shortcut, or press Escape to cancel."
                    : "Drag to select an area, or press Space and click a window.")
            VStack(spacing: 0) {
                HStack(spacing: 8) {
                    shortcutRow("Screenshot", icon: "camera", shortcut: model.draft.shortcut, listening: model.recording)
                    Spacer(minLength: 0)
                    Button(model.recording ? "Cancel" : "Change…") {
                        if model.recording { model.stopRecording() } else { model.record() }
                    }.modifier(SetupButton()).fixedSize()
                    Button {
                        model.stopRecording()
                        model.draft.shortcut = Shortcut()
                        model.message = ""
                    } label: { Image(systemName: "arrow.counterclockwise") }
                        .modifier(SetupButton()).disabled(model.draft.shortcut == Shortcut() && !model.recording)
                        .help("Restore the default screenshot shortcut").accessibilityLabel("Restore default shortcut")
                }.frame(minHeight: 51)
                divider.frame(height: 1)
                HStack {
                    shortcutRow("Recording", icon: "video", shortcut: .record)
                    Spacer()
                    hint("Press again to stop")
                }.frame(minHeight: 48)
            }
            .padding(.horizontal, 13).background(Color.ink, in: RoundedRectangle(cornerRadius: 10))
            Toggle("Add a shadow to window captures", isOn: $model.draft.windowShadow)
                .help("Add a light background and soft shadow to window screenshots and recordings.")
            divider.frame(height: 1)
            HStack(spacing: 12) {
                VStack(alignment: .leading, spacing: 5) {
                    Label(model.allowed ? "Screen capture allowed" : "Allow screen capture",
                          systemImage: model.allowed ? "checkmark.circle.fill" : "lock.fill")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(model.allowed ? Color(rgb: 0x5ee3ab) : Color(rgb: 0xfbbf67))
                    if !model.allowed { hint("Turn on Screen Recording for CleanSnap in System Settings.") }
                }
                Spacer(minLength: 0)
                if model.allowed {
                    hint("Your captures stay on this Mac.")
                } else {
                    Button("Open System Settings…") { model.requestAccess() }.modifier(SetupButton()).fixedSize()
                }
            }
        }
    }

    private var storage: some View {
        VStack(alignment: .leading, spacing: 16) {
            heading("Captures folder", "Recordings always save here, even when screenshot auto-save is off.")
            HStack {
                Image(systemName: "folder.fill").font(.system(size: 17)).foregroundStyle(Color.snap)
                Text(model.draft.folder.path).lineLimit(2).truncationMode(.middle).help(model.draft.folder.path)
                Spacer(minLength: 0)
                Button("Choose…") {
                    let panel = NSOpenPanel()
                    panel.canChooseDirectories = true
                    panel.canChooseFiles = false
                    panel.canCreateDirectories = true
                    panel.directoryURL = model.draft.folder
                    if panel.runModal() == .OK, let folder = panel.url { model.draft.folder = folder }
                }.modifier(SetupButton()).fixedSize()
            }
            .padding(13).background(Color.ink, in: RoundedRectangle(cornerRadius: 10))
            Toggle("Save each screenshot to this folder", isOn: $model.draft.autoSave)
            Toggle("Copy each screenshot to the clipboard", isOn: $model.draft.autoCopy)
            divider.frame(height: 1)
            HStack {
                Text("Screenshot format")
                Spacer()
                Picker("Screenshot format", selection: $model.draft.jpeg) {
                    Text("PNG").tag(false)
                    Text("JPEG").tag(true)
                }.labelsHidden().pickerStyle(.segmented)
            }
        }
    }

    private var previews: some View {
        VStack(alignment: .leading, spacing: 16) {
            heading("Preview corner", "Drag a preview into another app, Command-drag to pin it, or swipe it away.")
            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())], spacing: 8) {
                ForEach(Corner.allCases, id: \.self) { corner in
                    let selected = model.draft.corner == corner
                    Button { model.draft.corner = corner } label: {
                        HStack(spacing: 9) {
                            Image(systemName: "arrow.\(corner.top ? "up" : "down").\(corner.left ? "left" : "right")")
                                .accessibilityHidden(true)
                            Text(corner.rawValue)
                            Spacer()
                            if selected { Image(systemName: "checkmark").accessibilityHidden(true) }
                        }.padding(.vertical, 3)
                    }
                    .modifier(SetupButton(primary: selected))
                    .accessibilityAddTraits(selected ? .isSelected : [])
                }
            }
            HStack {
                Text("Dismiss previews")
                Spacer()
                Picker("Dismiss previews", selection: $model.draft.timeout) {
                    Text("Manually").tag(0)
                    ForEach([5, 10, 30, 60], id: \.self) { Text("After \($0) seconds").tag($0) }
                }.labelsHidden().fixedSize()
            }
            divider.frame(height: 1)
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
                    if i > 0 { (i <= model.page ? Color.snap.opacity(0.55) : divider).frame(height: 1) }
                    Group {
                        if i < model.page { Image(systemName: "checkmark") }
                        else { Text("\(i + 1)") }
                    }
                    .font(.system(size: 12, weight: .bold)).frame(width: 22, height: 22)
                    .foregroundStyle(model.page == i ? Color.ink : i < model.page ? Color.snap : muted)
                    .background(model.page == i ? Color.snap : Color(rgb: 0x1e293b), in: Circle())
                    .accessibilityHidden(true)
                    Text(steps[i]).font(.system(size: 13, weight: .semibold)).fixedSize()
                        .foregroundStyle(model.page == i ? .white : muted)
                        .accessibilityLabel("Step \(i + 1) of \(steps.count): \(steps[i])")
                        .accessibilityAddTraits(model.page == i ? .isSelected : [])
                }
            }.padding(.horizontal, 24).padding(.vertical, 16)
            Group {
                if model.page == 0 { capture } else if model.page == 1 { storage } else { previews }
            }
            .padding(20).frame(maxWidth: .infinity, minHeight: 282, alignment: .topLeading)
            .background(Color(rgb: 0x111827), in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color(rgb: 0x263348)))
            .padding(.horizontal, 18)
            HStack {
                if firstRun { Button("Use Defaults") { model.advance(defaults: true) }.modifier(SetupButton()) }
                Spacer()
                if model.page > 0 { Button("Back") { model.page -= 1 }.modifier(SetupButton()) }
                Button { model.advance() } label: {
                    HStack(spacing: 7) {
                        Text(model.page == 2 ? "Save" : "Next")
                        Image(systemName: model.page == 2 ? "checkmark" : "arrow.right").accessibilityHidden(true)
                    }
                }.modifier(SetupButton(primary: true)).keyboardShortcut(.defaultAction)
            }.padding(18)
        }
        .foregroundStyle(.white).tint(.snap).preferredColorScheme(.dark)
        .frame(width: 560).fixedSize(horizontal: false, vertical: true).background(Color.ink)
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            let allowed = CGPreflightScreenCaptureAccess()
            if allowed && !model.allowed { model.message = "" }
            model.allowed = allowed
        }
        .onDisappear { model.stopRecording() }
    }
}
