#!/usr/bin/env python3
"""Puts videos that Kadraj has not recorded into a library and looks at what comes out.

    scripts/film_test.py <Kadraj> <sample> <folder>

  <Kadraj>  Kadraj.exe, or on a Mac Kadraj.app/Contents/MacOS/Kadraj, built with KADRAJ_TOOLS=1
  <sample>  a recording made with "Kadraj --make-sample", on a Mac "--make-claude-sample"; it is only read
  <folder>  empty or not there yet: the films, the library, the exported videos and the pictures

The films are made of one that Kadraj exports: only their boxes are changed, as phones, other recorders and programs
that cut without encoding write them. Every picture of the sample carries its own number as light and dark fields, so
two pictures are only alike if they are the same one. Ends with 1 if something is not as it should be.
"""
import hashlib
import json
import math
import os
import pathlib
import stat
import struct
import subprocess
import sys
import time
import traceback
import zlib

import claude_test

IS_MAC = sys.platform == "darwin"
SIZE = (1280, 720)
LENGTH = 12.0
# What is as large as this is not copied on Windows, see FilmImport.cs.
LARGE = 1200 << 20
# The mean difference of two pictures (0 ... 255). One field of the number alone makes more than this.
SAME = 2.0

app, sample, folder = None, None, None
check = claude_test.check


# ---------------------------------------------------------------------- MP4 files

INSIDE = {b"moov", b"trak", b"edts", b"mdia", b"minf", b"stbl", b"mvex", b"moof", b"traf"}


def boxes(data, at, end):
    """Kind, beginning, beginning of the content and end of every box."""
    while at + 8 <= end:
        size, kind = struct.unpack(">I4s", data[at:at + 8])
        head = 8
        if size == 1:
            size, head = struct.unpack(">Q", data[at + 8:at + 16])[0], 16
        yield kind, at, at + head, at + size
        at += size


def parts(data, at, end):
    return [[kind, parts(data, start, stop) if kind in INSIDE else data[start:stop]] for kind, _, start, stop in boxes(data, at, end)]


def box(kind, content):
    if isinstance(content, list):
        content = b"".join(box(*part) for part in content)
    return struct.pack(">I4s", len(content) + 8, kind) + content


def index_of(film):
    kind, at, start, end = next(b for b in boxes(film, 0, len(film)) if b[0] == b"moov")
    return at, parts(film, start, end)


def find(content, *path):
    """The first part on this way, as [kind, content]."""
    for kind in path:
        part = next(p for p in content if p[0] == kind)
        content = part[1]
    return part


def track(moov, handler):
    return next(p[1] for p in moov if p[0] == b"trak" and find(p[1], b"mdia", b"hdlr")[1][8:12] == handler)


def with_index(film, content):
    """The film with another index behind it. The old one becomes empty room, so everything else keeps its place."""
    at, _ = index_of(film)
    return film[:at + 4] + b"free" + film[at + 8:] + box(b"moov", content)


def changed(film, change):
    _, moov = index_of(film)
    change(moov)
    return with_index(film, moov)


def as_quicktime(film):
    """The same film as a QuickTime movie, as MOV files are."""
    assert film[4:8] == b"ftyp"
    return film[:8] + b"qt  " + film[12:]


def silent(moov):
    """Without its sound. A MOV describes AAC in another way than an MP4, which this script does not write."""
    moov.remove(next(p for p in moov if p[1] is track(moov, b"soun")))


def all_of(*changes):
    def change(moov):
        for one in changes:
            one(moov)
    return change


def put_into(part, offset, value):
    part[1] = part[1][:offset] + value + part[1][offset + len(value):]


def number(part, offset):
    return struct.unpack(">I", part[1][offset:offset + 4])[0]


def turned(a, b, c, d, x, y):
    """What phones write instead of turning the picture."""
    matrix = b"".join(struct.pack(">i", int(v * (1 << (30 if i % 3 == 2 else 16)))) for i, v in enumerate((a, b, 0, c, d, 0, x, y, 1)))
    return lambda moov: put_into(find(track(moov, b"vide"), b"tkhd"), 40, matrix)


def said_of_pictures(kind, content):
    """Puts a box to those that say how the pictures are stored, in place of the one that is there. None: nothing is said."""
    def change(moov):
        part = find(track(moov, b"vide"), b"mdia", b"minf", b"stbl", b"stsd")
        # They come behind 86 bytes that are the same for every way of storing.
        begin, end = 8, 8 + number(part, 8)
        all_said = [p for p in parts(part[1], begin + 86, end) if p[0] != kind] + ([] if content is None else [[kind, content]])
        packed = b"".join(box(*p) for p in all_said)
        part[1] = part[1][:begin] + struct.pack(">I", 86 + len(packed)) + part[1][begin + 4:begin + 86] + packed + part[1][end:]
    return change


def stretched(across, down):
    """Pictures that are not made of squares."""
    return said_of_pictures(b"pasp", struct.pack(">II", across, down))


def labelled(primaries, curve, matrix, is_full=False):
    """What the numbers of the pictures stand for, or at least what is said of them."""
    return said_of_pictures(b"colr", b"nclx" + struct.pack(">HHHB", primaries, curve, matrix, is_full << 7))


def labelled_inside(moov):
    """Says of the numbers that they go from 0 to 255, but only among what every H.264 picture needs: so do many phones."""
    content = find(track(moov, b"vide"), b"mdia", b"minf", b"stbl", b"stsd")[1]
    at = content.index(b"avcC")
    content = content[at + 4:at - 4 + number([None, content[at - 4:at]], 0)]
    end = 8 + struct.unpack(">H", content[6:8])[0]
    said = of_full_range(content[8:end])
    said_of_pictures(b"avcC", content[:6] + struct.pack(">H", len(said)) + said + content[end:])(moov)


def of_full_range(said):
    """See "7.3.2.1.1 Sequence parameter set data syntax" of H.264. Most of it has no fixed length."""
    bits, zeros, at = "", 0, 8
    for byte in said:
        # A 3 behind two zeros says nothing.
        if zeros < 2 or byte != 3:
            bits += "{:08b}".format(byte)
        zeros = 0 if byte else zeros + 1

    def take(count=1):
        nonlocal at
        at += count
        return int(bits[at - count:at], 2)

    def counted():
        nonlocal at
        wide = bits.index("1", at) - at
        at += wide
        return take(wide + 1) - 1
    if take(8) >= 100:
        take(16), counted(), counted(), counted(), counted(), take(2)
    else:
        take(16), counted()
    counted()
    if counted() == 0:
        counted()
    counted(), take(), counted(), counted()
    if take() == 0:
        take()
    take()
    if take():
        counted(), counted(), counted(), counted()
    if take() == 0:
        raise ValueError("The pictures of the sample say nothing about how to show them.")
    if take() and take(8) == 255:
        take(32)
    if take():
        take()
    bits = bits[:at + 3] + "1" + bits[at + 4:] if take() else bits[:at - 1] + "110110" + bits[at:]
    bits = bits[:bits.rindex("1") + 1]
    bits += "0" * (-len(bits) % 8)
    out, zeros = b"", 0
    for byte in (int(bits[i:i + 8], 2) for i in range(0, len(bits), 8)):
        if zeros == 2 and byte <= 3:
            out, zeros = out + b"\3", 0
        out += bytes([byte])
        zeros = 0 if byte else zeros + 1
    return out


def cut(*kept, rate=1 << 16):
    """Cut without encoding again: everything is still in the file, and it says which parts are to be shown (from, to).
    From None on there is nothing for a while. rate: how fast the parts are shown; 1 << 16 is as they were recorded."""
    def change(moov):
        header = find(moov, b"mvhd")
        scale = number(header, 12)
        lengths = [(number(header, 16) if to is None else int(to * scale)) - int((begin or 0) * scale) for begin, to in kept]
        put_into(header, 16, struct.pack(">I", sum(lengths)))
        for handler in (b"vide", b"soun"):
            trak = track(moov, handler)
            put_into(find(trak, b"tkhd"), 20, struct.pack(">I", sum(lengths)))
            each, first = number(find(trak, b"mdia", b"mdhd"), 12), 0
            for part in [p for p in trak if p[0] == b"edts"]:
                first = number(find(part[1], b"elst"), 12)
                trak.remove(part)
            entries = [struct.pack(">IiI", length, -1 if begin is None else first + int(begin * each), rate) for (begin, _), length in zip(kept, lengths)]
            trak.insert(1, [b"edts", [[b"elst", struct.pack(">II", 0, len(entries)) + b"".join(entries)]]])
    return change


def with_late_picture(seconds):
    """The sound begins at once, the picture only after an empty stretch."""
    def change(moov):
        header, trak = find(moov, b"mvhd"), track(moov, b"vide")
        length, wait = number(header, 16), int(seconds * number(header, 12))
        for part in (header, find(trak, b"tkhd")):
            put_into(part, 16 if part is header else 20, struct.pack(">I", length + wait))
        begin = 0
        for part in [p for p in trak if p[0] == b"edts"]:
            begin = number(find(part[1], b"elst"), 12)
            trak.remove(part)
        trak.insert(1, [b"edts", [[b"elst", struct.pack(">IIIiIIII", 0, 2, wait, -1, 1 << 16, length, begin, 1 << 16)]]])
    return change


def with_second_sound(moov):
    copy = parts(*(lambda b: (b, 0, len(b)))(box(b"trak", track(moov, b"soun"))))[0]
    put_into(find(copy[1], b"tkhd"), 12, struct.pack(">I", 3))
    moov.append(copy)


def samples(trak):
    """Offset, size, length, position behind its time and whether it stands alone, of everything in a track."""
    table = {kind: content for kind, content in find(trak, b"mdia", b"minf", b"stbl")[1]}

    def numbers(kind, skip, each):
        content = table.get(kind)
        if content is None:
            return []
        values = struct.unpack(">%dI" % ((len(content) - skip) // 4), content[skip:])
        return [values[i:i + each] for i in range(0, len(values), each)]
    sizes = [v[0] for v in numbers(b"stsz", 12, 1)]
    lengths = [length for count, length in numbers(b"stts", 8, 2) for _ in range(count)]
    behind = [v - (v >> 31 << 32) for count, v in numbers(b"ctts", 8, 2) for _ in range(count)] or [0] * len(sizes)
    alone = {v[0] for v in numbers(b"stss", 8, 1)}
    chunks, runs = [v[0] for v in numbers(b"stco", 8, 1)], numbers(b"stsc", 8, 3)
    result = []
    for i, at in enumerate(chunks):
        for _ in range(next(count for first, count, _ in reversed(runs) if first <= i + 1)):
            n = len(result)
            result.append((at, sizes[n], lengths[n], behind[n], not alone or n + 1 in alone))
            at += sizes[n]
    return result


def in_pieces(film, each=1.0, begins_whole=False):
    """As recorders write it, so that nothing is lost if they are ended: an index, then piece after piece. The index is empty,
    or it is that of the first piece as if there was nothing else."""
    at, moov = index_of(film)
    header = find(moov, b"mvhd")
    scale = number(header, 12)
    result, media, tracks, piece = box(b"ftyp", b"iso5\0\0\2\0iso5iso6mp41"), b"", [], int(begins_whole)
    for handler in (b"vide", b"soun"):
        trak = track(moov, handler)
        t = [number(find(trak, b"tkhd"), 12), number(find(trak, b"mdia", b"mdhd"), 12), samples(trak), 0, 0]
        tracks.append(t)
        while begins_whole and t[4] < each * t[1]:
            t[4] += t[2][t[3]][2]
            t[3] += 1
        run, place = t[2][:t[3]], len(result) + 8 + len(media)
        media += b"".join(film[s[0]:s[0] + s[1]] for s in run)
        put_into(find(trak, b"tkhd"), 20, struct.pack(">I", t[4] * scale // t[1]))
        put_into(find(trak, b"mdia", b"mdhd"), 16, struct.pack(">I", t[4]))
        for part in trak:
            if part[0] == b"edts":
                put_into(find(part[1], b"elst"), 8, struct.pack(">I", t[4] * scale // t[1]))

        def table(kind, rows, *first, version=0):
            return [kind, struct.pack(">I%dI" % (len(first) + 1), version << 24, *first, len(rows)) + b"".join(struct.pack(">%dI" % len(row), *row) for row in rows)]
        index = find(trak, b"mdia", b"minf", b"stbl")
        index[1] = [p for p in index[1] if p[0] == b"stsd"] + [
            table(b"stts", [(1, s[2]) for s in run]), table(b"stsc", [(1, len(run), 1)] if run else []), table(b"stsz", [(s[1],) for s in run], 0),
            table(b"stco", [(place,)] if run else [])]
        if any(s[3] for s in run):
            index[1].append(table(b"ctts", [(1, s[3] & 0xFFFFFFFF) for s in run], version=1))
        if not all(s[4] for s in run):
            index[1].append(table(b"stss", [(i + 1,) for i, s in enumerate(run) if s[4]]))
    put_into(header, 16, struct.pack(">I", max(t[4] * scale // t[1] for t in tracks)))
    moov.append([b"mvex", [[b"trex", struct.pack(">IIIIII", 0, t[0], 1, 0, 0, 0)] for t in tracks]])
    if begins_whole:
        result += box(b"mdat", media)
    result += box(b"moov", moov)
    while any(t[3] < len(t[2]) for t in tracks):
        piece += 1
        runs, media = [], b""
        for t in tracks:
            first, time = t[3], t[4]
            while t[3] < len(t[2]) and t[4] < piece * each * t[1]:
                t[4] += t[2][t[3]][2]
                t[3] += 1
            run = t[2][first:t[3]]
            runs.append((t[0], time, run, len(media)))
            media += b"".join(film[s[0]:s[0] + s[1]] for s in run)

        def head(before):
            return box(b"moof", [[b"mfhd", struct.pack(">II", 0, piece)]] + [[b"traf", [
                [b"tfhd", struct.pack(">II", 0x20000, track_id)],
                [b"tfdt", struct.pack(">IQ", 1 << 24, time)],
                [b"trun", struct.pack(">IIi", 0x1000F01, len(run), before + 8 + start)
                 + b"".join(struct.pack(">IIIi", s[2], s[1], 0x2000000 if s[4] else 0x1010000, s[3]) for s in run)]]] for track_id, time, run, start in runs if run])
        result += head(len(head(0))) + box(b"mdat", media)
    return result


# ---------------------------------------------------------------------- Pictures

def picture(path):
    """Rows of pixels of a PNG file."""
    data = path.read_bytes()
    at, packed = 8, b""
    while at < len(data):
        size, kind = struct.unpack(">I4s", data[at:at + 8])
        if kind == b"IHDR":
            width, height, _, colour = struct.unpack(">IIBB", data[at + 8:at + 18])
        if kind == b"IDAT":
            packed += data[at + 8:at + 8 + size]
        at += 12 + size
    each = {2: 3, 6: 4}[colour]
    raw, rows, above = zlib.decompress(packed), [], bytearray(width * each)
    for y in range(height):
        at = y * (width * each + 1)
        how, row = raw[at], bytearray(raw[at + 1:at + 1 + width * each])
        for i in range(len(row)):
            left, up, corner = (row[i - each] if i >= each else 0), above[i], (above[i - each] if i >= each else 0)
            if how == 1:
                row[i] = row[i] + left & 255
            elif how == 2:
                row[i] = row[i] + up & 255
            elif how == 3:
                row[i] = row[i] + (left + up) // 2 & 255
            elif how == 4:
                a, b, c = abs(up - corner), abs(left - corner), abs(left + up - 2 * corner)
                row[i] = row[i] + (left if a <= b and a <= c else up if b <= c else corner) & 255
        rows.append([tuple(row[x * each:x * each + 3]) for x in range(width)])
        above = row
    return rows


def difference(one, other):
    if len(one) != len(other) or len(one[0]) != len(other[0]):
        return 999.0
    total = sum(abs(a - b) for p, q in zip(one, other) for s, t in zip(p, q) for a, b in zip(s, t))
    return total / (len(one) * len(one[0]) * 3)


def shade(one, other):
    """How much lighter or darker, or of another colour, one is as a whole. What the encoder does to the details does not count."""
    means = [[sum(p[c] for row in rows for p in row) / (len(rows) * len(rows[0])) for c in range(3)] for rows in (one, other)]
    return max(abs(a - b) for a, b in zip(*means))


def light(stored):
    return stored / 3294.6 if stored <= 10.31 else ((stored / 255 + 0.055) / 1.055) ** 2.4


def stored(light):
    return 255 * (light * 12.92 if light <= 0.0031308 else 1.055 * light ** (1 / 2.4) - 0.055)


def own_background(rows, width, height, sigma):
    """What a picture is behind itself: as large as the canvas, blurred, and with 0.6 of its light."""
    tall, wide = len(rows), len(rows[0])
    scale = max(width / wide, height / tall)

    def places(size, full):
        for i in range(size):
            at = min(max((i + 0.5 - size / 2) / scale + full / 2 - 0.5, 0), full - 1)
            yield int(at), min(int(at) + 1, full - 1), at - int(at)
    across = list(places(width, wide))
    large = []
    for a, b, v in places(height, tall):
        line = [[p * (1 - v) + q * v for p, q in zip(s, t)] for s, t in zip(rows[a], rows[b])]
        large.append([tuple(light(p * (1 - u) + q * u) for p, q in zip(line[c], line[d])) for c, d, u in across])
    reach = int(3 * sigma) + 1
    weights = [math.exp(-0.5 * (i / sigma) ** 2) for i in range(-reach, reach + 1)]
    weights = [w / sum(weights) for w in weights]

    def blurred(lines):
        result = []
        for line in lines:
            long = [line[0]] * reach + line + [line[-1]] * reach
            result.append([tuple(sum(w * p[c] for w, p in zip(weights, long[i:])) for c in range(3)) for i in range(len(line))])
        return [list(column) for column in zip(*result)]
    return [[tuple(stored(0.6 * v) for v in p) for p in row] for row in blurred(blurred(large))]


def as_hdr(number, curve):
    """What a screen without HDR shows of a colour that is stored as HLG (18) or PQ (16), see FromHdr in Shaders.hlsl."""
    c = [min(max(v / 255, 0), 1) for v in number]
    if curve == 18:
        bright = [v * v / 3 if v <= 0.5 else (math.exp((v - 0.55991073) / 0.17883277) + 0.28466892) / 12 for v in c]
        more = max(0.2627 * bright[0] + 0.6780 * bright[1] + 0.0593 * bright[2], 1e-6) ** 0.2 * 1000 / 203
    else:
        power = [v ** (1 / 78.84375) for v in c]
        bright, more = [(max(p - 0.8359375, 0) / (18.8515625 - 18.6875 * p)) ** (1 / 0.1593017578125) for p in power], 10000 / 203
    r, g, b = (v * more for v in bright)
    c = [max(0, v) for v in (1.6605 * r - 0.5876 * g - 0.0728 * b, -0.1246 * r + 1.1329 * g - 0.0083 * b, -0.0182 * r - 0.1006 * g + 1.1187 * b)]
    peak = max(c)
    less = (1 - 0.3 * math.exp((0.7 - peak) / 0.3)) / peak if peak > 0.7 else 1
    return tuple(stored(v * less) for v in c)


def read_as(rows, matrix, curve=1, is_full=False):
    """What becomes of pictures that were stored as BT.709 if something else is said of them."""
    share = {1: (0.2126, 0.0722), 5: (0.299, 0.114), 6: (0.299, 0.114), 9: (0.2627, 0.0593)}
    (red, blue), (red_now, blue_now) = share[1], share[matrix]

    def colour(p):
        grey = red * p[0] + (1 - red - blue) * p[1] + blue * p[2]
        r = grey + (p[0] - grey) * (1 - red_now) / (1 - red)
        b = grey + (p[2] - grey) * (1 - blue_now) / (1 - blue)
        seen = (r, (grey - red_now * r - blue_now * b) / (1 - red_now - blue_now), b)
        if is_full:
            # Stored were 16 ... 235 for the light and 16 ... 240 for the colour.
            seen = [16 + grey * 219 / 255 + (v - grey) * 224 / 255 for v in seen]
        return as_hdr(seen, curve) if curve in (16, 18) else tuple(min(max(v, 0), 255) for v in seen)
    return [[colour(p) for p in row] for row in rows]


def clockwise(rows):
    return [list(row) for row in zip(*rows[::-1])]


def mirrored(rows):
    return [row[::-1] for row in rows]


# ---------------------------------------------------------------------- Kadraj

def run(*arguments):
    there = dict(os.environ, KADRAJ_LIBRARY=str(folder / "library"), KADRAJ_SETTINGS=str(folder / "settings.json"), KADRAJ_LANGUAGE="tr")
    language = ["-AppleLanguages", "(tr)"] if IS_MAC else []
    r = subprocess.run([str(app), *map(str, arguments), *language], env=there, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=240)
    return r.returncode, r.stdout.decode("utf-8", "replace")


def film(name, content=None):
    """The film in the library, or None and why not. The file itself has to stay as it is."""
    path = folder / "films" / name
    if content is not None:
        path.write_bytes(content)
    before = (hashlib.sha256(path.read_bytes()).hexdigest(), path.stat().st_mtime_ns, path.stat().st_mode)
    code, said = run("--film", path, folder / "library")
    check(name + ": the file stays as it is", before == (hashlib.sha256(path.read_bytes()).hexdigest(), path.stat().st_mtime_ns, path.stat().st_mode))
    if code:
        check(name + ": refused in words", code == 3 and "Açılamadı: " in said, said)
        return None, said
    told = dict(line.split(": ", 1) for line in said.splitlines() if ": " in line)
    place = folder / "library" / (told["Proje"] + ".kadraj")
    project = json.loads((place / "project.json").read_text("utf-8"))
    project["place"], project["note"], project["isCopied"] = place, told.get("Not"), "kopyalandı" in told["Dosya"]
    return project, said


def shot(project, seconds):
    path = folder / "pictures" / ("%s-%s.png" % (project["name"], seconds))
    code, said = run("--frame", project["place"], seconds, path, 160)
    if code:
        check("a picture of " + project["name"], False, said)
        return [[(0, 0, 0)]]
    return picture(path)


def is_film(name, project, said, size=SIZE, length=LENGTH, has_sound=True):
    if project is None:
        check(name + " opens", False, said)
        return False
    screen, camera = project["screen"], project.get("camera")
    seen = (screen["pixelWidth"], screen["pixelHeight"], project["duration"], screen["kind"], project["name"], camera)
    check("%s: %d x %d, %.2f s%s" % (name, size[0], size[1], project["duration"], "" if has_sound else ", silent"),
          (screen["pixelWidth"], screen["pixelHeight"]) == size and abs(project["duration"] - length) < 0.06 and screen["kind"] == "film"
          and project["name"] == pathlib.Path(name).stem and (camera is not None and camera["hasAudio"]) == has_sound, seen)
    return True


def test_films(plain):
    first, said = film("plain.mp4", plain)
    if not is_film("plain.mp4", first, said):
        return
    check("the look is plain and nothing is enlarged", first["style"]["padding"] == 0 and not first["zooms"], first["style"])
    at_one, at_three, at_five = shot(first, 1), shot(first, 3), shot(first, 5)
    check("the pictures can be told apart", min(difference(at_one, at_three), difference(at_three, at_five)) > 3 * SAME)
    for seconds, picture_then in ((0, shot(first, 0)), (3, at_three)):
        off = shade(shot({"name": "sample", "place": sample}, seconds), picture_then)
        check("nothing has become lighter or darker on the way, at %d s (%.2f)" % (seconds, off), off < 1)

    print("Turned and stretched")
    width, height = SIZE
    for name, size, change, expected in [
            ("right.mp4", (height, width), turned(0, 1, -1, 0, height, 0), clockwise(at_three)),
            ("over.mp4", SIZE, turned(-1, 0, 0, -1, width, height), clockwise(clockwise(at_three))),
            ("left.mp4", (height, width), turned(0, -1, 1, 0, 0, width), clockwise(clockwise(clockwise(at_three)))),
            ("mirrored.mp4", SIZE, turned(-1, 0, 0, 1, width, 0), mirrored(at_three))]:
        project, said = film(name, changed(plain, change))
        if is_film(name, project, said, size):
            off = difference(shot(project, 3), expected)
            check("%s: upright (%.2f)" % (name, off), off < SAME)
    project, said = film("wide.mp4", changed(plain, stretched(4, 3)))
    if is_film("wide.mp4", project, said, (round(width * 4 / 3), height)):
        rows = shot(project, 3)
        check("wide.mp4: as wide as it is meant to be (%d x %d)" % (len(rows[0]), len(rows)), abs(len(rows) - 160 * height * 3 / (width * 4)) <= 1)
    project, said = film("tall.mp4", changed(plain, all_of(stretched(4, 3), turned(0, 1, -1, 0, height, 0))))
    is_film("tall.mp4", project, said, (height, round(width * 4 / 3)))

    print("Its own background")
    project, said = film("behind.mp4", plain)
    if is_film("behind.mp4", project, said):
        file = project["place"] / "project.json"
        content = json.loads(file.read_text("utf-8"))
        content["style"].update(aspect="portrait9x16", padding=0, cornerRadius=0, shadowOpacity=0, background={"kind": "video"})
        file.write_text(json.dumps(content), "utf-8")
        rows, middle = shot(project, 3), range(55, 105)
        wanted = own_background(at_three, 90, 160, 40 / 12)
        off = difference([r for y, r in enumerate(rows) if y not in middle], [r for y, r in enumerate(wanted) if y not in middle])
        check("%d x %d, filled with the picture itself (%.2f)" % (len(rows[0]), len(rows), off), (len(rows[0]), len(rows)) == (90, 160) and off < 2)
        # The upper left quarter of what can be seen of it, in one colour.
        content["masks"] = [{"id": "00000000-0000-4000-8000-000000000001", "start": 0, "end": LENGTH, "x": 0, "y": 0, "width": 0.5, "height": 0.5,
                             "kind": "cover", "strength": 0.5}]
        file.write_text(json.dumps(content), "utf-8")
        hidden = [p for row in at_three[:45] for p in row[:80]]
        plainly = tuple(stored(sum(light(p[c]) for p in hidden) / len(hidden)) for c in range(3))
        rows = shot(project, 3)
        wanted = own_background([[plainly if y < 45 and x < 80 else p for x, p in enumerate(row)] for y, row in enumerate(at_three)], 90, 160, 40 / 12)
        off = difference([r for y, r in enumerate(rows) if y not in middle], [r for y, r in enumerate(wanted) if y not in middle])
        check("what is hidden in the picture is hidden behind it too (%.2f)" % off, off < 2)

    print("Cut, and in pieces")
    project, said = film("cut.mp4", changed(plain, cut((2, None))))
    if is_film("cut.mp4", project, said, length=LENGTH - 2):
        off = difference(shot(project, 1), at_three)
        check("cut.mp4: begins where it was cut (%.2f)" % off, off < SAME)
    project, said = film("between.mp4", changed(plain, cut((2.01, None))))
    if is_film("between.mp4", project, said, length=LENGTH - 2.01):
        off = max(difference(shot(project, 0), shot(first, 2)), difference(shot(project, 1), at_three))
        check("between.mp4: begins with the picture that was cut in two (%.2f)" % off, off < SAME)
    project, said = film("late.mp4", changed(plain, with_late_picture(0.5)))
    if is_film("late.mp4", project, said, length=LENGTH + 0.5):
        off = max(difference(shot(project, 0.2), shot(first, 0)), difference(shot(project, 3.5), at_three))
        check("late.mp4: waits with its first picture (%.2f)" % off, off < SAME)
    project, said = film("parts.mp4", changed(plain, cut((4, 6), (None, 1), (2, 4))))
    if is_film("parts.mp4", project, said, length=5):
        off = max(difference(shot(project, 1), at_five), difference(shot(project, 4), at_three))
        check("parts.mp4: one part after the other (%.2f)" % off, off < SAME)
        off = difference(shot(project, 2.5), shot(project, 1.99))
        check("parts.mp4: stands still where there is nothing (%.2f)" % off, off < SAME)
    pieces = in_pieces(plain)
    for name, content in (("pieces.mp4", pieces), ("more pieces.mp4", in_pieces(plain, begins_whole=True))):
        project, said = film(name, content)
        if is_film(name, project, said):
            off = max(difference(shot(project, 0.5), shot(first, 0.5)), difference(shot(project, 3), at_three), difference(shot(project, 5), at_five))
            check("%s: the same pictures (%.2f)" % (name, off), off < SAME)
    half = pieces[:len(pieces) * 6 // 10]
    project, said = film("half.mp4", half)
    if project is None:
        check("half.mp4 opens", False, said)
    else:
        check("half.mp4: goes as far as it was written, %.2f s" % project["duration"], LENGTH * 0.4 < project["duration"] < LENGTH * 0.75)
        off = difference(shot(project, 3), at_three)
        check("half.mp4: the same pictures (%.2f)" % off, off < SAME)

    print("Sound")
    project, said = film("two.mp4", changed(plain, with_second_sound))
    if is_film("two.mp4", project, said):
        check("two.mp4: says that only one sound is used", project["note"] is not None and "2 ses kanalı" in project["note"], project["note"])
    project, said = film("silent.mp4", changed(plain, lambda moov: moov.remove(next(p for p in moov if p[1] is track(moov, b"soun")))))
    if is_film("silent.mp4", project, said, has_sound=False):
        check("silent.mp4: nothing to say about it", project["note"] is None, project["note"])


def test_labels(plain):
    """What a film says about its colours does not always change what it looks like. But what comes out is always what was seen."""
    print("Labels of colours")
    first, said = film("labels.mp4", plain)
    if first is None:
        check("labels.mp4 opens", False, said)
        return
    moments = (0, 3)
    plainly = [shot(first, s) for s in moments]
    for name, label, limit in [
            ("says BT.709", (1, 1, 1), SAME),
            ("says sRGB", (1, 13, 1), SAME),
            ("says nothing", None, SAME),
            ("says BT.601", (6, 6, 6), SAME),
            ("says BT.2020", (9, 14, 9), SAME),
            ("says full range", (1, 1, 1, True), SAME),
            ("says full range inside", None, SAME),
            ("says full range twice", (1, 1, 1, True), SAME),
            ("says full range in a MOV", (1, 1, 1, True), SAME),
            ("says HLG", (9, 18, 9), 2 * SAME),
            ("says HLG in BT.709", (1, 18, 1), 2 * SAME),
            ("says PQ", (9, 16, 9), 2 * SAME)]:
        change, is_inside = said_of_pictures(b"colr", None) if label is None else labelled(*label), name.endswith(("inside", "twice"))
        if is_inside:
            change = all_of(change, labelled_inside)
        is_mov = name.endswith("MOV")
        content, file = changed(plain, all_of(change, silent) if is_mov else change), name + ".mp4"
        if is_mov:
            content, file = as_quicktime(content), name + ".mov"
        project, said = film(file, content)
        # What a Mac tells of it
        for line in said.splitlines():
            if line.startswith("Renkler: "):
                print("         %s: %s" % (name, line))
        if not is_film(file, project, said, has_sound=not is_mov):
            continue
        seen = [shot(project, s) for s in moments]
        _, curve, matrix, *is_full = label or (1, 1, 1, is_inside)
        off = max(difference(a, read_as(b, matrix, curve, any(is_full))) for a, b in zip(seen, plainly))
        check("%s: the right colours (%.2f)" % (name, off), off < limit)
        # Only its beginning, that is enough and takes less time.
        file = project["place"] / "project.json"
        content = json.loads(file.read_text("utf-8"))
        content["clips"][0]["sourceEnd"] = 4
        file.write_text(json.dumps(content), "utf-8")
        code, said = run("--export", project["place"], folder / (name + " again.mp4"), "mp4", 720, 30)
        again, said = film("../%s again.mp4" % name) if code == 0 else (None, said)
        if again is None:
            check(name + ": can be exported", False, said)
            continue
        off = [shade(a, shot(again, s)) for s, a in zip(moments, seen)]
        check("%s: exported as it was seen (%s)" % (name, ", ".join("%.2f" % v for v in off)), max(off) < 1)


def test_harm(plain):
    """Nobody writes such films by accident. Whatever Kadraj makes of them, it must not get lost in them."""
    print("Made to do harm")
    _, moov = index_of(plain)
    pieces, deep = in_pieces(plain), 20000
    run = pieces.index(b"trun") + 4
    for name, content in [
            ("boxes in boxes.mp4", with_index(plain, b"".join(struct.pack(">I4s", 8 * (deep - i), b"trak") for i in range(deep)))),
            # Its end lies before its beginning.
            ("going back.mp4", with_index(plain, struct.pack(">I4sQ", 1, b"trak", (1 << 64) - 8) + b"".join(box(*part) for part in moov))),
            ("countless.mp4", pieces[:run] + struct.pack(">II", 0x1000001, 0x7FFFFFFF) + pieces[run + 8:])]:
        began = time.monotonic()
        try:
            said = film(name, content)[1]
        except subprocess.TimeoutExpired:
            said = "no answer"
        took = time.monotonic() - began
        check("%s: %.1f s, %s" % (name, took, said.strip()[:100].replace("\n", " ")), took < 20, said)


def test_files(plain):
    print("Unusual files")
    project, said = film("wrong name.mkv", plain)
    if is_film("wrong name.mkv", project, said):
        check("goes by what is in it", project["screen"]["file"] == "film.mp4", project["screen"])
    name = "şehir #1 %20 & çığ.mp4"
    project, said = film(name, plain)
    is_film(name, project, said)
    (folder / "films" / "locked.mp4").write_bytes(plain)
    os.chmod(folder / "films" / "locked.mp4", stat.S_IREAD)
    if IS_MAC:
        os.chflags(folder / "films" / "locked.mp4", stat.UF_IMMUTABLE)   # "Locked" in the Finder
    project, said = film("locked.mp4")
    if is_film("locked.mp4", project, said):
        own = project["place"] / project["screen"]["file"]
        check("our own copy can be deleted", os.access(own, os.W_OK) and not (IS_MAC and own.stat().st_flags & stat.UF_IMMUTABLE))
    if IS_MAC:
        os.chflags(folder / "films" / "locked.mp4", 0)
    os.chmod(folder / "films" / "locked.mp4", stat.S_IREAD | stat.S_IWRITE)

    with open(folder / "films" / "large.mp4", "wb") as f:
        f.write(plain + struct.pack(">I4s", LARGE, b"free"))
        f.truncate(len(plain) + LARGE)
    project, said = film("large.mp4")
    if is_film("large.mp4", project, said):
        original, own = folder / "films" / "large.mp4", project["place"] / project["screen"]["file"]
        check("a large film takes no room of its own", not project["isCopied"] and (IS_MAC or os.path.samefile(original, own)), said)
        original.unlink()
        check("and stays when the file is deleted", own.stat().st_size == len(plain) + LARGE and difference(shot(project, 3), shot(project, 3)) == 0)
    else:
        (folder / "films" / "large.mp4").unlink()

    print("What cannot be opened")
    at, _ = index_of(plain)
    for name, content, words in [
            ("empty.mp4", b"", "bu dosya onlardan biri değil"),
            ("letter.mp4", "Bu bir video değil, yalnızca bir yazı.".encode("utf-8"), "bu dosya onlardan biri değil"),
            ("no index.mp4", plain[:at + 4] + b"free" + plain[at + 8:], "Video dosyası eksik"),
            ("cut off.mp4", plain[:len(plain) // 2], "Video dosyası eksik"),
            ("photo.heic", box(b"ftyp", b"heic" + bytes(4) + b"mif1heic") + box(b"meta", bytes(400)) + box(b"mdat", bytes(4000)), "bu dosya onlardan biri değil"),
            ("sound only.mp4", changed(plain, lambda moov: moov.remove(next(p for p in moov if p[1] is track(moov, b"vide")))), "Bu dosyada görüntü yok"),
            ("slowed.mp4", changed(plain, cut((0, 4), rate=1 << 15)), "hızı değiştirilmiş")]:
        project, said = film(name, content)
        check("%s: %s" % (name, said.strip()[:120]), project is None and words in said, said)
    code, said = run("--film", folder / "films" / "nothing.mp4", folder / "library")
    check("a file that is not there", code == 3, said)
    if not IS_MAC:
        (folder / "films" / "busy.mp4").write_bytes(plain)
        with open(folder / "films" / "busy.mp4", "r+b"):
            code, said = run("--film", folder / "films" / "busy.mp4", folder / "library")
        check("a file that is still being written", code == 3 and "başka bir program" in said, said)
    check("nothing is left of them", not [p for p in (folder / "library").iterdir() if p.suffix != ".kadraj" or not (p / "project.json").exists()])


def test_use(plain):
    print("What comes after")
    project, said = film("used.mp4", changed(plain, turned(0, 1, -1, 0, SIZE[1], 0)))
    if not is_film("used.mp4", project, said, SIZE[::-1]):
        return
    code, said = run("--export", project["place"], folder / "used again.mp4", "mp4", 720, 30)
    check("can be exported", code == 0 and (folder / "used again.mp4").exists(), said)
    again, said = film("../used again.mp4")
    if again is not None:
        check("with its picture and its sound", again["screen"]["pixelHeight"] > again["screen"]["pixelWidth"] and again["camera"]["hasAudio"] and abs(again["duration"] - LENGTH) < 0.06
              and difference(shot(again, 3), shot(project, 3)) < SAME, (again["screen"], again["duration"]))
    claude_test.app, claude_test.folder = app, folder
    k = claude_test.Kadraj()
    card = project["id"].replace("-", "").lower()[:8]
    text, _, _ = k.use("list_recordings")
    check("Claude hears that it is a ready video", card + ' "used"' in text and "ready video 720x1280, sound" in text, text)
    text, _, failed = k.use("read_recording", recording=card)
    check("and what its sound is like", not failed and "The sound of the video is usually at" in text and "microphone" not in text.split("HOW IT IS EDITED NOW")[0], text)
    text, _, failed = k.use("edit_recording", recording=card, keep=[{"from": 2, "to": 5}], sound={"microphone": 0.5, "computer": 1}, zooms=[{"from": 2, "to": 4, "scale": 1.5, "x": 0.5, "y": 0.4}])
    check("Claude edits it", not failed and "computer changes nothing" in text, text)
    k.end()


def main():
    global app, sample, folder
    if len(sys.argv) != 4:
        sys.exit(__doc__)
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8")
    app, sample, folder = (pathlib.Path(a).resolve() for a in sys.argv[1:])
    if folder.exists() and any(folder.iterdir()):
        sys.exit("Not empty: %s" % folder)
    for part in ("films", "pictures", "library", "videos"):
        (folder / part).mkdir(parents=True)
    (folder / "settings.json").write_text(json.dumps({"exportFolder": str(folder / "videos")}), "utf-8")
    code, said = run("--export", sample, folder / "plain.mp4", "mp4", 720, 30)
    if code:
        sys.exit("The sample cannot be exported:\n" + said)
    plain = (folder / "plain.mp4").read_bytes()
    for test in (test_films, test_labels, test_files, test_harm, test_use):
        try:
            test(plain)
        except Exception:
            check(test.__name__, False, traceback.format_exc())
    print("ALL RIGHT" if claude_test.problems == 0 else "%d WRONG" % claude_test.problems)
    sys.exit(1 if claude_test.problems else 0)


if __name__ == "__main__":
    main()
