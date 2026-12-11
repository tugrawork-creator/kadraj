import SwiftUI
import AppKit
import Observation

/// Scenes:
///  - Window("Kadraj", id: "library")          -> LibraryView
///  - Window("Yeni Kayıt", id: "recorder")      -> RecorderView
///  - WindowGroup(id: "editor", for: UUID.self) -> EditorView(projectID:)
///  - MenuBarExtra                               -> recording status / start / stop
/// Wires RecordingCoordinator.shared.onProjectCreated to open the editor window and registers the global hotkey.
/// OWNER: recording-ui agent.
@main
struct KadrajApp: App {
    @NSApplicationDelegateAdaptor(KadrajAppDelegate.self) private var appDelegate

    init() {
        if DevTools.handleCommandLine() { exit(0) }
    }

    var body: some Scene {
        Window("Kadraj", id: "library") {
            LibraryView()
        }
        .defaultSize(width: 1040, height: 700)
        .commands {
            KadrajCommands()
        }

        Window("Yeni Kayıt", id: "recorder") {
            RecorderView()
        }
        .windowStyle(.hiddenTitleBar)
        .windowBackgroundDragBehavior(.enabled)
        .windowResizability(.contentSize)
        .defaultPosition(.center)

        WindowGroup("Editör", id: "editor", for: UUID.self) { $projectID in
            if let projectID {
                EditorView(projectID: projectID)
            } else {
                ContentUnavailableView("Proje seçilmedi", systemImage: "film",
                                       description: Text("Kütüphaneden bir kayıt aç."))
                    .frame(minWidth: 520, minHeight: 360)
            }
        }
        .defaultSize(width: 1400, height: 900)

        MenuBarExtra {
            KadrajMenuBarContent()
        } label: {
            KadrajMenuBarLabel()
        }
    }
}

// MARK: - Menus

private struct KadrajCommands: Commands {
    @Environment(\.openWindow) private var openWindow

    var body: some Commands {
        // The main menu is always built at launch, which makes this the most reliable place
        // to get hold of the window-opening action for app-level events (hotkey, finished recording).
        let _ = RecUIAppWiring.capture(openWindow)

        CommandGroup(replacing: .newItem) {
            Button("Yeni Kayıt…") {
                RecUIAppWiring.open("recorder")
            }
            .keyboardShortcut("n", modifiers: .command)

            Button("Kütüphane") {
                RecUIAppWiring.open("library")
            }
            .keyboardShortcut("l", modifiers: [.command, .shift])
        }

        CommandGroup(replacing: .undoRedo) {
            KadrajUndoMenuItems()
        }
    }
}

private struct KadrajMenuBarLabel: View {
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        let coordinator = RecordingCoordinator.shared
        Group {
            if coordinator.phase == .recording {
                Label(RecUIFormat.clock(coordinator.elapsed), systemImage: "record.circle.fill")
                    .labelStyle(.titleAndIcon)
                    .monospacedDigit()
            } else {
                Image(systemName: "record.circle")
            }
        }
        .onAppear { RecUIAppWiring.capture(openWindow) }
    }
}

private struct KadrajMenuBarContent: View {
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        let coordinator = RecordingCoordinator.shared
        Group {
            switch coordinator.phase {
            case .recording:
                Button("Kaydı Durdur") {
                    Task { await coordinator.stop() }
                }
                Button("Kaydı İptal Et ve Sil") {
                    Task { await coordinator.cancel() }
                }
            case .preparing, .countdown:
                Button("Kaydı İptal Et") {
                    Task { await coordinator.cancel() }
                }
            case .finishing:
                Text("Kayıt kaydediliyor…")
            case .idle, .failed:
                Button("Yeni Kayıt…") {
                    RecUIAppWiring.capture(openWindow)
                    RecUIAppWiring.open("recorder")
                }
                if coordinator.lastOptions != nil {
                    Button("Son Ayarlarla Hemen Kaydet (⌥⌘R)") {
                        coordinator.toggle()
                    }
                }
            }

            Divider()

            Button("Kütüphane") {
                RecUIAppWiring.capture(openWindow)
                RecUIAppWiring.open("library")
            }

            Divider()

            Button("Kadraj'dan Çık") {
                NSApp.terminate(nil)
            }
            .keyboardShortcut("q", modifiers: .command)
        }
    }
}

// MARK: - App delegate

final class KadrajAppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        KadrajAppearance.install()
        KadrajTextEditingMonitor.shared.start()
        NSWindow.allowsAutomaticWindowTabbing = false
        RecUIAppWiring.install()
        // Development aids, for checking windows that otherwise need a click to appear.
        if CommandLine.arguments.contains("--demo-overlays") {
            RecordingOverlays.shared.runDemo()
        }
        if CommandLine.arguments.contains("--open-recorder") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { RecUIAppWiring.open("recorder") }
        }
        if CommandLine.arguments.contains("--open-export") {
            // The export sheet opens in the restored editor window; move the library out of its way.
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) {
                for window in NSApp.windows where ["Kadraj", "Yeni Kayıt"].contains(window.title) {
                    window.orderOut(nil)
                }
            }
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false       // the menu bar item keeps the app (and the ⌥⌘R hotkey) available
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        // While recording the windows are hidden on purpose: don't let a Dock click bring anything up.
        if RecUIWindowStash.shared.hasHiddenWindows { return false }
        let hasNormalWindow = sender.windows.contains { RecUIWindowStash.isAppWindow($0) && $0.isVisible }
        if !hasNormalWindow {
            RecUIAppWiring.open("library")
            return false
        }
        return true
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        let coordinator = RecordingCoordinator.shared
        switch coordinator.phase {
        case .recording, .finishing:
            // Never lose a recording: finish and save it first, then quit.
            Task { @MainActor in
                if coordinator.phase == .recording {
                    await coordinator.stop()
                }
                while coordinator.phase == .finishing {
                    try? await Task.sleep(nanoseconds: 100_000_000)
                }
                NSApp.reply(toApplicationShouldTerminate: true)
            }
            return .terminateLater
        case .preparing, .countdown:
            Task { @MainActor in
                await coordinator.cancel()
                NSApp.reply(toApplicationShouldTerminate: true)
            }
            return .terminateLater
        case .idle, .failed:
            return .terminateNow
        }
    }
}

// MARK: - App-level wiring (shared by the recording UI files)

/// Connects app-level events (finished recording, global hotkey, failures) to windows.
@MainActor
enum RecUIAppWiring {
    private static var openWindowAction: OpenWindowAction?
    private static var isInstalled = false
    private static var pendingWindowIDs: [String] = []

    /// Remembers SwiftUI's window-opening action; called from several always-present views.
    static func capture(_ action: OpenWindowAction) {
        openWindowAction = action
        guard !pendingWindowIDs.isEmpty else { return }
        let pending = pendingWindowIDs
        pendingWindowIDs = []
        for id in pending { open(id) }
    }

    /// Opens (or brings forward) the "library" / "recorder" window.
    static func open(_ id: String) {
        guard let action = openWindowAction else {
            pendingWindowIDs.append(id)     // opened as soon as an action has been captured
            return
        }
        action(id: id)
        NSApp.activate(ignoringOtherApps: true)
    }

    static func openEditor(for projectID: UUID) {
        openWindowAction?(id: "editor", value: projectID)
        NSApp.activate(ignoringOtherApps: true)
    }

    /// One-time setup, from applicationDidFinishLaunching.
    static func install() {
        guard !isInstalled else { return }
        isInstalled = true

        RecordingCoordinator.shared.onProjectCreated = { project in
            // Bring the hidden windows back first (closing the setup panel) so the editor ends up on top.
            RecUIWindowStash.shared.restore(closingRecorder: true)
            openEditor(for: project.id)
        }

        GlobalHotKey.shared.registerRecordToggle {
            MainActor.assumeIsolated {
                RecordingCoordinator.shared.toggle()
            }
        }

        NotificationCenter.default.addObserver(forName: Notification.Name("KadrajOpenRecorder"),
                                               object: nil, queue: .main) { _ in
            MainActor.assumeIsolated {
                open("recorder")
            }
        }

        RecUIPhaseObserver.shared.start()
    }

    /// Quits and starts Kadraj again (needed after granting the Screen Recording permission).
    static func relaunch() {
        let path = Bundle.main.bundlePath
        guard path.hasSuffix(".app") else {
            NSApp.terminate(nil)
            return
        }
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/bin/sh")
        task.arguments = ["-c", "sleep 0.7; /usr/bin/open \"$0\"", path]
        try? task.run()
        NSApp.terminate(nil)
    }
}

/// Hides Kadraj's normal windows while a recording runs and brings them back afterwards.
@MainActor
final class RecUIWindowStash {
    static let shared = RecUIWindowStash()

    private var hidden: [NSWindow] = []

    var hasHiddenWindows: Bool { !hidden.isEmpty }

    /// Regular document-like windows (library, recorder, editors) — not panels, menus or the status item.
    static func isAppWindow(_ window: NSWindow) -> Bool {
        !(window is NSPanel) && window.styleMask.contains(.titled) && window.level == .normal
    }

    private static func isRecorder(_ window: NSWindow) -> Bool {
        (window.identifier?.rawValue ?? "").localizedCaseInsensitiveContains("recorder")
            || window.title == "Yeni Kayıt"
    }

    func hideAll() {
        let windows = NSApp.windows.filter { Self.isAppWindow($0) && $0.isVisible }
        for window in windows where !hidden.contains(where: { $0 === window }) {
            hidden.append(window)
            window.orderOut(nil)
        }
    }

    /// `closingRecorder`: the recording succeeded, so the setup panel is closed instead of shown again.
    func restore(closingRecorder: Bool) {
        let windows = hidden
        hidden = []
        for window in windows {
            if closingRecorder, Self.isRecorder(window) {
                window.close()
            } else {
                window.orderFront(nil)
            }
        }
    }
}

/// Follows RecordingCoordinator.phase outside of any view, so it also works while all windows are hidden.
@MainActor
final class RecUIPhaseObserver {
    static let shared = RecUIPhaseObserver()

    private var isStarted = false
    private var lastPhase: RecordingCoordinator.Phase = .idle

    func start() {
        guard !isStarted else { return }
        isStarted = true
        lastPhase = RecordingCoordinator.shared.phase
        track()
    }

    private func track() {
        withObservationTracking {
            _ = RecordingCoordinator.shared.phase
        } onChange: { [weak self] in
            // Called right before the change is applied; handle it on the next main-actor turn.
            Task { @MainActor [weak self] in
                self?.phaseDidChange()
                self?.track()
            }
        }
    }

    private static func isActive(_ phase: RecordingCoordinator.Phase) -> Bool {
        switch phase {
        case .idle, .failed: return false
        case .preparing, .countdown, .recording, .finishing: return true
        }
    }

    private func phaseDidChange() {
        let phase = RecordingCoordinator.shared.phase
        let previous = lastPhase
        guard phase != previous else { return }
        lastPhase = phase

        let wasActive = Self.isActive(previous)
        let isActive = Self.isActive(phase)
        if !wasActive, isActive {
            // A recording session begins: clear the screen and release the setup panel's camera preview.
            RecUIWindowStash.shared.hideAll()
            Task { await RecUICameraPreview.shared.suspend() }
        }
        if wasActive, !isActive {
            // Cancelled or failed (after a successful recording the windows were already restored
            // by onProjectCreated, which makes this a no-op).
            RecUIWindowStash.shared.restore(closingRecorder: false)
            RecUICameraPreview.shared.resume()
        }
        if case .failed(let message) = phase {
            // In its own task: the alert is modal, and phase tracking must be re-armed before it shows.
            let whileSaving = previous == .finishing
            Task { @MainActor [weak self] in
                self?.showFailure(message, whileSaving: whileSaving)
            }
        }
    }

    private func showFailure(_ message: String, whileSaving: Bool) {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = whileSaving ? "Kayıt kaydedilemedi" : "Kayıt başlatılamadı"
        alert.informativeText = message
        alert.addButton(withTitle: "Tamam")
        let needsPermission = !CGPreflightScreenCaptureAccess()
        if needsPermission {
            alert.addButton(withTitle: "Sistem Ayarlarını Aç")
        }
        NSApp.activate(ignoringOtherApps: true)
        let response = alert.runModal()
        if needsPermission, response == .alertSecondButtonReturn {
            CaptureSources.openScreenRecordingSettings()
        }
        // Clear the error so the next attempt starts clean (unless a new attempt already began meanwhile).
        if case .failed = RecordingCoordinator.shared.phase {
            Task { await RecordingCoordinator.shared.cancel() }
        }
    }
}
