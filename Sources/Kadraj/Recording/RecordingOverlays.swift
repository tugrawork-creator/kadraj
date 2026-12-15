import Foundation
import AppKit
import AVFoundation
import SwiftUI
import Observation

/// Floating windows shown during recording. All of them belong to Kadraj, so they are excluded
/// from the screen capture automatically.
@MainActor
final class RecordingOverlays {
    static let shared = RecordingOverlays()

    private var countdownPanel: NSPanel?
    private var countdownModel: RecUICountdownModel?
    private var countdownKeyMonitor: Any?
    private var bubblePanel: NSPanel?
    private var controlPanel: NSPanel?
    private var signPanel: NSPanel?

    /// Large centered "3, 2, 1" countdown on the screen that contains `rect` (global CG top-left points).
    /// Returns when the countdown finished; returns false if the user pressed Esc / clicked cancel.
    /// - isLow: not in the middle of the screen but below it: there the large picture of a camera stays free
    func runCountdown(seconds: Int, over rect: CGRect, isLow: Bool = false) async -> Bool {
        tearDownCountdown(cancelling: true)

        let total = max(1, seconds)
        let model = RecUICountdownModel(value: total)
        countdownModel = model

        let size = CGSize(width: 300, height: 320)     // room around the card for the glass shadow
        let panel = RecUIPanelFactory.make(size: size)
        panel.isMovableByWindowBackground = false
        panel.contentView = RecUIHostingView(rootView: RecUICountdownView(model: model))
        let screenFrame = RecUIScreens.screen(containing: rect).frame
        // AppKit counts from the lower edge.
        let middle = isLow ? screenFrame.minY + screenFrame.height * 0.28 : screenFrame.midY
        panel.setFrameOrigin(NSPoint(x: screenFrame.midX - size.width / 2, y: middle - size.height / 2))
        panel.orderFrontRegardless()
        countdownPanel = panel

        // Esc cancels while Kadraj is the active app (no Accessibility permission needed for a local monitor).
        countdownKeyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak model] event in
            if event.keyCode == 53, let model, !model.isCancelled {
                model.cancel()
                return nil
            }
            return event
        }

        let clock = ContinuousClock()
        var remaining = total
        countdown: while remaining > 0 {
            model.value = remaining
            let deadline = clock.now.advanced(by: .seconds(1))
            while clock.now < deadline {
                try? await Task.sleep(nanoseconds: 30_000_000)
                if model.isCancelled { break countdown }
            }
            remaining -= 1
        }

        let cancelled = model.isCancelled
        if countdownModel === model {
            tearDownCountdown(cancelling: false)
        }
        return !cancelled
    }

    /// Draggable circular live camera preview (bottom-right of the captured screen by default).
    func showCameraBubble(session: AVCaptureSession, over rect: CGRect) {
        closeBubble()

        let side: CGFloat = 200
        let panel = RecUIPanelFactory.make(size: CGSize(width: side, height: side))
        panel.hasShadow = true
        let view = RecUICameraBubbleView(frame: NSRect(x: 0, y: 0, width: side, height: side))
        view.attach(session: session)
        panel.contentView = view

        let visible = RecUIScreens.screen(containing: rect).visibleFrame
        panel.setFrameOrigin(NSPoint(x: visible.maxX - side - 32, y: visible.minY + 32))
        panel.orderFrontRegardless()
        panel.invalidateShadow()
        bubblePanel = panel
    }

    /// For a recording of the camera alone: its picture large and near the upper edge, where most cameras are, so
    /// that the eyes stay with the lens. Draggable like the bubble.
    /// - proportions: width of the camera's pictures by their height
    func showCameraStage(session: AVCaptureSession, proportions: CGFloat, over rect: CGRect) {
        closeBubble()

        let visible = RecUIScreens.screen(containing: rect).visibleFrame
        // Two fifths of the display, but not so high that the bar below would not fit.
        let width = max(240, min(760, visible.width * 0.4, (visible.height - 170) * proportions))
        let size = CGSize(width: width, height: width / max(proportions, 0.2))
        let panel = RecUIPanelFactory.make(size: size)
        panel.hasShadow = true
        let view = RecUICameraBubbleView(frame: NSRect(origin: .zero, size: size), corner: 14)
        view.attach(session: session)
        panel.contentView = view

        panel.setFrameOrigin(NSPoint(x: visible.midX - size.width / 2, y: visible.maxY - size.height - 28))
        panel.orderFrontRegardless()
        panel.invalidateShadow()
        bubblePanel = panel
    }

    /// Small floating pill: red dot, elapsed time, what is being recorded, Stop button, Cancel (trash) button.
    func showControlBar(coordinator: RecordingCoordinator, over rect: CGRect) {
        closeControlBar()

        // Room for the largest pill (with a warning) and for the glass shadow around it. What isn't drawn on
        // lets clicks through.
        let size = CGSize(width: 520, height: 116)
        let panel = RecUIPanelFactory.make(size: size)
        panel.contentView = RecUIHostingView(rootView: RecUIControlBarView(coordinator: coordinator) { [weak self] in
            self?.keepControlBarOnScreen(pillSize: $0)
        })

        let visible = RecUIScreens.screen(containing: rect).visibleFrame
        panel.setFrameOrigin(NSPoint(x: visible.midX - size.width / 2, y: visible.minY + 18))
        panel.orderFrontRegardless()
        controlPanel = panel
    }

    /// All that Kadraj shows while a game is recorded: a small sign in the upper right corner. Clicks go through it.
    func showSign(coordinator: RecordingCoordinator, over rect: CGRect) {
        closeSign()
        let size = CGSize(width: 260, height: 30)
        let panel = RecUIPanelFactory.make(size: size)
        panel.ignoresMouseEvents = true
        panel.isMovableByWindowBackground = false
        panel.contentView = RecUIHostingView(rootView: RecUISignView(coordinator: coordinator))
        let visible = RecUIScreens.screen(containing: rect).visibleFrame
        panel.setFrameOrigin(NSPoint(x: visible.maxX - size.width - 10, y: visible.maxY - size.height - 10))
        panel.orderFrontRegardless()
        signPanel = panel
    }

    private func closeSign() {
        signPanel?.orderOut(nil)
        signPanel?.close()
        signPanel = nil
    }

    func hideAll() {
        tearDownCountdown(cancelling: true)
        closeBubble()
        closeControlBar()
        closeSign()
    }

    /// Development aid (launch with `--demo-overlays`): shows the countdown and the control bar
    /// on the main screen without recording anything, so their look can be checked.
    /// - withCamera: as for a recording of the camera alone. Without a camera its place stays black, which is enough
    ///   to see where it is and how large.
    /// - asGame: only the sign that the recording of a game shows.
    func runDemo(withCamera: Bool = false, asGame: Bool = false) {
        let rect = CGDisplayBounds(CGMainDisplayID())
        if asGame {
            showSign(coordinator: .shared, over: rect)
            return
        }
        if withCamera { showCameraStage(session: AVCaptureSession(), proportions: 16.0 / 9, over: rect) }
        showControlBar(coordinator: .shared, over: rect)
        Task { @MainActor in
            _ = await runCountdown(seconds: 45, over: rect, isLow: withCamera)
            closeControlBar()
        }
    }

    // MARK: - Private

    private func tearDownCountdown(cancelling: Bool) {
        if cancelling { countdownModel?.cancel() }
        countdownModel = nil
        if let monitor = countdownKeyMonitor {
            NSEvent.removeMonitor(monitor)
            countdownKeyMonitor = nil
        }
        countdownPanel?.orderOut(nil)
        countdownPanel?.close()
        countdownPanel = nil
    }

    private func closeBubble() {
        if let view = bubblePanel?.contentView as? RecUICameraBubbleView {
            view.detach()
        }
        bubblePanel?.orderOut(nil)
        bubblePanel?.close()
        bubblePanel = nil
    }

    private func closeControlBar() {
        controlPanel?.orderOut(nil)
        controlPanel?.close()
        controlPanel = nil
    }

    /// The pill has grown or shrunk: if it sits near the edge of the screen, it must not grow beyond it.
    private func keepControlBarOnScreen(pillSize: CGSize) {
        guard let panel = controlPanel, let screen = panel.screen else { return }
        let pill = CGRect(x: panel.frame.midX - pillSize.width / 2, y: panel.frame.minY + RecUIControlBarView.margin,
                          width: pillSize.width, height: pillSize.height)
        let x = max(min(pill.minX, screen.frame.maxX - pill.width), screen.frame.minX)
        let y = max(min(pill.minY, screen.frame.maxY - pill.height), screen.frame.minY)
        guard x != pill.minX || y != pill.minY else { return }
        panel.setFrameOrigin(NSPoint(x: panel.frame.minX + x - pill.minX, y: panel.frame.minY + y - pill.minY))
    }
}

// MARK: - Panels

/// Borderless floating panel that never activates Kadraj (the app being recorded keeps focus).
private final class RecUIPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

@MainActor
private enum RecUIPanelFactory {
    static func make(size: CGSize) -> NSPanel {
        let panel = RecUIPanel(contentRect: NSRect(origin: .zero, size: size),
                               styleMask: [.borderless, .nonactivatingPanel],
                               backing: .buffered, defer: false)
        panel.isReleasedWhenClosed = false
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.level = .statusBar
        panel.isFloatingPanel = true
        panel.worksWhenModal = true             // stopping works while a question is open, too
        panel.becomesKeyOnlyIfNeeded = true
        panel.hidesOnDeactivate = false
        panel.canHide = false                   // and showing it must not bring a hidden Kadraj's windows back
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        panel.isMovableByWindowBackground = true
        panel.animationBehavior = .utilityWindow
        return panel
    }
}

/// The glass body of a floating recording panel.
///
/// These panels are transparent windows floating over other apps, so the material has to sample what
/// is *behind the window*. SwiftUI's `glassEffect` only samples its own window (here it comes out as a
/// flat grey slab), so the body is a behind-window AppKit material and SwiftUI adds the lit glass rim.
private struct RecUIPanelGlass: View {
    let cornerRadius: CGFloat

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
        RecUIPanelMaterial(cornerRadius: cornerRadius)
            .overlay {
                // Dark smoke keeps the white text readable over a bright window.
                shape.fill(Color.black.opacity(0.34))
            }
            .overlay {
                shape.strokeBorder(
                    LinearGradient(colors: [.white.opacity(0.55), .white.opacity(0.10), .white.opacity(0.28)],
                                   startPoint: .topLeading, endPoint: .bottomTrailing),
                    lineWidth: 1)
            }
            .shadow(color: .black.opacity(0.30), radius: 12, y: 5)
    }
}

private struct RecUIPanelMaterial: NSViewRepresentable {
    let cornerRadius: CGFloat

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = .hudWindow
        view.blendingMode = .behindWindow
        view.state = .active                      // the panel never becomes the active window
        view.appearance = NSAppearance(named: .vibrantDark)
        view.maskImage = Self.maskImage(cornerRadius: cornerRadius)
        return view
    }

    func updateNSView(_ nsView: NSVisualEffectView, context: Context) {}

    /// Stretchable rounded mask: behind-window blur ignores layer corner radii.
    private static func maskImage(cornerRadius: CGFloat) -> NSImage {
        let edge = cornerRadius * 2 + 1
        let image = NSImage(size: NSSize(width: edge, height: edge), flipped: false) { rect in
            NSColor.black.setFill()
            NSBezierPath(roundedRect: rect, xRadius: cornerRadius, yRadius: cornerRadius).fill()
            return true
        }
        image.capInsets = NSEdgeInsets(top: cornerRadius, left: cornerRadius, bottom: cornerRadius, right: cornerRadius)
        image.resizingMode = .stretch
        return image
    }
}

/// Hosting view whose controls react to the very first click, even though the panel is not key.
private final class RecUIHostingView<Content: View>: NSHostingView<Content> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

@MainActor
private enum RecUIScreens {
    /// Height of the primary screen: CG (top-left origin) y = primaryHeight - Cocoa (bottom-left origin) y.
    private static var primaryHeight: CGFloat {
        NSScreen.screens.first?.frame.height ?? NSScreen.main?.frame.height ?? 0
    }

    /// The screen showing most of `rect` (global CG points, top-left origin).
    static func screen(containing rect: CGRect) -> NSScreen {
        let height = primaryHeight
        var best: NSScreen?
        var bestArea: CGFloat = 0
        for screen in NSScreen.screens {
            let frame = screen.frame
            let cgFrame = CGRect(x: frame.minX, y: height - frame.maxY, width: frame.width, height: frame.height)
            let overlap = cgFrame.intersection(rect)
            let area = overlap.isNull ? 0 : overlap.width * overlap.height
            if area > bestArea {
                bestArea = area
                best = screen
            }
        }
        if let best { return best }
        if let main = NSScreen.main { return main }
        // A Mac always has at least one screen while the app has a UI; this is only a last resort.
        return NSScreen.screens.first ?? NSScreen()
    }
}

// MARK: - Countdown

@MainActor
@Observable
private final class RecUICountdownModel {
    var value: Int
    private(set) var isCancelled = false

    init(value: Int) {
        self.value = value
    }

    func cancel() {
        isCancelled = true
    }
}

private struct RecUICountdownView: View {
    let model: RecUICountdownModel

    var body: some View {
        VStack(spacing: 10) {
            ZStack {
                Text(verbatim: "\(model.value)")
                    .font(.system(size: 132, weight: .bold, design: .rounded))
                    .monospacedDigit()
                    .foregroundStyle(.white)
                    .shadow(color: .black.opacity(0.35), radius: 10, y: 4)
                    .id(model.value)
                    .transition(.asymmetric(insertion: .scale(scale: 1.5).combined(with: .opacity),
                                            removal: .scale(scale: 0.6).combined(with: .opacity)))
            }
            .frame(height: 150)
            .animation(.spring(duration: 0.35, bounce: 0.25), value: model.value)

            Text("Kayıt başlıyor…")
                .font(.system(size: 13, weight: .medium))
                .foregroundStyle(.white.opacity(0.75))

            Button {
                model.cancel()
            } label: {
                Text("İptal")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(.white)
                    .padding(.horizontal, 18)
                    .padding(.vertical, 6)
                    .background(.white.opacity(0.18), in: Capsule())
                    .contentShape(Capsule())
            }
            .buttonStyle(.plain)
            .help("Geri sayımı iptal et (Esc)")
        }
        .frame(width: 240, height: 260)
        .background { RecUIPanelGlass(cornerRadius: 48) }
        .environment(\.colorScheme, .dark)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

// MARK: - Camera bubble

/// Live preview, round or a rectangle with round corners. Plain layer-backed view, so dragging it moves the panel.
private final class RecUICameraBubbleView: NSView {
    private var previewLayer: AVCaptureVideoPreviewLayer?
    /// Of the rectangle; nil: a circle.
    private let corner: CGFloat?

    init(frame frameRect: NSRect, corner: CGFloat? = nil) {
        self.corner = corner
        super.init(frame: frameRect)
        wantsLayer = true
        guard let layer else { return }
        layer.backgroundColor = NSColor.black.cgColor
        layer.masksToBounds = true
        layer.cornerRadius = corner ?? min(frameRect.width, frameRect.height) / 2
        layer.borderWidth = 3
        layer.borderColor = NSColor.white.withAlphaComponent(0.92).cgColor
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override var mouseDownCanMoveWindow: Bool { true }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    func attach(session: AVCaptureSession) {
        detach()
        let preview = AVCaptureVideoPreviewLayer(session: session)
        preview.videoGravity = .resizeAspectFill
        preview.frame = bounds
        if let connection = preview.connection, connection.isVideoMirroringSupported {
            connection.automaticallyAdjustsVideoMirroring = false
            connection.isVideoMirrored = true
        }
        layer?.insertSublayer(preview, at: 0)
        previewLayer = preview
    }

    func detach() {
        previewLayer?.removeFromSuperlayer()
        previewLayer?.session = nil
        previewLayer = nil
    }

    override func layout() {
        super.layout()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        previewLayer?.frame = bounds
        layer?.cornerRadius = corner ?? min(bounds.width, bounds.height) / 2
        CATransaction.commit()
    }
}

// MARK: - Sign

/// A red dot and the time, for the recording of a game.
private struct RecUISignView: View {
    let coordinator: RecordingCoordinator
    /// For a moment, instead of how much is kept: the key for a clip, or what it has done.
    @State private var note: LocalizedStringResource?

    private static let clipKeys = "⌥⌘M"
    /// Only the last seconds are kept.
    private var isKeeping: Bool { coordinator.replay > 0 }
    private var hasTrouble: Bool { coordinator.status.warning != nil || coordinator.lastClip == .failed }
    /// The only answer to the shortcut that marks a moment, or makes a clip.
    private var count: Int { isKeeping ? coordinator.clips : coordinator.marks }

    var body: some View {
        HStack(spacing: 6) {
            Circle()
                // It waits, or something is wrong: the colour says so without a word.
                .fill(coordinator.isPaused || hasTrouble ? Color.orange : KDS.record)
                .frame(width: 8, height: 8)
            text
                .font(.system(size: 12, weight: .semibold).monospacedDigit())
                .foregroundStyle(.white)
            if count > 0 {
                Image(systemName: isKeeping ? "film" : "flag.fill")
                    .font(.system(size: 9))
                    .foregroundStyle(isKeeping ? Color.white : Color.orange)
                Text(verbatim: "\(count)")
                    .font(.system(size: 12, weight: .semibold).monospacedDigit())
                    .foregroundStyle(.white)
            }
        }
        .lineLimit(1)
        .padding(.horizontal, 9)
        .frame(height: 22)
        .background(Capsule().fill(Color.black.opacity(0.7)))
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
        .task(id: coordinator.lastClip) { await showNote() }
    }

    @ViewBuilder
    private var text: some View {
        if !isKeeping {
            Text(verbatim: RecUIFormat.clock(coordinator.elapsed))
        } else if let note {
            Text(note)
        } else {
            Text("Son \(RecUIFormat.short(coordinator.kept))")
        }
    }

    private func showNote() async {
        guard isKeeping else { return }
        let seconds: Double
        switch coordinator.lastClip {
        case nil:
            note = "Klip: \(Self.clipKeys)"
            seconds = 6
        case .saving?:
            note = "Klip kaydediliyor…"
            return
        case .saved?:
            note = "Klip kaydedildi"
            seconds = 2.5
        case .failed?:
            note = "Klip kaydedilemedi"
            seconds = 5
        }
        try? await Task.sleep(for: .seconds(seconds))
        if !Task.isCancelled { note = nil }
    }
}

// MARK: - Control bar

private struct RecUIControlBarView: View {
    /// Room for the glass shadow under the pill.
    static let margin: CGFloat = 17

    let coordinator: RecordingCoordinator
    /// Gets the pill's size whenever it changes.
    let onResize: (CGSize) -> Void

    @State private var confirmingDiscard = false
    @State private var pulse = false

    var body: some View {
        VStack(spacing: -4) {
            if let warning = coordinator.status.warning {
                note(warning, symbol: "exclamationmark.triangle.fill")
            } else if coordinator.isPaused {
                note(String(localized: "Duraklatıldı"), symbol: "pause.fill")
            }
            controls
                .frame(height: 50)
        }
        .padding(.horizontal, 16)
        .background { RecUIPanelGlass(cornerRadius: 25) }
        .environment(\.colorScheme, .dark)
        .fixedSize()
        .onGeometryChange(for: CGSize.self) { $0.size } action: { onResize($0) }
        .padding(.bottom, Self.margin)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottom)
        .animation(.easeInOut(duration: 0.15), value: confirmingDiscard)
        .animation(.easeInOut(duration: 0.15), value: coordinator.status)
        .animation(.easeInOut(duration: 0.15), value: coordinator.isPaused)
    }

    private func note(_ text: String, symbol: String) -> some View {
        HStack(spacing: 5) {
            Image(systemName: symbol)
                .font(.system(size: 10, weight: .bold))
            Text(verbatim: text)
                .font(.system(size: 12, weight: .medium))
        }
        .foregroundStyle(.yellow)
        .padding(.top, 10)
    }

    private var controls: some View {
        HStack(spacing: 12) {
            Circle()
                .fill(Color.red)
                .opacity(pulse ? 0.35 : 1)
                .animation(.easeInOut(duration: 0.8).repeatForever(autoreverses: true), value: pulse)
                .opacity(coordinator.isPaused ? 0 : 1)
                .overlay { Circle().fill(.yellow).opacity(coordinator.isPaused ? 1 : 0) }
                .frame(width: 10, height: 10)
                .onAppear { pulse = true }

            Text(RecUIFormat.clock(coordinator.elapsed))
                .font(.system(size: 15, weight: .semibold, design: .rounded))
                .monospacedDigit()
                .foregroundStyle(.white)
                .frame(minWidth: 52, alignment: .leading)

            divider

            if confirmingDiscard {
                Text("Kayıt silinsin mi?")
                    .font(.system(size: 12, weight: .medium))
                    .foregroundStyle(.white.opacity(0.85))
                pillButton("Sil", symbol: "trash.fill", tint: .red) {
                    Task { await coordinator.cancel() }
                }
                pillButton("Vazgeç", symbol: nil, tint: .white.opacity(0.2)) {
                    confirmingDiscard = false
                }
            } else {
                microphone
                if coordinator.status.camera != .off {
                    camera
                }
                if coordinator.marks > 0 {
                    marks
                }

                divider

                roundButton(coordinator.isPaused ? "play.fill" : "pause.fill",
                            help: coordinator.isPaused ? "Kayda devam et (⌥⌘P)" : "Kaydı duraklat (⌥⌘P)") {
                    coordinator.togglePause()
                }
                pillButton("Durdur", symbol: "stop.fill", tint: .red) {
                    Task { await coordinator.stop() }
                }
                .help("Kaydı durdur ve düzenleyicide aç (⌥⌘R)")
                roundButton("trash", help: "Kaydı iptal et ve Çöp Sepeti'ne taşı") {
                    confirmingDiscard = true
                }
            }
        }
    }

    private static let markKeys = "⌥⌘M"

    /// How many moments were marked: the answer to the shortcut.
    private var marks: some View {
        HStack(spacing: 3) {
            Image(systemName: "flag.fill")
                .font(.system(size: 11))
                .foregroundStyle(.orange)
            Text(verbatim: "\(coordinator.marks)")
                .font(.system(size: 13, weight: .semibold, design: .rounded))
                .monospacedDigit()
                .foregroundStyle(.white)
        }
        .help("İşaretlediğin anlar. Yenisi için: \(Self.markKeys)")
    }

    private func roundButton(_ symbol: String, help: LocalizedStringResource,
                             action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(.white.opacity(0.85))
                .frame(width: 30, height: 30)
                .background(.white.opacity(0.14), in: Circle())
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .help(Text(help))
        .accessibilityLabel(Text(help))
    }

    private var divider: some View {
        Rectangle()
            .fill(.white.opacity(0.18))
            .frame(width: 1, height: 22)
    }

    private var microphone: some View {
        let state = coordinator.status.microphone
        return HStack(spacing: 5) {
            Image(systemName: state == .on ? "mic.fill" : "mic.slash.fill")
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(tint(for: state))
                .frame(width: 16)
            if state == .on {
                RecUILevelMeter(level: coordinator.microphoneLevel)
            }
        }
        .help(state == .on ? "Mikrofon kaydediliyor" : "Mikrofon kaydedilmiyor")
    }

    private var camera: some View {
        let state = coordinator.status.camera
        return Image(systemName: state == .on ? "video.fill" : "video.slash.fill")
            .font(.system(size: 13, weight: .semibold))
            .foregroundStyle(tint(for: state))
            .help(state == .on ? "Kamera kaydediliyor" : "Kamera kaydedilmiyor")
    }

    private func tint(for state: RecordingStatus.Device) -> Color {
        switch state {
        case .on: return .white.opacity(0.85)
        case .off: return .white.opacity(0.45)
        case .lost: return .yellow
        }
    }

    private func pillButton(_ title: LocalizedStringResource, symbol: String?, tint: Color, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 5) {
                if let symbol {
                    Image(systemName: symbol).font(.system(size: 10, weight: .bold))
                }
                Text(title).font(.system(size: 12.5, weight: .semibold))
            }
            .foregroundStyle(.white)
            .padding(.horizontal, 12)
            .frame(height: 30)
            .background(tint, in: Capsule())
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
    }
}

/// Four small bars that show how loud the microphone is.
private struct RecUILevelMeter: View {
    let level: Int

    var body: some View {
        HStack(alignment: .bottom, spacing: 2) {
            ForEach(0..<4, id: \.self) { index in
                Capsule()
                    .fill(.white.opacity(index < level ? 0.95 : 0.25))
                    .frame(width: 2.5, height: 5 + 3 * CGFloat(index))
            }
        }
    }
}

/// Small formatting helpers shared by the recording UI files.
enum RecUIFormat {
    /// "03:07" or "1:02:45"
    static func clock(_ seconds: TimeInterval) -> String {
        let (h, m, s) = parts(of: seconds)
        if h > 0 { return String(format: "%d:%02d:%02d", h, m, s) }
        return String(format: "%02d:%02d", m, s)
    }

    /// "45 saniye", "12 dakika 31 saniye" or "1 saat 4 dakika"
    static func words(_ seconds: TimeInterval) -> String {
        let (h, m, s) = parts(of: seconds)
        if h > 0 { return m > 0 ? String(localized: "\(h) saat \(m) dakika") : String(localized: "\(h) saat") }
        if m > 0 { return s > 0 ? String(localized: "\(m) dakika \(s) saniye") : String(localized: "\(m) dakika") }
        return String(localized: "\(max(s, 1)) saniye")
    }

    /// "30 sn", "2 dk" or "1 dk 15 sn"
    static func short(_ seconds: Int) -> String {
        let (m, s) = (seconds / 60, seconds % 60)
        if m == 0 { return String(localized: "\(s) sn") }
        return s == 0 ? String(localized: "\(m) dk") : String(localized: "\(m) dk \(s) sn")
    }

    /// Whole hours, minutes and seconds. Int() traps on NaN, infinity and values it can't hold.
    private static func parts(of seconds: TimeInterval) -> (h: Int, m: Int, s: Int) {
        let total = seconds.isFinite ? Int(min(max(seconds, 0), 359_999)) : 0
        return (total / 3600, (total % 3600) / 60, total % 60)
    }
}
