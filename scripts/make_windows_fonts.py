#!/usr/bin/env python3
"""Makes the fonts that the Windows app carries (windows/res/fonts) out of those of the website.

The website has Manrope as one variable font in two files, Latin letters and the rest of them. WPF knows neither
variable fonts nor woff2: it gets one file for each weight, with all letters. Only needed when the fonts change.

    pip install fonttools brotli
    python scripts/make_windows_fonts.py
"""
import tempfile
from pathlib import Path

from fontTools.merge import Merger, Options
from fontTools.ttLib import TTFont, newTable
from fontTools.varLib import instancer

ROOT = Path(__file__).resolve().parent.parent
SOURCE, TARGET = ROOT / "site/assets/fonts", ROOT / "windows/res/fonts"
WEIGHTS = {500: "Medium", 700: "Bold", 800: "ExtraBold"}


def cut(name, weight, folder):
    font = instancer.instantiateVariableFont(TTFont(SOURCE / name), {"wght": weight})
    font.flavor = None
    if "GlyphOrder" in font:
        del font["GlyphOrder"]
    path = Path(folder) / f"{name}.ttf"
    font.save(path)
    return str(path)


def main():
    for weight, style in WEIGHTS.items():
        with tempfile.TemporaryDirectory() as folder:
            parts = [cut(name, weight, folder) for name in ("manrope-latin.woff2", "manrope-latin-ext.woff2")]
            font = Merger(Options(drop_tables=["DSIG", "STAT", "HVAR", "gasp"])).merge(parts)
        if "GlyphOrder" in font:
            del font["GlyphOrder"]
        # One family, told apart by weight; copyright and licence stay in the file, as the licence wants it.
        full, bold = f"Manrope {style}", weight == 700
        names = font["name"]
        names.names = []
        for number, text in {
            0: "Copyright 2019 The Manrope Project Authors (https://github.com/sharanda/manrope)",
            1: "Manrope" if bold else full, 2: "Bold" if bold else "Regular", 3: f"Kadraj:{full}", 4: full,
            5: "Version 4.504; for Kadraj", 6: full.replace(" ", "-"),
            13: "This Font Software is licensed under the SIL Open Font License, Version 1.1.", 14: "https://openfontlicense.org",
            16: "Manrope", 17: style,
        }.items():
            names.setName(text, number, 3, 1, 0x409)
        os2 = font["OS/2"]
        os2.usWeightClass, os2.fsType = weight, 0
        os2.fsSelection = (os2.fsSelection & ~0b1100001) | (0x20 if bold else 0x40)
        font["head"].macStyle = 1 if bold else 0
        # Smooth edges upwards, too, at every size: without this small letters get a dot on top where they are round (S, O).
        gasp = font["gasp"] = newTable("gasp")
        gasp.version, gasp.gaspRange = 1, {0xFFFF: 0x000A}
        path = TARGET / f"manrope-{style.lower()}.ttf"
        font.save(path)
        print(path.relative_to(ROOT), path.stat().st_size)


if __name__ == "__main__":
    main()
