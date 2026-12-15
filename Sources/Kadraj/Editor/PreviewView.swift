import SwiftUI
import AVFoundation
import AppKit

/// Video preview (AVPlayerLayer) with transport bar (play/pause, time / duration).
/// When the selected zoom has manual focus, clicking on the preview sets its focus point. The camera's bubble can be
/// dragged there; the selected mask and the crop have handles (PreviewOverlays.swift).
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
                    PreviewPlayerSurface(viewModel: viewModel)
                    PreviewBubbleEditor(viewModel: viewModel)
                    PreviewFocusEditor(viewModel: viewModel)
                    PreviewMaskEditor(viewModel: viewModel)
                    PreviewCropEditor(viewModel: viewModel)
                }
                .aspectRatio(viewModel.previewRenderSize, contentMode: .fit)
                .padding(.horizontal, 26)
                .padding(.top, 14)
                .padding(.bottom, 20)
                PreviewStatusOverlay(viewModel: viewModel)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .overlay(alignment: .top) {
                Group {
                    PreviewZoomHint(viewModel: viewModel)
                    PreviewFaceHint(viewModel: viewModel)
                }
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
    let viewModel: EditorViewModel

    func makeNSView(context: Context) -> PreviewPlayerNSView {
        let view = PreviewPlayerNSView(frame: .zero)
        show(in: view)
        return view
    }

    func updateNSView(_ nsView: PreviewPlayerNSView, context: Context) {
        if nsView.playerLayer.player !== viewModel.player { show(in: nsView) }
    }

    private func show(in view: PreviewPlayerNSView) {
        view.playerLayer.player = viewModel.player
        viewModel.holdPicture = { [weak view] isHeld in
            if isHeld { view?.hold() } else { view?.letGo() }
        }
    }

    static func dismantleNSView(_ nsView: PreviewPlayerNSView, coordinator: ()) {
        nsView.playerLayer.player = nil
    }
}

/// Layer-hosting view whose backing layer is the AVPlayerLayer (no native controls).
private final class PreviewPlayerNSView: NSView {
    let playerLayer = AVPlayerLayer()
    /// The last picture of the version before. Without it the preview would go dark for a moment with every cut.
    private let still = CALayer()
    /// Otherwise the player would draw the next pictures into the same memory.
    private var held: CVPixelBuffer?
    private var isWanted = false
    private var holds = 0
    private var readiness: NSKeyValueObservation?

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
        still.isHidden = true
        still.contentsGravity = .resizeAspect
        still.zPosition = 1
        playerLayer.addSublayer(still)
        readiness = playerLayer.observe(\.isReadyForDisplay) { [weak self] _, _ in
            Task { @MainActor [weak self] in
                if let self, !self.isWanted { self.letGo() }
            }
        }
    }

    func hold() {
        // While one version follows the other there is none yet that could be seen: then the one before them stays.
        if let shown = playerLayer.displayedPixelBuffer() { held = shown }
        guard let held, let surface = CVPixelBufferGetIOSurface(held)?.takeUnretainedValue() else { return }
        isWanted = true
        holds += 1
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        still.contents = surface
        still.frame = playerLayer.bounds
        still.isHidden = false
        CATransaction.commit()
        let hold = holds
        Task { @MainActor [weak self] in
            // Whatever happens to the new version: nobody shall take an old picture for the video.
            try? await Task.sleep(for: .seconds(10))
            if let self, self.holds == hold { self.uncover() }
        }
    }

    func letGo() {
        isWanted = false
        if playerLayer.isReadyForDisplay { uncover() }
    }

    private func uncover() {
        isWanted = false
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        still.isHidden = true
        still.contents = nil
        CATransaction.commit()
        held = nil
    }

    override func layout() {
        super.layout()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        still.frame = playerLayer.bounds
        CATransaction.commit()
    }

    override func makeBackingLayer() -> CALayer { playerLayer }

    /// The layer shows video only: AppKit must never draw view contents into it.
    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() {}

    /// Mouse events go to the SwiftUI overlays on top.
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

// MARK: - Manual zoom focus

/// Crosshair + zoom viewport for the selected manual-focus zoom; click / drag moves the focus point.
private struct PreviewFocusEditor: View {
    let viewModel: EditorViewModel
    /// Where the mouse was pressed
    @State private var start: CGPoint?

    var body: some View {
        if let zoom = viewModel.focusEditingZoom, case .manual(let fx, let fy) = zoom.focus {
            PreviewMappedOverlay(viewModel: viewModel) { mapper, size in
                // A point that has been cropped away acts like the nearest one that is left.
                let focus = CGPoint(x: min(max(fx, mapper.shown.minX), mapper.shown.maxX),
                                    y: min(max(fy, mapper.shown.minY), mapper.shown.maxY))
                PreviewFocusOverlay(
                    bounds: CGRect(origin: .zero, size: size),
                    screen: mapper.viewRect(canvas: mapper.screenRect),
                    viewport: mapper.zoomViewport(focus: focus, scale: zoom.scale),
                    point: mapper.viewPoint(canvas: mapper.canvasPoint(normalized: focus)),
                    scale: zoom.scale)
                .contentShape(Rectangle())
                .gesture(
                    DragGesture(minimumDistance: 0)
                        .onChanged { value in
                            if start != value.startLocation {
                                start = value.startLocation
                                viewModel.beginDrag()
                            }
                            let n = mapper.normalizedInside(view: value.location)
                            guard var current = viewModel.selectedZoom else { return }
                            current.focus = .manual(x: Double(n.x), y: Double(n.y))
                            viewModel.updateZoom(current)
                        }
                        .onEnded { _ in
                            start = nil
                            viewModel.endDrag()
                        }
                )
                .editorCoreCursor(.crosshair)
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
        if let zoom = viewModel.selectedZoom, !viewModel.isPlaying, !viewModel.isLoading, !viewModel.isCropping {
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
                    if viewModel.project.screen.hasPointer {
                        Button("İmleci Takip Et") {
                            var z = zoom
                            z.focus = .followCursor
                            viewModel.updateZoom(z)
                        }
                        .buttonStyle(.borderless)
                        .foregroundStyle(Color.accentColor)
                    }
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

/// What the user has to do with the frame for the face, and whether Kadraj is doing it.
private struct PreviewFaceHint: View {
    let viewModel: EditorViewModel

    var body: some View {
        if viewModel.isChoosingFace {
            HStack(spacing: 8) {
                switch viewModel.faceFrame {
                case .search:
                    ProgressView()
                        .controlSize(.small)
                    Text("Kameran aranıyor…")
                case .confirmation:
                    Label("Kameran bulundu; çerçeve tam oturmadıysa düzelt", systemImage: "checkmark.circle")
                case .hand:
                    Label("Çerçeveyi, kameranın göründüğü yere getir", systemImage: "person.crop.rectangle")
                }
            }
            .font(.system(size: 12, weight: .medium))
            .lineLimit(1)
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .glassCapsule()
            .allowsHitTesting(false)
            .transition(.opacity)
        }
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
    @State private var clockWidth: CGFloat = 0

    var body: some View {
        let size = viewModel.previewRenderSize
        ZStack {
            HStack(spacing: 0) {
                PreviewTimeReadout(viewModel: viewModel)
                    .padding(.horizontal, 12)
                    .frame(height: 30)
                    .glassCapsule()
                    .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { clockWidth = $0 }
                Spacer(minLength: 12)
                if !viewModel.isCropping {
                    Text(verbatim: "\(Int(size.width))×\(Int(size.height)) · \(viewModel.project.style.aspect.title)")
                        .font(.system(size: 11, weight: .medium).monospacedDigit())
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, 12)
                        .frame(height: 30)
                        .glassCapsule()
                        .help("Önizleme çözünürlüğü ve en-boy oranı")
                }
            }
            if viewModel.isCropping {
                // Not on the picture: there it would cover the edge of a frame. In the middle, but in a narrow window it
                // moves aside for the time.
                HStack(spacing: 0) {
                    Color.clear
                        .frame(width: clockWidth + 8, height: 1)
                    Spacer(minLength: 0)
                    PreviewCropBar(viewModel: viewModel)
                        .fixedSize()
                    Spacer(minLength: 0)
                    Color.clear
                        .frame(maxWidth: clockWidth + 8, maxHeight: 1)
                        .layoutPriority(1)
                }
            } else {
                playback
            }
        }
        .disabled(viewModel.isLoading || viewModel.loadError != nil)
        .frame(height: 48)
    }

    /// One glass capsule holds the whole transport, like a floating playback remote.
    private var playback: some View {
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
        .accessibilityLabel(viewModel.isPlaying ? Text("Duraklat") : Text("Oynat"))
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
