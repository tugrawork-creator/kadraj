import Foundation
import AVFoundation
import CoreImage

/// Instruction carried by the AVVideoComposition; the compositor uses it to render every frame.
/// OWNER: rendering agent.
final class KadrajInstruction: NSObject, AVVideoCompositionInstructionProtocol {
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
    var sourcePixelBufferAttributes: [String : any Sendable]? {
        fatalError("TODO")
    }
    var requiredPixelBufferAttributesForRenderContext: [String : any Sendable] {
        fatalError("TODO")
    }
    func renderContextChanged(_ newRenderContext: AVVideoCompositionRenderContext) {
        fatalError("TODO")
    }
    func startRequest(_ asyncVideoCompositionRequest: AVAsynchronousVideoCompositionRequest) {
        fatalError("TODO")
    }
    func cancelAllPendingVideoCompositionRequests() {
        fatalError("TODO")
    }
}
