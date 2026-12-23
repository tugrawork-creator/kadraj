#!/usr/bin/env python3
"""Checks the website in site/, or shows it on this computer the way Vercel does.

    python3 scripts/check_site.py                 addresses, headings, languages, links, pictures, structured data, sitemap, feeds
    python3 scripts/check_site.py --links         the same, and asks every address outside the site whether it still exists
    python3 scripts/check_site.py --serve 8767    http://127.0.0.1:8767 with the addresses of the real site (/en, /gizlilik, ...)

The files in site/ are what visitors get; scripts/build_site.py makes most of them. A page that is thin, that says the same
as another one or that no other page links to does not get into a search engine, so the checks fail on those as well.
"""
import collections
import concurrent.futures
import html.parser
import http.server
import json
import mimetypes
import pathlib
import re
import struct
import sys
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree

ROOT = pathlib.Path(__file__).resolve().parent.parent / "site"
SITE = "https://kadraj.space"
VOID = {"area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr", "path", "rect", "circle", "stop"}


def picture_size(file):
    """Width and height of a WebP, PNG or JPEG file, read from its header."""
    b = file.read_bytes()
    if b[8:12] == b"WEBP":
        if b[12:16] == b"VP8X":
            return 1 + int.from_bytes(b[24:27], "little"), 1 + int.from_bytes(b[27:30], "little")
        if b[12:16] == b"VP8L":
            n = int.from_bytes(b[21:25], "little")
            return 1 + (n & 0x3FFF), 1 + (n >> 14 & 0x3FFF)
        return tuple(n & 0x3FFF for n in struct.unpack("<HH", b[26:30]))
    if b[:4] == b"\x89PNG":
        return struct.unpack(">II", b[16:24])
    if b[:2] == b"\xff\xd8":
        i = 2
        while i < len(b):
            if b[i + 1] in (0xC0, 0xC1, 0xC2):
                height, width = struct.unpack(">HH", b[i + 5:i + 9])
                return width, height
            i += 2 + int.from_bytes(b[i + 2:i + 4], "big")
    return None


class Page(html.parser.HTMLParser):
    """One file: its elements with their texts, and everything that points somewhere."""

    def __init__(self, file):
        super().__init__(convert_charrefs=True)
        self.file = file
        path = file.relative_to(ROOT).with_suffix("").as_posix()
        self.address = "/" + re.sub(r"(^|/)index$", "", path)
        self.english = self.address == "/en" or self.address.startswith("/en/")  # /en-iyi-… would be a Turkish page
        self.elements = []  # [tag, attributes, text]
        self.open = []
        self.source = file.read_text(encoding="utf-8")
        self.feed(self.source)
        self.ids = [a["id"] for _, a, _ in self.elements if "id" in a]

    def handle_starttag(self, tag, attributes):
        element = [tag, dict(attributes), ""]
        self.elements.append(element)
        if tag not in VOID:
            self.open.append(element)

    def handle_startendtag(self, tag, attributes):
        self.elements.append([tag, dict(attributes), ""])

    def handle_endtag(self, tag):
        for i in range(len(self.open) - 1, -1, -1):
            if self.open[i][0] == tag:
                del self.open[i:]
                return

    def handle_data(self, data):
        for element in self.open:
            element[2] += data

    def all(self, tag, **wanted):
        return [(a, " ".join(t.split())) for g, a, t in self.elements if g == tag and all(a.get(k.replace("_", "-")) == v for k, v in wanted.items())]

    def meta(self, name, key="name"):
        return [a.get("content", "") for a, _ in self.all("meta") if a.get(key) == name]

    def link(self, rel):
        return [a for a, _ in self.all("link") if a.get("rel") == rel]

    @property
    def is_hidden(self):
        return "noindex" in " ".join(self.meta("robots"))

    def data(self):
        """All nodes of the structured data."""
        nodes = []
        for _, attributes, text in self.elements:
            if attributes.get("type") == "application/ld+json":
                nodes += json.loads(text)["@graph"]
        return nodes


class Checks:
    def __init__(self):
        self.pages = {p.address: p for p in (Page(f) for f in sorted(ROOT.rglob("*.html")))}
        self.problems = []
        self.outside = {}
        self.assets = set()

    def need(self, condition, page, text):
        if not condition:
            self.problems.append(f"{page.address if isinstance(page, Page) else page}: {text}")

    def run(self):
        for page in self.pages.values():
            self.head(page)
            self.body(page)
            self.structured(page)
        self.same()
        self.own()
        self.reached()
        self.sitemap()
        self.feeds()
        return self.problems

    def head(self, p):
        self.need(p.all("html")[0][0].get("lang") == ("en" if p.english else "tr"), p, "wrong lang")
        titles = [t for a, t in p.all("title")]
        self.need(len(titles) == 1 and 10 <= len(titles[0]) <= 66, p, f"title: {titles}")
        canonical = [a["href"] for a in p.link("canonical")]
        if p.is_hidden:
            self.need(not canonical, p, "a page that is not to be found has no canonical address")
            return
        self.need(canonical == [SITE + p.address], p, f"canonical: {canonical}")
        description = p.meta("description")
        self.need(len(description) == 1 and 70 <= len(description[0]) <= 165, p, f"description: {[len(d) for d in description]}")
        self.need(p.meta("og:url", "property") == canonical, p, "og:url is not the canonical address")
        for name in ("og:title", "og:description", "og:image", "og:image:alt", "og:locale", "og:type", "og:site_name"):
            self.need(len(p.meta(name, "property")) == 1 and p.meta(name, "property")[0], p, f"{name} is missing")
        languages = {a["hreflang"]: a["href"] for a in p.link("alternate") if "hreflang" in a}
        if languages:
            self.need(set(languages) == {"tr", "en", "x-default"}, p, f"hreflang: {sorted(languages)}")
            self.need(canonical[0] in languages.values(), p, "hreflang does not name this page")
            for address in languages.values():
                other = self.pages.get(address.removeprefix(SITE) or "/")
                back = {a["hreflang"]: a["href"] for a in other.link("alternate") if "hreflang" in a} if other else None
                self.need(back == languages, p, f"hreflang is not answered by {address}")

    def body(self, p):
        headings = [(int(g[1]), " ".join(t.split())) for g, _, t in p.elements if re.fullmatch("h[1-6]", g)]
        self.need([n for n, _ in headings].count(1) == (2 if p.is_hidden else 1), p, "needs one h1")
        self.need(all(t for _, t in headings), p, "empty heading")
        for (before, _), (level, text) in zip(headings, headings[1:]):
            self.need(level <= before + 1, p, f"h{level} follows h{before}: {text}")
        self.need(len(p.ids) == len(set(p.ids)), p, f"id used twice: {sorted(i for i in set(p.ids) if p.ids.count(i) > 1)}")
        self.need(len(p.all("main")) == 1 and len(p.all("footer")) == 1, p, "needs one main and one footer")
        for a, _ in p.all("img"):
            self.need("alt" in a and a.get("width") and a.get("height"), p, f"picture without alt, width or height: {a.get('src')}")
            file = ROOT / a.get("src", "").lstrip("/")
            real = picture_size(file) if file.suffix in (".webp", ".png", ".jpg") and file.is_file() and a.get("width") else None
            if real:  # the browser keeps this space free until the picture is there, and the page jumps if it is wrong
                self.need(abs(int(a["height"]) - int(a["width"]) * real[1] / real[0]) <= 1.5, p, f"picture is {real[0]} x {real[1]}, not {a['width']} x {a['height']}: {a['src']}")
        for a, _ in p.all("table"):
            self.need("<caption" in p.source and 'scope="col"' in p.source, p, "a table needs a caption and th with scope")
        for tag, a, text in p.elements:
            for key in ("src", "poster", "href"):
                if a.get(key) and tag != "base":
                    self.target(p, a[key], tag)
            for part in a.get("srcset", "").split(","):
                if part.strip():
                    self.target(p, part.split()[0], tag)
            if tag == "a":
                self.need(" ".join(text.split()) or a.get("aria-label"), p, f"link without text: {a.get('href')}")
        for address in p.meta("og:image", "property") + p.meta("twitter:image"):
            self.target(p, address, "meta")

    def target(self, p, address, tag):
        """Where a link leads, or which file a page needs."""
        if address.startswith(SITE):
            address = address.removeprefix(SITE) or "/"
        if re.match(r"https?:", address):
            if tag == "a":
                self.outside.setdefault(address.split("#")[0], p.address)
            return
        if address.startswith("/_vercel/"):
            return
        path, _, mark = address.partition("#")
        self.need(path == "" or path.startswith("/"), p, f"address is not absolute: {address}")
        page = p if path == "" else self.pages.get(path)
        if page:
            self.need(not mark or mark in page.ids, p, f"no such place: {address}")
        else:
            self.need((ROOT / path.lstrip("/")).is_file() and not path.endswith(".html"), p, f"leads nowhere: {address}")
            self.assets.add(path)

    def structured(self, p):
        try:
            nodes = p.data()
        except (ValueError, KeyError) as error:
            return self.need(False, p, f"structured data: {error}")
        kinds = [n["@type"] for n in nodes]
        for banned in ("FAQPage", "HowTo", "AggregateRating", "Review"):
            self.need(f'"{banned}"' not in p.source, p, f"{banned} in the structured data")
        self.need(p.is_hidden or "Person" in kinds, p, "the maker is missing in the structured data")
        for node in nodes:
            for key in ("image", "logo", "screenshot"):
                value = node.get(key, [])
                for address in [value] if isinstance(value, str) else value:
                    self.target(p, address, "meta")
            if node["@type"] in ("Article", "BlogPosting"):
                self.need(node["headline"] == p.all("h1")[0][1], p, "headline is not the h1")
                self.need(node["mainEntityOfPage"] == SITE + p.address, p, "mainEntityOfPage is another page")
                shown = {a.get("datetime") for a, _ in p.all("time")}
                self.need(node["dateModified"][:10] in shown, p, "the date of the last change is not on the page")

    def same(self):
        """The menu and the footer of all guides in one language, and the version on both home pages."""
        def part(page, start, end):
            text = page.source[page.source.index(start):page.source.index(end) + len(end)]
            return re.sub(r'href="[^"]*" hreflang="', 'href="" hreflang="', text.replace(' aria-current="page"', ""))

        for language in ("tr", "en"):
            guides = [p for p in self.pages.values() if not p.is_hidden and p.address not in ("/", "/en") and p.english == (language == "en")]
            for start, end in (("<nav", "</nav>"), ("<footer", "</footer>")):
                # The line about the owners of names is only where others are named
                texts = {re.sub(r'\n  <p class="small">[^·]*</p>(?=\n</footer>)', "", part(p, start, end)) for p in guides}
                self.need(len(texts) <= 1, f"guides ({language})", f"{start}> is not the same on all pages")
        versions = set()
        for address in ("/", "/en"):
            page = self.pages[address]
            versions |= {n["softwareVersion"] for n in page.data() if n["@type"] == "SoftwareApplication"}
            versions |= set(re.findall(r"Kadraj (\d+\.\d+\.\d+)", page.all("footer")[0][1]))
        self.need(len(versions) == 1, "version", f"differs between the footers and the structured data: {sorted(versions)}")

    def own(self):
        """Every page has a title, a heading and a text of its own, and enough of it."""
        pages = [p for p in self.pages.values() if not p.is_hidden]
        for what, read in (("title", lambda p: p.all("title")[0][1]), ("description", lambda p: p.meta("description")[0]), ("h1", lambda p: p.all("h1")[0][1])):
            for text, count in collections.Counter((read(p), p.english) for p in pages).items():
                self.need(count == 1, what, f"used {count} times: {text[0]}")
        for language in (False, True):
            runs = {}  # every run of five words of a page
            for p in pages:
                if p.english == language:
                    words = re.findall(r"\w+", p.all("main")[0][1].lower())
                    kinds = {n["@type"] for n in p.data()}
                    self.need(len(words) >= (450 if kinds & {"Article", "BlogPosting"} else 150), p, f"only {len(words)} words")
                    runs[p.address] = {" ".join(words[i:i + 5]) for i in range(len(words) - 4)}
            often = collections.Counter(run for own in runs.values() for run in own)
            runs = {address: {run for run in own if often[run] <= 3} for address, own in runs.items()}  # without the parts all pages share
            for one, own in runs.items():
                for other, text in runs.items():
                    if one < other and own and text:
                        same = len(own & text) / min(len(own), len(text))
                        self.need(same <= .2, one, f"{same:.0%} of its text is also on {other}")

    def reached(self):
        """From the home page of its language every page is three clicks away at most."""
        for home in ("/", "/en"):
            seen, now = {home}, [home]
            for _ in range(3):
                now = [a["href"].split("#")[0] for address in now for a, _ in self.pages[address].all("a") if a.get("href", "").startswith("/")]
                now = [address for address in dict.fromkeys(now) if address in self.pages and address not in seen]
                seen |= set(now)
            for p in self.pages.values():
                self.need(p.is_hidden or p.english != (home == "/en") or p.address in seen, p, f"cannot be reached from {home}")

    def feeds(self):
        name = "{http://www.w3.org/2005/Atom}"
        for file in (ROOT / "feed.xml", ROOT / "en" / "feed.xml"):
            feed = xml.etree.ElementTree.parse(file).getroot()
            entries = [entry.find(name + "link").get("href").removeprefix(SITE) for entry in feed.findall(name + "entry")]
            articles = {p.address for p in self.pages.values() if not p.is_hidden and p.english == (file.parent.name == "en")
                        and {n["@type"] for n in p.data()} & {"Article", "BlogPosting"}}
            self.need(set(entries) == articles and len(entries) == len(articles), file.relative_to(ROOT).as_posix(), f"differs: {sorted(set(entries) ^ articles)}")

    def sitemap(self):
        text = (ROOT / "sitemap.xml").read_text(encoding="utf-8")
        listed = dict(re.findall(r"<url><loc>([^<]+)</loc><lastmod>([^<]+)</lastmod></url>", text))
        wanted = {SITE + p.address for p in self.pages.values() if not p.is_hidden}
        self.need(set(listed) == wanted, "sitemap.xml", f"differs: {sorted(set(listed) ^ wanted)}")
        for address, time in listed.items():
            self.need(re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d[+-]\d\d:\d\d", time), "sitemap.xml", f"time of {address}: {time}")

    def ask(self):
        """Whether the pages of others are still there. Some refuse programs (403, 429): look at those by hand."""
        def state(address):
            request = urllib.request.Request(address, headers={"User-Agent": "Mozilla/5.0 (link check)", "Accept-Language": "en,tr"})
            try:
                with urllib.request.urlopen(request, timeout=25) as answer:
                    return answer.status
            except urllib.error.HTTPError as error:
                return error.code
            except (urllib.error.URLError, OSError) as error:
                return str(error)

        with concurrent.futures.ThreadPoolExecutor(8) as pool:
            for address, answer in zip(self.outside, pool.map(state, self.outside)):
                if answer != 200:
                    print(f"  {answer}  {address}  (on {self.outside[address]})")


class Handler(http.server.BaseHTTPRequestHandler):
    """Vercel with "cleanUrls", without a slash at the end, and with 404.html."""

    def do_GET(self):
        path, _, query = self.path.partition("?")
        path = urllib.parse.unquote(path)
        clean = re.sub(r"(/index)?\.html$", "", path).rstrip("/") or "/"
        if clean != path:
            self.send_response(308)
            self.send_header("Location", clean + (f"?{query}" if query else ""))
            self.send_header("Content-Length", "0")
            return self.end_headers()
        name = path.lstrip("/")
        for file in (ROOT / name, ROOT / f"{name}.html", ROOT / name / "index.html"):
            if file.is_file() and ROOT in file.resolve().parents:
                return self.answer(200, file)
        self.answer(404, ROOT / "404.html")

    do_HEAD = do_GET

    def answer(self, status, file):
        data = file.read_bytes()
        size = len(data)
        wanted = re.match(r"bytes=(\d+)-(\d*)$", self.headers.get("Range", ""))
        if wanted and status == 200 and int(wanted[1]) < size:
            first, last = int(wanted[1]), min(int(wanted[2] or size - 1), size - 1)
            data, status = data[first:last + 1], 206
        self.send_response(status)
        if status == 206:
            self.send_header("Content-Range", f"bytes {first}-{last}/{size}")
        kind = mimetypes.guess_type(file.name)[0] or "application/octet-stream"
        kind = {".js": "text/javascript", ".webp": "image/webp"}.get(file.suffix, kind)
        self.send_header("Content-Type", kind + ("; charset=utf-8" if kind.startswith("text/") else ""))
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        if self.command == "GET":
            try:
                self.wfile.write(data)
            except ConnectionError:
                pass  # the browser has seen enough of a video

    def log_message(self, *arguments):
        pass


def main():
    if "--serve" in sys.argv:
        port = int(sys.argv[sys.argv.index("--serve") + 1])
        print(f"http://127.0.0.1:{port}")
        http.server.ThreadingHTTPServer(("127.0.0.1", port), Handler).serve_forever()
    checks = Checks()
    problems = checks.run()
    for problem in problems:
        print("PROBLEM", problem)
    unused = [f.relative_to(ROOT).as_posix() for f in sorted((ROOT / "assets").rglob("*.*")) if "/" + f.relative_to(ROOT).as_posix() not in checks.assets]
    if unused:
        print("Not used by any page:", ", ".join(unused))
    if "--links" in sys.argv:
        print(f"{len(checks.outside)} addresses outside the site; not answered with 200:")
        checks.ask()
    print(f"{len(checks.pages)} pages, {len(problems)} problems")
    sys.exit(1 if problems else 0)


if __name__ == "__main__":
    main()
