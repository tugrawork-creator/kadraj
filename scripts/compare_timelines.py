#!/usr/bin/env python3
"""Compares the numbers that Kadraj prints with --timeline on two systems.

    python3 scripts/compare_timelines.py <folder> <other folder>

Zoom, cursor, screen and camera have to be at the same place at every moment, not only in the pictures that
compat_frames.py draws. The last printed digit may differ.
"""
import os, re, sys

NUMBER = re.compile(r"[-+]?\d+(?:\.(\d+))?")


def read(path):
    with open(path, encoding="utf-8") as f:
        # The Mac adds a line about the whole video at the end.
        return [line.strip() for line in f if line[:1] == " "]


def differences(a, b):
    """Of two lines: what is written differently."""
    if NUMBER.sub("#", a) != NUMBER.sub("#", b): return ["%s | %s" % (a, b)]
    return ["%s | %s" % (x.group(), y.group()) for x, y in zip(NUMBER.finditer(a), NUMBER.finditer(b))
            if abs(float(x.group()) - float(y.group())) > 1.01 * 10 ** -len(x.group(1) or "")]


sys.stdout.reconfigure(encoding="utf-8")  # the lines have subtitles in them
failed = False
names = sorted(name for name in os.listdir(sys.argv[1]) if name.endswith(".txt"))
for name in names:
    first, second = (read(os.path.join(folder, name)) for folder in sys.argv[1:3])
    wrong = [(a.split()[0], d) for a, b in zip(first, second) for d in differences(a, b)]
    good = first and len(first) == len(second) and not wrong
    print("%-14s %3d moments  %s" % (name, len(first), "same" if good else "DIFFERENT (%d lines there)" % len(second)))
    for moment, difference in wrong[:12]: print("    at %s: %s" % (moment, difference))
    failed = failed or not good
sys.exit(1 if failed or not names else 0)
