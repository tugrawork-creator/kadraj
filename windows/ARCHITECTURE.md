# Kadraj for Windows — architecture

The Windows app has the features and the project files of the Mac app, but a look of its own, and no code in common with it.
What both share (the model, times and coordinates, what a frame is made of) is described in
[../ARCHITECTURE.md](../ARCHITECTURE.md); this file covers what is different here.

## Build environment
- `build.cmd` needs nothing but Windows: it calls the C# compiler of .NET Framework 4.8 (`csc.exe`) and references the
  libraries of .NET and the `.winmd` files in `%WINDIR%\System32\WinMetadata`. Result: `build\Kadraj.exe`, about 3 MB,
  one file without anything beside it. It takes a few seconds.
- That compiler speaks **C# 5**: no `?.`, no `$"…"`, no `nameof`, no `=>` members, no `out var`, no tuples, no exception
  filters. `async`/`await` and lambdas are fine, `await` in `catch` and `finally` is not.
- Runs on Windows 10 version 2004 (build 19041) and later, 64-bit. The only newer call is the one for capture without a
  frame (`Interop/GraphicsCapture.cs`). .NET looks names up when a method is compiled, so a method that mentions a name
  Windows 10 does not know must be one of its own (`NoInlining`) and be called only after asking `ApiInformation`.
- `windows\release.ps1 <version>` builds, checks and zips a release into `dist\`. The GitHub workflow "Release" runs it.
  The version is in `src/App/AssemblyInfo.cs`; it has to be that of `Resources/Info.plist`.
- `windows\store.ps1 <version>` packs the same `Kadraj.exe` for the Microsoft Store. It needs the Windows SDK, which GitHub's
  machines have. `-Test` gives the package a name of its own, and Windows 11 installs it without a signature.

## Map (`src/`)
- `Models/` — the project, events and saved styles, and the JSON reader and writer for them.
- `Interop/` — Direct3D 11, Media Foundation, WASAPI, the desktop: declared by hand, only what is used.
- `Capture/` — screen, camera, sound, mouse and shortcuts of a running recording. What the computer plays is taken with all
  the channels of the device, and `Surround` makes two of them: Windows itself would make a game on a headset with eight
  channels 13 dB quieter.
- `Media/` — files: MP4 writer, encoders, GIF, sound mix, and the readers, which also have to cope with films that Kadraj
  has not made (`FilmFile`, `SampleFormat`, `Mp4Fragments`).
- `Speech/` — what is said: `Recognizer` leads, `SpeechModel` fetches what is needed, `Listener` has another process hear
  (`Ear`), `WordTimes` finds where the words really are. `Suggestions` has the texts for YouTube written.
- `Rendering/` — frames: `Layout.cs` (screen and camera on the canvas, as in `Layout.swift`), `Scene` (everything else,
  for all of the video) and `FrameRenderer` (draws it), shaders in `Shaders.hlsl`.
- `Editor/`, `Export/`, `Library/`, `Recorder/` — the windows and what is behind them.
- `Shots/` — screenshots: `ShotTaker` leads, `ShotCamera` takes them, `DesktopNow` and `ShotRules` know what is meant,
  `ShotPicker` lets the user choose, `ShotStore` has the files. `ShotWindow` is for drawing on them, `ShotPast` has the
  seconds before.
- `Highlights/` — the best moments of a recording: `RecordingPulse` (how lively it is), `ScreenWords`, `HighlightFinder`,
  `HighlightClips` (what becomes of them), `HighlightNotes` (`highlights.json`), and their window (`HighlightsWindow`).
- `Attempts/` — "A Thousand Tries": all attempts at the same thing, at once in one film. `AttemptFinder` (where they begin and
  end), `AttemptModel` (which ones the user wants), `AttemptPlan` (what is where at which moment), `AttemptFilm`,
  `AttemptPictures`, `AttemptSigns` and `AttemptSound` (make the film), and the window (`AttemptsWindow`).
- `Characters/` — somebody in place of the camera: `Figure` and `Figures` (what they look like), `Cast` (who there is),
  `CharacterPainter` (draws them), `VoiceEar` and `VoiceScale` (what the mouth does), `CharacterMind` (everything else they
  do), `CharacterMotion` and `LiveCharacter` (all of that for a recording and for a stream), `CharacterView` (one of them in a
  window).
- `Live/` — a stream: `LiveSession` draws and mixes it, `Delay` keeps what is sent a moment later, `LiveOutput` and
  `RtmpClient` send it, `LiveServices` knows where to, `LivePause` paints what is shown in place of the screen. It is encoded
  once, also for several services (`LiveOutputs`): each has its own connection, its own queue and its own troubles, and one
  that cannot be reached asks for no key pictures, since the others would pay for them. The user chooses them in `LiveCard`,
  only from those whose address and key are known, and none is chosen by itself. When the internet cannot carry all of it,
  `LiveQuality` gives the pictures fewer bits before any have to be thrown away, and more again when nothing has waited for a
  while; the recording on the disk has nothing to do with it. `TwitchChat` reads the chat of a channel as a
  guest: no account, no password, nothing can be written, no picture is loaded and no link followed. All of it comes from
  strangers, so `Plain` keeps a message in its line. `ChatRoom` (what is seen, and who gets a clip by typing `!klip`) and
  `ChatWindow` (over the game, in no picture) are in `Recorder/StreamChat.cs`; `--chat-test` tries all that with a made-up server.
- `Direction/` — who decides where the camera is: `DirectorRules` (one set of rules, the same for every recording and every
  game), `FilmDirector` (for a recording that exists) and, in `Live/`, `LiveDirector` (for a stream that is running).
- `Shield/` — what a stream may show: `StreamShield` (leads), `WindowWatch` and `Programs` (whose windows are where),
  `ShieldPainter` (covers), `TextWatch` with `PrivatePlaces`, `ScreenReader`, `InkFinder`, `PrivateText` and `TileMap`
  (private things in windows that may be seen), and `ShieldNotes` (what of all that the recording has to cover).
- `Claude/` — what Claude can do with the recordings (`Kadraj mcp`): `McpServer` (the protocol), `Toolbox` (the five tools),
  `Digest` (a recording as text), `Hearing` (when somebody speaks, and where it gets loud), `Sheet` (moments in one picture),
  `Arguments` and `EditPlan` (read and carry out an edit), `Versions`, `Exports`. No window, no interface thread. Only
  `Introduction` (how Claude gets to know Kadraj) has dialogs; `--ui-claude <dir>` tries them.
- `Design/` — colours, controls (`Styles.xaml`), `KadrajWindow`, and `Ui`: short words for building interfaces in code.
- `App/` — start, settings, texts, setup, update check, icon beside the clock, dev tools and tests.

## Languages
The texts in the source code are Turkish and are the keys of the English table, as on the Mac: `Text.Get("…")`,
`Text.Format("…", …)`. Texts that both apps have come from `Resources/en.lproj`, those that only exist here from
`res/en.strings`. `scripts/check_windows_texts.py` finds missing and unused ones; the GitHub build runs it.
To try a language: `set KADRAJ_LANGUAGE=en`.

## Threads
- Direct3D 11 and Media Foundation objects have no COM proxies: they are touched from MTA threads only, never from the
  thread of the interface. `PreviewPlayer`, `Thumbnails`, `IdleParts`, `RecordingSession` and the exporter have threads
  and a `Gpu` of their own.
- Textures, views and samples are released at once by whoever owns them. Waiting for the garbage collector would keep
  gigabytes of video memory.
- Events of WinRT objects do not arrive on threads without a message loop; ask for the state instead.

## Recording
`RecorderWindow` (options) -> `RecordingCoordinator.Start` (interface thread, leads) -> `RecordingSession` (does it, MTA):
devices open and deliver, nothing is written -> countdown -> `RecordingClock.Start` -> `ScreenRecorder` and
`CameraRecorder` write, `InputTracker` notes the mouse -> stop -> `AutoZoom` -> project, thumbnail -> editor.

- `RecordingClock` translates the performance counter into the time of the recording and leaves pauses out. Everything
  uses the same one, so nothing can drift apart. Windows going to sleep pauses, too. It stands still from the moment the user
  presses pause or stop, not from when a busy computer gets around to it.
- The screen comes from Windows.Graphics.Capture. A picture arrives whenever something changed and keeps the time at
  which it was on the screen. The pointer is left out, Kadraj draws its own.
- Kadraj's floating windows are kept out of the picture with `WDA_EXCLUDEFROMCAPTURE`.
- Windows draws a yellow frame around what is captured. It is never in the video; Windows 11 leaves it out altogether if
  the app asks first and the privacy settings allow it (`GraphicsCapture.HideBorder`). Windows Server 2022 then loses
  sight of the size of a window; the recorder notices that and goes on with the frame (`ScreenRecorder.HasLostSize`).
- The first picture decides how large the video is, not what Windows says about the window: Windows Server 2022 counts
  the invisible edges of a window, too, and everything would be enlarged a little and blurred.
- System sound is a WASAPI loopback of the default output, the microphone an ordinary capture; both at 48 kHz.
- A chat often plays on another output: the one "for communication", or its own channel of a mixer for players (SteelSeries
  Sonar, GoXLR). `OtherOutputs` looks every two seconds which outputs belong to the usual one: the one for communication and
  those of the same headset or mixer, and a chat by its process if the user has chosen any other device in it. While a chat has
  opened such a device it looks twice a second: until then the first words of a call are missing. Left out are outputs that are
  a microphone for others or get the finished mix for a stream, those where a mixer plays everything once more, and made-up
  ones ("ROOT") whose sound comes to an output that is heard anyway (NVIDIA Broadcast, FxSound) or nobody knows where. Such
  programs are known by name: a new one belongs into `Makers` and `Mixer`. If the usual output itself is made up, a real one is
  never heard as a whole: everything may come out of it a second time. Programs that change the voice of the user (`Voice`) are
  not listed among those that play. `Settings.OtherOutputs` switches all of this off, for those who keep a chat apart on
  purpose. Not solved: with a chat that is heard by its process one also hears a browser that was started by a link in it, and
  hears it twice if a mixer plays on the same output.
- `ComputerSound` opens and closes the other outputs while the recording runs, and `SoundBlend` makes one sound of them for the
  film: by the time of each piece, waiting up to a second for a computer that hands one of them over late. With only the usual
  output nothing is changed or waited for. A stream gets each of them by itself and at once (`SoundMixer.Other`); reactions and
  the director still hear the usual output only.
- A recording of the camera alone has no `ScreenRecorder`: the camera's film is written as `screen.mov` (`kind`
  "camera") and the microphone, if there is one, alone as `camera.mov`. So everything that works on a recording works on
  it, and older versions can open it. The recording ends by itself when its camera is gone.
- Of a game only the last seconds can be kept (`RecordingOptions.Replay`). Then there is no folder and nothing is written:
  `MovieFile` gets a `Keeping` instead of a path and puts the encoded pictures and sounds into rings in memory (`Backlog`),
  together at most a gigabyte or an eighth of what the computer has. The first picture of every whole second is a key
  picture, in every film, so all films of a clip can begin at the same moment. `RecordingSession.SaveLast` writes the films
  of a clip while the recording goes on. Each one has its own folder and `recording.json`, like any other recording.
- A shout can ask for a clip as well (`RecordingOptions.Reactions`, off until the user wants it). `ReactionListener` only
  measures how loud the microphone is, every 50 ms, and `ReactionRules` compares that with how loud this user usually
  speaks: long enough and much louder is a reaction. What the computer plays is measured too, because loudspeakers come
  back through the microphone. There is one rule for every game, no words are recognized, and nothing is kept but how
  loud the user speaks into this microphone, for the next time (`Settings.VoiceIn`). The moment itself is in the events
  (`RecordingEvents.Reactions`) and has its flag in the editor, like a mark.
- If the user wants it (`Settings.CopyClips`), such a clip goes to the clipboard as well, small enough for Discord (`ChatCopy`),
  while the game goes on: the graphics card does everything else first (`Gpu.Yield`), and the sign over the game says when it can
  be pasted. A clip that a viewer asked for in the chat never touches the clipboard (`MarkForChat`), and no clip that goes there
  by itself replaces what the user has copied since it was begun (`Ui.ClipboardNumber`). A recording that was changed in the
  editor meanwhile stays off the clipboard as well, even if somebody has asked for it by hand (`ChatCopy.IsOld`): the old
  version may show what the user has just covered.
- The shortcut that marks a moment or saves a clip is Ctrl+Alt+M, or K or J if another program has it (`HotKeys.MarkName`):
  the overlay of NVIDIA switches the microphone with it.
- Shortcuts are noted with Raw Input, if the user wants them: only combinations with Ctrl, Alt or Win, and function keys.
  AltGr types letters, Alt with the number pad types characters; both are left out. Nothing else of the keyboard is kept.
- `CaptureSource.Bounds` is as old as the list it was taken from. Whatever needs the place of a display or window now
  asks `Locate`: the shortcut starts with the source of last time, and a display may have changed since.

Nothing that was recorded may get lost. `Mp4Writer` keeps a small index file beside the running movie, from which
`Recover` finishes it up to its last half second. `recording.json` (`RecordingMarker`) holds what is needed to make a
project of it; the library offers that for every folder with a `screen.mov` but no `project.json`. If a file is in use or
the disk is full, recovering stops with a message and deletes nothing, so that it can be tried again.

A disk can be busy for seconds, for example with a game that loads. Neither the encoder nor the sound waits for that: a
thread of its own writes (`DiskQueue`), and what it has not got to yet lies in memory, at most 200 MB for each film. The
end of a recording waits for a slow disk as long as that takes anything (`Mp4Writer.Progress`), but not for one that hangs.

A stream (`Live/LiveOutput`) that loses its connection connects again by itself, with growing pauses. What a service says then
counts differently: one that has never held the stream and refuses it does so because of the key, and asking again would not
help; one that has held it (`QuickEnd`) may only not have noticed yet that the old connection is gone, and is asked for three
minutes. Nothing that was made while nobody was connected is sent afterwards. One that has been away for `LongAway` when the
stream ends did not get it to the end, and the user is told so. A camera that gives nothing for as long as the recording waits
for it (`RecordingSession.LostAfter`) is left out of the stream until it comes back; the project of the recording stays as it is.
If no picture can be made any more, `LiveSession.Tend` ends the stream as failed, from outside the thread that makes them.
`--live-evil` plays all of that with services on this computer (`LiveReturnTest`).

## Screenshots
`HotKeys` or a button -> `ShotTaker` (interface thread, leads) -> `DesktopNow` and `ShotCamera` (MTA) -> `ShotPicker` ->
clipboard -> `ShotStore` (the file) -> `ShotCardWindow`, or in a game only `ShotSignWindow`.

- The pictures come from Windows.Graphics.Capture, like recordings: a session for each one. All displays are taken before
  anything of ours appears, and the user chooses on these pictures. So menus and hints are still there.
- A window in front that covers its display and has no title bar is taken for a game (`ShotRules.IsFullScreen`). Then its
  display is taken at once, and nothing comes to the front or gets the keyboard.
- The first picture is a third of a second late, because the driver of the graphics card has to begin. As long as a game is
  in front, `ShotCamera` is ready and holds on to it (35 MB); then it is some milliseconds. It also keeps one thing that
  could be captured: without any, Windows puts its tools away and needs 70 ms to fetch them.
- Ctrl+Alt is AltGr. A letter with which one of the user's keyboards writes something is never taken as the shortcut
  (`HotKeys.WritesSomething`): in Czech nobody could write "[" any more.
- The clipboard gets a PNG and a bitmap without transparency. The files lie in `Pictures\Kadraj`, named after the program
  and the time, never after the title of a window. Kadraj keeps no list of them: the page "Görüntüler" of the library
  (`ShotsPage`) shows whatever PNG lies in the folder. `ShotShelf` reads what is on it and when that was from the name, and the
  size from the first bytes of the file, and leaves files alone that are only in the cloud. `ShotRows` puts the pictures into
  rows, each in its own proportions; only those near the visible part are in memory.

Drawing on one: `ShotWindow` with `ShotRail` (the tools), `ShotStage` (the picture, mouse and letters), `ShotToolbar` (how that
looks what the tool makes) and `ShotBackground`, all of them around one `ShotModel`. As in the editor each change makes a new
`ShotEdit`, and undo goes back to the old one.
- A `ShotEdit` is only what was done: marks in pixels of the screenshot, the shown part, the background. The screenshot itself
  never changes, neither in memory nor its file; what was made of it gets a file of its own beside it.
- `ShotPainter` (MTA, with a `Gpu` of its own) makes what lies below the marks. The background is that of the videos:
  `FrameRenderer.Draw` lays any picture on it. The pixels of the screenshot come back exactly as they were, but for the round
  corners. `ShotMarks` draws the marks on top, on the stage and in the finished picture with the same code.
- Hiding (`ShotHiding`) comes before everything else. Squares or a blur of a sharp picture can be tried out: which text leads
  to exactly these colors? So only the averages of large pieces are taken from the original, several letters in each, and even
  those are moved by chance. The finer pattern is nothing but chance. `--shot-test` lets a guesser loose on it.
- What was copied counts as kept: the window only asks when something would be lost.
- Above the picture stands what to do with a tool, until something has been made with it (`ShotHabits.Known`).

Pressed too late: while the last seconds of a game are kept in memory, each screenshot also gets the five seconds before it
(`RecordingSession.SavePast` -> `ShotPast` -> `ShotMoments`, the strip in the window). The strip speaks the language of the
editor's timeline: the same marker on the moment that is shown, and on its plate how long before the press that was.
- It is a small film without sound, from the pieces that are there already: nothing is encoded again, so it takes some
  milliseconds. It is saved from the moment of the press, before the user chooses, and goes again if nothing comes of it.
- It lies in `%LOCALAPPDATA%\Kadraj\moments` under the name of the screenshot, never among the pictures of the user, and goes
  after a week, with its screenshot, or when all of them take more than 1 GB. Whoever deletes a screenshot calls `ShotPast.Forget`, as `ShotShelf.Delete` does.
- `PastFilm.PlaceOf` knows where the screenshot lies in the film. If some of it was not filmed there is no strip.
- Another moment is another picture below the same marks (`ShotEdit.Back`, `ShotModel.Shot`), and undo brings the old one back.
- While somebody looks for the right one, 2560 x 1440 is 15 MB for each picture. So there is one surface, one way out of the
  graphics card and one bitmap for all of them, and the rest is given back when the marker rests: beside it runs a game.

## The best moments
`RecordingPulse` says for every half second of a recording how lively it is, `HighlightFinder` makes a list of moments out of
that, the best one first. There is one rule for whatever is being played: nothing knows which game it is, nothing has to be
learned or downloaded, and nothing leaves the computer.
- What counts, in this order: a mark of the user, the user getting loud (the rules of `ReactionListener`), many words that
  newly appear on the screen, and the game getting louder than around that time. What belongs together becomes one moment.
- The words are what tells a fight from a ride through a wood. Neither the loudness of the sound nor the size of the pictures
  did that in a real recording: leaves cost more than swords. Every hit and every fall is written somewhere, though.
  `ScreenWords` lets Windows read about one picture in a second (`OcrEngine`, about 70 ms for each) and only counts the words
  that were not there in the twelve pictures before. No word is kept. A Windows without a language it can read does without.
- Only pictures are read that need no other one to be decoded: `Mp4Info` finds them in the index of the file, together with
  how many bytes the pictures take in each half second. Where they take next to nothing somebody is in a menu or on the
  desktop. There a lot is written as well, so words count only as far as the picture moves and is not full of words that stay.
- A clip begins and ends in a pause of the voice if there is one nearby.

In the window (`HighlightsWindow`) whatever is looked at is what will be made: one moment, or the ticked ones as one video.
- `HighlightModel` knows which moments there are, which one is looked at, and in which shape. `HighlightClips.Of` makes a
  project of that: a copy of the recording that only has these moments, so everything the user has chosen for the recording
  stays, and what they have cut out stays out. The preview is that of the editor (`PreviewPlayer`).
- `HighlightSearch` listens first (some seconds for an hour), so there is a list soon, and then reads the screen (some minutes
  for an hour). The list may change then, but not what the user is looking at or has made longer or shorter: `HighlightModel`
  keeps that together with what was found of the same moment, which is seen only while the user has cut out theirs. It rests
  while the window is hidden, which is so during a recording, and goes on reading where it was. What was found lies beside the
  recording as `highlights.json`: times and reasons, no words.
- `HighlightClips.Make` puts a clip into the library as Claude's versions are (`Versions.Make`): a folder of its own in which
  the film is a second name of the same file, so it takes no room. If the recording is deleted the clip still has it.
- `PulseStrip` shows the whole recording at once (`HighlightReport.Curve`). A click there makes a moment where Kadraj has
  found none. `ClipStrip` is the film of the clip, with handles. What moves along them is a visual of its own
  (`MarkedStrip`): nothing else is drawn while something is playing.
- A moment has one number everywhere: on its card (`HighlightCard`), in the film and in the pulse (`NumberSign`). One that the
  user has pointed to has a pin instead. White corners are around what is looked at, as in the whole app. `ShapeRail` chooses
  the shape, and `Beat` is the sign of the pulse, on which a light runs while Kadraj listens.
- Both buttons say what they make: the moment that is looked at, only that one although others are ticked, or all ticked ones
  as one video. What happened to a clip is told on the stage (`HighlightStage.Tell`), with the way to a file for TikTok or
  YouTube (`EditorWindow.ExportSoon`), and goes when another one is looked at; what is on its way to the clipboard stays. That
  there is a clip of a moment stands on its card, also the next time: the clips in the library do not say where they come from,
  but `HighlightClips.MiddleOf` recognizes them. Whoever closes the window at once still gets the copy, and if no window is left
  to say so the icon beside the clock does (`ChatCopy.Ended`).
- Everything works without a mouse, too: I and O set the ends to the picture that is seen, with Shift they make the clip longer,
  which is not possible from within it. The list and the pulse are one stop for the Tab key each. What appears by itself is said
  to screen readers (`Ui.Announce`).
- The ways in: `MomentsButton` on a card of the library, its menu, the page Klip of the editor (`ClipPage`), and the message
  after a game.

## A thousand tries
Whoever tries the same thing in a game thirty times has one recording of all that. `Attempts/` makes a film of it in which all
attempts begin at once: the first one is seen alone, shrinks into its tile, tiles go dark one after the other, and the last one
grows over the whole picture.

- The user points to one beginning, `AttemptFinder` finds the others. It knows what the picture looks like around that place, in
  64 × 36 pixels, and looks at one picture in every second or so. What looks alike is then followed picture by picture
  (`BeginningNear`): it has to go on alike as well, and mostly the picture jumps where an attempt begins. How alike is alike
  depends on how different the pictures of this film are anyway. There is one rule for every game, and nothing that has learned
  games: no list of them, no network.
- Nearly all of the time is decoding, so each stretch of the film is read once and forwards. Going back costs a jump for every
  picture.
- An attempt is over where something to wait for begins, if there is anything: right before the next one next to nothing moves for
  a while, on one screen or on several (`WaitingBefore`). A death that is an animation counts as a part of the attempt. The last
  attempt has no next one, so the user says where it ends; the window asks for that if it is much longer than the others.
- What was found and what the user has said are not the same. `Beginning.Waiting` is found and belongs to the attempt that comes
  after it, so whichever one comes before it is over then; looking again changes it. `Beginning.End` is what the user has said, and
  counts more. It stays where it is if they add an attempt or take one away (`Attempt.EndOf`).
- Sixty places of a recording cannot be read at once. `AttemptFilm` writes each attempt as a small film of its own first, as
  large as its tile, with everything the user has chosen in the editor but the margin around the picture (`Exporter.WritePiece`),
  then the film out of these. They lie in a folder that the library clears away if Kadraj ends in between.
- `AttemptPlan` says what is where at which moment, and nothing else does. Tiles that are over and will not change any more are
  drawn once onto a picture of their own, and their films are closed.
- `AttemptSound` lets every tile sound from its place, all of them together not louder than a few, and at the end only the last.
- The film is as long as the last attempt, and that is always the last one that is in it: more than 64 have no room, so the last
  64 are shown, with the numbers they really have.

## Somebody in place of the camera
A character (`Project.Character`) is seen where the camera would be, speaks with the voice of the microphone and looks at the
mouse. It is a setting of the project, so it can be given to a recording that is old already, and nothing more is recorded for
it. A film of the camera is not even opened then. What Kadraj brings along is all in the code: no models, no pictures, no
network.
- `VoiceEar` hears sixty times a second how loud the voice is and how its sound lies in six bands. That tells an open mouth
  from a round or a wide one, and an "s" from both; it does not tell what was said. `VoiceScale` compares it with how this
  voice usually sounds, so nobody has to set anything. It stays in memory: nothing of the voice is written down.
- `CharacterMind` makes a pose of the mouth, the mouse, clicks and shortcuts: looks, blinks, breathes, taps along, jumps when
  somebody shouts. It takes steps of a sixtieth of a second and has no real chance in it, so the same recording always gives
  the same character. `RecordedMotion` has the poses of all of a recording; the preview, the video and Claude's pictures ask it.
- A stream does not know what comes, so there the mouth is later (`LiveCharacter.Late`), and the voice waits for it in the
  mixer (`SoundMixer.VoiceDelay`). `--character-test` measures it.
- Bodies are formulas that say how far away their surface is (`Solids`). `SolidMesh` makes triangles of them and finds out how
  much light gets to each corner; `SolidGrid` and `SolidGroup` make that quick. Eyes, mouth and fur are painted onto them by
  the shader (`Characters.hlsl`). A figure is drawn with multisampling as large as it is in the video, transparent around it,
  and laid over its card pixel by pixel.
- Without its card (`CharacterStyle.HasCard`) a character stands in front of the recording itself. In a lower corner it is on
  the edge of the video (`Arrangement`), so nothing of it looks cut off; anywhere else its body ends in an arc. The shadow of the
  camera and its border follow the outline then, both found by looking around each pixel (`Halo` in `Shaders.hlsl`) in a picture
  without hairs (`CharacterPainter.Outline`). Where the camera has a place of its own there is always a card: on the way there it
  comes in as `Pose.Ground` grows.
- `Figure.GetReady` makes the triangles and translates the shaders, side by side, once for the whole program and with the lowest
  priority (`Quietly`): a game may be running. It takes a part of a second, so it is never called on the interface's thread. A
  stream does not wait for it either and shows the empty card until then, or nobody: it shares its graphics card with the
  recording. What is behind a figure is prepared with it (`Gpu.Prepare`) for the same reason.
- Somebody whom the user has drawn (`CharacterStyle.Own`) is one to five pictures: quiet, speaking, blinking, both, shouting.
  `OwnCharacters` keeps the list of them beside the settings (`characters`), and their files under a name that is made of what
  is in them. `Take` never copies a file of the user but makes a PNG of at most 1600 pixels out of it, after a look at how large
  it is. A recording has its own copy of the pictures (`Give`): it stays the same when the list changes, and on another computer.
  Only names that Kadraj gives itself are ever opened (`OwnPictures.IsName`), whatever a project says.
- `OwnFigure` finds out where a picture was cut off: a bust stands on the lower edge, somebody with feet does not, and a photo
  needs its card. Pictures in other sizes are laid over the first one. They have no bones, but bend a little on a grid
  (`PictureVertex`). Their mouth is only open or closed (`Pose.Speaks`): `CharacterMind` has a rule of its own for that, which
  follows the syllables and does not flicker.
- `CharacterView` shows one in a window: a thread that ends when nobody looks (`CharacterStudio`) draws it, and goes on with
  the others while somebody is made ready for the first time. It never listens itself; whoever has a microphone open tells it
  how loud that is. Without a card it wants to know the edge on which it stands (`CharacterView.Ground`). It rests while the
  user works in another program, except where it floats above all of them: while something is recorded no window of Kadraj has
  the focus. A test sees that only with `KadrajWindow.PretendsFocus = false`.
- `CharacterTiles` lets the user choose: a wall of faces, the colors of the chosen one, and the switch for its card. Users read
  of a colored ground there: a card is what draws their games. Whoever comes next stands there as the one before. It is in the
  editor (`CharacterPicker`) and in the recorder, where the card of the camera opens it below the cameras (`CameraPicker`,
  `Settings.Character`). Then no camera is opened, and that card is called after the character (`DeviceCard.Call`). In the
  viewfinder it moves with the level of the microphone card, and in the bubble on the desktop with the status of the recording.
  Nothing covers a game, so there it is not in the viewfinder either: a line below the picture says so. Without a card it is
  there as in the video: on the lower edge of the viewfinder's picture, and on the taskbar until somebody drags it away. When a
  program covers the taskbar it goes down to the end of the display (`CameraBubbleWindow.Stand`). The camera alone has no place
  for it: there the camera counts, whatever is chosen.
- The user's own are on the same wall, and behind them a place for bringing another one (`OwnCharacterPicker`). They have the
  colors that they were drawn with, so there is no switch: the grounds stand in a row, and the first one is none. It has a place
  for each of the five pictures, too: in the editor below the wall, in the recorder on a second page of its board. Which one
  speaks was only a guess, so a button between the first two exchanges them. That board is
  above everything, so it closes while a question or a window of Windows is open (`OwnCharacterPicker.Outside`).
- A recording may show one of them as they were long ago. What is changed about them there is changed in the list, too, but
  nothing else of it (`OwnCharacters.Follow`), and undo takes both back (`EditorModel.Step`). A photo in the list keeps its card
  if the recording shows a drawing without one. Other recordings keep what they had until somebody presses that one again. As
  long as a list that could not be read is kept (`characters.json.bak`), all the pictures are.
- A camera never goes on by itself. As long as the settings name somebody in its place it stays off, also when that one is gone
  from the list (`RecorderWindow.CameraId`).
- A new figure needs a class in `Figures`, a shader, a value at the end of `CharacterKind` and a name in `Cast`; everything else
  goes through `Cast.All`. A jaw can be a bone of its own (`JawTurn`); all others open a painted mouth. Older versions of Kadraj
  show the cat instead, and the Mac app, which has no characters yet, the camera. `--character <dir> <name>` draws only the new
  one.

## The sound of each program
The film of the screen has the sound of the computer as it was heard, and that never changes. Beside it `ProgramSounds` writes
what each program has played into a file of its own (`sound-1.m4a` …), so that the music can be taken out of a game later.
- Every half second it asks Windows who has opened the sound device, and listens to those (`SoundCapture.OfProgram`, process
  loopback). A program often plays from a process of its own, so what belongs together is found by the name of the file, up to
  the first process. With a process one hears all those that it has started. So whoever has started another one that plays (a
  launcher its game, a chat the browser with a link that was clicked in it) is heard without that one: only those of its
  processes that play themselves, and if one of those has started the other, that one is left out (`ProgramSounds.Listened`).
- A file begins with the first sound of its program, at a block of sound (`ProgramSound.Start`). Whoever is silent gets none, and
  if only one program was heard, its file goes again: the film has the same.
- Nothing here may disturb the recording. If Windows does not want to, there is only the film's sound. `sounds.json` says whose
  the files are while the recording runs, so they survive a crash; project.json has them afterwards (`Project.Sounds`).
- `AudioMix` plays the film's sound as long as no program was changed. Then their own files take its place, all of them. Missing
  there: the alert sounds of Windows, and programs that play on an output that is not heard (`OtherOutputs`).
- `--sounds-test <dir>` tries it with files that stand for programs, and with two processes of ours that play a tone which
  nobody can hear. `--ui-sounds <dir>` is about the page in the editor.

## The desk of a stream
`DeskWindow` shows what viewers get, and lets the user take a program out of it: out of the picture (`ShieldList`, only with a
shield) or out of the sound (`SoundList`). It stands above the bar; during a game it opens by itself on another display, if
there is one (`Settings.LiveDesk`, off once the user has closed it there).
- `LiveMirror` makes the small picture from the one that was just sent, at most twelve times a second and only while somebody
  looks (`Rows`). It is read back without waiting: the stream shares its graphics device with the recording.
- `LiveSounds` says who is heard. As long as nobody is left out, the stream has the computer's sound as a whole. If somebody is,
  it is put together from the single programs (`ProgramSounds.Listener`), and a switch fades within 10 ms. The recording always
  has everything. Then missing in the stream: the alert sounds of Windows and whoever comes after the twelfth program; a program
  that is new is heard about half a second late.
- If Windows cannot tell the programs apart, a program that was left out must not be heard by mistake: viewers get nothing of the
  computer's sound, and the bar says so. The user can let all of it be heard again.
- A stream goes together with a recording, or with only its last seconds (`RecordingOptions.Replay`): then nothing but clips is
  written to the disk. When the user ends it, the stream is over within a moment (`RecordingSession.EndLive`), also if a clip is
  still waiting for the disk.
- Programs that were left out are remembered (`Settings.LiveQuiet`). The microphone is not: every stream begins with it.

## The director
The camera, or whoever stands in for it, comes forward when the user speaks, moves beside the screen when they talk for a while
and nothing happens, goes back to its corner when things get busy, and jumps forward when they shout. `DirectorRules` decides
that from four things: how loud the voice is, how loud the computer is compared with what is usual there, how much the mouse is
used (nobody watches it in a game), and shouts (`Reactions`). It does not know which game it is, asks nobody on the internet and has learnt nothing.
- A look stays for at least 1.2 seconds. A shout alone is no speech. Where the computer has been heard, a mouse at rest is not
  enough for the camera to move beside the screen: many games are played without it. It has to be quieter than usual as well.
- In a stream (`Settings.LiveDirector`, off at first) the rules look one second ahead, so the stream runs one second behind.
  What has been sent is never changed. The user can let the director rest until the stream ends (`LiveSettings.IsDirectorOff`).
- The recording keeps what the director did as layouts that can be edited (`LayoutPart.IsAuto`). In the editor "Kadraj Yönetsin"
  does the same for every recording with a voice. It listens twice, the first time only for how loud the voice is.
- A layout that the user changes belongs to them (`EditorModel.KeepDirected`), and the director works around it. If the camera
  gets another place, size or format, its layouts follow.
- The limits were chosen with made-up evenings and one real recording of a game.
- `--director-test` tries the rules and a stream to nobody, `--ui-director <dir>` the buttons for it, `--direct <project>` prints
  what it would do with a recording and changes nothing.

## The replay
One key (Ctrl+Alt+T, or a letter near it) or a button on the desk, and viewers see the last four seconds once more at half the
speed (`LiveReplay`). Then the stream goes on with what happens by then; the recording has nothing of it but a mark.
- It shows the pictures that were sent, from the packets of the encoder, which stay in memory (`Backlog`). So nothing is seen
  that viewers have not seen already, and until somebody presses the key it costs next to nothing. `Mp4Writer.InMemory` makes a
  film of them, which `VideoReader` reads without a file.
- What came before a pause, before "Birazdan dönüyorum" or before the user took a permission back is not shown again, and a replay
  that is running ends at once (`Forget`). In a stream that runs behind, the end of a pause is known before it is sent.
- The computer's sound comes with it, an octave lower. The microphone stays live, so that the user can talk about it. That is
  why `SoundMixer` can give both apart from each other.
- Viewers miss what happens during these eight seconds. Pressing the key again goes back at once.
- `--live-replay` tries it in streams to nobody whose screen gets brighter all the time, so that every picture says from when it is.

## After a stream
- While the chat is shown, the recording counts its messages, for every two seconds (`RecordingEvents.Chat`): numbers only, nothing
  of who wrote or what. Where many more come than usual around that time, something has happened some seconds before. `HighlightFinder`
  counts that as one more reason; whatever else says when it was knows it better than the chat does.
- When a stream has ended, `StreamMoments` listens to the recording and tells the user how many moments there are. Reading the
  screen takes minutes and waits until somebody opens the window: whoever has streamed may still be playing.

## What a stream may show
With a shield (`LiveSettings.Shield`) viewers only see the windows of programs that the user has allowed. It is a rule about
who may be seen, not a list of what is dangerous: a program that nobody has thought of stays hidden.
- The stream is a moment behind (`LiveSettings.Delay`, `PictureDelay`, `SoundDelay`): screen, camera, sound and mouse wait for
  the same time. So what comes up is known before the picture in which it begins is sent. What waits when the user pauses is
  never sent.
- `WindowWatch` lists the windows from the top one down with `FindWindowEx`; `EnumWindows` leaves out notifications and the
  start menu. `Divide` cuts the picture into the parts that belong to one window each. What belongs to nobody, or to somebody
  unknown, is hidden, and so is everything if the list cannot be made. A window that clicks go through (a frame counter) counts
  as a part of what lies below; the user hears whose it is (`ShieldStatus.Glasses`).
- The user chooses in the recorder (`ShieldCard`), and while it streams at the desk (`DeskWindow`, above the bar or from the menu
  beside the clock); both have the same `ShieldList`. A permission counts at once, one that is taken back also for what
  still waits. Programs are known by `Programs.KeyOf`, not by the titles of their windows. A program in front of the user that
  viewers cannot see is asked about in the bar after a second, once in a stream (`ShieldStatus.Front`, `ShieldQuestion`).
- Who records a game does not have to choose it: the first program that fills the display for a second and a half is let in
  (`ShieldRules.LetsGameIn`), never a browser or something of Windows, and never a second one. A tool that selects a part of the
  screen fills it, too, with a picture of everything that is open.
- `StreamShield` looks 25 times a second on a thread of its own. A picture shows a place only if all looks around its time say
  that it may. When nothing may be seen a card is shown; camera, character and sound go on. If a look fails everything is
  covered until one succeeds again.
- Between two looks a window that is dragged is somewhere else in every picture, and it may turn back meanwhile. So as long as
  it moves, a hidden one covers its whole way and once more as much (`WindowWatch.Move`), and one that may be seen opens only
  what it covered all the time. `--shield-desk` tries that with real windows on GitHub's machines.
- `ShieldPainter` paints the covers into the waiting picture itself, before anything else reads it. Their colour comes from
  what may be seen around them, never from what is below: `--shield-test cover` compares the result bit by bit.
- `TextWatch` helps with what stands in windows that may be seen: mail addresses, telephone and card numbers, keys, codes,
  addresses, and words that the user has named (`NeverShown`, in Windows' store of passwords and never in a file). It is a help, no promise, and has to be called that everywhere. `ScreenReader`
  is the text recognition of Windows; nothing leaves the computer and nothing that was read is written down. `InkFinder` finds
  lines of text without reading them: what looks like text and cannot be read is hidden as well.
- A page is read when it has changed (`TileMap` compares tiles of 32 points), in three pieces at the same time. While it is
  scrolled every picture is another one; then rows of points are found again, and the covers go along with what they lie on.
  What nobody has read yet is blurred. Films and games in full screen are not read. When a game gives way to a window
  that is read, that window is in the picture before Windows tells of it, and it is still there for a moment when the game has
  come back: meanwhile its whole place is blurred in the stream (`StreamShield.Overlooked`), unless it is the game itself that
  fills the display again right after.
  A line that touched the edge of the page when it was read, or was only partly there, counts as unread: it was read wrong, and
  nobody would look at it again. A line on the border of two pieces belongs to both. For a picture that nobody had time to look
  at, the covers go all the way between the ones before and after it, and where nobody can tell how far a page was scrolled
  (`Drift`), from top to bottom of what was scrolled. A word in between that has not moved is no reason to stop there: it may
  belong to a window that is always on top, or to a picture behind the text. The recording covers such a way only for as long as
  it shows those pictures. Such gaps are rare and depend on the moment: `--shield-test scroll` looks for them by scrolling at
  random, `--shield-scrolls <first> <count>` does it hundreds of times.
- The rules (`PrivateText`) expect that letters are mixed up and spaces are read where there are none, and hide rather one thing
  too many. Whoever writes a page must not be able to stop them: each has a time limit, and a line that reaches it is hidden.
  An English Windows reads a zero with a stroke in it as "ø" or "€"; `PrivateText.Straight` puts that right before the rules
  see it.
- The recording beside the stream has everything on the disk, but it must not show by accident what viewers did not get to see.
  `ShieldNotes` keeps in mind what was hidden when and where, `RecordingEvents.Hidden` has it, and the project begins with a mask
  over each of these places (`Mask.Origin`). Only the user can take them away. `thumbnail.jpg` has them painted in, and nothing
  zooms to a click in a covered window. What moves is noted in steps, as large as its way: rather too much than a corner of
  something too little, but never so many that nobody could work with them. Pictures that the stream never sent, before a pause
  or at the end, are looked at as well.
- Somebody looks for texts 30 times a second at most, and the recording can have twice as many pictures. `PictureTimes` knows
  when each of them came to the screen. If nobody has missed one, a cover begins with the picture that it belongs to; otherwise
  everything between two looks is covered along the way that it has gone (`TextWatch.Lower`), and if nobody has looked for half
  a second the whole picture is blurred for that time. The same if the user has paused before anybody could look: people pause
  because something comes up that is not meant for others. What flashes up between two looks and is gone again stays unknown, in
  the stream as well.
- In the editor all these places are one thing, however many there are: `EditorModel.GroupOf(MaskOrigin)` stands for them in
  `Selection`, the timeline shows one bar for each stretch of time, `HiddenOverlay` the places of the moment, and a click chooses
  one of them. The delete key does not uncover them all; that is asked first. A mask that the user changes is theirs from then on.
- The same reader finds private texts in films that are there already ("Özel Bilgileri Bul", `PrivateSearch`, `FilmSearch`).
  Nobody waits for the next picture there, so it is done more thoroughly: new text is read as soon as it stands still
  (`TextWatch.IsPatient`), ten times a second while a page is scrolled, and `FilmTracks` goes after every private place back to
  where it came up and ahead to where it is gone. Compression changes pixels on which nothing has happened; `SteadyPicture`
  takes that back first, or everything would always be new. What cannot be read stays as it is, unless a label tells what it
  is: in a game hardly anything can be read, and the user can look at the result. A name like `Player@Guild` is no mail address
  there. Several parts of the film are searched at the same time, as many as half of the free memory is enough for.
- In a screenshot the same reader works once ("Özel Yerleri Bul", `ShotPrivacy`) and adds a hiding place for each of its finds;
  all of them are one step of undo.
- What was found is one step of undo, and a new search takes its place. A mask that the user has changed has no origin any more
  and stays.
- If the recording is cut off, `hidden.json` knows what was hidden up to ten seconds before. The whole picture is blurred after
  that, because nobody can tell.

## Deleting
Deleted recordings go to the recycle bin (`RecycleBin`). Where there is none, or if the recording is larger than it,
Windows would delete it at once without a word (the flag `FOF_WANTNUKEWARNING` helps only in the second case). Kadraj
finds out before it asks and says so in the question.

## Files
`Videos\Kadraj\<id>.kadraj\` has the layout of the Mac: `project.json`, `events.json`, `screen.mov`, `camera.mov`,
`thumbnail.jpg`, and `transcript.json` once the speech has been written down. Folders can be copied between the two. While it
is being recorded there are `recording.json` and the index files as well, and `hidden.json` beside a stream with a shield.
- Positions and the capture size are in points (pixels divided by the scale of the display), as on the Mac.
- `Json.cs` maps objects field by field and is tolerant: an unknown value costs only itself. Unknown keys survive saving.
- "Edit lists" say which parts of a track are the film, and where it has nothing. Movies of the Mac have them, and films
  that were cut without being encoded again. Every version of Windows makes something else of them, so it does not get to
  see them (`FilmStream`): `Mp4Info` reads what they say (`FilmPart`), `VideoReader` and `AudioReader` follow it.
  `Mp4Info` also knows the height of HEVC files, which Windows reports wrongly for some.
- Videos that Kadraj has not recorded (what they have to look like is told in the document of the Mac):
  `FilmQueue` (one after the other, the library shows how far it is) ->
  `FilmImport` -> `FilmFile.Look` (what kind of file it is, and whether a picture and some sound of it can really be
  decoded). Everything is made in a folder `<id>.part`, which gets its name at the end. A file of a gigabyte or more gets
  a second name instead of being copied (a hard link), if it is on the same disk. A smaller one is copied: a video that is
  exported again under the same name would change in the library, too.
- Of such films Windows does only half. It reports that a picture has to be turned, that its pixels are not square and
  that it is HDR, but does nothing about it; the shaders do (`Shaders.hlsl`). What it says about colors comes from two
  places: the type of the stream has what the file says, the type that the decoder gives has what the pictures say
  (`SampleFormat`). Windows 10 and Server 2022 leave the first one out, so `Mp4Info` reads it from MP4 and MOV files
  itself. Sound with more than two channels is mixed here (`AudioReader`), because Windows makes nothing of it or
  too little. Films that are written in pieces have no length: `Mp4Fragments.Complete` gives our copy an index.
- `Mp4Info` and `Mp4Fragments` read files of strangers: sizes are compared before anything is added to them, boxes in boxes
  are followed 16 deep, and what an index promises is only believed as far as the file goes.
- Not done: an MKV film that is marked as turned is shown lying, because Windows does not say so for MKV.
- `share\` in the folder of a recording holds a video of it that is small enough for a chat (`ChatCopy`): whoever pastes it
  needs a file that stays where it is. The folder may come from somebody else. So `ChatCopy` only remembers as long as it
  runs what the video was made of, and takes nothing for finished that it has not made itself; and if `share` is a link
  that leads somewhere else, the link goes and nothing is written or deleted there (`Files.CreateFolder`).
- Windows plays HEVC, AV1 and VP9 only with extensions from its store. Which one is missing is said by name.
- Settings, saved styles: `%APPDATA%\Kadraj`. Log of unexpected errors, of all threads: `%LOCALAPPDATA%\Kadraj\log.txt`.
  The tests of the interface fail if there is anything in it.

## Rendering
`Scene` is built from a project for one canvas size: every rectangle, the path of the cursor and the zooms. It is
immutable, so the preview can draw one while the editor prepares the next. `FrameRenderer` draws it with Direct3D 11. The
rules and constants are those of `FrameRenderer.swift`, and both have to show the same picture. Where Core Image does
something particular (linear light for blending, the film grain, how masks average), the shaders do it, too.

- Blending happens in linear light, through sRGB views. Pictures are resized in two passes with Catmull-Rom (`Resampler`).
- The background is drawn once and kept, unless it is the recording itself (`FrameRenderer.Filling`); everything else is
  drawn for every frame.
- Video pictures are NV12; `Shaders.hlsl` converts them with the matrix of the file. Encoders work in blocks of 16 rows
  and fill up the last one with anything: what is read stays inside the visible size (`SetColors`), otherwise the last row
  of a recording gets a green tint.
- A file does not say where its colour samples lie. Windows takes the usual place, on every second column; the Mac takes
  them as centred. A recording that is opened on the other system has its colours half a pixel aside, which nobody sees.
- Without a graphics card Windows gives a software device ("Microsoft Basic Render Driver"). Everything works, more slowly.
- The camera can also be a part of the film itself, as in a stream (`Project.Face`). Then that part of the same picture is
  drawn where the camera belongs: it is never mirrored, and what the user has covered in the film is covered in it as well.
  A film of a camera always wins. Older versions do not know the key and show no camera.
- `FaceFinder` looks for that part: Windows knows faces in single pictures, and the one that stays in its place and moves
  a little belongs to the player. Around it, the camera ends at straight lines that are there in all pictures and beyond
  which everything keeps changing. The editor only puts its frame there, the user confirms it; Claude is told the place.
- A part of the recording that fills its place in the video goes on filling it when the place gets another shape
  (`Arrangement.KeepFilled`, after every change in the editor). "The face above, the game below" (`Arrangement.Stack`) is
  nothing but that: upright, no margin, the camera on top, and the screen cut to the shape of what is left.

The same renderer serves the preview, the thumbnails and the export. `Exporter` writes into a temporary file beside the
destination and replaces it in one step. Windows does not replace a file that a player still shows: that is said before
the work begins, and if it happens later the video gets a free name beside it. `VideoEncoder` takes the encoder of the
graphics card, or that of Windows. The first kind must come to an end before it is closed, also if nobody wants the
video any more, and it hears that nothing more comes only after it has given back all pictures (`Drain`). Otherwise that
of NVIDIA waits for itself for five seconds now and then, or crashes the whole process. The HEVC encoder of Windows
itself crashes the process if a picture has more than 3072 rows; such videos become H.264 when the graphics card cannot
make them (`VideoEncoder.MostRows`).

A video that has to fit into something (`ExportSettings.SizeLimit`, megabytes) gets a constant quality instead of a
constant average, so that the bytes go where something happens. `Exporter.Try` writes a few short pieces with two
qualities, `Fit` chooses the largest picture and the best quality from that, and the file is written again if it got too
large or much smaller than allowed. A made-up encoder is enough to try the rules (`--fit-test`).

## Editor
`EditorModel` never changes a project in place: each edit makes a copy, undo goes back to the old one. Drags coalesce into
one step. `PreviewPlayer` draws and plays on its own thread; the last wish of the interface counts. `Tracks` is the
timeline, `PreviewOverlays` what can be moved in the picture (camera, crop, masks, zoom), `Inspector` the panel on the right
with a page for everything that can be set (`InspectorPages`, `CameraPage`, `TextPage`). What is selected in the timeline brings
its page along. `IdleRules` has the rules of `IdleParts.swift`.

- The pages are made of the rows of `PanelPage`. A row shows what there is after every change, and dragging its slider is one
  step of undo, however long it takes.
- A choice shows what it does on the user's own video. `Glimpse` is the one picture of it for all of the panel.
- What the windows for videos and for screenshots have in common is written once: `BackgroundParts` (what lies behind them),
  `HeadBar` (the tools in the title bar) and `Design/Finder.cs` (corners, knobs, crop and labels over a picture).

## Interface
WPF, built in code; the looks of the controls are in `Design/Styles.xaml`, which is read when the program starts. Windows
draw into their title bar (`KadrajWindow`), questions are `Dialog`s. Everything can be used with the keyboard and has a
name for screen readers (`Ui.Tip`). The keys of the editors work wherever one is, but whoever has gone to a control with the
Tab key uses that with them: `KadrajWindow.IsForControl` says whose a key is, and `IsHeld` whether it only repeats itself. One
press closes, deletes or makes one thing. A control out of which Delete takes something says so (`KadrajWindow.SetDeletes`):
otherwise the clip that is chosen in the editor would go instead. Lists are `Picker`s, which give the keyboard back when
something was chosen with the mouse, and keep it when it was chosen with the keys; `CameraPicker` does the same. As long as such
a board is open the keys must stay in it: in the window behind Enter starts a recording. Tests type with `UiTest.Type`, which
goes the way of real keys without touching the keyboard.

The idea of the look is the viewfinder. What holds it together:
- **Four corners** (`Design/Corners.cs`). Red ones stand only around what is recorded, white ones mark what is chosen among
  pictures.
- **Colours have names** (`Design/Theme.cs`), and there are four sets of them: `Day` and `Night` for windows, as Windows is set
  for programs; `Glass` for the viewfinder and for what floats over a recording; `Studio`, neutral greys, for the editor, so that
  it does not colour what one looks at. `Theme.Paint` gives an element the name of a colour instead of the colour: it takes the
  one of the place where it stands, also when Windows changes from light to dark. What draws itself has a dependency property
  for each colour.
- **A colour means something.** Red records or streams, green is on or works, what is chosen is a light plate with dark letters.
  Only one thing in the title bar of a window may be the lightest: in the library that is the button that makes something new, so
  the row of its pages (`PillRow`) is quiet there.
  In the editor zooms are blue, layouts yellow and masks green, in the timeline as on the button that adds one.
- Nothing is told by colour alone, and a sign that not every program has gets a word beside it.
- The font is Manrope, in three weights and inside the program (`res/fonts`, made by `scripts/make_windows_fonts.py`; the
  SIL Open Font License beside them). Signs come from the icon font of Windows 11, or that of Windows 10 (`Glyph`).
- What moves is short and shows what goes where (`Design/Motion.cs`); if Windows is set to do without, so does Kadraj.
- What can be done with something stands on it: the ways to a clip below the picture of the game (`Viewfinder`), the copy for a
  chat on the picture of a recording (`ChatButton`, only if it is short enough), "Kopyala" on a screenshot. A menu may repeat it,
  but it is not the only way. Pictures can be dragged into other programs (`DragOut`).
- A window that gets narrow loses words, never a way. The tools in a title bar give up theirs group by group (`HeadBar.Give`)
  and keep their signs and their tips; in a row what only explains goes (`Ui.GivesWay`).
- A list is one stop for the Tab key, and so are things of which one is chosen (`Ui.OneStop`): one arrives at the chosen one,
  and the arrows go on from there.
- The ring around what has the keyboard (`FocusRing`) has the corners of what it surrounds: it takes them from `Look.Radius`, and
  without that both of its ends are round. Where something scrolls, what gets the keyboard comes into view with some room around
  it (`Theme.GiveRoom`). `UiTest.RingsAreWhole` goes through a window with the Tab key and finds the rings that something cuts off.

Before a recording Kadraj looks and listens only while somebody can see that it does: the camera (`CameraWatch`) and the
microphone (`SoundLevels`) are on while the recorder is in sight and the window in use, and nothing of either is kept. As long
as the recorder is open, the shortcut begins what is chosen there, as if one had pressed its button; otherwise it records what
was recorded last, with what is chosen by now for the camera, the character, the sound, the clips on a shout and the keys
(`RecordingCoordinator.TakeDevices`).
All windows of Kadraj go away then, also questions that are still open: they would be in the recording
(`KadrajApp.CloseQuestions`). Afterwards they are back, but not in front of a game or of another program that is in use by
then. One that fills the screen waits in the taskbar in that case: WPF throws when such a window shall be shown without the
front (`KadrajWindow.ShowAgain`).

What Kadraj shows beside a recording (`OverlayWindow`: the bar, the camera, the signs, the card of a screenshot) is in no
picture. Windows Server 2022 refuses that for windows that WPF makes transparent, and Windows 10 is so close to it that it
probably does, too (`Desktop.CanHideLayered`). There these windows are glass, which Windows makes transparent itself. Glass
does not let clicks through, so it is cut to what can be seen of it, and a sign goes away while the pointer is on it. Tooltips
cannot be glass: there are none while something is recorded. So every new `OverlayWindow` has to say how round it is and how
far its shadow goes (`Corner`, `Shade`), and whether it is only there to be seen (`IsOnlySeen`). `--own-windows` looks at all of
that on GitHub's machines.

Things that cost time once: in a `Window`, `Resources` and `Text` are members of WPF, so write `Rendering.Resources` and
`App.Text`; implicit styles do not reach derived classes; an element that only fills space returns an empty size from
`MeasureOverride`; `ShowDialog` disables every window of the thread; menus and tips are windows of their own and get neither
the font nor the colours of the one they belong to (`Theme.Install`). Measuring a child or `InvalidateVisual` inside of
`ArrangeOverride` asks for the next layout at once, forever: everything works, at a tenth of the speed. What `UI Automation`
presses raises `Checked`, not `Click`.

## What is said
The rules for a text are those of the Mac (see there). It is written down on this computer, for nothing, and no sound leaves it:

- `SpeechModel` knows a model for every language that works, at the moment Turkish and English (transducers of NVIDIA NeMo;
  the Turkish one was trained by ufakai). They are 35 and 105 MB, so they are not in the program: the first one who needs one
  has it fetched from the release `speech` of this repository. `scripts/speech_model.py` makes them, and its head says how they
  get there. Size and SHA-256 are in the program; anything else is thrown away. What breaks off goes on where it was. They lie
  beside the settings (`speech/`), with a sum of what was unpacked: if Windows ML does not take them, that tells whether they are
  damaged and have to be fetched again, or whether this computer cannot run them.
- `Ear` runs them with Windows ML, which every Windows since version 2004 has. That of 2004 knows ONNX up to opset 11, and
  nothing newer than that is in the models: the script writes them down again in those words. The weights stay as they are.
- It takes 700 MB of memory and all processors for a while, and Windows ML gives neither back while the program runs. So
  `Listener` has a second process do it (`Kadraj.exe --listen`, below normal priority). It gets sound and answers words through
  its own input and output, and is gone as soon as nobody wants more.
- `Recognizer` only sends what is speech, in pieces of 6 to 20 seconds that end in a silence (`Tape`), at an even loudness.
  The words come back with the moment at which the model was sure of them. That is not where they begin: `WordTimes` looks for
  that in the sound itself.

About 6 of 100 words are wrong in clean speech, and it is some 20 times faster than speaking. Whoever changes something in
`Ear` or in the models has to measure both again, on Windows Server 2022 as well.

`Transcription` belongs to the editor and runs in a `Job`; closing the window asks first, because the text would be lost.
`SpokenList` shows the text: one row for each sentence, made only when it can be seen. Titles and chapters for YouTube are
written by whoever the user has connected (`Accounts`); only the text goes there. Kadraj 2 had both done by wiro.ai, with a key
of the user. That key is deleted when Kadraj starts (`Accounts.ForgetWiro`), unless an older Kadraj that came the other way
(Store or download) is on this computer as well and may still need it.

`SubtitlePainter` draws the lines, `SubtitleDesign` has the twelve looks. Their fonts are in `res/letters`, unchanged as their makers
published them, and apart from the font of the program: Windows opens all files of a folder as soon as it needs one. `SubtitleFont`
knows which weights each of them has, because Windows fattens a font without a bold one, and which have only capital letters: those
would show "ılık" and "ilik" alike, so their text is made of Turkish capitals first. It also keeps "fi" from becoming one sign without
a dot. Another font needs a line there and one in `res/licenses.txt`, which is what "Kadraj Hakkında" shows; `--speech-test` looks for
its letters, its licence and whether it fits.

`ReadyClip` puts it together for the page "Yapay Zekâ": the best moment, upright, with subtitles in the look that was chosen. The
video can be edited meanwhile, so what is covered in it is looked up at the very end.

## Setup (App/Setup.cs)
There is no installer. `Kadraj.exe` started from anywhere but its own folder offers to copy itself to
`%LOCALAPPDATA%\Programs\Kadraj`, with an entry in the Start menu and in the list of apps. A newer one offers to replace
the installed one, which quits first (not while recording). `Kadraj.exe --uninstall` is what the list of apps calls: it
removes all of it and leaves the recordings. No administrator is needed for any of this.

Before all of this, `App/Requirements.cs` looks whether this Windows is new enough and has Media Foundation. The "N"
editions lack it until the user adds the Media Feature Pack.

Only one Kadraj runs at a time; a second start brings the first one forward, or asks it to quit if it is an older version.
Processes that only answer Claude do not count (`McpServer.IsServer`).
`App/UpdateChecker.cs` works as on the Mac and offers only releases that contain a file for Windows.

**From the Microsoft Store** (`App/StorePackage.cs`, `store/`) it is the same file in a package. Windows installs, updates and
removes that, so Kadraj offers neither to be installed nor a newer version. What is different in there:
- Its folder is another one after every update, and nobody else may start something in it. Other programs (Claude) start it by
  the name that Windows keeps in `%LOCALAPPDATA%\Microsoft\WindowsApps`.
- New files in `AppData` land in a folder of the package that other programs do not see; those that are there already are
  changed where they are. Whatever others have to find goes to `StorePackage.TemporaryFolder`.
- A program that is started by one from the Store seems to belong to the package of that one. So the package counts only if
  `Kadraj.exe` lies in it.
- The downloaded Kadraj and the one from the Store share settings and keys. Whoever removes the first one keeps them.
`tests/store-test.ps1` tries all of this with a real package, and updates it to a later one, on GitHub's machines only (workflow "Store").

## Dev tools and tests
`Kadraj.exe --help` lists the commands. Most of them need no window:
`--make-sample`, `--frame`, `--timeline`, `--export`, `--backgrounds`, `--json`, `--compare`, `--media-info`, `--devices`,
`--reactions <project> [seconds]` (where in a recording the user got loud enough for a clip), `--highlights <project>` (its best
moments; nothing is changed), `--attempts <film or project> <seconds> <dir> [speed]` (all attempts that begin like the one at this
place, and their film; nothing is changed), `--character <dir> [name]` (all characters or one, and their poses; with a folder of pictures the
one that they make), `--character-voice <dir> <sound>` (how one of them says something), `--shield-find <dir> <ending>` (what counts
as private in the pictures of a folder), `--shield-read`, `--shield-cover` and `--shield-windows` (counts windows, names none).

Tests: `--media-test` (encoders and files), `--encoder-test` and `--cancel-test <project>` (end encoders and exports at
every possible moment; run them for some minutes after changes to `VideoEncoder`, on a real graphics card),
`--replay-test <dir>` (the last seconds in memory, and clips of them, picture by picture; no window, nothing to hear),
`--reaction-test` (what is a shout and what is none, with made-up voices; silent), `--director-test` (where the camera goes), `--highlight-test` (which moments are the
best ones, with made-up recordings and a made-up game; silent), `--ui-highlights <dir>` (the same game in its window, and the
clips of it; nothing can be seen or heard. With a recording as a second argument it only makes pictures of the window),
`--attempts-test <dir>` and `--ui-attempts <dir>` (another made-up game, in which somebody tries eight times: whether all are
found, whether every tile of the film shows its own at the right moment, and the window; nothing can be seen or heard),
`--character-test` (a mouth and a made-up voice, in a recording and in a stream; the pictures of all characters, and those of
the user: their files, their list and what a recording has of them; silent),
`--ui-character <dir>` (choosing one in the editor, what the preview shows then; nothing can be seen or heard),
`--ui-shield <dir>` (what a stream did not show, in the editor),
`--shield-test [part] [dir]` (that a stream shows only what it may: made-up windows and pages, down to every point of the pictures
that are sent; nothing can be seen or heard. `time` measures it, `texts <dir>` puts there what viewers see),
`--fit-test <dir>` (files that may not
be larger than so much) and `--ui-chat <dir>` (the same from the library and in the export window; nothing can be seen),
`--shot-test` (screenshots: what is meant, the files, the forms on the clipboard, how late the picture is, and whether those from
before it belong to their moments; silent) and
`--ui-screenshot <dir>` (from the shortcut to the file and to what is drawn on it, on a made-up desktop with two displays;
nothing can be seen),
`--own-windows <dir>` (what is shown beside a recording is in no picture and does not get in the way of the mouse; opens windows
and clicks, only on GitHub's machines),
`--ui-replay <dir>` (what can be chosen for the last seconds; nothing can be seen),
`--live-evil` (servers of its own that mean harm, refuse, hang up and come back),
`--face-test <dir>` (the face above the game, also out of a film that shows both, measured in what is drawn),
`--recycle-test <dir>` (puts something in the recycle bin only on GitHub's machines), `--session-test <dir>` and
`--capture-test <dir>` (record windows of their own), `--camera-test <dir>` and `--ui-camera <dir>` (record a camera alone,
which is a film; nothing of it can be seen or heard), `--ui-idle <dir>`, `--ui-setup <dir>`, `--ui-library <dir>` (the library
with made-up recordings and screenshots, from none to many), `--ui-live <dir>` (what a recording and a stream look like, in every
state), `--ui-editor <dir>` (the editor: its panel, the timeline and the window for exporting; it presses what stands there) and
`--ui-shots <dir> <camera video>` (one picture of every other window),
`--ui-test <dir> <camera video>` (the whole interface, off the edge of the desktop), `--ui-game <dir> <camera video>` (the
same for games: what is on top of them, and their clips), `--ui-edit <dir>` (edits the recording
of the library in that folder, exports and deletes it), `--speech-test <dir>` and `--ui-text <dir>` (everything about the text;
`FakeSpeech` is the server that has a model, and the ear). `--transcribe <language> <file> <text>` is the real thing. They never touch the recordings, the
settings, the clipboard or the installation of the user: `UiTest.Start` chooses another library, and stops if somebody has
opened one before. So nothing that needs `ProjectStore.Shared` may be a `static readonly` field. Their output is Turkish
and ends with "TÜMÜ GEÇTİ" or the number of problems.
A test that types into a window gets the keyboard from Windows, wherever that window lies, and whoever works or plays on this
computer loses it. So all that begin with `--ui-`, except the two that record the screen, start themselves once more on a desktop
of their own (`Interop/Apart.cs`), where there is no taskbar either. `KADRAJ_TEST_DESKTOP=1` keeps them on the one that everybody
sees, and on GitHub's machines (`CI=true`) they always run there. What Kadraj opens outside of itself (a folder, a page in the
browser, the Claude app) would still come up in front of that person. All of it goes through `Outside.Open`, and there a test
only writes it down.
`scripts/claude_test.py <exe> <sample> <folder>` tries `Kadraj mcp` from outside, with a recording of `--make-sample`.
`scripts/film_test.py <exe> <sample> <folder>` makes films like those of phones and other recorders, and broken ones, opens
them (`--film <video> <library>`) and compares their pictures. `--ui-films <dir> <video>...` does the same with the window of
the library.

`tests\desktop-test.cmd` uses the program like a person, with the real mouse and keyboard: installs it, takes screenshots of
the real desktop and of something like a game, puts somebody in the place of the camera, records, edits, exports, updates
(from 2.0.0 as it was published) and removes it. It refuses to run anywhere but on GitHub's machines.

The workflow "Windows" runs all of them twice: on Windows Server 2025, a relative of Windows 11, and on Windows
Server 2022, the nearest relative of Windows 10 that GitHub has.

Environment variables for trying things: `KADRAJ_LANGUAGE=tr|en`, `KADRAJ_THEME=light|dark`, `KADRAJ_LIBRARY=<folder>`,
`KADRAJ_SETTINGS=<file>`, `KADRAJ_SHOTS=<folder>` (screenshots), `KADRAJ_SETUP=<folder>`, `KADRAJ_WARP=1` (software
rendering), `KADRAJ_SOFTWARE_ENCODER=1`, `KADRAJ_HDR=1` (captures as from an HDR display), `KADRAJ_GLASS=1` (as if Windows
did not hide transparent windows).
