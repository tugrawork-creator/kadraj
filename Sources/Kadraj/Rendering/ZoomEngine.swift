import Foundation
import CoreGraphics

struct ZoomState: Equatable {
    /// 1 = full view
    var scale: Double
    /// Point to center on, normalized screen coords (TOP-LEFT origin)
    var center: CGPoint
}

/// Precomputes the camera (zoom) path from zoom segments with eased transitions.
/// OWNER: rendering agent.
final class ZoomTimeline {
    private static let tableRate: Double = 60
    private static let maxTableSamples = 600_000
    /// Focus spring (rad/s), applied forward and backward over each zoomed stretch (zero phase): smooths
    /// dead-zone pushes and jumps between segments without lagging behind the cursor.
    private static let focusOmega: Double = 6
    /// The dead zone is the middle `deadZoneFraction` of the zoomed viewport.
    private static let deadZoneFraction: Double = 0.5
    private static let zoomedEpsilon: Double = 1e-6

    private struct Segment {
        var start: Double
        var end: Double
        var scale: Double
        var manual: CGPoint?
    }

    private let duration: Double
    private let rate: Double
    private let scales: [Double]
    private let centers: [CGPoint]

    convenience init(zooms: [ZoomSegment], settings: ZoomSettings, cursor: CursorTimeline, duration: Double) {
        self.init(zooms: zooms, settings: settings, cursor: cursor, duration: duration,
                  viewportExtent: CGSize(width: 1, height: 1))
    }

    /// `viewportExtent`: size of the unzoomed viewport (the output canvas) in normalized screen units, i.e.
    /// canvas size / on-canvas screen size. Used to size the dead zone exactly like the visible viewport.
    init(zooms: [ZoomSegment], settings: ZoomSettings, cursor: CursorTimeline, duration: Double, viewportExtent: CGSize) {
        let span = duration.isFinite ? max(0, duration) : 0
        self.duration = span
        let transition = settings.transitionDuration.isFinite ? min(max(settings.transitionDuration, 0.05), 5) : 0.8
        let extentX = viewportExtent.width.isFinite ? min(max(Double(viewportExtent.width), 1), 50) : 1
        let extentY = viewportExtent.height.isFinite ? min(max(Double(viewportExtent.height), 1), 50) : 1

        let segments: [Segment] = zooms.compactMap { z in
            guard z.start.isFinite, z.end.isFinite, z.scale.isFinite, z.end > z.start else { return nil }
            var manual: CGPoint?
            if case let .manual(x, y) = z.focus, x.isFinite, y.isFinite {
                manual = CGPoint(x: min(max(x, 0), 1), y: min(max(y, 0), 1))
            }
            return Segment(start: z.start, end: z.end, scale: min(max(z.scale, 1), 10), manual: manual)
        }.sorted { $0.start < $1.start }

        // Limited before the conversion: a damaged project can hold any duration.
        let count = Int(min(Double(Self.maxTableSamples), max(2, (span * Self.tableRate).rounded(.up) + 1)))
        let rate = span > 1e-3 ? Double(count - 1) / span : Self.tableRate
        self.rate = rate
        let dt = 1 / rate

        // Unzoomed: the center is invisible (viewport == canvas); keep it on the cursor.
        var centers = (0..<count).map { Self.clamp01(cursor.smoothedPosition(at: Double($0) * dt)) }
        var scales = [Double](repeating: 1, count: count)

        if !segments.isEmpty {
            // 1) Scale = max over the overlapping segments; remember the dominant one.
            var dominant = [Int](repeating: -1, count: count)
            var first = 0   // first segment that may still be active (segments sorted by start)
            for i in 0..<count {
                let t = Double(i) * dt
                while first < segments.count && segments[first].end <= t { first += 1 }
                var scale = 1.0
                var k = first
                while k < segments.count && segments[k].start < t {
                    let seg = segments[k]
                    if t < seg.end {
                        let w = Self.weight(t: t, start: seg.start, end: seg.end, transition: transition)
                        let s = 1 + (seg.scale - 1) * w
                        if s > scale + 1e-12 {
                            scale = s
                            dominant[i] = k
                        }
                    }
                    k += 1
                }
                scales[i] = scale
            }

            // 2) Each zoomed stretch: dead-zone anchor path, then zero-phase spring smoothing.
            var i = 0
            while i < count {
                guard scales[i] > 1 + Self.zoomedEpsilon, dominant[i] >= 0 else { i += 1; continue }
                var j = i
                while j < count && scales[j] > 1 + Self.zoomedEpsilon && dominant[j] >= 0 { j += 1 }

                var anchors: [CGPoint] = []
                anchors.reserveCapacity(j - i)
                var anchor: CGPoint?
                for n in i..<j {
                    let seg = segments[dominant[n]]
                    if let manual = seg.manual {
                        anchor = manual
                        anchors.append(manual)
                        continue
                    }
                    // While zooming in, aim at where the cursor will be once fully zoomed in.
                    let t = Double(n) * dt
                    let rampEnd = min(seg.start + transition, (seg.start + seg.end) / 2)
                    let target = Self.clamp01(cursor.smoothedPosition(at: max(t, rampEnd)))
                    if var a = anchor {
                        // Move only when the target leaves the middle part of the (fully) zoomed viewport.
                        let halfX = Self.deadZoneFraction * 0.5 * extentX / seg.scale
                        let halfY = Self.deadZoneFraction * 0.5 * extentY / seg.scale
                        a.x = Self.push(a.x, toward: target.x, half: halfX)
                        a.y = Self.push(a.y, toward: target.y, half: halfY)
                        anchor = Self.clamp01(a)
                    } else {
                        anchor = target
                    }
                    anchors.append(anchor ?? target)
                }

                let smoothed = Self.zeroPhaseSpring(anchors, omega: Self.focusOmega, dt: dt)
                for n in i..<j { centers[n] = Self.clamp01(smoothed[n - i]) }
                i = j
            }
        }
        self.scales = scales
        self.centers = centers
    }

    /// sourceTime in SOURCE seconds. Fast + thread-safe.
    func state(at sourceTime: Double) -> ZoomState {
        let t = sourceTime.isFinite ? min(max(sourceTime, 0), duration) : 0
        let f = t * rate
        let i0 = min(Int(f), scales.count - 1)
        let i1 = min(i0 + 1, scales.count - 1)
        let u = f - Double(i0)
        let s = scales[i0] + (scales[i1] - scales[i0]) * u
        let a = centers[i0], b = centers[i1]
        let c = CGPoint(x: a.x + (b.x - a.x) * CGFloat(u), y: a.y + (b.y - a.y) * CGFloat(u))
        return ZoomState(scale: max(1, s), center: c)
    }

    // MARK: - Helpers

    /// Eased ramp-in over `transition` from `start`, ramp-out ending at `end`; short segments peak below 1.
    private static func weight(t: Double, start: Double, end: Double, transition: Double) -> Double {
        let rampIn = (t - start) / transition
        let rampOut = (end - t) / transition
        let x = min(max(min(rampIn, rampOut), 0), 1)
        // smootherstep: zero velocity and acceleration at both ends
        return x * x * x * (x * (x * 6 - 15) + 10)
    }

    private static func push(_ anchor: CGFloat, toward p: CGFloat, half: Double) -> CGFloat {
        let h = CGFloat(half)
        if p > anchor + h { return p - h }
        if p < anchor - h { return p + h }
        return anchor
    }

    /// Critically damped spring run forward, then backward over the result (no phase lag).
    private static func zeroPhaseSpring(_ points: [CGPoint], omega: Double, dt: Double) -> [CGPoint] {
        guard points.count > 2 else { return points }
        let decay = exp(-omega * dt)
        func pass(_ input: [CGPoint]) -> [CGPoint] {
            var output = input
            var x = Double(input[0].x), y = Double(input[0].y)
            var vx = 0.0, vy = 0.0
            for n in input.indices {
                let gx = Double(input[n].x), gy = Double(input[n].y)
                let ex = x - gx, ey = y - gy
                let ax = vx + omega * ex, ay = vy + omega * ey
                x = gx + (ex + ax * dt) * decay
                y = gy + (ey + ay * dt) * decay
                vx = (vx - omega * ax * dt) * decay
                vy = (vy - omega * ay * dt) * decay
                output[n] = CGPoint(x: x, y: y)
            }
            return output
        }
        return Array(pass(Array(pass(points).reversed())).reversed())
    }

    private static func clamp01(_ p: CGPoint) -> CGPoint {
        CGPoint(x: min(max(p.x, 0), 1), y: min(max(p.y, 0), 1))
    }
}

/// Generates zoom segments from click activity.
/// OWNER: rendering agent.
enum AutoZoom {
    /// Clicks closer together than this belong to the same cluster.
    private static let clusterGap: Double = 2.5
    private static let leadIn: Double = 0.6
    private static let holdAfter: Double = 1.8
    private static let minLength: Double = 2.0
    private static let mergeGap: Double = 1.0
    private static let ignoreFirst: Double = 0.3

    /// Clusters clicks; returns segments with isAuto = true, focus = .followCursor, scale = scale.
    static func generate(from events: RecordingEvents, duration: Double, scale: Double) -> [ZoomSegment] {
        guard duration.isFinite, duration > 0 else { return [] }
        let zoomScale = scale.isFinite ? min(max(scale, 1.1), 5) : 2
        let times = events.clicks
            .filter { $0.button == 0 && $0.t.isFinite && $0.t >= ignoreFirst && $0.t <= duration }
            // Clicks beside the recorded area (second monitor, another window) have nothing to zoom to.
            .filter { (0...1).contains($0.x) && (0...1).contains($0.y) }
            .map(\.t)
            .sorted()
        guard !times.isEmpty else { return [] }

        // 1) Cluster consecutive clicks.
        var clusters: [(first: Double, last: Double)] = []
        for t in times {
            if let last = clusters.last, t - last.last < clusterGap {
                clusters[clusters.count - 1].last = t
            } else {
                clusters.append((first: t, last: t))
            }
        }

        // 2) Cluster -> padded, clamped range with a minimum length.
        var ranges: [(start: Double, end: Double)] = []
        for c in clusters {
            var start = max(0, c.first - leadIn)
            var end = min(duration, c.last + holdAfter)
            if end - start < minLength {
                end = min(duration, start + minLength)
                if end - start < minLength { start = max(0, end - minLength) }
            }
            guard end - start >= 0.25 else { continue }
            ranges.append((start: start, end: end))
        }
        ranges.sort { $0.start < $1.start }

        // 3) Merge ranges separated by short gaps.
        var merged: [(start: Double, end: Double)] = []
        for r in ranges {
            if let last = merged.last, r.start - last.end < mergeGap {
                merged[merged.count - 1].end = max(last.end, r.end)
            } else {
                merged.append(r)
            }
        }

        return merged.map {
            ZoomSegment(start: $0.start, end: $0.end, scale: zoomScale, focus: .followCursor, isAuto: true)
        }
    }
}
