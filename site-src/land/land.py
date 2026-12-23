"""Draws the land that every page of kadraj.space stands in: the same mountains at sunset and in the morning.

    python site-src/land/land.py        writes site/assets/land (Pillow and numpy; ffmpeg is not needed)

dusk, dawn: the whole picture. sky, far, mid, near: the sunset in layers that go round without a seam, for the small game on
the home page (site/assets/game.js). Everything is a formula, so it can be drawn again in any size.

The fox beside them (fox-calm, -talk, -oh, -blink) is one of the characters that the Windows app draws, looking to the left.
"""
import pathlib

import numpy as np
from PIL import Image, ImageDraw

OUT = pathlib.Path(__file__).resolve().parents[2] / "site" / "assets" / "land"
W, H, ROUND = 1920, 1080, 3840
DUSK = {
    "sky": [(0, (18, 20, 58)), (.32, (62, 42, 112)), (.52, (176, 74, 122)), (.66, (244, 140, 96)), (.74, (255, 196, 130)), (1, (255, 214, 160))],
    "glow": (90, 70, 40), "sun": (80, 90, 90), "stars": 260, "at": (.60, .60),
    "land": [(120, 66, 124), (84, 48, 108), (52, 34, 84), (30, 24, 58)],
}
DAWN = {
    "sky": [(0, (86, 138, 214)), (.30, (142, 184, 236)), (.52, (206, 220, 240)), (.66, (255, 226, 200)), (.76, (255, 208, 160)), (1, (255, 224, 190))],
    "glow": (60, 52, 36), "sun": (60, 62, 70), "stars": 0, "at": (.34, .58),
    "land": [(150, 170, 212), (104, 130, 184), (62, 88, 142), (28, 42, 82)],
}
RIDGES = [(6, .74, .30, 3, 0, 0), (6, .80, .24, 11, 0, 0), (7, .88, .20, 5, 130, 60), (5, .98, .12, 21, 80, 120)]  # rough, foot, height, seed, trees, their size


def sky(look, wide=1):
    w, h = W * 2, H * 2
    t = np.linspace(0, 1, h)
    s = np.stack([np.interp(t, [x[0] for x in look["sky"]], [x[1][c] for x in look["sky"]]) for c in range(3)], 1)[:, None, :].repeat(w, 1)
    yy, xx = np.mgrid[0:h, 0:w]
    d = np.hypot(xx - w * look["at"][0], yy - h * look["at"][1])
    s += np.exp(-(d / 420) ** 2)[..., None] * np.array(look["glow"]) + np.clip(1 - d / 190, 0, 1)[..., None] ** .15 * (d < 190)[..., None] * np.array(look["sun"])
    rng = np.random.default_rng(7)
    s += rng.normal(0, 1.4, (h, w, 1))  # against bands
    im = Image.fromarray(np.clip(s, 0, 255).astype("uint8"))
    p = ImageDraw.Draw(im, "RGBA")
    for _ in range(look["stars"]):
        x, y, q = rng.integers(0, w), int(rng.random() ** 2 * h * .45), rng.choice([1, 1, 2, 3])
        p.ellipse((x - q, y - q, x + q, y + q), fill=(255, 255, 255, int(60 + 150 * rng.random())))
    return im


def layer(rough, foot, height, seed, trees, size, colour):
    k = 2
    w, h = ROUND * k, H * k
    rng = np.random.default_rng(seed)
    x, y = np.arange(w), np.zeros(w)
    for n in range(rough):
        f = 2 ** n
        v = rng.random(4 + 3 * f) - .5
        v[-1] = v[0]
        y += np.interp(x, np.linspace(0, w, len(v)), v) / f ** .9
    y = foot * h - (y - y.min()) / (y.max() - y.min()) * height * h
    im = Image.new("RGBA", (w, h), colour + (0,))
    p = ImageDraw.Draw(im)
    p.polygon([(0, h)] + [(i, y[i]) for i in range(0, w, 3)] + [(w, y[0]), (w, h)], fill=colour + (255,))
    rng, dark = np.random.default_rng(seed + 100), tuple(int(c * .82) for c in colour)
    for at in np.sort(rng.integers(0, w, trees)):
        s = rng.uniform(.6, 1.2) * size
        b = y[at] + 14
        for dx in (0, -w, w):
            X = at + dx
            if X < -s or X > w + s:
                continue
            for n in range(4):
                a, q = b - s * (.25 + .52 * n), s * (.44 - .085 * n)
                p.polygon([(X - q, a), (X + q, a), (X, a - s * .75)], fill=dark + (255,))
            p.rectangle((X - s * .05, b - s * .3, X + s * .05, b), fill=dark + (255,))
    return im


def save(im, name, width, quality=82):
    im = im.resize((width, round(im.height * width / im.width)), Image.LANCZOS)
    if name != "sky":  # the game takes the .webp
        im.save(OUT / f"{name}-{width}.avif", quality=quality - 20, speed=4)
    im.save(OUT / f"{name}{'' if im.mode == 'RGBA' else f'-{width}'}.webp", quality=quality, method=6)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for name, look in (("dusk", DUSK), ("dawn", DAWN)):
        back = sky(look)
        if name == "dusk":
            save(back, "sky", 1280, 86)
        whole = back.convert("RGBA")
        for n, (ridge, colour) in enumerate(zip(RIDGES, look["land"])):
            im = layer(*ridge, colour)
            whole.alpha_composite(im.crop((0, 0, whole.width, whole.height)))
            if name == "dusk" and n < 3:  # only as high as something is in it
                top = im.getbbox()[1] // 2 * 2
                part = im.crop((0, top, im.width, im.height)).resize((2560, round((im.height - top) * 2560 / im.width)), Image.LANCZOS)
                part.save(OUT / f"{('far', 'mid', 'near')[n]}.webp", quality=70, alpha_quality=90, method=6)
                print(("far", "mid", "near")[n], "begins at", top / im.height)
        for width in (1280, 1920, 2880) if name == "dusk" else (1920,):
            save(whole.convert("RGB"), name, width)


main()
