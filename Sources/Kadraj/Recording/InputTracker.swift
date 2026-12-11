import Foundation
import AppKit
import CoreGraphics
import QuartzCore

/// Samples the cursor at 60 Hz and records mouse clicks (global + local NSEvent monitors,
/// no Accessibility permission needed for mouse events).
/// OWNER: recording-backend agent.
final class InputTracker {
    private let captureRect: CGRect
    private let lock = NSLock()
    private let sampleQueue = DispatchQueue(label: "Kadraj.InputTracker", qos: .userInteractive)

    // Guarded by `lock`.
    private var hostStart: Double = 0
    private var isRunning = false
    private var isFinished = false
    private var cursor: [CursorSample] = []
    private var clicks: [ClickEvent] = []
    private var timer: DispatchSourceTimer?
    /// NSEvent monitor tokens; installed and removed on the main thread only.
    private var monitors: [Any] = []

    /// captureRect: global points, TOP-LEFT origin (see ScreenCaptureGeometry.captureRect)
    init(captureRect: CGRect) {
        self.captureRect = captureRect.standardized
    }

    deinit {
        timer?.cancel()
        let tokens = monitors
        if !tokens.isEmpty {
            DispatchQueue.main.async {
                tokens.forEach { NSEvent.removeMonitor($0) }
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

    /// Stop and return everything (times in source seconds, positions normalized top-left).
    func finish() -> RecordingEvents {
        lock.lock()
        isRunning = false
        isFinished = true
        let timer = self.timer
        self.timer = nil
        var cursor = self.cursor
        var clicks = self.clicks
        lock.unlock()

        timer?.cancel()
        onMain { [weak self] in self?.removeMonitors() }

        cursor.sort { $0.t < $1.t }
        clicks.sort { $0.t < $1.t }
        return RecordingEvents(captureWidth: Double(captureRect.width), captureHeight: Double(captureRect.height),
                               cursor: cursor, clicks: clicks)
    }

    // MARK: - Cursor

    /// Runs on `sampleQueue` at ~60 Hz.
    private func sampleCursor() {
        // CGEvent(source: nil) carries the current pointer position in global top-left points;
        // reading it needs no permission.
        guard let location = CGEvent(source: nil)?.location else { return }
        let now = CACurrentMediaTime()
        lock.lock()
        defer { lock.unlock() }
        guard isRunning else { return }
        let t = now - hostStart
        guard t >= 0 else { return }
        if let last = cursor.last, t <= last.t { return }
        let point = normalized(location)
        cursor.append(CursorSample(t: Self.rounded(t, 10_000), x: Self.rounded(point.x, 100_000),
                                   y: Self.rounded(point.y, 100_000)))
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
    }

    /// Main thread.
    private func removeMonitors() {
        lock.lock()
        let tokens = monitors
        monitors = []
        lock.unlock()
        tokens.forEach { NSEvent.removeMonitor($0) }
    }

    /// Main thread (monitor callbacks).
    private func recordClick(_ event: NSEvent, isLocal: Bool) {
        // Every Kadraj window (control pill, camera bubble, menu bar item, main window) is excluded from the
        // capture, so a click on one would show up as a ripple over unrelated content and attract an auto-zoom
        // (e.g. the final click on "Durdur").
        if isLocal, event.window != nil {
            return
        }

        let location: CGPoint
        if let cgLocation = event.cgEvent?.location {
            location = cgLocation
        } else {
            // Cocoa global coordinates (bottom-left origin) -> CG global (top-left origin of the primary screen).
            let mouse = NSEvent.mouseLocation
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

        lock.lock()
        defer { lock.unlock() }
        guard isRunning else { return }
        let t = timestamp - hostStart
        guard t >= 0 else { return }
        let point = normalized(location)
        clicks.append(ClickEvent(t: Self.rounded(t, 10_000), x: Self.rounded(point.x, 100_000),
                                 y: Self.rounded(point.y, 100_000), button: button))
    }

    // MARK: - Helpers

    /// Global top-left points -> capture-area-normalized (0...1 inside, may exceed outside).
    private func normalized(_ point: CGPoint) -> CGPoint {
        let width = max(captureRect.width, 1)
        let height = max(captureRect.height, 1)
        return CGPoint(x: (point.x - captureRect.minX) / width, y: (point.y - captureRect.minY) / height)
    }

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
