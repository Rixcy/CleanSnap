import SwiftUI
import UniformTypeIdentifiers

@MainActor
struct MarkupEditor: View {
    private enum Tool: String, CaseIterable { case pen = "Pen", circle = "Circle", text = "Text" }
    private let colors = [("Red", Color(rgb: 0xff445d)), ("Yellow", Color(rgb: 0xffd443)),
                          ("Blue", Color(rgb: 0x29b6ff)), ("White", Color.white)]
    private let capture: Capture
    private let folder: URL
    @State private var tool = Tool.pen
    @State private var ink = 0
    @State private var label = ""
    @FocusState private var typing: Bool
    @State private var marks: [Mark] = []
    @State private var draft: Mark?
    @State private var format: ImageExport
    @State private var encodings: [ImageExport: Data] = [:]
    @State private var message: String?
    @State private var saved: URL?

    init(capture: Capture, folder: URL) {
        self.capture = capture
        self.folder = folder
        _format = State(initialValue: capture.format)
    }

    var body: some View {
        VStack(spacing: 13) {
            toolbar
            GeometryReader { geometry in
                Markup(image: capture.source, marks: marks + [draft].compactMap { $0 })
                    .contentShape(Rectangle()).clipped()
                    .gesture(DragGesture(minimumDistance: 0)
                        .onChanged { draft = mark($0, in: geometry.size) }
                        .onEnded { drag in
                            defer { draft = nil }
                            guard let next = mark(drag, in: geometry.size) else {
                                typing = tool == .text
                                return
                            }
                            typing = false
                            encodings.removeAll()
                            marks.append(next)
                        })
            }
            .aspectRatio(capture.image.size, contentMode: .fit)
            .frame(maxWidth: .infinity, maxHeight: .infinity).padding(7)
            .background(Color(rgb: 0x040911), in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color(rgb: 0x263348)))
            formats
            HStack {
                if let message { Text(message).lineLimit(1).truncationMode(.middle) }
                else if let bytes = encodings[format]?.count {
                    Text("\(format.label)  ·  \(bytes.formatted()) bytes  ·  Original stays unchanged")
                } else { Text("Measuring file sizes…") }
                Spacer()
                if let saved {
                    Button("Show copy in Finder") { NSWorkspace.shared.activateFileViewerSelecting([saved]) }
                        .buttonStyle(.link)
                }
            }
            .font(.system(size: 12)).foregroundStyle(Color(rgb: 0xb5c4d8)).frame(height: 18)
        }
        .padding(.vertical, 14).padding(.horizontal, 16).frame(minWidth: 670, minHeight: 380)
        .background(Color.ink).foregroundStyle(.white).tint(.snap).preferredColorScheme(.dark)
        .task(id: marks) {
            message = nil
            do {
                if !marks.isEmpty { try await Task.sleep(for: .milliseconds(200)) }
                guard let pixels = Markup(image: capture.source, marks: marks).pixels else { throw CocoaError(.fileWriteUnknown) }
                let options = try await ImageExport.measure(pixels)
                try Task.checkCancellation()
                encodings = options
            } catch {
                if !Task.isCancelled { message = "Could not encode image: \(error.localizedDescription)" }
            }
        }
    }

    private var toolbar: some View {
        HStack(spacing: 6) {
            ForEach(Tool.allCases, id: \.self) { choice in
                let selected = tool == choice
                Button { tool = choice } label: {
                    Text(choice.rawValue).frame(width: 60, height: 32)
                        .foregroundStyle(selected ? Color.snap : Color.white)
                        .background(selected ? Color(rgb: 0x123655) : Color(rgb: 0x1e293b), in: RoundedRectangle(cornerRadius: 7))
                        .overlay(RoundedRectangle(cornerRadius: 7).stroke(selected ? Color.snap : Color(rgb: 0x334155)))
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain).accessibilityAddTraits(selected ? .isSelected : [])
            }
            HStack(spacing: 4) {
                ForEach(colors.indices, id: \.self) { i in
                    Button { ink = i } label: {
                        Circle().fill(colors[i].1).frame(width: 18, height: 18).padding(5)
                            .overlay(Circle().stroke(.white, lineWidth: ink == i ? 2 : 0))
                            .contentShape(Circle())
                    }
                    .buttonStyle(.plain).accessibilityLabel(colors[i].0)
                    .accessibilityAddTraits(ink == i ? .isSelected : [])
                }
            }.padding(.horizontal, 10)
            Button("Undo") {
                encodings.removeAll()
                marks.removeLast()
            }
            .keyboardShortcut("z").buttonStyle(SnapButton()).disabled(marks.isEmpty || draft != nil)
            if tool == .text {
                TextField("Type, then click to place", text: $label).textFieldStyle(.roundedBorder)
                    .focused($typing).onAppear { typing = true }.padding(.leading, 6)
            } else {
                Spacer()
                Text(verbatim: "\(capture.source.width) × \(capture.source.height) px").foregroundStyle(Color(rgb: 0xa6b5c9))
            }
        }
    }

    private func mark(_ drag: DragGesture.Value, in size: CGSize) -> Mark? {
        let scale = CGAffineTransform(scaleX: capture.image.size.width / size.width, y: capture.image.size.height / size.height)
        let a = drag.startLocation.applying(scale), b = drag.location.applying(scale)
        let color = colors[ink].1
        switch tool {
        case .pen:
            var path = Path()
            if case .stroke(let previous, _) = draft { path = previous }
            else { path.move(to: a) }
            path.addLine(to: b)
            return .stroke(path, color)
        case .circle:
            let rect = CGRect(x: a.x, y: a.y, width: b.x - a.x, height: b.y - a.y).standardized
            return rect.isEmpty ? nil : .stroke(Path(ellipseIn: rect), color)
        case .text:
            let text = label.trimmingCharacters(in: .whitespacesAndNewlines)
            return text.isEmpty ? nil : .text(text, b, color)
        }
    }

    private var formats: some View {
        HStack(spacing: 7) {
            ForEach(ImageExport.choices, id: \.self) { option in
                let selected = option == format
                Button { format = option; message = nil } label: {
                    VStack(spacing: 3) {
                        Text(option.label).fontWeight(.semibold)
                        Text(encodings[option].map { ByteCountFormatter.string(fromByteCount: Int64($0.count), countStyle: .file) } ?? "…")
                            .font(.system(size: 12))
                    }
                    .frame(maxWidth: .infinity, minHeight: 54)
                    .foregroundStyle(selected ? Color.snap : Color.white)
                    .background(selected ? Color(rgb: 0x123655) : Color(rgb: 0x111c30), in: RoundedRectangle(cornerRadius: 7))
                    .overlay(RoundedRectangle(cornerRadius: 7).stroke(selected ? Color.snap : Color(rgb: 0x334155)))
                }
                .buttonStyle(.plain).accessibilityAddTraits(selected ? .isSelected : [])
            }
            Button("Save a copy…", action: save).buttonStyle(SnapButton(primary: true))
                .keyboardShortcut("s").disabled(encodings[format] == nil || draft != nil).padding(.leading, 8)
        }
    }

    private func save() {
        guard let data = encodings[format] else { return }
        let panel = NSSavePanel()
        panel.title = "Save a copy"
        panel.allowedContentTypes = [format == .png ? .png : .jpeg]
        panel.canCreateDirectories = true
        let directory = capture.file?.deletingLastPathComponent() ?? folder
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        panel.directoryURL = directory
        let base = (capture.file?.deletingPathExtension().lastPathComponent ?? "CleanSnap") + " - edited"
        let ext = format == .png ? "png" : "jpg"
        var name = "\(base).\(ext)", index = 2
        while FileManager.default.fileExists(atPath: directory.appendingPathComponent(name).path) {
            name = "\(base) (\(index)).\(ext)"
            index += 1
        }
        panel.nameFieldStringValue = name
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            try data.write(to: url, options: .withoutOverwriting)
            saved = url
            message = "Saved \(url.lastPathComponent)"
        } catch { NSAlert(error: error).runModal() }
    }
}
