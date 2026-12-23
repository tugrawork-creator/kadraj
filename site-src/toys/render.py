#!/usr/bin/env python3
"""Draws the toys of kadraj.space: scenes made of formulas, followed by light, on the graphics card.

    python site-src/toys/render.py oyun                       the film again, as it is on the site
    python site-src/toys/render.py hero out/ w=960 h=540 spp=60      only a look, as a PNG in out/
    python site-src/toys/render.py --encode hero oyun         makes the files in site/assets/set from what was drawn

Needs Chrome and a graphics card; --encode needs Pillow and ffmpeg (with SVT-AV1 and x264). Starts its own Chrome without a
window and with an empty profile, and ends only that one. What name=value can say: w, h (size), spp (how fine), frames, from,
to (a film and a part of it), rest (a pause in ms after each piece, so that the computer stays usable), tile (how large a
piece is: smaller if the driver gives up), e and vib (light and color), def (A=1|B=2 for the scene), limit (seconds).
"""
import http.server
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import urllib.parse

HERE = pathlib.Path(__file__).resolve().parent
SET = HERE.parents[1] / "site" / "assets" / "set"
DRAWN = pathlib.Path(tempfile.gettempdir()) / "kadraj-toys"
FILM = "w=1080 h=900 spp=150 frames=96 vib=1 rest=10 tile=180 limit=3600"
SITE = {  # scene: how it was drawn for the site
    "hero": "w=3840 h=2160 spp=900 vib=1 rest=12 limit=3600 def=LENS=.1",
    "pit": "w=2880 h=2000 spp=400 vib=1 rest=12 tile=240 limit=3600",
    "kayit": FILM + " def=PAPER=hex(7DB6FF)",
    "claude": FILM + " def=PAPER=hex(FFA67C)|PICS=3.",
    "oyun": FILM + " def=PAPER=hex(A98EFF)|PAD=INK|SA=.3|SK=.9|SP=1.2",
    "dikey": FILM + " def=PAPER=hex(6CCBA6)|PHONEC=CREAM",
    "yayin": FILM + " def=PAPER=hex(FF93A3)|PAD=INK",
}
SMALL = {  # for the menu: which picture of the film, and the square around its main thing
    "kayit": (62, (215, 140, 815, 740)), "claude": (0, (380, 130, 970, 720)),
    "oyun": (0, (250, 320, 830, 900)), "dikey": (62, (270, 210, 810, 750)),
    "yayin": (0, (190, 205, 700, 715)),
}


def browser():
    places = [os.environ.get("CHROME", ""), r"C:\Program Files\Google\Chrome\Application\chrome.exe",
              "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", shutil.which("google-chrome") or "", shutil.which("chromium") or ""]
    return next((p for p in places if p and pathlib.Path(p).exists()), None) or sys.exit("Chrome was not found. Put its path into CHROME.")


def draw(scene, out, options):
    """Opens render.html for the scene and keeps what it sends. Tells whether it worked."""
    out.mkdir(parents=True, exist_ok=True)
    limit = float(options.pop("limit", 900))
    done, problems = threading.Event(), []

    class Handler(http.server.SimpleHTTPRequestHandler):
        def __init__(self, *a):
            super().__init__(*a, directory=str(HERE))

        def log_message(self, *a):
            pass

        def end_headers(self):
            self.send_header("Cache-Control", "no-store")
            super().end_headers()

        def do_POST(self):
            data = self.rfile.read(int(self.headers.get("Content-Length") or 0))
            if self.path.startswith("/save/"):
                (out / pathlib.PurePosixPath(urllib.parse.unquote(self.path)).name).write_bytes(data)
            elif self.path == "/say":
                text = data.decode("utf8", "replace")
                if text.startswith("ERROR"):
                    problems.append(text)
                print(text, flush=True)
            elif self.path == "/done":
                done.set()
            self.send_response(204)
            self.end_headers()

    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    url = f"http://127.0.0.1:{server.server_port}/render.html?" + urllib.parse.urlencode({"scene": scene, "out": scene, **options})
    for attempt in range(3):  # the first compilation of a scene can cost the context; the second time the driver knows it
        done.clear()
        problems.clear()
        with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as profile:
            chrome = subprocess.Popen([browser(), "--headless=new", "--use-angle=gl", "--enable-gpu", "--ignore-gpu-blocklist", "--mute-audio", "--no-first-run",
                                       "--no-default-browser-check", "--disable-extensions", "--disable-background-timer-throttling", "--disable-gpu-watchdog",
                                       f"--user-data-dir={profile}", url], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            start = time.time()
            while not done.wait(.5) and not problems:
                if time.time() - start > limit or chrome.poll() is not None:
                    problems.append("took too long" if chrome.poll() is None else "Chrome ended")
                    print(problems[0])
            if chrome.poll() is None:
                if os.name == "nt":
                    subprocess.run(["taskkill", "/PID", str(chrome.pid), "/T", "/F"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                else:
                    chrome.terminate()
                chrome.wait()
        if not problems or "ERROR: 0:" in problems[0]:  # drawn, or a mistake in the formulas
            break
        time.sleep(2)
    server.shutdown()
    return not problems


def still(name, source, widths, avif, webp):
    from PIL import Image
    picture = Image.open(source).convert("RGB")
    for width in widths:
        small = picture if width == picture.width else picture.resize((width, round(picture.height * width / picture.width)), Image.LANCZOS)
        file = SET / (f"{name}-{width}" if len(widths) > 1 else name)
        small.save(file.with_suffix(".avif"), quality=avif, speed=3, subsampling="4:2:0")
        if width <= 2560:
            small.save(file.with_suffix(".webp"), quality=webp, method=6)


def encode(scene, drawn):
    SET.mkdir(parents=True, exist_ok=True)
    if scene == "hero":
        still(scene, drawn / "hero.png", (1280, 1920, 2560, 3840), 60, 82)
    elif scene == "pit":
        still(scene, drawn / "pit.png", (1440, 2880), 50, 74)
    else:
        color = "-vf scale=out_color_matrix=bt709:out_range=tv,format=yuv420p -color_primaries bt709 -color_trc bt709 -colorspace bt709 -color_range tv".split()
        film = ["ffmpeg", "-v", "error", "-y", "-framerate", "24", "-i", str(drawn / f"{scene}-%03d.png"), *color, "-g", "96", "-movflags", "+faststart"]
        subprocess.run([*film, *"-c:v libsvtav1 -preset 3 -crf 33 -svtav1-params tune=0".split(), str(SET / f"{scene}-av1.mp4")], check=True)
        subprocess.run([*film, *"-c:v libx264 -preset veryslow -crf 23 -profile:v high -level 4.0".split(), str(SET / f"{scene}.mp4")], check=True)
        still(scene, drawn / f"{scene}-000.png", (1080,), 64, 84)
        from PIL import Image
        number, square = SMALL[scene]
        Image.open(drawn / f"{scene}-{number:03d}.png").convert("RGB").crop(square).resize((108, 108), Image.LANCZOS).save(SET / f"{scene}-small.webp", quality=84, method=6)


def main():
    words = [a for a in sys.argv[1:] if a != "--encode"]
    scenes = [a for a in words if a in SITE]
    if not scenes:
        sys.exit(__doc__)
    chosen = dict(a.split("=", 1) for a in words if "=" in a)
    folder = next((pathlib.Path(a) for a in words if "=" not in a and a not in SITE), DRAWN)
    if "--encode" in sys.argv:
        for scene in scenes:
            encode(scene, folder)
        return
    for scene in scenes:
        usual = dict(a.split("=", 1) for a in SITE[scene].split(" "))
        if chosen:  # a look: one picture, unless more are asked for
            usual = {k: v for k, v in usual.items() if k in ("def", "vib", "w", "h")}
        if not draw(scene, folder, {**usual, **chosen}):
            sys.exit(1)


if __name__ == "__main__":
    main()
