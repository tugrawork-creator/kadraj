"""The window at the top of the home page: Kadraj's own recorder, with a hole where the game is seen.

The small game of the page (site/assets/game.js) runs behind that hole. Both pictures come from the program:
recorder-game has the last seconds, recorder-live has the fox as the character, and the fox is what runs here.

    python site-src/home/window.py
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ASSETS = Path(__file__).resolve().parents[2] / "site" / "assets"
WIDTH = 1120                         # further right are the big red button and a line about the cat
GAME = (138, 113, 993, 595)          # what the recorder shows of the screen
CHARACTER = (28, 798, 378, 926)
SMALL = 800

def is_red(r, g, b): return r > 200 and g < 120 and b < 110

for tongue in ("", "-en"):
    window = Image.open(ASSETS / f"recorder-game{tongue}.webp").convert("RGB")
    live = Image.open(ASSETS / f"recorder-live{tongue}.webp").convert("RGB")
    assert window.size == live.size == (1600, 954)
    window.paste(live.crop(CHARACTER), CHARACTER[:2])
    hole = Image.new("L", window.size, 255)
    draw = ImageDraw.Draw(hole)
    left, top, right, bottom = GAME
    draw.rectangle((left, top, right - 1, bottom - 1), fill=0)
    # The red brackets stay: they reach into the picture at its four corners.
    pixels, mask = window.load(), hole.load()
    for x0, x1 in ((left, left + 73), (right - 73, right)):
        for y0, y1 in ((top, top + 73), (bottom - 73, bottom)):
            for x in range(x0, x1):
                for y in range(y0, y1):
                    r, g, b = pixels[x, y]
                    edge = min(x - left, right - 1 - x), min(y - top, bottom - 1 - y)
                    if min(edge) < 14 and max(edge) < 73 and is_red(r, g, b): mask[x, y] = 255
    # The button for a screenshot stays, too.
    button = Image.new("L", (window.width * 4, window.height * 4), 0)
    end = {"": 398, "-en": 346}[tongue]
    ImageDraw.Draw(button).rounded_rectangle((163 * 4, 516 * 4, end * 4, 570 * 4), 27 * 4, fill=255)
    button = button.resize(window.size, Image.LANCZOS)
    hole = Image.composite(Image.new("L", window.size, 255), hole, button)

    made = window.convert("RGBA"); made.putalpha(hole)
    made = made.crop((0, 0, WIDTH, window.height))
    made.save(ASSETS / f"home-window{tongue}.webp", quality=86, method=6, exact=False)
    small = made.resize((SMALL, round(window.height * SMALL / WIDTH)), Image.LANCZOS)
    small.save(ASSETS / f"home-window{tongue}-800.webp", quality=84, method=6)
    print(tongue or "tr", [(ASSETS / f"home-window{tongue}{s}.webp").stat().st_size // 1024 for s in ("", "-800")], "KB")

# The timeline of the editor, for the line about editing with Claude.
for tongue in ("", "-en"):
    editor = Image.open(ASSETS / f"editor-fox{tongue}.webp").convert("RGB")
    assert editor.size == (1920, 1234)
    editor.crop((16, 916, 1366, 1218)).save(ASSETS / f"home-timeline{tongue}.webp", quality=84, method=6)

# A lesson in the recorder, for everything that is not a game; again without the red button at the right.
# The program paints that lesson in Turkish, so the English picture gets its three lines written again.
def lesson(picture, tongue): picture.crop((0, 0, WIDTH - 5, 954)).save(ASSETS / f"home-lesson{tongue}.webp", quality=84, method=6)

lesson(Image.open(ASSETS / "recorder.webp").convert("RGB"), "")
english = Image.open(Path(__file__).with_name("recorder-en.webp")).convert("RGB")
assert english.size == (1600, 954)
draw = ImageDraw.Draw(english)
for box, words, size, middle in (((256, 240, 600, 283), "How does a lens bend light?", 29, False), ((794, 234, 930, 259), "Topics", 16, False), ((526, 495, 640, 521), "Focal point", 15, True)):
    paper = english.getpixel((box[0], box[1]))
    draw.rectangle(box, fill=paper)
    font = ImageFont.truetype("seguisb.ttf", size)
    x = box[0] + 4 if not middle else (box[0] + box[2]) / 2 - 6
    draw.text((x, (box[1] + box[3]) / 2), words, fill=(25, 23, 20), font=font, anchor="mm" if middle else "lm")
lesson(english, "-en")

# Live streaming: only the card with the switch and the settings below it, large enough to read.
for tongue in ("", "-en"):
    live = Image.open(ASSETS / f"recorder-live{tongue}.webp").convert("RGB")
    live.crop((1118, 78, 1586, 302)).save(ASSETS / f"home-live{tongue}.webp", quality=88, method=6)
