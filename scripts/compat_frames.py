#!/usr/bin/env python3
"""Draws the same frames of the same projects with Kadraj for macOS or for Windows.

    python3 scripts/compat_frames.py <Kadraj program> <sample project> <output folder>

Both apps read the same project files and have to show the same picture. The Build workflow runs this on a Mac and keeps
the sample project with the pictures ("reference"), the Windows workflow draws them again and compares. Pictures whose
names begin with "look-" have a lot of text in them, and each system has a font of its own: those are for the eye.
"""
import json, math, os, shutil, subprocess, sys

program, sample, output = sys.argv[1:4]
MOMENTS = {"default": [0.5, 2, 3.3, 5.1, 7.4, 9.9], "tall": [2, 5.1, 9.9], "plain": [3.3, 7.4], "cuts": [1, 4, 6],
           "hidden": [0.5, 2, 4.2, 5.1, 7.4, 9.9], "beside": [0.5, 2.4, 4.2, 7.4], "stacked": [2, 5.1],
           "changing": [1, 2.2, 2.35, 3.5, 4.3, 5.5, 7.25, 8.5, 9.35, 10.25], "joined": [0.6, 1.1, 1.55, 3.3, 5.5, 7.9],
           "filled": [0.5, 2, 4.2, 5.1, 6.2, 7.4, 9.9],
           "look-box": [0.6, 1.8, 4.2], "look-outline": [1, 3, 5.4], "look-words": [0.6, 2.4, 7.5]}
SPOKEN = "Merhaba, bugün size yeni sürümü göstereceğim. Iıı, önce ekranı kaydediyoruz, sonra da metinden kesiyoruz. Çok kolay, değil mi?"


def mask(number, start, end, x, y, width, height, kind, strength):
    return {"id": f"00000000-0000-4000-8000-0000000001{number:02}", "start": start, "end": end, "x": x, "y": y,
            "width": width, "height": height, "kind": kind, "strength": strength}


def part(number, start, end, layout, **settings):
    return {"id": f"00000000-0000-4000-8000-0000000002{number:02}", "start": start, "end": end, "layout": layout, **settings}


def transcript():
    """Something that is said in the twelve seconds of the sample."""
    sentences, t = [[]], 0.4
    for text in SPOKEN.split(" "):
        sentences[-1].append({"text": text, "start": round(t, 3), "end": round(t + 0.35 + 0.03 * len(text), 3)})
        t += 0.45 + 0.04 * len(text)
        if text[-1] in ".?": sentences.append([])
    return {"formatVersion": 1, "language": "tr", "engine": "wiro", "covered": [{"start": 0, "end": 12}], "sentences": [{"words": s} for s in sentences if s]}


def variant(name, p, events):
    style, camera, cursor = p["style"], p["cameraStyle"], p["cursorStyle"]
    if name == "tall":
        style.update(aspect="portrait9x16", padding=0.05, cornerRadius=40, shadowOpacity=0.8, shadowRadius=80)
        style["background"].update(gradientIndex=20)
        camera.update(shape="roundedRect", corner="topLeft", size=0.4, margin=0.06, mirror=False, borderWidth=10, roundness=0.3)
        cursor.update(size=3, smoothing=0, clickColor={"r": 1, "g": 0.3, "b": 0.2, "a": 0.8})
    if name == "plain":
        style.update(aspect="square", padding=0.2, cornerRadius=0, shadowOpacity=0)
        style["background"].update(kind="solid", solid={"r": 0.2, "g": 0.5, "b": 0.4, "a": 1})
        camera.update(shape="square", corner="bottomLeft", shadow=False, borderWidth=4, borderColor={"r": 1, "g": 0.8, "b": 0, "a": 1})
        cursor.update(hideWhenIdle=True, idleDelay=0.5)
    if name in ("cuts", "joined"):
        clip = p["clips"][0]
        first, second = dict(clip), dict(clip)
        first.update(id="00000000-0000-4000-8000-000000000001", sourceStart=1.0, sourceEnd=4.0, speed=2.0)
        second.update(id="00000000-0000-4000-8000-000000000002", sourceStart=6.0, sourceEnd=11.0, speed=0.75)
        p["clips"] = [first, second]
    if name == "hidden":
        p["crop"] = {"x": 0.08, "y": 0.1, "width": 0.7, "height": 0.75}
        p["masks"] = [mask(1, 0, 12, 0.2, 0.2, 0.3, 0.12, "blur", 0.5), mask(2, 1, 8, 0.55, 0.3, 0.3, 0.2, "pixelate", 0.3),
                      mask(3, 0, 6, 0.05, 0.6, 0.2, 0.1, "cover", 0.5), mask(4, 7, 12, 0.3, 0.45, 0.35, 0.3, "blur", 1)]
        p["keyStyle"] = {"visible": True, "size": 1.5}
        events["keys"] = [{"t": 1.5, "keys": ["Ctrl", "Shift", "K"]}, {"t": 4.05, "keys": ["F5"]},
                          {"t": 4.8, "keys": ["Alt", "Tab"]}, {"t": 8.7, "keys": ["Ctrl", "C"]}]
    if name == "beside":
        style.update(aspect="landscape16x9", cornerRadius=36)
        camera.update(layout="split", side="right", share=0.35, borderWidth=6)
        p["masks"] = [mask(5, 0, 12, 0, 0.5, 0.5, 0.2, "blur", 0.5), mask(6, 0, 12, 0.6, 0.6, 0.4, 0.4, "pixelate", 0.5)]
        events["keys"] = [{"t": 2, "keys": ["Ctrl", "S"]}]
    if name == "stacked":
        style.update(aspect="portrait9x16", padding=0.05, cornerRadius=28)
        camera.update(layout="split", side="top", share=0.2, mirror=False)
        p["crop"] = {"x": 0.08, "y": 0.1, "width": 0.7, "height": 0.75}
    if name == "changing":
        style.update(aspect="landscape16x9", shadowOpacity=0.7)
        camera.update(shape="roundedRect", place={"x": 0.5, "y": 1}, size=0.3, borderWidth=8, transition=0.8)
        p["layouts"] = [part(1, 0, 2, "camera"), part(2, 4, 7, "split", side="right", share=0.3),
                        part(3, 7, 9, "split", side="left", share=0.5), part(4, 10, 12, "screen"),
                        part(5, 8, 9, "bubble", size=0.4, corner="topRight", place={"x": 0.8, "y": 0.25})]
        events["keys"] = [{"t": 3, "keys": ["Ctrl", "Z"]}]
    if name == "filled":
        # The recording is its own background: cropped, with hidden places, zoomed, and beside a camera that changes.
        style.update(aspect="portrait9x16", padding=0.06, cornerRadius=30, shadowOpacity=0.7)
        style["background"].update(kind="video", videoBlur=24)
        camera.update(place={"x": 0.5, "y": 1}, size=0.35, transition=0.8)
        p["crop"] = {"x": 0.08, "y": 0.1, "width": 0.7, "height": 0.75}
        p["masks"] = [mask(7, 0, 5, 0.2, 0.2, 0.3, 0.3, "cover", 0.5), mask(8, 2, 12, 0.5, 0.5, 0.3, 0.25, "pixelate", 1)]
        p["layouts"] = [part(1, 6, 9, "split", side="top", share=0.3)]
    if name.startswith("look-"):
        clip = p["clips"][0]
        p["clips"] = [dict(clip, id="00000000-0000-4000-8000-000000000001", sourceStart=0.3, sourceEnd=4.1),
                      dict(clip, id="00000000-0000-4000-8000-000000000002", sourceStart=4.8, sourceEnd=8, speed=1.5),
                      dict(clip, id="00000000-0000-4000-8000-000000000003", sourceStart=8, sourceEnd=12)]
        p["corrections"] = [{"start": 1.17, "was": "bugün", "text": "bu videoda"}]
        p["subtitles"] = {"visible": True}
        # Shortcuts are where neither the subtitles nor a camera in the middle of the edge is.
        events["keys"] = [{"t": t, "keys": ["Ctrl", "Shift", "S"]} for t in (0.7, 2.9)]
    if name == "look-outline":
        style.update(aspect="portrait9x16")
        camera.update(place={"x": 0.5, "y": 1}, size=0.3)
        p["subtitles"].update(look="outline", length="oneLine", position="top", highlightColor={"r": 0.2, "g": 0.9, "b": 0.5, "a": 1})
    if name == "look-words": p["subtitles"].update(look="outline", length="fewWords", position="middle", size=1.2)
    if name == "joined":
        # A part that ends a hair before the next one, one that ends 10 ms before a cut, one that begins 18 ms after it,
        # two that begin together, and a place that does not belong to its corner.
        style.update(aspect="landscape16x9")
        camera.update(corner="topLeft", place={"x": 0.8, "y": 0.6}, transition=0.4)
        p["layouts"] = [part(1, 1.5, math.nextafter(3, 0), "split", side="left", share=0.4), part(2, 3, 3.99, "camera"),
                        part(3, 6.018, 10, "split", side="right", share=0.3),
                        part(4, 7, 8, "bubble", size=0.3, corner="topLeft"), part(5, 7.001, 9, "camera"),
                        part(6, 9.6, 9.62, "screen")]
        events["keys"] = [{"t": 7.5, "keys": ["Ctrl", "S"]}]


os.makedirs(output, exist_ok=True)
for name, moments in MOMENTS.items():
    folder = os.path.join(output, "project-" + name)
    shutil.copytree(sample, folder, dirs_exist_ok=True)
    files = [os.path.join(folder, "project.json"), os.path.join(folder, "events.json")]
    contents = [json.load(open(path, encoding="utf-8")) for path in files]
    variant(name, *contents)
    for path, content in zip(files, contents):
        with open(path, "w", encoding="utf-8") as f:
            json.dump(content, f, indent=2, ensure_ascii=False)
    if name.startswith("look-"):
        with open(os.path.join(folder, "transcript.json"), "w", encoding="utf-8") as f:
            json.dump(transcript(), f, ensure_ascii=False)
    for t in moments:
        subprocess.run([program, "--frame", folder, str(t), os.path.join(output, f"{name}-{t}.png")], check=True)
    with open(os.path.join(output, name + ".txt"), "w", encoding="utf-8") as f:
        f.write(subprocess.run([program, "--timeline", folder, "0.25"], check=True, capture_output=True).stdout.decode("utf-8"))
    shutil.rmtree(folder)
