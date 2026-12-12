import Foundation
import AVFoundation
import CoreGraphics

struct BuiltComposition {
    let composition: AVMutableComposition
    let videoComposition: AVMutableVideoComposition
    let audioMix: AVMutableAudioMix?
    let renderContext: RenderContext
}

/// Builds the AVComposition (cuts + speed for every track) and the video composition / audio mix.
/// Track IDs in the composition are fixed: see the constants below.
/// OWNER: rendering agent.
enum CompositionBuilder {
    static let screenTrackID: CMPersistentTrackID = 1
    static let cameraTrackID: CMPersistentTrackID = 2
    static let systemAudioTrackID: CMPersistentTrackID = 3
    static let micAudioTrackID: CMPersistentTrackID = 4

    /// Every CMTime created here uses this timescale.
    private static let timescale: CMTimeScale = 60000

    /// Canvas size for a project when the canvas long side is `longSide` pixels (even integers).
    static func renderSize(for project: Project, longSide: Double) -> CGSize {
        let long = longSide.isFinite && longSide >= 2 ? longSide : 1920
        var aspect = project.style.aspect.ratio
            ?? Double(project.screen.pixelWidth) / Double(max(project.screen.pixelHeight, 1))
        if !(aspect.isFinite && aspect > 0) || (project.style.aspect.ratio == nil && project.screen.pixelWidth <= 0) {
            aspect = 16.0 / 9.0
        }
        let width = aspect >= 1 ? long : long * aspect
        let height = aspect >= 1 ? long / aspect : long
        return CGSize(width: even(width), height: even(height))
    }

    /// Full build (use when clips changed or on first load).
    /// folder: project folder containing screen.mov / camera.mov.
    static func build(project: Project, events: RecordingEvents, folder: URL, renderSize: CGSize, fps: Int) async throws -> BuiltComposition {
        let fm = FileManager.default
        guard hasValidFileNames(project) else { throw buildError(9, invalidFileNameMessage) }
        let screenURL = folder.appendingPathComponent(project.screen.file)
        guard fm.fileExists(atPath: screenURL.path) else {
            throw buildError(1, String(localized: "Ekran kaydı dosyası bulunamadı: \(project.screen.file)"))
        }
        let screenAsset = AVURLAsset(url: screenURL, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
        let screenVideoTracks: [AVAssetTrack]
        do {
            screenVideoTracks = try await screenAsset.loadTracks(withMediaType: .video)
        } catch {
            throw buildError(2, String(localized: "Ekran kaydı okunamadı: \(error.localizedDescription)"))
        }
        guard let screenVideo = screenVideoTracks.first else {
            throw buildError(3, String(localized: "Ekran kaydında görüntü bulunamadı."))
        }
        let systemAudio = (try? await screenAsset.loadTracks(withMediaType: .audio))?.first

        // Camera file is optional: missing / unreadable / audio-only are all fine.
        // NOTE: AVAssetTrack only weakly references its asset, so the asset must stay alive until inserted.
        var cameraAsset: AVURLAsset?
        var cameraVideo: AVAssetTrack?
        var micAudio: AVAssetTrack?
        if let camera = project.camera {
            let cameraURL = folder.appendingPathComponent(camera.file)
            if fm.fileExists(atPath: cameraURL.path) {
                let asset = AVURLAsset(url: cameraURL, options: [AVURLAssetPreferPreciseDurationAndTimingKey: true])
                cameraAsset = asset
                if camera.hasVideo {
                    cameraVideo = (try? await asset.loadTracks(withMediaType: .video))?.first
                }
                micAudio = (try? await asset.loadTracks(withMediaType: .audio))?.first
            }
        }

        let composition = AVMutableComposition()
        var sources: [RangeSource] = []

        func add(_ track: AVAssetTrack?, type: AVMediaType, id: CMPersistentTrackID, required: Bool) async throws {
            guard let track else { return }
            let range: CMTimeRange
            do {
                range = try await track.load(.timeRange)
            } catch {
                if required { throw buildError(4, String(localized: "Kayıt süresi okunamadı: \(error.localizedDescription)")) }
                return
            }
            guard range.isValid, !range.isEmpty, range.duration.seconds > 0 else {
                if required { throw buildError(5, String(localized: "Ekran kaydı boş görünüyor.")) }
                return
            }
            guard let compTrack = composition.addMutableTrack(withMediaType: type, preferredTrackID: id) else {
                if required { throw buildError(6, String(localized: "Kompozisyon izi oluşturulamadı.")) }
                return
            }
            sources.append(RangeSource(compositionTrack: compTrack, sourceTrack: track, available: range))
        }

        try await add(screenVideo, type: .video, id: screenTrackID, required: true)
        try await add(cameraVideo, type: .video, id: cameraTrackID, required: false)
        try await add(systemAudio, type: .audio, id: systemAudioTrackID, required: false)
        try await add(micAudio, type: .audio, id: micAudioTrackID, required: false)

        // Clips in order: same source range for every track, then speed.
        var cursor = CMTime.zero
        var tracksWithMedia = Set<CMPersistentTrackID>()
        for clip in project.clips where clip.sourceDuration > 0 && clip.sourceStart.isFinite && clip.sourceEnd.isFinite {
            let start = CMTime(seconds: max(0, clip.sourceStart), preferredTimescale: timescale)
            let end = CMTime(seconds: max(0, clip.sourceEnd), preferredTimescale: timescale)
            guard end > start else { continue }
            let clipRange = CMTimeRange(start: start, end: end)
            let length = clipRange.duration

            for source in sources {
                let part = clipRange.intersection(source.available)
                if !part.isValid || part.isEmpty || part.duration.seconds <= 0 {
                    source.compositionTrack.insertEmptyTimeRange(CMTimeRange(start: cursor, duration: length))
                    continue
                }
                let lead = part.start - start
                if lead > .zero {
                    source.compositionTrack.insertEmptyTimeRange(CMTimeRange(start: cursor, duration: lead))
                }
                do {
                    try source.compositionTrack.insertTimeRange(part, of: source.sourceTrack, at: cursor + lead)
                    tracksWithMedia.insert(source.compositionTrack.trackID)
                } catch {
                    if source.compositionTrack.trackID == screenTrackID {
                        throw buildError(7, String(localized: "Klip eklenemedi: \(error.localizedDescription)"))
                    }
                    source.compositionTrack.insertEmptyTimeRange(CMTimeRange(start: cursor + lead, duration: part.duration))
                }
                let tail = end - part.end
                if tail > .zero {
                    source.compositionTrack.insertEmptyTimeRange(
                        CMTimeRange(start: cursor + lead + part.duration, duration: tail))
                }
            }

            let speed = clip.speed.isFinite ? min(max(clip.speed, 0.01), 100) : 1
            if abs(speed - 1) > 1e-6 {
                let scaled = CMTime(seconds: length.seconds / speed, preferredTimescale: timescale)
                composition.scaleTimeRange(CMTimeRange(start: cursor, duration: length), toDuration: scaled)
                cursor = cursor + scaled
            } else {
                cursor = cursor + length
            }
        }

        // The source assets must outlive every insertTimeRange call above.
        withExtendedLifetime(screenAsset) {}
        withExtendedLifetime(cameraAsset) {}

        guard cursor > .zero, tracksWithMedia.contains(screenTrackID) else {
            throw buildError(8, String(localized: "Projede oynatılacak klip kalmadı."))
        }
        // Optional tracks that ended up without any media (e.g. camera shorter than every kept clip) are dropped.
        for source in sources where !tracksWithMedia.contains(source.compositionTrack.trackID) {
            composition.removeTrack(source.compositionTrack)
        }

        let (videoComposition, context) = makeVideoComposition(for: composition, project: project, events: events,
                                                               renderSize: renderSize, fps: fps)
        let audioMix = makeAudioMix(for: composition, project: project)
        return BuiltComposition(composition: composition, videoComposition: videoComposition,
                                audioMix: audioMix, renderContext: context)
    }

    /// Cheap rebuild of only the video composition (style / zoom / cursor / camera-style changes).
    static func makeVideoComposition(for composition: AVComposition, project: Project, events: RecordingEvents,
                                     renderSize: CGSize, fps: Int) -> (AVMutableVideoComposition, RenderContext) {
        let size = CGSize(width: even(renderSize.width.isFinite ? renderSize.width : 1920),
                          height: even(renderSize.height.isFinite ? renderSize.height : 1080))
        let context = RenderContext(project: project, events: events, renderSize: size)
        let renderer = FrameRenderer(context: context)

        let videoComposition = AVMutableVideoComposition()
        videoComposition.customVideoCompositorClass = KadrajCompositor.self
        videoComposition.renderSize = size
        let rate = min(max(fps, 1), 240)
        videoComposition.frameDuration = CMTime(value: 1, timescale: CMTimeScale(rate))
        // What KadrajCompositor renders: sRGB. Labelled as plain BT.709, which has another tone curve, the same
        // values would look washed out.
        videoComposition.colorPrimaries = AVVideoColorPrimaries_ITU_R_709_2
        videoComposition.colorTransferFunction = AVVideoTransferFunction_IEC_sRGB
        videoComposition.colorYCbCrMatrix = AVVideoYCbCrMatrix_ITU_R_709_2

        let hasCamera = composition.tracks.contains { track in
            track.trackID == cameraTrackID && track.mediaType == .video && track.segments.contains { !$0.isEmpty }
        }
        let instruction = KadrajInstruction(timeRange: CMTimeRange(start: .zero, duration: composition.duration),
                                            renderer: renderer,
                                            screenTrackID: screenTrackID,
                                            cameraTrackID: hasCamera ? cameraTrackID : nil)
        videoComposition.instructions = [instruction]
        return (videoComposition, context)
    }

    /// Volume / mute settings. nil when the composition has no audio tracks.
    static func makeAudioMix(for composition: AVComposition, project: Project) -> AVMutableAudioMix? {
        let audio = project.audio
        var parameters: [AVMutableAudioMixInputParameters] = []
        for track in composition.tracks where track.mediaType == .audio {
            let volume: Double
            switch track.trackID {
            case systemAudioTrackID: volume = audio.systemMuted ? 0 : audio.systemVolume
            case micAudioTrackID: volume = audio.micMuted ? 0 : audio.micVolume
            default: volume = 1
            }
            let p = AVMutableAudioMixInputParameters(track: track)
            p.trackID = track.trackID
            p.setVolume(Float(volume.isFinite ? min(max(volume, 0), 2) : 1), at: .zero)
            parameters.append(p)
        }
        guard !parameters.isEmpty else { return nil }
        let mix = AVMutableAudioMix()
        mix.inputParameters = parameters
        return mix
    }

    // MARK: - Helpers

    static let invalidFileNameMessage = String(localized: "Proje dosyası bozuk: kayıt dosyasının adı geçersiz.")

    /// Recordings lie directly in the project folder. A name that leads out of it ("../x.mov", "/x.mov") can only
    /// come from a damaged or prepared project: never open such a file.
    static func hasValidFileNames(_ project: Project) -> Bool {
        [project.screen.file, project.camera?.file].compactMap { $0 }.allSatisfy {
            !$0.isEmpty && !$0.contains("/") && $0 != "." && $0 != ".."
        }
    }

    private struct RangeSource {
        let compositionTrack: AVMutableCompositionTrack
        let sourceTrack: AVAssetTrack
        /// Source track's own time range (source seconds; file time 0 == source time 0).
        let available: CMTimeRange
    }

    private static func even(_ value: Double) -> Double {
        guard value.isFinite else { return 2 }
        return max(2, (value / 2).rounded() * 2)
    }

    private static func even(_ value: CGFloat) -> CGFloat {
        CGFloat(even(Double(value)))
    }

    private static func buildError(_ code: Int, _ message: String) -> NSError {
        NSError(domain: "Kadraj.Composition", code: code, userInfo: [NSLocalizedDescriptionKey: message])
    }
}
