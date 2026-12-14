#!/usr/bin/env python3
"""Makes the pictures that chats and social networks show beside a link to kadraj.space.

    python scripts/og_pictures.py           makes the pictures that are missing in site/assets/og
    python scripts/og_pictures.py --all     makes all of them again, also the two of the home pages
    python scripts/og_pictures.py /mac      only these pages (in Git Bash write //mac, //en/mac)

Needs Pillow and numpy (pip install pillow numpy) and a Windows PC, because the words are set in Segoe UI. The words come
from "og_title" of each text in site-src/pages. Afterwards run scripts/build_site.py: it puts the new addresses on the pages.
"""
import sys

import numpy
from PIL import Image, ImageDraw, ImageFilter, ImageFont

from build_site import NAME, OUT, load

SIZE = WIDTH, HEIGHT = 1200, 630
FONT = r"C:\Windows\Fonts\SegUIVar.ttf"
SIDE = 72
HOME = {
    "tr": ("og.jpg", "editor-beside.webp", "Mac ve Windows için ücretsiz ekran kaydı programı", "Kadraj'ın geliştiricisi"),
    "en": ("og-en.jpg", "editor-beside-en.webp", "Free screen recorder for Mac and Windows", "Developer of Kadraj"),
}
# From left to right. White words stand on the left, so every row starts dark.
COLORS = {
    "guide": "#0b1fb8 #14064d #7a1bd0 #e0267d #ff7a3d",
    "post": "#03707d #062a5c #3a2bd6 #a03dff #ff6ab0",
    "product": "#1230c9 #1a0a5e #5a2be0 #c23bff #ff7ab8",
    "page": "#24106b #14063d #8a1f8f #e8455f #ffb347",
}


def font(size, weight=700):
    face = ImageFont.truetype(FONT, size)
    face.set_variation_by_axes([weight, 36])
    return face


def background(kind):
    """Colors that flow across the picture, with two bright edges like the waves among Kadraj's backgrounds."""
    stops = [numpy.array([int(c[i:i + 2], 16) for i in (1, 3, 5)], float) for c in COLORS.get(kind, COLORS["page"]).split()]
    y, x = numpy.mgrid[0:HEIGHT, 0:WIDTH]
    x, y = x / WIDTH, y / HEIGHT
    place = numpy.clip(x * .86 + .16 * numpy.sin(y * 2.6 + x * 2.2 - .5) + .06, 0, 1)
    at = place * (len(stops) - 1)
    low = numpy.minimum(at.astype(int), len(stops) - 2)
    part = (at - low)[..., None]
    part = part * part * (3 - 2 * part)
    field = numpy.stack(stops)
    picture = field[low] * (1 - part) + field[low + 1] * part
    for edge, width, light in ((.70, .012, .34), (.90, .02, .26)):  # bright on one side, soft on the other
        away = place - edge
        picture += (255 - picture) * (light * numpy.where(away < 0, numpy.exp(-(away / width) ** 2), numpy.exp(-away / (width * 7))))[..., None]
    picture *= (1 - .30 * numpy.clip(1 - x * 1.25, 0, 1) - .12 * y)[..., None]
    picture += numpy.random.default_rng(7).normal(0, 1.6, (HEIGHT, WIDTH, 1))  # keeps the soft colors from showing steps
    return Image.fromarray(numpy.clip(picture, 0, 255).astype("uint8"))


def lines(text, face, width):
    """Breaks the words into as few lines as possible, and those as even as possible."""
    words = text.split()
    for count in range(1, 6):
        best = None
        def split(start, left):
            if left == 1:
                yield [" ".join(words[start:])]
                return
            for end in range(start + 1, len(words) - left + 2):
                for rest in split(end, left - 1):
                    yield [" ".join(words[start:end])] + rest
        for one in split(0, count) if count <= len(words) else ():
            longest = max(face.getlength(row) for row in one)
            if longest <= width and (best is None or longest < best[0]):
                best = longest, one
        if best:
            return best[1]
    return None


def words(picture, text, box, sizes, weight=700, rows=3):
    """Writes the text as large as the box allows. Returns where it ends."""
    left, top, width, height = box
    for size in sizes:
        face = font(size, weight)
        broken = lines(text, face, width)
        step = round(size * 1.1)
        if broken and len(broken) <= rows and len(broken) * step <= height:
            break
    draw = ImageDraw.Draw(picture)
    top += (height - len(broken) * step) // 2
    for row in broken:
        draw.text((left - size * .05, top - size * .2), row, font=face, fill="white")
        top += step
    return top


def round_picture(file, size):
    picture = Image.open(OUT / "assets" / file).convert("RGB").resize((size * 2, size * 2), Image.LANCZOS)
    mask = Image.new("L", picture.size)
    ImageDraw.Draw(mask).ellipse((0, 0, size * 2 - 1, size * 2 - 1), fill=255)
    return picture.resize((size, size), Image.LANCZOS), mask.resize((size, size), Image.LANCZOS)


def bubble(canvas, size, x, y, ring):
    """The portrait, in the round frame of Kadraj's camera."""
    shadow = Image.new("L", SIZE)
    ImageDraw.Draw(shadow).ellipse((x - ring, y + size * .05, x + size + ring, y + size * 1.1), fill=120)
    canvas.paste((0, 0, 0), mask=shadow.filter(ImageFilter.GaussianBlur(size * .09)))
    disc = Image.new("L", ((size + 2 * ring) * 4,) * 2)
    ImageDraw.Draw(disc).ellipse((0, 0, disc.width - 1, disc.height - 1), fill=255)
    canvas.paste((255, 255, 255), (x - ring, y - ring), disc.resize((size + 2 * ring,) * 2, Image.LANCZOS))
    picture, mask = round_picture("tugra-avci.webp", size)
    canvas.paste(picture, (x, y), mask)


def brand(canvas):
    icon = Image.open(OUT / "assets" / "icon-240.webp").convert("RGBA").resize((64, 64), Image.LANCZOS)
    canvas.paste(icon, (SIDE, 58), icon)
    ImageDraw.Draw(canvas).text((SIDE + 80, 90), "Kadraj", font=font(36), fill="white", anchor="lm")


def foot(canvas, role, address):
    """Who made it, and where."""
    bubble(canvas, 76, SIDE + 4, HEIGHT - 136, 4)
    draw = ImageDraw.Draw(canvas)
    draw.text((SIDE + 106, HEIGHT - 116), NAME, font=font(30), fill="white", anchor="lm")
    draw.text((SIDE + 106, HEIGHT - 80), role, font=font(23, 500), fill=(236, 236, 244), anchor="lm")
    draw.text((WIDTH - SIDE, HEIGHT - 98), address, font=font(25, 600), fill="white", anchor="rm")


def of_page(page):
    canvas = background(page.kind)
    role = HOME[page.lang][3]
    if page.kind == "profile":
        brand(canvas)
        words(canvas, NAME, (SIDE, 190, 640, 130), (104,), rows=1)
        words(canvas, role, (SIDE, 320, 640, 60), (44,), 600, rows=1)
        draw = ImageDraw.Draw(canvas)
        draw.text((SIDE, HEIGHT - 98), "LinkedIn: tugravci   ·   X: @growthtugra   ·   tugravci.com", font=font(25, 600), fill="white", anchor="lm")
        bubble(canvas, 340, WIDTH - SIDE - 340, 130, 10)
    else:
        brand(canvas)
        words(canvas, page.og_title, (SIDE, 148, 930, 296), range(92, 50, -2))
        foot(canvas, role, "kadraj.space")
    return canvas


def of_home(lang):
    file, editor, line, role = HOME[lang]
    canvas = background("guide")
    shot = Image.open(OUT / "assets" / editor).convert("RGB")
    wide = 860
    shot = shot.resize((wide, round(shot.height * wide / shot.width)), Image.LANCZOS)
    mask = Image.new("L", (shot.width * 2, shot.height * 2))
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, mask.width + 60, mask.height + 60), 40, fill=255)
    x, y = 640, 92
    shadow = Image.new("L", SIZE)
    ImageDraw.Draw(shadow).rounded_rectangle((x - 6, y + 20, x + wide, y + shot.height), 24, fill=170)
    canvas.paste((0, 0, 0), mask=shadow.filter(ImageFilter.GaussianBlur(34)))
    canvas.paste(shot, (x, y), mask.resize(shot.size, Image.LANCZOS))
    icon = Image.open(OUT / "assets" / "icon-240.webp").convert("RGBA").resize((92, 92), Image.LANCZOS)
    canvas.paste(icon, (SIDE, 62), icon)
    words(canvas, "Kadraj", (SIDE, 168, 520, 104), (104,), rows=1)
    words(canvas, line, (SIDE, 282, 500, 130), (40,), 600)
    foot(canvas, role, "")
    return OUT / "assets" / file, canvas


def main():
    wanted = ["/" + a.lstrip("/") for a in sys.argv[1:] if not a.startswith("--")]
    unknown = set(wanted) - {page.path for page in load()}
    if unknown:
        sys.exit(f"No such page: {', '.join(sorted(unknown))} (Git Bash turns /mac into a folder, write //mac there)")
    everything = "--all" in sys.argv
    made = [of_home(lang) for lang in HOME] if everything else []
    for page in load():
        file = OUT / "assets" / "og" / (page.path.strip("/").replace("/", "-") + ".jpg")
        if page.path in wanted or not wanted and hasattr(page, "og_title") and (everything or not file.exists()):
            made.append((file, of_page(page)))
    for file, picture in made:
        file.parent.mkdir(exist_ok=True)
        picture.save(file, quality=86, optimize=True, progressive=True)
        print(file.relative_to(OUT).as_posix(), file.stat().st_size)


if __name__ == "__main__":
    main()
