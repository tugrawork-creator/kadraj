import SwiftUI
@preconcurrency import AVFoundation
import AppKit
import Observation
import os

/// "New Recording" panel: choose display/window, camera, microphone, system audio, countdown,
/// live camera preview, big Record button. Handles permission prompts/explanations.
struct RecorderView: View {
    private enum SourceMode: String, CaseIterable, Identifiable {
        /// `camera`: no screen at all. The film of the camera is the video then.
        case display, window, camera
        var id: String { rawValue }
        var title: String {
            switch self {
            case .display: return String(localized: "Tüm Ekran")
            case .window: return String(localized: "Pencere")
            case .camera: return String(localized: "Kamera")
            }
        }
    }

    /// The last recording was one of the camera alone.
    private static let cameraOnlyKey = "recorder.cameraOnly"

    @Environment(\.openWindow) private var openWindow

    @State private var sources = CaptureSources()
    @State private var mode: SourceMode = UserDefaults.standard.bool(forKey: RecorderView.cameraOnlyKey) ? .camera : .display
    @State private var selectedDisplay: CGDirectDisplayID?
    @State private var selectedWindow: CGWindowID?
    @State private var isStarting = false
    @State private var isRefreshing = false
    @State private var mayListenToKeys = ShortcutListener.isAllowed

    @AppStorage("recorder.cameraID") private var cameraID = ""
    @AppStorage("recorder.cameraName") private var cameraName = ""
    @AppStorage("recorder.microphoneID") private var microphoneID = ""
    @AppStorage("recorder.microphoneName") private var microphoneName = ""
    @AppStorage("recorder.systemAudio") private var systemAudio = true
    @AppStorage("recorder.countdown") private var countdown = true
    @AppStorage("recorder.fps") private var fps = 60
    @AppStorage("recorder.keys") private var keys = false
    @AppStorage("recorder.game") private var game = false
    @AppStorage("recorder.replay") private var replay = false
    @AppStorage("recorder.replayLength") private var replayLength = 30
    /// Tells "nothing saved yet" (false) from "deliberately off" (true): both look like an empty id above.
    @AppStorage("recorder.didPickDefaults") private var didPickDefaults = false

    private var coordinator: RecordingCoordinator { RecordingCoordinator.shared }
    private var preview: RecUICameraPreview { RecUICameraPreview.shared }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            header
                .padding(.horizontal, 20)
            // As tall as the cards are. Where the screen is too small for that they scroll: the button has to stay in sight.
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    // The camera alone needs no permission for the screen.
                    if !sources.screenPermissionGranted, mode != .camera {
                        permissionCard
                    }
                    sourceCard
                    devicesCard
                    optionsCard
                }
                .padding(.horizontal, 20)
            }
            .scrollBounceBehavior(.basedOnSize)
            .defaultScrollAnchor(Self.firstShown)
            .frame(maxHeight: roomForCards)
            .fixedSize(horizontal: false, vertical: true)
            recordButton
                .padding(.horizontal, 20)
        }
        .padding(.top, 10)          // the hidden title bar still reserves the row of window buttons
        .padding(.bottom, 20)
        .frame(width: 460)
        .background {
            AmbientBackdrop(palette: KDS.brandPalette, strength: 0.5)
        }
        .background {
            RecUIWindowReader { preview.window = $0 }
        }
        .task { await load() }
        .onAppear {
            RecUIAppWiring.capture(openWindow)
            preview.isPanelOpen = true
        }
        .onDisappear {
            preview.isPanelOpen = false
        }
        .onChange(of: camera.device, initial: true) { _, device in
            preview.cameraID = device?.id ?? ""
            if let device { cameraName = device.name }
        }
        .onChange(of: microphone.device, initial: true) { _, device in
            if let device { microphoneName = device.name }
        }
        .onChange(of: mode) { _, chosen in
            UserDefaults.standard.set(chosen == .camera, forKey: Self.cameraOnlyKey)
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            Task { await refreshSources() }
        }
        .onReceive(CaptureSources.deviceChanges) { _ in
            sources.refreshDevices()
        }
    }

    /// What the screen has left beside the header, the button and the margins.
    private var roomForCards: CGFloat {
        let screen = preview.window?.screen ?? NSScreen.main
        return max(240, (screen?.visibleFrame.height ?? 900) - 230)
    }

    /// Which end of the cards is seen at first. Development aid: `--show-options` begins with the last of them.
    private static var firstShown: UnitPoint {
        #if KADRAJ_TOOLS
        if CommandLine.arguments.contains("--show-options") { return .bottom }
        #endif
        return .top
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
            Text("Kadraj'ın ekranı kaydedebilmesi için Sistem Ayarları › Gizlilik ve Güvenlik › Ekran ve Sistem Sesi Kaydı bölümünden izin vermen gerekiyor. İzni verdikten sonra Kadraj'ı yeniden başlat.\n\nGüncellemeden sonra izin açık göründüğü hâlde çalışmıyorsa Kadraj'ı o listeden eksi (−) düğmesiyle silip yeniden ekle.")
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
            case .camera:
                cameraNote
            }
        }
    }

    /// For the camera alone there is nothing to choose here.
    private var cameraNote: some View {
        Text(camera.device != nil || !sources.devicesListed ? "Ekran kaydedilmez. Video, kameranın gördüğü olur."
                                                           : "Önce aşağıdan bir kamera seç. Ekran kaydedilmez.")
            .font(.callout)
            .foregroundStyle(.secondary)
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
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
                        Text(verbatim: "\(display.width) × \(display.height)")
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
                    if effectiveWindow == nil {
                        Text("Pencere seç").tag(CGWindowID?.none)
                    }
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
                                  noneTitle: "Kamera kapalı", devices: camera.rows(unnamed: String(localized: "Seçtiğin kamera")))
                    if preview.accessDenied {
                        deniedRow("Kamera izni yok", pane: .camera)
                    }
                    labeledPicker("Mikrofon", symbol: "mic.fill", selection: $microphoneID,
                                  noneTitle: "Mikrofon kapalı", devices: microphone.rows(unnamed: String(localized: "Seçtiğin mikrofon")))
                    if sources.microphoneDenied, !microphoneID.isEmpty {
                        deniedRow("Mikrofon izni yok", pane: .microphone)
                    }
                    if mode != .camera {
                        Toggle(isOn: $systemAudio) {
                            Label("Sistem sesini kaydet", systemImage: "speaker.wave.2.fill")
                        }
                        .toggleStyle(.switch)
                        .controlSize(.small)
                    }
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
                RecUIPreviewNote(symbol: "lock.fill", title: "İzin yok")
            } else if camera.isMissing {
                RecUIPreviewNote(symbol: "video.slash.fill", title: "Bağlı değil")
            } else if preview.isPaused {
                RecUIPreviewNote(symbol: "pause.fill", title: "Kamera duraklatıldı",
                                 hint: "Pencereye dönünce yeniden açılır")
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

    private func labeledPicker(_ title: LocalizedStringResource, symbol: String, selection: Binding<String>,
                               noneTitle: LocalizedStringResource, devices: [DeviceOption]) -> some View {
        HStack(spacing: 8) {
            Image(systemName: symbol)
                .foregroundStyle(.secondary)
                .frame(width: 18)
            Picker(String(localized: title), selection: selection) {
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

    /// Below the picker of a device that Kadraj may not use: says so, and leads to where that can be changed.
    private func deniedRow(_ title: LocalizedStringResource, pane: CaptureSources.PrivacyPane) -> some View {
        HStack(spacing: 8) {
            Image(systemName: "lock.fill")
                .foregroundStyle(.orange)
                .frame(width: 18)
            Text(title)
                .font(.callout)
                .foregroundStyle(.secondary)
            Spacer(minLength: 0)
            Button("Ayarları Aç") {
                CaptureSources.openPrivacySettings(pane)
            }
            .controlSize(.small)
        }
    }

    private var optionsCard: some View {
        RecUICard(title: "Seçenekler", symbol: "slider.horizontal.3") {
            HStack(spacing: 12) {
                // A game has no countdown in front of it.
                if !isGame {
                    Toggle(isOn: $countdown) {
                        Label("3 sn geri sayım", systemImage: "timer")
                    }
                    .toggleStyle(.switch)
                    .controlSize(.small)
                }
                Spacer(minLength: 8)
                if mode != .camera {
                    Picker("Kare hızı", selection: $fps) {
                        Text("30 fps").tag(30)
                        Text("60 fps").tag(60)
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    .frame(width: 150)
                }
            }
            // In front of a camera there are no shortcuts to show, and nobody listens to the keys of a game.
            if mode != .camera, !isGame {
                keysToggle
            }
            if mode != .camera {
                gameToggle
            }
        }
    }

    /// A screen or a window is recorded as games are, see RecordingOptions.
    private var isGame: Bool { game && mode != .camera }
    /// Of the game only the last seconds are kept.
    private var isKeeping: Bool { isGame && replay }

    private static let stopKeys = "⌥⌘R"
    private static let clipKeys = "⌥⌘M"
    private static let replayLengths = [15, 30, 60, 120]

    @ViewBuilder
    private var gameToggle: some View {
        Toggle(isOn: $game) {
            Label("Oyun kaydı", systemImage: "gamecontroller")
        }
        .toggleStyle(.switch)
        .controlSize(.small)
        if game {
            Toggle(isOn: $replay) {
                Label("Yalnızca son saniyeleri sakla", systemImage: "clock.arrow.circlepath")
            }
            .toggleStyle(.switch)
            .controlSize(.small)
            if replay {
                HStack(spacing: 8) {
                    Text("Saklanacak süre")
                        .lineLimit(1)
                        .minimumScaleFactor(0.8)
                        .padding(.leading, 26)
                    Spacer(minLength: 0)
                    Picker("Saklanacak süre", selection: $replayLength) {
                        ForEach(Self.replayLengths, id: \.self) { length in
                            Text(verbatim: RecUIFormat.short(length)).tag(length)
                        }
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    .frame(width: 224)
                }
            }
            gameNote
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private var gameNote: Text {
        guard replay else {
            return Text("Oyunun üstünde yalnızca küçük bir kayıt işareti durur. İmleç oyundaki hâliyle kaydedilir, tuşlar izlenmez, kamera balonsuz kaydedilir. Kaydı \(Self.stopKeys) ile durdur; sonra kütüphanede bekler.")
        }
        let length = RecUIFormat.short(replayLength)
        return Text("Oyun baştan sona kaydedilmez: son \(length) bellekte bekler, sen istemeden diske bir şey yazılmaz. \(Self.clipKeys) o anı klip olarak kütüphaneye kaydeder, saklama sürer. Bitirmek için \(Self.stopKeys).")
    }

    @ViewBuilder
    private var keysToggle: some View {
        Toggle(isOn: $keys) {
            Label("Klavye kısayollarını kaydet", systemImage: "keyboard")
        }
        .toggleStyle(.switch)
        .controlSize(.small)
        .help("⌘C gibi kısayollar videoda gösterilebilir. Yazdığın metinler hiçbir zaman kaydedilmez.")
        .onChange(of: keys) {
            if keys, !ShortcutListener.isAllowed { ShortcutListener.requestAccess() }
            mayListenToKeys = ShortcutListener.isAllowed
        }
        if keys, !mayListenToKeys {
            deniedRow("Klavye izni yok", pane: .keyboard)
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
                    Text(isStarting ? "Hazırlanıyor…" : isKeeping ? "Saklamaya Başla" : "Kaydı Başlat")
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

            // It speaks of a bar that a game does not get; the note beside the switch says how that one is stopped.
            if !isGame {
                Text("Kaydı durdurmak için menü çubuğundaki simgeyi, ekrandaki kontrol çubuğunu ya da ⌥⌘R kısayolunu kullan.")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(maxWidth: .infinity)
            }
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
        guard let selectedWindow else { return sources.windows.first?.id }
        // Minimised or on another Space just now: rather none than one the user didn't choose.
        return sources.windows.contains { $0.id == selectedWindow } ? selectedWindow : nil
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
        case .camera:
            // Only where the countdown and the bar appear.
            return CaptureTarget.display(effectiveDisplay ?? CGMainDisplayID())
        }
    }

    private var camera: DeviceChoice {
        DeviceChoice(id: cameraID, lastKnownName: cameraName, connected: sources.devicesListed ? sources.cameras : nil)
    }

    private var microphone: DeviceChoice {
        DeviceChoice(id: microphoneID, lastKnownName: microphoneName,
                     connected: sources.devicesListed ? sources.microphones : nil)
    }

    private var isCoordinatorFree: Bool {
        switch coordinator.phase {
        case .idle, .failed: return true
        default: return false
        }
    }

    private var canRecord: Bool {
        guard !isStarting, isCoordinatorFree else { return false }
        if mode == .camera { return camera.device != nil }
        return sources.screenPermissionGranted && currentTarget != nil
    }

    private func load() async {
        sources.refreshDevices()
        if let id = DeviceChoice.firstLaunchMicrophone(hasSavedChoice: didPickDefaults, connected: sources.microphones) {
            microphoneID = id
            didPickDefaults = true
        }
        await refreshSources()
    }

    private func refreshSources() async {
        guard !isRefreshing else { return }
        isRefreshing = true
        mayListenToKeys = ShortcutListener.isAllowed
        await sources.refresh()
        isRefreshing = false
    }

    private func startRecording() {
        guard canRecord, let target = currentTarget else { return }
        isStarting = true
        let cameraOnly = mode == .camera
        let options = RecordingOptions(target: target,
                                       cameraID: camera.idForRecording,
                                       microphoneID: microphone.idForRecording,
                                       systemAudio: systemAudio && !cameraOnly,
                                       countdown: countdown,
                                       fps: fps,
                                       keys: keys && !cameraOnly && !isGame,
                                       cameraOnly: cameraOnly,
                                       cameraName: cameraName,
                                       game: isGame,
                                       replay: isKeeping ? replayLength : 0)
        Task {
            // Free the camera before the recorder opens it. Window hiding, error alerts and restoring
            // are handled app-wide by RecUIPhaseObserver (so the ⌥⌘R path behaves the same).
            await preview.suspend()
            await coordinator.start(options)
            isStarting = false
            // No recording after all, perhaps before RecUIPhaseObserver saw one begin (the user was asked about a
            // missing microphone and said no, for example): then nobody else would bring the preview back.
            if isCoordinatorFree { preview.resume() }
        }
    }
}

// MARK: - Card container

private struct RecUICard<Content: View>: View {
    let title: LocalizedStringResource
    let symbol: String
    @ViewBuilder var content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label(String(localized: title), systemImage: symbol)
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

/// Decides whether the panel's camera preview may run. The rule: the camera is on only while somebody can see
/// its picture, so that the green light never comes as a surprise.
struct RecUIPreviewConditions {
    /// The chosen camera; empty when it is off or not connected.
    var cameraID = ""
    /// The panel is open and at least a part of its window is on screen: not hidden, minimised or covered (by
    /// the lock screen, for instance).
    var isPanelVisible = false
    var isAppHidden = false
    var isAppActive = false
    /// The displays are awake, and this login session is in front.
    var isScreenInUse = true
    /// A recording is running or being prepared: the recorder opens the camera itself.
    var isSuspended = false

    enum Verdict {
        case on, off
        /// Only the focus is gone, maybe just for a quick Command-Tab: leave the camera as it is for a moment.
        case hold
    }

    func verdict(focusGraceIsOver: Bool) -> Verdict {
        guard !cameraID.isEmpty, isPanelVisible, !isAppHidden, isScreenInUse, !isSuspended else { return .off }
        if isAppActive { return .on }
        return focusGraceIsOver ? .off : .hold
    }
}

/// One use of the camera, from the moment it is wanted until it is not.
private final class RecUIPreviewRun: @unchecked Sendable {
    let cameraID: String
    let session: AVCaptureSession
    /// Only touched on the main actor, and let go there.
    var layer: AVCaptureVideoPreviewLayer?
    /// Set on the main actor, read on the session queue.
    private let ended = OSAllocatedUnfairLock(initialState: false)

    init(cameraID: String, session: AVCaptureSession) {
        self.cameraID = cameraID
        self.session = session
        let layer = AVCaptureVideoPreviewLayer(session: session)
        layer.videoGravity = .resizeAspectFill
        self.layer = layer
    }

    var hasEnded: Bool { ended.withLock { $0 } }
    func end() { ended.withLock { $0 = true } }
}

/// Owns the small preview session of the recorder panel. It runs only while somebody can see it
/// (RecUIPreviewConditions) and never during a recording: the recorder opens the camera itself.
/// Not final: tests override the functions under "Outside world".
@MainActor
@Observable
class RecUICameraPreview {
    static let shared = RecUICameraPreview()

    private(set) var previewLayer: AVCaptureVideoPreviewLayer?
    private(set) var accessDenied = false
    /// The panel can be seen, but its camera is off until the user comes back to it.
    private(set) var isPaused = false

    @ObservationIgnored var isPanelOpen = false { didSet { update() } }
    @ObservationIgnored weak var window: NSWindow? { didSet { update() } }
    /// The chosen camera; empty when it is off or not connected.
    @ObservationIgnored var cameraID = "" { didSet { update() } }

    @ObservationIgnored private var isSuspended = false
    /// Why nobody can be looking at the screen: the notifications that said so and were not taken back yet.
    @ObservationIgnored private var screenAway: Set<Notification.Name> = []
    @ObservationIgnored private var focusTimer: Timer?
    @ObservationIgnored private var focusGraceIsOver = false
    @ObservationIgnored private var didAskForAccess = false
    /// The session that runs or is just starting.
    @ObservationIgnored private var current: RecUIPreviewRun?
    /// Starting and stopping a session can take seconds. One at a time and in the order they were asked for, so
    /// the stop always comes after its start, however quickly the panel is opened, switched and closed.
    @ObservationIgnored private let queue = DispatchQueue(label: "Kadraj.RecUI.CameraPreview")

    init() {
        watchOutsideWorld()
    }

    /// Stops the preview and keeps it off until `resume()`. Returns once the camera has been released.
    func suspend() async {
        isSuspended = true
        update()
        // The stop is already in line; this block comes after it.
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            queue.async { continuation.resume() }
        }
    }

    /// Lifts the ban. The camera comes on only if the panel is open and can be seen, like at any other time.
    func resume() {
        guard isSuspended else { return }
        isSuspended = false
        update()
    }

    // MARK: On and off

    /// Turns the camera on or off as the conditions demand. Called whenever one of them may have changed.
    private func update() {
        let conditions = currentConditions()
        if conditions.verdict(focusGraceIsOver: false) != .hold {
            focusTimer?.invalidate()
            focusTimer = nil
            focusGraceIsOver = false
        } else if focusTimer == nil, !focusGraceIsOver {
            startFocusTimer()
        }

        let verdict = conditions.verdict(focusGraceIsOver: focusGraceIsOver)
        let access = conditions.cameraID.isEmpty ? nil : cameraAccess()
        switch (verdict, access) {
        case (.on, .authorized):
            turnOn(conditions.cameraID)
        case (.on, .notDetermined):
            askForAccess()
        case (.on, _), (.off, _):
            turnOff()
        case (.hold, _):
            break
        }
        accessDenied = access == .denied || access == .restricted
        isPaused = verdict == .off && access == .authorized && conditions.isPanelVisible && !isSuspended
    }

    private func turnOn(_ cameraID: String) {
        guard current?.cameraID != cameraID else { return }      // it runs already, or is just starting
        turnOff()
        guard let session = openCamera(cameraID) else { return }
        let run = RecUIPreviewRun(cameraID: cameraID, session: session)
        current = run
        queue.async { [weak self] in
            guard !run.hasEnded else { return }      // no longer wanted by the time its turn came
            run.session.startRunning()
            RunLoop.main.perform(inModes: [.common]) { [weak self] in
                MainActor.assumeIsolated { self?.didStart(run) }
            }
        }
    }

    private func didStart(_ run: RecUIPreviewRun) {
        guard current === run else { return }        // turned off meanwhile; its stop is in line
        if let connection = run.layer?.connection, connection.isVideoMirroringSupported {
            connection.automaticallyAdjustsVideoMirroring = false
            connection.isVideoMirrored = true
        }
        previewLayer = run.layer
    }

    private func turnOff() {
        guard let run = current else { return }
        current = nil
        previewLayer = nil
        run.end()
        queue.async {
            run.session.stopRunning()
            RunLoop.main.perform(inModes: [.common]) { run.layer = nil }
        }
    }

    /// The moment a quick Command-Tab may take. A run loop timer, like the run loop blocks above: in the common
    /// modes they get their turn even while an alert keeps the main queue busy.
    private func startFocusTimer() {
        let timer = Timer(timeInterval: 0.8, repeats: false) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.focusTimer = nil
                self?.focusGraceIsOver = true
                self?.update()
            }
        }
        RunLoop.main.add(timer, forMode: .common)
        focusTimer = timer
    }

    /// Asks once; macOS remembers the answer.
    private func askForAccess() {
        guard !didAskForAccess else { return }
        didAskForAccess = true
        Task {
            _ = await requestCameraAccess()
            update()        // the panel may be long closed by now
        }
    }

    // MARK: Outside world

    private func watchOutsideWorld() {
        // Posted on the main thread, so these blocks run at once, even while an alert keeps the main queue busy.
        func on(_ name: Notification.Name, from center: NotificationCenter = .default,
                _ action: @escaping @MainActor (RecUICameraPreview) -> Void = { _ in }) {
            center.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    guard let self else { return }
                    action(self)
                    self.update()
                }
            }
        }
        on(NSApplication.didBecomeActiveNotification)
        on(NSApplication.didResignActiveNotification)
        on(NSApplication.didHideNotification)
        on(NSApplication.didUnhideNotification)
        on(NSWindow.didMiniaturizeNotification)
        on(NSWindow.didDeminiaturizeNotification)
        on(NSWindow.didChangeOcclusionStateNotification)        // also: shown, closed, on another Space, Mac locked

        let workspace = NSWorkspace.shared.notificationCenter
        for (away, back) in [
            (NSWorkspace.willSleepNotification, NSWorkspace.didWakeNotification),
            (NSWorkspace.screensDidSleepNotification, NSWorkspace.screensDidWakeNotification),
            (NSWorkspace.sessionDidResignActiveNotification, NSWorkspace.sessionDidBecomeActiveNotification),
        ] {
            on(away, from: workspace) { $0.screenAway.insert(away) }
            on(back, from: workspace) { $0.screenAway.remove(away) }
        }
    }

    func currentConditions() -> RecUIPreviewConditions {
        // The panel's view also lives on in a closed or hidden window, so ask the window itself.
        let isOnScreen = window.map { $0.isVisible && !$0.isMiniaturized && $0.occlusionState.contains(.visible) }
        return RecUIPreviewConditions(cameraID: cameraID, isPanelVisible: isPanelOpen && isOnScreen == true,
                                      isAppHidden: NSApp.isHidden, isAppActive: NSApp.isActive,
                                      isScreenInUse: screenAway.isEmpty, isSuspended: isSuspended)
    }

    func cameraAccess() -> AVAuthorizationStatus {
        AVCaptureDevice.authorizationStatus(for: .video)
    }

    func requestCameraAccess() async -> Bool {
        await CaptureSources.requestCameraAccess()
    }

    /// Everything up to, but not including, the moment the light goes on.
    func openCamera(_ id: String) -> AVCaptureSession? {
        guard let device = AVCaptureDevice(uniqueID: id),
              let input = try? AVCaptureDeviceInput(device: device) else { return nil }
        let session = AVCaptureSession()
        if session.canSetSessionPreset(.medium) {
            session.sessionPreset = .medium
        }
        guard session.canAddInput(input) else { return nil }
        session.addInput(input)
        return session
    }
}

/// Tells which window it was put into.
private struct RecUIWindowReader: NSViewRepresentable {
    let onWindow: (NSWindow) -> Void

    func makeNSView(context: Context) -> RecUIWindowReaderView {
        let view = RecUIWindowReaderView()
        view.onWindow = onWindow
        return view
    }

    func updateNSView(_ nsView: RecUIWindowReaderView, context: Context) {}
}

private final class RecUIWindowReaderView: NSView {
    var onWindow: ((NSWindow) -> Void)?

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if let window { onWindow?(window) }
    }

    /// Never in the way of a click, or of dragging the window by its background.
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

/// What the round preview says while it has no picture to show.
private struct RecUIPreviewNote: View {
    let symbol: String
    let title: LocalizedStringResource
    var hint: LocalizedStringResource?

    var body: some View {
        VStack(spacing: 4) {
            Image(systemName: symbol)
            Text(title).font(.caption2)
            if let hint {
                Text(hint).font(.system(size: 8))
            }
        }
        .multilineTextAlignment(.center)
        .foregroundStyle(.white.opacity(0.7))
        .padding(.horizontal, 12)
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
