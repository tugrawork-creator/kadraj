# Kadraj — architecture

Kadraj is a free, native macOS (26+, Liquid Glass) screen recorder + editor:
record a display or window (+ system audio), webcam and microphone at the same time, then edit
(cut, trim, speed, auto/manual zooms that follow the cursor, smoothed cursor, click ripples,
backgrounds, padding, rounded corners, shadow, camera bubble, aspect ratios) and export MP4/GIF.
UI languages: **English and Turkish**, following macOS (see "Languages"). Everything is original — no third-party branding or assets.

## Build environment
- Xcode is not required. Command Line Tools are enough: `swift build` (Swift 6.3 toolchain, **Swift 5 language mode** via tools-version 5.10).
- Target macOS 26 (the UI is built on the Liquid Glass APIs: `glassEffect`, `.glassProminent`, `MeshGradient`).
  Developed on macOS 26, Apple Silicon.
- Single executable target `Sources/Kadraj`. Frameworks: SwiftUI, AppKit, AVFoundation, ScreenCaptureKit, CoreImage, Metal, Carbon.
- `build.sh` wraps the binary into `build/Kadraj.app` (Info.plist with camera/mic usage strings) and signs it with the
  hardened runtime, so that other programs cannot load code into Kadraj and use its permissions. The only exceptions
  are the camera and the microphone (`Resources/Kadraj.entitlements`).
- Signing is ad-hoc unless `KADRAJ_SIGN_IDENTITY` names a Developer ID. Ad-hoc means every rebuild is a "new app" to
  macOS privacy (TCC): Screen Recording permission has to be granted again after each `build.sh`. Finish building
  before asking for the permission.
- `scripts/release.sh <version>` builds, checks and zips a release into `dist/`. Without a Mac at hand, the GitHub
  workflow "Release" runs it. Every release that GitHub calls the latest needs `Kadraj-macos-arm64.zip`: the website
  links to that name, and the app tells its users about the version in that release's tag.

## Languages
- The texts in the source code are Turkish, and they are the keys of `Resources/en.lproj/Localizable.strings` (plural
  forms: `Localizable.stringsdict`). `build.sh` makes the Turkish table from those keys. Anyone whose macOS is in
  another language gets English.
- SwiftUI translates literals by itself (`Text("…")`, `Button("…")`). Wherever a plain `String` is built, write
  `String(localized: "…")`. A literal in a ternary next to a `String` variable counts as a plain `String` too.
- Numbers, dates and percentages go through `App/AppLanguage.swift`.
- `scripts/check_translations.py` compares the table with the texts the compiler finds; the GitHub build runs it and
  fails on a missing or unused translation. The output of the dev tools stays Turkish.
- To try a language: `build/Kadraj.app/Contents/MacOS/Kadraj -AppleLanguages '(en)'`.

## Shared models
- `Models/Project.swift` — Project and all settings, `TimeMap` (output <-> source time).
- `Models/RecordingEvents.swift` — cursor samples + clicks.
- `Models/ProjectStore.swift` — library on disk (`~/Movies/Kadraj/<uuid>.kadraj/`).
- Every other module (Recording, Rendering, Editor, Export, Library, App) depends on these; treat their
  public signatures as the contract between modules.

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

Only while recording: `recording.json` (`RecordingMarker`, locked by the app that records) and the hidden names
`.screen.mov` / `.camera.mov` (hard links, see `RecMediaWriter`).

A project.json from an older or newer Kadraj always opens: missing or unknown values get their defaults
(`Models/TolerantDecoding.swift`).

## Rendering pipeline
`CompositionBuilder.build` -> AVMutableComposition (fixed track IDs: screen 1, camera 2, system audio 3, mic 4;
each clip's source range inserted for all tracks, then `scaleTimeRange` for speed) + AVMutableVideoComposition with
`customVideoCompositorClass = KadrajCompositor.self` and one `KadrajInstruction` spanning the whole duration.
The compositor maps composition time -> source time (`renderer.context.timeMap`) and calls `FrameRenderer.render`.
The same path is used for the editor preview (AVPlayer) and export (`ExporterMovieWriter`: AVAssetReader + AVAssetWriter;
GIF: AVAssetImageGenerator).

Colors: every frame is rendered in sRGB, and both the video composition and the movie files are labelled that way
(BT.709 primaries and matrix, sRGB transfer function). The plain BT.709 label has another tone curve: players would
show the picture washed out. `AVAssetExportSession` converts back to it, one more reason not to use it.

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

Nothing that was recorded may get lost:
- The movies are written in fragments, so they can be played up to the last few seconds even if Kadraj crashes.
  `RecordingRecovery` finds such recordings (a screen.mov without project.json) and the library offers to rebuild them.
- If a writer fails or the disk fills up, recording stops and `RecordingRebuilder` saves what is there.
- Quitting waits until the recording is saved.

Alerts while recording are opened from the run loop (`RecAlert`, `RecUIAppWiring.performOnRunLoop`): a modal alert in
a task or main-queue block would stop the clock and the Stop button.
`RecUIFocus` gives the focus back to the app that was in front before Kadraj.
The camera preview of the "Yeni Kayıt" window runs only while that window can be seen and Kadraj is in front.

## Update check (App/UpdateChecker.swift)
Once a day, the tag of the latest GitHub release is compared with the app's own version; nothing else is sent or
downloaded. A newer version shows up in the menu bar menu, which opens https://kadraj.space.

## Design system (App/LiquidGlass.swift)
- One rule for every window: *content* (video canvas, thumbnails) sits on a dark `AmbientBackdrop`
  (a mesh gradient; in the editor it echoes the project's own background colours); *controls* (inspector,
  timeline, transport, toolbar buttons, cards) float above it as Liquid Glass (`glassPanel` / `glassCard` /
  `glassCapsule`). Never glass on glass: inside a glass panel use soft fills and `.borderedProminent`.
- The app is always dark (`KadrajAppearance`). `KDS` holds radii, gaps and the recording red.
- The recording HUD (countdown, control bar) lives in transparent floating panels. SwiftUI's `glassEffect`
  does not sample what is behind a window, so those use a behind-window `NSVisualEffectView` plus a rim.
- The icon (`scripts/make_icon.swift`) is drawn in code in the same language: mesh-gradient tile, a glass
  screen with viewfinder corners, a glass camera bubble with the record bead.

## Backgrounds (Rendering/Backgrounds.swift)
`GradientPreset` has a category (Mesh / Pastel / Koyu / Klasik). Mesh-style presets are a linear wash plus
soft Gaussian colour blobs in normalized coordinates, so they keep their composition in every aspect ratio.
Preset ids are stored in projects (`BackgroundStyle.gradientIndex`) — only ever append. `BackgroundStyle.grain`
adds static film grain. Inspector swatches are drawn by the same renderer (`BackgroundLibrary.swatch`).

## Undo
Every project change goes through `EditorViewModel.update(_:coalesce:_:)`. Slider / drag edits coalesce into
one undo step; one-shot actions (split, delete, add zoom, rename) pass `coalesce: false`. Edit ▸ Geri Al / Yinele
(`App/EditorCommands.swift`) drives the focused editor, and falls back to the text field's own undo while typing
or while a sheet is open.

## Dev tools (headless testing without permissions)
`Kadraj --make-sample <dir>`, `--frame <dir> <t> <out.png>`, `--render <dir> <out.mp4>`,
`--export <dir> <out> [mp4|hevc|gif] [720|1080|1440|2160] [30|60]` (the app's real exporter),
`--timeline <dir> [step]`, `--gradients <out.png> [grain]` (contact sheet of every preset),
`--selftest-editor <copy of a library project>` (split / delete / speed / trim / zoom / undo / playback / save checks),
`--snapshot-export <library project> <out.png>` — see App/DevTools.swift.
`--selftest-recording <dir>` is the exception: it records the display and a window for real, moves the pointer, clicks,
and checks the result, so it needs the Screen Recording (and, for the click, Accessibility) permission. The GitHub
build runs it too.
Launch flags for looking at windows that normally need a click: `--open-recorder`, `--open-editor` (the
newest recording), `--inspector=<background|camera|cursor|zoom|clip|audio>`, `--open-export`, `--demo-overlays`.
