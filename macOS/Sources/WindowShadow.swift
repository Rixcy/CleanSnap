import CoreImage

final class WindowShadow {
    private let context = CIContext(options: [.workingColorSpace: NSNull()])
    private let sRGB = CGColorSpace(name: CGColorSpace.sRGB)!
    private var backdrop: CIImage?

    static func margin(for source: CGSize) -> CGFloat {
        min(80, max(20, (min(source.width, source.height) / 20).rounded()))
    }

    func render(_ image: CGImage) throws -> CGImage {
        let source = CIImage(cgImage: image)
        let margin = Self.margin(for: source.extent.size)
        let frame = source.extent.insetBy(dx: -margin, dy: -margin).size
        let result = try composite(source, frame: frame, margin: margin)
        guard let output = context.createCGImage(result, from: result.extent, format: .RGBA8,
                                                 colorSpace: image.colorSpace ?? sRGB) else { throw CocoaError(.fileWriteUnknown) }
        return output
    }

    func render(_ pixels: CVPixelBuffer, into output: CVPixelBuffer, margin: CGFloat) throws {
        let frame = CGSize(width: CVPixelBufferGetWidth(output), height: CVPixelBufferGetHeight(output))
        let result = try composite(CIImage(cvPixelBuffer: pixels), frame: frame, margin: margin)
        context.render(result, to: output, bounds: result.extent, colorSpace: sRGB)
    }

    private func composite(_ source: CIImage, frame: CGSize, margin: CGFloat) throws -> CIImage {
        let window = source.transformed(by: CGAffineTransform(translationX: floor((frame.width - source.extent.width) / 2),
                                                              y: floor((frame.height - source.extent.height) / 2)))
        if let backdrop { return window.composited(over: backdrop) }

        // Cache only the blurred silhouette. A transparent corner must never reveal an earlier frame.
        let zero = CIVector(x: 0, y: 0, z: 0, w: 0)
        let shadow = window.applyingFilter("CIColorMatrix", parameters: [
            "inputRVector": zero, "inputGVector": zero, "inputBVector": zero,
            "inputAVector": CIVector(x: 0, y: 0, z: 0, w: 0.22)
        ]).applyingGaussianBlur(sigma: margin * 0.26)
            .transformed(by: CGAffineTransform(translationX: 0, y: -margin * 0.18))
        let background = CIImage(color: CIColor(red: 239/255, green: 242/255, blue: 246/255))
        guard let image = context.createCGImage(shadow.composited(over: background),
                                                from: CGRect(origin: .zero, size: frame), format: .RGBA8,
                                                colorSpace: sRGB, deferred: false) else { throw CocoaError(.fileWriteUnknown) }
        let matte = CIImage(cgImage: image)
        backdrop = matte
        return window.composited(over: matte)
    }
}
