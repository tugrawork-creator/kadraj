import Foundation
import AVFoundation
import CoreImage
import CoreVideo

/// Instruction carried by the AVVideoComposition; the compositor uses it to render every frame.
/// Immutable after init (the renderer is internally synchronized), hence @unchecked Sendable.
/// OWNER: rendering agent.
final class KadrajInstruction: NSObject, AVVideoCompositionInstructionProtocol, @unchecked Sendable {
    let timeRange: CMTimeRange
    let enablePostProcessing = false
    let containsTweening = true
    let requiredSourceTrackIDs: [NSValue]?
    let passthroughTrackID: CMPersistentTrackID = kCMPersistentTrackID_Invalid

    let renderer: FrameRenderer
    let screenTrackID: CMPersistentTrackID
    let cameraTrackID: CMPersistentTrackID?

    init(timeRange: CMTimeRange, renderer: FrameRenderer, screenTrackID: CMPersistentTrackID, cameraTrackID: CMPersistentTrackID?) {
        self.timeRange = timeRange
        self.renderer = renderer
        self.screenTrackID = screenTrackID
        self.cameraTrackID = cameraTrackID
        var ids: [NSValue] = [NSNumber(value: screenTrackID)]
        if let c = cameraTrackID { ids.append(NSNumber(value: c)) }
        self.requiredSourceTrackIDs = ids
        super.init()
    }
}

/// Custom AVVideoCompositing: maps composition time -> source time (via renderer.context.timeMap)
/// and renders with FrameRenderer into the destination pixel buffer (Metal CIContext).
/// OWNER: rendering agent.
final class KadrajCompositor: NSObject, AVVideoCompositing {
    private static let errorDomain = "Kadraj.Compositor"

    private static let pixelBufferAttributes: [String: any Sendable] = [
        kCVPixelBufferPixelFormatTypeKey as String: Int(kCVPixelFormatType_32BGRA),
        kCVPixelBufferIOSurfacePropertiesKey as String: [String: Int](),
        kCVPixelBufferMetalCompatibilityKey as String: true,
    ]

    /// All rendering happens here, one frame at a time.
    private let renderQueue = DispatchQueue(label: "app.kadraj.compositor.render", qos: .userInitiated)
    private let stateLock = NSLock()
    private var cancelPending = false
    private var currentRenderContext: AVVideoCompositionRenderContext?

    var sourcePixelBufferAttributes: [String : any Sendable]? {
        Self.pixelBufferAttributes
    }

    var requiredPixelBufferAttributesForRenderContext: [String : any Sendable] {
        Self.pixelBufferAttributes
    }

    func renderContextChanged(_ newRenderContext: AVVideoCompositionRenderContext) {
        stateLock.lock()
        currentRenderContext = newRenderContext
        stateLock.unlock()
    }

    func startRequest(_ asyncVideoCompositionRequest: AVAsynchronousVideoCompositionRequest) {
        let request = asyncVideoCompositionRequest
        renderQueue.async { [weak self] in
            guard let self else {
                request.finishCancelledRequest()
                return
            }
            if self.isCancelling {
                request.finishCancelledRequest()
                return
            }
            autoreleasepool {
                do {
                    let buffer = try self.renderFrame(for: request)
                    request.finish(withComposedVideoFrame: buffer)
                } catch {
                    request.finish(with: error)
                }
            }
        }
    }

    func cancelAllPendingVideoCompositionRequests() {
        // Requests already queued see the flag and finish as cancelled; the flag is cleared once they drained.
        stateLock.lock()
        cancelPending = true
        stateLock.unlock()
        renderQueue.async { [weak self] in
            guard let self else { return }
            self.stateLock.lock()
            self.cancelPending = false
            self.stateLock.unlock()
        }
    }

    // MARK: - Rendering

    private var isCancelling: Bool {
        stateLock.lock()
        defer { stateLock.unlock() }
        return cancelPending
    }

    private func renderFrame(for request: AVAsynchronousVideoCompositionRequest) throws -> CVPixelBuffer {
        guard let instruction = request.videoCompositionInstruction as? KadrajInstruction else {
            throw Self.error(1, String(localized: "Video kompozisyon talimatı tanınmadı."))
        }
        // The request's own render context is authoritative (it may differ from the last one announced).
        guard let output = request.renderContext.newPixelBuffer() else {
            throw Self.error(2, String(localized: "Çıktı karesi için bellek ayrılamadı."))
        }

        let screen = request.sourceFrame(byTrackID: instruction.screenTrackID).map {
            CIImage(cvPixelBuffer: $0)
        }
        let camera = instruction.cameraTrackID.flatMap { request.sourceFrame(byTrackID: $0) }.map {
            CIImage(cvPixelBuffer: $0)
        }

        let renderer = instruction.renderer
        let outputSeconds = request.compositionTime.isNumeric ? request.compositionTime.seconds : 0
        let sourceTime = renderer.context.timeMap.sourceTime(atOutput: outputSeconds)
        var image = renderer.render(screen: screen, camera: camera, sourceTime: sourceTime)

        let width = CVPixelBufferGetWidth(output)
        let height = CVPixelBufferGetHeight(output)
        let size = renderer.context.renderSize
        if size.width > 0, size.height > 0,
           abs(CGFloat(width) - size.width) > 0.5 || abs(CGFloat(height) - size.height) > 0.5 {
            // Render context smaller/larger than the composition (e.g. preview render scale): fit it.
            image = image.transformed(by: CGAffineTransform(scaleX: CGFloat(width) / size.width,
                                                            y: CGFloat(height) / size.height))
        }
        RenderContext.ciContext.render(image, to: output,
                                       bounds: CGRect(x: 0, y: 0, width: width, height: height),
                                       colorSpace: RenderContext.sRGB)
        return output
    }

    private static func error(_ code: Int, _ message: String) -> NSError {
        NSError(domain: errorDomain, code: code, userInfo: [NSLocalizedDescriptionKey: message])
    }
}
