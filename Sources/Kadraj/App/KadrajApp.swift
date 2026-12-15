import SwiftUI
import AppKit
import Observation

/// Scenes:
///  - Window("Kadraj", id: "library")          -> LibraryView
///  - Window("Yeni Kayıt", id: "recorder")      -> RecorderView
///  - WindowGroup(id: "editor", for: UUID.self) -> EditorView(projectID:)
///  - MenuBarExtra                               -> recording status / start / stop
/// Wires RecordingCoordinator.shared.onProjectCreated to open the editor window and registers the global hotkey.
@main
struct KadrajApp: App {
    @NSApplicationDelegateAdaptor(KadrajAppDelegate.self) private var appDelegate

    init() {
        // Claude has started this one: it answers on its standard output and never becomes an app with windows.
        if McpServer.isAsked { McpServer.run() }
        // scripts/release.sh asks for it, to see that the app starts.
        if CommandLine.arguments.dropFirst().first == "--version" {
            print(Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "?")
            exit(0)
        }
        #if KADRAJ_TOOLS
        if DevTools.handleCommandLine() { exit(0) }
        #endif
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
        // The panel shows the camera, which must only come on after a click: macOS must not reopen it by itself.
        .restorationBehavior(.disabled)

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

        CommandGroup(after: .appInfo) {
            KadrajUpdateMenuItems()
            KadrajClaudeMenuItem()
        }

        CommandGroup(replacing: .newItem) {
            Button("Yeni Kayıt…") {
                RecUIAppWiring.open("recorder")
            }
            .keyboardShortcut("n", modifiers: .command)

            KadrajOpenMenuItem()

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

/// Below "Kadraj Hakkında". A view, so that the items follow the checker's state.
private struct KadrajUpdateMenuItems: View {
    @Bindable private var updates = UpdateChecker.shared

    var body: some View {
        Button("Güncellemeleri Denetle…") {
            updates.checkNow()
        }
        .disabled(updates.isChecking || RecordingCoordinator.shared.isBusy)
        Toggle("Güncellemeleri Otomatik Denetle", isOn: $updates.isAutomatic)
    }
}

/// A view, so that the item follows the recording's state.
private struct KadrajClaudeMenuItem: View {
    var body: some View {
        Button("Claude'a Bağla…") {
            RecUIAppWiring.performOnRunLoop { Introduction.begin() }
        }
        .disabled(RecordingCoordinator.shared.isBusy)
    }
}

/// A view, so that the item follows the recording's state. The library tells how far it is.
private struct KadrajOpenMenuItem: View {
    var body: some View {
        Button("Video Aç…") {
            RecUIAppWiring.open("library")
            RecUIAppWiring.performOnRunLoop { FilmPanel.choose() }
        }
        .keyboardShortcut("o", modifiers: .command)
        .disabled(RecordingCoordinator.shared.isBusy)
    }
}

private struct KadrajMenuBarLabel: View {
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        let coordinator = RecordingCoordinator.shared
        Group {
            if coordinator.isKeeping {
                Label("Son \(RecUIFormat.short(coordinator.kept))", systemImage: "clock.arrow.circlepath")
                    .labelStyle(.titleAndIcon)
                    .monospacedDigit()
            } else if coordinator.phase == .recording {
                Label(RecUIFormat.clock(coordinator.elapsed),
                      systemImage: coordinator.isPaused ? "pause.circle.fill" : "record.circle.fill")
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
            case .recording where coordinator.isKeeping:
                Button("Klip Kaydet") {
                    coordinator.mark()
                }
                Button("Saklamayı Bitir") {
                    Task { await coordinator.stop() }
                }
            case .recording:
                Button("Kaydı Durdur") {
                    Task { await coordinator.stop() }
                }
                Button(coordinator.isPaused ? "Kayda Devam Et (⌥⌘P)" : "Kaydı Duraklat (⌥⌘P)") {
                    coordinator.togglePause()
                }
                Button("Kaydı İptal Et ve Sil…") {
                    RecUIAppWiring.askToDiscardRecording()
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
            if let version = UpdateChecker.shared.availableVersion, !coordinator.isBusy {
                Button("Yeni Sürümü İndir (\(version))…") {
                    UpdateChecker.shared.openDownloadPage()
                }
            }

            Divider()

            Button("Kadraj'dan Çık") {
                KadrajAppDelegate.quit()
            }
            .keyboardShortcut("q", modifiers: .command)
        }
    }
}

// MARK: - App delegate

@MainActor
final class KadrajAppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        KadrajAppearance.install()
        KadrajTextEditingMonitor.shared.start()
        NSWindow.allowsAutomaticWindowTabbing = false
        RecUIAppWiring.install()
        #if KADRAJ_TOOLS
        if CommandLine.arguments.contains(where: { $0.hasPrefix("--") }) {
            followLaunchFlags()
            return
        }
        #endif
        UpdateChecker.shared.start()
    }

    #if KADRAJ_TOOLS
    /// Development aids, for checking windows that otherwise need a click to appear.
    private func followLaunchFlags() {
        if let demo = CommandLine.arguments.first(where: { $0.hasPrefix("--demo-overlays") }) {
            RecordingCoordinator.shared.isPaused = demo.hasSuffix("=paused")
            let isKeeping = demo.hasSuffix("=keeping")
            if isKeeping { RecordingCoordinator.shared.pretendToKeep(seconds: 30, clips: 2) }
            RecordingOverlays.shared.runDemo(withCamera: demo.hasSuffix("=camera"), asGame: demo.hasSuffix("=game") || isKeeping)
        }
        if CommandLine.arguments.contains("--open-recorder") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { RecUIAppWiring.open("recorder") }
        }
        // All in one argument: one that does not begin with "-" is a file to open for macOS, and then there is no library.
        let addFilms = "--add-films="
        if let films = CommandLine.arguments.first(where: { $0.hasPrefix(addFilms) }) {
            let paths = films.dropFirst(addFilms.count).split(separator: ",")
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) {
                FilmQueue.shared.add(paths.map { URL(fileURLWithPath: String($0)) })
            }
        }
        if CommandLine.arguments.contains("--open-editor"), let project = ProjectStore.shared.projects.first {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) { RecUIAppWiring.openEditor(for: project.id) }
        }
        if let folder = DevTools.recordingTestFolder {
            Task { exit(await DevTools.selfTestRecording(in: folder)) }
        }
        if CommandLine.arguments.contains("--open-export") {
            // The export sheet opens in the restored editor window; move the library out of its way.
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) {
                for window in NSApp.windows where ["Kadraj", String(localized: "Yeni Kayıt")].contains(window.title) {
                    window.orderOut(nil)
                }
            }
        }
    }
    #endif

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
        let editors = ProjectStore.shared.editors.allObjects
        guard Self.mayLeave(editors) else { return .terminateCancel }
        guard RecordingCoordinator.shared.isBusy || SpeechWork.shared.isBusy else { return .terminateNow }
        Self.isEnding = true
        let timeLimit = Task { @MainActor in
            // A recording that cannot be ended must not keep Kadraj from quitting. What has been written of it so
            // far stays on the disk and is offered for recovery at the next start.
            try await Task.sleep(for: .seconds(60))
            NSApp.reply(toApplicationShouldTerminate: true)
        }
        Task { @MainActor in
            let mayQuit = await Self.endRecording()
            if mayQuit { await Self.endSpeech(editors) } else { RecUIAppWiring.comesBack = false }
            timeLimit.cancel()
            Self.isEnding = false
            NSApp.reply(toApplicationShouldTerminate: mayQuit)
        }
        return .terminateLater
    }

    func applicationWillTerminate(_ notification: Notification) {
        FilmQueue.shared.leave()
        RecUIAppWiring.startAgainIfWanted()
    }

    /// The editors ask the same when their window is closed. False: Kadraj stays.
    private static func mayLeave(_ editors: [EditorViewModel]) -> Bool {
        let busy = editors.filter { $0.speech.isRunning && !$0.isDeleted }
        if !busy.isEmpty {
            var warning = String(localized: "Kadraj'dan çıkarsan durur ve metin gelmez.")
            if busy.contains(where: { $0.speech.isPaidFor }) {
                warning += " " + Transcription.risk + " "
                    + String(localized: "Hemen durdurulamazsa gönderilen ses orada bir ay kalabilir.")
            }
            let title = String(localized: "Konuşma yazıya dökülüyor"), stop = String(localized: "Durdur ve Çık")
            guard wantsToQuit(title, warning, stop) else { return false }
        }
        // Later nobody could change their mind any more.
        let errors = editors.compactMap { editor -> Error? in
            let error = editor.saveEverything()
            editor.saveIssue = nil          // it is asked about here
            return error
        }
        guard let error = errors.first else { return true }
        let warning = error.localizedDescription + "\n\n" + String(localized: "Kadraj'dan şimdi çıkarsan kaybolurlar.")
        return wantsToQuit(String(localized: "Son değişiklikler kaydedilemedi"), warning,
                           String(localized: "Kaydetmeden Çık"))
    }

    private static func wantsToQuit(_ title: String, _ warning: String, _ leaving: String) -> Bool {
        let wasInFront = NSApp.isActive
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = warning
        let leave = alert.addButton(withTitle: leaving)
        leave.hasDestructiveAction = true
        leave.keyEquivalent = ""                    // not with the Return key
        alert.addButton(withTitle: String(localized: "Vazgeç")).keyEquivalent = "\u{1B}"
        // The menu bar item and the Dock do not bring Kadraj to the front.
        NSApp.activate(ignoringOtherApps: true)
        if alert.runModal() == .alertFirstButtonReturn { return true }
        if !wasInFront { RecUIFocus.shared.giveBack() }
        return false
    }

    /// What is at Wiro has to be stopped and deleted there, which nobody could do afterwards. The windows do not react
    /// any more meanwhile.
    private static func endSpeech(_ editors: [EditorViewModel]) async {
        // First: what is ready from now on comes too late, and must not take the place of a text that is there.
        for editor in editors { editor.speech.cancel() }
        guard SpeechWork.shared.isBusy else { return }
        for window in NSApp.windows where RecUIWindowStash.isAppWindow(window) { window.orderOut(nil) }
        await SpeechWork.shared.end(within: 20)
        // A text that was ready and paid for by then comes all the same.
        for editor in editors { await editor.speech.settle() }
    }

    /// macOS waits for our answer to `applicationShouldTerminate`.
    private(set) static var isEnding = false

    /// For our own menu items: another NSApp.terminate(_:) while macOS waits for the answer to the first one would
    /// quit at once, in the middle of saving.
    static func quit() {
        guard !isEnding else { return }
        NSApp.terminate(nil)
    }

    /// Never lose a recording: it is finished and saved before Kadraj quits. False if that did not work; then Kadraj
    /// stays, or nobody would get to read why.
    private static func endRecording() async -> Bool {
        let coordinator = RecordingCoordinator.shared
        switch coordinator.phase {
        case .recording:
            if await coordinator.stop() != nil { return true }
        case .finishing:
            while coordinator.phase == .finishing {
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
        case .preparing, .countdown:
            await coordinator.cancel()          // nothing has been recorded yet
            return true
        case .idle, .failed:
            return true
        }
        if case .failed = coordinator.phase { return false }
        return true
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
            RecUIWindowStash.shared.restore(closingRecorder: true, behind: project.screen.game)
            // Whoever is playing does not want a window in front of the game: the recording waits in the library.
            if !project.screen.game { openEditor(for: project.id) }
        }

        RecordingCoordinator.shared.onKeepingEnded = { clips in
            // Without a clip it has not been of any use yet, and the setup panel comes back as well.
            RecUIWindowStash.shared.restore(closingRecorder: clips > 0, behind: true)
        }

        GlobalHotKey.shared.register(.record) {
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

        RecUIFocus.shared.start()
        RecUIPhaseObserver.shared.start()
    }

    /// "Kaydı İptal Et ve Sil…": asks first. The recording goes on while the question is open.
    static func askToDiscardRecording() {
        let session = RecUIPhaseObserver.shared.session
        performOnRunLoop {
            guard RecordingCoordinator.shared.phase == .recording else { return }
            let wasInFront = NSApp.isActive
            let alert = NSAlert()
            alert.messageText = String(localized: "Kayıt silinsin mi?")
            alert.informativeText = String(localized: "Kayıt durdurulur ve Çöp Sepeti'ne taşınır; oradan geri alabilirsin. Sen yanıtlayana kadar kayıt sürer.")
            let discard = alert.addButton(withTitle: String(localized: "Çöp Sepeti'ne Taşı"))
            discard.hasDestructiveAction = true
            discard.keyEquivalent = ""                  // not with the Return key
            alert.addButton(withTitle: String(localized: "Vazgeç")).keyEquivalent = "\u{1b}"
            NSApp.activate(ignoringOtherApps: true)
            let response = alert.runModal()

            // Meanwhile this recording may have ended, and even another one begun.
            guard RecordingCoordinator.shared.phase == .recording,
                  RecUIPhaseObserver.shared.session == session else {
                if response == .alertFirstButtonReturn {
                    let note = NSAlert()
                    note.messageText = String(localized: "Bu kayıt zaten bitti")
                    note.informativeText = String(localized: "Kütüphanede duruyorsa oradan silebilirsin.")
                    note.runModal()
                }
                return
            }
            if response == .alertFirstButtonReturn {
                Task { await RecordingCoordinator.shared.cancel() }
            } else if !wasInFront {
                RecUIFocus.shared.giveBack()
            }
        }
    }

    /// For modal alerts. Opened in a task or a main-queue block, an alert stops all other main-actor work until it is
    /// closed (also the recording's clock and Stop button); opened from the run loop, it doesn't.
    static func performOnRunLoop(_ action: @escaping @MainActor @Sendable () -> Void) {
        RunLoop.main.perform {
            MainActor.assumeIsolated(action)
        }
    }

    /// Kadraj starts again as soon as it has quit.
    static var comesBack = false

    /// Quits and starts Kadraj again (needed after granting the Screen Recording permission).
    static func relaunch() {
        comesBack = Bundle.main.bundlePath.hasSuffix(".app")
        KadrajAppDelegate.quit()
        // Somebody has changed their mind.
        if !KadrajAppDelegate.isEnding { comesBack = false }
    }

    /// Only at the very end it is known whether and when Kadraj quits: there may be questions, and work to finish.
    static func startAgainIfWanted() {
        guard comesBack else { return }
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/bin/sh")
        // `open` would only bring the old one to the front as long as it is there. Nobody waits for ever, either.
        task.arguments = ["-c", """
            n=0
            while kill -0 "$1" 2>/dev/null && [ $n -lt 300 ]; do sleep 0.1; n=$((n+1)); done
            /usr/bin/open "$0"
            """, Bundle.main.bundlePath, String(getpid())]
        try? task.run()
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
            || window.title == String(localized: "Yeni Kayıt")
    }

    func hideAll() {
        let windows = NSApp.windows.filter { Self.isAppWindow($0) && $0.isVisible }
        for window in windows where !hidden.contains(where: { $0 === window }) {
            hidden.append(window)
            window.orderOut(nil)
        }
    }

    /// `closingRecorder`: the recording succeeded, so the setup panel is closed instead of shown again.
    /// `behind`: the windows come back behind those of other apps: nothing shall stand in front of a game.
    func restore(closingRecorder: Bool, behind: Bool = false) {
        if closingRecorder, NSApp.isHidden {
            // The editor is about to do this anyway; the setup panel would come back with it.
            NSApp.unhideWithoutActivation()
            hidden += NSApp.windows.filter { Self.isRecorder($0) && Self.isAppWindow($0) && $0.isVisible }
        }
        let windows = hidden
        hidden = []
        for window in windows {
            if closingRecorder, Self.isRecorder(window) {
                window.close()
            } else if behind {
                window.orderBack(nil)
            } else {
                window.orderFront(nil)
            }
        }
    }
}

/// Gives the focus back to the app that was in front before Kadraj, so that a full-screen recording does not begin
/// with Kadraj's menu bar.
@MainActor
final class RecUIFocus {
    static let shared = RecUIFocus()

    private var previousApp: NSRunningApplication?

    func start() {
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification,
                                                          object: nil, queue: .main) { [weak self] notification in
            let app = notification.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            MainActor.assumeIsolated {
                if let app, app != .current { self?.previousApp = app }
            }
        }
    }

    func giveBack() {
        guard NSApp.isActive, let app = appToActivate else { return }
        NSApp.yieldActivation(to: app)
        app.activate(from: .current)
    }

    /// The app that was in front before Kadraj, if it has a window on the screen: activating one that is hidden or on
    /// another Space would bring something into the picture that the user has put away. Otherwise the app whose
    /// window is in front now, and the Finder if there is none.
    private var appToActivate: NSRunningApplication? {
        let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID)
            as? [[String: Any]] ?? []
        let visibleApps = windows.compactMap { window -> NSRunningApplication? in
            guard window[kCGWindowLayer as String] as? Int == 0,        // an ordinary window
                  let pid = window[kCGWindowOwnerPID as String] as? pid_t,
                  let app = NSRunningApplication(processIdentifier: pid),
                  app != .current, app.activationPolicy == .regular else { return nil }
            return app
        }
        return visibleApps.first { $0 == previousApp } ?? visibleApps.first
            ?? NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.finder").first
    }
}

/// Follows RecordingCoordinator.phase outside of any view, so it also works while all windows are hidden.
@MainActor
final class RecUIPhaseObserver {
    static let shared = RecUIPhaseObserver()

    /// Counts the recordings, to tell one from the next.
    private(set) var session = 0

    private var isStarted = false
    private var lastPhase: RecordingCoordinator.Phase = .idle
    /// Kadraj was the app in front when the recording began.
    private var wasInFront = false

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
            session += 1
            wasInFront = NSApp.isActive
            RecUIWindowStash.shared.hideAll()
            Task { await RecUICameraPreview.shared.suspend() }
        }
        if phase == .recording {
            // Not earlier: Esc during the countdown needs Kadraj in front.
            RecUIFocus.shared.giveBack()
            // There is nothing to pause when only the last seconds are kept.
            if !RecordingCoordinator.shared.isKeeping {
                GlobalHotKey.shared.register(.pause) {
                    MainActor.assumeIsolated { RecordingCoordinator.shared.togglePause() }
                }
            }
            GlobalHotKey.shared.register(.mark) {
                MainActor.assumeIsolated { RecordingCoordinator.shared.mark() }
            }
        } else {
            GlobalHotKey.shared.unregister(.pause)
            GlobalHotKey.shared.unregister(.mark)
        }
        if !isActive {
            // Cancelled or failed (after a successful recording the windows were already restored
            // by onProjectCreated, which makes this a no-op).
            if RecUIWindowStash.shared.hasHiddenWindows {
                RecUIWindowStash.shared.restore(closingRecorder: false)
                if wasInFront {
                    // The focus has gone to another app since, and the windows would come back behind it.
                    NSApp.activate(ignoringOtherApps: true)
                }
            }
            RecUICameraPreview.shared.resume()
        }
        if case .failed(let message) = phase {
            let hasBegun = previous == .recording || previous == .finishing
            RecUIAppWiring.performOnRunLoop { [weak self] in
                self?.showFailure(message, hasBegun: hasBegun)
            }
        }
    }

    private func showFailure(_ message: String, hasBegun: Bool) {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = hasBegun ? String(localized: "Kayıt kaydedilemedi") : String(localized: "Kayıt başlatılamadı")
        alert.informativeText = message
        alert.addButton(withTitle: String(localized: "Tamam"))
        let needsPermission = !CGPreflightScreenCaptureAccess()
        if needsPermission {
            alert.addButton(withTitle: String(localized: "Sistem Ayarlarını Aç"))
        }
        NSApp.activate(ignoringOtherApps: true)
        let response = alert.runModal()
        if needsPermission, response == .alertSecondButtonReturn {
            CaptureSources.openScreenRecordingSettings()
        }
        // Clear the error so the next attempt starts clean (unless a new attempt already began meanwhile).
        Task {
            if case .failed = RecordingCoordinator.shared.phase {
                await RecordingCoordinator.shared.cancel()
            }
        }
    }
}
