#!/usr/bin/env python3
"""Makes the pictures that chats and social networks show beside a link to kadraj.space.

    python scripts/og_pictures.py           makes the pictures that are missing in site/assets/og
    python scripts/og_pictures.py --all     makes all of them again, also the two of the home pages
    python scripts/og_pictures.py /mac      only these pages (in Git Bash write //mac, //en/mac); / and /en are the home pages

Needs Pillow and numpy (pip install pillow numpy) and a Windows PC, because the words of guides and posts are set in Segoe UI.
Pages with a "window", and the home pages, stand in the evening land of site/assets/land, with their words in Manrope, like the site.
The words come from "og_title" of each text in site-src/pages. Afterwards run scripts/build_site.py: it puts the new addresses
on the pages.
"""
import sys

import numpy
from PIL import Image, ImageDraw, ImageFilter, ImageFont

from build_site import NAME, OUT, load

SIZE = WIDTH, HEIGHT = 1200, 630
FONT = r"C:\Windows\Fonts\SegUIVar.ttf"
SIDE = 72
HOME = {
    "tr": ("og-tr.jpg", "Sen oyna, Kadraj çeksin.", "Windows ve Mac için ücretsiz ekran kaydı programı", "Kadraj'ın geliştiricisi"),
    "en": ("og-us.jpg", "You play. Kadraj films it.", "Free, open-source screen recorder for Windows and Mac", "Developer of Kadraj"),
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


class Manrope:
    """The typeface of the site. It comes in two files, and Turkish needs both."""
    FILES = [OUT / "assets" / "fonts" / f"manrope-{part}.woff2" for part in ("latin", "latin-ext")]

    def __init__(self, size, weight=800, tight=-.05):
        self.faces = [ImageFont.truetype(str(file), size) for file in self.FILES]
        for face in self.faces:
            face.set_variation_by_axes([weight])
        self.size, self.tight = size, size * tight

    def face(self, letter):
        return self.faces[0x100 <= ord(letter) <= 0x2ba and letter not in "ıŒœ"]

    def steps(self, text):
        for letter, after in zip(text, text[1:] + " "):
            face = self.face(letter)
            together = face is self.face(after)
            yield letter, face, (face.getlength(letter + after) - face.getlength(after) if together else face.getlength(letter)) + self.tight

    def getlength(self, text):
        return sum(step for _, _, step in self.steps(text))

    def write(self, draw, x, y, text, color):
        """y is the line the letters stand on."""
        for letter, face, step in self.steps(text):
            draw.text((x, y), letter, font=face, fill=color, anchor="ls")
            x += step


def evening(left, across):
    """The land of the site in the evening, darker under the words on the left."""
    land = Image.open(OUT / "assets" / "land" / "dusk-1920.webp").convert("RGB")
    land = land.resize((round(land.width * across / land.width), round(land.height * across / land.width)), Image.LANCZOS)
    canvas = land.crop((left, land.height - HEIGHT - 24, left + WIDTH, land.height - 24))
    dark = numpy.clip(1 - (numpy.arange(WIDTH) / WIDTH) / .72, 0, 1) * .78
    canvas.paste((15, 12, 48), mask=Image.fromarray(numpy.repeat((dark * 255).astype("uint8")[None], HEIGHT, 0)))
    return canvas


def frame(canvas, box, long, wide):
    """The corners of Kadraj's viewfinder."""
    big = Image.new("L", (WIDTH * 3, HEIGHT * 3))
    draw = ImageDraw.Draw(big)
    left, top, right, bottom = (3 * at for at in box)
    draw.rounded_rectangle((left, top, right, bottom), 42, outline=235, width=wide * 3)
    draw.rectangle((left + long * 3, top - 9, right - long * 3, bottom + 9), fill=0)
    draw.rectangle((left - 9, top + long * 3, right + 9, bottom - long * 3), fill=0)
    canvas.paste("white", mask=big.resize(SIZE, Image.LANCZOS))


def signed(canvas, color, role, left=SIDE):
    draw = ImageDraw.Draw(canvas)
    bubble(canvas, 68, left + 4, HEIGHT - 124, 4)
    Manrope(27, 800, -.03).write(draw, left + 94, HEIGHT - 95, NAME, color)
    Manrope(21, 600, -.015).write(draw, left + 94, HEIGHT - 66, role, color)


def logo(canvas, color, left=SIDE, top=54):
    icon = Image.open(OUT / "assets" / "icon-240.webp").convert("RGBA").resize((60, 60), Image.LANCZOS)
    canvas.paste(icon, (left, top), icon)
    Manrope(35, 800, -.045).write(ImageDraw.Draw(canvas), left + 74, top + 42, "Kadraj", color)


def headline(canvas, text, left, top, width, height, sizes, color, rows=5):
    """As large as the box allows, standing on its bottom edge. Returns where it begins."""
    for size in sizes:
        face = Manrope(size)
        broken, step = lines(text, face, width), round(size * 1.02)
        if broken and len(broken) <= rows and len(broken) * step <= height:
            break
    y = top + height - (len(broken) - 1) * step - round(size * .22)
    for number, row in enumerate(broken):
        face.write(ImageDraw.Draw(canvas), left, y + number * step, row, color)
    return y - round(size * .74)


def of_window(page):
    """One of Kadraj's windows runs out of the picture on the right."""
    canvas = evening(60, 1500)
    own = OUT / "assets" / f"{page.window}-en.webp"
    window = Image.open(own if page.lang == "en" and own.exists() else OUT / "assets" / f"{page.window}.webp").convert("RGB")
    window = window.resize((820, round(window.height * 820 / window.width)), Image.LANCZOS)
    left, top = 640, (HEIGHT - window.height) // 2
    shape = Image.new("L", (window.width * 3, window.height * 3))
    ImageDraw.Draw(shape).rounded_rectangle((0, 0, shape.width - 1, shape.height - 1), 48, fill=255)
    shadow = Image.new("L", SIZE)
    ImageDraw.Draw(shadow).rounded_rectangle((left - 6, top + 26, WIDTH + 60, top + window.height + 34), 30, fill=190)
    canvas.paste((8, 4, 28), mask=shadow.filter(ImageFilter.GaussianBlur(26)))
    canvas.paste(window, (left, top), shape.resize(window.size, Image.LANCZOS))
    logo(canvas, "white")
    headline(canvas, page.og_title, SIDE, 150, 510, 310, range(80, 42, -2), "white")
    signed(canvas, "white", HOME[page.lang][3])
    return canvas


def of_home(lang):
    file, text, line, role = HOME[lang]
    canvas = evening(150, 1500)
    fox = Image.open(OUT / "assets" / "land" / "fox-talk.webp").convert("RGBA")
    fox = fox.resize((round(fox.width * 440 / fox.height), 440), Image.LANCZOS)
    canvas.paste(fox, (WIDTH - fox.width - 74, HEIGHT - fox.height), fox)
    frame(canvas, (28, 28, WIDTH - 28, HEIGHT - 28), 54, 5)
    logo(canvas, "white")
    above = headline(canvas, text, SIDE, 150, 760, 300, range(112, 60, -2), "white", 2)
    Manrope(24, 700, -.015).write(ImageDraw.Draw(canvas), SIDE, above - 20, line, "#ffd9bd")
    signed(canvas, "white", role)
    return OUT / "assets" / file, canvas


def main():
    wanted = ["/" + a.lstrip("/") for a in sys.argv[1:] if not a.startswith("--")]
    unknown = set(wanted) - {page.path for page in load()} - {"/", "/en"}
    if unknown:
        sys.exit(f"No such page: {', '.join(sorted(unknown))} (Git Bash turns /mac into a folder, write //mac there)")
    everything = "--all" in sys.argv
    made = [of_home(lang) for lang, path in (("tr", "/"), ("en", "/en")) if everything or path in wanted]
    for page in load():
        file = OUT / "assets" / "og" / (page.path.strip("/").replace("/", "-") + ".jpg")
        if page.path in wanted or not wanted and hasattr(page, "og_title") and (everything or not file.exists()):
            made.append((file, (of_window if hasattr(page, "window") else of_page)(page)))
    for file, picture in made:
        file.parent.mkdir(exist_ok=True)
        picture.save(file, quality=86, optimize=True, progressive=True)
        print(file.relative_to(OUT).as_posix(), file.stat().st_size)


if __name__ == "__main__":
    main()
