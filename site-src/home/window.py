"""The pictures of the home page that are cut out of Kadraj's own windows.

    python site-src/home/window.py
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ASSETS = Path(__file__).resolve().parents[2] / "site" / "assets"
WIDTH = 1120                         # further right are the big red button and a line about the cat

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
