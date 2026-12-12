#!/usr/bin/env python3
"""Draws the same frames of the same projects with Kadraj for macOS or for Windows.

    python3 scripts/compat_frames.py <Kadraj program> <sample project> <output folder>

Both apps read the same project files and have to show the same picture. The Build workflow runs this on a Mac and keeps
the sample project with the pictures ("reference"), the Windows workflow draws them again and compares.
"""
import json, os, shutil, subprocess, sys

program, sample, output = sys.argv[1:4]
MOMENTS = {"default": [0.5, 2, 3.3, 5.1, 7.4, 9.9], "tall": [2, 5.1, 9.9], "plain": [3.3, 7.4], "cuts": [1, 4, 6]}


def variant(name, p):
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
    if name == "cuts":
        clip = p["clips"][0]
        first, second = dict(clip), dict(clip)
        first.update(id="00000000-0000-4000-8000-000000000001", sourceStart=1.0, sourceEnd=4.0, speed=2.0)
        second.update(id="00000000-0000-4000-8000-000000000002", sourceStart=6.0, sourceEnd=11.0, speed=0.75)
        p["clips"] = [first, second]
    return p


os.makedirs(output, exist_ok=True)
for name, moments in MOMENTS.items():
    folder = os.path.join(output, "project-" + name)
    shutil.copytree(sample, folder, dirs_exist_ok=True)
    path = os.path.join(folder, "project.json")
    with open(path, encoding="utf-8") as f:
        project = variant(name, json.load(f))
    with open(path, "w", encoding="utf-8") as f:
        json.dump(project, f, indent=2, ensure_ascii=False)
    for t in moments:
        subprocess.run([program, "--frame", folder, str(t), os.path.join(output, f"{name}-{t}.png")], check=True)
    with open(os.path.join(output, name + ".txt"), "w", encoding="utf-8") as f:
        f.write(subprocess.run([program, "--timeline", folder, "0.25"], check=True, capture_output=True).stdout.decode("utf-8"))
    shutil.rmtree(folder)
