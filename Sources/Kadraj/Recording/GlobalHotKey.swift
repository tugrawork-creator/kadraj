import Foundation
import Carbon
import AppKit

/// System-wide hotkeys via Carbon RegisterEventHotKey (no Accessibility permission needed).
final class GlobalHotKey {
    static let shared = GlobalHotKey()

    /// All of them with ⌥⌘.
    enum Key: UInt32, CaseIterable {
        /// ⌥⌘R: start and stop, always.
        case record = 1
        /// ⌥⌘P: only while something is recorded; at other times it belongs to the other apps.
        case pause = 2
        /// ⌥⌘M marks a moment, or makes a clip of it; also only while something is recorded.
        case mark = 3

        var keyCode: Int {
            switch self {
            case .record: return kVK_ANSI_R
            case .pause: return kVK_ANSI_P
            case .mark: return kVK_ANSI_M
            }
        }
    }

    private var registered: [Key: EventHotKeyRef] = [:]
    private var handlers: [Key: () -> Void] = [:]
    private var eventHandlerRef: EventHandlerRef?

    /// 'KDRJ'
    private static let signature: OSType = 0x4B44_524A

    /// Calls `handler` on the main thread whenever the key is pressed in any app. Safe to call more than once.
    func register(_ key: Key, handler: @escaping () -> Void) {
        handlers[key] = handler
        installEventHandlerIfNeeded()
        guard registered[key] == nil else { return }

        var ref: EventHotKeyRef?
        let status = RegisterEventHotKey(UInt32(key.keyCode), UInt32(cmdKey | optionKey),
                                         EventHotKeyID(signature: Self.signature, id: key.rawValue),
                                         GetApplicationEventTarget(), 0, &ref)
        if status == noErr {
            registered[key] = ref
        } else {
            NSLog("Kadraj: %@ kısayolu kaydedilemedi (OSStatus %d)", "\(key)", status)
        }
    }

    func unregister(_ key: Key) {
        if let ref = registered.removeValue(forKey: key) { UnregisterEventHotKey(ref) }
        handlers[key] = nil
    }

    /// Whether somebody pressed one of these: that is no part of a recording.
    static func isOwn(keyCode: Int, flags: CGEventFlags) -> Bool {
        flags.intersection([.maskCommand, .maskAlternate, .maskControl, .maskShift]) == [.maskCommand, .maskAlternate]
            && Key.allCases.contains { $0.keyCode == keyCode }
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
            guard let key = Key(rawValue: hotKeyID.id) else { return OSStatus(eventNotHandledErr) }
            DispatchQueue.main.async { owner.handlers[key]?() }
            return noErr
        }
        // `self` is the process-wide singleton, so the unretained pointer stays valid.
        InstallEventHandler(GetApplicationEventTarget(), callback, 1, &spec,
                            Unmanaged.passUnretained(self).toOpaque(), &eventHandlerRef)
    }
}
