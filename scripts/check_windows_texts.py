#!/usr/bin/env python3
"""Compares the texts in the sources of Kadraj for Windows with their English translations.

    scripts/check_windows_texts.py

The table of the Mac (Resources/en.lproj) counts too; windows/res/en.strings holds what only exists on Windows, with
"one|other" where the words depend on a number. Fails if a text has no translation, if one of the Windows table is not
used any more or is in the table of the Mac as well, or if its placeholders differ.
"""
import pathlib
import plistlib
import re
import sys

ENTRY = re.compile(r'^\s*"((?:[^"\\]|\\.)*)"\s*=\s*"((?:[^"\\]|\\.)*)"\s*;', re.M)
PLACEHOLDER = re.compile(r"%(?:\d\$)?(?:@|lld|lf|d)")
LITERAL = re.compile(r'"((?:[^"\\]|\\.)*)"')
CALL = re.compile(r"\bText\.(Get|Format)\(")
# Names in tables, translated where they are read
TABLES = [re.compile(r'\bAdd\("((?:[^"\\]|\\.)*)", GradientCategory\.'), re.compile(r'\bAdd\(all, "((?:[^"\\]|\\.)*)"')]
COMMENT = re.compile(r"^\s*//.*$|(?<=[;{}(,]) *//.*$", re.M)
TURKISH = re.compile("[çğıöşüÇĞİÖŞÜ]")
TOOLS = re.compile(r"(Test|Tools|Check|Flow|PaintedSources|FakeMinds|Watchdog)\.cs$")
# Words of languages that rules are about, not texts of the program
WORDS = {"CueMaker.cs", "Fillers.cs", "PrivateText.cs", "WordHabits.cs"}
# The same in every language, or only letters
NAMES = {"Tuğra Avcı", "ıİşŞğĞçÇöÖüÜâÂîÎûÛ", "ĞğİıŞşÇçÖöÜü", "ĞİÖŞÇÂbğşçgjpqy", "fijltı", "Kayıt bitince video kendiliğinden hazır oluyor"}


def unescape(text):
    return re.sub(r"\\(.)", lambda m: {"n": "\n", "t": "\t"}.get(m[1], m[1]), text)


def first_argument(code, start):
    """What stands between this position and the comma or bracket that ends the argument."""
    depth, i = 0, start
    while i < len(code):
        literal = LITERAL.match(code, i)
        if literal:
            i = literal.end()
            continue
        if code[i] in "([{":
            depth += 1
        elif code[i] in ")]}":
            if depth == 0:
                break
            depth -= 1
        elif code[i] == "," and depth == 0:
            break
        i += 1
    return code[start:i]


def table_of(path):
    return {unescape(k): unescape(v) for k, v in ENTRY.findall(path.read_text(encoding="utf-8"))}


def main():
    root = pathlib.Path(__file__).resolve().parent.parent
    mac = table_of(root / "Resources/en.lproj/Localizable.strings")
    plurals = plistlib.loads((root / "Resources/en.lproj/Localizable.stringsdict").read_bytes())
    windows = table_of(root / "windows/res/en.strings")

    used, loose = {}, []
    for file in sorted((root / "windows/src").rglob("*.cs")):
        if TOOLS.search(file.name):
            continue
        code = file.read_text(encoding="utf-8")
        found = [m[1] for t in TABLES for m in t.finditer(code)]
        for call in CALL.finditer(code):
            found += LITERAL.findall(first_argument(code, call.end()))
        for text in found:
            used.setdefault(unescape(text), file.name)
        if file.name not in WORDS:
            loose += [(unescape(text), file.name) for text in LITERAL.findall(COMMENT.sub("", code)) if TURKISH.search(text)]

    known = mac.keys() | plurals.keys() | windows.keys()
    problems = [f"no translation ({used[key]}): {key}" for key in used if key not in known]
    problems += [f"not meant to be translated? ({name}): {text}" for text, name in loose if text not in used and text not in NAMES]
    problems += [f"not used any more: {key}" for key in windows if key not in used]
    problems += [f"the Mac has it too: {key}" for key in windows if key in mac or key in plurals]
    for key, value in windows.items():
        for form in value.split("|"):
            if sorted(PLACEHOLDER.findall(key)) != sorted(re.sub(r"\d\$", "", p) for p in PLACEHOLDER.findall(form)):
                problems.append(f"other placeholders: {key} = {form}")
    sys.stdout.reconfigure(encoding="utf-8")
    print("\n".join(problems) or f"All {len(used)} texts are translated.")
    sys.exit(1 if problems else 0)


main()
