<p align="center"><img src="docs/icon.png" width="128" alt="Kadraj icon"></p>
<h1 align="center">Kadraj</h1>
<p align="center">A free, native game and screen recorder with a built-in editor, for Windows and macOS.<br>
Made by <a href="https://kadraj.space/en/tugra-avci">Tuğra Avcı</a> · <a href="https://www.linkedin.com/in/tugravci/">LinkedIn</a> · <a href="https://x.com/growthtugra">X</a><br>
<a href="https://kadraj.space/en">kadraj.space</a> · <a href="README.tr.md">Türkçe</a></p>

<p align="center"><a href="https://kadraj.space/en"><img src="docs/demo.webp" width="1200" alt="A recording made and edited with Kadraj: a browser window on a gradient background, an automatic zoom on the search box, and the camera bubble in the corner"></a></p>

Kadraj records your game or your screen with its sound, together with your camera and microphone, and you finish the video
in the same app. While you play, it can keep just the last 15 to 120 seconds: when something good happens, one shortcut
saves the clip. If your camera was on, one button in the editor turns it into a vertical video for Shorts, Reels or
TikTok, with your face above and the game below. On Windows it also streams to Twitch, YouTube or Kick while it records.

For tutorials and product videos there are automatic zooms where you click, a smoothed cursor, click ripples, gradient
backgrounds, the camera as a bubble or beside the screen, subtitles, and a transcript of what you say: delete a sentence
and it is cut from the video. Export to MP4 or GIF.

There are two native apps with the same project files. The Windows app has some features of its own, such as
characters, highlights, screenshots and live streaming; they are marked below. The Mac app is written in Swift with SwiftUI, ScreenCaptureKit and AVFoundation, and uses the Liquid Glass design language of macOS 26. The
Windows app is written in C# on top of what Windows brings along: WPF, Direct3D 11 and Media Foundation.
Neither has third-party dependencies. The interface is in English and Turkish.

## Features

![The editor on Windows: a drawn game with an orange cat in front of it, the six characters on the right, and below them the timeline with a mark and two zooms](docs/editor-windows.webp)

**Recording**

- A display or a single window, with system audio, webcam and microphone together
- Or the camera alone, without the screen: while it records you see yourself large
- **Game recording**: only a small sign stands on top of the game, nothing follows the mouse or the keys, and the
  recording waits in the library until you want it
- **Clips**: keep only the last 15 to 120 seconds of a game and save them with one shortcut when something good happens
  (⌥⌘M, on Windows Ctrl+Alt+M). Until then nothing is written to the disk. On Windows a shout can take the clip, too,
  if you switch that on: Kadraj only looks at how loud you are. Also on Windows, pressing the shortcut again right away
  makes the same clip longer, and every clip is opened and looked at as soon as it is saved and can go to the clipboard at
  once
- **Live streaming** on Windows: while you record, stream to Twitch, YouTube, Kick or any other RTMP address, or to
  several of them at once, with the look of the recording. The recording is saved as always; if the stream drops, it goes
  on. The stream key stays in Windows Credential Manager
- **Stream Shield** on Windows: you choose which programs viewers see, and everything else on your screen is covered. On a
  small **stream desk** you see what goes out and switch programs off, by picture or by sound. **Twitch chat** can stand
  on top of your game, only for you
- **Director** on Windows: your camera or your character grows when you speak on stream, goes back to its corner when the
  game heats up and jumps forward when you shout. It does the same for a finished recording. **Show Replay** plays the
  last four seconds to your viewers once more, in slow motion. After the stream, Kadraj looks for the best moments by itself
- **Screenshots** on Windows, with Ctrl+Alt+F or, if you choose it, the Print Screen key: an area, a window or a display, and a game in full
  screen at once. Add arrows, frames, text and a background, or hide a part for good. If you pressed too late while the last
  seconds of a game are being kept, choose a picture from the five seconds before
- Pause and resume; the breaks are not in the video
- **Mark a moment** while you record (⌥⌘M, on Windows Ctrl+Alt+M) and find it again in the editor: go from mark to
  mark, or keep only what is around them
- One shortcut stops a recording from anywhere and starts the next one with the same settings:
  ⌥⌘R, on Windows Ctrl+Alt+R
- A recording that was interrupted by a crash or a power cut can be recovered, except for the last few seconds

**Editing**

- **Claude edits it for you**, if you like: write “cut my last recording down to one minute” to
  [your own Claude](#editing-with-claude). Its edit is a new recording in the library, and yours stays as it is
- **Highlights** on Windows: Kadraj looks for the best moments of a long recording by your marks, your shouts, words that
  suddenly appear on the screen and the sound of the game. Make clips of them, join them or ask for a one-minute recap.
  It all happens on your computer
- **A Thousand Tries** on Windows: point to one of your attempts at the same spot of a game, and Kadraj looks for the others
  and makes a film in which all of them start at once. Those that are over go dark, and the last one fills the screen
- **Videos from elsewhere** can be edited too: open an MP4 or MOV file, on Windows also MKV, or drop it on the library.
  The file itself stays as it is
- **Auto zoom** generated from your clicks, plus manual zoom segments on the timeline
- **Idle parts** in which nothing moves and nobody speaks are found for you: speed them up or cut them all at once
- In a camera recording the **silent parts** are found by your voice alone. You choose how long a pause has to be
- **Masks** blur, pixelate or cover what nobody should see, for as long as you like. On Windows, **Find Private Info**
  looks for e-mail addresses, phone and card numbers and covers them; it can miss something, so watch the video yourself
- On Windows, the sound of each program is kept apart: take the music out later and leave the game
- **Crop** the recording to the part that matters
- **Keyboard shortcuts** you press can appear in the video as key caps. Only shortcuts, never what you type, and only
  if you switch it on before recording
- **Cursor** smoothing, resizing and click ripples
- Split, cut, trim, change speed, full undo/redo

**Text**

- What you say is written down. **Delete a sentence, and it is cut from the video**. Long pauses and filler words are found
  for you: choose what has to go and cut it all at once
- **It happens on your computer and is free**: on Windows in Turkish and English, see [Transcribing](#transcribing). On the
  Mac, macOS does it, or wiro.ai with an account of your own
- **Subtitles**, on Windows in twelve looks, with your choice of font, colors and movement, on the Mac in four. The word that
  is being said can stand out. They are also saved as an `.srt` file beside the video
- **A finished clip** with one button on Windows: Kadraj finds the best moment of a recording, turns it upright and adds
  subtitles, without any account
- Suggestions for **title, description and chapters** on YouTube, made from what you say: on Windows with your ChatGPT or
  Claude account, on the Mac with Wiro

**Looks**

- **Camera** as a bubble anywhere in the picture, beside the screen (left, right, above or below) or all alone. Each part
  of the video can have its own layout, with a smooth transition from one to the next
- **A character instead of the camera** on Windows: a cat, a fox, a robot, a frog, a ghost or a skull talks with your voice
  and looks at your mouse or, in a game, at the game, in recordings and in streams. Add one to an old recording, or use PNG pictures of your own
- **Your face above, the game below**: one button turns a game into an upright clip for Shorts, Reels or TikTok. Where
  your camera is in the picture already, as in a stream, Kadraj looks for it
- 42 gradient backgrounds (mesh, pastel, dark, classic), a color, a picture or **the recording itself, enlarged and
  blurred**, which fills what a wide recording leaves empty in an upright video. Film grain, padding, rounded corners,
  shadow, several aspect ratios
- **Styles** keep a complete look under a name and apply it to other recordings with one click; eight are built in

**Export**

- H.264 / HEVC MP4 up to 4K at 30 or 60 fps, or GIF
- **Copy for Discord** on Windows: fits a clip into 10, 20, 50 or 100 MB and puts it on the clipboard. The export can keep to
  a file size, too
- Upright videos for the phone leave at 1080 × 1920 (9:16) or 1080 × 1350 (4:5), even where the part of the recording
  that they show is narrower

![The built-in background presets](docs/backgrounds.png)

## Download

### macOS

Get [`Kadraj-macos-arm64.zip`](https://github.com/tugrawork-creator/kadraj/releases/latest/download/Kadraj-macos-arm64.zip)
(Apple silicon, macOS 26 or later), unzip it and move `Kadraj.app` to Applications.

The app is not notarized by Apple, so macOS blocks the first launch:

1. Open Kadraj once. In the warning, click **Done** (not Move to Trash).
2. Open System Settings › Privacy & Security, scroll to the bottom and click **Open Anyway**. Click
   **Open Anyway** in the second warning too and enter your Mac password. The button in System
   Settings only appears after the first attempt.

Or run

```bash
xattr -dr com.apple.quarantine /Applications/Kadraj.app
```

Before the first recording macOS asks for **Screen & System Audio Recording**, and for **Camera** and
**Microphone** if you picked them. Showing keyboard shortcuts needs **Input Monitoring**. Grant them in
System Settings › Privacy & Security, then restart Kadraj.

### Windows

Install [Kadraj from the Microsoft Store](https://apps.microsoft.com/detail/9PM8FCLDHMRZ). Microsoft signs it, so
there is no warning, and the Store keeps it up to date.

Or get [`Kadraj-windows-x64.zip`](https://github.com/tugrawork-creator/kadraj/releases/latest/download/Kadraj-windows-x64.zip),
open it and start `Kadraj.exe`.

Both need Windows 11, or Windows 10 version 2004 or later, 64-bit. On the “N” editions of Windows, first add the
**Media Feature Pack** (Settings › Optional features); Kadraj tells you if it is missing.

The file in the zip is not signed with a paid certificate, so Windows may say that it protected your PC: click
**More info**, then **Run anyway**. If Smart App Control is switched on, Windows may block this file: it stops
unsigned apps that it can’t confirm as safe, and you can’t allow just one. Install Kadraj from the Store then.

The one from the zip then offers to install itself. It needs no administrator: it copies itself to your own programs
folder and adds itself to the Start menu. It also works without being installed.

### Updating

The Mac version and the one from the zip tell you when a new version is out.

- **macOS**: quit Kadraj (menu bar icon › **Quit Kadraj**), then move the new one over the old one. macOS blocks the
  first launch of every new version: repeat the two steps above. If screen recording is switched on but does not work,
  remove Kadraj from System Settings › Privacy & Security › Screen & System Audio Recording with the minus (−) button
  and add it again. If you transcribe with Wiro, macOS asks once after every update whether Kadraj may use its key in the
  keychain; allow it with your Mac password.
- **Windows**: the Store updates the Kadraj you installed from there. If you use the zip, open the new
  `Kadraj.exe`. It offers to replace the installed one. If you use Kadraj without installing it, the new one closes the
  old one and opens in its place.

### Removing

- **macOS**: move `Kadraj.app` to the Trash. If you have connected Wiro, disconnect it in Kadraj first; otherwise the key
  stays in your keychain.
- **Windows**: Settings › Apps › Installed apps › Kadraj › **Uninstall**. If you have only the one from the Store, or
  use Kadraj without installing it, first click **Disconnect** in the **AI** tab, under the model’s name › **Manage
  Accounts…**, remove your stream keys and empty your **Never show** list in Kadraj; otherwise the keys and the list stay in
  Windows Credential Manager. If you never installed it, also delete `%LOCALAPPDATA%\Kadraj`: the settings are there, and in
  `speech` what was downloaded for transcribing.

Your recordings stay on your computer either way.

### Transcribing

On **Windows**, Kadraj does it by itself, in Turkish and English. It is free and needs no account, and the sound never leaves
your computer. The first time you use a language, a file is downloaded from the releases of this repository: 35 MB for
Turkish, 105 MB for English. After that it works offline. It makes mistakes; you can correct words in the **Text** tab.

On the **Mac**, macOS transcribes, also for free. If you want fewer mistakes there, [wiro.ai](https://wiro.ai) can do it. That
happens in your own account, and you pay Wiro for it. Kadraj takes no share and has nothing to do with the company.

1. [Create a project](https://wiro.ai/panel/project/new) with **API Key Only (Simple)** and **Full Access**.
2. [Add credit](https://wiro.ai/panel/wallet/deposit/credit-card). At the moment Wiro takes at least $20 at a time; an
   hour of speech costs about $0.15.
3. Open **Text** in the editor, choose **Wiro** there, and paste the project's API key.

Kadraj shows the estimated cost first and sends nothing until you press the button. The key is kept in the keychain of
your Mac.

### Editing with Claude

Write what you want, and [Claude](https://claude.ai) edits. It reads what is said and clicked in a recording, looks at the
moments that matter and does what you would do in the editor: it cuts, moves the camera, zooms in, crops, adds subtitles
and covers what nobody should see. The result is a recording of its own in your library. You can go on editing it by hand,
and the original is never changed.

1. Choose **Connect to Claude…**: on the Mac in the Kadraj menu, on Windows in the ••• menu of the library.
2. For the **Claude app** Kadraj makes an extension, which you confirm there. For **Claude Code** it copies a command, which
   you run in a terminal.
3. Start a new chat and write something like “cut my last recording down to one minute” or “make a vertical video of the
   moments I marked”.

You need a Claude account of your own. Kadraj has nothing to do with Anthropic, the company that makes Claude. Other
programs that speak MCP (Model Context Protocol) can use the same tools: they start `Kadraj mcp`.

### Privacy

Recordings stay on your computer, in `~/Movies/Kadraj` or `Videos\Kadraj`, screenshots in `Pictures\Kadraj`; Kadraj
collects nothing. It goes online only
for this:

- At most once a day it asks GitHub whether there is a new version; the one from the Microsoft Store never does. You can switch that off with **Check for Updates
  Automatically**: in the Kadraj menu on the Mac, in the ••• menu of the library on Windows.
- If you transcribe on Windows, nothing you said leaves your computer. For each language Kadraj downloads one file from GitHub,
  the first time you press the button.
- If you transcribe with your Wiro account on the Mac, the microphone sound of the parts that are in the video goes to wiro.ai,
  together with the names you typed in for it. The picture never does. Once the text has arrived, the sound is deleted
  there; if your key may not do that, it stays for a month. For suggestions for YouTube, the text goes there. What you
  typed and the text stay in the list of jobs of your Wiro account.
- If you connect Claude, Kadraj itself still does not go online for it: the Claude program on your computer asks for what it
  needs and sends it to Claude, in your account. That is the list of your recordings, the text, clicks, shortcuts and marks
  of those it works on, and pictures of them. Your video and sound files never go there.
- If you stream on Windows, the picture and sound go to the services you chose. With Twitch chat on, Kadraj reads the chat
  of the channel you typed in, as a guest.
- If you use the **AI** tab of the editor on Windows, Kadraj itself goes online and talks to OpenAI or Anthropic, with your
  account. What you write goes there, the name, date, text and edit of the open recording, the names of characters you
  made, its marks, clicks and shortcuts, where the mouse was, when it gets loud, and pictures of the moments the model
  asks for. Your video and sound files don’t. For suggestions for YouTube, only the text goes there. What stands under
  **Let Kadraj Do It** in that tab happens on your computer, and nothing goes anywhere.
- If the Mac transcribes by itself, nothing leaves it. macOS gets the files for a language from Apple once.

## Build from source

### macOS

You need macOS 26 and a Swift 6 toolchain: Xcode or just the Command Line Tools (`xcode-select --install`).

```bash
git clone https://github.com/tugrawork-creator/kadraj.git && cd kadraj
./build.sh
open build/Kadraj.app
```

`build.sh` compiles a release build and wraps it into `build/Kadraj.app`, signed ad-hoc. Because of that, macOS treats
every rebuild as a new app: the Screen Recording switch still looks on, but the permission no longer applies. After
rebuilding, run

```bash
tccutil reset ScreenCapture app.kadraj.studio
```

and grant the permission again. Signing with your own stable certificate avoids this:

```bash
KADRAJ_SIGN_IDENTITY="name of your certificate" ./build.sh
```

### Windows

There is nothing to install. `build.cmd` uses the C# compiler that is part of Windows and takes a few seconds:

```bat
git clone https://github.com/tugrawork-creator/kadraj.git
cd kadraj
windows\build.cmd
windows\build\Kadraj.exe
```

## Development

The code map, rendering pipeline and design-system rules are in [ARCHITECTURE.md](ARCHITECTURE.md), those of the
Windows app in [windows/ARCHITECTURE.md](windows/ARCHITECTURE.md). Both apps also have dev commands that need no
window and no permission. On the Mac they are only in a build that asks for them:

```bash
KADRAJ_TOOLS=1 ./build.sh
BIN=build/Kadraj.app/Contents/MacOS/Kadraj
$BIN --make-sample /tmp/sample            # synthetic project
$BIN --frame /tmp/sample 2 frame.png      # render one frame
$BIN --export /tmp/sample out.mp4 mp4 1080 60
```

Every push is built and tested on GitHub's machines. The apps record real windows, edit and export there, use their own
interface, and open each other's projects to compare the pictures.

## Status

A personal project of [Tuğra Avcı](https://www.linkedin.com/in/tugravci/), shared as is. Issues and pull requests are welcome. If Kadraj for Windows reports an unexpected
problem, `%LOCALAPPDATA%\Kadraj\log.txt` says more about it. Look through it before you attach it to an issue: it may
contain names of folders. If you have Kadraj only from the Store, the file is in its folder under
`%LOCALAPPDATA%\Packages`, in `LocalCache\Local\Kadraj`.

## License

[MIT](LICENSE)

What Kadraj downloads on Windows to transcribe speech was trained by others and has licenses of its own. For Kadraj both were
converted to an older version of ONNX (`scripts/speech_model.py`); the weights are unchanged.

- Turkish: [ufakzeka-kulak](https://huggingface.co/ufakai/ufakzeka-kulak) by ufakai, [Apache License 2.0](docs/licenses/Apache-2.0.txt)
- English: [Parakeet TDT-CTC 110M](https://huggingface.co/nvidia/parakeet-tdt_ctc-110m) by NVIDIA,
  [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), as packed by [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)

The font in the app is [Manrope](https://github.com/sharanda/manrope). For subtitles Kadraj on Windows also carries Anton, Bangers, Barlow Condensed, Bebas
Neue, Kanit, Montserrat, Pixelify Sans, Poppins, Russo One (all of them under the [SIL Open Font License](windows/res/fonts/OFL.txt), like Manrope) and Luckiest
Guy (Apache License 2.0). Whose they are is written in [licenses.txt](windows/res/licenses.txt), which the app shows under About Kadraj > Licenses.
