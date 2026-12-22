import Foundation
import CoreGraphics

/// Where screen and camera lie on a canvas while nothing is zoomed: from the style, or from a part of the video that
/// has a layout of its own. Rectangles are in CI coordinates (origin BOTTOM-LEFT, pixels of the render size). The
/// numbers match windows/src/Rendering/Layout.cs: the same project must look the same on both systems.
struct Arrangement: Equatable {
    /// Between these the camera's part can be chosen.
    static let shares = 0.2...0.6
    /// Between camera and screen, in parts of the padding around them.
    private static let gap: CGFloat = 0.6

    let kind: LayoutKind
    /// nil: only the camera is seen, or only the screen.
    private(set) var screen: CGRect?
    private(set) var camera: CGRect?
    private(set) var screenRadius: CGFloat = 0
    private(set) var cameraRadius: CGFloat = 0
    /// The bubble was put somewhere else than into a corner.
    private(set) var isFree = false

    init(project: Project, placement: some CameraPlacement, canvas: CGSize) {
        kind = project.hasCameraVideo ? placement.kind : .screen
        switch kind {
        case .split:
            let parts = Self.split(project, placement, canvas)
            screen = parts.screen
            camera = parts.camera
            cameraRadius = Self.frameRadius(project, parts.camera, canvas)
        case .camera:
            camera = CGRect(origin: .zero, size: canvas)
        case .screen:
            screen = Self.screenRect(project, canvas)
        case .bubble:
            screen = Self.screenRect(project, canvas)
            let rect = Self.bubble(placement, margin: project.cameraStyle.margin, canvas: canvas)
            camera = rect
            cameraRadius = Self.bubbleRadius(project.cameraStyle, side: rect.width)
            isFree = placement.place != nil
        }
        if let screen { screenRadius = Self.frameRadius(project, screen, canvas) }
    }

    /// Where the recording lies while no camera is beside it.
    static func screenRect(_ project: Project, _ canvas: CGSize) -> CGRect {
        let padding = Self.padding(project, canvas)
        let available = CGRect(x: padding, y: padding, width: max(0, canvas.width - padding * 2),
                               height: max(0, canvas.height - padding * 2))
        let aspect = project.shownAspect ?? 16.0 / 10.0
        var screenW = available.width
        var screenH = screenW / CGFloat(aspect)
        if screenH > available.height {
            screenH = available.height
            screenW = screenH * CGFloat(aspect)
        }
        let roundedW = filled(screenW.rounded(), canvas.width, padding)
        let roundedH = filled(screenH.rounded(), canvas.height, padding)
        return CGRect(x: (available.midX - roundedW / 2).rounded(), y: (available.midY - roundedH / 2).rounded(),
                      width: roundedW, height: roundedH)
    }

    /// Both the canvas and what lies on it have whole pixels. If there is nothing around a recording that has the shape
    /// of its place, one or two of them could be left over, and a line of the background would be seen there: it is made
    /// wider by them.
    private static func filled(_ size: CGFloat, _ room: CGFloat, _ padding: CGFloat) -> CGFloat {
        padding == 0 && room - size <= 2 ? room : size
    }

    private static func padding(_ project: Project, _ canvas: CGSize) -> CGFloat {
        let fraction = project.style.padding.isFinite ? min(max(project.style.padding, 0), 0.45) : 0.08
        return CGFloat(fraction) * min(canvas.width, canvas.height)
    }

    /// The corners of the recording, and of a camera beside it.
    private static func frameRadius(_ project: Project, _ frame: CGRect, _ canvas: CGSize) -> CGFloat {
        let radius = project.style.cornerRadius.isFinite ? min(max(project.style.cornerRadius, 0), 1000) : 0
        return min(CGFloat(radius) * (min(canvas.width, canvas.height) / 1080), min(frame.width, frame.height) / 2)
    }

    // MARK: Bubble

    private static func side(_ size: Double, _ shortSide: CGFloat) -> CGFloat {
        max(2, (CGFloat(size.isFinite ? min(max(size, 0.05), 0.9) : 0.24) * shortSide).rounded())
    }

    private static func margin(_ margin: Double, _ shortSide: CGFloat) -> CGFloat {
        (CGFloat(margin.isFinite ? min(max(margin, 0), 0.3) : 0.04) * shortSide).rounded()
    }

    private static func bubble(_ placement: some CameraPlacement, margin: Double, canvas: CGSize) -> CGRect {
        let shortSide = min(canvas.width, canvas.height)
        let side = Self.side(placement.size, shortSide), margin = Self.margin(margin, shortSide)
        let place = placement.bubblePlace
        let x = (margin + place.x * (canvas.width - 2 * margin - side)).rounded()
        // Counted from the top, like in Kadraj for Windows: the same pixels there.
        let y = (margin + place.y * (canvas.height - 2 * margin - side)).rounded()
        return CGRect(x: x, y: canvas.height - y - side, width: side, height: side)
    }

    /// The place for a bubble whose middle shall be there (canvas pixels from the TOP left). It sticks to the edges and
    /// to the middle of its room as soon as it is closer to them than `reach`.
    static func place(_ placement: some CameraPlacement, margin: Double, middle: CGPoint, canvas: CGSize,
                      reach: CGFloat) -> CGPoint {
        let shortSide = min(canvas.width, canvas.height)
        let side = Self.side(placement.size, shortSide), margin = Self.margin(margin, shortSide)
        func stuck(_ x: CGFloat, _ room: CGFloat) -> CGFloat {
            guard room > 0 else { return 0.5 }
            var best = min(max(x / room, 0), 1), distance = reach
            for place: CGFloat in [0, 0.5, 1] where abs(x - place * room) <= distance {
                distance = abs(x - place * room)
                best = place
            }
            return best
        }
        return CGPoint(x: stuck(middle.x - side / 2 - margin, canvas.width - 2 * margin - side),
                       y: stuck(middle.y - side / 2 - margin, canvas.height - 2 * margin - side))
    }

    private static func bubbleRadius(_ style: CameraStyle, side: CGFloat) -> CGFloat {
        switch style.shape {
        case .circle: return side / 2
        case .roundedRect: return CGFloat(style.roundness.isFinite ? min(max(style.roundness, 0), 0.5) : 0.22) * side
        case .square: return 0
        }
    }

    // MARK: Side by side

    /// The camera gets its share of the length, and what the screen cannot use of it. It is as high as the screen
    /// beside it (or as wide as the one above), unless that made a strip of it.
    private static func split(_ project: Project, _ placement: some CameraPlacement, _ canvas: CGSize)
        -> (screen: CGRect, camera: CGRect) {
        let side = placement.side
        let isBeside = side.isBeside, isFirst = side == .left || side == .top
        let room = measure(project, side, canvas)
        let share = CGFloat(placement.share.isFinite ? min(max(placement.share, shares.lowerBound), shares.upperBound) : 0.3)
        let cameraLength = max(share * room.rest, room.rest - room.most)
        let screenLength = room.rest - cameraLength, depth = screenLength * room.slope
        var w = isBeside ? cameraLength : depth, h = isBeside ? depth : cameraLength
        w = min(w, h * 16 / 9)
        h = min(h, w * 2)

        var cameraSize = CGSize(width: max(2, w.rounded()), height: max(2, h.rounded()))
        var screenSize = CGSize(width: max(2, (isBeside ? screenLength : depth).rounded()),
                                height: max(2, (isBeside ? depth : screenLength).rounded()))
        if isBeside {
            cameraSize.height = filled(cameraSize.height, canvas.height, room.padding)
            screenSize.height = filled(screenSize.height, canvas.height, room.padding)
        } else {
            cameraSize.width = filled(cameraSize.width, canvas.width, room.padding)
            screenSize.width = filled(screenSize.width, canvas.width, room.padding)
        }
        let gap = (room.padding * Self.gap).rounded()
        func centered(_ size: CGSize) -> CGPoint {
            CGPoint(x: ((canvas.width - size.width) / 2).rounded(), y: ((canvas.height - size.height) / 2).rounded())
        }
        var screen = centered(screenSize), camera = centered(cameraSize)
        if isBeside {
            let begin = ((canvas.width - cameraSize.width - gap - screenSize.width) / 2).rounded()
            camera.x = isFirst ? begin : begin + screenSize.width + gap
            screen.x = isFirst ? begin + cameraSize.width + gap : begin
        } else {
            let begin = ((canvas.height - cameraSize.height - gap - screenSize.height) / 2).rounded()
            camera.y = isFirst ? begin : begin + screenSize.height + gap
            screen.y = isFirst ? begin + cameraSize.height + gap : begin
        }
        // Counted from the top until here.
        func rect(_ origin: CGPoint, _ size: CGSize) -> CGRect {
            CGRect(x: origin.x, y: canvas.height - origin.y - size.height, width: size.width, height: size.height)
        }
        return (rect(screen, screenSize), rect(camera, cameraSize))
    }

    /// - rest: the length that the two share
    /// - most: the length of a screen that fills the other direction completely
    /// - slope: the screen's size in the other direction for each pixel of its length
    private static func measure(_ project: Project, _ side: CameraSide, _ canvas: CGSize)
        -> (padding: CGFloat, rest: CGFloat, most: CGFloat, slope: CGFloat) {
        let isBeside = side.isBeside
        let padding = Self.padding(project, canvas)
        let aspect = CGFloat(project.shownAspect ?? 16.0 / 10.0)
        let slope = isBeside ? 1 / aspect : aspect
        return (padding: padding,
                rest: max(0, (isBeside ? canvas.width : canvas.height) - 2 * padding - padding * gap),
                most: max(0, (isBeside ? canvas.height : canvas.width) - 2 * padding) / slope,
                slope: slope)
    }

    /// The share that the camera gets in any case: below it, choosing one changes nothing.
    static func leastShare(_ project: Project, _ side: CameraSide, canvas: CGSize) -> Double {
        let room = measure(project, side, canvas)
        return room.rest > 0 ? Double(min(max((room.rest - room.most) / room.rest, 0), 1)) : 1
    }

    // MARK: Shape of the picture

    /// The picture has room for a camera beside the screen. Otherwise it belongs above or below it.
    static func isWide(_ project: Project) -> Bool {
        let size = CompositionBuilder.renderSize(for: project, longSide: 1000)
        return size.width > size.height * 1.2
    }

    /// The picture has got another shape: cameras beside the screen go above or below it, or the other way round.
    static func follow(_ project: inout Project, wasWide: Bool) {
        let isWide = Self.isWide(project)
        guard isWide != wasWide else { return }
        project.cameraStyle.turn(isWide: isWide)
        for i in project.layouts.indices { project.layouts[i].turn(isWide: isWide) }
    }

    static func setAspect(_ project: inout Project, _ aspect: AspectRatio) {
        let wasWide = isWide(project)
        project.style.aspect = aspect
        follow(&project, wasWide: wasWide)
    }

    /// With the aspect ratio "Auto", what is left of the recording makes the shape of the picture.
    static func setCrop(_ project: inout Project, _ crop: CropArea?) {
        let wasWide = isWide(project)
        project.crop = crop
        follow(&project, wasWide: wasWide)
    }

    // MARK: Filling the place of the screen

    /// Width / height of the place that the screen gets: the canvas, or what a camera beside it leaves. nil: the canvas
    /// takes its shape from the recording, so there is nothing to be filled.
    static func placeAspect(_ project: Project) -> Double? {
        guard let canvas = project.style.aspect.ratio else { return nil }
        let main = project.cameraStyle
        guard project.hasCameraVideo, main.kind == .split else { return canvas }
        // The size doesn't matter, only the shape.
        let size = CGSize(width: canvas * 1000, height: 1000)
        let room = measure(project, main.side, size)
        let share = main.share.isFinite ? min(max(main.share, shares.lowerBound), shares.upperBound) : 0.3
        let length = Double(room.rest) * (1 - share)
        let depth = Double((main.side.isBeside ? size.height : size.width) - 2 * room.padding)
        guard length > 0, depth > 0 else { return canvas }
        return main.side.isBeside ? length / depth : depth / length
    }

    /// Width / height of a part of the recording. nil: nobody knows how large it is.
    private static func aspect(_ project: Project, of part: CGRect) -> Double? {
        let width = Double(project.screen.pixelWidth) * Double(part.width)
        let height = Double(project.screen.pixelHeight) * Double(part.height)
        return width > 0 && height > 0 ? width / height : nil
    }

    /// The largest piece of a part of the recording that has this shape, around its middle.
    static func largest(_ project: Project, in part: CGRect, aspect: Double) -> CGRect {
        guard let own = Self.aspect(project, of: part) else { return part }
        // Narrower than the part, or lower.
        let w = own > aspect ? part.width * CGFloat(aspect / own) : part.width
        let h = own > aspect ? part.height : part.height * CGFloat(own / aspect)
        return CGRect(x: part.minX + (part.width - w) / 2, y: part.minY + (part.height - h) / 2, width: w, height: h)
    }

    private static func has(_ project: Project, _ part: CGRect, aspect: Double) -> Bool {
        guard let own = Self.aspect(project, of: part) else { return false }
        return abs(own - aspect) < aspect * 0.01
    }

    /// The largest part of what is shown now that fills the place of the screen, around its middle. nil: the canvas takes
    /// its shape from the recording, or what is shown has that shape already.
    static func cropToCanvas(_ project: Project) -> CropArea? {
        let shown = project.shownArea
        guard let place = placeAspect(project), aspect(project, of: shown) != nil,
              !has(project, shown, aspect: place) else { return nil }
        return CropArea(largest(project, in: shown, aspect: place))
    }

    /// The recording was cut to the shape of its place, so that nothing is left free beside it.
    static func isFilled(_ project: Project) -> Bool {
        guard project.crop != nil, let place = placeAspect(project) else { return false }
        return has(project, project.shownArea, aspect: place)
    }

    /// What fills a place of another shape instead of this part of the recording: its middle stays where it was, unless
    /// there is an edge, and how much is enlarged, too.
    /// - was: the shape of the place that the part fills now
    static func reshaped(_ project: Project, _ part: CGRect, from was: Double, to place: Double) -> CGRect {
        let next = largest(project, in: CropArea.everything, aspect: place)
        let much = min(1, part.width / largest(project, in: CropArea.everything, aspect: was).width)
        let w = next.width * much, h = next.height * much
        let x = min(max(part.midX - w / 2, 0), 1 - w), y = min(max(part.midY - h / 2, 0), 1 - h)
        return CGRect(x: x, y: y, width: w, height: h)
    }

    /// A recording that filled its place goes on doing so when that gets another shape: because the camera gets more of
    /// it, or the canvas is turned.
    /// - before: the project before the change
    /// - chosen: the one in which somebody chose what is shown, if that of `before` was only made from it for another
    ///   place. Going on from there, the middle would move away from an edge with every step, and once everything is shown
    ///   it is forgotten.
    static func keepFilled(_ project: inout Project, before: Project, chosen: Project? = nil) {
        let chosen = chosen ?? before
        guard let place = placeAspect(project), project.crop == before.crop, isFilled(chosen),
              let own = placeAspect(chosen) else { return }
        if let was = placeAspect(before), abs(was - place) < 1e-9 { return }
        project.crop = CropArea(reshaped(project, chosen.shownArea, from: own, to: place))
    }

    // MARK: The face above, the game below

    /// An upright video for phones: above it the camera, below it the game or whatever else was recorded, and nothing
    /// around them.
    static func stack(_ project: inout Project) {
        let before = project
        setAspect(&project, .portrait9x16)
        project.style.padding = 0
        project.style.cornerRadius = 0
        project.cameraStyle.kind = .split
        project.cameraStyle.side = .top
        // As high as the camera's picture is when it is as wide as the video, but within what suits both.
        project.cameraStyle.share = min(max(9.0 / 16 / project.cameraAspect, 0.35), 0.45)
        keepFilled(&project, before: before)
        project.crop = cropToCanvas(project) ?? project.crop
    }

    /// It looks like that already. How much of it the camera gets is a matter of taste.
    static func isStacked(_ project: Project) -> Bool {
        let camera = project.cameraStyle
        return project.hasCameraVideo && project.style.aspect == .portrait9x16 && project.style.padding == 0
            && camera.kind == .split && camera.side == .top && cropToCanvas(project) == nil
    }
}

// MARK: - Choosing one

extension CameraPlacement {
    var title: String { kind.title(side: side) }

    /// To the side where there is room for the camera.
    mutating func turn(isWide: Bool) {
        switch side {
        case .top where isWide: side = .left
        case .bottom where isWide: side = .right
        case .left where !isWide: side = .top
        case .right where !isWide: side = .bottom
        default: break
        }
    }

    /// Another layout. Beside the screen, the camera begins where there is room for it.
    mutating func become(_ kind: LayoutKind, isWide: Bool) {
        if kind == .split && self.kind != .split { turn(isWide: isWide) }
        self.kind = kind
    }

    /// What it would be as this kind.
    func like(_ kind: LayoutKind, isWide: Bool) -> LayoutSegment {
        var like = LayoutSegment(start: 0, end: 0, layout: self.kind, side: side, share: share, size: size,
                                 corner: corner, place: place)
        like.become(kind, isWide: isWide)
        return like
    }

    /// For changes that the look of the camera and a part of the video can undergo alike.
    mutating func edit(_ change: (inout any CameraPlacement) -> Void) {
        var placement: any CameraPlacement = self
        change(&placement)
        if let changed = placement as? Self { self = changed }
    }

    /// The place of a bubble in the room that the margin leaves, 0 ... 1 from the left and from the top. Corners stay
    /// corners, which older versions know, too.
    var bubblePlace: CGPoint {
        get {
            if let place {
                return CGPoint(x: place.x.isFinite ? min(max(place.x, 0), 1) : 0.5,
                               y: place.y.isFinite ? min(max(place.y, 0), 1) : 0.5)
            }
            return CGPoint(x: corner == .topRight || corner == .bottomRight ? 1 : 0,
                           y: corner == .bottomLeft || corner == .bottomRight ? 1 : 0)
        }
        set {
            let x = Double(min(max(newValue.x, 0), 1)), y = Double(min(max(newValue.y, 0), 1))
            let there = BubblePlace(x: x, y: y)
            corner = there.nearestCorner
            place = (x == 0 || x == 1) && (y == 0 || y == 1) ? nil : there
        }
    }
}

// MARK: - In the course of the video

/// Which arrangement there is at each moment of the recording, and how one becomes the next.
struct LayoutTimeline {
    /// From here until the next one begins.
    private struct Section {
        var start: Double
        /// Whose layout is seen; nil: none's, but the look of all the rest.
        var part: LayoutSegment?
    }

    private struct Stretch {
        var start: Double
        /// How long it takes until the picture has become this one, SOURCE seconds.
        var change: Double = 0
        var arrangement: Arrangement
    }

    /// Clips that are closer together go on without a cut.
    private static let tolerance = 0.02
    /// One step of the playhead and a little more, seconds of the video.
    private static let picture = 0.034

    private let stretches: [Stretch]

    init(project: Project, canvas: CGSize) {
        var stretches: [Stretch] = []
        for section in Self.sections(of: project) {
            let arrangement: Arrangement
            if let part = section.part {
                arrangement = Arrangement(project: project, placement: part, canvas: canvas)
            } else {
                arrangement = Arrangement(project: project, placement: project.cameraStyle, canvas: canvas)
            }
            // From one to another that is just the same nothing changes.
            if stretches.last?.arrangement != arrangement {
                stretches.append(Stretch(start: section.start, arrangement: arrangement))
            }
        }

        let wanted = project.cameraStyle.transition
        let transition = wanted.isFinite ? min(max(wanted, 0), 5) : 0.6
        for i in stretches.indices.dropFirst() {
            var change = Self.seen(project.clips, from: stretches[i].start, for: transition)
            // Each one is complete before the next begins.
            if i + 1 < stretches.count { change = min(change, stretches[i + 1].start - stretches[i].start) }
            stretches[i].change = change
        }
        self.stretches = stretches
    }

    /// Whose layout is seen from when on: where parts overlap, that of the uppermost. What is shorter than a picture was
    /// not meant, as between two parts that were to follow each other; it would only flash.
    private static func sections(of project: Project) -> [Section] {
        var sections = [Section(start: -Double.infinity, part: nil)]
        guard project.hasCameraVideo else { return sections }
        let clips = project.clips
        var parts: [(segment: LayoutSegment, start: Double, end: Double)] = []
        for segment in inOrder(project.layouts) {
            let start = edge(clips, segment.start), end = edge(clips, segment.end)
            if start < end { parts.append((segment: segment, start: start, end: end)) }
        }
        for moment in parts.flatMap({ [$0.start, $0.end] }).sorted() {
            let uppermost = parts.last(where: { $0.start <= moment && moment < $0.end })
            let seen: LayoutSegment? = uppermost?.segment
            var last = sections[sections.count - 1]
            if seen != last.part, sections.count > 1, moment - last.start < pictureLength(clips, at: last.start) {
                sections.removeLast()
                last = sections[sections.count - 1]
            }
            if seen != last.part { sections.append(Section(start: moment, part: seen)) }
        }
        return sections
    }

    /// The parts as they lie above each other, the uppermost last: the one that begins last, and of those that begin
    /// together the one that ends first. Otherwise nobody would ever see it.
    static func inOrder(_ parts: [LayoutSegment]) -> [LayoutSegment] {
        var order: [LayoutSegment] = []
        for part in parts {
            var place = order.count
            while place > 0, isAbove(order[place - 1], part) { place -= 1 }
            order.insert(part, at: place)
        }
        return order
    }

    private static func isAbove(_ a: LayoutSegment, _ b: LayoutSegment) -> Bool {
        abs(a.start - b.start) < picture ? a.end < b.end : a.start > b.start
    }

    /// The part whose layout is seen at a moment (SOURCE seconds).
    static func part(in project: Project, at time: Double) -> LayoutSegment? {
        guard let section = sections(of: project).last(where: { $0.start <= time }) else { return nil }
        return section.part
    }

    /// The piece of the recording around a moment in which nothing was cut out, and the speed at this moment. nil: the
    /// moment itself was cut out.
    private static func piece(_ clips: [ClipSegment], at moment: Double) -> (start: Double, end: Double, speed: Double)? {
        var start = 0.0, end = -Double.infinity
        var found: Double?
        for clip in clips where clip.sourceDuration > 0 {
            let goesOn = abs(clip.sourceStart - end) <= tolerance
            if found != nil && !goesOn { break }
            if !goesOn { start = clip.sourceStart }
            end = clip.sourceEnd
            if found == nil && moment < end { found = clip.speed.isFinite ? min(max(clip.speed, 0.05), 100) : 1 }
        }
        guard let speed = found, moment >= start else { return nil }
        return (start: start, end: end, speed: speed)
    }

    /// An edge that is less than a picture away from a cut, or from an end of the video, was meant to be there.
    private static func edge(_ clips: [ClipSegment], _ moment: Double) -> Double {
        guard let around = piece(clips, at: moment) else { return moment }
        let cut = moment - around.start <= around.end - moment ? around.start : around.end
        return abs(moment - cut) < picture * around.speed ? cut : moment
    }

    /// How much of the recording a picture lasts at this moment; 0 where it was cut out.
    private static func pictureLength(_ clips: [ClipSegment], at moment: Double) -> Double {
        guard let around = piece(clips, at: moment) else { return 0 }
        return picture * around.speed
    }

    /// How long a change that begins at this moment may take. It goes at the speed of the clip, so that it always looks
    /// the same. Where something was cut out the picture jumps anyway: there it changes at once, as it does at the
    /// beginning of the video.
    private static func seen(_ clips: [ClipSegment], from moment: Double, for transition: Double) -> Double {
        guard let around = piece(clips, at: moment), moment > around.start else { return 0 }
        return min(transition * around.speed, around.end - moment)
    }

    /// The arrangement at a moment (SOURCE seconds).
    /// - before: the one that is just turning into it; nil: it is complete
    /// - progress: 0 ... 1, eased
    func state(at time: Double) -> (arrangement: Arrangement, before: Arrangement?, progress: CGFloat) {
        let i = stretches.lastIndex { $0.start <= time } ?? 0
        let stretch = stretches[i]
        let x = stretch.change > 0 ? max(0, (time - stretch.start) / stretch.change) : 1
        guard x < 1, i > 0 else { return (stretch.arrangement, nil, 1) }
        return (stretch.arrangement, stretches[i - 1].arrangement, CGFloat(x * x * x * (x * (x * 6 - 15) + 10)))
    }

    /// True if one of them is like this.
    func contains(where condition: (Arrangement) -> Bool) -> Bool {
        stretches.contains { condition($0.arrangement) }
    }
}

// MARK: - One moment

/// Enlarges the whole canvas: place * scale + (x, y).
struct CanvasZoom {
    var scale: CGFloat = 1
    var x: CGFloat = 0
    var y: CGFloat = 0

    init() {}

    init(scale: CGFloat, x: CGFloat, y: CGFloat) {
        self.scale = scale
        self.x = x
        self.y = y
    }

    /// The part of the canvas around the focus fills the whole canvas, without leaving it.
    init(_ state: ZoomState, screen: CGRect, canvas: CGSize) {
        let s = CGFloat(state.scale.isFinite ? min(max(state.scale, 1), 20) : 1)
        guard s > 1.0001 else { return }
        let focusX = screen.minX + (state.center.x.isFinite ? state.center.x : 0.5) * screen.width
        let focusY = screen.maxY - (state.center.y.isFinite ? state.center.y : 0.5) * screen.height
        let vw = canvas.width / s, vh = canvas.height / s
        scale = s
        x = -min(max(focusX - vw / 2, 0), canvas.width - vw) * s
        y = -min(max(focusY - vh / 2, 0), canvas.height - vh) * s
    }

    var transform: CGAffineTransform { CGAffineTransform(a: scale, b: 0, c: 0, d: scale, tx: x, ty: y) }
}

/// Where everything is at one moment: an arrangement with its zoom, or something between two of them.
struct Pose {
    struct Screen {
        /// The recording (its shown part) lies at `picture` and is seen inside of `frame`. Over the whole canvas both
        /// are the same; beside a camera the zoom stays in its frame.
        var frame: CGRect
        var picture: CGRect
        var radius: CGFloat
        /// How much the recording is enlarged by the zoom.
        var scale: CGFloat = 1
        /// 1: the cursor ends at the frame. 0: it may hang over its edge.
        var cut: CGFloat = 0

        /// Normalized place on the recording (TOP-LEFT origin) -> canvas
        func point(_ p: CGPoint) -> CGPoint {
            CGPoint(x: picture.minX + p.x * picture.width, y: picture.maxY - p.y * picture.height)
        }
    }

    struct Camera {
        var rect: CGRect
        var radius: CGFloat
        var opacity: CGFloat = 1
        /// 0: it has the shadow of a bubble, 1: that of the screen. Below 0: none, it fills the picture.
        var framing: CGFloat
        /// How much of its border is there, 0 ... 1.
        var border: CGFloat = 1
    }

    /// nil while one arrangement turns into another
    var still: Arrangement?
    /// What has become of the background
    var zoom = CanvasZoom()
    var screen: Screen?
    var camera: Camera?

    private init() {}

    /// - zoom: that of the whole canvas
    /// - inside: the zoom inside of the frame
    init(_ arrangement: Arrangement, zoom: CanvasZoom = CanvasZoom(), inside: ZoomState? = nil) {
        still = arrangement
        if let rect = arrangement.screen {
            if arrangement.kind == .split {
                var picture = rect
                var s: CGFloat = 1
                if let inside, inside.scale.isFinite { s = CGFloat(min(max(inside.scale, 1), 20)) }
                if let inside, s > 1.0001 {
                    let w = rect.width * s, h = rect.height * s
                    let left = rect.minX - min(max(inside.center.x * w - rect.width / 2, 0), w - rect.width)
                    let top = rect.maxY + min(max(inside.center.y * h - rect.height / 2, 0), h - rect.height)
                    picture = CGRect(x: left, y: top - h, width: w, height: h)
                } else {
                    s = 1
                }
                screen = Screen(frame: rect, picture: picture, radius: arrangement.screenRadius, scale: s, cut: 1)
            } else {
                self.zoom = zoom
                let place = rect.applying(zoom.transform)
                screen = Screen(frame: place, picture: place, radius: arrangement.screenRadius * zoom.scale, scale: zoom.scale)
            }
        }
        if let rect = arrangement.camera {
            camera = Camera(rect: rect, radius: arrangement.cameraRadius,
                            framing: arrangement.kind == .split ? 1 : arrangement.kind == .camera ? -1 : 0,
                            border: arrangement.kind == .camera ? 0 : 1)
        }
    }

    /// Without any zoom, for the editor.
    init(project: Project, canvas: CGSize, at time: Double) {
        let state = LayoutTimeline(project: project, canvas: canvas).state(at: time)
        self = Pose(state.arrangement)
        if let before = state.before { self = Pose.between(Pose(before), self, state.progress) }
    }

    /// What only one of the two shows stays where it is there: the other covers or uncovers it.
    static func between(_ a: Pose, _ b: Pose, _ u: CGFloat) -> Pose {
        func mix(_ a: CGFloat, _ b: CGFloat) -> CGFloat { a + (b - a) * u }
        func mix(_ a: CGRect, _ b: CGRect) -> CGRect {
            let left = mix(a.minX, b.minX), bottom = mix(a.minY, b.minY)
            return CGRect(x: left, y: bottom, width: mix(a.maxX, b.maxX) - left, height: mix(a.maxY, b.maxY) - bottom)
        }
        var pose = Pose()
        if let from = a.screen ?? b.screen, let to = b.screen ?? a.screen {
            let first = a.screen != nil ? a.zoom : b.zoom, second = b.screen != nil ? b.zoom : a.zoom
            pose.zoom = CanvasZoom(scale: mix(first.scale, second.scale), x: mix(first.x, second.x), y: mix(first.y, second.y))
            pose.screen = Screen(frame: mix(from.frame, to.frame), picture: mix(from.picture, to.picture),
                                 radius: mix(from.radius, to.radius), scale: mix(from.scale, to.scale), cut: mix(from.cut, to.cut))
        }
        if let from = a.camera ?? b.camera, let to = b.camera ?? a.camera {
            let framing = from.framing < 0 ? to.framing : to.framing < 0 ? from.framing : mix(from.framing, to.framing)
            pose.camera = Camera(rect: mix(from.rect, to.rect), radius: mix(from.radius, to.radius),
                                 opacity: mix(a.camera?.opacity ?? 0, b.camera?.opacity ?? 0), framing: framing,
                                 border: mix(from.border, to.border))
        }
        return pose
    }
}
