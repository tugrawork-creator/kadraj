import AVFoundation
import CoreMedia
import CoreVideo
import Foundation
import VideoToolbox

/// How much of a recording is kept when not the whole of it is wanted.
struct RecKeeping {
    /// A clip can be this long.
    var seconds: Double
    /// The pictures take no more memory than this. If they need more, fewer seconds are kept.
    var most: Int
}

/// The newest pieces of a track, oldest first. The first one can always be shown without an earlier one: what is too old
/// goes in whole stretches, from one such piece to the next.
struct RecBacklog {
    struct Piece {
        let time: CMTime
        /// Can be shown without the pieces before it.
        let isKey: Bool
        let data: Data
        let format: CMFormatDescription?
    }

    private(set) var pieces: [Piece] = []
    private(set) var bytes = 0
    private let length: CMTime
    private let most: Int

    init(seconds: Double, most: Int = .max) {
        length = CMTime(seconds: seconds, preferredTimescale: 1_000_000)
        self.most = most
    }

    mutating func append(_ piece: Piece) {
        guard piece.isKey || !pieces.isEmpty else { return }
        pieces.append(piece)
        bytes += piece.data.count

        var old = 0, freed = 0
        while let next = key(after: old), piece.time - pieces[next].time >= length || bytes - freed > most {
            for i in old..<next { freed += pieces[i].data.count }
            old = next
        }
        guard old > 0 else { return }
        pieces.removeFirst(old)
        bytes -= freed
    }

    mutating func removeAll() {
        pieces = []
        bytes = 0
    }

    private func key(after index: Int) -> Int? {
        var i = index + 1
        while i < pieces.count {
            if pieces[i].isKey { return i }
            i += 1
        }
        return nil
    }
}

/// The last seconds of a recording, in memory: the pictures compressed, the sound as it comes.
///
/// The first picture of every second can be shown without the ones before it, so a clip can begin at any second since
/// the recording began, and then nothing has to be compressed once more: it is written as fast as the disk takes it.
/// The sound only becomes AAC in the clip. That encoder needs a run-up, which would otherwise have to be cut off again.
final class RecMemory: RecSink, @unchecked Sendable {
    private let video: RecMediaWriter.Video?
    private let audio: RecMediaWriter.Audio?
    private var encoder: RecEncoder?
    /// Where the recording began.
    private var origin = CMTime.invalid
    /// The second whose first picture is there already.
    private var second = -1
    private var sounds: RecBacklog
    private var rate = 0.0
    private var channels = 0
    private var isClosed = false
    private var broken: OSStatus?

    /// The encoder works in a thread of its own. Everything below belongs to both.
    private let lock = NSLock()
    private var pictures: RecBacklog
    /// Pictures the encoder has not given back yet.
    private var pending = 0
    private var trouble: OSStatus?
    /// The picture that a second was to begin with has got lost.
    private var needsKey = false
    /// The encoder has made something.
    private var hasWorked = false
    /// Which encoder it is: what an earlier one still delivers is of no use.
    private var number = 0

    /// A clip is taken a little later than its key is pressed, and begins at a whole second.
    private static let sparePictures = 3.0
    private static let spareSound = 6.0
    /// So many pictures wait for the encoder at most. ScreenCaptureKit has eight to work with.
    private static let mostPending = 5
    /// Times that are this close are the same.
    static let slack = CMTime(value: 1, timescale: 1_000_000)

    init(keeping: RecKeeping, video: RecMediaWriter.Video?, audio: RecMediaWriter.Audio?) throws {
        self.video = video
        self.audio = audio
        pictures = RecBacklog(seconds: keeping.seconds + Self.sparePictures, most: keeping.most)
        sounds = RecBacklog(seconds: keeping.seconds + Self.spareSound)
        if let video { encoder = try RecEncoder(video) }
    }

    var isWriting: Bool { !isClosed && broken == nil }
    var hasFailed: Bool { broken != nil }
    var error: Error? { broken.map { NSError(domain: NSOSStatusErrorDomain, code: Int($0)) } }
    var takesPictures: Bool { lock.withLock { pending < Self.mostPending } }
    var takesSound: Bool { audio != nil }

    func begin(at time: CMTime) {
        origin = time
    }

    func append(_ picture: CVPixelBuffer, at time: CMTime) -> Bool {
        guard isWriting, origin.isValid, repaired(), let encoder else { return false }
        let now = Self.second(of: time, since: origin)
        let order = lock.withLock { () -> (isKey: Bool, number: Int) in
            let isKey = now > second || needsKey
            needsKey = false
            pending += 1
            return (isKey: isKey, number: number)
        }
        let status = encoder.encode(picture, at: time, asKey: order.isKey) { [weak self] status, piece in
            self?.take(piece, status: status, wasKey: order.isKey, from: order.number)
        }
        guard status == noErr else {
            // It will not call back.
            take(nil, status: status, wasKey: order.isKey, from: order.number)
            return false
        }
        second = max(second, now)
        return true
    }

    /// What the encoder has made, in its own thread.
    private func take(_ piece: RecBacklog.Piece?, status: OSStatus, wasKey: Bool, from number: Int) {
        lock.withLock {
            guard number == self.number else { return }
            pending -= 1
            if let piece {
                pictures.append(piece)
                hasWorked = true
            } else {
                // Left out by the encoder, or it has broken down.
                if wasKey { needsKey = true }
                if status != noErr { trouble = status }
            }
        }
    }

    /// An encoder can break down (the graphics driver starts anew, the Mac has slept). Another one takes its place then;
    /// what the first has made is no use to it. False: there is none that works.
    private func repaired() -> Bool {
        let state = lock.withLock { (trouble: trouble, hasWorked: hasWorked) }
        guard let status = state.trouble else { return true }
        RecLog.backend.error("The encoder has broken down: \(status)")
        encoder = nil
        guard state.hasWorked, let video, let fresh = try? RecEncoder(video) else {
            broken = status
            return false
        }
        encoder = fresh
        second = -1
        lock.withLock {
            number += 1
            pictures.removeAll()
            pending = 0
            needsKey = false
            hasWorked = false
            trouble = nil
        }
        return true
    }

    func append(_ sound: CMSampleBuffer) -> Bool {
        guard isWriting, let made = Self.samples(of: sound) else { return false }
        (rate, channels) = (made.rate, made.channels)
        sounds.append(RecBacklog.Piece(time: CMSampleBufferGetPresentationTimeStamp(sound), isKey: true,
                                       data: made.data, format: nil))
        return true
    }

    func endVideo() {}

    func finish(at stop: CMTime, completion: @escaping (RecError?) -> Void) {
        cancel()
        completion(nil)
    }

    func cancel() {
        isClosed = true
        encoder = nil
        sounds.removeAll()
        lock.withLock {
            number += 1
            pictures.removeAll()
        }
    }

    /// How much there is by now: a picture stands until the next one comes.
    var seconds: Double {
        guard isWriting, let first = lock.withLock({ pictures.pieces.first?.time }) else { return 0 }
        return max(0, (RecClock.now() - first).seconds)
    }

    /// Everything that is there up to `end`. It stays there; this is only a second look at it.
    func snapshot(until end: CMTime) -> RecSnapshot? {
        guard isWriting, origin.isValid else { return nil }
        encoder?.complete(until: end)
        let pictures = lock.withLock { self.pictures.pieces }
        return RecSnapshot(origin: origin, end: end, video: video, audio: audio, pictures: pictures,
                           sounds: sounds.pieces, rate: rate, channels: channels)
    }

    /// Whole seconds between the two.
    static func second(of time: CMTime, since origin: CMTime) -> Int {
        Int((time - origin + slack).seconds.rounded(.down))
    }

    /// 32-bit float samples, channel beside channel. ScreenCaptureKit sends them one channel after the other.
    private static func samples(of sound: CMSampleBuffer) -> (data: Data, rate: Double, channels: Int)? {
        guard let description = CMSampleBufferGetFormatDescription(sound) else { return nil }
        let format = AVAudioFormat(cmAudioFormatDescription: description)
        let count = CMSampleBufferGetNumSamples(sound)
        let channels = Int(format.channelCount)
        guard count > 0, channels > 0,
              let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(count)) else { return nil }
        buffer.frameLength = AVAudioFrameCount(count)
        guard CMSampleBufferCopyPCMDataIntoAudioBufferList(sound, at: 0, frameCount: Int32(count),
                                                           into: buffer.mutableAudioBufferList) == noErr,
              let planes = buffer.floatChannelData else { return nil }
        let step = buffer.stride
        var samples = [Float](repeating: 0, count: count * channels)
        for channel in 0..<channels {
            let plane = planes[channel]
            for frame in 0..<count { samples[frame * channels + channel] = plane[frame * step] }
        }
        return (samples.withUnsafeBytes { Data($0) }, format.sampleRate, channels)
    }
}

/// Compresses pictures as AVAssetWriter does for a movie of the same settings (see RecMovieFile), but hands them over
/// one by one.
private final class RecEncoder {
    private let video: RecMediaWriter.Video
    private let session: VTCompressionSession
    private var transfer: VTPixelTransferSession?
    private var pool: CVPixelBufferPool?

    init(_ video: RecMediaWriter.Video) throws {
        let hardware = [kVTVideoEncoderSpecification_EnableHardwareAcceleratedVideoEncoder: kCFBooleanTrue!] as CFDictionary
        let codec = video.codec == .hevc ? kCMVideoCodecType_HEVC : kCMVideoCodecType_H264
        var made: VTCompressionSession?
        let status = VTCompressionSessionCreate(allocator: kCFAllocatorDefault, width: Int32(video.width),
                                                height: Int32(video.height), codecType: codec,
                                                encoderSpecification: hardware, imageBufferAttributes: nil,
                                                compressedDataAllocator: nil, outputCallback: nil, refcon: nil,
                                                compressionSessionOut: &made)
        guard status == noErr, let made else {
            RecLog.backend.error("No encoder (\(video.codec.rawValue, privacy: .public)): \(status)")
            throw RecError.fileCreationFailed(String(localized: "Video kodlayıcı kullanılamıyor."))
        }
        self.video = video
        session = made

        let isHEVC = video.codec == .hevc
        let settings: [(CFString, CFTypeRef)] = [
            (kVTCompressionPropertyKey_RealTime, kCFBooleanTrue!),
            (kVTCompressionPropertyKey_AllowFrameReordering, kCFBooleanFalse!),
            (kVTCompressionPropertyKey_ProfileLevel,
             isHEVC ? kVTProfileLevel_HEVC_Main_AutoLevel : kVTProfileLevel_H264_High_AutoLevel),
            (kVTCompressionPropertyKey_AverageBitRate, NSNumber(value: video.bitrate)),
            (kVTCompressionPropertyKey_ExpectedFrameRate, NSNumber(value: video.fps)),
            (kVTCompressionPropertyKey_MaxKeyFrameInterval, NSNumber(value: max(1, video.fps * 2))),
            (kVTCompressionPropertyKey_MaxKeyFrameIntervalDuration, NSNumber(value: 2.0)),
            (kVTCompressionPropertyKey_ColorPrimaries, kCVImageBufferColorPrimaries_ITU_R_709_2),
            (kVTCompressionPropertyKey_TransferFunction, kCVImageBufferTransferFunction_ITU_R_709_2),
            (kVTCompressionPropertyKey_YCbCrMatrix, kCVImageBufferYCbCrMatrix_ITU_R_709_2),
        ]
        for (key, value) in settings {
            let status = VTSessionSetProperty(made, key: key, value: value)
            if status != noErr {
                RecLog.backend.notice("The encoder does not know \(key as String, privacy: .public): \(status)")
            }
        }
        VTCompressionSessionPrepareToEncodeFrames(made)
    }

    deinit {
        VTCompressionSessionInvalidate(session)
        if let transfer { VTPixelTransferSessionInvalidate(transfer) }
    }

    /// `done` is called in a thread of the encoder: without a piece when it has left the picture out.
    func encode(_ picture: CVPixelBuffer, at time: CMTime, asKey: Bool,
                done: @escaping (OSStatus, RecBacklog.Piece?) -> Void) -> OSStatus {
        guard let fitted = fitting(picture) else { return kVTPixelTransferNotSupportedErr }
        var options: CFDictionary?
        if asKey { options = [kVTEncodeFrameOptionKey_ForceKeyFrame: kCFBooleanTrue!] as CFDictionary }
        return VTCompressionSessionEncodeFrame(session, imageBuffer: fitted, presentationTimeStamp: time,
                                               duration: .invalid, frameProperties: options, infoFlagsOut: nil,
                                               outputHandler: { status, _, buffer in
            done(status, buffer.flatMap { Self.piece($0) })
        })
    }

    /// Returns when everything up to `time` has been given back.
    func complete(until time: CMTime) {
        VTCompressionSessionCompleteFrames(session, untilPresentationTimeStamp: time)
    }

    /// The encoder has only so many buffers, so what is kept is a copy.
    private static func piece(_ buffer: CMSampleBuffer) -> RecBacklog.Piece? {
        guard let block = CMSampleBufferGetDataBuffer(buffer) else { return nil }
        let length = CMBlockBufferGetDataLength(block)
        guard length > 0 else { return nil }
        var data = Data(count: length)
        let status = data.withUnsafeMutableBytes { (bytes: UnsafeMutableRawBufferPointer) -> OSStatus in
            guard let target = bytes.baseAddress else { return kCMBlockBufferBadPointerParameterErr }
            return CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: length, destination: target)
        }
        guard status == kCMBlockBufferNoErr else { return nil }
        let attachments = CMSampleBufferGetSampleAttachmentsArray(buffer, createIfNecessary: false) as? [[CFString: Any]]
        let needsOthers = attachments?.first?[kCMSampleAttachmentKey_NotSync] as? Bool ?? false
        return RecBacklog.Piece(time: CMSampleBufferGetPresentationTimeStamp(buffer), isKey: !needsOthers, data: data,
                                format: CMSampleBufferGetFormatDescription(buffer))
    }

    /// The picture in the size and the colours of the film. A movie file does this by itself.
    private func fitting(_ picture: CVPixelBuffer) -> CVPixelBuffer? {
        let hasSize = CVPixelBufferGetWidth(picture) == video.width && CVPixelBufferGetHeight(picture) == video.height
        if hasSize, Self.hasColours(picture) { return picture }
        if transfer == nil { makeTransfer() }
        guard let transfer, let pool else { return nil }
        var made: CVPixelBuffer?
        guard CVPixelBufferPoolCreatePixelBuffer(kCFAllocatorDefault, pool, &made) == kCVReturnSuccess, let made,
              VTPixelTransferSessionTransferImage(transfer, from: picture, to: made) == noErr else { return nil }
        for (key, value) in Self.colours { CVBufferSetAttachment(made, key, value, .shouldPropagate) }
        return made
    }

    private static let colours: [(CFString, CFString)] = [
        (kCVImageBufferColorPrimariesKey, kCVImageBufferColorPrimaries_ITU_R_709_2),
        (kCVImageBufferTransferFunctionKey, kCVImageBufferTransferFunction_ITU_R_709_2),
        (kCVImageBufferYCbCrMatrixKey, kCVImageBufferYCbCrMatrix_ITU_R_709_2),
    ]

    /// A picture that says nothing about its colours is taken as it is.
    private static func hasColours(_ picture: CVPixelBuffer) -> Bool {
        colours.allSatisfy { key, value in
            guard let own = CVBufferCopyAttachment(picture, key, nil) else { return true }
            return CFEqual(own, value)
        }
    }

    private func makeTransfer() {
        var made: VTPixelTransferSession?
        guard VTPixelTransferSessionCreate(allocator: kCFAllocatorDefault, pixelTransferSessionOut: &made) == noErr,
              let made else { return }
        let settings: [(CFString, CFTypeRef)] = [
            (kVTPixelTransferPropertyKey_ScalingMode, video.resizeAspect ? kVTScalingMode_Letterbox : kVTScalingMode_Normal),
            (kVTPixelTransferPropertyKey_DestinationColorPrimaries, kCVImageBufferColorPrimaries_ITU_R_709_2),
            (kVTPixelTransferPropertyKey_DestinationTransferFunction, kCVImageBufferTransferFunction_ITU_R_709_2),
            (kVTPixelTransferPropertyKey_DestinationYCbCrMatrix, kCVImageBufferYCbCrMatrix_ITU_R_709_2),
            (kVTPixelTransferPropertyKey_RealTime, kCFBooleanTrue!),
        ]
        for (key, value) in settings { VTSessionSetProperty(made, key: key, value: value) }
        let attributes: [CFString: Any] = [
            kCVPixelBufferPixelFormatTypeKey: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
            kCVPixelBufferWidthKey: video.width,
            kCVPixelBufferHeightKey: video.height,
            kCVPixelBufferIOSurfacePropertiesKey: [CFString: Any](),
        ]
        guard CVPixelBufferPoolCreate(kCFAllocatorDefault, nil, attributes as CFDictionary, &pool) == kCVReturnSuccess else {
            return
        }
        transfer = made
    }
}

/// What was kept of a recording at one moment. A clip is made of it while the recording goes on.
struct RecSnapshot: @unchecked Sendable {
    /// Where the recording began: clips begin whole seconds after it.
    let origin: CMTime
    let end: CMTime
    let video: RecMediaWriter.Video?
    let audio: RecMediaWriter.Audio?
    let pictures: [RecBacklog.Piece]
    let sounds: [RecBacklog.Piece]
    /// Of the sound: samples per second, and how many of them lie side by side.
    let rate: Double
    let channels: Int

    /// The last second that a clip can begin with if nothing from `moment` on is to be missing. Later than `moment` if
    /// so much is not kept.
    func beginning(for moment: CMTime) -> CMTime {
        var second = max(0, RecMemory.second(of: moment, since: origin))
        if let first = pictures.first ?? sounds.first {
            second = max(second, RecMemory.second(of: first.time, since: origin))
        }
        return origin + CMTime(value: CMTimeValue(second), timescale: 1)
    }

    /// Writes what there is from `start` (see `beginning(for:)`) to the end. Without any of it there is no file.
    func write(to url: URL, from start: CMTime) async throws -> RecMediaWriter.Outcome {
        try await withCheckedThrowingContinuation { (done: CheckedContinuation<RecMediaWriter.Outcome, Error>) in
            // The game comes first.
            DispatchQueue.global(qos: .utility).async {
                done.resume(with: Result { try self.writeNow(to: url, from: start) })
            }
        }
    }

    private func writeNow(to url: URL, from start: CMTime) throws -> RecMediaWriter.Outcome {
        let shown = shownPictures(from: start)
        let samples = hasSound ? heard(from: start) : []
        guard !shown.isEmpty || !samples.isEmpty else { return RecMediaWriter.Outcome(videoFrames: 0, audioBuffers: 0) }
        // Without it nobody knows what the pictures are.
        guard shown.allSatisfy({ $0.format != nil }) else { throw RecError.writing(nil) }

        try? FileManager.default.removeItem(at: url)
        let writer: AVAssetWriter
        do {
            writer = try AVAssetWriter(outputURL: url, fileType: .mov)
        } catch {
            throw RecError.fileCreationFailed(error.localizedDescription)
        }
        writer.shouldOptimizeForNetworkUse = false
        var video: AVAssetWriterInput?, sound: AVAssetWriterInput?
        if let format = shown.first?.format {
            let input = AVAssetWriterInput(mediaType: .video, outputSettings: nil, sourceFormatHint: format)
            input.mediaTimeScale = 60_000
            video = input
        }
        if let audio, !samples.isEmpty {
            sound = AVAssetWriterInput(mediaType: .audio, outputSettings: RecMovieFile.outputSettings(for: audio))
        }
        for input in [video, sound].compactMap({ $0 }) {
            input.expectsMediaDataInRealTime = false
            guard writer.canAdd(input) else {
                throw RecError.fileCreationFailed(input.mediaType == .video ? String(localized: "Video izi eklenemedi.")
                                                                            : String(localized: "Ses izi eklenemedi."))
            }
            writer.add(input)
        }
        guard writer.startWriting() else {
            throw writer.error.map { RecError.writing($0) }
                ?? RecError.fileCreationFailed(String(localized: "Yazıcı başlatılamadı."))
        }
        do {
            writer.startSession(atSourceTime: start)
            let buffers = try feed(writer, shown, to: video, samples, to: sound, from: start)
            writer.endSession(atSourceTime: end)
            let done = DispatchSemaphore(value: 0)
            writer.finishWriting { done.signal() }
            done.wait()
            switch writer.status {
            case .completed: return RecMediaWriter.Outcome(videoFrames: shown.count, audioBuffers: buffers)
            case .cancelled: throw RecError.diskFull        // not by us: the disk has filled up (no error is given)
            default: throw RecError.writing(writer.error)
            }
        } catch {
            if writer.status == .writing { writer.cancelWriting() }
            try? FileManager.default.removeItem(at: url)
            throw error
        }
    }

    /// Gives the writer pictures and sound as it wants them. Returns the number of pieces of the sound.
    private func feed(_ writer: AVAssetWriter, _ shown: [RecBacklog.Piece], to video: AVAssetWriterInput?,
                      _ samples: [Float], to sound: AVAssetWriterInput?, from start: CMTime) throws -> Int {
        let format = soundFormat
        guard sound == nil || format != nil else { throw RecError.writing(nil) }
        let frames = sound == nil ? 0 : samples.count / max(1, channels)
        let part = max(1, Int(rate / 4))
        var picture = video == nil ? shown.count : 0
        var frame = 0, buffers = 0
        while picture < shown.count || frame < frames {
            guard writer.status == .writing else { throw RecError.writing(writer.error) }
            var isWaiting = true
            if let video, picture < shown.count, video.isReadyForMoreMediaData {
                // The first one is there from the very beginning.
                let time = picture == 0 ? start : shown[picture].time
                guard let buffer = Self.buffer(shown[picture], at: time), video.append(buffer) else {
                    throw RecError.writing(writer.error)
                }
                picture += 1
                if picture == shown.count { video.markAsFinished() }
                isWaiting = false
            }
            if let sound, let format, frame < frames, sound.isReadyForMoreMediaData {
                let count = min(part, frames - frame)
                let time = start + CMTime(value: CMTimeValue(frame), timescale: CMTimeScale(rate.rounded()))
                guard let buffer = Self.buffer(samples, from: frame, count: count, channels: channels, format: format, at: time),
                      sound.append(buffer) else {
                    throw RecError.writing(writer.error)
                }
                frame += count
                buffers += 1
                if frame == frames { sound.markAsFinished() }
                isWaiting = false
            }
            if isWaiting { Thread.sleep(forTimeInterval: 0.002) }
        }
        return buffers
    }

    // MARK: - Pictures

    /// Beginning with one that can be shown without those before it.
    private func shownPictures(from start: CMTime) -> [RecBacklog.Piece] {
        guard let first = pictures.firstIndex(where: { $0.isKey && $0.time + RecMemory.slack >= start }) else { return [] }
        return pictures[first...].filter { $0.time < end }
    }

    private static func buffer(_ piece: RecBacklog.Piece, at time: CMTime) -> CMSampleBuffer? {
        guard let format = piece.format, let block = memory(of: piece.data.count, filledBy: { target in
            piece.data.withUnsafeBytes { (source: UnsafeRawBufferPointer) in
                _ = memcpy(target, source.baseAddress!, source.count)
            }
        }) else { return nil }
        var timing = CMSampleTimingInfo(duration: .invalid, presentationTimeStamp: time, decodeTimeStamp: .invalid)
        var size = piece.data.count
        var made: CMSampleBuffer?
        guard CMSampleBufferCreateReady(allocator: kCFAllocatorDefault, dataBuffer: block, formatDescription: format,
                                        sampleCount: 1, sampleTimingEntryCount: 1, sampleTimingArray: &timing,
                                        sampleSizeEntryCount: 1, sampleSizeArray: &size,
                                        sampleBufferOut: &made) == noErr, let made else { return nil }
        if !piece.isKey, let all = CMSampleBufferGetSampleAttachmentsArray(made, createIfNecessary: true),
           CFArrayGetCount(all) > 0 {
            let attachments = unsafeBitCast(CFArrayGetValueAtIndex(all, 0), to: CFMutableDictionary.self)
            CFDictionarySetValue(attachments, Unmanaged.passUnretained(kCMSampleAttachmentKey_NotSync).toOpaque(),
                                 Unmanaged.passUnretained(kCFBooleanTrue).toOpaque())
        }
        return made
    }

    private static func memory(of length: Int, filledBy fill: (UnsafeMutableRawPointer) -> Void) -> CMBlockBuffer? {
        guard length > 0 else { return nil }
        var made: CMBlockBuffer?
        guard CMBlockBufferCreateWithMemoryBlock(allocator: kCFAllocatorDefault, memoryBlock: nil, blockLength: length,
                                                 blockAllocator: kCFAllocatorDefault, customBlockSource: nil,
                                                 offsetToData: 0, dataLength: length,
                                                 flags: kCMBlockBufferAssureMemoryNowFlag,
                                                 blockBufferOut: &made) == kCMBlockBufferNoErr, let made else { return nil }
        var target: UnsafeMutablePointer<CChar>?
        guard CMBlockBufferGetDataPointer(made, atOffset: 0, lengthAtOffsetOut: nil, totalLengthOut: nil,
                                          dataPointerOut: &target) == kCMBlockBufferNoErr, let target else { return nil }
        fill(UnsafeMutableRawPointer(target))
        return made
    }

    // MARK: - Sound

    private var hasSound: Bool { audio != nil && rate > 0 && channels > 0 && !sounds.isEmpty }

    private var soundFormat: CMFormatDescription? {
        let bytes = UInt32(channels * MemoryLayout<Float>.size)
        var description = AudioStreamBasicDescription(mSampleRate: rate, mFormatID: kAudioFormatLinearPCM,
                                                      mFormatFlags: kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked,
                                                      mBytesPerPacket: bytes, mFramesPerPacket: 1, mBytesPerFrame: bytes,
                                                      mChannelsPerFrame: UInt32(channels), mBitsPerChannel: 32, mReserved: 0)
        var made: CMAudioFormatDescription?
        CMAudioFormatDescriptionCreate(allocator: kCFAllocatorDefault, asbd: &description, layoutSize: 0, layout: nil,
                                       magicCookieSize: 0, magicCookie: nil, extensions: nil, formatDescriptionOut: &made)
        return made
    }

    /// The sound from `start` to the end, silence where there was none.
    private func heard(from start: CMTime) -> [Float] {
        let frames = max(0, Int(((end - start).seconds * rate).rounded()))
        let width = channels * MemoryLayout<Float>.size
        var all = [Float](repeating: 0, count: frames * channels)
        all.withUnsafeMutableBytes { (target: UnsafeMutableRawBufferPointer) in
            guard let to = target.baseAddress else { return }
            var next = Int.min
            for piece in sounds {
                var position = Int(((piece.time - start).seconds * rate).rounded())
                // They lie end to end: rounding must not tear them apart.
                if next != Int.min, abs(position - next) <= 2 { position = next }
                let count = piece.data.count / width
                next = position + count
                let first = max(0, -position), last = min(count, frames - position)
                guard first < last else { continue }
                piece.data.withUnsafeBytes { (source: UnsafeRawBufferPointer) in
                    guard let from = source.baseAddress else { return }
                    _ = memcpy(to + (position + first) * width, from + first * width, (last - first) * width)
                }
            }
        }
        return all
    }

    private static func buffer(_ samples: [Float], from frame: Int, count: Int, channels: Int, format: CMFormatDescription,
                               at time: CMTime) -> CMSampleBuffer? {
        let width = channels * MemoryLayout<Float>.size
        guard let block = memory(of: count * width, filledBy: { target in
            samples.withUnsafeBytes { (source: UnsafeRawBufferPointer) in
                _ = memcpy(target, source.baseAddress! + frame * width, count * width)
            }
        }) else { return nil }
        var made: CMSampleBuffer?
        guard CMAudioSampleBufferCreateReadyWithPacketDescriptions(allocator: kCFAllocatorDefault, dataBuffer: block,
                                                                  formatDescription: format, sampleCount: count,
                                                                  presentationTimeStamp: time, packetDescriptions: nil,
                                                                  sampleBufferOut: &made) == noErr else { return nil }
        return made
    }
}

extension RecMediaWriter {
    /// The last seconds before `moment`, see `snapshot(until:)`. From any thread. What was seen and heard at a moment
    /// arrives a little later, so this waits for it, but not for long: a source that is quiet sends nothing at all.
    func lastSeconds(before moment: CMTime) async -> RecSnapshot? {
        for round in 1...20 {
            try? await Task.sleep(nanoseconds: 50_000_000)
            if round > 1, await hasArrived(moment) { break }
        }
        return await withCheckedContinuation { (done: CheckedContinuation<RecSnapshot?, Never>) in
            queue.async { done.resume(returning: self.snapshot(until: moment)) }
        }
    }

    private func hasArrived(_ moment: CMTime) async -> Bool {
        await withCheckedContinuation { (done: CheckedContinuation<Bool, Never>) in
            queue.async { done.resume(returning: self.hasSound(until: moment)) }
        }
    }
}
