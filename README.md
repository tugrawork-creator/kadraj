<p align="center"><img src="docs/icon.png" width="128" alt="Kadraj icon"></p>
<h1 align="center">Kadraj</h1>
<p align="center">A free, native macOS screen recorder with a built-in editor.<br>
<a href="README.tr.md">Türkçe</a></p>

<p align="center"><a href="https://kadraj.space"><img src="docs/demo.webp" width="1200" alt="A recording made and edited with Kadraj: a browser window on a gradient background, an automatic zoom on the search box, and the camera bubble in the corner"></a></p>

Kadraj records your screen, webcam and microphone at the same time, then lets you polish the
recording in the same app: automatic zooms that follow the cursor, a smoothed cursor, click
ripples, gradient backgrounds and a camera bubble. Export to MP4 or GIF.

It is written in Swift with SwiftUI, ScreenCaptureKit and AVFoundation, has no third-party
dependencies, and uses the macOS 26 Liquid Glass design language. The interface is in Turkish.

## Features

- **Record** a display or a single window, with system audio, webcam and microphone together
- **Auto zoom** generated from your clicks, plus manual zoom segments on the timeline
- **Cursor** smoothing, resizing and click ripples
- **Edit**: split, cut, trim, change speed, full undo/redo
- **Frame**: 42 gradient backgrounds (mesh, pastel, dark, classic), film grain, padding,
  rounded corners, shadow, several aspect ratios
- **Camera bubble** that stays put while the screen zooms
- **Export** H.264 / HEVC MP4 up to 4K at 30 or 60 fps, or GIF
- Global shortcut ⌥⌘R to stop a recording; recordings live in `~/Movies/Kadraj`

![The built-in background presets](docs/backgrounds.png)

## Download

Get `Kadraj-<version>-macos-arm64.zip` from the
[latest release](https://github.com/tugrawork-creator/kadraj/releases/latest) (Apple Silicon,
macOS 26+), unzip it and move `Kadraj.app` to Applications.

The app is not notarized by Apple, so macOS blocks the first launch. Either open
System Settings › Privacy & Security and click **Open Anyway**, or run

```bash
xattr -dr com.apple.quarantine /Applications/Kadraj.app
```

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

On first recording macOS asks for **Screen & System Audio Recording**, and for **Camera** and
**Microphone** if you use them. Grant them in System Settings › Privacy & Security, then restart
Kadraj.

Because the app is signed ad-hoc, macOS treats every rebuild as a new app: the Screen Recording
switch still looks on, but the permission no longer applies. After rebuilding, run

```bash
tccutil reset ScreenCapture app.kadraj.studio
```

and grant the permission again. Signing with your own stable certificate (change the
`codesign --sign -` line in `build.sh`) avoids this.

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
