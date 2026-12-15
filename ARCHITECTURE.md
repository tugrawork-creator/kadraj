# Kadraj — architecture

Kadraj is a free, native screen recorder + editor for macOS (26+, Liquid Glass) and Windows:
record a display or window (+ system audio), webcam and microphone at the same time, then edit
(cut, trim, crop, speed, idle parts, masks, auto/manual zooms that follow the cursor, smoothed cursor, click ripples,
pressed shortcuts, backgrounds, padding, rounded corners, shadow, layouts for screen and camera, aspect ratios, cutting
by the text of what is said, subtitles) and export MP4/GIF.
UI languages: **English and Turkish**, following the system (see "Languages"). Everything is original — no third-party branding or assets.

The two apps share their project files, their rules and the English texts, but no code. This file describes the Mac app
(`Sources/`) and what both have in common; [windows/ARCHITECTURE.md](windows/ARCHITECTURE.md) describes the Windows app.
A feature belongs into both: whoever changes a rule or a constant here changes it there, too.

## Build environment
- Xcode is not required. Command Line Tools are enough: `swift build` (Swift 6.3 toolchain, **Swift 5 language mode** via tools-version 5.10).
- Target macOS 26 (the UI is built on the Liquid Glass APIs: `glassEffect`, `.glassProminent`, `MeshGradient`).
  Developed on macOS 26, Apple Silicon.
- Single executable target `Sources/Kadraj`. Frameworks: SwiftUI, AppKit, AVFoundation, ScreenCaptureKit, CoreImage, Metal, Carbon, Speech.
- `build.sh` wraps the binary into `build/Kadraj.app` (Info.plist with camera/mic usage strings) and signs it with the
  hardened runtime, so that other programs cannot load code into Kadraj and use its permissions. The only exceptions
  are the camera and the microphone (`Resources/Kadraj.entitlements`).
- Signing is ad-hoc unless `KADRAJ_SIGN_IDENTITY` names a Developer ID. Ad-hoc means every rebuild is a "new app" to
  macOS privacy (TCC): Screen Recording permission has to be granted again after each `build.sh`. Finish building
  before asking for the permission.
- `scripts/release.sh <version>` builds, checks and zips a release into `dist/`. `release.yml` runs it on GitHub. With
  the certificate and the key of an Apple developer account in the repository's secrets (their names are at the top of
  the file) it signs the app with the Developer ID and lets Apple notarise it. People then open Kadraj without a
  warning, and the permissions stay when they update. Without the secrets the app is signed ad-hoc.

## GitHub workflows
- **Build** (Mac) and **Windows** build the apps and let them test themselves: real recordings, the editor, the export,
  the interface. Their artifacts hold the apps and pictures of every window.
- **Compatibility** lets each app open what the other has made and compares the pictures, and what both make of 400
  made-up texts.
- **Release**, started by hand, makes the zips of both apps. Both have the same version (`Resources/Info.plist`,
  `windows/src/App/AssemblyInfo.cs`). Tagging and publishing are done by hand.
- Every release that GitHub calls the latest needs `Kadraj-macos-arm64.zip` and `Kadraj-windows-x64.zip`: the website
  links to these names, and the apps tell their users about the version in that release's tag. A push to `main`
  publishes the website, so the release comes first.
- **Site** checks that `site/` is what `scripts/build_site.py` makes of `site-src/`, and that no page is broken, thin or
  impossible to reach.

## The website
Vercel serves `site/` as it is. The two home pages are written by hand; all other pages come from the texts in
`site-src/pages`, see [site-src/README.md](site-src/README.md). With every release set `RELEASED` in
`scripts/build_site.py` to the day of the release and run the script: it puts the version from `Resources/Info.plist` into
the footer of the home pages, beside the download buttons and into the structured data. Sentences that name a version and
the sizes of the two downloads are written by hand, and no check looks at them.
`grep -rnwE "2\.1|[02][.,][68] MB" site-src/pages site/index.html site/en/index.html scripts/build_site.py` finds them.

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
- `Models/RecordingEvents.swift` — cursor samples, clicks, pressed shortcuts.
- `Models/Transcript.swift` — what is said, word by word; `SpokenText.swift` — the same as a text to edit by;
  `Subtitles.swift`, `CueMaker.swift` — what is shown of it, and when; `Fillers.swift`, `WordHabits.swift`,
  `Letters.swift` — what one has to know about languages.
- `Models/SavedStyle.swift` — saved looks: everything of a project that does not depend on the recording.
- `Models/ProjectStore.swift` — library on disk (`~/Movies/Kadraj/<uuid>.kadraj/`).
- Every other module (Recording, Rendering, Editor, Export, Library, App) depends on these; treat their
  public signatures as the contract between modules.

## Time & coordinates
- **Source time**: seconds since recording began; shared by screen.mov, camera.mov and events.json.
  All recorders get the same host-clock start time (`CMClockGetTime(CMClockGetHostTimeClock())`, which equals
  `CACurrentMediaTime()` in seconds). Writers call `startSession(atSourceTime: startHostTime)` and drop earlier samples,
  so file time 0 == source time 0. Stop uses one shared stop host time for `endSession(atSourceTime:)`.
- **Output time**: time in the edited video (after cuts/speed). `TimeMap` converts. Zooms, masks, layouts and events use
  SOURCE time.
  The timeline UI displays OUTPUT time.
- **Pauses** are not in the files at all: `RecPauses` takes them out of every time before anything is written, so source
  time runs on without them.
- Event/zoom/mask positions: normalized to the captured area, origin **top-left**. Core Image is **bottom-left** — convert (y' = 1 - y).
  They keep these places when the recording is cropped; only the renderer maps them (`RenderContext.shownArea`).
- `ScreenCaptureGeometry.captureRect`: global CG points, top-left origin (same space as `CGEvent.location` / `CGDisplayBounds`).

## Files on disk per project
`project.json`, `events.json`, `screen.mov` (HEVC video + optional system audio AAC), `camera.mov` (optional H.264 webcam
video and/or AAC mic audio), `thumbnail.jpg`, and `transcript.json` once the speech has been written down.

Only while recording: `recording.json` (`RecordingMarker`, locked by the app that records) and the hidden names
`.screen.mov` / `.camera.mov` (hard links, see `RecMediaWriter`).

A recording of the camera alone (since 2.3) has the same files: the film of the camera is `screen.mov` (`screen.kind`
"camera", H.264, scale 1, no system audio) and the microphone alone is `camera.mov` (`hasVideo` false). So everything that
works on a recording works on it, and older versions open it. Its events.json holds only the size of the pictures. What
needs a pointer or a second picture is left out of the editor (`ScreenSource.isAlone`).

A video that Kadraj has not recorded (since 2.4) becomes a recording, too. The film stays as it is, under the name
`film.mp4`, `film.mov` or `film.mkv` (`screen.kind` "film", scale 1, no system audio), and the file that was opened is
only read. If it has sound, `camera.file` names the same film again (`hasVideo` false): so its sound counts as that of a
microphone, can be written down and cut by its pauses. `pixelWidth` and `pixelHeight` are those of the upright picture with
square pixels. How such a film is read is told under "Videos from elsewhere".

A project.json from an older or newer Kadraj always opens: missing or unknown values get their defaults
(`Models/TolerantDecoding.swift`). So do those from Windows: a project folder can be copied from one to the other. New
keys are added without raising `formatVersion` as long as an older version can do without them. Since 2.0: `crop`
(fractions of the recording, missing = all of it), `masks`, `keyStyle`, and `keys` in events.json. Since 2.1: `layouts`
(parts of the video with a layout of their own), and in `cameraStyle` `layout`, `side`, `share`, `place`, `transition`.
Older versions show a bubble in the nearest corner instead, and no camera where `visible` is false ("only the screen").
Since 2.2: `transcript.json`, `subtitles`, `corrections`, `videoTexts` and `subtitleFile` in `export`. Older versions show no
subtitles; cuts that were made in the text are ordinary clips. Since 2.4: the background `kind` "video", with `videoBlur`.
Older versions show a gradient instead.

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
What is read is never converted: the numbers of a screen recording are sRGB, although macOS labels them BT.709. Left alone,
macOS converts them, but not everywhere: up to 2.3 an exported video was paler than its preview, except for its first
picture. So all video tracks of a composition get the labels of what comes out (`CompositionBuilder.relabel`), and nobody
has anything left to convert. The compositor takes the color space of a frame from those labels: given sRGB directly, Core
Image enlarges a picture in light instead of in numbers, and the edges of an enlarged recording came out brighter than
on Windows.

Frame composition order: background (+ blur) -> screen shadow -> screen (cropped, aspect-fit in padded area, rounded
corners) with its masks -> cursor + click ripples (drawn in screen space) -> **zoom** (scale whole scene around focus,
viewport clamped inside canvas) -> camera -> pressed shortcut -> subtitle (all three not zoomed). Static layers (background, shadow)
are cached per RenderContext; of a background that is the recording itself, only the shadow. Sizes in settings use "ref px" (pixels at canvas short side 1080) — multiply by `layout.unit`.
Cursor drawn height = 22 pt * (screenRect.width / width of the shown part in points) * cursorStyle.size.

Layouts (`Rendering/Layout.swift`, the only place that knows where things are; the editor asks it, too):
- `Arrangement`: where screen and camera lie on a canvas for one layout (`bubble`, `split` = beside each other, `camera`,
  `screen`). Beside the camera the screen keeps its shape; what it has no use for goes to the camera, which fills its
  frame.
- `LayoutTimeline`: which arrangement there is at each moment. Where parts overlap, the one that began last is seen, and of
  those that begin together the one that ends first. An edge less than a picture away from a cut counts as the cut itself,
  and what would be seen for less than a picture is left out: a gap between two parts that were to follow each other must
  not flash. A change takes `cameraStyle.transition` seconds of the video, begins at the edge of the part and is complete
  before the next one begins. At a cut and at the beginning of the video there is none.
- `Pose`: what is drawn, also halfway between two arrangements: frames, corners, shadows and the zoom are mixed. Beside a
  camera the zoom stays inside of the screen's frame, otherwise it takes the whole scene.

Masks: the area is divided into cells of min(video width, height) × (0.012 + 0.033 × strength); each cell becomes the
plain average of its pixels in linear light. *Pixelate* shows the cells, *blur* runs a cubic B-spline between them,
*cover* is a single cell. Nothing finer than a cell is left, so nothing can be restored from the video. The cells come from
a real pixel buffer: chained Core Image transforms would be merged and read the original pixels again.

Shortcuts (`Rendering/KeyOverlay.swift`): shown for 1.4 s, faded in and out; one that follows directly takes the place of
the one before without fading. They are at the bottom; where somebody has put the bubble or the subtitles there, at the
top; where that is taken, too, inside of the screen's frame or beside the subtitles. What counts is how high the longest
subtitles of the video are: a shortcut does not move because of what is being said.

Sound: where it jumps at a cut, it goes down and up again within 5 ms on either side. Otherwise one would hear a click.

## Videos from elsewhere
`FilmQueue` takes them one after the other, and `FilmImport` makes a recording of each, all at once or not at all. Being
able to decode a picture is the real test of a file, not its name. The file itself is only read. Kadraj has a film of its
own: on a Mac a clone that takes no room, or a copy, so that nothing changes in the library when the file does. On Windows
it is a copy, or for a file of a gigabyte or more on the same disk a second name of the same file (a hard link), into which
whatever a program writes over the file goes, too (see `windows/ARCHITECTURE.md`).

Both apps have to show the same of such a film, however it was made. This is the order of things:
- **Parts.** Phones and other programs cut without encoding again: a list says which parts of the file are the film, in
  which order, and where there is nothing for a while. Every track is followed part by part (`AVAssetTrack.parts`, on
  Windows `Mp4Info.PartsOf`). Where the picture has nothing, the last one stands still, before the first part the first
  one; the sound is silent.
- **Colors.** The numbers in the file are shown as they are, whatever tone curve its labels name. Most programs do that,
  and by the book a video would come out paler than it went in. What has to be known is how colors were made into numbers,
  the matrix and the range. For the matrix, what the file says counts more than what its pictures say; if nobody says
  anything, HDR is BT.2020, up to 576 lines are BT.601 and more are BT.709. For the range, 0 to 255 counts if either says
  so: a 0 is also written by programs that do not know. Neither macOS nor every Windows passes on everything that the file
  says, so Windows reads all of it itself (`Mp4Info`). macOS goes by the pictures for the range: where only the file says
  0 to 255, the decoder hands over its pictures as they are (`KadrajNumbersCompositor`), and `FilmRange` undoes what Core
  Image takes them for.
- **Speed.** A list of parts may also say that a part is shown faster or slower than it was recorded, or stands still.
  Windows cannot do that with the sound, so both apps refuse such a film, as they refuse one of more than 10,000 parts.
- **HDR**, HLG as phones record it and PQ, becomes an ordinary picture. White paper (203 nits) stays nearly white, and what
  is brighter is squeezed in above it. The formula is there twice and has to stay the same: `FilmLight`, and `FromHdr` in
  `Shaders.hlsl`. A color table would be simpler, but one with 64 steps is off by up to 10 of 255. Here such films are
  read with 10 bits (`KadrajDeepCompositor`).
- **Shape.** Turned and mirrored pictures, pixels that are not square, and lines that are not meant to be seen: `FilmView`,
  on Windows the shaders.

A Mac opens MP4 and MOV, Windows also MKV and WebM. What the system cannot decode is said by name, and a film whose sound
it cannot decode comes without sound, with a note that says so.

`scripts/film_test.py <Kadraj> <sample> <folder>` makes such films on both systems: it exports a sample, changes the boxes
of the MP4 as phones, recorders and cutting programs write them, and as somebody would who wants to do harm, opens the film
and compares pictures. Every picture of the sample carries its own number, so it finds out if one is shown too early or
too late.

## Recording flow
RecorderView (options) -> hides Kadraj's normal windows -> `RecordingCoordinator.start(options)`:
prepare ScreenRecorder + CameraRecorder (streams start, nothing written) -> countdown overlay -> take host time T0
-> `begin(at: T0)` on both + `InputTracker.begin(atHostSeconds:)` -> overlays (camera bubble, control pill) + menu bar
status. Pause and resume (pill, menu bar, or ⌥⌘P): one shared host time for both recorders and the tracker. Stop (pill,
menu bar, or ⌥⌘R): shared stop time -> finish writers -> events -> `AutoZoom.generate` ->
`Project(...)` -> thumbnail -> `ProjectStore.shared.save` -> `onProjectCreated` opens the editor window.
Kadraj's own windows are excluded from the capture (SCContentFilter excludingApplications: self).

Shortcuts are recorded only if the user switches it on (`ShortcutListener`, an event tap that can only listen; permission:
Input Monitoring). It passes on combinations with ⌘ or ⌃, ⌥ with a key that types nothing, and function keys. Letters
typed with or without ⌥ are never noted, nor anything while Kadraj is in front; when a window is recorded, only what is
pressed in its app. Cursor and clicks need no permission.

Of a game only the last seconds can be kept (`RecordingOptions.replay`). Then there is no folder and nothing is written:
- `RecMediaWriter` gets a `RecOutput.memory` instead of a file. `RecMemory` keeps the pictures compressed (VideoToolbox) and
  the sound as it comes, together at most a gigabyte or an eighth of what the Mac has. The first picture of every whole
  second is a key picture, in every film, so all films of a clip can begin at the same moment, and nothing has to be
  compressed a second time.
- `RecordingCoordinator.mark()` (⌥⌘M) makes a clip of it while the recording goes on. `ClipMaker` writes a folder like that of
  any other recording, under the name of an unfinished one, and gives it its real name when everything is there.
- `stop()` has nothing to save then. It waits for the clip that is on its way.

Nothing that was recorded may get lost:
- The movies are written in fragments, so they can be played up to the last few seconds even if Kadraj crashes.
  `RecordingRecovery` finds such recordings (a screen.mov without project.json) and the library offers to rebuild them.
- If a writer fails or the disk fills up, recording stops and `RecordingRebuilder` saves what is there.
- Quitting waits until the recording is saved.

Alerts while recording are opened from the run loop (`RecAlert`, `RecUIAppWiring.performOnRunLoop`): a modal alert in
a task or main-queue block would stop the clock and the Stop button.
`RecUIFocus` gives the focus back to the app that was in front before Kadraj.
The camera preview of the "Yeni Kayıt" window runs only while that window can be seen and Kadraj is in front.

## What is said
Only if the user asks for it, the speech of a recording is written down word by word, into `transcript.json`. That file is
never changed by editing: which words the video has follows from its clips, and what was heard wrongly is in
`Project.corrections`, which finds its words again by time and text, also in a newer transcript. Taking a new transcript is
no undo step.

From the sound to the words (`Speech/`, the same rules on both systems):
- Only what is in the video is listened to (`Transcript.covered`). `Tape` puts these parts one after the other, with at
  most half a second of silence between two, and knows the way back.
- `Recognizer` lets one of two engines listen. **This Mac** (`AppleSpeech.swift`): the `DictationTranscriber` of macOS,
  free and offline once the language is installed. It gets pieces of 6 to 20 seconds that end in pauses, because it makes
  fewer mistakes in short ones. It leaves out sounds like "um" and puts no punctuation into Turkish. **Wiro**
  (`WiroClient.swift`): NVIDIA's Nemotron at wiro.ai, with the user's own key; fewer mistakes, every "um", punctuation.
- `WordTimes` looks in the sound for where the words really begin and end. Between two words there is one place for a
  cut, the quietest moment of the pause, and the transcript keeps it (`from`, `to`). A pause of more than a second stands
  for itself.
- `SpokenText` cuts, restores and corrects; `Fillers` finds sounds and words that only fill a pause.

Subtitles: `CueMaker` divides the words of the video into cues, the same ones for the picture and, in lines of 42
characters, for the `.srt` file. How many characters fit into a line follows from the size of the letters, not from their
real width: the fonts of the two systems differ, the cues must not. `scripts/compat_text.py` has both apps make everything
out of the same made-up texts, and GitHub compares the result letter by letter.

Wiro costs the user's money and gets to hear the user's voice, hence these rules:
- Nothing is sent because a page is opened. The estimated cost is shown first, then somebody presses a button.
- A request that starts a job is never repeated once it may have arrived, not even by the system's own networking: each
  one has a session of its own.
- Whatever fails or is cancelled after a job has begun, the job is stopped. The files of every job are deleted at Wiro as
  soon as they are not needed any more. If the key may not do that, the interface says so.
- The key is in the keychain and goes to Wiro's API, not with a redirect and not with a download. It is in no log, no
  message and no file. An app that is signed ad-hoc is another program for the keychain after every update, so macOS asks
  once when the new version reads the key. Therefore it is read only when something is started; whether there is one can
  be seen without reading it.
- In the tests `scripts/fake_wiro.py` plays Wiro (`KADRAJ_WIRO_URL`; only with the developer's tools, only on this computer).

## Claude as the editor
`Kadraj mcp` speaks the Model Context Protocol over its input and output. Whoever connects that with Claude can say "make
a one-minute summary of my last recording", and Claude reads the recording, looks at moments of it, cuts, places the
camera, zooms, and corrects itself. Both apps can do it (`Sources/Kadraj/Claude/`, `windows/src/Claude/`), with files of the
same names, the same numbers and, letter by letter, the same answers.

- Claude knows two files, the same ones for both apps: `Resources/claude/tools.json` (the five tools and their fields) and
  `Resources/claude/instructions.txt` (how to go about it and what makes an edit good). They are what decides how good the
  edits are: try a change of them with a Claude that has never seen Kadraj.
- Kadraj itself contacts nobody and needs no account. What the tools answer, text and the pictures that were asked for, goes to
  the program that asks, and from Claude to the user's own account with Anthropic. Films and sound stay on the computer. What is
  said is only there as a text if the user had it written down before; no tool starts that, because it may cost money.
- The user's recordings are never written to. An edit becomes a **version**: a recording of its own in the library, with the
  same films, which take no room twice, and with `claude.json` beside `project.json` (`original`: what it was made from,
  `print`: of the project as Claude left it, `areas`: the masks that are Claude's, as Claude left them). As soon as the user
  changes a version or has it open, it is theirs, and the next correction goes into a new one. If they change something
  while Claude listens to the recording, the edit begins anew with that, and so it does if they do it in the moment that it
  is written: the new `project.json` is ready before the old one is looked at for the last time, and takes its place right
  after that (`Versions.change`, on Windows `Files.WriteIfStill`), and `claude.json` only follows then.
- Masks of the user always stay, also in the pictures that Claude gets, and so does one of Claude's that the user has changed.
  No tool deletes or records anything, and an export never replaces a file, not even one that appears while it runs. So
  whatever somebody writes into a recording to mislead Claude, nothing can get lost.
- Times are seconds of the recording, also for a version, because they stay the same when something is cut. Places are
  fractions of the recording.
- An edit is carried out completely or not at all. The answer names everything that is not right at once, so that one
  correction is enough.
- Others do not wait forever: listening to a long recording and exporting go on by themselves, and the same call again goes on
  waiting.
- The user connects the two ("Claude'a Bağla…", on Windows in the menu of the library, on the Mac in the menu "Kadraj"):
  for the Claude app Kadraj writes an extension (`Kadraj.mcpb`), an archive that only says where the installed Kadraj is, so
  that an update needs nothing new; for Claude Code it copies a command. Kadraj changes nothing in the settings of other
  programs.
- `scripts/claude_test.py <Kadraj> <sample> <folder>` plays Claude and compares the answers, and tries the extension.

What differs on the Mac:
- The films of a version are clones (APFS): files of their own that share their blocks on the disk. A volume that cannot
  clone gets hard links, as on Windows, and one that cannot do that, either, gets copies, if enough room is left.
- An editor that opens a version holds a shared lock (`flock`) on its `claude.json` (`VersionLock`), and the server tries
  whether it gets the lock for itself. Windows goes by the title of the editor's window.
- `McpServer.run()` is called at the beginning of `KadrajApp.init()` and never returns. Nothing in there may touch
  `NSApplication`, or a second Kadraj would be in the Dock. Only the protocol goes to the standard output: whatever the
  system prints is sent to the standard error.
- Claude starts the program in the app that is installed, so only an app in a folder "Applications" can be connected. One
  that macOS has moved to a hidden place, because it was opened where it was downloaded, is not there at its next start.
- Kadraj does not look for other running copies of itself, so a server is in nobody's way. It goes on with the old program
  when Kadraj is replaced by a new version, until Claude starts it again.

## Update check (App/UpdateChecker.swift)
Once a day, the tag of the latest GitHub release is compared with the app's own version; nothing else is sent or
downloaded for it. A newer version shows up in the menu bar menu, which opens https://kadraj.space.

## Editing
- **Idle parts** (`Editor/IdleParts.swift`): the mouse rests, nothing is clicked or pressed, nothing can be heard and the
  picture stays as it is, for 2 s or longer. The level of "nothing can be heard" comes from the recording itself (its
  quiet tenth + 12 dB). Pictures are compared every 0.5 s, small ones; a blinking caret does not count. The
  search runs when the user opens the tab; the result can be sped up or cut in one undo step.
- **Crop** (`cropFrame`, `applyCrop()` in `EditorViewModel`): a mode of the preview, in which the uncropped recording is
  shown. With the aspect ratio "Auto" it makes the shape of the picture.
- **Zooms** that were made automatically become manual ones as soon as they are changed, and survive "regenerate".
- **Layouts**: the camera page (`Editor/InspectorCamera.swift`) and dragging the bubble in the preview change the selected
  part of the video, or without one the look of all the rest (`editedLayout`, `changeLayout`). If the picture gets
  another shape, cameras at the side go above or below the screen and back (`Arrangement.follow`), whatever it was that
  changed it: aspect ratio, crop or style. A place of the bubble that does not belong to its corner is dropped: Kadraj
  2.0 for Windows knows only corners and leaves the place as it was.
- **Timeline**: the edges of zooms, layouts and masks stick to the playhead and to cuts, those of layouts to each other,
  unless ⌥ is held. Taking hold of an edge leaves the playhead where it is. While the mouse holds something, keys do
  nothing.
- **Styles**: eight are built in, the user's own are in `~/Library/Application Support/Kadraj/styles.json`. One of them can
  be the look of new recordings. They note whether their picture was wide (`isWide`), because with the aspect ratio
  "Auto" the next one may be tall.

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

The kind `video` is the recording itself (`FrameRenderer.filling`): what is shown of it fills the canvas, is blurred by
`videoBlur` ref px (10 ... 60) and keeps 0.6 of its light. That is done on a copy so small that the blur is five of its
pixels wide. What a mask hides is covered in this copy before it is blurred, and two pixels beyond its edge.

## Undo
Every project change goes through `EditorViewModel.update(_:coalesce:_:)`. Slider / drag edits coalesce into
one undo step, also if the mouse rests in between (`beginDrag`, `endDrag`); one-shot actions (split, delete, add zoom,
rename) pass `coalesce: false`. Edit ▸ Geri Al / Yinele
(`App/EditorCommands.swift`) drives the focused editor, and falls back to the text field's own undo while typing
or while a sheet is open.

## Dev tools (headless testing without permissions)
Only in an app that was built with `KADRAJ_TOOLS=1 ./build.sh`. The app that is published has none of these commands and
launch flags: whoever starts Kadraj with them would be using the permissions that the user gave to Kadraj.
`scripts/release.sh` checks that.

`Kadraj --make-sample <dir>`, `--frame <dir> <t> <out.png>`, `--render <dir> <out.mp4>`,
`--export <dir> <out> [mp4|hevc|gif] [720|1080|1440|2160] [30|60]` (the app's real exporter),
`--timeline <dir> [step]`, `--gradients <out.png> [grain]` (contact sheet of every preset),
`--selftest-editor <copy of a library project>` (split / delete / speed / trim / zoom / crop / masks / layouts / idle parts /
styles / undo / playback / save checks), `--snapshot-export <library project> <out.png>` — see App/DevTools.swift and App/SelfTests.swift.
`--face-test <dir>` (the face above the game, measured in what is drawn, and whether the camera is found in a film) and
`--replay-test <dir>` (the last seconds in memory, and clips of them, picture by picture) need neither a window nor a
permission.
`--selftest-recording <dir>` is the exception: it records the display and a window for real, makes clips of its last
seconds, moves the pointer, clicks, and checks the result, so it needs the Screen Recording (and, for the click, Accessibility) permission. The GitHub
build runs it too.

Everything about the text: `--speech-test <dir>` (the rules, and the way to Wiro and back) and `--selftest-text <dir>` (an
editor without a window), while `scripts/fake_wiro.py <dir>` plays Wiro and `KADRAJ_WIRO_URL` is its address;
`--recognize <sound> <language>` (what this Mac understands), `--text <cases.json> <out.txt>` (see `scripts/compat_text.py`).
`scripts/desktop_test.swift` uses the text in the editor like a person, with the real mouse, keys and clipboard: nothing for
a Mac that somebody is working with, GitHub's does it. `--selftest-long <dir>` makes a recording of three hours with 25,000
words and 600 cuts and measures how long each step takes until its window shows it.

`--make-claude-sample <dir>` (the recording) and `--claude-extension <out.mcpb>` (the extension, and the command for Claude
Code) are for `scripts/claude_test.py`. It gives Kadraj a library of its own: `KADRAJ_LIBRARY` names the folder.

`--film <video> <library>` opens a video as the library does and says what has become of it; `scripts/film_test.py` uses
it. `--selftest-films <dir> <video>...` tries the queue, with a folder on another disk: there films really have to be
copied.

Launch flags for looking at windows that normally need a click: `--open-recorder` (with `--show-options` it begins with the
last of them where the screen is too small for all), `--open-editor` (the newest recording),
`--inspector=<background|camera|face|stacked|cursor|zoom|clip|audio|layout|mask|crop|text|subtitles|youtube|transcribe>`
(`stacked` puts the face above the game), `--open-export`, `--demo-overlays`,
`--demo-overlays=<paused|camera|game|keeping>`, and with `--open-library` also `--show-drop` (as if a video
was held over it) and `--add-films=<video>,<video>...`.
