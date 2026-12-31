import AVFoundation
import ScreenCaptureKit

/// Writes one region or window to a silent MP4 until `stop()`, or until its window closes or changes size.
final class Recorder: NSObject, SCStreamOutput, SCStreamDelegate {
    private static let frame = CMTime(value: 1, timescale: 24)
    private let queue = DispatchQueue(label: "CleanSnap.recorder")
    private let (ended, end) = AsyncStream<Void>.makeStream()
    private var adaptor: AVAssetWriterInputPixelBufferAdaptor!
    private var writer: AVAssetWriter!
    private var last: (pixels: CVPixelBuffer, time: CMTime)?
    private var window: CGWindowID?
    private var windowSize: CGSize?
    private var windowShadow: WindowShadow?
    private var margin: CGFloat = 0
    private var stopped: CMTime?
    private var failure: Error?

    func stop() { queue.async { self.finish() } }

    private func finish(_ error: Error? = nil) {
        guard stopped == nil else { return }
        stopped = CMClockGetTime(CMClockGetHostTimeClock())
        failure = error
        end.yield()
    }

    /// Returns nil when stopped before the first frame.
    func record(_ target: CaptureTarget, to folder: URL, shadow: Bool) async throws -> URL? {
        let config = SCStreamConfiguration()
        let filter: SCContentFilter
        let source: CGSize
        switch target {
        case .image: return nil
        case .region(let display, let rect, let pixels):
            filter = SCContentFilter(display: display, excludingWindows: [])
            config.sourceRect = rect
            source = pixels
        case .window(let picked):
            filter = SCContentFilter(desktopIndependentWindow: picked)
            source = filter.pixels
            window = picked.windowID
            if shadow {
                windowShadow = WindowShadow()
                margin = WindowShadow.margin(for: source)
                config.pixelFormat = kCVPixelFormatType_32BGRA
                config.backgroundColor = .clear
            }
        }
        let layout = RecordingLayout(source: source, margin: margin)
        let captureSize = windowShadow == nil ? layout.frame : layout.content
        config.width = Int(captureSize.width)
        config.height = Int(captureSize.height)
        config.destinationRect = CGRect(origin: .zero, size: layout.content)
        config.ignoreShadowsSingleWindow = true
        config.minimumFrameInterval = Self.frame
        config.colorSpaceName = CGColorSpace.sRGB
        config.showsCursor = true

        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let temporary = folder.appendingPathComponent(".\(UUID().uuidString).mp4")
        writer = try AVAssetWriter(outputURL: temporary, fileType: .mp4)
        let width = Int(layout.frame.width), height = Int(layout.frame.height)
        let input = AVAssetWriterInput(mediaType: .video, outputSettings: [
            AVVideoCodecKey: AVVideoCodecType.h264,
            AVVideoWidthKey: width, AVVideoHeightKey: height,
            AVVideoCompressionPropertiesKey: [
                AVVideoAverageBitRateKey: min(40_000_000, max(500_000, width * height * 4))
            ],
            AVVideoColorPropertiesKey: [
                AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
                AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
                AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2
            ]
        ])
        input.expectsMediaDataInRealTime = true
        adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: windowShadow == nil ? nil : [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
            kCVPixelBufferWidthKey as String: width, kCVPixelBufferHeightKey as String: height,
            kCVPixelBufferIOSurfacePropertiesKey as String: [:]
        ])
        writer.add(input)
        var saved = false
        defer { if !saved { try? FileManager.default.removeItem(at: temporary) } }
        guard writer.startWriting() else { throw writer.error ?? CocoaError(.fileWriteUnknown) }

        let stream = SCStream(filter: filter, configuration: config, delegate: self)
        try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue)
        do { try await stream.startCapture() } catch { writer.cancelWriting(); throw error }
        let watch = Task { [weak self, window] in
            // A stream can go quiet instead of failing when its window closes.
            while let window, !Task.isCancelled {
                try? await Task.sleep(for: .milliseconds(500))
                if CGWindowListCopyWindowInfo(.optionIncludingWindow, window).map({ CFArrayGetCount($0) }) == 0 { self?.stop() }
            }
        }
        for await _ in ended { break }
        watch.cancel()
        try? await stream.stopCapture()

        let recorded = queue.sync {
            guard let last, let stopped else { return false }
            // Frames arrive only when the screen changes, so hold the last one until the moment of stopping.
            let hold = CMTimeSubtract(stopped, Self.frame)
            if hold > last.time && input.isReadyForMoreMediaData { adaptor.append(last.pixels, withPresentationTime: hold) }
            writer.endSession(atSourceTime: max(stopped, CMTimeAdd(last.time, Self.frame)))
            input.markAsFinished()
            return true
        }
        guard recorded else {
            writer.cancelWriting()
            if let failure { throw failure }
            return nil
        }
        await writer.finishWriting()
        guard writer.status == .completed else { throw writer.error ?? CocoaError(.fileWriteUnknown) }
        saved = true
        do {
            return try Storage.place(in: folder, extension: "mp4") { try FileManager.default.moveItem(at: temporary, to: $0) }
        } catch {
            throw NSError(domain: "CleanSnap", code: 1, userInfo: [
                NSLocalizedDescriptionKey: "Could not rename the recording. Your video is saved at \(temporary.path)",
                NSUnderlyingErrorKey: error
            ])
        }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer, of type: SCStreamOutputType) {
        guard stopped == nil, let pixels = sample.imageBuffer,
              let info = (CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false)
                as? [[SCStreamFrameInfo: Any]])?.first,
              (info[.status] as? Int).flatMap(SCFrameStatus.init) == .complete else { return }
        // The stream would squeeze a resized window into the original frame.
        if window != nil, let rect = info[.contentRect].flatMap({ CGRect(dictionaryRepresentation: $0 as! CFDictionary) }) {
            let size = windowSize ?? rect.size
            guard abs(size.width - rect.width) < 1, abs(size.height - rect.height) < 1 else { return finish() }
            windowSize = size
        }
        let time = sample.presentationTimeStamp
        if last == nil { writer.startSession(atSourceTime: time) }
        guard adaptor.assetWriterInput.isReadyForMoreMediaData else { return }
        var frame = pixels
        if let windowShadow {
            var output: CVPixelBuffer?
            guard let pool = adaptor.pixelBufferPool,
                  CVPixelBufferPoolCreatePixelBuffer(nil, pool, &output) == kCVReturnSuccess,
                  let output else { return finish(CocoaError(.fileWriteUnknown)) }
            do { try windowShadow.render(pixels, into: output, margin: margin) }
            catch { return finish(error) }
            frame = output
        }
        guard adaptor.append(frame, withPresentationTime: time) else { return finish(writer.error) }
        last = (frame, time)
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) { queue.async { self.finish(error) } }
}

extension SCContentFilter {
    var pixels: CGSize {
        CGSize(width: (contentRect.width * CGFloat(pointPixelScale)).rounded(),
               height: (contentRect.height * CGFloat(pointPixelScale)).rounded())
    }
}
