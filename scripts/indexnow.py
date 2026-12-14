#!/usr/bin/env python3
"""Tells Bing, Yandex and the other search engines of https://www.indexnow.org which pages are new or have changed.

    python3 scripts/indexnow.py 2026-12-14          the pages that changed on this day or later
    python3 scripts/indexnow.py 2026-12-14 --try    only shows them

To be run once the pages are online. Google does not take part: there it is the sitemap in Search Console. The key is the
name and the content of the text file next to robots.txt; it shows the search engines that the sender owns the site.
"""
import json
import pathlib
import re
import sys
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent / "site"
HOST = "kadraj.space"


def main():
    if len(sys.argv) < 2 or not re.fullmatch(r"\d{4}-\d\d-\d\d", sys.argv[1]):
        sys.exit(__doc__)
    key = next(f.stem for f in ROOT.glob("*.txt") if re.fullmatch(r"[0-9a-f]{32}", f.stem))
    listed = re.findall(r"<loc>([^<]+)</loc><lastmod>([^<]+)</lastmod>", (ROOT / "sitemap.xml").read_text(encoding="utf-8"))
    addresses = [address for address, time in listed if time[:10] >= sys.argv[1]]
    print("\n".join(addresses) or "Nothing has changed since then.")
    if not addresses or "--try" in sys.argv:
        return
    data = json.dumps({"host": HOST, "key": key, "keyLocation": f"https://{HOST}/{key}.txt", "urlList": addresses}).encode()
    request = urllib.request.Request("https://api.indexnow.org/indexnow", data, {"Content-Type": "application/json; charset=utf-8"})
    try:
        with urllib.request.urlopen(request, timeout=30) as answer:
            print(f"{answer.status}: {len(addresses)} addresses sent")  # 202: taken, the key is looked up later
    except urllib.error.HTTPError as error:
        sys.exit(f"{error.code}: {error.read().decode(errors='replace')[:300]}")


if __name__ == "__main__":
    main()
