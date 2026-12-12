import Foundation
import AppKit
import CoreGraphics
import CoreMedia
import QuartzCore

/// Samples the cursor at 60 Hz and records mouse clicks (global + local NSEvent monitors,
/// no Accessibility permission needed for mouse events) and, only if that is wanted, keyboard shortcuts.
/// OWNER: recording-backend agent.
final class InputTracker {
    /// Where the positions come from (tests put their own here).
    struct Sources {
        /// Pointer position in global top-left points; reading it needs no permission.
        var cursor: () -> CGPoint? = { CGEvent(source: nil)?.location }
        var windowBounds: (CGWindowID) -> CGRect? = InputTracker.bounds(of:)
    }

    private let captureRect: CGRect
    /// The recorded window. Its picture follows the window around, so positions must do the same.
    private let windowID: CGWindowID?
    private let withKeys: Bool
    private let sources: Sources
    private let lock = NSLock()
    private let sampleQueue = DispatchQueue(label: "Kadraj.InputTracker", qos: .userInteractive)

    // Guarded by `lock`.
    private var hostStart: Double = 0
    private var pauses = RecPauses()
    private var isRunning = false
    private var isFinished = false
    private var cursor: [CursorSample] = []
    private var clicks: [ClickEvent] = []
    private var keys: [ShortcutEvent] = []
    private var latestSampleTime: Double = -1
    /// Window recordings: where the window was when it was last looked at (source seconds, global points), and
    /// everything that happened since then, waiting for the next look.
    private var window: (time: Double, rect: CGRect)?
    private var waiting: [RawEvent] = []
    /// Where the window's picture sits inside the frame (0...1); nil = not known.
    private var contentRect: CGRect?
    private var distrustsContentRect = false
    private var timer: DispatchSourceTimer?
    /// NSEvent monitor tokens; installed and removed on the main thread only.
    private var monitors: [Any] = []
    /// Main thread only.
    private var shortcuts: ShortcutListener?
    /// Only touched on `sampleQueue`.
    private var sampleCount = 0

    private struct RawEvent {
        var t: Double
        var location: CGPoint
        /// nil = cursor position, otherwise a click.
        var button: Int?
    }

    /// captureRect: global points, TOP-LEFT origin (see ScreenCaptureGeometry.captureRect)
    /// windowID: set when a window is recorded.
    /// withKeys: notes keyboard shortcuts too, if macOS allows it (see ShortcutListener).
    init(captureRect: CGRect, windowID: CGWindowID? = nil, withKeys: Bool = false, sources: Sources = Sources()) {
        self.captureRect = captureRect.standardized
        self.windowID = windowID
        self.withKeys = withKeys
        self.sources = sources
    }

    deinit {
        timer?.cancel()
        let tokens = monitors, shortcuts = self.shortcuts
        if !tokens.isEmpty || shortcuts != nil {
            DispatchQueue.main.async {
                tokens.forEach { NSEvent.removeMonitor($0) }
                shortcuts?.stop()
            }
        }
    }

    /// Start recording events. hostSeconds = CACurrentMediaTime() value that corresponds to source time 0.
    func begin(atHostSeconds hostSeconds: Double) {
        lock.lock()
        guard !isRunning, !isFinished else {
            lock.unlock()
            return
        }
        hostStart = hostSeconds
        isRunning = true
        cursor.reserveCapacity(60 * 60 * 10)

        let timer = DispatchSource.makeTimerSource(queue: sampleQueue)
        timer.schedule(deadline: .now(), repeating: .nanoseconds(16_666_667), leeway: .milliseconds(1))
        timer.setEventHandler { [weak self] in self?.sampleCursor() }
        self.timer = timer
        lock.unlock()
        timer.resume()

        // NSEvent monitors must be installed on the main thread.
        onMain { [weak self] in self?.installMonitors() }
    }

    /// Nothing from `hostTime` on counts until `resume(at:)`.
    func pause(at hostTime: CMTime) {
        lock.lock()
        pauses.pause(at: hostTime)
        lock.unlock()
    }

    func resume(at hostTime: CMTime) {
        lock.lock()
        pauses.resume(at: hostTime)
        lock.unlock()
    }

    /// Stop and return everything (times in source seconds, positions normalized top-left).
    func finish() -> RecordingEvents {
        lock.lock()
        isRunning = false
        isFinished = true
        let timer = self.timer
        self.timer = nil
        placeWaiting(windowAt: window?.rect ?? captureRect, time: latestSampleTime)
        lock.unlock()

        timer?.cancel()
        onMain { [weak self] in self?.removeMonitors() }
        return snapshot()
    }

    /// Everything recorded so far; can be called at any time, from any thread.
    func snapshot() -> RecordingEvents {
        lock.lock()
        var cursor = self.cursor
        var clicks = self.clicks
        var keys = self.keys
        lock.unlock()

        cursor.sort { $0.t < $1.t }
        clicks.sort { $0.t < $1.t }
        keys.sort { $0.t < $1.t }
        return RecordingEvents(captureWidth: Double(captureRect.width), captureHeight: Double(captureRect.height),
                               cursor: cursor, clicks: clicks, keys: keys)
    }

    /// Source time of a moment of the host clock, without the pauses; nil if it is not part of the recording.
    /// Call with `lock` held.
    private func sourceTime(ofHostSeconds seconds: Double) -> Double? {
        let time = CMTime(seconds: seconds, preferredTimescale: 1_000_000_000)
        guard isRunning, seconds >= hostStart, !pauses.contains(time) else { return nil }
        return pauses.position(of: time).seconds - hostStart
    }

    // MARK: - Cursor

    /// Runs on `sampleQueue` at ~60 Hz.
    private func sampleCursor() {
        guard let location = sources.cursor() else { return }
        let now = CACurrentMediaTime()
        lock.lock()
        if let t = sourceTime(ofHostSeconds: now), t > latestSampleTime {
            latestSampleTime = t
            add(RawEvent(t: t, location: location))
        }
        lock.unlock()

        // About ten times a second is enough for the window: in between its place is interpolated.
        if let windowID {
            if sampleCount % 6 == 0 { lookAtWindow(windowID) }
            sampleCount += 1
        }
    }

    private func lookAtWindow(_ windowID: CGWindowID) {
        let bounds = sources.windowBounds(windowID)
        let now = CACurrentMediaTime()
        lock.lock()
        defer { lock.unlock() }
        guard isRunning else { return }
        let time = pauses.position(of: CMTime(seconds: now, preferredTimescale: 1_000_000_000)).seconds
        placeWaiting(windowAt: bounds ?? window?.rect ?? captureRect, time: max(time - hostStart, 0))
    }

    /// Bounds of a window in global top-left points; needs no permission (unlike its title or picture).
    private static func bounds(of windowID: CGWindowID) -> CGRect? {
        guard let list = CGWindowListCopyWindowInfo(.optionIncludingWindow, windowID) as? [[CFString: Any]],
              let dictionary = list.first?[kCGWindowBounds] as? NSDictionary,
              let rect = CGRect(dictionaryRepresentation: dictionary),
              rect.width >= 1, rect.height >= 1 else { return nil }
        return rect
    }

    /// Where the system draws the window's picture inside the frame (see ScreenRecorder.onContentRect).
    func setContentRect(_ rect: CGRect) {
        lock.lock()
        defer { lock.unlock() }
        guard !distrustsContentRect else { return }
        if contentRect == nil {
            // Recording starts with the window filling the frame. If that isn't what is reported,
            // the numbers mean something else than expected and are better left alone.
            let isWholeFrame = abs(rect.minX) < 0.01 && abs(rect.minY) < 0.01
                && abs(rect.width - 1) < 0.01 && abs(rect.height - 1) < 0.01
            guard isWholeFrame else {
                distrustsContentRect = true
                return
            }
        }
        contentRect = rect
    }

    // MARK: - Clicks

    /// Main thread.
    private func installMonitors() {
        lock.lock()
        let shouldInstall = isRunning && monitors.isEmpty
        lock.unlock()
        guard shouldInstall else { return }

        let mask: NSEvent.EventTypeMask = [.leftMouseDown, .rightMouseDown, .otherMouseDown]
        var tokens: [Any] = []
        // Clicks in other applications (everything that is being recorded).
        if let global = NSEvent.addGlobalMonitorForEvents(matching: mask, handler: { [weak self] event in
            self?.recordClick(event, isLocal: false)
        }) {
            tokens.append(global)
        }
        // Clicks delivered to Kadraj itself.
        if let local = NSEvent.addLocalMonitorForEvents(matching: mask, handler: { [weak self] event in
            self?.recordClick(event, isLocal: true)
            return event
        }) {
            tokens.append(local)
        }

        lock.lock()
        monitors = tokens
        lock.unlock()

        if withKeys {
            let owner = windowID.flatMap(Self.owner(of:))
            shortcuts = ShortcutListener { [weak self] keys, hostSeconds in
                let app = NSWorkspace.shared.frontmostApplication
                // What is pressed in Kadraj, or in another app than that of the recorded window, is not in the picture.
                guard app != .current, owner == nil || app?.processIdentifier == owner else { return }
                self?.recordShortcut(keys, hostSeconds: hostSeconds)
            }
        }
    }

    /// Main thread.
    private func removeMonitors() {
        lock.lock()
        let tokens = monitors
        monitors = []
        lock.unlock()
        tokens.forEach { NSEvent.removeMonitor($0) }
        shortcuts?.stop()
        shortcuts = nil
    }

    /// Main thread (monitor callbacks).
    private func recordClick(_ event: NSEvent, isLocal: Bool) {
        // Every Kadraj window (control pill, camera bubble, menu bar item, main window) is excluded from the
        // capture, so a click on one would show up as a ripple over unrelated content and attract an auto-zoom
        // (e.g. the final click on "Durdur").
        if isLocal, event.window != nil {
            return
        }
        // On macOS 26 the menu bar icon is in a window of the Control Center: a click on it looks like one in
        // another app.
        let mouse = NSEvent.mouseLocation
        if NSApp.windows.contains(where: {
            $0.className.hasSuffix("StatusBarWindow") && $0.frame.insetBy(dx: -1, dy: -1).contains(mouse)
        }) {
            return
        }

        let location: CGPoint
        if let cgLocation = event.cgEvent?.location {
            location = cgLocation
        } else {
            // Cocoa global coordinates (bottom-left origin) -> CG global (top-left origin of the primary screen).
            let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
            location = CGPoint(x: mouse.x, y: primaryHeight - mouse.y)
        }

        let button: Int
        switch event.type {
        case .leftMouseDown:
            // Control-click is a secondary click on macOS.
            button = event.modifierFlags.contains(.control) ? 1 : 0
        case .rightMouseDown:
            button = 1
        default:
            button = 2
        }

        // NSEvent.timestamp shares CACurrentMediaTime's clock (seconds since boot) and is exact even when
        // the main thread was busy; fall back to "now" if it looks implausible.
        let now = CACurrentMediaTime()
        var timestamp = event.timestamp
        if !(timestamp > 0) || abs(now - timestamp) > 1 { timestamp = now }
        recordClick(at: location, hostSeconds: timestamp, button: button)
    }

    /// `location`: global top-left points.
    func recordClick(at location: CGPoint, hostSeconds: Double, button: Int) {
        lock.lock()
        defer { lock.unlock() }
        guard let t = sourceTime(ofHostSeconds: hostSeconds) else { return }
        add(RawEvent(t: t, location: location, button: button))
    }

    // MARK: - Shortcuts

    /// `keys`: what is written on the caps, see ShortcutListener.
    func recordShortcut(_ keys: [String], hostSeconds: Double) {
        lock.lock()
        defer { lock.unlock() }
        guard let t = sourceTime(ofHostSeconds: hostSeconds) else { return }
        self.keys.append(ShortcutEvent(t: Self.rounded(t, 10_000), keys: keys))
    }

    /// The process a window belongs to.
    private static func owner(of windowID: CGWindowID) -> pid_t? {
        let list = CGWindowListCopyWindowInfo(.optionIncludingWindow, windowID) as? [[CFString: Any]]
        return list?.first?[kCGWindowOwnerPID] as? pid_t
    }

    // MARK: - Positions (call with `lock` held)

    private func add(_ event: RawEvent) {
        if windowID == nil {
            place(event, in: captureRect)
        } else {
            waiting.append(event)
        }
    }

    /// The window is at `rect` now: places everything that happened since the last look, assuming the window
    /// moved evenly in between.
    private func placeWaiting(windowAt rect: CGRect, time: Double) {
        let old = window ?? (time: time, rect: rect)
        for event in waiting {
            let progress = time > old.time ? min(max((event.t - old.time) / (time - old.time), 0), 1) : 1
            place(event, in: Self.mix(old.rect, rect, progress))
        }
        waiting.removeAll(keepingCapacity: true)
        window = (time: time, rect: rect)
    }

    private func place(_ event: RawEvent, in rect: CGRect) {
        let point = normalized(event.location, in: rect)
        let t = Self.rounded(event.t, 10_000)
        let x = Self.rounded(point.x, 100_000), y = Self.rounded(point.y, 100_000)
        guard let button = event.button else {
            cursor.append(CursorSample(t: t, x: x, y: y))
            return
        }
        // A click outside (another display, another window) isn't in the video; stored, it would cause a zoom.
        guard (0...1).contains(x), (0...1).contains(y) else { return }
        clicks.append(ClickEvent(t: t, x: x, y: y, button: button))
    }

    /// Global top-left points -> frame-normalized (0...1 inside, may exceed outside). `rect`: the captured area.
    private func normalized(_ point: CGPoint, in rect: CGRect) -> CGPoint {
        let x = (point.x - rect.minX) / max(rect.width, 1)
        let y = (point.y - rect.minY) / max(rect.height, 1)
        // ScreenCaptureKit scales a resized window into the frame and keeps its aspect ratio. With the old aspect
        // ratio it still fills the frame; with another one part of the frame stays empty, and only the system
        // knows which part. Where it doesn't say, no cursor (far outside) is better than one in the wrong place.
        if abs(rect.width * captureRect.height - rect.height * captureRect.width)
            <= 0.005 * rect.width * captureRect.height {
            return CGPoint(x: x, y: y)
        }
        guard let contentRect else { return CGPoint(x: -1, y: -1) }
        return CGPoint(x: contentRect.minX + x * contentRect.width, y: contentRect.minY + y * contentRect.height)
    }

    private static func mix(_ a: CGRect, _ b: CGRect, _ u: Double) -> CGRect {
        CGRect(x: a.minX + (b.minX - a.minX) * u, y: a.minY + (b.minY - a.minY) * u,
               width: a.width + (b.width - a.width) * u, height: a.height + (b.height - a.height) * u)
    }

    // MARK: - Helpers

    /// Keeps events.json compact: 0.1 ms for times, 1e-5 for positions (sub-pixel even on 6K).
    private static func rounded(_ value: Double, _ scale: Double) -> Double {
        (value * scale).rounded() / scale
    }

    private static func rounded(_ value: CGFloat, _ scale: Double) -> Double {
        rounded(Double(value), scale)
    }

    private func onMain(_ work: @escaping () -> Void) {
        if Thread.isMainThread {
            work()
        } else {
            DispatchQueue.main.async(execute: work)
        }
    }
}

extension InputTracker: @unchecked Sendable {}
