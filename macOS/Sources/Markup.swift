import CoreImage
import SwiftUI
import Vision

enum ImageExport: Hashable {
    case png, jpeg(Int)
    static let choices: [ImageExport] = [.png, .jpeg(92), .jpeg(70), .jpeg(45)]

    var label: String {
        if case .jpeg(let quality) = self { return "JPEG \(quality)%" }
        return "PNG"
    }

    func encode(_ image: CGImage) throws -> Data {
        let bitmap = NSBitmapImageRep(cgImage: image)
        let data: Data?
        switch self {
        case .png: data = bitmap.representation(using: .png, properties: [:])
        case .jpeg(let quality):
            data = bitmap.representation(using: .jpeg, properties: [.compressionFactor: Double(quality) / 100])
        }
        guard let data else { throw CocoaError(.fileWriteUnknown) }
        return data
    }

    // Run the codecs off the main actor. Save uses these same bytes, without a second encoding.
    static func measure(_ image: CGImage, formats: [ImageExport] = choices) async throws -> [ImageExport: Data] {
        var results: [ImageExport: Data] = [:]
        for choice in formats {
            try Task.checkCancellation()
            results[choice] = try autoreleasepool { try choice.encode(image) }
        }
        return results
    }
}

enum Mark: Equatable {
    case stroke(Path, Color)
    case text(String, CGPoint, Color)
    case edge(Path, diameter: CGFloat, restore: Bool)

    var isEdge: Bool {
        if case .edge = self { return true }
        return false
    }
}

// Only the visible area needs a backing canvas, even at 16×. The image and marks
// use the same rectangle, and the brush maps back through its inverse.
struct MarkupViewport {
    let pixels: CGSize
    private(set) var available = CGSize.zero
    private(set) var zoom: CGFloat = 1
    private(set) var offset = CGSize.zero

    var scale: CGFloat { zoom * min(available.width / pixels.width, available.height / pixels.height) }
    var size: CGSize {
        CGSize(width: min(available.width, pixels.width * scale), height: min(available.height, pixels.height * scale))
    }
    var imageRect: CGRect {
        let w = pixels.width * scale, h = pixels.height * scale
        return CGRect(x: (size.width - w) / 2 + offset.width, y: (size.height - h) / 2 + offset.height, width: w, height: h)
    }

    func pixel(_ point: CGPoint) -> CGPoint {
        CGPoint(x: (point.x - imageRect.minX) / scale, y: (point.y - imageRect.minY) / scale)
    }

    mutating func move(to delta: CGSize) {
        let x = (pixels.width * scale - size.width) / 2, y = (pixels.height * scale - size.height) / 2
        offset = CGSize(width: max(-x, min(x, delta.width)), height: max(-y, min(y, delta.height)))
    }

    mutating func resize(_ newSize: CGSize) {
        let old = scale
        available = newSize
        if old > 0 { move(to: CGSize(width: offset.width * scale / old, height: offset.height * scale / old)) }
    }

    mutating func magnify(to value: CGFloat, around anchor: UnitPoint = .center) {
        let x = (anchor.x - 0.5) * size.width, y = (anchor.y - 0.5) * size.height
        let old = zoom
        zoom = min(16, max(1, value))
        move(to: CGSize(width: x + (offset.width - x) * zoom / old, height: y + (offset.height - y) * zoom / old))
    }
}

// The preview and file share one drawing in source pixels, independent of the screen's backing scale.
struct Markup: View, Equatable {
    let image: CGImage
    let marks: [Mark]
    var cutout: CGImage?
    var previewRect: CGRect?

    // Keep the full canvas so existing marks stay in the same place. Vision only sees the capture.
    nonisolated static func foreground(of image: CGImage) async throws -> CGImage? {
        let handler = VNImageRequestHandler(cgImage: image)
        let request = VNGenerateForegroundInstanceMaskRequest()
        try handler.perform([request])
        try Task.checkCancellation()
        guard let mask = request.results?.first, !mask.allInstances.isEmpty else { return nil }
        let buffer = try mask.generateMaskedImage(ofInstances: mask.allInstances, from: handler,
                                                   croppedToInstancesExtent: false)
        let subject = CIImage(cvPixelBuffer: buffer)
        let space = image.colorSpace?.model == .rgb ? image.colorSpace : CGColorSpace(name: CGColorSpace.sRGB)
        return CIContext().createCGImage(subject, from: subject.extent, format: .RGBA8, colorSpace: space)
    }

    var pixels: CGImage? {
        if marks.isEmpty { return cutout ?? image }
        if cutout == nil && marks.allSatisfy(\.isEdge) { return image }
        // Drawing only the ink through SwiftUI avoids converting the entire capture from the display profile to sRGB.
        guard let bitmap = CGContext(data: nil, width: image.width, height: image.height, bitsPerComponent: 8,
                                     bytesPerRow: 0, space: image.colorSpace ?? CGColorSpaceCreateDeviceRGB(),
                                     bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        drawBase(in: bitmap)
        let renderer = ImageRenderer(content: ink(in: nil).frame(width: CGFloat(image.width), height: CGFloat(image.height)))
        renderer.render { _, draw in draw(bitmap) }
        return bitmap.makeImage()
    }

    var body: some View {
        ZStack {
            if cutout != nil {
                Canvas { context, size in
                    let rect = previewRect ?? CGRect(origin: .zero, size: size)
                    context.withCGContext { cg in
                        cg.translateBy(x: rect.minX, y: rect.maxY)
                        cg.scaleBy(x: rect.width / CGFloat(image.width), y: -rect.height / CGFloat(image.height))
                        cg.interpolationQuality = rect.width / CGFloat(image.width) > 2 ? .none : .high
                        drawBase(in: cg)
                    }
                }
            } else { Image(decorative: image, scale: 1).resizable() }
            ink(in: previewRect)
        }
    }

    // Apply the paths to the cutout first. Restoring samples the capture, never the ink layer.
    private func drawBase(in context: CGContext) {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        context.draw(cutout ?? image, in: bounds)
        guard cutout != nil else { return }
        let flip = CGAffineTransform(a: 1, b: 0, c: 0, d: -1, tx: 0, ty: bounds.height)
        for case .edge(let path, let diameter, let restore) in marks {
            context.saveGState()
            let area = path.strokedPath(StrokeStyle(lineWidth: diameter, lineCap: .round, lineJoin: .round))
            context.addPath(area.applying(flip).cgPath)
            context.clip()
            if restore {
                context.setBlendMode(.copy)
                context.draw(image, in: bounds)
            } else { context.clear(bounds) }
            context.restoreGState()
        }
    }

    private func ink(in rect: CGRect?) -> some View {
        Canvas { context, size in
            let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
            let edge = max(bounds.width, bounds.height)
            let frame = rect ?? CGRect(origin: .zero, size: size)
            context.translateBy(x: frame.minX, y: frame.minY)
            context.scaleBy(x: frame.width / bounds.width, y: frame.height / bounds.height)
            for mark in marks {
                switch mark {
                case .edge: continue
                case .stroke(let path, let color):
                    context.stroke(path, with: .color(color),
                                   style: StrokeStyle(lineWidth: max(2, edge / 210), lineCap: .round, lineJoin: .round))
                case .text(let label, let point, let color):
                    let font = max(10, edge / 32)
                    let text = context.resolve(Text(label).font(.system(size: font, weight: .semibold)).foregroundColor(color))
                    let dx = font / 4, dy = font / 10
                    let measured = text.measure(in: CGSize(width: max(1, bounds.width - 2 * dx), height: bounds.height))
                    let w = ceil(measured.width) + 2 * dx, h = ceil(measured.height) + 2 * dy
                    let box = CGRect(x: max(0, min(point.x, bounds.width - w)), y: max(0, min(point.y, bounds.height - h)),
                                     width: w, height: h)
                    context.fill(Path(box), with: .color(.black.opacity(0.8)))
                    context.draw(text, in: box.insetBy(dx: dx, dy: dy))
                }
            }
        }
    }
}
