#!/usr/bin/env python3
"""Uses Kadraj as Claude does (Kadraj mcp, the Model Context Protocol over input and output) and compares the answers.

    scripts/claude_test.py <Kadraj> <sample> <folder>

  <Kadraj>  Kadraj.exe, or on a Mac Kadraj.app/Contents/MacOS/Kadraj, built with KADRAJ_TOOLS=1
  <sample>  a recording made with "Kadraj --make-sample", on a Mac "--make-claude-sample"; it is only read
  <folder>  empty or not there yet: the library, the settings, the exported videos and, in "pictures", what Claude saw

No account is needed, nothing leaves the computer. Ends with 1 if something is not as it should be.

Both apps have to give the same answers. Only this is different on a Mac:
  - The language and the folder for exports are launch arguments, because there are no settings in a file.
  - The films of a version are clones and have no second link. They share their blocks on the disk instead.
  - macOS may write something about itself to the standard error, so only the standard output has to be clean.
  - A version that is open in an editor is told by a lock, which is tried here. Windows goes by the title of a window.
  - Nobody can stand in for the camera there yet.
"""
import base64
import ctypes
import hashlib
import json
import os
import pathlib
import queue
import re
import shutil
import struct
import subprocess
import sys
import threading
import time
import traceback
import uuid
import zipfile
import zlib

IS_MAC = sys.platform == "darwin"
if IS_MAC:
    import fcntl

VERSION = "io.modelcontextprotocol/protocolVersion"
CAPABILITIES = "io.modelcontextprotocol/clientCapabilities"
PRESENT = {VERSION: "2026-07-28", CAPABILITIES: {}, "io.modelcontextprotocol/clientInfo": {"name": "test", "version": "1"}}
TOOLS = ["list_recordings", "read_recording", "look", "edit_recording", "export_video"]

app, sample, folder = None, None, None
problems = 0


def check(what, is_right, seen=""):
    global problems
    if not is_right:
        problems += 1
    print(("  ok     " if is_right else "  WRONG  ") + what + ("" if is_right else "\n         " + str(seen)[:1500]), flush=True)


# ---------------------------------------------------------------------- The other end

class Kadraj:
    """One process that answers until its input ends."""

    started = []

    def __init__(self, library="library", command=None):
        there = dict(os.environ, KADRAJ_LIBRARY=str(folder / library), KADRAJ_SETTINGS=str(folder / "settings.json"), KADRAJ_LANGUAGE="en")
        # What ExportSheet.swift remembers, and what every app on a Mac understands.
        mac = ["-AppleLanguages", "(en)", "-Kadraj.export.lastDirectory", str(folder / "videos")] if IS_MAC else []
        self.process = subprocess.Popen(command or [str(app), "mcp"] + mac, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=there)
        self.answers, self.reports, self.lines, self.errors, self.last = {}, queue.Queue(), [], [], 0
        self.strange = []
        Kadraj.started.append(self)
        self.news = threading.Condition()
        threading.Thread(target=self._read, daemon=True).start()
        threading.Thread(target=lambda: self.errors.extend(self.process.stderr), daemon=True).start()

    def _read(self):
        for line in self.process.stdout:
            try:
                message = json.loads(line.decode("utf-8"))
            except ValueError:
                self.strange.append(line)
                continue
            with self.news:
                self.lines.append(line.decode("utf-8"))
                if "method" in message:
                    self.reports.put(message)
                else:
                    self.answers[json.dumps(message.get("id"))] = message
                self.news.notify_all()

    def write(self, line):
        self.process.stdin.write(line if isinstance(line, bytes) else line.encode("utf-8") + b"\n")
        self.process.stdin.flush()

    def send(self, method, params=None):
        self.last += 1
        self.write(json.dumps({"jsonrpc": "2.0", "id": self.last, "method": method, "params": params or {}}, ensure_ascii=False))
        return self.last

    def tell(self, method, params=None):
        self.write(json.dumps({"jsonrpc": "2.0", "method": method, "params": params or {}}))

    def wait(self, number, seconds=180):
        key, end = json.dumps(number), time.time() + seconds
        with self.news:
            while key not in self.answers and time.time() < end and self.process.poll() is None:
                self.news.wait(0.2)
            return self.answers.pop(key, None)

    def ask(self, method, params=None):
        return self.wait(self.send(method, params))

    def use(self, tool, **arguments):
        """Returns the text, the pictures and whether the tool reports an error."""
        answer = self.ask("tools/call", {"name": tool, "arguments": arguments})
        if answer is None or "result" not in answer:
            return "NO RESULT: " + str(answer), [], True
        content = answer["result"]["content"]
        return ("\n".join(c["text"] for c in content if c["type"] == "text"),
                [base64.b64decode(c["data"]) for c in content if c["type"] == "image"], answer["result"]["isError"])

    def end(self):
        self.process.stdin.close()
        return self.process.wait(30)


def size_of(jpeg):
    """Width and height of a JPEG file."""
    at = 2
    while at < len(jpeg):
        kind, length = jpeg[at + 1], struct.unpack(">H", jpeg[at + 2:at + 4])[0]
        if 0xC0 <= kind <= 0xC3:
            return struct.unpack(">HH", jpeg[at + 5:at + 9])[::-1]
        at += 2 + length
    return 0, 0


# ---------------------------------------------------------------------- The protocol

def test_older_protocol():
    print("Protocol, the kind with a session")
    k = Kadraj()
    me = {"capabilities": {}, "clientInfo": {"name": "test", "version": "1"}}
    a = k.ask("initialize", dict(me, protocolVersion="2025-06-18"))["result"]
    check("answers in the version that was asked for", a["protocolVersion"] == "2025-06-18", a)
    check("says who it is and how to go about it", a["serverInfo"]["name"] == "kadraj" and "tools" in a["capabilities"] and len(a["instructions"]) > 500 and "\r" not in a["instructions"], a)
    a = k.ask("initialize", dict(me, protocolVersion="1999-01-01"))["result"]
    check("offers the newest one to others", a["protocolVersion"] == "2025-11-25", a)
    k.tell("notifications/initialized")
    tools = k.ask("tools/list")["result"]["tools"]
    check("the tools", [t["name"] for t in tools] == TOOLS and all(t["description"] and t["inputSchema"]["additionalProperties"] is False for t in tools), tools)
    check("ping", k.ask("ping")["result"] == {})
    for what, code, method, params in [("unknown method", -32601, "resources/list", {}), ("unknown tool", -32602, "tools/call", {"name": "nothing"}),
                                       ("tool without a name", -32602, "tools/call", {}), ("arguments that are a list", -32602, "tools/call", {"name": "look", "arguments": [1]})]:
        a = k.ask(method, params)
        check(what, a.get("error", {}).get("code") == code, a)
    k.write("{this is not JSON")
    check("what is not JSON", (k.wait(None) or {}).get("error", {}).get("code") == -32700)
    k.write('[{"jsonrpc":"2.0","id":"a","method":"ping"},{"jsonrpc":"2.0","id":"b","method":"ping"}]')
    check("several at once", k.wait("a") is not None and k.wait("b") is not None)
    k.write("")
    k.write(b'\xef\xbb\xbf{"jsonrpc":"2.0","id":"c","method":"ping"}\r\n')
    check("empty lines, marks at the beginning and other line ends", k.wait("c", 5) is not None)
    k.tell("notifications/unknown")
    k.tell("notifications/cancelled", {"requestId": "never asked"})
    check("what needs no answer gets none", k.ask("ping")["result"] == {} and not k.answers, k.answers)
    check("ends with its input", k.end() == 0)
    check("nothing but answers comes out", not k.strange and (IS_MAC or not k.errors), k.strange + k.errors)


def test_present_protocol():
    print("Protocol, the kind without a session")
    k = Kadraj()
    a = k.ask("server/discover", {"_meta": PRESENT})["result"]
    check("introduces itself", a["supportedVersions"] == [PRESENT[VERSION]] and a["resultType"] == "complete" and a["instructions"] and a["ttlMs"] > 0, a)
    a = k.ask("tools/list", {"_meta": PRESENT})["result"]
    check("the tools", len(a["tools"]) == len(TOOLS) and a["resultType"] == "complete", a)
    a = k.ask("tools/call", {"_meta": PRESENT, "name": "list_recordings"})["result"]
    check("a call", a["isError"] is False and a["resultType"] == "complete", a)
    a = k.ask("tools/list", {"_meta": dict(PRESENT, **{VERSION: "2099-01-01"})})["error"]
    check("another version", a["code"] == -32022 and a["data"]["supported"] == [PRESENT[VERSION]], a)
    a = k.ask("tools/list", {"_meta": {VERSION: PRESENT[VERSION]}})["error"]
    check("without its capabilities", a["code"] == -32602, a)
    check("ends with its input", k.end() == 0)


# ---------------------------------------------------------------------- A library

def number_of(project):
    """The beginning of its id, as the tools say it."""
    return project["id"].replace("-", "").lower()[:8]


def put(library, name=None, without=()):
    """Lays a copy of the sample into a library, without some of its files. Returns its id and its folder."""
    project = json.loads((sample / "project.json").read_text("utf-8"))
    if name:
        project["id"], project["name"] = str(uuid.uuid4()).upper(), name
    place = folder / library / (project["id"] + ".kadraj")
    shutil.copytree(sample, place, ignore=shutil.ignore_patterns("project.json", *without))
    (place / "project.json").write_text(json.dumps(project, ensure_ascii=False), "utf-8")
    return number_of(project), place


def replace_in_turn(new, path):
    """Puts a file in the place of another as the editor does it: not while somebody else is writing there (Files.InTurn)."""
    turn = None
    if os.name == "nt":
        name = "Local\\Kadraj-" + hashlib.sha256(str(path.resolve()).upper().encode("utf-8")).hexdigest()[:32].upper()
        kernel = ctypes.WinDLL("kernel32")
        kernel.CreateMutexW.restype = ctypes.c_void_p
        kernel.CreateMutexW.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_wchar_p]
        turn = ctypes.c_void_p(kernel.CreateMutexW(None, False, name))
        kernel.WaitForSingleObject(turn, 1000)
    try:
        return patiently(lambda: new.replace(path))
    finally:
        if turn:
            kernel.ReleaseMutex(turn)
            kernel.CloseHandle(turn)


def prints(place):
    return {f.name: hashlib.sha256(f.read_bytes()).hexdigest() for f in place.iterdir()}


def place_of(library, number):
    return next(p for p in (folder / library).iterdir() if p.name.lower().startswith(number))


def patiently(do):
    """Windows refuses a file for a moment while another program has it: Kadraj itself, or one that looks for viruses."""
    end = time.time() + 5
    while True:
        try:
            return do()
        except PermissionError:
            if time.time() > end:
                raise
            time.sleep(0.02)


def project_of(library, number):
    return json.loads(patiently(lambda: (place_of(library, number) / "project.json").read_text("utf-8")))


def place_on_disk(film):
    """Where the first block of a file lies (macOS). Two clones have the same one."""
    with open(film, "rb") as file:
        os.fsync(file.fileno())
        # F_LOG2PHYS_EXT with struct log2phys, which is packed: flags, how much from there on, the place in the file. The
        # answer has the place on the disk instead.
        answer = fcntl.fcntl(file.fileno(), 65, struct.pack("=Iqq", 0, 4096, 0))
    return struct.unpack("=Iqq", answer)[2]


def takes_no_room(film, original):
    """Whether a film of a version is the one of the original."""
    if not IS_MAC:
        return film.stat().st_nlink >= 2
    try:
        return film.samefile(original) or place_on_disk(film) == place_on_disk(original) > 0
    except OSError as e:
        print("         %s: %s" % (film.name, e))
        return False


def png(width, height, colour_at):
    """A picture with an opacity, as a drawing program writes it."""
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    rows = b"".join(b"\0" + b"".join(bytes(colour_at(x, y)) for x in range(width)) for y in range(height))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b""))


def draw_own(*names):
    """The list of the characters that the user has drawn: each is a round body that is cut off below, with a mouth in the second picture."""
    place = folder / "characters"
    place.mkdir(exist_ok=True)
    characters = []
    for i, name in enumerate(names):
        files = []
        for is_open in (False, True):
            def colour_at(x, y):
                if is_open and abs(x - 60) < 18 and abs(y - 80) < 9:
                    return 40, 10, 20, 255
                return (90 + 130 * i, 140, 230 - 130 * i, 255) if (x - 60) ** 2 + (y - 65) ** 2 < 55 ** 2 or y > 90 and abs(x - 60) < 55 else (0, 0, 0, 0)
            picture = png(120, 130, colour_at)
            files.append("character-%s.png" % hashlib.sha256(picture).hexdigest()[:32])
            (place / files[-1]).write_bytes(picture)
        characters.append({"hasCard": False, "own": {"id": str(uuid.uuid4()).upper(), "name": name, "files": files}})
    (place / "characters.json").write_text(json.dumps({"characters": characters}, ensure_ascii=False), "utf-8")
    return [c["own"]["files"] for c in characters]


def kinds_of_apps():
    """What every app that the system knows of is, by the number of its process (macOS). "Foreground" is in the Dock."""
    there = subprocess.run(["lsappinfo", "list"], stdout=subprocess.PIPE).stdout.decode("utf-8", "replace")
    return dict(re.findall(r'pid = (\d+) type="(\w+)"', there))


def made(text):
    """The id in an answer of edit_recording."""
    return text.split(", id ")[1][:8] if ", id " in text else ""


def test_reading():
    print("Reading")
    number, _ = put("library")
    mute, _ = put("library", "Çekim, yazısız", ["transcript.json"])
    k = Kadraj()
    text, _, _ = k.use("list_recordings")
    check("lists what there is", number in text and mute in text and "2 recordings" in text, text)
    text, _, _ = k.use("list_recordings", search="cekim yok")
    check("finds nothing", "No recording" in text, text)
    text, _, _ = k.use("list_recordings", search="CEKIM")
    check("finds names without their dots and hooks", mute in text and number not in text, text)
    text, _, is_error = k.use("read_recording", recording=number)
    check("tells what is said, clicked and marked", not is_error and all(t in text for t in ["says: Merhaba, bugün size Kadraj", "1.4 click 0.44,0.6", "2.1 right click 0.51,0.6", "3.6 keys Ctrl+C", "8 MARK"]), text)
    check("tells where the computer gets loud", "The sound of the computer is usually at" in text and "Clearly louder at: 7." in text, text)
    check("tells how it is edited", "keep: everything, nothing is cut" in text and "camera: corner (bottom right, size 0.24), circle, covers x " in text, text)
    text, _, _ = k.use("read_recording", recording=number, **{"from": 5, "to": 9})
    check("gives every word its time in a part", "5.5-8.55 says: [5.5]Önce [" in text and "Merhaba" not in text, text)
    text, _, _ = k.use("read_recording", recording=mute)
    check("without a text: when somebody speaks", "Somebody speaks at: 0" in text and "says:" not in text and 'written down in Kadraj ("' in text, text)
    for what, arguments, words in [("no recording", {}, "Which recording?"), ("an unknown one", {"recording": "ffffffff"}, "There is no recording"),
                                   ("an unknown field", {"recording": number, "colour": 1}, "colour"), ("a moment behind the end", {"recording": number, "from": 20}, "goes from 0 to 12"),
                                   ("the wrong way round", {"recording": number, "from": 5, "to": 3}, "later than from")]:
        text, _, is_error = k.use("read_recording", **arguments)
        check("wrong: " + what, is_error and words in text, text)
    k.end()


def test_looking(number):
    print("Looking")
    k = Kadraj()
    for what, arguments, count in [("twelve moments", {}, 12), ("the camera", {"view": "camera", "count": 4}, 4), ("the video", {"view": "video", "times": [0.5, 3, 11]}, 3),
                                   ("a part of the screen", {"times": [2], "area": {"left": 0, "top": 0, "right": 0.5, "bottom": 0.5}}, 1)]:
        text, pictures, is_error = k.use("look", recording=number, **arguments)
        size = size_of(pictures[0]) if pictures else None
        for picture in pictures:
            (folder / "pictures" / (what + ".jpg")).write_bytes(picture)
        check("%s: %s" % (what, size), not is_error and len(pictures) == 1 and 900 < max(size) <= 1568 and text.split(" at ")[1].count(",") == count - 1 + (count > 1), text)
    text, pictures, is_error = k.use("look", recording=number, times=[3, 14], view="sideways", area={"left": 0.5, "top": 0, "right": 0.2, "bottom": 1})
    check("wrong values are all named at once", is_error and not pictures and all(w in text for w in ["view", "times", "area"]), text)

    a = k.send("tools/call", {"name": "look", "arguments": {"recording": number, "count": 16}, "_meta": {"progressToken": "here"}})
    answer, told = k.wait(a), []
    while not k.reports.empty():
        told.append(k.reports.get()["params"])
    steps = [t["progress"] for t in told]
    check("tells how far it is", answer is not None and steps and all(t["progressToken"] == "here" for t in told) and steps == sorted(set(steps)), told)
    a = k.send("tools/call", {"name": "look", "arguments": {"recording": number, "count": 16}})
    k.tell("notifications/cancelled", {"requestId": a})
    check("cancelled: no answer, and it goes on", k.wait(a, 3) is None and k.ask("ping")["result"] == {})
    if IS_MAC:
        kinds = kinds_of_apps()
        check("it is not in the Dock", "Foreground" in kinds.values() and kinds.get(str(k.process.pid)) != "Foreground", (k.process.pid, kinds))
    k.end()


# ---------------------------------------------------------------------- Editing

def test_editing():
    print("Editing")
    number, original = put("versions")
    before = prints(original)
    k = Kadraj("versions")

    def edit(recording, **wanted):
        text, _, is_error = k.use("edit_recording", recording=recording, **wanted)
        return text, made(text), is_error

    def change(recording, how):
        path = place_of("versions", recording) / "project.json"
        project = json.loads(patiently(lambda: path.read_text("utf-8")))
        how(project)
        # All at once, as the editor does it.
        whole = path.with_suffix(".new")
        whole.write_text(json.dumps(project, ensure_ascii=False), "utf-8")
        replace_in_turn(whole, path)

    text, first, _ = edit(number, keep=[{"from": 0, "to": 5}, {"from": 9.6, "to": 12, "speed": 2}], camera={"view": "corner", "corner": "top right", "size": 0.2},
                          camera_parts=[{"from": 0, "to": 2, "view": "full"}], zooms=[{"from": 2, "to": 4.5, "scale": 1.5, "x": 0.4, "y": 0.6}], subtitles={"length": "one line"})
    p = project_of("versions", first)
    check("makes a version", text.startswith("Made a new version") and p["name"].endswith(" (Claude)") and "as it was" in text, text)
    check("with everything that was asked for", [c["speed"] for c in p["clips"]] == [1, 2] and p["cameraStyle"]["corner"] == "topRight" and len(p["layouts"]) == 1 and p["zooms"][0]["scale"] == 1.5
          and p["subtitles"]["visible"], p)
    if not IS_MAC:
        said, styled, _ = edit(number, keep=[{"from": 0, "to": 5}], subtitles={"style": "karaoke", "position": "top"})
        s = project_of("versions", styled)["subtitles"]
        check("subtitles in a finished look", s["visible"] and s["position"] == "top" and s.get("spoken") == "fill" and "subtitles: style karaoke" in k.use("read_recording", recording=styled)[0], (s, said))
        said, _, _ = edit(number, keep=[{"from": 0, "to": 5}], subtitles={"style": "neon"})
        check("names the looks there are", "karaoke" in said and "one word" in said, said)
    check("says what is where in the video", "9.6-12 at speed 2 -> in the video 5-6.2" in text, text)
    text, cut, _ = edit(number, keep=[{"from": 0.35, "to": 6}])
    check("cuts beside a word, not in it", 'inside of the word "Merhaba,"' in text and 'inside of the word "ekranı"' in text and 0 < project_of("versions", cut)["clips"][0]["sourceStart"] < 0.2, text)
    text, cut, _ = edit(number, keep=[{"from": 5.5, "to": 7}, {"from": 8.25, "to": 8.4}])
    check("a piece of a word is left out", "is left out" in text and len(project_of("versions", cut)["clips"]) == 1, text)
    films = [f for f in place_of("versions", first).iterdir() if f.suffix in (".mp4", ".mov")]
    check("the films take no room twice", len(films) == 2 and all(takes_no_room(f, original / f.name) for f in films), films)
    text, again, _ = edit(first, zooms=[])
    p = project_of("versions", first)
    check("corrects it", text.startswith("Changed the version") and again == first and not p["zooms"] and len(p["clips"]) == 2, text)
    text, second, _ = edit(first, new_version=True, shape="9:16", name="Dikey")
    check("makes one more from it", second != first and project_of("versions", second)["name"] == "Dikey" and len(project_of("versions", second)["clips"]) == 2, text)
    text, again, _ = edit(second, frame={"margin": 0, "background": "blur"})
    look = project_of("versions", second)["style"]
    check("fills it with the recording itself", again == second and look["background"]["kind"] == "video" and look["cornerRadius"] == 0 and "background blur" in text, text)
    _, pictures, _ = k.use("look", recording=second, view="video", count=3)
    for picture in pictures:
        (folder / "pictures" / "filled.jpg").write_bytes(picture)

    text, upright, _ = edit(number, shape="9:16", camera={"view": "beside", "side": "top", "share": 0.35}, frame={"margin": 0}, fill=True)
    p = project_of("versions", upright)
    crop = p.get("crop") or {"x": 0, "width": 1, "height": 1}
    wide = crop["width"] * p["screen"]["pixelWidth"] / (crop["height"] * p["screen"]["pixelHeight"])
    check("the face above, the game below, and nothing empty", abs(wide - 9 / 16 / 0.65) < 0.02 and abs(crop["x"] + crop["width"] / 2 - 0.5) < 1e-6 and crop["height"] > 0.999
          and "which fills its place" in text and "fill only" not in text, text)
    _, pictures, _ = k.use("look", recording=upright, view="video", count=3)
    for picture in pictures:
        (folder / "pictures" / "upright.jpg").write_bytes(picture)
    text, _, _ = edit(upright, camera={"share": 0.5}, fill=True)
    wider = project_of("versions", upright)["crop"]
    check("fills it again with more of the recording", wider["width"] > crop["width"] + 0.05 and wider["height"] > 0.999, text)
    text, raised, _ = edit(number, sound={"computer": 4, "microphone": 0})
    sound = project_of("versions", raised)["audio"]
    check("raises the sound of the computer and switches the microphone off", sound["systemVolume"] == 4 and not sound["systemMuted"] and sound["micMuted"]
          and "sound: microphone off, computer 4\n" in text + "\n", text)
    if not IS_MAC:
        text, cat, _ = edit(number, character="cat 2", camera={"view": "corner", "corner": "top left", "size": 0.3})
        p = project_of("versions", cat)
        check("somebody in place of the camera", p["character"]["kind"] == "cat" and p["character"]["look"] == 1 and p["cameraStyle"]["visible"] and p["cameraStyle"]["corner"] == "topLeft"
              and "character: cat 2, speaks with the recorded voice\n" in text, text)
        for view in ("video", "camera"):
            _, pictures, is_error = k.use("look", recording=cat, view=view, count=4)
            check("can be looked at: " + view, not is_error and len(pictures) == 1)
            for picture in pictures:
                (folder / "pictures" / ("character, %s.jpg" % view)).write_bytes(picture)
        text, _, _ = k.use("list_recordings")
        check("is in the list", "a character (cat 2) in place of the camera" in text, text)
        text, again, _ = edit(cat, character="skull 3")
        p = project_of("versions", cat)
        check("somebody else", again == cat and p["character"]["kind"] == "skull" and p["character"]["look"] == 2 and "character: skull 3" in text, text)
        _, pictures, is_error = k.use("look", recording=cat, view="video", count=1)
        check("can be looked at, too", not is_error and len(pictures) == 1)
        for picture in pictures:
            (folder / "pictures" / "character, another.jpg").write_bytes(picture)
        text, again, _ = edit(cat, character_card=False)
        check("without a card", again == cat and project_of("versions", cat)["character"]["hasCard"] is False and "character: skull 3, without a card, speaks" in text, text)
        text, again, _ = edit(cat, character="fox")
        check("the next one stands there the same way", again == cat and project_of("versions", cat)["character"] == {"kind": "fox", "look": 0, "hasCard": False}, text)
        _, pictures, is_error = k.use("look", recording=cat, view="video", count=1)
        check("can be looked at without a card", not is_error and len(pictures) == 1)
        for picture in pictures:
            (folder / "pictures" / "character, without a card.jpg").write_bytes(picture)
        text, again, _ = edit(cat, character="none")
        check("and the camera again", again == cat and not project_of("versions", cat).get("character") and "character:" not in text, text)
        text, _, is_error = edit(cat, character_card=False)
        check("nobody has no card to take away", is_error and "character_card" in text, text)
        text, _, is_error = edit(cat, character="dog")
        check("only those that there are", is_error and "character" in text and "cat 3" in text and "robot" in text, text)

        text, _, is_error = edit(cat, character="own")
        check("the user has not drawn anybody yet", is_error and "no character of their own yet" in text, text)
        files = draw_own("Mavi", "Kırmızı")
        text, _, _ = k.use("list_recordings")
        check("says whom the user has drawn", 'own "Mavi", own 2 "Kırmızı"' in text, text)
        text, mine, _ = edit(number, character="own 2", camera={"view": "corner", "corner": "bottom right", "size": 0.35})
        p, place = project_of("versions", mine), place_of("versions", mine)
        check("somebody whom the user has drawn", p["character"]["own"]["name"] == "Kırmızı" and p["character"]["hasCard"] is False
              and 'character: own 2 "Kırmızı", without a card, speaks' in text, text)
        check("their pictures come along", all((place / f).read_bytes() == (folder / "characters" / f).read_bytes() for f in files[1]))
        _, pictures, is_error = k.use("look", recording=mine, view="video", count=2)
        check("can be looked at, drawn by the user", not is_error and len(pictures) == 1)
        for picture in pictures:
            (folder / "pictures" / "character, drawn by the user.jpg").write_bytes(picture)
        text, again, _ = edit(mine, character="own")
        check("the other one", again == mine and project_of("versions", mine)["character"]["own"]["name"] == "Mavi" and all((place / f).exists() for f in files[0]), text)
        text, _, is_error = edit(mine, character="own 3")
        check("only those whom the user has drawn", is_error and 'own "Mavi", own 2 "Kırmızı"' in text, text)
        shutil.rmtree(folder / "characters")
        text, again, _ = edit(mine, shortcuts=False)
        _, pictures, is_error = k.use("look", recording=mine, view="video", count=1)
        check("the recording has them without the list as well", again == mine and 'one that the user has drawn "Mavi"' in text and not is_error and len(pictures) == 1, text)
    text, _, is_error = edit(number, sound={"computer": 4.5})
    check("not louder than that", is_error and "computer" in text, text)
    text, whole, _ = edit(number, fill=True)
    check("says that there is nothing to fill", "fill changes nothing" in text and not project_of("versions", whole).get("crop"), text)

    change(first, lambda p: p.update(name="Benim adım"))
    text, again, _ = edit(first, shortcuts=False)
    check("a new name of the user changes nothing", again == first and project_of("versions", first)["name"] == "Benim adım", text)
    change(first, lambda p: p["style"].update(padding=0.123))
    theirs = prints(place_of("versions", first))
    text, third, _ = edit(first, shortcuts=True)
    check("what the user has changed stays theirs", third != first and prints(place_of("versions", first)) == theirs and abs(project_of("versions", third)["style"]["padding"] - 0.123) < 1e-9, text)
    check("the new one is told apart", project_of("versions", third)["name"] == "Benim adım 2", text)

    if IS_MAC:
        # As an editor that has the version open. Nothing else was changed by anybody, so only the lock can be the reason.
        theirs = prints(place_of("versions", third))
        with open(place_of("versions", third) / "claude.json") as note:
            fcntl.flock(note, fcntl.LOCK_SH)
            text, fourth, _ = edit(third, shortcuts=False)
        check("what the user has open stays as it is", fourth not in ("", third) and "has this version open" in text and prints(place_of("versions", third)) == theirs, text)
        text, again, _ = edit(third, shortcuts=False)
        check("when it is closed it can be corrected", again == third and text.startswith("Changed the version"), text)

    mask = {"id": str(uuid.uuid4()).upper(), "start": 0, "end": 12, "x": 0.1, "y": 0.1, "width": 0.2, "height": 0.2, "kind": "cover", "strength": 0.5}
    covered, _ = put("versions", "Örtülü")
    change(covered, lambda p: p.update(masks=[mask]))
    place = {"left": 0.5, "top": 0.5, "right": 0.6, "bottom": 0.6}
    text, hidden, _ = edit(covered, hide=[dict(place, **{"from": 0, "to": 3})])
    check("covers one more place", len(project_of("versions", hidden)["masks"]) == 2, text)
    text, _, _ = edit(hidden, hide=[])
    check("never uncovers what the user has covered", [m["id"] for m in project_of("versions", hidden)["masks"]] == [mask["id"]], text)
    edit(hidden, hide=[dict(place, **{"from": 0, "to": 3})])
    change(hidden, lambda p: next(m for m in p["masks"] if m["id"] != mask["id"]).update(width=0.4, height=0.35))
    theirs = {m["id"] for m in project_of("versions", hidden)["masks"]}
    text, larger, _ = edit(hidden, hide=[dict(place, left=0.2, **{"from": 6, "to": 9})])
    masks = {m["id"]: (m["width"], m["height"]) for m in project_of("versions", larger)["masks"]}
    check("an area that the user has made larger is theirs", larger != hidden and len(masks) == 3 and theirs < set(masks) and (0.4, 0.35) in masks.values()
          and "changed an area that you had hidden" in text, text)
    text, _, _ = edit(larger, hide=[])
    check("and stays when all others go", {m["id"] for m in project_of("versions", larger)["masks"]} == theirs, text)

    mute, _ = put("versions", "Yazısız", ["transcript.json"])
    text, short, _ = edit(mute, cut_pauses=0.8)
    check("cuts the pauses, which it hears", len(project_of("versions", short)["clips"]) == 3 and "Pauses: " in text, text)

    # Hearing takes a moment. The user does something in the meantime: before it, during it or just after it. Each time
    # with a film of its own, or it was heard already.
    lost = []
    for i in range(8):
        fresh, place = put("versions", "Yazısız %d" % i, ["transcript.json"])
        moment = 1e9 + 1000 * i
        os.utime(place / project_of("versions", fresh)["camera"]["file"], (moment, moment))
        _, theirs, _ = edit(fresh, shape="1:1")
        padding = 0.2 + i / 100
        listening = k.send("tools/call", {"name": "edit_recording", "arguments": {"recording": theirs, "cut_pauses": 0.8 + i / 100}})
        time.sleep(0.02 * i)
        change(theirs, lambda p: p["style"].update(padding=padding))
        answer = k.wait(listening)
        result = answer.get("result") if answer else None
        said = "\n".join(c["text"] for c in result["content"] if c["type"] == "text") if result else str(answer)
        if not result or result["isError"] or "Pauses: " not in said:
            lost.append("%d: %s" % (i, said[:300]))
        elif abs(project_of("versions", theirs)["style"]["padding"] - padding) > 1e-9:
            lost.append("after %d ms" % (20 * i))
        shutil.rmtree(place_of("versions", theirs))
        shutil.rmtree(place)
    check("nothing is lost of what the user does at the same time", not lost, lost)

    there = {p.name for p in (folder / "versions").iterdir()}
    for what, wanted, words in [
            ("several at once", {"keep": [], "camera": {"corner": "middle", "sise": 2}, "shape": "2:1", "sound": {"microphone": 5}, "frame": {"background": "red"}},
             ["keep", "corner", "sise", "shape", "microphone", "background"]),
            ("a part that is too short", {"keep": [{"from": 1, "to": 1.01}]}, ["keep[0].to"]),
            ("only a piece of a word", {"keep": [{"from": 8.25, "to": 8.4}]}, ["keep: ", "pieces of words"]),
            ("a zoom without its other half", {"zooms": [{"from": 2, "to": 4, "scale": 2, "x": 0.5}]}, ["x and y belong together"]),
            ("a part that is not in the recording", {"keep": [{"from": 20, "to": 30}]}, ["goes from 0 to 12"]),
            ("a face where there is a camera", {"face": {"left": 0, "top": 0.7, "right": 0.3, "bottom": 1}}, ["face: ", "a picture of its own"])]:
        text, _, is_error = edit(number, **wanted)
        check("wrong: " + what, is_error and "nothing was done" in text and all(w in text for w in words), text)
    text, _, is_error = edit(mute, subtitles={"visible": True})
    check("wrong: subtitles without a text", is_error and "no text" in text, text)
    film = place_of("versions", second) / project_of("versions", second)["camera"]["file"]
    film.rename(film.with_suffix(".away"))
    text, _, is_error = edit(second, shape="1:1")
    check("a film is missing", is_error and film.name in text, text)
    film.with_suffix(".away").rename(film)
    check("nothing is left behind by that", {p.name for p in (folder / "versions").iterdir()} == there)
    check("the original is as it was", prints(original) == before)

    shutil.rmtree(original)
    _, pictures, is_error = k.use("look", recording=second, view="video", count=2)
    check("a version outlives its original", not is_error and pictures)
    k.end()


def test_exporting(number):
    print("Exporting")
    videos = folder / "videos"
    k = Kadraj()

    def export(**wanted):
        """Goes on asking until the file is there: without a graphics card that takes longer than one answer. Not for ever:
        then the check after it fails, with what it said last."""
        text, end = "Not finished yet", time.time() + 360
        while "Not finished yet" in text and time.time() < end:
            text, _, _ = k.use("export_video", recording=number, **wanted)
        return text
    text = export(name="Deneme", height=720, fps=30)
    file = videos / "Deneme.mp4"
    check("writes the file", str(file) in text and file.exists() and file.stat().st_size > 50000, text)
    written = file.stat().st_mtime_ns if file.exists() else 0
    again = export(name="Deneme", height=720, fps=30)
    check("the same once more: the same file", again == text and file.stat().st_mtime_ns == written, again)
    other = export(name="Deneme", height=720, fps=60)
    check("another one gets a name of its own", "Deneme (2).mp4" in other and file.stat().st_mtime_ns == written, other)
    there = {f.name for f in videos.iterdir()}
    a = k.send("tools/call", {"name": "export_video", "arguments": {"recording": number, "name": "Yarım", "height": 2160}})
    time.sleep(0.3)
    k.tell("notifications/cancelled", {"requestId": a})
    check("cancelled: no answer", k.wait(a, 3) is None)
    text = export(name="Yarım", height=720)
    check("its name is free again", str(videos / "Yarım.mp4") in text and (videos / "Yarım.mp4").exists(), text)
    a = k.send("tools/call", {"name": "export_video", "arguments": {"recording": number, "name": "Dolu", "height": 1080, "fps": 60}})
    time.sleep(0.3)
    with open(videos / "Dolu.mp4", "xb") as somebody:
        somebody.write(b"somebody else's")
    k.wait(a)
    text = export(name="Dolu", height=1080, fps=60)
    check("a file that appears meanwhile is not replaced", "Dolu (2).mp4" in text and (videos / "Dolu (2).mp4").exists()
          and (videos / "Dolu.mp4").read_bytes() == b"somebody else's", text)
    if not IS_MAC:
        # On a Mac the folder is a launch argument here, and those cannot be changed any more.
        (folder / "other videos").mkdir()
        (folder / "settings.json").write_text(json.dumps({"exportFolder": str(folder / "other videos")}), "utf-8")
        text = export(name="Başka yer", height=720)
        check("goes where the user wants it now", str(folder / "other videos" / "Başka yer.mp4") in text, text)
        (folder / "settings.json").write_text(json.dumps({"exportFolder": str(videos)}), "utf-8")
    there = {f.name for f in videos.iterdir()}
    k.send("tools/call", {"name": "export_video", "arguments": {"recording": number, "name": "Yarım kalan", "height": 2160}})
    time.sleep(0.3)
    check("ends in the middle of one", k.end() == 0)
    check("nothing unfinished stays", {f.name for f in videos.iterdir()} == there, [f.name for f in videos.iterdir()])


# ---------------------------------------------------------------------- What connects the two

# The fields of an extension and whether they have to be there: https://github.com/modelcontextprotocol/mcpb (version 0.3)
FIELDS = {"manifest_version": 1, "name": 1, "display_name": 0, "version": 1, "description": 1, "long_description": 0, "author": 1, "repository": 0,
          "homepage": 0, "documentation": 0, "support": 0, "icon": 0, "icons": 0, "screenshots": 0, "localization": 0, "server": 1, "tools": 0,
          "tools_generated": 0, "prompts": 0, "prompts_generated": 0, "keywords": 0, "license": 0, "privacy_policies": 0, "compatibility": 0,
          "user_config": 0, "_meta": 0}


def test_introduction():
    print("The extension for the Claude app and the command for Claude Code")
    file = folder / "Kadraj.mcpb"
    run = subprocess.run([str(app), "--claude-extension", str(file)] + (["-AppleLanguages", "(en)"] if IS_MAC else []), stdout=subprocess.PIPE,
                         stderr=subprocess.PIPE if IS_MAC else subprocess.STDOUT, env=dict(os.environ, KADRAJ_LANGUAGE="en"))
    if run.returncode != 0 or not file.exists():
        check("it is written", False, (run.stdout + (run.stderr or b"")).decode("utf-8", "replace"))
        return
    with zipfile.ZipFile(file) as archive:
        check("the archive is in order", archive.testzip() is None)
        inside = archive.namelist()
        about = json.loads(archive.read("manifest.json").decode("utf-8"))
        picture = archive.read(about["icon"])
    check("only known fields, and all that are needed", set(about) <= set(FIELDS) and all(f in about for f in FIELDS if FIELDS[f]), about)
    check("a description of this version", about["manifest_version"] == "0.3" and re.fullmatch(r"\d+\.\d+\.\d+", about["version"]), about)
    check("the author and the server", set(about["author"]) <= {"name", "email", "url"} and set(about["server"]) == {"type", "entry_point", "mcp_config"}, about)
    check("what it names is in the archive", about["server"]["entry_point"] in inside and about["icon"] in inside, inside)
    check("an icon of 256 pixels", picture[:8] == b"\x89PNG\r\n\x1a\n" and struct.unpack(">II", picture[16:24]) == (256, 256), picture[:24])
    check("for this system", about["compatibility"]["platforms"] == [sys.platform], about["compatibility"])
    check("the five tools", [t["name"] for t in about["tools"]] == TOOLS and all(t["description"] for t in about["tools"]), about["tools"])
    start = about["server"]["mcp_config"]
    command = [start["command"]] + start["args"]
    check("it starts this Kadraj", pathlib.Path(command[0]).samefile(app) and command[1:] == ["mcp"], command)
    kadraj = Kadraj(command=command)
    answer = kadraj.ask("tools/list", {"_meta": PRESENT})
    check("and that one answers", [t["name"] for t in answer["result"]["tools"]] == TOOLS, answer)
    check("ends with its input", kadraj.end() == 0)
    line = run.stdout.decode("utf-8").strip()
    check("the command for Claude Code", line == 'claude mcp add --scope user kadraj "%s" mcp' % command[0], line)


def attempt(test, *arguments):
    """If one part breaks off, the others are tried all the same: the next build is half an hour away."""
    try:
        test(*arguments)
    except Exception:
        check("goes through to its end", False, traceback.format_exc()[-1500:])


def main():
    global app, sample, folder
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8")
    app, sample, folder = (pathlib.Path(a).resolve() for a in sys.argv[1:])
    if folder.exists() and any(folder.iterdir()):
        sys.exit("Not empty: %s" % folder)
    for part in ("videos", "pictures", "library", "versions"):
        (folder / part).mkdir(parents=True)
    (folder / "settings.json").write_text(json.dumps({"exportFolder": str(folder / "videos")}), "utf-8")
    number = number_of(json.loads((sample / "project.json").read_text("utf-8")))
    attempt(test_older_protocol)
    attempt(test_present_protocol)
    attempt(test_reading)
    attempt(test_looking, number)
    attempt(test_editing)
    attempt(test_exporting, number)
    attempt(test_introduction)
    if problems:
        for i, k in enumerate(Kadraj.started):
            if k.errors:
                print("Kadraj number %d said:\n%s" % (i + 1, b"".join(k.errors[-12:]).decode("utf-8", "replace")))
    print("ALL RIGHT" if problems == 0 else "%d WRONG" % problems)
    sys.exit(1 if problems else 0)


if __name__ == "__main__":
    main()
