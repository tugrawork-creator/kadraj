<p align="center"><img src="docs/icon.png" width="128" alt="Kadraj icon"></p>
<h1 align="center">Kadraj</h1>
<p align="center">A free, native macOS screen recorder with a built-in editor.<br>
<a href="README.tr.md">Türkçe</a></p>

<p align="center"><a href="https://kadraj.space/en"><img src="docs/demo.webp" width="1200" alt="A recording made and edited with Kadraj: a browser window on a gradient background, an automatic zoom on the search box, and the camera bubble in the corner"></a></p>

Kadraj records your screen, webcam and microphone at the same time, then lets you polish the
recording in the same app: automatic zooms that follow the cursor, a smoothed cursor, click
ripples, gradient backgrounds and a camera bubble. Export to MP4 or GIF.

It is written in Swift with SwiftUI, ScreenCaptureKit and AVFoundation, has no third-party
dependencies, and uses the macOS 26 Liquid Glass design language. The interface is in English and Turkish.

## Features

- **Record** a display or a single window, with system audio, webcam and microphone together
- **Auto zoom** generated from your clicks, plus manual zoom segments on the timeline
- **Cursor** smoothing, resizing and click ripples
- **Edit**: split, cut, trim, change speed, full undo/redo
- **Frame**: 42 gradient backgrounds (mesh, pastel, dark, classic), film grain, padding,
  rounded corners, shadow, several aspect ratios
- **Camera bubble** that stays put while the screen zooms
- **Export** H.264 / HEVC MP4 up to 4K at 30 or 60 fps, or GIF
- Global shortcut ⌥⌘R stops a recording and starts the next one with the same settings; recordings
  live in `~/Movies/Kadraj`

![The built-in background presets](docs/backgrounds.png)

## Download

Get `Kadraj-<version>-macos-arm64.zip` from the
[latest release](https://github.com/tugrawork-creator/kadraj/releases/latest) (Apple Silicon,
macOS 26+), unzip it and move `Kadraj.app` to Applications.

The app is not notarized by Apple, so macOS blocks the first launch:

1. Open Kadraj once. In the warning, click **Done** (not Move to Trash).
2. Open System Settings › Privacy & Security, scroll to the bottom and click **Open Anyway**. Click
   **Open Anyway** in the second warning too and enter your Mac password. The button in System
   Settings only appears after the first attempt.

Or run

```bash
xattr -dr com.apple.quarantine /Applications/Kadraj.app
```

### Updating

Quit Kadraj (menu bar icon › **Kadraj'dan Çık**), then move the new one over the old one; your
recordings stay where they are. macOS blocks the first launch of every new version: repeat the two
steps above. The app tells you when a new version is out. If screen recording is switched on but
does not work, remove Kadraj from System Settings › Privacy & Security › Screen & System Audio
Recording with the minus (−) button and add it again.

### Privacy

Recordings stay on your Mac, in `~/Movies/Kadraj`; Kadraj collects nothing. Its only network request
asks GitHub, at most once a day, whether there is a new version. You can switch that off in the Kadraj
menu (**Güncellemeleri Otomatik Denetle**).

## Requirements

- macOS 26 or later
- To build from source: Swift 6 toolchain — Xcode or just the Command Line Tools (`xcode-select --install`)

## Build from source

```bash
git clone https://github.com/tugrawork-creator/kadraj.git && cd kadraj
./build.sh
open build/Kadraj.app
```

`build.sh` compiles a release build and wraps it into `build/Kadraj.app`, signed ad-hoc.

### Permissions

Before the first recording macOS asks for **Screen & System Audio Recording**, and for **Camera** and
**Microphone** if you picked them. Grant them in System Settings › Privacy & Security, then restart
Kadraj.

Because the app is signed ad-hoc, macOS treats every rebuild as a new app: the Screen Recording
switch still looks on, but the permission no longer applies. After rebuilding, run

```bash
tccutil reset ScreenCapture app.kadraj.studio
```

and grant the permission again. Signing with your own stable certificate avoids this:

```bash
KADRAJ_SIGN_IDENTITY="name of your certificate" ./build.sh
```

## Development

The code map, rendering pipeline and design-system rules are in [ARCHITECTURE.md](ARCHITECTURE.md).
The binary also has headless dev commands that need no permissions, for example:

```bash
BIN=build/Kadraj.app/Contents/MacOS/Kadraj
$BIN --make-sample /tmp/sample            # synthetic project
$BIN --frame /tmp/sample 2 frame.png      # render one frame
$BIN --export /tmp/sample out.mp4 mp4 1080 60
```

## Status

A personal project, shared as is. There are no automated tests yet; issues and pull requests
are welcome.

## License

[MIT](LICENSE)
