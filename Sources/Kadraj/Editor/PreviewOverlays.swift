import SwiftUI
import AVFoundation

/// Canvas <-> view conversions for the preview. The canvas is shown aspect-fit inside the view;
/// canvas coordinates are Core Image style (pixels, origin bottom-left), normalized coordinates are
/// 0...1 inside the WHOLE screen recording with origin top-left, whatever is left of it by the crop.
struct PreviewCanvasMapper {
    let videoRect: CGRect
    let renderSize: CGSize
    /// Where screen and camera are right now, without any zoom.
    let pose: Pose
    /// The shown part of the recording, in normalized coordinates.
    let shown: CGRect

    @MainActor
    init(_ viewModel: EditorViewModel, in size: CGSize) {
        let project = viewModel.previewProject
        renderSize = viewModel.previewRenderSize
        videoRect = AVMakeRect(aspectRatio: renderSize, insideRect: CGRect(origin: .zero, size: size))
        pose = Pose(project: project, canvas: renderSize, at: viewModel.shownSource)
        shown = project.shownArea
    }

    /// Where that part lies; empty while only the camera is seen.
    var screenRect: CGRect { pose.screen?.frame ?? .zero }

    /// What a zoom fills: the frame beside the camera, or the whole canvas.
    var stage: CGRect {
        if let screen = pose.screen, screen.cut > 0.5 { return screen.frame }
        return CGRect(origin: .zero, size: renderSize)
    }

    var isValid: Bool {
        videoRect.width > 1 && videoRect.height > 1 && renderSize.width > 1 && renderSize.height > 1
            && screenRect.width > 1 && screenRect.height > 1
    }

    func viewPoint(canvas p: CGPoint) -> CGPoint {
        CGPoint(x: videoRect.minX + p.x / renderSize.width * videoRect.width,
                y: videoRect.minY + (renderSize.height - p.y) / renderSize.height * videoRect.height)
    }

    func canvasPoint(view p: CGPoint) -> CGPoint {
        CGPoint(x: (p.x - videoRect.minX) / videoRect.width * renderSize.width,
                y: renderSize.height - (p.y - videoRect.minY) / videoRect.height * renderSize.height)
    }

    func canvasPoint(normalized n: CGPoint) -> CGPoint {
        CGPoint(x: screenRect.minX + (n.x - shown.minX) / shown.width * screenRect.width,
                y: screenRect.maxY - (n.y - shown.minY) / shown.height * screenRect.height)
    }

    func normalized(view p: CGPoint) -> CGPoint {
        let c = canvasPoint(view: p)
        return CGPoint(x: shown.minX + (c.x - screenRect.minX) / screenRect.width * shown.width,
                       y: shown.minY + (screenRect.maxY - c.y) / screenRect.height * shown.height)
    }

    /// The same, but never outside of what is shown.
    func normalizedInside(view p: CGPoint) -> CGPoint {
        let n = normalized(view: p)
        return CGPoint(x: min(max(n.x, shown.minX), shown.maxX), y: min(max(n.y, shown.minY), shown.maxY))
    }

    func viewRect(canvas r: CGRect) -> CGRect {
        let topLeft = viewPoint(canvas: CGPoint(x: r.minX, y: r.maxY))
        let bottomRight = viewPoint(canvas: CGPoint(x: r.maxX, y: r.minY))
        return CGRect(x: topLeft.x, y: topLeft.y, width: bottomRight.x - topLeft.x, height: bottomRight.y - topLeft.y)
    }

    func viewRect(normalized r: CGRect) -> CGRect {
        let topLeft = viewPoint(canvas: canvasPoint(normalized: CGPoint(x: r.minX, y: r.minY)))
        let bottomRight = viewPoint(canvas: canvasPoint(normalized: CGPoint(x: r.maxX, y: r.maxY)))
        return CGRect(x: topLeft.x, y: topLeft.y, width: bottomRight.x - topLeft.x, height: bottomRight.y - topLeft.y)
    }

    /// The part of the stage that stays visible at `scale` (stage / scale centred on the focus,
    /// clamped inside the stage — the same rule the renderer uses), in view coordinates.
    func zoomViewport(focus n: CGPoint, scale: Double) -> CGRect {
        let s = CGFloat(max(scale, 1))
        let focus = canvasPoint(normalized: n), stage = self.stage
        let w = stage.width / s, h = stage.height / s
        let x = min(max(focus.x - w / 2, stage.minX), stage.maxX - w)
        let y = min(max(focus.y - h / 2, stage.minY), stage.maxY - h)
        return viewRect(canvas: CGRect(x: x, y: y, width: w, height: h))
    }
}

/// Gives what is drawn over the preview the mapper for the picture that is shown there right now.
struct PreviewMappedOverlay<Content: View>: View {
    let viewModel: EditorViewModel
    @ViewBuilder let content: (PreviewCanvasMapper, CGSize) -> Content

    var body: some View {
        GeometryReader { geo in
            let mapper = PreviewCanvasMapper(viewModel, in: geo.size)
            if mapper.isValid {
                content(mapper, geo.size)
            }
        }
    }
}

// MARK: - Taking hold of a rectangle

/// Which part of a rectangle the mouse holds. The same rules as on Windows.
struct PreviewGrip: Hashable {
    /// -1 = left or upper side, 1 = right or lower side, both 0 = the middle
    var x = 0
    var y = 0

    /// nil = beside it
    init?(_ rect: CGRect, at p: CGPoint, reach: CGFloat) {
        guard rect.insetBy(dx: -reach, dy: -reach).contains(p) else { return nil }
        // Small rectangles keep a middle to take hold of.
        let dx = min(reach, rect.width / 4), dy = min(reach, rect.height / 4)
        x = p.x < rect.minX + dx ? -1 : p.x > rect.maxX - dx ? 1 : 0
        y = p.y < rect.minY + dy ? -1 : p.y > rect.maxY - dy ? 1 : 0
    }

    private static func clamp(_ v: CGFloat, _ low: CGFloat, _ high: CGFloat) -> CGFloat { min(max(v, low), max(low, high)) }

    /// The rectangle (fractions) after moving the mouse by that much.
    /// - ratio: width / height that it keeps, both of them fractions; nil = any shape
    func drag(_ from: CGRect, by delta: CGSize, smallest: CGFloat, ratio: CGFloat? = nil) -> CGRect {
        let clamp = Self.clamp
        if x == 0, y == 0 {
            return from.offsetBy(dx: clamp(delta.width, -from.minX, 1 - from.maxX),
                                 dy: clamp(delta.height, -from.minY, 1 - from.maxY))
        }
        if let ratio { return drag(from, by: delta, smallest: smallest, keeping: ratio) }
        var left = from.minX, right = from.maxX, top = from.minY, bottom = from.maxY
        if x < 0 { left = clamp(left + delta.width, 0, right - smallest) }
        if x > 0 { right = clamp(right + delta.width, min(1, left + smallest), 1) }
        if y < 0 { top = clamp(top + delta.height, 0, bottom - smallest) }
        if y > 0 { bottom = clamp(bottom + delta.height, min(1, top + smallest), 1) }
        return CGRect(x: left, y: top, width: right - left, height: bottom - top)
    }

    private func drag(_ from: CGRect, by delta: CGSize, smallest: CGFloat, keeping ratio: CGFloat) -> CGRect {
        let clamp = Self.clamp
        // As large as the pulled edge wants it. A corner moves along the diagonal, so both directions count for half.
        let wide: CGFloat = from.width + CGFloat(x) * delta.width
        let high: CGFloat = (from.height + CGFloat(y) * delta.height) * ratio
        let wanted: CGFloat = x == 0 ? high : y == 0 ? wide : (wide + high) / 2
        // The opposite edge stays where it is. Without one it grows to both sides.
        let across: CGFloat = x < 0 ? from.maxX : x > 0 ? 1 - from.minX : 1
        let down: CGFloat = y < 0 ? from.maxY : y > 0 ? 1 - from.minY : 1
        let most: CGFloat = min(across, down * ratio)
        let width: CGFloat = clamp(wanted, min(most, smallest * max(1, ratio)), most), height: CGFloat = width / ratio
        let left: CGFloat = x < 0 ? from.maxX - width : x > 0 ? from.minX : clamp(from.midX - width / 2, 0, 1 - width)
        let top: CGFloat = y < 0 ? from.maxY - height : y > 0 ? from.minY : clamp(from.midY - height / 2, 0, 1 - height)
        return CGRect(x: left, y: top, width: width, height: height)
    }

    var pointer: PointerStyle {
        switch (x, y) {
        case (0, 0): return .grabIdle
        case (-1, -1): return .frameResize(position: .topLeading)
        case (1, -1): return .frameResize(position: .topTrailing)
        case (-1, 1): return .frameResize(position: .bottomLeading)
        case (1, 1): return .frameResize(position: .bottomTrailing)
        case (-1, _): return .frameResize(position: .leading)
        case (1, _): return .frameResize(position: .trailing)
        case (_, -1): return .frameResize(position: .top)
        default: return .frameResize(position: .bottom)
        }
    }
}

/// Lets the user move and resize a rectangle (normalized coordinates) that is drawn over the preview.
private struct PreviewRectangleGesture: ViewModifier {
    let mapper: PreviewCanvasMapper
    let rect: CGRect
    let reach: CGFloat
    let smallest: CGFloat
    /// See `PreviewGrip.drag`.
    var ratio: CGFloat?
    @Binding var isDragging: Bool
    /// The mouse takes it (true) or lets it go.
    var hold: (Bool) -> Void = { _ in }
    let change: (CGRect) -> Void

    private struct Drag {
        let grip: PreviewGrip
        let rect: CGRect
        let start: CGPoint
    }

    @State private var drag: Drag?
    @State private var hovered: PreviewGrip?

    func body(content: Content) -> some View {
        content
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { value in
                        if drag == nil {
                            guard let grip = PreviewGrip(mapper.viewRect(normalized: rect), at: value.startLocation, reach: reach)
                            else { return }
                            drag = Drag(grip: grip, rect: rect, start: mapper.normalized(view: value.startLocation))
                            isDragging = true
                            hold(true)
                        }
                        guard let drag, value.translation != .zero else { return }
                        let now = mapper.normalized(view: value.location)
                        change(drag.grip.drag(drag.rect, by: CGSize(width: now.x - drag.start.x, height: now.y - drag.start.y),
                                              smallest: smallest, ratio: ratio))
                    }
                    .onEnded { _ in
                        drag = nil
                        isDragging = false
                        hold(false)
                    }
            )
            .onContinuousHover { phase in
                if case .active(let p) = phase {
                    hovered = PreviewGrip(mapper.viewRect(normalized: rect), at: p, reach: reach)
                } else {
                    hovered = nil
                }
            }
            .pointerStyle((drag?.grip ?? hovered)?.pointer)
    }
}

// MARK: - Camera

/// The bubble of the camera can be taken by the mouse and put anywhere.
struct PreviewBubbleEditor: View {
    let viewModel: EditorViewModel
    @State private var grip: PreviewBubbleGrip? = nil

    var body: some View {
        if viewModel.canMoveBubble {
            PreviewMappedOverlay(viewModel: viewModel) { mapper, _ in
                if let shown = arrangement(mapper), shown.kind == .bubble, let bubble = shown.camera {
                    let points = mapper.videoRect.width / mapper.renderSize.width
                    PreviewBubbleFrame(viewModel: viewModel, rect: mapper.viewRect(canvas: bubble),
                                       radius: shown.cameraRadius * points, video: mapper.videoRect, points: points,
                                       grip: $grip)
                }
            }
        }
    }

    /// While one layout turns into another there is nothing to take hold of. But the bubble that is being moved stays in
    /// the hand, also if moving it is what makes such a change here.
    private func arrangement(_ mapper: PreviewCanvasMapper) -> Arrangement? {
        guard grip?.isMoving == true else { return mapper.pose.still }
        let layouts = LayoutTimeline(project: viewModel.previewProject, canvas: mapper.renderSize)
        return layouts.state(at: viewModel.shownSource).arrangement
    }
}

/// The bubble in the hand of the user.
private struct PreviewBubbleGrip: Equatable {
    /// Where the mouse was pressed. A gesture that SwiftUI gives up without a word leaves its grip behind: this tells
    /// the next one from it.
    let start: CGPoint
    /// Middle of the bubble at that time
    let middle: CGPoint
    var isMoving = false
}

private struct PreviewBubbleFrame: View {
    let viewModel: EditorViewModel
    let rect: CGRect
    let radius: CGFloat
    let video: CGRect
    /// For each pixel of the canvas
    let points: CGFloat
    @Binding var grip: PreviewBubbleGrip?

    @State private var isHovered = false

    /// From this close it jumps to the edge or the middle.
    private static let reach: CGFloat = 9

    private var isMoving: Bool { grip?.isMoving == true }

    var body: some View {
        ZStack {
            if isMoving { guides }
            if isMoving || isHovered {
                let ring = Path(roundedRect: rect, cornerRadius: radius, style: .circular)
                ring.stroke(Color.black.opacity(0.4), lineWidth: 3.5)
                ring.stroke(Color.white, lineWidth: 1.5)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .allowsHitTesting(false)
        .overlay {
            // Only the bubble takes the mouse.
            Color.clear
                .frame(width: rect.width, height: rect.height)
                .contentShape(RoundedRectangle(cornerRadius: radius, style: .circular))
                .onHover { isHovered = $0 }
                .pointerStyle(isMoving ? PointerStyle.grabActive : PointerStyle.grabIdle)
                .gesture(dragGesture)
                .help("Kamerayı taşımak için sürükle")
                .accessibilityElement()
                .accessibilityLabel(Text("Kamera"))
                .accessibilityAction { showSettings() }
                .position(x: rect.midX, y: rect.midY)
        }
        .onDisappear { grip = nil }
    }

    /// Those of the layout to which this bubble belongs.
    private func showSettings() {
        viewModel.selectLayoutHere()
        viewModel.inspectorTab = .camera
    }

    /// Global coordinates: the bubble moves under the mouse.
    private var dragGesture: some Gesture {
        DragGesture(minimumDistance: 0, coordinateSpace: .global)
            .onChanged { value in
                var now = PreviewBubbleGrip(start: value.startLocation, middle: CGPoint(x: rect.midX, y: rect.midY))
                if let grip, grip.start == now.start { now = grip }
                if !now.isMoving, max(abs(value.translation.width), abs(value.translation.height)) >= 3 {
                    now.isMoving = true
                    viewModel.beginDrag()
                    viewModel.selectLayoutHere()
                }
                if grip != now { grip = now }
                guard now.isMoving else { return }
                viewModel.moveBubble(to: CGPoint(x: (now.middle.x + value.translation.width - video.minX) / points,
                                                 y: (now.middle.y + value.translation.height - video.minY) / points),
                                     reach: Self.reach / points)
            }
            .onEnded { _ in
                let wasMoved = isMoving
                grip = nil
                if wasMoved { viewModel.endDrag() } else { showSettings() }
            }
    }

    /// Where it sticks to the middle.
    private var guides: some View {
        let place = viewModel.editedLayout.bubblePlace
        let lines = Path { path in
            if place.x == 0.5 {
                path.move(to: CGPoint(x: rect.midX, y: video.minY))
                path.addLine(to: CGPoint(x: rect.midX, y: video.maxY))
            }
            if place.y == 0.5 {
                path.move(to: CGPoint(x: video.minX, y: rect.midY))
                path.addLine(to: CGPoint(x: video.maxX, y: rect.midY))
            }
        }
        return ZStack {
            lines.stroke(Color.black.opacity(0.25), lineWidth: 3)
            lines.stroke(Color.accentColor, style: StrokeStyle(lineWidth: 1.25, dash: [5, 5]))
        }
    }
}

// MARK: - Masks

/// The selected mask: can be moved and resized where it lies.
struct PreviewMaskEditor: View {
    let viewModel: EditorViewModel

    var body: some View {
        if let mask = viewModel.editedMask {
            PreviewMappedOverlay(viewModel: viewModel) { mapper, _ in
                PreviewMaskFrame(viewModel: viewModel, mask: mask, mapper: mapper)
            }
        }
    }
}

private struct PreviewMaskFrame: View {
    let viewModel: EditorViewModel
    let mask: MaskSegment
    let mapper: PreviewCanvasMapper
    @State private var isDragging = false

    private static let reach: CGFloat = 9

    var body: some View {
        let rect = mapper.viewRect(normalized: mask.rect)
        let source = viewModel.shownSource
        let isThere = source >= mask.start && source < mask.end
        ZStack {
            Path(rect).stroke(Color.black.opacity(0.4), lineWidth: 3.5)
            if isThere {
                Path(rect).stroke(Color.accentColor, lineWidth: 2)
            } else {
                Path(rect).stroke(Color.white.opacity(0.7), style: StrokeStyle(lineWidth: 1.5, dash: [4.5, 4.5]))
            }
            ForEach(Self.knobs, id: \.self) { knob in
                let side: CGFloat = knob.x != 0 && knob.y != 0 ? 10 : 7
                Circle()
                    .fill(.white)
                    .overlay(Circle().strokeBorder(Color.accentColor, lineWidth: 1.5))
                    .frame(width: side, height: side)
                    .position(x: rect.midX + CGFloat(knob.x) * rect.width / 2, y: rect.midY + CGFloat(knob.y) * rect.height / 2)
            }
        }
        // Only the mask and its knobs take the mouse.
        .contentShape(Path(rect.insetBy(dx: -Self.reach, dy: -Self.reach)))
        .modifier(PreviewRectangleGesture(mapper: mapper, rect: mask.rect, reach: Self.reach, smallest: 0.015,
                                          isDragging: $isDragging,
                                          hold: { isHeld in
                                              if isHeld { viewModel.beginDrag() } else { viewModel.endDrag() }
                                          },
                                          change: { rect in viewModel.updateMask(id: mask.id) { $0.rect = rect } }))
        .accessibilityElement()
        .accessibilityLabel(Text("Maske · \(mask.kind.title)"))
    }

    private struct Knob: Hashable {
        let x: Int
        let y: Int
    }

    private static let knobs: [Knob] = (-1...1).flatMap { x in
        (-1...1).compactMap { y in x == 0 && y == 0 ? nil : Knob(x: x, y: y) }
    }
}

// MARK: - Crop

/// Chooses the part of the recording that is kept, or where the face is in it. Nothing is changed before the user applies
/// it.
struct PreviewCropEditor: View {
    let viewModel: EditorViewModel
    @State private var isDragging = false

    var body: some View {
        if let frame = viewModel.cropFrame {
            PreviewMappedOverlay(viewModel: viewModel) { mapper, size in
                let rect = mapper.viewRect(normalized: frame)
                ZStack {
                    PreviewHoleShape(hole: rect, radius: 0)
                        .fill(Color.black.opacity(0.42), style: FillStyle(eoFill: true))
                    if isDragging {
                        thirds(of: rect)
                            .stroke(Color.white.opacity(0.25), style: StrokeStyle(lineWidth: 1, dash: [4, 4]))
                    }
                    Path(rect).stroke(Color.white.opacity(0.9), lineWidth: 1)
                    handles(of: rect).stroke(Color.black.opacity(0.35), lineWidth: 6)
                    handles(of: rect).stroke(Color.white, lineWidth: 4)
                }
                .frame(width: size.width, height: size.height)
                .contentShape(Rectangle())
                .modifier(PreviewRectangleGesture(mapper: mapper, rect: frame, reach: 12,
                                                  smallest: EditorViewModel.smallestCrop,
                                                  ratio: viewModel.cropRatio.map { CGFloat($0) }, isDragging: $isDragging,
                                                  hold: { viewModel.holdFrame($0) },
                                                  change: { viewModel.cropFrame = $0 }))
                .accessibilityElement()
                .accessibilityLabel(viewModel.isChoosingFace ? Text("Yüzün yeri") : Text("Görünen bölüm"))
            }
        }
    }

    private func thirds(of r: CGRect) -> Path {
        Path { path in
            for i in 1...2 {
                let x = r.minX + r.width * CGFloat(i) / 3, y = r.minY + r.height * CGFloat(i) / 3
                path.move(to: CGPoint(x: x, y: r.minY))
                path.addLine(to: CGPoint(x: x, y: r.maxY))
                path.move(to: CGPoint(x: r.minX, y: y))
                path.addLine(to: CGPoint(x: r.maxX, y: y))
            }
        }
    }

    /// Inside of the frame, because it may reach to the edge of the preview.
    private func handles(of rect: CGRect) -> Path {
        let r = rect.width > 8 && rect.height > 8 ? rect.insetBy(dx: 2, dy: 2) : rect
        let x = min(18, r.width / 3), y = min(18, r.height / 3)
        return Path { path in
            func line(_ x1: CGFloat, _ y1: CGFloat, _ x2: CGFloat, _ y2: CGFloat) {
                path.move(to: CGPoint(x: x1, y: y1))
                path.addLine(to: CGPoint(x: x2, y: y2))
            }
            for (left, dx) in [(r.minX, x), (r.maxX, -x)] {
                for (top, dy) in [(r.minY, y), (r.maxY, -y)] {
                    path.move(to: CGPoint(x: left + dx, y: top))
                    path.addLine(to: CGPoint(x: left, y: top))
                    path.addLine(to: CGPoint(x: left, y: top + dy))
                }
                line(left, r.midY - y / 2, left, r.midY + y / 2)
            }
            for top in [r.minY, r.maxY] { line(r.midX - x / 2, top, r.midX + x / 2, top) }
        }
    }
}

/// Size of the frame and what can be done with it, in the place of the buttons for playing.
struct PreviewCropBar: View {
    let viewModel: EditorViewModel

    var body: some View {
        if let frame = viewModel.cropFrame {
            let screen = viewModel.project.screen
            let width = (frame.width * Double(screen.pixelWidth)).rounded()
            let height = (frame.height * Double(screen.pixelHeight)).rounded()
            HStack(spacing: 8) {
                Image(systemName: "crop")
                Text(verbatim: "\(Int(width)) × \(Int(height))")
                    .monospacedDigit()
                    .frame(minWidth: 88, alignment: .leading)
                if viewModel.canFrameFill {
                    Toggle("Boşluksuz", isOn: Binding(get: { viewModel.cropRatio != nil },
                                                      set: { viewModel.fillWithFrame($0) }))
                        .toggleStyle(.button)
                        .help("Çerçeve, görüntünün videodaki yerinin biçiminde kalır; yanında boşluk olmaz")
                }
                Button("Sıfırla") { viewModel.resetFrame() }
                    .disabled(viewModel.isFrameUntouched)
                Button("Vazgeç") { viewModel.cancelCropping() }
                Button("Tamam") { viewModel.applyCrop() }
                    .buttonStyle(.borderedProminent)
            }
            .font(.system(size: 12, weight: .medium))
            .lineLimit(1)
            .controlSize(.small)
            .padding(.leading, 14)
            .padding(.trailing, 7)
            .padding(.vertical, 6)
            .glassCapsule()
            .transition(.opacity)
        }
    }
}

struct PreviewHoleShape: Shape {
    let hole: CGRect
    var radius: CGFloat = 4

    func path(in rect: CGRect) -> Path {
        var path = Path()
        path.addRect(rect)
        path.addRoundedRect(in: hole, cornerSize: CGSize(width: radius, height: radius))
        return path
    }
}
