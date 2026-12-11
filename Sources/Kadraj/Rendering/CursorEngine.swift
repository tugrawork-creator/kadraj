import Foundation
import CoreGraphics
import CoreImage

struct CursorState {
    /// Smoothed position, normalized screen coords (TOP-LEFT origin)
    var position: CGPoint
    /// 0 ... 1 (fades when hidden by hideWhenIdle or when outside capture area)
    var opacity: Double
    /// 1 while idle, briefly < 1 right after a click (press-down "squish")
    var pressScale: Double
    /// Active click ripples: normalized position + progress 0 ... 1
    var ripples: [(position: CGPoint, progress: Double)]
}

/// Precomputes a smoothed cursor path (spring-damped, ~120 Hz table) from raw samples.
/// OWNER: rendering agent.
final class CursorTimeline {
    // MARK: Tunables

    /// Table rate for the smoothed paths (samples per second).
    private static let tableRate: Double = 120
    /// Upper bound for table length; very long recordings get a proportionally lower rate.
    private static let maxTableSamples = 1_000_000
    /// Spring stiffness (angular frequency, rad/s) at smoothing 0 and 1.
    private static let omegaRaw: Double = 90
    private static let omegaSmooth: Double = 5
    /// Much slower spring used for camera follow (smoothedPosition); applied forward + backward.
    private static let omegaCamera: Double = 5
    /// Click animations.
    private static let rippleDuration: Double = 0.5
    private static let pressDuration: Double = 0.15
    private static let pressDepth: Double = 0.15
    /// Idle hiding.
    private static let idleFadeOut: Double = 0.3
    private static let idleFadeIn: Double = 0.18
    /// Movement below this many points between samples does not count as activity.
    private static let movementThreshold: Double = 0.75
    /// Fade distance (normalized) once the cursor leaves the captured area.
    private static let edgeFadeDistance: Double = 0.025

    // MARK: Precomputed data (immutable after init => thread-safe reads)

    private let hasCursor: Bool
    private let duration: Double
    private let rate: Double
    private let path: [CGPoint]
    private let cameraPath: [CGPoint]
    private let clickTimes: [Double]
    private let clickPoints: [CGPoint]
    private let showClicks: Bool
    private let hideWhenIdle: Bool
    private let idleDelay: Double
    /// Gaps without any movement/click that are longer than idleDelay. `idleEnds` may be +infinity.
    private let idleStarts: [Double]
    private let idleEnds: [Double]

    init(events: RecordingEvents, style: CursorStyle, duration: Double) {
        let samples = events.cursor
            .filter { $0.t.isFinite && $0.x.isFinite && $0.y.isFinite }
            .sorted { $0.t < $1.t }
        let clicks = events.clicks
            .filter { $0.t.isFinite && $0.x.isFinite && $0.y.isFinite }
            .sorted { $0.t < $1.t }

        var span = duration.isFinite ? max(0, duration) : 0
        if span <= 0, let last = samples.last { span = max(0, last.t) }
        self.duration = span

        // Limited before the conversion: a damaged project can hold any duration.
        let count = Int(min(Double(Self.maxTableSamples), max(2, (span * Self.tableRate).rounded(.up) + 1)))
        self.rate = span > 1e-3 ? Double(count - 1) / span : Self.tableRate

        self.hasCursor = !samples.isEmpty
        self.clickTimes = clicks.map(\.t)
        self.clickPoints = clicks.map { CGPoint(x: $0.x, y: $0.y) }
        self.showClicks = style.showClicks
        self.hideWhenIdle = style.hideWhenIdle
        self.idleDelay = style.idleDelay.isFinite ? max(0, style.idleDelay) : 2

        guard !samples.isEmpty else {
            let center = CGPoint(x: 0.5, y: 0.5)
            self.path = [center, center]
            self.cameraPath = [center, center]
            self.idleStarts = []
            self.idleEnds = []
            return
        }

        // 1) Uniform raw table by linear interpolation of the samples.
        var raw = [CGPoint](repeating: .zero, count: count)
        var j = 0
        let step = 1.0 / rate
        for i in 0..<count {
            let t = Double(i) * step
            while j + 1 < samples.count && samples[j + 1].t <= t { j += 1 }
            let a = samples[j]
            if t <= a.t || j + 1 >= samples.count {
                raw[i] = CGPoint(x: a.x, y: a.y)
            } else {
                let b = samples[j + 1]
                let dt = b.t - a.t
                let u = dt > 1e-9 ? (t - a.t) / dt : 1
                raw[i] = CGPoint(x: a.x + (b.x - a.x) * u, y: a.y + (b.y - a.y) * u)
            }
        }

        // 2) Critically damped springs over the table.
        let smoothing = style.smoothing.isFinite ? min(max(style.smoothing, 0), 1) : 0.6
        let omega = Self.omegaRaw * pow(Self.omegaSmooth / Self.omegaRaw, smoothing)
        self.path = Self.springFilter(raw, omega: omega, dt: step)
        // Camera path: the same spring run forward and then backward (zero phase), so the camera is smooth
        // without lagging behind the action (the whole recording is known in advance).
        let cameraOmega = min(Self.omegaCamera, omega)
        let forward = Self.springFilter(raw, omega: cameraOmega, dt: step)
        self.cameraPath = Array(Self.springFilter(forward.reversed(), omega: cameraOmega, dt: step).reversed())

        // 3) Idle gaps (movement or clicks count as activity).
        var activity: [Double] = [0]
        let w = events.captureWidth > 0 ? events.captureWidth : 1440
        let h = events.captureHeight > 0 ? events.captureHeight : 900
        for k in 1..<samples.count {
            let dx = (samples[k].x - samples[k - 1].x) * w
            let dy = (samples[k].y - samples[k - 1].y) * h
            if dx * dx + dy * dy > Self.movementThreshold * Self.movementThreshold {
                activity.append(samples[k - 1].t)
                activity.append(samples[k].t)
            }
        }
        activity.append(contentsOf: clicks.map(\.t))
        activity.sort()
        var starts: [Double] = []
        var ends: [Double] = []
        for k in 0..<activity.count {
            let a = activity[k]
            let b = k + 1 < activity.count ? activity[k + 1] : Double.infinity
            if b - a > idleDelay {
                starts.append(a)
                ends.append(b)
            }
        }
        self.idleStarts = starts
        self.idleEnds = ends
    }

    /// sourceTime in SOURCE seconds. Must be fast (called per frame) and thread-safe (read only).
    func state(at sourceTime: Double) -> CursorState {
        let t = sourceTime.isFinite ? sourceTime : 0
        let ripples = activeRipples(at: t)
        let press = pressScale(at: t)
        guard hasCursor else {
            return CursorState(position: CGPoint(x: 0.5, y: 0.5), opacity: 0, pressScale: press, ripples: ripples)
        }
        let p = sample(path, at: t)
        var opacity = 1.0
        if hideWhenIdle { opacity = idleOpacity(at: t) }
        let outside = max(0, -p.x, p.x - 1, -p.y, p.y - 1)
        if outside > 0 { opacity *= 1 - min(1, Double(outside) / Self.edgeFadeDistance) }
        return CursorState(position: p, opacity: max(0, min(1, opacity)), pressScale: press, ripples: ripples)
    }

    /// Extra-smoothed (slow, camera-like) cursor position — used by ZoomTimeline for follow-cursor focus.
    func smoothedPosition(at sourceTime: Double) -> CGPoint {
        let t = sourceTime.isFinite ? sourceTime : 0
        return sample(cameraPath, at: t)
    }

    // MARK: - Lookups

    private func sample(_ table: [CGPoint], at t: Double) -> CGPoint {
        let f = min(max(t, 0), duration) * rate
        let i0 = min(Int(f), table.count - 1)
        let i1 = min(i0 + 1, table.count - 1)
        let u = CGFloat(f - Double(i0))
        let a = table[i0], b = table[i1]
        return CGPoint(x: a.x + (b.x - a.x) * u, y: a.y + (b.y - a.y) * u)
    }

    /// Index of the first element in `values` (sorted) that is > x.
    private static func upperBound(_ values: [Double], _ x: Double) -> Int {
        var lo = 0, hi = values.count
        while lo < hi {
            let mid = (lo + hi) / 2
            if values[mid] <= x { lo = mid + 1 } else { hi = mid }
        }
        return lo
    }

    private func idleOpacity(at t: Double) -> Double {
        let k = Self.upperBound(idleStarts, t) - 1
        guard k >= 0, t < idleEnds[k] else { return 1 }
        let fadeOut = 1 - min(1, max(0, (t - (idleStarts[k] + idleDelay)) / Self.idleFadeOut))
        var fadeIn = 0.0
        if idleEnds[k].isFinite {
            fadeIn = min(1, max(0, (t - (idleEnds[k] - Self.idleFadeIn)) / Self.idleFadeIn))
        }
        return max(fadeOut, fadeIn)
    }

    private func pressScale(at t: Double) -> Double {
        var k = Self.upperBound(clickTimes, t) - 1
        var scale = 1.0
        while k >= 0 {
            let dt = t - clickTimes[k]
            if dt >= Self.pressDuration { break }
            let u = dt / Self.pressDuration
            // fast press (first 30%), softer release
            let amount = u < 0.3 ? Self.easeOut(u / 0.3) : 1 - Self.easeInOut((u - 0.3) / 0.7)
            scale = min(scale, 1 - Self.pressDepth * amount)
            k -= 1
        }
        return scale
    }

    private func activeRipples(at t: Double) -> [(position: CGPoint, progress: Double)] {
        guard showClicks, !clickTimes.isEmpty else { return [] }
        var k = Self.upperBound(clickTimes, t - Self.rippleDuration)
        var result: [(position: CGPoint, progress: Double)] = []
        while k < clickTimes.count, clickTimes[k] <= t {
            let progress = (t - clickTimes[k]) / Self.rippleDuration
            if progress >= 0 && progress < 1 {
                result.append((position: clickPoints[k], progress: progress))
            }
            k += 1
        }
        return result
    }

    // MARK: - Math

    private static func easeOut(_ u: Double) -> Double {
        let v = 1 - min(max(u, 0), 1)
        return 1 - v * v * v
    }

    private static func easeInOut(_ u: Double) -> Double {
        let x = min(max(u, 0), 1)
        return x * x * (3 - 2 * x)
    }

    /// Exact per-step solution of a critically damped spring following `input` (zero-order hold).
    private static func springFilter(_ input: [CGPoint], omega: Double, dt: Double) -> [CGPoint] {
        guard let first = input.first else { return [] }
        var out = [CGPoint](repeating: .zero, count: input.count)
        var x = Double(first.x), y = Double(first.y)
        var vx = 0.0, vy = 0.0
        let decay = exp(-omega * dt)
        for i in 0..<input.count {
            let gx = Double(input[i].x), gy = Double(input[i].y)
            let ex = x - gx, ey = y - gy
            let ax = vx + omega * ex, ay = vy + omega * ey
            x = gx + (ex + ax * dt) * decay
            y = gy + (ey + ay * dt) * decay
            vx = (vx - omega * ax * dt) * decay
            vy = (vy - omega * ay * dt) * decay
            out[i] = CGPoint(x: x, y: y)
        }
        return out
    }

    // MARK: - Cursor artwork

    private static let imageCacheLock = NSLock()
    private static var imageCache: [Int: (image: CIImage, hotspot: CGPoint)] = [:]

    /// A crisp macOS-like arrow cursor (white fill, black outline, soft shadow) rendered at `height` pixels tall.
    /// Image origin (0,0) is bottom-left as usual in CI; `hotspot` is the tip location in image pixels.
    static func cursorImage(height: CGFloat) -> (image: CIImage, hotspot: CGPoint) {
        let h = height.isFinite ? min(max(height, 4), 1024) : 32
        let key = Int((h * 4).rounded())
        imageCacheLock.lock()
        defer { imageCacheLock.unlock() }
        if let cached = imageCache[key] { return cached }
        let made = drawArrow(height: CGFloat(key) / 4)
        if imageCache.count > 96 { imageCache.removeAll() }
        imageCache[key] = made
        return made
    }

    /// Arrow outline in units of the arrow height, TOP-LEFT origin, tip at (0, 0).
    private static let arrowShape: [CGPoint] = [
        CGPoint(x: 0.000, y: 0.000),   // tip
        CGPoint(x: 0.000, y: 0.795),   // bottom of the left edge
        CGPoint(x: 0.198, y: 0.618),   // notch (left side of the tail)
        CGPoint(x: 0.322, y: 0.905),   // tail, outer left
        CGPoint(x: 0.452, y: 0.850),   // tail, outer right
        CGPoint(x: 0.330, y: 0.572),   // notch (right side of the tail)
        CGPoint(x: 0.585, y: 0.572),   // right wing tip
    ]

    private static func drawArrow(height h: CGFloat) -> (image: CIImage, hotspot: CGPoint) {
        let line = max(1.5, h / 15)
        let shadowBlur = max(1.5, h * 0.09)
        let shadowDrop = max(0.75, h * 0.035)
        let pad = ceil(line + shadowBlur * 1.6 + shadowDrop)
        let width = Int(ceil(h * 0.62 + pad * 2))
        let imgHeight = Int(ceil(h * 0.93 + pad * 2))
        let fallback = (image: CIImage.empty(), hotspot: CGPoint.zero)
        guard let ctx = CGContext(data: nil, width: width, height: imgHeight, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: RenderContext.sRGB,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return fallback }
        ctx.setShouldAntialias(true)
        ctx.interpolationQuality = .high
        // Work in a top-left coordinate space.
        ctx.translateBy(x: 0, y: CGFloat(imgHeight))
        ctx.scaleBy(x: 1, y: -1)

        let path = CGMutablePath()
        for (i, p) in arrowShape.enumerated() {
            let q = CGPoint(x: pad + p.x * h, y: pad + p.y * h)
            if i == 0 { path.move(to: q) } else { path.addLine(to: q) }
        }
        path.closeSubpath()

        // Soft drop shadow (offset is in base space: negative y = down).
        ctx.saveGState()
        ctx.setShadow(offset: CGSize(width: 0, height: -shadowDrop), blur: shadowBlur,
                      color: CGColor(srgbRed: 0, green: 0, blue: 0, alpha: 0.38))
        ctx.addPath(path)
        ctx.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))
        ctx.fillPath()
        ctx.restoreGState()

        // Dark outline.
        ctx.addPath(path)
        ctx.setLineJoin(.round)
        ctx.setLineCap(.round)
        ctx.setLineWidth(line)
        ctx.setStrokeColor(CGColor(srgbRed: 0.07, green: 0.07, blue: 0.09, alpha: 1))
        ctx.strokePath()

        guard let cg = ctx.makeImage() else { return fallback }
        let hotspot = CGPoint(x: pad, y: CGFloat(imgHeight) - pad)
        return (image: CIImage(cgImage: cg), hotspot: hotspot)
    }
}
