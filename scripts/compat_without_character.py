"""Takes the character out of a project, for the comparison of both apps: only Kadraj for Windows draws characters so far.

compat_without_character.py <project.json>
"""
import json
import sys

path = sys.argv[1]
with open(path, encoding="utf-8") as file:
    project = json.load(file)
if project.pop("character", None) is not None:
    with open(path, "w", encoding="utf-8") as file:
        json.dump(project, file, ensure_ascii=False, indent=2)
    print(f"{path}: without its character")
