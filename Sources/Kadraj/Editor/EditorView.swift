import SwiftUI
import AppKit

/// Editor window root: toolbar (name, undo/redo, aspect ratio, Export), preview, inspector (right), timeline (bottom).
/// Keyboard: Space play/pause, S split, Delete removes selection, ←/→ step frame, Z add zoom, L add layout, M add mask,
/// Return/Esc apply/cancel the crop, ⌘Z/⇧⌘Z undo/redo. Words marked in the text: Delete cuts them out or puts them
/// back, ⌘C copies them, Esc lets them go, the arrows go on to the next word or sentence as long as the playhead stands
/// at them.
struct EditorView: View {
    let projectID: UUID

    @Environment(\.dismiss) private var dismiss
    @State private var viewModel: EditorViewModel?
    @State private var projectMissing = false

    var body: some View {
        Group {
            if let viewModel {
                EditorWorkspace(viewModel: viewModel)
                    .id(ObjectIdentifier(viewModel))   // another project: start over (load, title field, …)
            } else if projectMissing {
                ContentUnavailableView {
                    Label("Proje bulunamadı", systemImage: "questionmark.folder")
                } description: {
                    Text("Bu kayıt silinmiş ya da taşınmış olabilir. Kütüphaneden başka bir kayıt açabilirsin.")
                }
                .frame(minWidth: 520, minHeight: 360)
                .navigationTitle("Proje bulunamadı")
            } else {
                ProgressView("Proje açılıyor…")
                    .frame(minWidth: 520, minHeight: 360)
            }
        }
        .onAppear(perform: openProjectIfNeeded)
        .onChange(of: projectID) { _, _ in
            viewModel?.willClose()
            viewModel = nil
            projectMissing = false
            openProjectIfNeeded()
        }
        .onChange(of: viewModel?.isDeleted) { _, isDeleted in
            guard isDeleted == true else { return }
            viewModel = nil
            projectMissing = true
            dismiss()
        }
    }

    /// Creates the view model once per project.
    private func openProjectIfNeeded() {
        guard viewModel == nil, !projectMissing else { return }
        if let project = ProjectStore.shared.project(id: projectID) {
            viewModel = EditorViewModel(project: project)
        } else {
            projectMissing = true
        }
    }
}

// MARK: - Workspace

private struct EditorWorkspace: View {
    @Bindable var viewModel: EditorViewModel
    @State private var showExport = false

    var body: some View {
        content
            .frame(minWidth: 1000, idealWidth: 1280, minHeight: 640, idealHeight: 800)
            .navigationTitle(viewModel.project.name)
            .toolbar { toolbarContent }
            .modifier(EditorHiddenToolbarTitle())
            .sheet(isPresented: $showExport) {
                ExportSheet(viewModel: viewModel)
            }
            .background {
                EditorWindowBridge(
                    willClose: { viewModel.willClose() },
                    handler: { event, editingText in handleKey(event, editingText: editingText) })
            }
            .background {
                // The stage echoes the video's own background colours, like ambient light around a screen.
                AmbientBackdrop(palette: viewModel.project.style.background.ambientPalette, strength: 0.46)
            }
            .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
            .dismissalConfirmationDialog("Konuşma yazıya dökülüyor",
                                         shouldPresent: viewModel.speech.isRunning && !viewModel.isDeleted) {
                Button("Durdur ve Kapat", role: .destructive) { viewModel.speech.cancel() }
                Button("Vazgeç", role: .cancel) {}
            } message: {
                Text(verbatim: closingWarning)
            }
            // While the export sheet is up the Edit menu must not undo project changes behind it.
            .focusedSceneValue(\.kadrajEditor, showExport ? nil : viewModel)
            .task {
                await viewModel.load()
                #if KADRAJ_TOOLS
                // Development aid: open the export sheet right away (`--open-export`).
                if CommandLine.arguments.contains("--open-export"), viewModel.loadError == nil {
                    showExport = true
                }
                #endif
            }
            .alert("Değişiklikler kaydedilemedi", isPresented: saveIssueBinding, presenting: viewModel.saveIssue) { _ in
                Button("Tamam", role: .cancel) {}
            } message: { issue in
                Text("\(issue)\n\nBir sonraki değişiklikte ve pencereyi kapatırken yeniden denenecek.")
            }
            // Not more than that: the window may only be hidden, and what ends with it has done so in `willClose`.
            .onDisappear { viewModel.saveNow() }
    }

    private var closingWarning: String {
        let warning = String(localized: "Pencereyi kapatırsan durur ve metin gelmez.")
        return viewModel.speech.isPaidFor ? warning + " " + Transcription.risk : warning
    }

    private var saveIssueBinding: Binding<Bool> {
        Binding(get: { viewModel.saveIssue != nil }, set: { if !$0 { viewModel.saveIssue = nil } })
    }

    @ViewBuilder
    private var content: some View {
        if let message = viewModel.loadError {
            EditorLoadFailure(
                message: message,
                retry: { Task { await viewModel.load() } },
                reveal: { NSWorkspace.shared.activateFileViewerSelecting([viewModel.folder]) })
        } else {
            // Liquid Glass layout: the canvas is the content; inspector and timeline float around it as glass.
            HStack(spacing: KDS.gap) {
                VStack(spacing: KDS.gap) {
                    PreviewView(viewModel: viewModel)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                    TimelineView(viewModel: viewModel)
                        .frame(height: TimelineView.height(for: viewModel.project))
                        .glassPanel()
                }
                .frame(minWidth: 620, maxWidth: .infinity)
                InspectorView(viewModel: viewModel)
                    .frame(width: 320)
                    .frame(maxHeight: .infinity)
                    .glassPanel()
            }
            .padding([.horizontal, .bottom], KDS.gap)
            .padding(.top, 2)
        }
    }

    // MARK: Toolbar

    @ToolbarContentBuilder
    private var toolbarContent: some ToolbarContent {
        ToolbarItemGroup(placement: .navigation) {
            EditorTitleField(viewModel: viewModel)

            Button { viewModel.undo() } label: {
                Label("Geri Al", systemImage: "arrow.uturn.backward")
            }
            .disabled(!viewModel.canUndo)
            .help("\(viewModel.undoActionTitle) (⌘Z)")

            Button { viewModel.redo() } label: {
                Label("Yinele", systemImage: "arrow.uturn.forward")
            }
            .disabled(!viewModel.canRedo)
            .help("\(viewModel.redoActionTitle) (⇧⌘Z)")
        }

        // macOS places .primaryAction at the leading edge; the aspect menu is centred and Export trails instead.
        ToolbarItem(placement: .principal) {
            Menu {
                Picker("En-Boy Oranı", selection: aspectBinding) {
                    ForEach(AspectRatio.allCases) { ratio in
                        Label(ratio.title, systemImage: Self.symbol(for: ratio))
                            .tag(ratio)
                    }
                }
                .pickerStyle(.inline)
                .labelsHidden()
                if !viewModel.project.screen.isCamera {
                    Divider()
                    Toggle(isOn: Binding(get: { Arrangement.isStacked(viewModel.project) }, set: { _ in viewModel.stackFace() })) {
                        Label(String(localized: viewModel.stackTitle), systemImage: "rectangle.split.1x2")
                    }
                }
            } label: {
                Label(viewModel.project.style.aspect.title, systemImage: "aspectratio")
            }
            .labelStyle(.titleAndIcon)
            .help("En-boy oranı")
        }

        ToolbarItem(placement: .automatic) {
            Button {
                viewModel.cancelCropping()
                viewModel.pause()
                viewModel.finishCorrecting()
                viewModel.speech.reload()       // the video would have no subtitles without it
                viewModel.saveNow()
                showExport = true
            } label: {
                Label("Dışa Aktar", systemImage: "square.and.arrow.up")
            }
            .labelStyle(.titleAndIcon)
            .buttonStyle(.borderedProminent)
            .keyboardShortcut("e", modifiers: .command)
            .disabled(viewModel.isLoading || viewModel.loadError != nil)
            .help("Videoyu MP4 ya da GIF olarak dışa aktar (⌘E)")
        }
    }

    private var aspectBinding: Binding<AspectRatio> {
        Binding(
            get: { viewModel.project.style.aspect },
            set: { viewModel.setAspect($0) }
        )
    }

    private static func symbol(for ratio: AspectRatio) -> String {
        switch ratio {
        case .auto: return "rectangle.dashed"
        case .landscape16x9: return "rectangle.ratio.16.to.9"
        case .portrait9x16: return "rectangle.ratio.9.to.16"
        case .square: return "square"
        case .standard4x3: return "rectangle.ratio.4.to.3"
        case .portrait4x5: return "rectangle.portrait"
        }
    }

    // MARK: Keyboard

    /// Returns true when the key was handled (the event is then swallowed).
    private func handleKey(_ event: NSEvent, editingText: Bool) -> Bool {
        guard !showExport else { return false }
        // What the mouse holds must not become something else, or disappear, before it is let go.
        if viewModel.isHeld { return true }
        let flags = event.modifierFlags.intersection([.command, .shift, .option, .control])
        let key = event.charactersIgnoringModifiers?.lowercased() ?? ""

        // Other words are being written, but their field does not have the keys (yet): they mean nothing to the video.
        if viewModel.speech.correction != nil, !editingText {
            guard event.keyCode == EditorKeyCode.escape, flags.isEmpty else { return false }
            viewModel.speech.correction = nil
            return true
        }

        // Undo / redo: leave them to the text field while the user is typing (its own undo).
        if key == "z" && (flags == .command || flags == [.command, .shift]) {
            guard !editingText else { return false }
            if flags == .command { viewModel.undo() } else { viewModel.redo() }
            return true
        }
        if flags == .command, !editingText {
            if key == "c", viewModel.inspectorTab == .text, viewModel.textSection == .text {
                return SpokenCopy.copyMarked(viewModel)
            }
            if key == "a", let text = event.window?.firstResponder as? SpokenListView {
                text.selectAll(nil)
                return true
            }
        }
        guard !editingText, !viewModel.isLoading, viewModel.loadError == nil else { return false }

        // Whoever chooses words goes on with the keys from there.
        if flags.isEmpty || flags == .shift, !viewModel.isCropping,
           let text = event.window?.firstResponder as? SpokenListView,
           text.go(event.keyCode, extending: !flags.isEmpty) {
            return true
        }
        switch event.keyCode {
        case EditorKeyCode.space where flags.isEmpty:
            viewModel.togglePlay()
            return true
        case EditorKeyCode.leftArrow where flags.isEmpty:
            viewModel.stepFrame(forward: false)
            return true
        case EditorKeyCode.rightArrow where flags.isEmpty:
            viewModel.stepFrame(forward: true)
            return true
        case EditorKeyCode.leftArrow where flags == .shift:
            viewModel.seek(toOutput: viewModel.currentTime - 1)
            return true
        case EditorKeyCode.rightArrow where flags == .shift:
            viewModel.seek(toOutput: viewModel.currentTime + 1)
            return true
        case EditorKeyCode.home where flags.isEmpty:
            viewModel.seek(toOutput: 0)
            return true
        case EditorKeyCode.end where flags.isEmpty:
            viewModel.seek(toOutput: viewModel.outputDuration)
            return true
        // From one marked moment to the next. Without any the keys mean nothing here.
        case EditorKeyCode.pageUp where flags.isEmpty && !viewModel.events.marks.isEmpty:
            viewModel.seekToMark(-1)
            return true
        case EditorKeyCode.pageDown where flags.isEmpty && !viewModel.events.marks.isEmpty:
            viewModel.seekToMark(1)
            return true
        case EditorKeyCode.delete, EditorKeyCode.forwardDelete:
            guard flags.isEmpty, viewModel.selection != nil || viewModel.marked != nil,
                  !viewModel.isCropping else { return false }
            // Held down, it would cut words out and put them back all the time.
            if !event.isARepeat { viewModel.deleteSelection() }
            return true
        case EditorKeyCode.escape where flags.isEmpty:
            if viewModel.isCropping {
                viewModel.cancelCropping()
            } else if viewModel.selection != nil {
                viewModel.selection = nil
            } else if viewModel.marked != nil {
                viewModel.marked = nil
            } else {
                return false
            }
            return true
        case EditorKeyCode.returnKey where flags.isEmpty, EditorKeyCode.enter where flags.isEmpty:
            guard viewModel.isCropping else { return false }
            viewModel.applyCrop()
            return true
        default:
            break
        }

        guard flags.isEmpty, !viewModel.isCropping else { return false }
        switch key {
        case "s":
            viewModel.splitAtPlayhead()
            return true
        case "z":
            viewModel.addZoom(atOutput: viewModel.currentTime)
            return true
        case "l":
            viewModel.addLayout(atOutput: viewModel.currentTime)
            return true
        case "m":
            viewModel.addMask(atOutput: viewModel.currentTime)
            return true
        default:
            return false
        }
    }
}

/// Virtual key codes (layout independent) for the non-character keys we handle.
private enum EditorKeyCode {
    static let space: UInt16 = 49
    static let delete: UInt16 = 51
    static let forwardDelete: UInt16 = 117
    static let escape: UInt16 = 53
    static let returnKey: UInt16 = 36
    static let enter: UInt16 = 76
    static let leftArrow: UInt16 = 123
    static let rightArrow: UInt16 = 124
    static let home: UInt16 = 115
    static let end: UInt16 = 119
    static let pageUp: UInt16 = 116
    static let pageDown: UInt16 = 121
}

/// The window is gone, but its changes could not be saved, and they are lost together with its editor. Whoever makes
/// room on the disk, or connects it again, can still save them.
@MainActor
enum UnsavedChanges {
    static func ask(_ editor: EditorViewModel, _ error: Error) {
        // Not while the window is closing
        RunLoop.main.perform {
            MainActor.assumeIsolated {
                var problem: Error? = error
                while let reason = problem {
                    if isWorthAnotherTry(reason) {
                        problem = editor.saveNow()
                    } else {
                        editor.forgetChanges()
                        problem = nil
                    }
                }
            }
        }
    }

    private static func isWorthAnotherTry(_ reason: Error) -> Bool {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = String(localized: "Son değişiklikler kaydedilemedi")
        let advice = String(localized: "Sorunu giderip yeniden dene. Kaydetmeden kapatırsan kaybolurlar.")
        alert.informativeText = reason.localizedDescription + "\n\n" + advice
        alert.addButton(withTitle: String(localized: "Yeniden Dene"))
        alert.addButton(withTitle: String(localized: "Kaydetmeden Kapat")).hasDestructiveAction = true
        NSApp.activate(ignoringOtherApps: true)
        return alert.runModal() == .alertFirstButtonReturn
    }
}

// MARK: - Title field

/// Editable project name in the toolbar (commits on Return / focus loss, Esc reverts). The model knows what has been
/// typed but not confirmed: closing the window and quitting take it, too.
private struct EditorTitleField: View {
    let viewModel: EditorViewModel

    @State private var draft = ""
    /// The name the field was last filled with: only what has been typed since then is a new one.
    @State private var shown = ""
    @FocusState private var focused: Bool

    var body: some View {
        TextField("Proje adı", text: typed)
            .textFieldStyle(.roundedBorder)
            .font(.system(size: 13, weight: .semibold))
            .frame(width: 240)
            .focused($focused)
            .onSubmit {
                commit()
                focused = false
            }
            .onExitCommand {
                show(viewModel.project.name)
                focused = false
            }
            .onChange(of: focused) { _, isFocused in
                if !isFocused { commit() }
            }
            .onChange(of: viewModel.project.name) { oldName, name in
                // Also while the field has the focus, unless something else has been typed: leaving it
                // would otherwise undo a name that was given in the library meanwhile.
                if !focused || draft == oldName { show(name) }
            }
            .onAppear { show(viewModel.project.name) }
            .help("Proje adı")
    }

    private var typed: Binding<String> {
        Binding(
            get: { draft },
            set: { newValue in
                draft = newValue
                viewModel.typedName = newValue == shown ? nil : newValue
            }
        )
    }

    private func show(_ name: String) {
        draft = name
        shown = name
        viewModel.typedName = nil
    }

    private func commit() {
        viewModel.finishNaming()
        show(viewModel.project.name)
    }
}

// MARK: - Load failure

private struct EditorLoadFailure: View {
    let message: String
    let retry: () -> Void
    let reveal: () -> Void

    var body: some View {
        ContentUnavailableView {
            Label("Önizleme açılamadı", systemImage: "exclamationmark.triangle.fill")
        } description: {
            Text(message)
        } actions: {
            HStack(spacing: 12) {
                Button("Tekrar Dene", action: retry)
                    .buttonStyle(.borderedProminent)
                Button("Klasörü Göster", action: reveal)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

// MARK: - Window bridge (keyboard + title)

/// The project name is edited in the toolbar, so the window's own title text is hidden there
/// (it still names the window in the Window menu / Mission Control).
private struct EditorHiddenToolbarTitle: ViewModifier {
    func body(content: Content) -> some View {
        if #available(macOS 15.0, *) {
            content.toolbar(removing: .title)
        } else {
            content   // macOS 14: EditorWindowBridge hides it via NSWindow.titleVisibility
        }
    }
}

/// Window-scoped key handling. A local NSEvent monitor (instead of `.keyboardShortcut` on plain keys)
/// lets us skip events while a text field is being edited, so typing is never stolen.
private struct EditorWindowBridge: NSViewRepresentable {
    /// A closed window lives on until the next one opens: `onDisappear` comes too late for what has to end with it.
    let willClose: () -> Void
    let handler: (NSEvent, Bool) -> Bool

    func makeNSView(context: Context) -> EditorWindowBridgeView {
        let view = EditorWindowBridgeView(frame: .zero)
        view.willClose = willClose
        view.handler = handler
        return view
    }

    func updateNSView(_ nsView: EditorWindowBridgeView, context: Context) {
        nsView.willClose = willClose
        nsView.handler = handler
        nsView.hideTitleIfNeeded()
    }

    static func dismantleNSView(_ nsView: EditorWindowBridgeView, coordinator: ()) {
        nsView.stopMonitoring()
    }
}

private final class EditorWindowBridgeView: NSView {
    var willClose: (() -> Void)?
    var handler: ((NSEvent, Bool) -> Bool)?
    private var monitor: Any?
    private var keyObserver: NSObjectProtocol?
    private var closeObserver: NSObjectProtocol?
    private var clearedInitialFocus = false

    func hideTitleIfNeeded() {
        if #available(macOS 15.0, *) { return }
        if let window, window.titleVisibility != .hidden { window.titleVisibility = .hidden }
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        stopMonitoring()
        guard let window else { return }
        hideTitleIfNeeded()
        if !clearedInitialFocus {
            if window.isKeyWindow { clearInitialTextFocus() }
            keyObserver = NotificationCenter.default.addObserver(
                forName: NSWindow.didBecomeKeyNotification, object: window, queue: .main
            ) { [weak self] _ in
                MainActor.assumeIsolated { self?.clearInitialTextFocus() }
            }
        }
        closeObserver = NotificationCenter.default.addObserver(
            forName: NSWindow.willCloseNotification, object: window, queue: nil
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.willClose?() }
        }
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            MainActor.assumeIsolated {
                guard let self, let window = self.window, event.window === window,
                      window.isKeyWindow, window.attachedSheet == nil,
                      let handler = self.handler else { return event }
                return handler(event, Self.isEditingText(in: window)) ? nil : event
            }
        }
    }

    func stopMonitoring() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        if let keyObserver { NotificationCenter.default.removeObserver(keyObserver) }
        keyObserver = nil
        if let closeObserver { NotificationCenter.default.removeObserver(closeObserver) }
        closeObserver = nil
    }

    /// AppKit hands a new window's first text field (the project name in the toolbar) keyboard focus, which
    /// would route Space / S / Z into the name instead of the editor. Undo that once, right after opening.
    private func clearInitialTextFocus() {
        guard !clearedInitialFocus else { return }
        clearedInitialFocus = true
        if let keyObserver { NotificationCenter.default.removeObserver(keyObserver) }
        keyObserver = nil
        for delay in [0.0, 0.35] {
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
                guard let self, let window = self.window, Self.isEditingText(in: window) else { return }
                window.makeFirstResponder(nil)
            }
        }
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    private static func isEditingText(in window: NSWindow) -> Bool {
        guard let responder = window.firstResponder else { return false }
        if let textView = responder as? NSTextView { return textView.isEditable }
        return responder is NSTextField
    }
}

// MARK: - Shared helpers (editor views)

/// Time strings used across the editor (preview, timeline).
enum EditorCoreTimeFormat {
    /// "mm:ss.f" ("h:mm:ss.f" from one hour on).
    static func timecode(_ seconds: Double) -> String {
        let t = seconds.isFinite ? max(0, seconds) : 0
        let tenths = Int((t * 10 + 1e-6).rounded(.down))
        let whole = tenths / 10
        let fraction = tenths % 10
        let hours = whole / 3600
        let minutes = (whole / 60) % 60
        let secs = whole % 60
        if hours > 0 { return String(format: "%d:%02d:%02d.%d", hours, minutes, secs, fraction) }
        return String(format: "%02d:%02d.%d", minutes, secs, fraction)
    }

    /// Ruler labels: "mm:ss", or "mm:ss.f" when ticks are closer than a second.
    static func rulerLabel(_ seconds: Double, fractional: Bool) -> String {
        if fractional { return timecode(seconds) }
        let whole = Int((max(0, seconds) + 1e-6).rounded(.down))
        if whole >= 3600 { return String(format: "%d:%02d:%02d", whole / 3600, (whole / 60) % 60, whole % 60) }
        return String(format: "%02d:%02d", whole / 60, whole % 60)
    }

    /// Compact duration: "4.2 sn" below a minute, "1:05.3" above.
    static func duration(_ seconds: Double) -> String {
        let t = seconds.isFinite ? max(0, seconds) : 0
        if t < 59.95 { return String(localized: "\(String(format: "%.1f", t)) sn") }
        let tenths = Int((t * 10 + 1e-6).rounded(.down))
        let whole = tenths / 10
        if whole >= 3600 {
            return String(format: "%d:%02d:%02d", whole / 3600, (whole / 60) % 60, whole % 60)
        }
        return String(format: "%d:%02d.%d", whole / 60, whole % 60, tenths % 10)
    }

    /// "2x", "0.5x", "1.25x"
    static func speed(_ value: Double) -> String {
        String(format: "%gx", (value * 100).rounded() / 100)
    }
}

/// Shows `cursor` while the pointer is over the view; push/pop stay balanced even if the view
/// disappears while hovered.
struct EditorCoreHoverCursor: ViewModifier {
    let cursor: NSCursor
    @State private var pushed = false

    func body(content: Content) -> some View {
        content
            .onHover { inside in
                if inside && !pushed {
                    cursor.push()
                    pushed = true
                } else if !inside && pushed {
                    NSCursor.pop()
                    pushed = false
                }
            }
            .onDisappear {
                if pushed {
                    NSCursor.pop()
                    pushed = false
                }
            }
    }
}

extension View {
    func editorCoreCursor(_ cursor: NSCursor) -> some View {
        modifier(EditorCoreHoverCursor(cursor: cursor))
    }
}
