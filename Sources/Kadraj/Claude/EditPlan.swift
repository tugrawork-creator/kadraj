import Foundation

/// Carries out what Claude wants to change in a project. The same rules hold as for somebody who does it by hand in the
/// editor: nothing can come out of this that could not be made there, too. Says the same as on Windows (EditPlan.cs).
final class EditPlan {
    /// A cut this close to the border of a word was meant to be there (seconds).
    private static let beside = 0.02
    /// Less than this is only a flash (seconds of the video).
    private static let flash = 1.0

    private static let views = ["corner", "beside", "full", "hidden"]
    private static let kinds: [LayoutKind] = [.bubble, .split, .camera, .screen]
    private static let corners = ["top left", "top right", "bottom left", "bottom right"]
    private static let sides = ["left", "right", "top", "bottom"]
    /// In the order of AspectRatio
    static let shapes = ["as recorded", "16:9", "9:16", "1:1", "4:3", "4:5"]

    private(set) var project: Project
    private let events: RecordingEvents
    private let wanted: Arguments
    /// What became different from what was asked for, and what is worth a second look.
    var notes: [String] = []

    init(_ project: Project, _ events: RecordingEvents, _ wanted: Arguments) {
        self.project = project
        self.events = events
        self.wanted = wanted
    }

    /// Throws a ToolProblem that names everything that is not right; then `project` is of no use any more.
    /// - masks: the areas that Claude has covered before. They give way to new ones, those of the user never do.
    /// - voice: listens to the microphone; nil = nobody can be heard
    /// Returns the areas that Claude has covered now.
    func apply(own masks: [UUID], voice: () async throws -> WordTimes?) async throws -> [UUID] {
        let before = project
        if let name = wanted.text("name") {
            project.name = String(name.prefix(160)).trimmingCharacters(in: .whitespacesAndNewlines)
        }
        // The shape first: it decides on which side of the screen there is room for a camera.
        readShape()
        readFrame()
        readFace()
        readCamera()
        readCameraParts()
        readFill(before)
        try await readClips(voice)
        readZooms()
        readPointer()
        readSubtitles()
        readSound()
        let own = readHidden(masks)
        try wanted.check()
        project = EditorViewModel.normalized(project, fallback: before)
        warn()
        return own
    }

    private func say(_ number: Double, _ digits: Int = 2) -> String { Arguments.say(number, digits) }

    // MARK: - The picture

    private func readShape() {
        if let area = wanted.object("crop")?.rectangle(EditorViewModel.smallestCrop) {
            let isEverything = area.width > 0.9995 && area.height > 0.9995
            Arrangement.setCrop(&project, isEverything ? nil : area)
        }
        if let shape = wanted.choice("shape", Self.shapes) {
            Arrangement.setAspect(&project, AspectRatio.allCases[shape])
        }
    }

    private func readFrame() {
        guard let frame = wanted.object("frame") else { return }
        var style = project.style
        let margin = frame.number("margin", 0, 0.3), radius = frame.number("corner_radius", 0, 60)
        let shadow = frame.number("shadow", 0, 1)
        if let margin { style.padding = margin }
        if let radius {
            style.cornerRadius = radius
        } else if margin == 0 {
            // Round corners at the edge of the video would let the background through.
            style.cornerRadius = 0
        }
        if let shadow { style.shadowOpacity = shadow }
        if let background = frame.text("background") {
            let digits = background.dropFirst()
            if background.lowercased() == "none" {
                style.background.kind = .none
            } else if background.lowercased() == "blur" {
                style.background.kind = .video
            } else if background.hasPrefix("#"), digits.count == 6, digits.allSatisfy({ $0.isHexDigit }),
                      let colour = UInt32(digits, radix: 16) {
                style.background.kind = .solid
                style.background.solid = RGBAColor(hex: colour)
            } else {
                frame.complain("background", "has to be a colour like \"#1E1E2E\", \"none\" or \"blur\"")
            }
        }
        project.style = style
    }

    /// Last of what belongs to the picture: how much room there is depends on all the rest.
    private func readFill(_ before: Project) {
        guard wanted.flag("fill") == true else { return }
        guard Arrangement.placeAspect(project) != nil else {
            notes.append("fill changes nothing here: a video with the shape \"as recorded\" has the shape of what is seen of the recording.")
            return
        }
        // What filled the old place is cut anew for this one, and not cut once more.
        Arrangement.keepFilled(&project, before: before)
        project.crop = Arrangement.cropToCanvas(project) ?? project.crop
    }

    // MARK: - The camera

    /// Where the face is in a recording that shows it together with everything else.
    private func readFace() {
        guard let area = wanted.object("face")?.rectangle(EditorViewModel.smallestCrop) else { return }
        if project.hasCameraFilm {
            wanted.complain("face", "the camera has a picture of its own in this recording, camera says how it is seen")
        } else if project.screen.isCamera {
            wanted.complain("face", "this recording is one of the camera alone")
        } else {
            project.face = area
            if !project.cameraStyle.visible, !wanted.has("camera"), !wanted.has("camera_parts") {
                notes.append("The face counts as the camera now, but the camera is hidden. Say with camera how it is seen.")
            }
        }
    }

    private func hasCamera(_ field: String) -> Bool {
        if project.hasCameraVideo { return true }
        wanted.complain(field, "there is no camera picture in this recording" + (project.screen.isCamera ? ""
            : ". If a face is seen in the recording itself, say with face where"))
        return false
    }

    private var isWide: Bool { Arrangement.isWide(project) }

    private func readCamera() {
        guard let camera = wanted.object("camera"), hasCamera("camera") else { return }
        // A copy: the project is looked at while this is being changed.
        var style = project.cameraStyle
        readPlacement(camera, &style)
        if let shape = camera.choice("shape", ["circle", "rounded", "square"]) { style.shape = CameraShape.allCases[shape] }
        style.mirror = camera.flag("mirrored") ?? style.mirror
        if project.isFaceInFilm, camera.has("mirrored") {
            notes.append("The face is a part of the recording and is never mirrored, so mirrored changes nothing.")
        }
        style.transition = camera.number("transition", 0, 2) ?? style.transition
        project.cameraStyle = style
    }

    private func readCameraParts() {
        guard let parts = wanted.objects("camera_parts"), parts.isEmpty || hasCamera("camera_parts") else { return }
        var layouts: [LayoutSegment] = []
        for a in parts {
            let range = a.part(project.duration, EditorViewModel.minimumLayoutLength)
            // What is not said is as in the rest of the video.
            var part = project.cameraStyle.like(.bubble, isWide: isWide)
            if !a.has("view") { a.complain("view", "is missing") }
            readPlacement(a, &part)
            guard let range else { continue }
            part.start = range.start
            part.end = range.end
            layouts.append(part)
        }
        project.layouts = layouts
    }

    private func readPlacement<Placement: CameraPlacement>(_ a: Arguments, _ at: inout Placement) {
        let isWide = self.isWide
        let view = a.choice("view", Self.views), corner = a.choice("corner", Self.corners)
        let side = a.choice("side", Self.sides)
        if let view { at.become(Self.kinds[view], isWide: isWide) }
        if let corner {
            at.corner = ScreenCorner.allCases[corner]
            at.place = nil
        }
        if let place = a.object("place") {
            let x = place.number("x", 0, 1, isNeeded: true), y = place.number("y", 0, 1, isNeeded: true)
            let there = BubblePlace(x: x ?? 0.5, y: y ?? 0.5)
            at.place = there
            at.corner = there.nearestCorner
        }
        at.size = a.number("size", 0.1, 0.6) ?? at.size
        at.share = a.number("share", Arrangement.shares.lowerBound, Arrangement.shares.upperBound) ?? at.share
        guard let side else { return }
        let asked = CameraSide.allCases[side]
        at.side = asked
        at.turn(isWide: isWide)
        if at.side != asked {
            let shape = isWide ? "wide" : "tall"
            notes.append("The video is \(shape), so the camera lies on the \(at.side.rawValue) side instead of the \(asked.rawValue) side.")
        }
    }

    // MARK: - Cuts

    private func readClips(_ voice: () async throws -> WordTimes?) async throws {
        if let keep = wanted.objects("keep") {
            var clips: [ClipSegment] = []
            var isRight = true
            for a in keep {
                let range = EditorViewModel.speedRange
                let speed = a.number("speed", range.lowerBound, range.upperBound) ?? 1
                let part = a.part(project.duration, EditorViewModel.minimumClipLength)
                if part == nil { isRight = false }
                guard isRight, let part else { continue }
                let clip = ClipSegment(sourceStart: besideWord(part.start), sourceEnd: besideWord(part.end), speed: speed)
                if clip.sourceEnd - clip.sourceStart > 0.001 {
                    clips.append(clip)
                } else {
                    notes.append("The part from \(say(part.start)) to \(say(part.end)) was only a piece of a word and is left out.")
                }
            }
            if !clips.isEmpty {
                let ordered = inOrder(clips)
                project.clips = ordered
            } else if isRight {
                let why = keep.isEmpty ? "" : ", there are only pieces of words in these parts"
                wanted.complain("keep", "nothing would be left of the video" + why)
            }
        }
        guard let pause = wanted.number("cut_pauses", IdleRules.tightestPause, 5) else { return }
        guard let heard = try await voice() else {
            wanted.complain("cut_pauses", "nobody can be heard in this recording, so there are no pauses to cut")
            return
        }
        let pauses = heard.pauses(shortest: pause).map { IdlePart(start: $0.start, end: $0.end) }
        let length = project.outputDuration
        let left = IdleRules.apply(to: project.clips, pauses, speed: 0, worth: IdleRules.pauseWorth)
        if left.isEmpty {
            wanted.complain("cut_pauses", "nothing would be left: nobody speaks in what is kept")
        } else {
            project.clips = left
        }
        notes.append("Pauses: \(say(length - project.outputDuration, 1)) s were cut out.")
    }

    /// A cut inside of a word goes to that side of it where it loses least.
    private func besideWord(_ at: Double) -> Double {
        guard let spoken = events.spoken, let i = spoken.item(at: at), let word = spoken.items[i].word else { return at }
        let around = Digest.around(spoken, word: word)
        if at - around.start < Self.beside || around.end - at < Self.beside { return at }
        let better = at <= spoken.words[word].middle ? around.start : around.end
        let text = spoken.words[word].text
        notes.append("The cut at \(say(at)) was inside of the word \"\(text)\" and is at \(say(better)) now.")
        return better
    }

    private func inOrder(_ clips: [ClipSegment]) -> [ClipSegment] {
        var result: [ClipSegment] = []
        for clip in clips.sorted(by: { $0.sourceStart < $1.sourceStart }) {
            guard let last = result.last, clip.sourceStart <= last.sourceEnd + 0.001 else {
                result.append(clip)
                continue
            }
            let overlaps = clip.sourceStart < last.sourceEnd - 0.001
            if clip.speed == last.speed {
                result[result.count - 1].sourceEnd = max(last.sourceEnd, clip.sourceEnd)
            } else if overlaps {
                let starts = "\(say(last.sourceStart)) and \(say(clip.sourceStart))"
                wanted.complain("keep", "the parts that begin at \(starts) overlap and have different speeds")
            } else {
                result.append(clip)
            }
            if overlaps {
                notes.append("Parts of keep overlapped at \(say(clip.sourceStart)). They are one part now.")
            }
        }
        return result
    }

    // MARK: - Zooms, pointer, text, sound

    private var hasPointer: Bool { project.screen.hasPointer && !events.cursor.isEmpty }

    private func readZooms() {
        guard let parts = wanted.objects("zooms") else { return }
        var zooms: [ZoomSegment] = []
        for a in parts {
            let range = a.part(project.duration, EditorViewModel.minimumZoomLength)
            let scales = EditorViewModel.zoomScaleRange
            let scale = a.number("scale", scales.lowerBound, scales.upperBound, isNeeded: true)
            let x = a.number("x", 0, 1), y = a.number("y", 0, 1)
            if a.has("x") != a.has("y") {
                a.complain("", "x and y belong together")
            } else if !a.has("x"), !hasPointer {
                a.complain("", "x and y are missing, and this recording has no mouse pointer that could be followed")
            }
            guard let range else { continue }
            var zoom = ZoomSegment(start: range.start, end: range.end, scale: scale ?? 2)
            if let x, let y { zoom.focus = .manual(x: x, y: y) }
            zooms.append(zoom)
        }
        project.zooms = zooms
    }

    private func readPointer() {
        if let pointer = wanted.object("pointer") {
            var style = project.cursorStyle
            style.visible = pointer.flag("visible") ?? style.visible
            style.size = pointer.number("size", 0.5, 4) ?? style.size
            style.showClicks = pointer.flag("shows_clicks") ?? style.showClicks
            style.hideWhenIdle = pointer.flag("hides_when_still") ?? style.hideWhenIdle
            project.cursorStyle = style
            if !hasPointer {
                notes.append("This recording has no mouse pointer of its own, so the settings for it change nothing.")
            }
        }
        if let isVisible = wanted.flag("shortcuts") { project.keyStyle.visible = isVisible }
    }

    private func readSubtitles() {
        guard let subtitles = wanted.object("subtitles") else { return }
        var style = project.subtitles
        style.visible = subtitles.flag("visible") ?? true
        if let look = subtitles.choice("look", ["box", "outline"]) { style.look = SubtitleLook.allCases[look] }
        if let length = subtitles.choice("length", ["two lines", "one line", "few words"]) {
            style.length = SubtitleLength.allCases[length]
        }
        if let position = subtitles.choice("position", ["bottom", "middle", "top"]) {
            style.position = SubtitlePosition.allCases[position]
        }
        style.size = subtitles.number("size", 0.5, 2) ?? style.size
        if style.visible, events.spoken == nil { subtitles.complain("", Digest.noText) }
        project.subtitles = style
    }

    private func readSound() {
        guard let sound = wanted.object("sound") else { return }
        var audio = project.audio
        // What is switched off keeps its volume, for whoever switches it on again.
        if let microphone = sound.number("microphone", 0, AudioSettings.loudest) {
            audio.micMuted = microphone <= 0
            if microphone > 0 { audio.micVolume = microphone }
        }
        if let computer = sound.number("computer", 0, AudioSettings.loudest) {
            audio.systemMuted = computer <= 0
            if computer > 0 { audio.systemVolume = computer }
            if project.screen.isFilm {
                notes.append("This is a ready video with one sound, which microphone sets. computer changes nothing.")
            }
        }
        project.audio = audio
    }

    // MARK: - What nobody shall read

    private func readHidden(_ own: [UUID]) -> [UUID] {
        guard let areas = wanted.objects("hide") else { return own }
        var masks = project.masks.filter { !own.contains($0.id) }
        var made: [UUID] = []
        for a in areas {
            let range = a.part(project.duration, EditorViewModel.minimumMaskLength)
            let area = a.rectangle(EditorViewModel.smallestMask)
            let how = a.choice("how", ["blur", "pixelate", "cover"])
            guard let range, let area else { continue }
            var mask = MaskSegment(start: range.start, end: range.end, x: area.x, y: area.y,
                                   width: area.width, height: area.height)
            if let how { mask.kind = MaskKind.allCases[how] }
            masks.append(mask)
            made.append(mask.id)
        }
        project.masks = masks
        return made
    }

    // MARK: - A second look

    /// Seconds of the video that a part of the recording has.
    private func played(_ from: Double, _ to: Double) -> Double {
        var sum = 0.0
        for clip in project.clips {
            let length = min(to, clip.sourceEnd) - max(from, clip.sourceStart)
            sum += max(0, length) / max(clip.speed, 0.01)
        }
        return sum
    }

    private func warn() {
        if wanted.has("keep") || wanted.has("camera_parts") {
            for part in project.layouts {
                let seconds = played(part.start, part.end)
                let what = "The camera's place from \(say(part.start)) to \(say(part.end))"
                if seconds <= 0.001 {
                    notes.append(what + " is never seen: that part was cut out.")
                } else if seconds < Self.flash {
                    notes.append("\(what) is seen for only \(say(seconds, 1)) s in the video. That looks like a flash.")
                }
            }
        }
        if wanted.has("keep") || wanted.has("zooms") || wanted.has("camera_parts") {
            for zoom in project.zooms {
                let what = "The zoom from \(say(zoom.start)) to \(say(zoom.end))"
                let part = LayoutTimeline.part(in: project, at: (zoom.start + zoom.end) / 2)
                let kind = part?.kind ?? project.cameraStyle.kind
                if played(zoom.start, zoom.end) <= 0.001 {
                    notes.append(what + " is never seen: that part was cut out.")
                } else if project.hasCameraVideo, kind == .camera {
                    notes.append(what + " enlarges the camera: only the camera is seen there.")
                }
            }
        }
        if wanted.has("keep"), !wanted.has("cut_pauses") {
            for clip in project.clips where clip.outputDuration < Self.flash {
                let what = "The part from \(say(clip.sourceStart)) to \(say(clip.sourceEnd))"
                notes.append("\(what) is only \(say(clip.outputDuration, 1)) s long in the video.")
            }
        }
    }
}
