import AppKit
import Carbon
import CoreGraphics
import QuartzCore

/// Hears keyboard shortcuts such as ⌘C in every app, with an event tap that can only listen. It passes on nothing that
/// somebody types, and macOS itself keeps the keys of password fields to itself. Needs the Input Monitoring permission.
/// Main thread only.
final class ShortcutListener {
    private let handler: (_ keys: [String], _ hostSeconds: Double) -> Void
    private var tap: CFMachPort?
    private var source: CFRunLoopSource?

    static var isAllowed: Bool { CGPreflightListenEventAccess() }

    /// Makes macOS ask for the permission, which it only does once. The answer comes in System Settings.
    static func requestAccess() {
        _ = CGRequestListenEventAccess()
    }

    /// nil without the permission.
    /// handler: what is written on the caps, in Apple's order, and when they were pressed (CACurrentMediaTime).
    init?(handler: @escaping (_ keys: [String], _ hostSeconds: Double) -> Void) {
        self.handler = handler
        guard Self.isAllowed else { return nil }
        let callback: CGEventTapCallBack = { _, type, event, info in
            if let info {
                Unmanaged<ShortcutListener>.fromOpaque(info).takeUnretainedValue().receive(type, event)
            }
            return Unmanaged.passUnretained(event)
        }
        guard let tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .tailAppendEventTap, options: .listenOnly,
                                          eventsOfInterest: CGEventMask(1) << CGEventType.keyDown.rawValue,
                                          callback: callback, userInfo: Unmanaged.passUnretained(self).toOpaque()),
              let source = CFMachPortCreateRunLoopSource(nil, tap, 0) else { return nil }
        self.tap = tap
        self.source = source
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
    }

    /// Has to be called before the last reference goes: the tap does not hold this object.
    func stop() {
        if let source { CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes) }
        if let tap {
            CGEvent.tapEnable(tap: tap, enable: false)
            CFMachPortInvalidate(tap)
        }
        source = nil
        tap = nil
    }

    private func receive(_ type: CGEventType, _ event: CGEvent) {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
            return
        }
        guard type == .keyDown, event.getIntegerValueField(.keyboardEventAutorepeat) == 0 else { return }
        let keyCode = Int(event.getIntegerValueField(.keyboardEventKeycode))
        guard !GlobalHotKey.isOwn(keyCode: keyCode, flags: event.flags),
              let keys = Self.caps(keyCode: keyCode, flags: event.flags, character: Self.character(of:)) else { return }
        // Exact even if the main thread was busy; "now" if it looks implausible.
        let now = CACurrentMediaTime()
        var time = NSEvent(cgEvent: event)?.timestamp ?? now
        if !(time > 0) || abs(now - time) > 1 { time = now }
        handler(keys, time)
    }

    /// The caps of a shortcut in Apple's order; nil for everything that could be typed text.
    /// character: what a key writes, as it is printed on it.
    static func caps(keyCode: Int, flags: CGEventFlags, character: (Int) -> String?) -> [String]? {
        let command = flags.contains(.maskCommand), control = flags.contains(.maskControl)
        let option = flags.contains(.maskAlternate)
        let special = specialKeys[keyCode], function = functionKeys[keyCode]
        // Without ⌘ and ⌃ one writes, and with ⌥ one types characters such as @.
        guard command || control || function != nil || (option && special != nil),
              let key = function ?? special ?? character(keyCode) else { return nil }
        var caps: [String] = []
        if control { caps.append("⌃") }
        if option { caps.append("⌥") }
        if flags.contains(.maskShift) { caps.append("⇧") }
        if command { caps.append("⌘") }
        return caps + [key]
    }

    /// With ⌘, because that is how shortcuts are looked up: some layouts change with it, and Greek or Russian ones
    /// then give Latin letters.
    static func character(of keyCode: Int) -> String? {
        guard let input = TISCopyCurrentKeyboardLayoutInputSource()?.takeRetainedValue(),
              let layout = TISGetInputSourceProperty(input, kTISPropertyUnicodeKeyLayoutData) else { return nil }
        let data = Unmanaged<CFData>.fromOpaque(layout).takeUnretainedValue() as Data
        var characters = [UniChar](repeating: 0, count: 4)
        var length = 0
        let status = data.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) -> OSStatus in
            guard let table = bytes.baseAddress?.assumingMemoryBound(to: UCKeyboardLayout.self) else { return -1 }
            var deadKeys: UInt32 = 0
            return UCKeyTranslate(table, UInt16(keyCode), UInt16(kUCKeyActionDisplay), UInt32(cmdKey >> 8) & 0xFF,
                                  UInt32(LMGetKbdType()), OptionBits(kUCKeyTranslateNoDeadKeysMask), &deadKeys,
                                  characters.count, &length, &characters)
        }
        guard status == noErr, length > 0 else { return nil }
        let text = String(utf16CodeUnits: characters, count: length)
        // No control characters, spaces or Apple's private ones.
        guard let first = text.unicodeScalars.first?.value, first > 0x20, first != 0x7F,
              !(0xF700...0xF8FF).contains(first) else { return nil }
        // The large letter on the cap: on a Turkish keyboard that of "i" is "İ", on others "I".
        let languages = TISGetInputSourceProperty(input, kTISPropertyInputSourceLanguages)
            .map { Unmanaged<CFArray>.fromOpaque($0).takeUnretainedValue() as? [String] ?? [] } ?? []
        return text.uppercased(with: Locale(identifier: languages.first ?? "en"))
    }

    private static let specialKeys: [Int: String] = [
        kVK_Return: "↩", kVK_ANSI_KeypadEnter: "⌤", kVK_Tab: "⇥", kVK_Space: "Space", kVK_Escape: "⎋",
        kVK_Delete: "⌫", kVK_ForwardDelete: "⌦", kVK_Home: "↖", kVK_End: "↘", kVK_PageUp: "⇞", kVK_PageDown: "⇟",
        kVK_LeftArrow: "←", kVK_RightArrow: "→", kVK_UpArrow: "↑", kVK_DownArrow: "↓",
    ]

    private static let functionKeys: [Int: String] = [
        kVK_F1: "F1", kVK_F2: "F2", kVK_F3: "F3", kVK_F4: "F4", kVK_F5: "F5", kVK_F6: "F6", kVK_F7: "F7",
        kVK_F8: "F8", kVK_F9: "F9", kVK_F10: "F10", kVK_F11: "F11", kVK_F12: "F12", kVK_F13: "F13",
        kVK_F14: "F14", kVK_F15: "F15", kVK_F16: "F16", kVK_F17: "F17", kVK_F18: "F18", kVK_F19: "F19",
        kVK_F20: "F20",
    ]
}
