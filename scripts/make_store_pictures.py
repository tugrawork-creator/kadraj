#!/usr/bin/env python3
"""The pictures of the Microsoft Store package, out of windows/res/kadraj.ico.

    scripts/make_store_pictures.py          needs Pillow; writes windows/store/Assets

Run it when the icon changes and commit what it makes. The names tell Windows what a picture is for:
https://learn.microsoft.com/windows/apps/design/style/iconography/app-icon-construction
Those for a taskbar without a plate behind the icon are the same pictures; windows/store.ps1 copies them.
"""
import pathlib

from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parent.parent
FOLDER = ROOT / "windows" / "store" / "Assets"
SCALES = 100, 125, 150, 200, 400
TARGETS = 16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256


def icon(size):
    """The one drawn for this size if there is one, or the next larger one made smaller."""
    with Image.open(ROOT / "windows" / "res" / "kadraj.ico") as ico:
        sizes = sorted(s[0] for s in ico.info["sizes"])
        ico.size = (next((s for s in sizes if s >= size), sizes[-1]),) * 2
        ico.load()
        drawn = ico.convert("RGBA")
    return drawn if drawn.width == size else drawn.resize((size, size), Image.LANCZOS)


def write(name, width, height, share):
    """The icon in the middle of an empty picture, as large as this share of its height."""
    picture = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    size = round(height * share)
    picture.paste(icon(size), ((width - size) // 2, (height - size) // 2))
    picture.save(FOLDER / name, optimize=True)


FOLDER.mkdir(parents=True, exist_ok=True)
for old in FOLDER.glob("*.png"):
    old.unlink()
for scale in SCALES:
    def at(size):
        return int(size * scale / 100 + 0.5)

    write(f"Square44x44Logo.scale-{scale}.png", at(44), at(44), 1)
    write(f"StoreLogo.scale-{scale}.png", at(50), at(50), 1)
    write(f"Square150x150Logo.scale-{scale}.png", at(150), at(150), 0.5)
    if scale <= 200:
        write(f"Wide310x150Logo.scale-{scale}.png", at(310), at(150), 0.5)
for size in TARGETS:
    write(f"Square44x44Logo.targetsize-{size}.png", size, size, 1)
print(len(list(FOLDER.glob("*.png"))), "pictures,", sum(p.stat().st_size for p in FOLDER.glob("*.png")) // 1024, "KB")
