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
        let aspect = project.canvasAspect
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
        let pieces = Self.pieces(of: project.clips)
        var tracksWithMedia = Set<CMPersistentTrackID>()
        for piece in pieces {
            let start = piece.source.start, end = piece.source.end, length = piece.source.duration
            let cursor = piece.place.start

            for source in sources {
                let part = piece.source.intersection(source.available)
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

            if piece.place.duration != length {
                composition.scaleTimeRange(CMTimeRange(start: cursor, duration: length),
                                           toDuration: piece.place.duration)
            }
        }

        // The source assets must outlive every insertTimeRange call above.
        withExtendedLifetime(screenAsset) {}
        withExtendedLifetime(cameraAsset) {}

        guard let last = pieces.last, last.place.end > .zero, tracksWithMedia.contains(screenTrackID) else {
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

    /// Volume / mute settings, and a moment of silence wherever the sound does not go on: without it one hears a click.
    /// nil when the composition has no audio tracks.
    static func makeAudioMix(for composition: AVComposition, project: Project) -> AVMutableAudioMix? {
        let audio = project.audio
        let jumps = Self.jumps(between: pieces(of: project.clips))
        var parameters: [AVMutableAudioMixInputParameters] = []
        for track in composition.tracks where track.mediaType == .audio {
            let volume: Double
            switch track.trackID {
            case systemAudioTrackID: volume = audio.systemMuted ? 0 : audio.systemVolume
            case micAudioTrackID: volume = audio.micMuted ? 0 : audio.micVolume
            default: volume = 1
            }
            let level = Float(volume.isFinite ? min(max(volume, 0), 2) : 1)
            let p = AVMutableAudioMixInputParameters(track: track)
            p.trackID = track.trackID
            p.setVolume(level, at: .zero)
            for jump in jumps where level > 0 {
                p.setVolumeRamp(fromStartVolume: level, toEndVolume: 0, timeRange: jump.before)
                p.setVolumeRamp(fromStartVolume: 0, toEndVolume: level, timeRange: jump.after)
            }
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

    /// A clip that is in the composition.
    private struct Piece {
        let clip: ClipSegment
        /// Of the recording.
        let source: CMTimeRange
        /// Of the composition, where the clip plays at its speed.
        let place: CMTimeRange
    }

    private static func pieces(of clips: [ClipSegment]) -> [Piece] {
        var pieces: [Piece] = []
        var cursor = CMTime.zero
        for clip in clips where clip.sourceDuration > 0 && clip.sourceStart.isFinite && clip.sourceEnd.isFinite {
            let start = CMTime(seconds: max(0, clip.sourceStart), preferredTimescale: timescale)
            let end = CMTime(seconds: max(0, clip.sourceEnd), preferredTimescale: timescale)
            guard end > start else { continue }
            let source = CMTimeRange(start: start, end: end)
            let speed = clip.speed.isFinite ? min(max(clip.speed, 0.01), 100) : 1
            var length = source.duration
            if abs(speed - 1) > 1e-6 {
                length = CMTime(seconds: source.duration.seconds / speed, preferredTimescale: timescale)
            }
            pieces.append(Piece(clip: clip, source: source, place: CMTimeRange(start: cursor, duration: length)))
            cursor = cursor + length
        }
        return pieces
    }

    /// How long the sound fades before a jump and again after it: 5 ms.
    private static let fade: CMTimeValue = 300

    /// The moments before and after every place where the sound does not simply go on.
    private static func jumps(between pieces: [Piece]) -> [(before: CMTimeRange, after: CMTimeRange)] {
        var jumps: [(before: CMTimeRange, after: CMTimeRange)] = []
        for (last, next) in zip(pieces, pieces.dropFirst()) {
            let goesOn = abs(last.clip.sourceEnd - next.clip.sourceStart) < 0.0005 && last.clip.speed == next.clip.speed
            if goesOn { continue }
            // At most half of a clip, for there may be another jump at its other end.
            let ticks = min(fade, last.place.duration.value / 2, next.place.duration.value / 2)
            guard ticks > 0 else { continue }
            let length = CMTime(value: ticks, timescale: timescale), cut = next.place.start
            jumps.append((before: CMTimeRange(start: cut - length, duration: length),
                          after: CMTimeRange(start: cut, duration: length)))
        }
        return jumps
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
