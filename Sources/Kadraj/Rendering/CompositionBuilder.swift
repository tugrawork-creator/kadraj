import Foundation
import AVFoundation
import CoreGraphics

struct BuiltComposition {
    let composition: AVMutableComposition
    let videoComposition: AVMutableVideoComposition
    let audioMix: AVMutableAudioMix?
    let renderContext: RenderContext
    /// For a video from elsewhere: how its pictures are meant to be shown.
    let film: FilmView?
}

/// Builds the AVComposition (cuts + speed for every track) and the video composition / audio mix.
/// Track IDs in the composition are fixed: see the constants below.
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
        // Kadraj for Windows opens these, too.
        if project.screen.isFilm, screenURL.pathExtension.lowercased() == "mkv" {
            throw buildError(10, String(localized: "Bu kayıttaki video bir MKV dosyası. Onu yalnızca Windows için Kadraj açabiliyor."))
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
        // A video from elsewhere has its one sound in the same file, and that comes as the one of the microphone.
        var systemAudio: AVAssetTrack?
        var film: FilmView?
        if project.screen.isFilm {
            guard let (turn, formats, isDecodable) = try? await screenVideo.load(.preferredTransform, .formatDescriptions, .isDecodable),
                  let format = formats.first else { throw FilmProblem.broken }
            guard isDecodable else { throw FilmImport.unknownFormat(CMFormatDescriptionGetMediaSubType(format)) }
            film = FilmView(size: project.screen.pixelSize, transform: turn, light: FilmLight(of: format), range: FilmRange(of: format))
        } else {
            systemAudio = (try? await screenAsset.loadTracks(withMediaType: .audio))?.first
        }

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
            let parts: [CMTimeRange]
            do {
                parts = try await track.parts()
            } catch {
                if required { throw buildError(4, String(localized: "Kayıt süresi okunamadı: \(error.localizedDescription)")) }
                return
            }
            guard !parts.isEmpty else {
                if required { throw buildError(5, String(localized: "Ekran kaydı boş görünüyor.")) }
                return
            }
            guard let compTrack = composition.addMutableTrack(withMediaType: type, preferredTrackID: id) else {
                if required { throw buildError(6, String(localized: "Kompozisyon izi oluşturulamadı.")) }
                return
            }
            sources.append(RangeSource(compositionTrack: compTrack, sourceTrack: track, parts: parts))
        }

        try await add(screenVideo, type: .video, id: screenTrackID, required: true)
        try await add(cameraVideo, type: .video, id: cameraTrackID, required: false)
        try await add(systemAudio, type: .audio, id: systemAudioTrackID, required: false)
        try await add(micAudio, type: .audio, id: micAudioTrackID, required: false)

        // Clips in order: same source range for every track, then speed.
        let pieces = Self.pieces(of: project.clips)
        var tracksWithMedia = Set<CMPersistentTrackID>()

        /// Where a file has nothing there is nothing, but the picture of a film stands still until it goes on: often the
        /// sound begins a little earlier, or is a little longer.
        /// - last: the part of the recording that ended before; nil: none did
        func fill(_ place: CMTimeRange, after last: CMTimeRange?, of source: RangeSource) {
            let track = source.compositionTrack
            guard project.screen.isFilm, track.trackID == screenTrackID else {
                track.insertEmptyTimeRange(place)
                return
            }
            // That is the shortest part of it, played as slowly as it takes: the end of what came before, or the very
            // beginning if nothing did.
            let length = CMTimeMinimum(glimpse, (last ?? source.parts[0]).duration)
            let start = last.map { $0.end - length } ?? source.parts[0].start
            do {
                try track.insertTimeRange(CMTimeRange(start: start, duration: length), of: source.sourceTrack, at: place.start)
                track.scaleTimeRange(CMTimeRange(start: place.start, duration: length), toDuration: place.duration)
                tracksWithMedia.insert(track.trackID)
            } catch {
                track.insertEmptyTimeRange(place)
            }
        }

        for piece in pieces {
            let start = piece.source.start, end = piece.source.end, length = piece.source.duration
            let cursor = piece.place.start

            for source in sources {
                /// So far the track is ready (of the recording).
                var ready = start
                // The parts are in order; a film may have many of them, and a project many pieces.
                let first = Self.firstPart(endingAfter: start, in: source.parts)
                var previous = first > 0 ? source.parts[first - 1] : nil
                for available in source.parts[first...] {
                    if available.start >= end { break }
                    let part = piece.source.intersection(available)
                    if !part.isValid || part.isEmpty || part.duration.seconds <= 0 { continue }
                    let place = CMTimeRange(start: cursor + (part.start - start), duration: part.duration)
                    if part.start > ready {
                        fill(CMTimeRange(start: cursor + (ready - start), end: place.start), after: previous, of: source)
                    }
                    do {
                        try source.compositionTrack.insertTimeRange(part, of: source.sourceTrack, at: place.start)
                        tracksWithMedia.insert(source.compositionTrack.trackID)
                    } catch {
                        if source.compositionTrack.trackID == screenTrackID {
                            throw buildError(7, String(localized: "Klip eklenemedi: \(error.localizedDescription)"))
                        }
                        source.compositionTrack.insertEmptyTimeRange(place)
                    }
                    ready = part.end
                    previous = available
                }
                if end > ready {
                    fill(CMTimeRange(start: cursor + (ready - start), duration: end - ready), after: previous, of: source)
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
        for source in sources {
            if !tracksWithMedia.contains(source.compositionTrack.trackID) {
                composition.removeTrack(source.compositionTrack)
            } else if source.compositionTrack.mediaType == .video {
                await relabel(source.compositionTrack)
            }
        }

        let (videoComposition, context) = makeVideoComposition(for: composition, film: film, project: project,
                                                               events: events, renderSize: renderSize, fps: fps)
        let audioMix = makeAudioMix(for: composition, project: project)
        return BuiltComposition(composition: composition, videoComposition: videoComposition,
                                audioMix: audioMix, renderContext: context, film: film)
    }

    /// Cheap rebuild of only the video composition (style / zoom / cursor / camera-style changes).
    static func makeVideoComposition(for composition: AVComposition, film: FilmView?, project: Project,
                                     events: RecordingEvents, renderSize: CGSize, fps: Int)
        -> (AVMutableVideoComposition, RenderContext) {
        let size = CGSize(width: even(renderSize.width.isFinite ? renderSize.width : 1920),
                          height: even(renderSize.height.isFinite ? renderSize.height : 1080))
        let context = RenderContext(project: project, events: events, renderSize: size)
        let renderer = FrameRenderer(context: context)

        let videoComposition = AVMutableVideoComposition()
        let compositor: KadrajCompositor.Type = film?.light != nil ? KadrajDeepCompositor.self
            : film?.range != nil ? KadrajNumbersCompositor.self : KadrajCompositor.self
        videoComposition.customVideoCompositorClass = compositor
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
                                            cameraTrackID: hasCamera ? cameraTrackID : nil,
                                            film: film)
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
            let level = Float(volume.isFinite ? min(max(volume, 0), AudioSettings.loudest) : 1)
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

    /// Shorter than any picture of a film: 8 ms.
    private static let glimpse = CMTime(value: 480, timescale: timescale)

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
        /// Where the source track has something, at least one (source seconds; file time 0 == source time 0).
        let parts: [CMTimeRange]
    }

    /// The numbers in a file are shown as they are, whatever tone curve its labels speak of: those of a screen recording
    /// are sRGB, although macOS calls them BT.709, and most of all other videos are watched like that, too. macOS would
    /// convert them, but not everywhere: an exported video became paler than its preview, except for its first picture.
    /// Once all tracks have the labels of what comes out, nobody has anything to convert.
    private static func relabel(_ track: AVMutableCompositionTrack) async {
        for format in (try? await track.load(.formatDescriptions)) ?? [] {
            let size = CMVideoFormatDescriptionGetDimensions(format), isHDR = FilmLight(of: format) != nil
            var labels = CMFormatDescriptionGetExtensions(format) as? [String: Any] ?? [:]
            labels[kCMFormatDescriptionExtension_ColorPrimaries as String] = kCMFormatDescriptionColorPrimaries_ITU_R_709_2
            labels[kCMFormatDescriptionExtension_TransferFunction as String] = kCMFormatDescriptionTransferFunction_sRGB
            // This one is needed to make colors of the numbers. Where it is missing, Windows goes by the size as well.
            let matrix = kCMFormatDescriptionExtension_YCbCrMatrix as String
            if labels[matrix] == nil {
                labels[matrix] = isHDR ? kCMFormatDescriptionYCbCrMatrix_ITU_R_2020
                    : size.height <= 576 ? kCMFormatDescriptionYCbCrMatrix_ITU_R_601_4 : kCMFormatDescriptionYCbCrMatrix_ITU_R_709_2
            }
            // A color profile would be followed before the labels. Windows does not follow it either.
            labels[kCMFormatDescriptionExtension_ICCProfile as String] = nil
            // The same once more, as it is in the file.
            labels[kCMFormatDescriptionExtension_VerbatimSampleDescription as String] = nil
            labels[kCMFormatDescriptionExtension_VerbatimISOSampleEntry as String] = nil
            if isHDR {
                labels[kCMFormatDescriptionExtension_MasteringDisplayColorVolume as String] = nil
                labels[kCMFormatDescriptionExtension_ContentLightLevelInfo as String] = nil
                // Phones add what Dolby Vision needs.
                let atoms = kCMFormatDescriptionExtension_SampleDescriptionExtensionAtoms as String
                if let all = labels[atoms] as? [String: Any] { labels[atoms] = all.filter { !$0.key.hasPrefix("dv") } }
            }
            var changed: CMVideoFormatDescription?
            CMVideoFormatDescriptionCreate(allocator: kCFAllocatorDefault, codecType: CMFormatDescriptionGetMediaSubType(format),
                                           width: size.width, height: size.height, extensions: labels as CFDictionary,
                                           formatDescriptionOut: &changed)
            if let changed { track.replaceFormatDescription(format, with: changed) }
        }
    }

    /// The index of the first part that ends after the moment, or the count of them if none does. They are in order.
    private static func firstPart(endingAfter moment: CMTime, in parts: [CMTimeRange]) -> Int {
        var low = 0, high = parts.count
        while low < high {
            let middle = (low + high) / 2
            if parts[middle].end <= moment { low = middle + 1 } else { high = middle }
        }
        return low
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

extension AVAssetTrack {
    /// Where it really has something, in order. A film can begin late, or stop for a while.
    func parts() async throws -> [CMTimeRange] {
        let (range, segments) = try await load(.timeRange, .segments)
        var parts: [CMTimeRange] = []
        for segment in segments where !segment.isEmpty {
            let part = segment.timeMapping.target
            guard part.isValid, part.duration.seconds > 0 else { continue }
            // What was cut out of a film leaves two parts that touch each other. They may be a hair apart.
            if let last = parts.last, (part.start - last.end).seconds < 0.001 {
                parts[parts.count - 1] = last.union(part)
            } else {
                parts.append(part)
            }
        }
        if parts.isEmpty, range.isValid, range.duration.seconds > 0 { return [range] }
        return parts
    }

    /// Whether a part of it is shown faster or slower than it was recorded, or stands still. Windows cannot show that.
    func hasOtherSpeed() async throws -> Bool {
        let segments = try await load(.segments)
        for segment in segments where !segment.isEmpty {
            let shown = segment.timeMapping.target.duration.seconds, taken = segment.timeMapping.source.duration.seconds
            // Both are rounded, each to its own steps.
            if shown > 0, !(abs(taken - shown) <= 0.01 + shown / 1000) { return true }
        }
        return false
    }
}
