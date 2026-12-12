import SwiftUI
import AVFoundation
import AppKit

/// Video preview (AVPlayerLayer) with transport bar (play/pause, time / duration).
/// When the selected zoom has manual focus, clicking on the preview sets its focus point.
/// OWNER: editor-core agent.
struct PreviewView: View {
    @Bindable var viewModel: EditorViewModel

    var body: some View {
        VStack(spacing: 0) {
            ZStack {
                ZStack {
                    // The canvas floats on the ambient stage: a soft shadow instead of a box around it.
                    RoundedRectangle(cornerRadius: PreviewPlayerNSView.cornerRadius, style: .continuous)
                        .fill(Color.black)
                        .shadow(color: .black.opacity(0.55), radius: 26, y: 14)
                    PreviewPlayerSurface(player: viewModel.player)
                    PreviewFocusEditor(viewModel: viewModel)
                }
                .aspectRatio(viewModel.previewRenderSize, contentMode: .fit)
                .padding(.horizontal, 26)
                .padding(.top, 14)
                .padding(.bottom, 20)
                PreviewStatusOverlay(viewModel: viewModel)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .overlay(alignment: .top) {
                PreviewZoomHint(viewModel: viewModel)
                    .padding(.top, 22)
            }

            PreviewTransportBar(viewModel: viewModel)
                .padding(.horizontal, 6)
                .padding(.bottom, 2)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

// MARK: - Player layer

private struct PreviewPlayerSurface: NSViewRepresentable {
    let player: AVPlayer

    func makeNSView(context: Context) -> PreviewPlayerNSView {
        let view = PreviewPlayerNSView(frame: .zero)
        view.playerLayer.player = player
        return view
    }

    func updateNSView(_ nsView: PreviewPlayerNSView, context: Context) {
        if nsView.playerLayer.player !== player { nsView.playerLayer.player = player }
    }

    static func dismantleNSView(_ nsView: PreviewPlayerNSView, coordinator: ()) {
        nsView.playerLayer.player = nil
    }
}

/// Layer-hosting view whose backing layer is the AVPlayerLayer (no native controls).
private final class PreviewPlayerNSView: NSView {
    let playerLayer = AVPlayerLayer()

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        configure()
    }

    required init?(coder: NSCoder) {
        super.init(coder: coder)
        configure()
    }

    static let cornerRadius: CGFloat = 10

    private func configure() {
        wantsLayer = true
        clipsToBounds = true
        playerLayer.videoGravity = .resizeAspect
        playerLayer.backgroundColor = NSColor.black.cgColor
        playerLayer.cornerRadius = Self.cornerRadius
        playerLayer.cornerCurve = .continuous
        playerLayer.masksToBounds = true
    }

    override func makeBackingLayer() -> CALayer { playerLayer }

    /// The layer shows video only: AppKit must never draw view contents into it.
    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() {}

    /// Mouse events go to the SwiftUI overlays on top.
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

// MARK: - Manual zoom focus

/// Canvas <-> view conversions for the preview. The canvas is shown aspect-fit inside the view;
/// canvas coordinates are Core Image style (pixels, origin bottom-left), normalized screen coordinates
/// are 0...1 inside the screen recording with origin top-left.
private struct PreviewCanvasMapper {
    let videoRect: CGRect
    let renderSize: CGSize
    let canvas: CGRect
    let screenRect: CGRect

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
        CGPoint(x: screenRect.minX + n.x * screenRect.width, y: screenRect.maxY - n.y * screenRect.height)
    }

    func normalized(view p: CGPoint) -> CGPoint {
        let c = canvasPoint(view: p)
        let x = (c.x - screenRect.minX) / screenRect.width
        let y = (screenRect.maxY - c.y) / screenRect.height
        return CGPoint(x: min(max(x, 0), 1), y: min(max(y, 0), 1))
    }

    func viewRect(canvas r: CGRect) -> CGRect {
        let topLeft = viewPoint(canvas: CGPoint(x: r.minX, y: r.maxY))
        let bottomRight = viewPoint(canvas: CGPoint(x: r.maxX, y: r.minY))
        return CGRect(x: topLeft.x, y: topLeft.y, width: bottomRight.x - topLeft.x, height: bottomRight.y - topLeft.y)
    }

    /// The part of the canvas that stays visible at `scale` (canvas / scale centred on the focus,
    /// clamped inside the canvas — the same rule the renderer uses), in view coordinates.
    func zoomViewport(focus n: CGPoint, scale: Double) -> CGRect {
        let s = CGFloat(max(scale, 1))
        let focus = canvasPoint(normalized: n)
        let w = canvas.width / s, h = canvas.height / s
        let x = min(max(focus.x - w / 2, canvas.minX), canvas.maxX - w)
        let y = min(max(focus.y - h / 2, canvas.minY), canvas.maxY - h)
        return viewRect(canvas: CGRect(x: x, y: y, width: w, height: h))
    }
}

/// Crosshair + zoom viewport for the selected manual-focus zoom; click / drag moves the focus point.
private struct PreviewFocusEditor: View {
    let viewModel: EditorViewModel

    var body: some View {
        if let zoom = viewModel.focusEditingZoom, case .manual(let fx, let fy) = zoom.focus {
            GeometryReader { geo in
                let size = viewModel.previewRenderSize
                let layout = FrameRenderer.layout(project: viewModel.project, renderSize: size)
                let mapper = PreviewCanvasMapper(
                    videoRect: AVMakeRect(aspectRatio: size, insideRect: CGRect(origin: .zero, size: geo.size)),
                    renderSize: size, canvas: layout.canvas, screenRect: layout.screenRect)
                if mapper.isValid {
                    let focus = CGPoint(x: fx, y: fy)
                    PreviewFocusOverlay(
                        bounds: CGRect(origin: .zero, size: geo.size),
                        screen: mapper.viewRect(canvas: layout.screenRect),
                        viewport: mapper.zoomViewport(focus: focus, scale: zoom.scale),
                        point: mapper.viewPoint(canvas: mapper.canvasPoint(normalized: focus)),
                        scale: zoom.scale)
                    .contentShape(Rectangle())
                    .gesture(
                        DragGesture(minimumDistance: 0)
                            .onChanged { value in
                                let n = mapper.normalized(view: value.location)
                                guard var current = viewModel.selectedZoom else { return }
                                current.focus = .manual(x: Double(n.x), y: Double(n.y))
                                viewModel.updateZoom(current)
                            }
                    )
                    .editorCoreCursor(.crosshair)
                }
            }
        }
    }
}

private struct PreviewFocusOverlay: View {
    let bounds: CGRect
    let screen: CGRect
    let viewport: CGRect
    let point: CGPoint
    let scale: Double

    var body: some View {
        ZStack(alignment: .topLeading) {
            // Dim everything that won't be visible while zoomed in.
            PreviewHoleShape(hole: viewport)
                .fill(Color.black.opacity(0.42), style: FillStyle(eoFill: true))
            Path { $0.addRect(screen) }
                .stroke(Color.white.opacity(0.25), style: StrokeStyle(lineWidth: 1, dash: [4, 4]))
            Path { $0.addRoundedRect(in: viewport, cornerSize: CGSize(width: 4, height: 4)) }
                .stroke(Color.white.opacity(0.95), lineWidth: 1.5)
                .shadow(color: .black.opacity(0.5), radius: 2)
            Text(String(format: "%.1fx", scale))
                .font(.system(size: 11, weight: .bold).monospacedDigit())
                .padding(.horizontal, 6)
                .padding(.vertical, 2)
                .background(Capsule().fill(Color.black.opacity(0.6)))
                .foregroundStyle(.white)
                .position(x: min(max(viewport.minX + 24, 24), bounds.maxX - 24),
                          y: min(max(viewport.minY + 14, 14), bounds.maxY - 14))
            PreviewCrosshair()
                .position(point)
        }
        .frame(width: bounds.width, height: bounds.height)
        .allowsHitTesting(true)
    }
}

private struct PreviewHoleShape: Shape {
    let hole: CGRect

    func path(in rect: CGRect) -> Path {
        var path = Path()
        path.addRect(rect)
        path.addRoundedRect(in: hole, cornerSize: CGSize(width: 4, height: 4))
        return path
    }
}

private struct PreviewCrosshair: View {
    var body: some View {
        ZStack {
            Circle()
                .stroke(Color.white, lineWidth: 2)
                .frame(width: 28, height: 28)
            Circle()
                .fill(Color.accentColor)
                .frame(width: 7, height: 7)
            Rectangle().fill(Color.white).frame(width: 1.5, height: 12).offset(y: -20)
            Rectangle().fill(Color.white).frame(width: 1.5, height: 12).offset(y: 20)
            Rectangle().fill(Color.white).frame(width: 12, height: 1.5).offset(x: -20)
            Rectangle().fill(Color.white).frame(width: 12, height: 1.5).offset(x: 20)
        }
        .shadow(color: .black.opacity(0.6), radius: 2)
        .frame(width: 56, height: 56)
        .allowsHitTesting(false)
    }
}

/// Floating pill explaining the zoom focus mode of the selected zoom.
private struct PreviewZoomHint: View {
    let viewModel: EditorViewModel

    var body: some View {
        if let zoom = viewModel.selectedZoom, !viewModel.isPlaying, !viewModel.isLoading {
            HStack(spacing: 8) {
                // Only the button takes clicks: the rest of the pill lets focus clicks / drags through.
                switch zoom.focus {
                case .followCursor:
                    Label("Zoom imleci takip ediyor", systemImage: "cursorarrow.motionlines")
                        .allowsHitTesting(false)
                    Button("Odağı Elle Seç") { setManualFocus(for: zoom) }
                        .buttonStyle(.borderless)
                        .foregroundStyle(Color.accentColor)
                case .manual:
                    Label("Odak için önizlemeye tıkla veya sürükle", systemImage: "scope")
                        .allowsHitTesting(false)
                    Button("İmleci Takip Et") {
                        var z = zoom
                        z.focus = .followCursor
                        viewModel.updateZoom(z)
                    }
                    .buttonStyle(.borderless)
                    .foregroundStyle(Color.accentColor)
                }
            }
            .font(.system(size: 12, weight: .medium))
            .lineLimit(1)
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .glassCapsule()
            .transition(.opacity)
        }
    }

    /// Starts manual focus where the cursor was in the middle of the zoom (centre when unknown).
    private func setManualFocus(for zoom: ZoomSegment) {
        let point = cursorPosition(atSource: (zoom.start + zoom.end) / 2) ?? CGPoint(x: 0.5, y: 0.5)
        var z = zoom
        z.focus = .manual(x: Double(point.x), y: Double(point.y))
        viewModel.updateZoom(z)
    }

    private func cursorPosition(atSource t: Double) -> CGPoint? {
        let samples = viewModel.events.cursor
        guard !samples.isEmpty else { return nil }
        var lo = 0, hi = samples.count - 1
        while lo < hi {
            let mid = (lo + hi) / 2
            if samples[mid].t < t { lo = mid + 1 } else { hi = mid }
        }
        let s = samples[lo]
        guard s.x.isFinite, s.y.isFinite else { return nil }
        return CGPoint(x: min(max(s.x, 0), 1), y: min(max(s.y, 0), 1))
    }
}

// MARK: - Status

private struct PreviewStatusOverlay: View {
    let viewModel: EditorViewModel

    var body: some View {
        ZStack {
            if viewModel.isLoading && viewModel.loadError == nil {
                VStack(spacing: 10) {
                    ProgressView()
                        .controlSize(.large)
                    Text("Önizleme hazırlanıyor…")
                        .font(.callout)
                        .foregroundStyle(.secondary)
                }
                .padding(24)
                .glassCard()
            }
            if let issue = viewModel.previewIssue {
                VStack {
                    Spacer()
                    Label(issue, systemImage: "exclamationmark.triangle.fill")
                        .font(.callout)
                        .padding(.horizontal, 12)
                        .padding(.vertical, 7)
                        .foregroundStyle(.yellow)
                        .glassCapsule()
                        .padding(.bottom, 14)
                }
                .allowsHitTesting(false)
            }
        }
    }
}

// MARK: - Transport

private struct PreviewTransportBar: View {
    let viewModel: EditorViewModel

    var body: some View {
        let size = viewModel.previewRenderSize
        ZStack {
            HStack(spacing: 0) {
                PreviewTimeReadout(viewModel: viewModel)
                    .padding(.horizontal, 12)
                    .frame(height: 30)
                    .glassCapsule()
                Spacer(minLength: 12)
                Text(verbatim: "\(Int(size.width))×\(Int(size.height)) · \(viewModel.project.style.aspect.title)")
                    .font(.system(size: 11, weight: .medium).monospacedDigit())
                    .foregroundStyle(.secondary)
                    .padding(.horizontal, 12)
                    .frame(height: 30)
                    .glassCapsule()
                    .help("Önizleme çözünürlüğü ve en-boy oranı")
            }
            // One glass capsule holds the whole transport, like a floating playback remote.
            HStack(spacing: 2) {
                Button { viewModel.seek(toOutput: 0) } label: {
                    Image(systemName: "backward.end.fill")
                }
                .buttonStyle(PreviewTransportButtonStyle())
                .help("Başa git (Home)")
                .accessibilityLabel(Text("Başa git"))

                Button { viewModel.stepFrame(forward: false) } label: {
                    Image(systemName: "backward.frame.fill")
                }
                .buttonStyle(PreviewTransportButtonStyle())
                .help("Önceki kare (←)")
                .accessibilityLabel(Text("Önceki kare"))

                PreviewPlayButton(viewModel: viewModel)
                    .padding(.horizontal, 6)

                Button { viewModel.stepFrame(forward: true) } label: {
                    Image(systemName: "forward.frame.fill")
                }
                .buttonStyle(PreviewTransportButtonStyle())
                .help("Sonraki kare (→)")
                .accessibilityLabel(Text("Sonraki kare"))

                Button { viewModel.seek(toOutput: viewModel.outputDuration) } label: {
                    Image(systemName: "forward.end.fill")
                }
                .buttonStyle(PreviewTransportButtonStyle())
                .help("Sona git (End)")
                .accessibilityLabel(Text("Sona git"))
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 5)
            .glassCapsule()
        }
        .disabled(viewModel.isLoading || viewModel.loadError != nil)
        .frame(height: 48)
    }
}

private struct PreviewPlayButton: View {
    let viewModel: EditorViewModel

    var body: some View {
        Button { viewModel.togglePlay() } label: {
            Image(systemName: viewModel.isPlaying ? "pause.fill" : "play.fill")
                .font(.system(size: 14, weight: .bold))
                .foregroundStyle(.white)
                .offset(x: viewModel.isPlaying ? 0 : 1)
                .frame(width: 36, height: 36)
                .background(Circle().fill(Color.accentColor))
                .shadow(color: Color.accentColor.opacity(0.35), radius: 4, y: 1)
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .help(viewModel.isPlaying ? "Duraklat (Boşluk)" : "Oynat (Boşluk)")
    }
}

/// Playhead time / total. Separate view so 30 Hz playhead updates only redraw this label.
private struct PreviewTimeReadout: View {
    let viewModel: EditorViewModel

    var body: some View {
        HStack(spacing: 4) {
            Text(EditorCoreTimeFormat.timecode(viewModel.currentTime))
                .foregroundStyle(.primary)
            Text(verbatim: "/")
                .foregroundStyle(.tertiary)
            Text(EditorCoreTimeFormat.timecode(viewModel.outputDuration))
                .foregroundStyle(.secondary)
        }
        .font(.system(size: 12, weight: .medium).monospacedDigit())
    }
}

private struct PreviewTransportButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        PreviewTransportButtonBody(configuration: configuration)
    }
}

private struct PreviewTransportButtonBody: View {
    let configuration: ButtonStyleConfiguration
    @Environment(\.isEnabled) private var isEnabled
    @State private var hovering = false

    var body: some View {
        configuration.label
            .font(.system(size: 13, weight: .semibold))
            .frame(width: 30, height: 28)
            .foregroundStyle(isEnabled ? Color.primary : Color.secondary.opacity(0.5))
            .background(
                RoundedRectangle(cornerRadius: 7, style: .continuous)
                    .fill(Color.primary.opacity(configuration.isPressed ? 0.16 : (hovering ? 0.08 : 0)))
            )
            .contentShape(Rectangle())
            .onHover { hovering = $0 }
    }
}
