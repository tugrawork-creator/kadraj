import SwiftUI
@preconcurrency import AVFoundation
import AppKit
import Observation

/// "New Recording" panel: choose display/window, camera, microphone, system audio, countdown,
/// live camera preview, big Record button. Handles permission prompts/explanations.
/// OWNER: recording-ui agent.
struct RecorderView: View {
    private enum SourceMode: String, CaseIterable, Identifiable {
        case display, window
        var id: String { rawValue }
        var title: String { self == .display ? "Tüm Ekran" : "Pencere" }
    }

    @Environment(\.openWindow) private var openWindow

    @State private var sources = CaptureSources()
    @State private var mode: SourceMode = .display
    @State private var selectedDisplay: CGDirectDisplayID?
    @State private var selectedWindow: CGWindowID?
    @State private var isStarting = false
    @State private var isRefreshing = false

    @AppStorage("recorder.cameraID") private var cameraID = ""
    @AppStorage("recorder.microphoneID") private var microphoneID = ""
    @AppStorage("recorder.systemAudio") private var systemAudio = true
    @AppStorage("recorder.countdown") private var countdown = true
    @AppStorage("recorder.fps") private var fps = 60
    @AppStorage("recorder.didPickDefaults") private var didPickDefaults = false

    private var coordinator: RecordingCoordinator { RecordingCoordinator.shared }
    private var preview: RecUICameraPreview { RecUICameraPreview.shared }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            header
            if !sources.screenPermissionGranted {
                permissionCard
            }
            sourceCard
            devicesCard
            optionsCard
            recordButton
        }
        .padding(.horizontal, 20)
        .padding(.top, 10)          // the hidden title bar still reserves the row of window buttons
        .padding(.bottom, 20)
        .frame(width: 460)
        .background {
            AmbientBackdrop(palette: KDS.brandPalette, strength: 0.5)
        }
        .task { await load() }
        .onAppear {
            RecUIAppWiring.capture(openWindow)
            preview.setWanted(true, deviceID: cameraID)
        }
        .onDisappear {
            preview.setWanted(false, deviceID: nil)
        }
        .onChange(of: cameraID) { _, newValue in
            preview.setWanted(true, deviceID: newValue)
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            Task { await refreshSources() }
        }
    }

    // MARK: - Sections

    private var header: some View {
        HStack(spacing: 12) {
            Image(systemName: "record.circle.fill")
                .font(.system(size: 26))
                .symbolRenderingMode(.hierarchical)
                .foregroundStyle(KDS.record)
                .frame(width: 48, height: 48)
                .glassEffect(.regular, in: Circle())
            VStack(alignment: .leading, spacing: 2) {
                Text("Yeni Kayıt")
                    .font(.title2.weight(.bold))
                Text("Ekranını, kameranı ve sesini aynı anda kaydet.")
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
        }
    }

    private var permissionCard: some View {
        VStack(alignment: .leading, spacing: 8) {
            Label("Ekran kaydı izni gerekli", systemImage: "lock.shield.fill")
                .font(.headline)
                .foregroundStyle(.orange)
            Text("Kadraj'ın ekranı kaydedebilmesi için Sistem Ayarları › Gizlilik ve Güvenlik › Ekran ve Sistem Sesi Kaydı bölümünden izin vermen gerekiyor. İzni verdikten sonra Kadraj'ı yeniden başlat.")
                .font(.callout)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 8) {
                Button("İzin İste") {
                    if !CaptureSources.requestScreenAccess() {
                        CaptureSources.openScreenRecordingSettings()
                    }
                    Task { await refreshSources() }
                }
                .buttonStyle(.borderedProminent)
                Button("Sistem Ayarlarını Aç") {
                    CaptureSources.openScreenRecordingSettings()
                }
                Button("Yeniden Başlat") {
                    RecUIAppWiring.relaunch()
                }
                Spacer(minLength: 0)
                Button {
                    Task { await refreshSources() }
                } label: {
                    Image(systemName: "arrow.clockwise")
                }
                .help("İzni yeniden denetle")
            }
            .controlSize(.small)
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .glassEffect(.regular.tint(Color.orange.opacity(0.22)),
                     in: RoundedRectangle(cornerRadius: KDS.cardRadius, style: .continuous))
    }

    private var sourceCard: some View {
        RecUICard(title: "Kaynak", symbol: "rectangle.dashed.badge.record") {
            Picker("Kaynak türü", selection: $mode) {
                ForEach(SourceMode.allCases) { mode in
                    Text(mode.title).tag(mode)
                }
            }
            .pickerStyle(.segmented)
            .labelsHidden()

            switch mode {
            case .display:
                displayList
            case .window:
                windowPicker
            }
        }
    }

    private var displayList: some View {
        VStack(spacing: 6) {
            if sources.displays.isEmpty {
                Text("Ekran bulunamadı.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            ForEach(sources.displays) { display in
                let isSelected = effectiveDisplay == display.id
                Button {
                    selectedDisplay = display.id
                } label: {
                    HStack(spacing: 10) {
                        Image(systemName: isSelected ? "largecircle.fill.circle" : "circle")
                            .foregroundStyle(isSelected ? Color.accentColor : Color.secondary)
                        Image(systemName: "display")
                            .foregroundStyle(.secondary)
                        Text(display.name)
                            .lineLimit(1)
                        Spacer(minLength: 8)
                        Text("\(display.width) × \(display.height)")
                            .font(.callout.monospacedDigit())
                            .foregroundStyle(.secondary)
                    }
                    .padding(.horizontal, 10)
                    .padding(.vertical, 7)
                    .background(
                        RoundedRectangle(cornerRadius: 8, style: .continuous)
                            .fill(isSelected ? Color.accentColor.opacity(0.14) : Color.primary.opacity(0.04))
                    )
                    .contentShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
                }
                .buttonStyle(.plain)
            }
        }
    }

    private var windowPicker: some View {
        HStack(spacing: 8) {
            if sources.windows.isEmpty {
                Text(sources.screenPermissionGranted ? "Kaydedilebilecek açık pencere bulunamadı."
                                                     : "Pencereleri listelemek için ekran kaydı izni gerekli.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
            } else {
                Picker("Pencere", selection: windowBinding) {
                    ForEach(sources.windows) { window in
                        Text("\(window.appName) — \(window.title)")
                            .lineLimit(1)
                            .tag(Optional(window.id))
                    }
                }
                .labelsHidden()
                .frame(maxWidth: .infinity)
            }
            Button {
                Task { await refreshSources() }
            } label: {
                Image(systemName: "arrow.clockwise")
            }
            .disabled(isRefreshing)
            .help("Pencere listesini yenile")
        }
    }

    private var devicesCard: some View {
        RecUICard(title: "Kamera ve Ses", symbol: "web.camera") {
            HStack(alignment: .center, spacing: 14) {
                cameraPreview
                VStack(alignment: .leading, spacing: 10) {
                    labeledPicker("Kamera", symbol: "video.fill", selection: $cameraID,
                                  noneTitle: "Kamera yok", devices: sources.cameras)
                    labeledPicker("Mikrofon", symbol: "mic.fill", selection: $microphoneID,
                                  noneTitle: "Mikrofon yok", devices: sources.microphones)
                    Toggle(isOn: $systemAudio) {
                        Label("Sistem sesini kaydet", systemImage: "speaker.wave.2.fill")
                    }
                    .toggleStyle(.switch)
                    .controlSize(.small)
                }
            }
        }
    }

    private var cameraPreview: some View {
        ZStack {
            Circle().fill(Color.black.opacity(0.85))
            if cameraID.isEmpty {
                Image(systemName: "video.slash.fill")
                    .font(.system(size: 22))
                    .foregroundStyle(.white.opacity(0.5))
            } else if preview.accessDenied {
                VStack(spacing: 4) {
                    Image(systemName: "lock.fill")
                    Text("İzin yok").font(.caption2)
                }
                .foregroundStyle(.white.opacity(0.7))
            } else if let layer = preview.previewLayer {
                RecUICameraPreviewView(previewLayer: layer)
            } else {
                ProgressView()
                    .controlSize(.small)
                    .colorScheme(.dark)
            }
        }
        .frame(width: 104, height: 104)
        .clipShape(Circle())
        .overlay(Circle().strokeBorder(.white.opacity(0.9), lineWidth: 2))
        .shadow(color: .black.opacity(0.25), radius: 6, y: 2)
        .help(preview.accessDenied ? "Kamera izni verilmedi. Sistem Ayarları › Gizlilik ve Güvenlik › Kamera bölümünden izin verebilirsin."
                                   : "Kamera önizlemesi")
    }

    private func labeledPicker(_ title: String, symbol: String, selection: Binding<String>,
                               noneTitle: String, devices: [DeviceOption]) -> some View {
        HStack(spacing: 8) {
            Image(systemName: symbol)
                .foregroundStyle(.secondary)
                .frame(width: 18)
            Picker(title, selection: selection) {
                Text(noneTitle).tag("")
                if !devices.isEmpty { Divider() }
                ForEach(devices) { device in
                    Text(device.name).tag(device.id)
                }
            }
            .labelsHidden()
            .frame(maxWidth: .infinity)
        }
    }

    private var optionsCard: some View {
        RecUICard(title: "Seçenekler", symbol: "slider.horizontal.3") {
            HStack(spacing: 12) {
                Toggle(isOn: $countdown) {
                    Label("3 sn geri sayım", systemImage: "timer")
                }
                .toggleStyle(.switch)
                .controlSize(.small)
                Spacer(minLength: 8)
                Picker("Kare hızı", selection: $fps) {
                    Text("30 fps").tag(30)
                    Text("60 fps").tag(60)
                }
                .pickerStyle(.segmented)
                .labelsHidden()
                .frame(width: 150)
            }
        }
    }

    private var recordButton: some View {
        VStack(spacing: 6) {
            Button(action: startRecording) {
                HStack(spacing: 8) {
                    if isStarting {
                        ProgressView().controlSize(.small)
                    } else {
                        Image(systemName: "record.circle.fill")
                    }
                    Text(isStarting ? "Hazırlanıyor…" : "Kaydı Başlat")
                        .fontWeight(.semibold)
                }
                .frame(maxWidth: .infinity)
                .padding(.vertical, 5)
            }
            .buttonStyle(.glassProminent)
            .buttonBorderShape(.capsule)
            .tint(KDS.record)
            .controlSize(.extraLarge)
            .keyboardShortcut(.defaultAction)
            .disabled(!canRecord)

            Text("Kaydı durdurmak için menü çubuğundaki simgeyi, ekrandaki kontrol çubuğunu ya da ⌥⌘R kısayolunu kullan.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity)
        }
        .padding(.top, 2)
    }

    // MARK: - State helpers

    private var effectiveDisplay: CGDirectDisplayID? {
        if let selectedDisplay, sources.displays.contains(where: { $0.id == selectedDisplay }) {
            return selectedDisplay
        }
        return sources.displays.first?.id
    }

    private var effectiveWindow: CGWindowID? {
        if let selectedWindow, sources.windows.contains(where: { $0.id == selectedWindow }) {
            return selectedWindow
        }
        return sources.windows.first?.id
    }

    private var windowBinding: Binding<CGWindowID?> {
        Binding(get: { effectiveWindow }, set: { selectedWindow = $0 })
    }

    private var currentTarget: CaptureTarget? {
        switch mode {
        case .display:
            return effectiveDisplay.map { .display($0) }
        case .window:
            return effectiveWindow.map { .window($0) }
        }
    }

    private var isCoordinatorFree: Bool {
        switch coordinator.phase {
        case .idle, .failed: return true
        default: return false
        }
    }

    private var canRecord: Bool {
        !isStarting && isCoordinatorFree && sources.screenPermissionGranted && currentTarget != nil
    }

    private func load() async {
        await refreshSources()
        if !didPickDefaults {
            // First launch: start with the default camera and microphone selected.
            cameraID = sources.cameras.first?.id ?? ""
            microphoneID = sources.microphones.first?.id ?? ""
            didPickDefaults = true
        }
    }

    private func refreshSources() async {
        guard !isRefreshing else { return }
        isRefreshing = true
        await sources.refresh()
        isRefreshing = false
        // Forget devices that are no longer connected.
        if !cameraID.isEmpty, !sources.cameras.contains(where: { $0.id == cameraID }) {
            cameraID = ""
        }
        if !microphoneID.isEmpty, !sources.microphones.contains(where: { $0.id == microphoneID }) {
            microphoneID = ""
        }
    }

    private func startRecording() {
        guard canRecord, let target = currentTarget else { return }
        isStarting = true
        let options = RecordingOptions(target: target,
                                       cameraID: cameraID.isEmpty ? nil : cameraID,
                                       microphoneID: microphoneID.isEmpty ? nil : microphoneID,
                                       systemAudio: systemAudio,
                                       countdown: countdown,
                                       fps: fps)
        Task {
            // Free the camera before the recorder opens it. Window hiding, error alerts and restoring
            // are handled app-wide by RecUIPhaseObserver (so the ⌥⌘R path behaves the same).
            await preview.suspend()
            await coordinator.start(options)
            isStarting = false
        }
    }
}

// MARK: - Card container

private struct RecUICard<Content: View>: View {
    let title: String
    let symbol: String
    @ViewBuilder var content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label(title, systemImage: symbol)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(.secondary)
            content
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .glassCard()
    }
}

// MARK: - Live camera preview (setup panel only)

/// Owns the small preview session of the recorder panel. It is suspended while a recording runs
/// (the recorder opens the camera itself) and resumed afterwards if the panel is still showing.
@MainActor
@Observable
final class RecUICameraPreview {
    static let shared = RecUICameraPreview()

    private(set) var previewLayer: AVCaptureVideoPreviewLayer?
    private(set) var accessDenied = false

    @ObservationIgnored private var session: AVCaptureSession?
    @ObservationIgnored private var wanted = false
    @ObservationIgnored private var suspended = false
    @ObservationIgnored private var deviceID = ""
    @ObservationIgnored private var generation = 0
    @ObservationIgnored private let queue = DispatchQueue(label: "Kadraj.RecUI.CameraPreview")

    /// `wanted`: the recorder panel is on screen. Pass nil for `deviceID` to keep the current device.
    func setWanted(_ wanted: Bool, deviceID: String?) {
        self.wanted = wanted
        if let deviceID { self.deviceID = deviceID }
        reconcile()
    }

    /// Stops the preview and keeps it off until `resume()`. Returns once the camera has been released.
    func suspend() async {
        suspended = true
        generation += 1
        await stopCurrent()
    }

    func resume() {
        guard suspended else { return }
        suspended = false
        reconcile()
    }

    private func reconcile() {
        generation += 1
        let generation = generation
        Task { await self.apply(generation) }
    }

    private func apply(_ generation: Int) async {
        await stopCurrent()
        guard generation == self.generation else { return }
        guard wanted, !suspended, !deviceID.isEmpty else {
            accessDenied = false
            return
        }
        let granted = await CaptureSources.requestCameraAccess()
        guard generation == self.generation else { return }
        guard granted else {
            accessDenied = true
            return
        }
        accessDenied = false

        guard let device = AVCaptureDevice(uniqueID: deviceID),
              let input = try? AVCaptureDeviceInput(device: device) else { return }
        let session = AVCaptureSession()
        if session.canSetSessionPreset(.medium) {
            session.sessionPreset = .medium
        }
        guard session.canAddInput(input) else { return }
        session.addInput(input)
        let layer = AVCaptureVideoPreviewLayer(session: session)
        layer.videoGravity = .resizeAspectFill

        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            queue.async {
                session.startRunning()
                continuation.resume()
            }
        }
        guard generation == self.generation else {
            queue.async { session.stopRunning() }
            return
        }
        if let connection = layer.connection, connection.isVideoMirroringSupported {
            connection.automaticallyAdjustsVideoMirroring = false
            connection.isVideoMirrored = true
        }
        self.session = session
        self.previewLayer = layer
    }

    private func stopCurrent() async {
        guard let session else { return }
        self.session = nil
        self.previewLayer = nil
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            queue.async {
                session.stopRunning()
                continuation.resume()
            }
        }
    }
}

private struct RecUICameraPreviewView: NSViewRepresentable {
    let previewLayer: AVCaptureVideoPreviewLayer

    func makeNSView(context: Context) -> RecUILayerHostView {
        let view = RecUILayerHostView()
        view.host(previewLayer)
        return view
    }

    func updateNSView(_ nsView: RecUILayerHostView, context: Context) {
        nsView.host(previewLayer)
    }
}

private final class RecUILayerHostView: NSView {
    private weak var hosted: CALayer?

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        layer?.backgroundColor = NSColor.black.cgColor
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    func host(_ newLayer: CALayer) {
        guard hosted !== newLayer else { return }
        hosted?.removeFromSuperlayer()
        newLayer.frame = bounds
        layer?.addSublayer(newLayer)
        hosted = newLayer
    }

    override func layout() {
        super.layout()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        hosted?.frame = bounds
        CATransaction.commit()
    }
}
