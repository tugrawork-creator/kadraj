import SwiftUI
import AppKit
import Observation

// MARK: - Focused editor

private struct KadrajFocusedEditorKey: FocusedValueKey {
    typealias Value = EditorViewModel
}

extension FocusedValues {
    /// The editor shown in the key window, so the main menu can drive it.
    var kadrajEditor: EditorViewModel? {
        get { self[KadrajFocusedEditorKey.self] }
        set { self[KadrajFocusedEditorKey.self] = newValue }
    }
}

// MARK: - Text editing state

/// True while the user is typing in a text field: that field's own undo history then owns ⌘Z.
@MainActor
@Observable
final class KadrajTextEditingMonitor {
    static let shared = KadrajTextEditingMonitor()

    private(set) var isEditing = false
    @ObservationIgnored private var observers: [NSObjectProtocol] = []

    func start() {
        guard observers.isEmpty else { return }
        let center = NotificationCenter.default
        observers.append(center.addObserver(forName: NSControl.textDidBeginEditingNotification,
                                            object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.isEditing = true }
        })
        observers.append(center.addObserver(forName: NSControl.textDidEndEditingNotification,
                                            object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.isEditing = false }
        })
    }
}

// MARK: - Edit ▸ Geri Al / Yinele

/// Undo / redo in the Edit menu. In an editor window they drive the project's undo history
/// ("Geri Al: Böl"); while typing in a text field, and in every other window, they act on the text.
struct KadrajUndoMenuItems: View {
    @FocusedValue(\.kadrajEditor) private var editor

    /// The field for correcting the text of the recording has ⌘Z from its first moment on: a step of the video that is
    /// taken back behind it is nothing that anybody would notice.
    private var isTyping: Bool {
        KadrajTextEditingMonitor.shared.isEditing || editor?.speech.correction != nil
    }

    var body: some View {
        let typing = isTyping
        Button(typing ? String(localized: "Geri Al") : (editor?.undoActionTitle ?? String(localized: "Geri Al"))) {
            perform(redo: false)
        }
        .keyboardShortcut("z", modifiers: .command)
        .disabled(!(typing || editor == nil || editor?.canUndo == true))

        Button(typing ? String(localized: "Yinele") : (editor?.redoActionTitle ?? String(localized: "Yinele"))) {
            perform(redo: true)
        }
        .keyboardShortcut("z", modifiers: [.command, .shift])
        .disabled(!(typing || editor == nil || editor?.canRedo == true))
    }

    private func perform(redo: Bool) {
        let window = NSApp.keyWindow
        let textView = window?.firstResponder as? NSTextView
        let isWriting = KadrajTextEditingMonitor.shared.isEditing && textView != nil
        // A sheet, alert or panel is in front: the project must not change underneath it.
        let modal = NSApp.modalWindow != nil || window?.sheetParent != nil || window?.attachedSheet != nil
        if let editor, !modal, !isWriting {
            // AppKit says that editing has begun only with the first letter. Before that there is nothing to take back in
            // the field of a correction, and the text behind it must stay as it is.
            if editor.speech.correction != nil, textView?.isEditable == true { return }
            if redo { editor.redo() } else { editor.undo() }
            return
        }
        guard let manager = textView?.undoManager ?? window?.undoManager else { return }
        if redo {
            if manager.canRedo { manager.redo() }
        } else if manager.canUndo {
            manager.undo()
        }
    }
}
