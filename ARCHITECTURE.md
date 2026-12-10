# Kadraj — architecture & implementation contract

Kadraj is a free, native macOS (14+) screen recorder + editor in the spirit of tools like Screen Studio:
record a display or window (+ system audio), webcam and microphone at the same time, then edit
(cut, trim, speed, auto/manual zooms that follow the cursor, smoothed cursor, click ripples,
backgrounds, padding, rounded corners, shadow, camera bubble, aspect ratios) and export MP4/GIF.
UI language: **Turkish**. Everything is original — no third-party branding or assets.

## Build environment (important)
- No Xcode. Only Command Line Tools: `swift build` (Swift 6.3 toolchain, **Swift 5 language mode** via tools-version 5.10).
- Target macOS 14. Guard newer APIs with `if #available(macOS 15, *)`. Host machine is macOS 26 on Apple Silicon.
- Single executable target `Sources/Kadraj`. Frameworks: SwiftUI, AppKit, AVFoundation, ScreenCaptureKit, CoreImage, Metal, Carbon.
- `build.sh` wraps the binary into `build/Kadraj.app` (Info.plist with camera/mic usage strings), ad-hoc signed.

## Shared contracts (DO NOT change signatures)
- `Models/Project.swift` — Project and all settings, `TimeMap` (output <-> source time). Already implemented.
- `Models/RecordingEvents.swift` — cursor samples + clicks. Already implemented.
- `Models/ProjectStore.swift` — library on disk (`~/Movies/Kadraj/<uuid>.kadraj/`). Already implemented.
- Every other file exists as a compiling stub whose public API is the contract. Implement the bodies.
  You may ADD private helpers / new private types inside files you own. If you must add a non-private
  type, prefix it with your module name to avoid collisions (e.g. `RecHelper...`, `RenderHelper...`).
  Never edit files you don't own.

## Time & coordinates
- **Source time**: seconds since recording began; shared by screen.mov, camera.mov and events.json.
  All recorders get the same host-clock start time (`CMClockGetTime(CMClockGetHostTimeClock())`, which equals
  `CACurrentMediaTime()` in seconds). Writers call `startSession(atSourceTime: startHostTime)` and drop earlier samples,
  so file time 0 == source time 0. Stop uses one shared stop host time for `endSession(atSourceTime:)`.
- **Output time**: time in the edited video (after cuts/speed). `TimeMap` converts. Zoom segments and events use SOURCE time.
  The timeline UI displays OUTPUT time.
- Event/zoom positions: normalized to the captured area, origin **top-left**. Core Image is **bottom-left** — convert (y' = 1 - y).
- `ScreenCaptureGeometry.captureRect`: global CG points, top-left origin (same space as `CGEvent.location` / `CGDisplayBounds`).

## Files on disk per project
`project.json`, `events.json`, `screen.mov` (HEVC video + optional system audio AAC), `camera.mov` (optional H.264 webcam video and/or AAC mic audio), `thumbnail.jpg`.

## Rendering pipeline
`CompositionBuilder.build` -> AVMutableComposition (fixed track IDs: screen 1, camera 2, system audio 3, mic 4;
each clip's source range inserted for all tracks, then `scaleTimeRange` for speed) + AVMutableVideoComposition with
`customVideoCompositorClass = KadrajCompositor.self` and one `KadrajInstruction` spanning the whole duration.
The compositor maps composition time -> source time (`renderer.context.timeMap`) and calls `FrameRenderer.render`.
The same path is used for the editor preview (AVPlayer) and export (AVAssetExportSession / AVAssetImageGenerator).

Frame composition order: background (+ blur) -> screen shadow -> screen (aspect-fit in padded area, rounded corners)
-> cursor + click ripples (drawn in screen space) -> **zoom** (scale whole scene around focus, viewport clamped inside canvas)
-> camera bubble (not zoomed) . Static layers (background, shadow) are cached per RenderContext.
Sizes in settings use "ref px" (pixels at canvas short side 1080) — multiply by `layout.unit`.
Cursor drawn height = 22 pt * (screenRect.width / events.captureWidth) * cursorStyle.size.

## Recording flow
RecorderView (options) -> hides Kadraj's normal windows -> `RecordingCoordinator.start(options)`:
prepare ScreenRecorder + CameraRecorder (streams start, nothing written) -> countdown overlay -> take host time T0
-> `begin(at: T0)` on both + `InputTracker.begin(atHostSeconds:)` -> overlays (camera bubble, control pill) + menu bar
status. Stop (pill, menu bar, or ⌥⌘R): shared stop time -> finish writers -> events -> `AutoZoom.generate` ->
`Project(...)` -> thumbnail -> `ProjectStore.shared.save` -> `onProjectCreated` opens the editor window.
Kadraj's own windows are excluded from the capture (SCContentFilter excludingApplications: self).

## Dev tools (headless testing without permissions)
`Kadraj --make-sample <dir>`, `--frame <dir> <t> <out.png>`, `--render <dir> <out.mp4>` (see App/DevTools.swift).
