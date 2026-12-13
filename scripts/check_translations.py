#!/usr/bin/env python3
"""Compares Resources/en.lproj with the texts in the source code.

The compiler writes down every text that can be translated:

    STRINGS="$PWD/.build/strings" && mkdir -p "$STRINGS"
    KADRAJ_SWIFT_FLAGS="-Xswiftc -emit-localized-strings -Xswiftc -emit-localized-strings-path -Xswiftc $STRINGS" ./build.sh
    scripts/check_translations.py "$STRINGS"

It does not matter whether the developer's tools are built, too (KADRAJ_TOOLS=1): they have no texts of their own.

Fails if a text has no translation, if a translation is not used any more, or if its placeholders differ.
"""
import json
import pathlib
import re
import sys

ENTRY = re.compile(r'^"((?:[^"\\]|\\.)*)" = "((?:[^"\\]|\\.)*)";$', re.M)
PLACEHOLDER = re.compile(r"%(?:@|lld|lf)")


def unescape(text):
    return re.sub(r"\\(.)", lambda m: {"n": "\n", "t": "\t"}.get(m[1], m[1]), text)


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    root = pathlib.Path(__file__).resolve().parent.parent
    source = (root / "Resources/en.lproj/Localizable.strings").read_text(encoding="utf-8")
    table = {unescape(key): unescape(value) for key, value in ENTRY.findall(source)}

    files = list(pathlib.Path(sys.argv[1]).rglob("*.stringsdata"))
    used = {}
    for file in files:
        data = json.loads(file.read_text(encoding="utf-8"))
        for entries in data.get("tables", {}).values():
            for entry in entries:
                used.setdefault(entry["key"], pathlib.Path(data.get("source", file.name)).name)
    if not used:
        sys.exit(f"No texts in {len(files)} .stringsdata files: was the app built with the flags above?")

    problems = [f"no translation ({used[key]}): {key!r}" for key in sorted(used.keys() - table.keys())]
    problems += [f"not used any more: {key!r}" for key in sorted(table.keys() - used.keys())]
    problems += [f"other placeholders: {key!r} = {value!r}" for key, value in table.items()
                 if PLACEHOLDER.findall(key) != PLACEHOLDER.findall(value)]
    print("\n".join(problems) or f"All {len(used)} texts are translated.")
    sys.exit(1 if problems else 0)


main()
