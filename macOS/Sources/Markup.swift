import SwiftUI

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
    static func measure(_ image: CGImage) async throws -> [ImageExport: Data] {
        var results: [ImageExport: Data] = [:]
        for choice in choices {
            try Task.checkCancellation()
            results[choice] = try autoreleasepool { try choice.encode(image) }
        }
        return results
    }
}

enum Mark: Equatable {
    case stroke(Path, Color)
    case text(String, CGPoint, Color)
}

// The preview and file share one drawing in source pixels, independent of the screen's backing scale.
struct Markup: View {
    let image: CGImage
    let marks: [Mark]

    var pixels: CGImage? {
        if marks.isEmpty { return image }
        // Drawing only the ink through SwiftUI avoids converting the entire capture from the display profile to sRGB.
        guard let bitmap = CGContext(data: nil, width: image.width, height: image.height, bitsPerComponent: 8,
                                     bytesPerRow: 0, space: image.colorSpace ?? CGColorSpaceCreateDeviceRGB(),
                                     bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        bitmap.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        let renderer = ImageRenderer(content: ink.frame(width: CGFloat(image.width), height: CGFloat(image.height)))
        renderer.render { _, draw in draw(bitmap) }
        return bitmap.makeImage()
    }

    var body: some View {
        Image(decorative: image, scale: 1).resizable().overlay { ink }
    }

    private var ink: some View {
        Canvas { context, size in
            let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
            let edge = max(bounds.width, bounds.height)
            context.scaleBy(x: size.width / bounds.width, y: size.height / bounds.height)
            for mark in marks {
                switch mark {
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
