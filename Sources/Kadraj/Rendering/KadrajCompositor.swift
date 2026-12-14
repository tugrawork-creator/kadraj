import Foundation
import AVFoundation
import CoreImage
import CoreVideo

/// Instruction carried by the AVVideoComposition; the compositor uses it to render every frame.
/// Immutable after init (the renderer is internally synchronized), hence @unchecked Sendable.
final class KadrajInstruction: NSObject, AVVideoCompositionInstructionProtocol, @unchecked Sendable {
    let timeRange: CMTimeRange
    let enablePostProcessing = false
    let containsTweening = true
    let requiredSourceTrackIDs: [NSValue]?
    let passthroughTrackID: CMPersistentTrackID = kCMPersistentTrackID_Invalid

    let renderer: FrameRenderer
    let screenTrackID: CMPersistentTrackID
    let cameraTrackID: CMPersistentTrackID?
    /// nil: Kadraj has recorded the screen track, and it needs no treatment.
    let film: FilmView?

    init(timeRange: CMTimeRange, renderer: FrameRenderer, screenTrackID: CMPersistentTrackID, cameraTrackID: CMPersistentTrackID?,
         film: FilmView?) {
        self.timeRange = timeRange
        self.renderer = renderer
        self.screenTrackID = screenTrackID
        self.cameraTrackID = cameraTrackID
        self.film = film
        var ids: [NSValue] = [NSNumber(value: screenTrackID)]
        if let c = cameraTrackID { ids.append(NSNumber(value: c)) }
        self.requiredSourceTrackIDs = ids
        super.init()
    }
}

/// How the picture of a video from elsewhere is meant to be shown. Phones write it lying on its side, other devices write
/// it squeezed, and a compositor gets it as it is in the file.
struct FilmView {
    /// Upright and with square pixels; zero: unknown
    private let size: CGSize
    /// Quarter turns and mirrors, nothing else occurs in films. Here y grows upwards, as it does for Core Image.
    private let turn: CGAffineTransform
    private var isLying: Bool { turn.a == 0 }

    /// - transform: of the track, where y grows downwards
    init(size: CGSize, transform: CGAffineTransform) {
        func sign(_ value: CGFloat) -> CGFloat { value < 0 ? -1 : 1 }
        self.size = size
        turn = abs(transform.b) > abs(transform.a)
            ? CGAffineTransform(a: 0, b: -sign(transform.b), c: -sign(transform.c), d: 0, tx: 0, ty: 0)
            : CGAffineTransform(a: sign(transform.a), b: 0, c: 0, d: sign(transform.d), tx: 0, ty: 0)
    }

    func picture(in buffer: CVPixelBuffer) -> CIImage {
        // The numbers in the file go into the video as they are. Files name all kinds of tone curves that nearly every
        // program passes over, and by the book a video would come out paler than it went in.
        let whole = CIImage(cvPixelBuffer: buffer, options: [.colorSpace: RenderContext.sRGB])
        // There may be more in it than is meant to be seen, for example 8 more lines below the 1080 of a camera.
        let clean = CVImageBufferGetCleanRect(buffer).intersection(whole.extent)
        let part = clean.isNull || clean.width < 1 || clean.height < 1 ? whole.extent : clean
        var lying = isLying ? CGSize(width: size.height, height: size.width) : size
        if lying.width < 1 || lying.height < 1 { lying = part.size }
        let turned = CGRect(origin: .zero, size: lying).applying(turn)
        let way = CGAffineTransform(translationX: -part.minX, y: -part.minY)
            .concatenating(CGAffineTransform(scaleX: lying.width / part.width, y: lying.height / part.height))
            .concatenating(turn)
            .concatenating(CGAffineTransform(translationX: -turned.minX, y: -turned.minY))
        // Clamped: otherwise the edges of what is stretched would become transparent.
        return whole.cropped(to: part).clampedToExtent().transformed(by: way)
            .cropped(to: CGRect(origin: .zero, size: turned.size))
    }
}

/// Custom AVVideoCompositing: maps composition time -> source time (via renderer.context.timeMap)
/// and renders with FrameRenderer into the destination pixel buffer (Metal CIContext).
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
            instruction.film?.picture(in: $0) ?? CIImage(cvPixelBuffer: $0)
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
