import SwiftUI
import UniformTypeIdentifiers

@MainActor
struct MarkupEditor: View {
    private enum Tool: String {
        case pen = "Pen", circle = "Circle", text = "Text", erase = "Erase", restore = "Restore", pan = "Pan"
    }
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
    @State private var removing = false
    @State private var cutout: CGImage?
    @State private var diameter: CGFloat = 24
    @State private var pointer: CGPoint?
    @State private var viewport: MarkupViewport
    @State private var panStart: CGSize?
    @State private var pinchStart: MarkupViewport?
    @State private var preferredFormat: ImageExport
    @State private var encodings: [ImageExport: Data] = [:]
    @State private var message: String?
    @State private var saved: URL?

    private var brushing: Bool { tool == .erase || tool == .restore }
    private var editingEdges: Bool { brushing || tool == .pan }
    private var undoIndex: Int? { marks.lastIndex { $0.isEdge == editingEdges } }
    private var artwork: Markup { Markup(image: capture.source, marks: marks, cutout: cutout) }
    private var choices: [ImageExport] { cutout == nil ? ImageExport.choices : [.png] }
    private var format: ImageExport { cutout == nil ? preferredFormat : .png }

    init(capture: Capture, folder: URL) {
        self.capture = capture
        self.folder = folder
        _viewport = State(initialValue: MarkupViewport(pixels: capture.image.size))
        _preferredFormat = State(initialValue: capture.format)
    }

    var body: some View {
        VStack(spacing: 13) {
            toolbar
            if cutout != nil { edgeTools }
            GeometryReader { geometry in
                Markup(image: capture.source, marks: marks + [draft].compactMap { $0 }, cutout: cutout,
                       previewRect: viewport.imageRect)
                    .equatable()
                    .frame(width: viewport.size.width, height: viewport.size.height)
                    .background { if cutout != nil { checkerboard } }
                    .overlay(alignment: .topLeading) {
                        if brushing, panStart == nil, let pointer {
                            let size = diameter * viewport.scale
                            Circle().stroke(.black, lineWidth: 3).overlay(Circle().stroke(.white))
                                .frame(width: size, height: size).position(pointer).allowsHitTesting(false)
                        }
                    }
                    .contentShape(Rectangle()).clipped().allowsHitTesting(!removing)
                    .onContinuousHover { phase in
                        if case .active(let point) = phase, brushing { pointer = point }
                        else { pointer = nil }
                    }
                    .gesture(drag)
                    .gesture(pinch)
                    .position(x: geometry.size.width / 2, y: geometry.size.height / 2)
                    .onChange(of: geometry.size, initial: true) { _, size in viewport.resize(size) }
            }
            .padding(7)
            .background(Color(rgb: 0x040911), in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color(rgb: 0x263348)))
            formats
            HStack {
                if removing { Text("Removing background…") }
                else if let message { Text(message).lineLimit(1).truncationMode(.middle) }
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
        .padding(.vertical, 14).padding(.horizontal, 16).frame(minWidth: 730, minHeight: 380)
        .background(Color.ink).foregroundStyle(.white).tint(.snap).preferredColorScheme(.dark)
        .task(id: removing) {
            guard removing else { return }
            do {
                let subject = try await Markup.foreground(of: capture.source)
                try Task.checkCancellation()
                if let subject {
                    encodings.removeAll()
                    cutout = subject
                    tool = .erase
                } else { message = "No subject found. Try a closer capture." }
            } catch {
                if !Task.isCancelled { message = "Could not remove background: \(error.localizedDescription)" }
            }
            if !Task.isCancelled { removing = false }
        }
        .task(id: artwork) {
            message = nil
            do {
                if !marks.isEmpty { try await Task.sleep(for: .milliseconds(200)) }
                guard let pixels = artwork.pixels else { throw CocoaError(.fileWriteUnknown) }
                let options = try await ImageExport.measure(pixels, formats: choices)
                try Task.checkCancellation()
                encodings = options
            } catch {
                if !Task.isCancelled { message = "Could not encode image: \(error.localizedDescription)" }
            }
        }
    }

    private var checkerboard: some View {
        Canvas { context, size in
            var squares = Path()
            for y in stride(from: 0.0, to: size.height, by: 24) {
                for x in stride(from: 0.0, to: size.width, by: 24) {
                    squares.addRect(CGRect(x: x, y: y, width: 12, height: 12))
                    squares.addRect(CGRect(x: x + 12, y: y + 12, width: 12, height: 12))
                }
            }
            context.fill(squares, with: .color(Color(rgb: 0x607189)))
        }.background(Color(rgb: 0x506077))
    }

    private func tools(_ options: [Tool]) -> some View {
        ForEach(options, id: \.self) { choice in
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
    }

    private var edgeTools: some View {
        HStack(spacing: 6) {
            Text("Edge brush").foregroundStyle(Color(rgb: 0xb5c4d8)).padding(.trailing, 6)
            tools([.erase, .restore])
            Text("Size").foregroundStyle(Color(rgb: 0xb5c4d8)).padding(.leading, 12)
            Slider(value: $diameter, in: 1...128, step: 1).frame(maxWidth: 150).accessibilityLabel("Brush diameter in pixels")
            Text(verbatim: "\(Int(diameter)) px").fixedSize()
            Spacer(minLength: 6)
            Button("−") { viewport.magnify(to: viewport.zoom / 2) }
                .keyboardShortcut("-").disabled(viewport.zoom == 1).accessibilityLabel("Zoom out").help("Zoom out (⌘−)")
            Text("\(viewport.zoom, format: .number.precision(.fractionLength(0...1)))×").monospacedDigit().frame(width: 42)
            Button("+") { viewport.magnify(to: viewport.zoom * 2) }
                .keyboardShortcut("=").disabled(viewport.zoom == 16).accessibilityLabel("Zoom in").help("Zoom in (⌘=), or pinch on the preview")
            Button("Fit") { viewport.magnify(to: 1) }
                .keyboardShortcut("0").disabled(viewport.zoom == 1).help("Fit the whole image (⌘0)")
            tools([.pan]).disabled(viewport.zoom == 1).opacity(viewport.zoom == 1 ? 0.45 : 1)
                .help("Drag to move the view, or hold Option while dragging with a brush")
        }
        .buttonStyle(SnapButton()).disabled(draft != nil || panStart != nil)
        .onChange(of: viewport.zoom) { _, zoom in if zoom == 1 && tool == .pan { tool = .erase } }
    }

    private var toolbar: some View {
        HStack(spacing: 6) {
            tools([.pen, .circle, .text])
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
                guard let undoIndex else { return }
                encodings.removeAll()
                marks.remove(at: undoIndex)
            }
            .keyboardShortcut("z").buttonStyle(SnapButton()).disabled(undoIndex == nil || draft != nil)
            .help(editingEdges ? "Undo last brush stroke" : "Undo last mark")
            Button(cutout == nil ? "Remove background" : "Restore background") {
                if cutout == nil { removing = true }
                else {
                    encodings.removeAll()
                    cutout = nil
                    viewport.magnify(to: 1)
                    if editingEdges { tool = .pen }
                }
            }
            .buttonStyle(SnapButton()).fixedSize().disabled(removing || draft != nil).padding(.leading, 6)
            .help("Keep the subject and make the background transparent. Marks stay visible.")
            if tool == .text {
                TextField("Type, then click", text: $label).textFieldStyle(.roundedBorder)
                    .focused($typing).onAppear { typing = true }.padding(.leading, 6)
            } else {
                Spacer()
                Text(verbatim: "\(capture.source.width) × \(capture.source.height) px").foregroundStyle(Color(rgb: 0xa6b5c9))
            }
        }
    }

    private var pinch: some Gesture {
        MagnifyGesture().onChanged { value in
            guard cutout != nil, draft == nil, panStart == nil else { return }
            var start = pinchStart ?? viewport
            if pinchStart == nil { pinchStart = start }
            start.magnify(to: start.zoom * value.magnification, around: value.startAnchor)
            viewport = start
        }.onEnded { _ in pinchStart = nil }
    }

    private var drag: some Gesture {
        DragGesture(minimumDistance: 0).onChanged { drag in
            if panStart == nil, draft == nil, cutout != nil, tool == .pan || NSEvent.modifierFlags.contains(.option) {
                panStart = viewport.offset
            }
            if brushing { pointer = drag.location }
            if let panStart {
                viewport.move(to: CGSize(width: panStart.width + drag.translation.width,
                                         height: panStart.height + drag.translation.height))
                return
            }
            draft = mark(drag)
        }.onEnded { drag in
            if panStart != nil { panStart = nil; return }
            defer { draft = nil }
            guard let next = mark(drag) else { typing = tool == .text; return }
            typing = false
            encodings.removeAll()
            marks.append(next)
        }
    }

    private func mark(_ drag: DragGesture.Value) -> Mark? {
        let a = viewport.pixel(drag.startLocation), b = viewport.pixel(drag.location)
        let color = colors[ink].1
        switch tool {
        case .pan: return nil
        case .pen, .erase, .restore:
            var path = Path()
            switch draft {
            case .stroke(let previous, _), .edge(let previous, _, _): path = previous
            default: path.move(to: a)
            }
            path.addLine(to: b)
            if brushing { return .edge(path, diameter: diameter, restore: tool == .restore) }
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
            ForEach(choices, id: \.self) { option in
                let selected = option == format
                Button { if cutout == nil { preferredFormat = option }; message = nil } label: {
                    HStack(alignment: .firstTextBaseline, spacing: 6) {
                        Text(cutout == nil ? option.label : "Transparent PNG").fontWeight(.semibold)
                        Text(encodings[option].map { ByteCountFormatter.string(fromByteCount: Int64($0.count), countStyle: .file) } ?? "…")
                            .font(.system(size: 12))
                    }
                    .frame(maxWidth: .infinity, minHeight: 33)
                    .foregroundStyle(selected ? Color.snap : Color.white)
                    .background(selected ? Color(rgb: 0x123655) : Color(rgb: 0x111c30), in: RoundedRectangle(cornerRadius: 7))
                    .overlay(RoundedRectangle(cornerRadius: 7).stroke(selected ? Color.snap : Color(rgb: 0x334155)))
                }
                .buttonStyle(.plain).accessibilityAddTraits(selected ? .isSelected : [])
            }
            Button("Save a copy…", action: save).buttonStyle(SnapButton(primary: true))
                .keyboardShortcut("s").disabled(removing || encodings[format] == nil || draft != nil).padding(.leading, 8)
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
