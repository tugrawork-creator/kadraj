import Foundation
import Carbon
import AppKit

/// System-wide hotkey via Carbon RegisterEventHotKey (no Accessibility permission needed).
/// OWNER: recording-ui agent.
final class GlobalHotKey {
    static let shared = GlobalHotKey()

    private var hotKeyRef: EventHotKeyRef?
    private var eventHandlerRef: EventHandlerRef?
    private var handler: (() -> Void)?

    /// 'KDRJ'
    private static let signature: OSType = 0x4B44_524A
    private static let recordToggleID: UInt32 = 1

    /// Registers ⌥⌘R (Option-Command-R) to call `handler` on the main thread. Safe to call more than once.
    func registerRecordToggle(handler: @escaping () -> Void) {
        self.handler = handler
        installEventHandlerIfNeeded()
        guard hotKeyRef == nil else { return }

        let hotKeyID = EventHotKeyID(signature: Self.signature, id: Self.recordToggleID)
        var ref: EventHotKeyRef?
        let status = RegisterEventHotKey(UInt32(kVK_ANSI_R), UInt32(cmdKey | optionKey), hotKeyID,
                                         GetApplicationEventTarget(), 0, &ref)
        if status == noErr {
            hotKeyRef = ref
        } else {
            NSLog("Kadraj: ⌥⌘R kısayolu kaydedilemedi (OSStatus %d)", status)
        }
    }

    private func installEventHandlerIfNeeded() {
        guard eventHandlerRef == nil else { return }
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        let callback: EventHandlerUPP = { _, event, userData in
            guard let event, let userData else { return OSStatus(eventNotHandledErr) }
            var hotKeyID = EventHotKeyID()
            let status = GetEventParameter(event, EventParamName(kEventParamDirectObject),
                                           EventParamType(typeEventHotKeyID), nil,
                                           MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID)
            guard status == noErr, hotKeyID.signature == GlobalHotKey.signature else {
                return OSStatus(eventNotHandledErr)
            }
            let owner = Unmanaged<GlobalHotKey>.fromOpaque(userData).takeUnretainedValue()
            DispatchQueue.main.async { owner.handler?() }
            return noErr
        }
        // `self` is the process-wide singleton, so the unretained pointer stays valid.
        InstallEventHandler(GetApplicationEventTarget(), callback, 1, &spec,
                            Unmanaged.passUnretained(self).toOpaque(), &eventHandlerRef)
    }
}
