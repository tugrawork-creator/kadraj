#!/usr/bin/env python3
"""Makes the pages of kadraj.space from the texts in site-src/pages.

    python3 scripts/build_site.py            writes guides, posts and other pages, the lists, the feeds and sitemap.xml into site/
    python3 scripts/build_site.py --check    writes nothing and fails if something in site/ is not what the texts say
    python3 scripts/build_site.py --drafts   also makes the pages with "draft": true, to look at them; do not commit the result

Vercel serves site/ as it is, so whoever changes a text runs this and commits both. How to write a page: site-src/README.md.
The two home pages are written by hand. Only their menu, guide cards, the card about the maker, the end of the page and the
version come from here.
"""
import html
import json
import pathlib
import plistlib
import re
import struct
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
PAGES = ROOT / "site-src" / "pages"
OUT = ROOT / "site"

SITE = "https://kadraj.space"
REPO = "https://github.com/tugrawork-creator/kadraj"
DOWNLOAD = REPO + "/releases/latest/download/"
STORE = "https://apps.microsoft.com/detail/9PM8FCLDHMRZ"  # Kadraj's page there
INSTALLER = "https://get.microsoft.com/installer/download/9PM8FCLDHMRZ"  # the buttons for Windows: Microsoft's small program that installs Kadraj from the Store, and opens its page there if it can't
NAME = "Tuğra Avcı"
LINKEDIN = "https://www.linkedin.com/in/tugravci/"
X = "https://x.com/growthtugra"
OWN = "https://tugravci.com"
CLOCK = "T09:00:00+03:00"  # pages carry a day, search engines want a time
RELEASED = "2026-12-28"  # the day on which the pages got the version in Info.plist: the home and product pages
HOMES = "2026-12-28"  # the day on which the two home pages, written by hand, changed last

MONTHS = {
    "tr": "Ocak Şubat Mart Nisan Mayıs Haziran Temmuz Ağustos Eylül Ekim Kasım Aralık".split(),
    "en": "January February March April May June July August September October November December".split(),
}

T = {
    "tr": {
        "home": "/", "blog": "/blog", "maker": "/tugra-avci", "privacy": "/gizlilik", "windows": "/windows", "mac": "/mac", "feed": "/feed.xml",
        "features": "/ozellikler", "claude": "/claude-ile-video-duzenleme", "gamers": "/oyuncular", "streamers": "/yayincilar", "install": "kurulum",
        "menu": "Ana menü", "open": "Menüyü aç, kapat", "product": "Ürün", "by_claude": "Claude ile kurgu", "for_gamers": "Oyuncular", "resources": "Rehberler",
        "panel": (("/ozellikler#kayit", "kayit", "Kayıt", "Ekran, kamera, mikrofon, sistem sesi"), ("/claude-ile-video-duzenleme", "claude", "Claude ile kurgu", "Yaz, kendi Claude'un kurgulasın"),
                  ("/oyuncular", "oyun", "Oyun klipleri", "Kısayola bas, son saniyeler klip olsun"), ("/yayincilar", "yayin", "Canlı yayın", "Ne görüneceğini sen seç"),
                  ("/ozellikler#dikey", "dikey", "Dikey video", "Shorts, Reels ve TikTok için"),
                  ("/windows", "window", "Windows için Kadraj", "Windows 10 ve 11, Microsoft Store'dan"), ("/mac", "laptop", "Mac için Kadraj", "Apple çipli Mac'ler, 3,7 MB")),
        "all_features": "Bütün özellikler", "compare": "Karşılaştır", "play": "Canlandırmayı oynat", "pause": "Canlandırmayı duraklat",
        "end": "Kaydet. Düzenle. Paylaş.", "home_end": "Sen oyna, Kadraj&nbsp;çeksin.", "free_win": "Windows için ücretsiz indir", "free_mac": "Mac için ücretsiz indir",
        "other": ("English", "en"), "download": "İndir", "locale": "tr_TR",
        "what": "Kadraj (kadraj.space), Mac ve Windows için ücretsiz ve açık kaynaklı bir ekran kaydı programıdır.",
        "made": 'Kadraj\'ı <a href="/tugra-avci">Tuğra Avcı</a> geliştiriyor ({links}).',
        "by": "Kadraj'ı yapan", "portrait": "Tuğra Avcı, Kadraj'ın kamera balonunda", "more_about": "Hakkında",
        "about": "Growth lideri ve topluluk kurucusu. SaaS ve yapay zekâ ekosisteminin gelişmesine odaklanıyor, Kadraj'ı da açık kaynak olarak geliştiriyor.",
        "job": "Growth lideri", "guides": "Rehberler", "links": "Bağlantılar", "all": "Tüm yazılar", "for_windows": "Windows için Kadraj", "for_mac": "Mac için Kadraj",
        "releases": "Sürümler", "issues": "Sorun bildir", "privacy_name": "Gizlilik", "licence": "MIT lisansı", "counts": "Bu site, ziyaretleri çerezsiz sayar",
        "owners": "Ürün adları ve markalar sahiplerine aittir. Kadraj bağımsız bir projedir; Apple, Microsoft, Google, Anthropic, OBS Project ya da burada adı geçen başka bir şirket veya projeyle bağlantısı yoktur, onların onayını taşımaz.",
        "byline": '<a href="/tugra-avci"><b>Tuğra Avcı</b></a>, Kadraj\'ın geliştiricisi',
        "note": "Kadraj ücretsiz ve açık kaynaklıdır; bu sayfadaki diğer yollar da işini görür.", "checked": "Son kontrol",
        "toc": "Bu sayfada", "read": "Oku ›", "next": "Bunlar da var", "sources": "kaynaklar",
        "all_text": "Boyut hesabı, otomatik zoom, Game Bar ve diğerleri", "for_gamers_long": "Oyuncular için Kadraj", "for_streamers_long": "Yayıncılar için Kadraj", "get": "Kadraj'ı dene.", "get_text": "Ücretsiz ve açık kaynak. Kayıt için hesap gerekmez; filigran ve süre sınırı yok.",
        "get_mac": "Mac için indir", "get_win": "Windows için indir", "mac_needs": "Apple çipli Mac, macOS 26 ve üstü, 3,7 MB", "win_needs": "Microsoft Store'dan, Windows 10 ve 11", "as_file": "Dosya olarak indir (1,6 MB)",
        "warning": "İlk açılışta sistem uyarı verir, böyle açılır", "code": "Kaynak kodu", "for_others": {"windows": "Mac'in&nbsp;mi&nbsp;var?", "mac": "Windows&nbsp;mu&nbsp;kullanıyorsun?"}, "feed_title": "Kadraj blogu",
        "lost": ("Böyle bir sayfa yok.", "Adres değişmiş ya da yanlış yazılmış olabilir. Buradan devam et:", "Ana sayfa"),
    },
    "en": {
        "home": "/en", "blog": "/en/blog", "maker": "/en/tugra-avci", "privacy": "/en/privacy", "windows": "/en/windows", "mac": "/en/mac", "feed": "/en/feed.xml",
        "features": "/en/features", "claude": "/en/edit-videos-with-claude", "gamers": "/en/gamers", "streamers": "/en/streamers", "install": "install",
        "menu": "Main menu", "open": "Open or close the menu", "product": "Product", "by_claude": "Edit with Claude", "for_gamers": "For gamers", "resources": "Guides",
        "panel": (("/en/features#record", "kayit", "Record", "Screen, camera, microphone, system sound"), ("/en/edit-videos-with-claude", "claude", "Edit with Claude", "Say what you want, your Claude edits"),
                  ("/en/gamers", "oyun", "Game clips", "Press a shortcut, keep the last seconds"), ("/en/streamers", "yayin", "Live streaming", "You choose what viewers see"),
                  ("/en/features#vertical", "dikey", "Vertical video", "For Shorts, Reels and TikTok"),
                  ("/en/windows", "window", "Kadraj for Windows", "Windows 10 and 11, from the Microsoft Store"), ("/en/mac", "laptop", "Kadraj for Mac", "Apple silicon Macs, 3.7 MB")),
        "all_features": "All features", "compare": "Compare", "play": "Play the animation", "pause": "Pause the animation",
        "end": "Record. Edit. Share.", "home_end": "You play. Kadraj&nbsp;films&nbsp;it.", "free_win": "Free download for Windows", "free_mac": "Free download for Mac",
        "other": ("Türkçe", "tr"), "download": "Download", "locale": "en_US",
        "what": "Kadraj (kadraj.space) is a free, open-source screen recorder with a built-in editor for Mac and Windows.",
        "made": 'Made by <a href="/en/tugra-avci">Tuğra Avcı</a> ({links}).',
        "by": "Made by", "portrait": "Tuğra Avcı in Kadraj’s camera bubble", "more_about": "About",
        "about": "Growth leader and community founder, working to help the SaaS and AI ecosystem grow. Kadraj is Tuğra’s open-source project.",
        "job": "Growth leader", "guides": "Guides", "links": "Links", "all": "All posts", "for_windows": "Kadraj for Windows", "for_mac": "Kadraj for Mac",
        "releases": "Releases", "issues": "Report an issue", "privacy_name": "Privacy", "licence": "MIT license", "counts": "This site counts visits without cookies",
        "owners": "Product names and trademarks belong to their owners. Kadraj is an independent project, not affiliated with or endorsed by Apple, Microsoft, Google, Anthropic, the OBS Project or any other company or project named here.",
        "byline": 'By <a href="/en/tugra-avci"><b>Tuğra Avcı</b></a>, the developer of Kadraj',
        "note": "Kadraj is free and open source; the other ways on this page get the job done, too.", "checked": "Last checked",
        "toc": "On this page", "read": "Read ›", "next": "Read next", "sources": "sources",
        "all_text": "File sizes, automatic zoom, checksums and more", "for_gamers_long": "Kadraj for gamers", "for_streamers_long": "Kadraj for streamers", "get": "Try Kadraj.", "get_text": "Free and open source. No account needed to record, no watermark, no time limit.",
        "get_mac": "Download for Mac", "get_win": "Download for Windows", "mac_needs": "Apple silicon, macOS 26 or later, 3.7 MB", "win_needs": "From the Microsoft Store, Windows 10 and 11", "as_file": "Download as a file (1.6 MB)",
        "warning": "Your system shows a warning the first time you open Kadraj. Here’s what to do", "code": "Source code", "for_others": {"windows": "On&nbsp;a&nbsp;Mac?", "mac": "On&nbsp;Windows?"}, "feed_title": "Kadraj blog",
        "lost": ("There’s no such page.", "The address may have changed or been mistyped. Go on from here:", "Home page"),
    },
}


# ---------- The texts ----------

def plain(text):
    return " ".join(html.unescape(re.sub(r"<[^>]+>", "", text)).split())


def quoted(text):
    return html.escape(text, quote=True).replace("&#x27;", "'")


def day(lang, date):
    year, month, number = date.split("-")
    month = MONTHS[lang][int(month) - 1]
    return f"{int(number)} {month} {year}" if lang == "tr" else f"{month} {int(number)}, {year}"


class Page:
    """A file in site-src/pages: what is known about the page as JSON in a comment, then its text."""

    def __init__(self, file):
        self.path = "/" + file.relative_to(PAGES).with_suffix("").as_posix()
        self.lang = "en" if self.path.startswith("/en/") else "tr"
        text = file.read_text(encoding="utf-8").strip()
        known = re.match(r"<!--\s*(\{.*?\})\s*-->", text, re.S)
        for key, value in json.loads(known[1]).items():
            setattr(self, key, value)
        self.body = text[known.end():].strip()
        self.twin = getattr(self, "twin", None)
        self.changed = getattr(self, "changed", self.date)
        assert self.changed >= self.date, f"{self.path}: changed before it was published"

    @property
    def address(self):
        return SITE + self.path

    @property
    def picture(self):
        """The social picture: scripts/og_pictures.py makes one for every guide and post."""
        own = f"/assets/og/{self.path.strip('/').replace('/', '-')}.jpg"
        return own if (OUT / own[1:]).exists() else f"/assets/og-kadraj-{self.lang}.jpg"


def load():
    pages = [Page(f) for f in sorted(PAGES.rglob("*.html"))]
    pages = [p for p in pages if not getattr(p, "draft", False) or "--drafts" in sys.argv]
    for page in pages:
        if page.kind in ("hub", "profile"):  # they list the guides and posts of their language
            page.changed = max([page.changed] + [p.date for p in pages if p.lang == page.lang and p.kind in ("guide", "post")])
        if page.kind == "product":  # they name the version
            page.changed = max(page.changed, RELEASED)
    return sorted(pages, key=lambda p: (getattr(p, "order", 99), [-int(n) for n in p.date.split("-")], p.path))


def version():
    with open(ROOT / "Resources" / "Info.plist", "rb") as file:
        return plistlib.load(file)["CFBundleShortVersionString"]


# ---------- What all pages share ----------

ICONS = {
    "window": '<path d="M3.5 5h17v14h-17zM3.5 9.2h17M6.2 7.1h.1M8.7 7.1h.1"/>',
    "laptop": '<path d="M5.5 5.5h13v9.5h-13zM2.8 18.5h18.4"/>',
    "kayit": '<circle cx="12" cy="12" r="8.4"/><circle cx="12" cy="12" r="3.4" fill="currentColor"/>',
    "claude": '<path d="M5 6.5h14M5 11.5h9M5 16.5h6"/><path d="m18 12.5.9 2.6 2.6.9-2.6.9-.9 2.6-.9-2.6-2.6-.9 2.6-.9z"/>',
    "oyun": '<path d="M7.6 7.5h8.8a4.6 4.6 0 0 1 4.6 4.9l-.3 3a2.6 2.6 0 0 1-4.7 1.2l-1-1.4H9l-1 1.4a2.6 2.6 0 0 1-4.7-1.2l-.3-3a4.6 4.6 0 0 1 4.6-4.9zM8.3 10v3M6.8 11.5h3M15.4 10.6h.1M17.2 12.6h.1"/>',
    "yayin": '<circle cx="12" cy="10" r="2.2" fill="currentColor"/><path d="M12 12.5V21M8.3 13.8a5.3 5.3 0 0 1 0-7.6M15.7 13.8a5.3 5.3 0 0 0 0-7.6M5.4 16.6a9.4 9.4 0 0 1 0-13.2M18.6 16.6a9.4 9.4 0 0 0 0-13.2"/>',
    "dikey": '<rect x="7" y="3" width="10" height="18" rx="2.4"/><path d="M7 11h10M12 6.9h.1"/>',
}


def compare(page):
    """A page that sets Kadraj beside other programs: its own column in the footer, kept out of the guides."""
    return getattr(page, "group", None) == "compare"


def menu(lang, path, other, pages):
    t = T[lang]
    here = lambda address: ' aria-current="page"' if address == path else ""
    picture = lambda name: f'<i><svg viewBox="0 0 24 24" aria-hidden="true">{ICONS[name]}</svg></i>' if name in ICONS else f'<img src="{SET}{name}-small.webp" width="54" height="54" loading="lazy" alt="">'
    panel = "".join(f'      <a href="{a}"{here(a)}>{picture(p)}<b>{name}</b><span>{text}</span></a>\n' for a, p, name, text in t["panel"])
    texts = [p for p in pages if p.lang == lang and p.kind == "guide" and not compare(p)][:4] + [p for p in pages if p.lang == lang and compare(p)][:1]
    guides = "".join(f'      <a href="{p.path}"{here(p.path)}><b>{p.crumb}</b><span>{p.card}</span></a>\n' for p in texts)
    return f'''<nav aria-label="{t["menu"]}"><div class="bar">
  <a class="brand" href="{"#top" if path == t["home"] else t["home"]}"><img src="/assets/icon-48.webp" width="30" height="30" alt="">Kadraj</a>
  <div class="links" id="links">
    <details class="drop"><summary>{t["product"]}</summary><div class="panel">
{panel}      <a class="row" href="{t["features"]}"{here(t["features"])}><b>{t["all_features"]}</b></a>
    </div></details>
    <a class="link" href="{t["claude"]}"{here(t["claude"])}>{t["by_claude"]}</a>
    <a class="link" href="{t["gamers"]}"{here(t["gamers"])}>{t["for_gamers"]}</a>
    <details class="drop"><summary>{t["resources"]}</summary><div class="panel texts">
{guides}      <a href="{t["blog"]}"{here(t["blog"])}><b>{t["all"]}</b><span>{t["all_text"]}</span></a>
    </div></details>
    <a class="link lang" href="{other}" hreflang="{t["other"][1]}" lang="{t["other"][1]}">{t["other"][0]}</a>
  </div>
  <a class="btn get" id="get" href="{"" if path == t["home"] else t["home"]}#{t["install"]}">{t["download"]}</a>
  <button class="burger" type="button" aria-label="{t["open"]}" aria-expanded="false" aria-controls="links"><span></span></button>
</div></nav>'''


def maker(lang, size):
    t = T[lang]
    return f'''<div class="maker">
    <div>
      <p class="kicker">{t["by"]}</p>
      <h2>{NAME}</h2>
      <p>{t["about"]}</p>
      <div class="cta"><a class="btn small" rel="me" href="{LINKEDIN}">LinkedIn</a><a class="btn soft small" rel="me" href="{X}">X: @growthtugra</a><a class="btn soft small" href="{t["maker"]}">{t["more_about"]}</a></div>
    </div>
    <img class="bubble" src="/assets/tugra-avci.webp" width="{size}" height="{size}" loading="lazy" alt="{t["portrait"]}">
  </div>'''


def buttons(lang):
    t = T[lang]
    return f'''<div class="cta">
      <a class="btn get win" href="{INSTALLER}">{t["get_win"]}</a>
      <a class="btn get mac" href="{DOWNLOAD}Kadraj-macos-arm64.zip" download>{t["get_mac"]}</a>
    </div>'''


def as_file(lang):
    return f'<a href="{DOWNLOAD}Kadraj-windows-x64.zip" download>{T[lang]["as_file"]}</a>'


def needs(lang):
    t = T[lang]
    return f'<p class="meta"><span class="only-mac">{t["mac_needs"]} · <a href="{t["home"]}#{t["install"]}">{t["warning"]}</a></span> <span class="only-win">{t["win_needs"]} · {as_file(lang)}</span></p>'


def footer(lang, path, other, pages):
    t = T[lang]
    rows = lambda links: "".join(f'      <li><a href="{a}">{n}</a></li>\n' for a, n in links)
    product = rows([(t["features"], t["all_features"]), (t["claude"], t["by_claude"]), (t["gamers"], t["for_gamers_long"]), (t["streamers"], t["for_streamers_long"]), (t["windows"], t["for_windows"]), (t["mac"], t["for_mac"])])
    guides = rows((p.path, p.crumb) for p in pages if p.lang == lang and p.kind == "guide" and not compare(p))
    others = rows((p.path, p.crumb) for p in pages if p.lang == lang and compare(p))
    links = rows([(t["blog"], "Blog"), (REPO, "GitHub"), (REPO + "/releases", t["releases"]), (REPO + "/issues", t["issues"]), (t["privacy"], t["privacy_name"])])
    ways = f'<a rel="me" href="{LINKEDIN}">LinkedIn</a>, <a rel="me" href="{X}">X</a>'
    number = f"Kadraj {version()}" if path == t["home"] else "Kadraj"
    return f'''<footer class="wrap">
  <div>
    <a class="brand" href="{t["home"]}"><img src="/assets/icon-48.webp" width="30" height="30" loading="lazy" alt="">Kadraj</a>
    <p>{t["what"]}</p>
    <p>{t["made"].format(links=ways)}</p>
  </div>
  <div>
    <b>{t["product"]}</b>
    <ul>
{product}    </ul>
  </div>
  <div>
    <b>{t["compare"]}</b>
    <ul>
{others}    </ul>
  </div>
  <div>
    <b>{t["guides"]}</b>
    <ul>
{guides}    </ul>
  </div>
  <div>
    <b>{t["links"]}</b>
    <ul>
{links}      <li><a href="{other}" hreflang="{t["other"][1]}" lang="{t["other"][1]}">{t["other"][0]}</a></li>
    </ul>
  </div>
  <p class="small">{number} · {t["licence"]} · <a href="{t["privacy"]}">{t["counts"]}</a></p>
  <p class="small">{t["owners"]}</p>
</footer>'''


ARROW_DOWN = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M6.8 10.4 12 15.6l5.2-5.2M5 20h14"/></svg>'


def end(lang, path, other, pages, final=True):
    """The footer in the morning land; before it, on pages without a download at their end, the two buttons.
    On the home pages the morning comes earlier, with the download."""
    t = T[lang]
    if path == t["home"]:
        return f'''<div class="pit">
  <div class="final wrap">
    <p class="say">{t["home_end"]}</p>
    <div class="cta">
      <a class="btn get win wide" href="{INSTALLER}">{ARROW_DOWN}{t["free_win"]}</a>
      <a class="btn get mac wide" href="{DOWNLOAD}Kadraj-macos-arm64.zip" download>{ARROW_DOWN}{t["free_mac"]}</a>
    </div>
  </div>
{footer(lang, path, other, pages)}
</div>'''
    last = f'''  <div class="final wrap">
    <p class="say">{t["end"]}</p>
    {buttons(lang)}
  </div>
''' if final else ""
    return f'''<div class="morning{"" if final else " low"}">
{last}{footer(lang, path, other, pages)}
</div>'''


def cover(page, answer, lower):
    """The top of a page: what it is about, the download and one of Kadraj's windows ("window", with -en in English if there is one)."""
    name = page.window + ("-en" if page.lang == "en" and (OUT / "assets" / f"{page.window}-en.webp").exists() else "")
    width, height = size(f"/assets/{name}.webp")
    return f'''<header class="cover">
  <div class="wrap">
    <div class="words">
      <p class="crumbs"><a href="{T[page.lang]["home"]}">Kadraj</a></p>
      <h1>{page.h1}</h1>
      {answer}
      {lower}
    </div>
    <figure class="window"><img src="/assets/{name}.webp" width="{width}" height="{height}" fetchpriority="high" alt="{quoted(page.alt)}"></figure>
  </div>
</header>'''


def card(page, extra=""):
    """A link to a page with its first sentence."""
    return f'<a class="tile guide{extra}" href="{page.path}"><div><h3>{page.crumb}</h3><p>{page.card}</p></div><span class="go">{T[page.lang]["read"]}</span></a>'


def get(lang):
    t = T[lang]
    return f'''<div class="get-it">
    <h2>{t["get"]}</h2>
    <p>{t["get_text"]}</p>
    {buttons(lang)}
    {needs(lang)}
  </div>'''


def download(page):
    """The button of a page about one system."""
    t, mac = T[page.lang], page.system == "mac"
    button = f'href="{DOWNLOAD}Kadraj-macos-arm64.zip" download>{t["get_mac"]}' if mac else f'href="{INSTALLER}">{t["get_win"]}'
    needs = t["mac_needs"] if mac else f'{t["win_needs"]} · {as_file(page.lang)}'
    return f'''<div class="cta"><a class="btn get" {button}</a><a class="btn soft" href="{REPO}">{t["code"]}</a></div>
      <p class="meta">Kadraj {version()} · {needs} · <a href="{t["windows" if mac else "mac"]}">{t["for_others"][page.system]}</a></p>'''


# ---------- Structured data: only what can also be read on the page ----------

def person(lang):
    return {"@type": "Person", "@id": f"{SITE}/#tugra-avci", "name": NAME, "url": SITE + T[lang]["maker"], "jobTitle": T[lang]["job"],
            "image": f"{SITE}/assets/tugra-avci.webp", "sameAs": [LINKEDIN, X, OWN, "https://github.com/tugrawork-creator"]}


def organization():
    return {"@type": "Organization", "@id": f"{SITE}/#org", "name": "Kadraj", "url": f"{SITE}/", "logo": f"{SITE}/assets/icon.png",
            "founder": {"@id": f"{SITE}/#tugra-avci"}, "sameAs": [REPO]}


def website():
    return {"@type": "WebSite", "@id": f"{SITE}/#site", "url": f"{SITE}/", "name": "Kadraj", "alternateName": ["Kadraj Ekran Kaydı", "kadraj.space"],
            "inLanguage": ["tr", "en"], "publisher": {"@id": f"{SITE}/#org"}}


def graph(page):
    t = T[page.lang]
    crumbs = [("Kadraj", t["home"])]
    if page.kind in ("guide", "post"):
        crumbs.append(("Blog", t["blog"]))
    crumbs.append((page.crumb, page.path))
    nodes = [{"@type": "BreadcrumbList", "itemListElement": [
        {"@type": "ListItem", "position": i + 1, "name": n, "item": SITE + a} for i, (n, a) in enumerate(crumbs)]}, website(), person(page.lang), organization()]
    about = {"url": page.address, "inLanguage": page.lang, "description": page.description, "isPartOf": {"@id": f"{SITE}/#site"}, "publisher": {"@id": f"{SITE}/#org"}}
    if page.kind in ("guide", "post"):
        pictures = [SITE + page.picture] + [SITE + a for a in re.findall(r'<img [^>]*src="([^"]+)"', page.body)]
        return [{"@type": "Article" if page.kind == "guide" else "BlogPosting", "@id": page.address + "#article", "headline": plain(page.h1), **about,
                 "mainEntityOfPage": page.address, "image": pictures, "datePublished": page.date + CLOCK, "dateModified": page.changed + CLOCK,
                 "author": {"@id": f"{SITE}/#tugra-avci"}}] + nodes
    if page.kind == "profile":
        return [{"@type": "ProfilePage", "@id": page.address, "name": page.title, **about, "dateCreated": page.date + CLOCK, "dateModified": page.changed + CLOCK,
                 "mainEntity": {"@id": f"{SITE}/#tugra-avci"}}] + nodes
    kind = "CollectionPage" if page.kind == "hub" else "WebPage"
    this = {"@type": kind, "@id": page.address, "name": page.title, **about, "dateModified": page.changed + CLOCK}
    if page.kind == "product":
        this["mainEntity"] = {"@id": page.address + "#app"}
        nodes.insert(0, software(page))
    return [this] + nodes


def software(page):
    t, mac = T[page.lang], page.system == "mac"
    return {"@type": "SoftwareApplication", "@id": page.address + "#app", "name": "Kadraj", "url": page.address, "description": page.description,
            "applicationCategory": "MultimediaApplication", "applicationSubCategory": "Screen recorder", "softwareVersion": version(),
            "operatingSystem": "macOS 26" if mac else "Windows 11, Windows 10", "downloadUrl": DOWNLOAD + "Kadraj-macos-arm64.zip" if mac else STORE,
            "license": REPO + "/blob/main/LICENSE", "isAccessibleForFree": True, "offers": {"@type": "Offer", "price": "0", "priceCurrency": "TRY" if page.lang == "tr" else "USD"},
            "screenshot": SITE + re.search(r'<img [^>]*src="([^"]+)"', page.body)[1], "author": {"@id": f"{SITE}/#tugra-avci"}, "publisher": {"@id": f"{SITE}/#org"}}


def head(page):
    t = T[page.lang]
    twin = ""
    if page.twin:
        tr, en = (page.address, SITE + page.twin) if page.lang == "tr" else (SITE + page.twin, page.address)
        twin = f'\n<link rel="alternate" hreflang="tr" href="{tr}">\n<link rel="alternate" hreflang="en" href="{en}">\n<link rel="alternate" hreflang="x-default" href="{en}">'
    other = f'\n<meta property="og:locale:alternate" content="{T[t["other"][1]]["locale"]}">' if page.twin else ""
    kind = "article" if page.kind in ("guide", "post") else "profile" if page.kind == "profile" else "website"
    data = json.dumps({"@context": "https://schema.org", "@graph": graph(page)}, ensure_ascii=False, indent=1)
    return f'''<!doctype html>
<html lang="{page.lang}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{html.escape(page.title, quote=False)}</title>
<meta name="description" content="{quoted(page.description)}">
<meta name="author" content="{NAME}">
<meta name="robots" content="max-image-preview:large">
<link rel="canonical" href="{page.address}">{twin}
<meta property="og:type" content="{kind}">
<meta property="og:site_name" content="Kadraj">
<meta property="og:locale" content="{t["locale"]}">{other}
<meta property="og:url" content="{page.address}">
<meta property="og:title" content="{quoted(page.title)}">
<meta property="og:description" content="{quoted(page.description)}">
<meta property="og:image" content="{SITE}{page.picture}">
<meta property="og:image:type" content="image/jpeg">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
<meta property="og:image:alt" content="{quoted(page.og_alt)}">
<meta name="twitter:card" content="summary_large_image">
<meta name="twitter:image" content="{SITE}{page.picture}">
<meta name="twitter:creator" content="@growthtugra">
{shared_head(page.lang)}
<script type="application/ld+json">
{data}
</script>{script(page)}
</head>
<body>'''


def script(page):
    return f'\n<script defer src="/assets/{page.script}"></script>' if getattr(page, "script", None) else ""


def shared_head(lang):
    return f'''<meta name="theme-color" content="#12143a">
<link rel="icon" href="/favicon.ico" sizes="48x48">
<link rel="icon" type="image/png" sizes="120x120" href="/favicon-120.png">
<link rel="apple-touch-icon" href="/apple-touch-icon.png">
<link rel="alternate" type="application/atom+xml" title="{T[lang]["feed_title"]}" href="{T[lang]["feed"]}">
<link rel="preload" href="/assets/fonts/manrope-latin.woff2" as="font" type="font/woff2" crossorigin>
<link rel="stylesheet" href="/assets/site.css">
<script src="/assets/site.js"></script>
<!-- Vercel Web Analytics: counts page views, sets no cookies -->
<script>window.va=window.va||function(){{(window.vaq=window.vaq||[]).push(arguments)}};</script>
<script async src="/_vercel/insights/script.js"></script>'''


# ---------- The pages ----------

def size(address):
    """Width and height of a .webp picture, so that the page does not jump while it loads."""
    data = (OUT / address[1:]).read_bytes()[:40]
    assert data[8:12] == b"WEBP", f"{address} is not a .webp picture"
    if data[12:16] == b"VP8X":
        return 1 + int.from_bytes(data[24:27], "little"), 1 + int.from_bytes(data[27:30], "little")
    if data[12:16] == b"VP8L":
        bits = int.from_bytes(data[21:25], "little")
        return 1 + (bits & 0x3FFF), 1 + (bits >> 14 & 0x3FFF)
    width, height = struct.unpack("<HH", data[26:30])
    return width & 0x3FFF, height & 0x3FFF


def pictures(body, first=None):
    """Adds the size of each picture. All but a first picture near the top are loaded only when the visitor comes near them."""
    seen = []
    def one(tag):
        seen.append(tag)
        width, height = size(re.search(r'src="([^"]+)"', tag[0])[1])
        how = first if first is not None and len(seen) == 1 else ' loading="lazy"'
        return f'{tag[0][:-1]} width="{width}" height="{height}"{how}>'
    return re.sub(r"<img [^>]+>", one, body)


def keys(body):
    """Keys that are pressed together stay together on one line. Paths break after a folder, commands between their parts."""
    body = re.sub(r"<kbd>[^<]*</kbd>(?:(?: \+)? <kbd>[^<]*</kbd>)+", r'<span class="combo">\g<0></span>', body)

    def code(m):
        text = re.sub(r"([\\/])(?=\w)", r"\1<wbr>", m[1])
        return "<code>" + re.sub(r"[^\s<>]*-[^\s<>]*", r'<span class="combo">\g<0></span>', text) + "</code>"
    return re.sub(r"(?<!<pre>)<code>([^<]*)</code>", code, body)


def article(page, pages):
    """A guide or a post: the answer first, then who wrote it and when, then the rest."""
    t, body = T[page.lang], keys(pictures(page.body))
    answer = re.match(r'<p class="answer">.*?</p>', body, re.S)[0]
    rest = body[len(answer):].strip()
    places = [(i, plain(x)) for i, x in re.findall(r'<h2 id="([^"]+)">(.*?)</h2>', rest, re.S) if i != t["sources"]]
    toc = "".join(f'      <li><a href="#{i}">{html.escape(x, quote=False)}</a></li>\n' for i, x in places)
    related = [p for a in getattr(page, "related", []) for p in pages if p.path == a]
    related += [p for p in pages if p.lang == page.lang and p.kind in ("guide", "post") and p is not page and p not in related]
    cards = "".join(f"    {card(p)}\n" for p in related[:2])
    return f'''<main id="top">
<article class="article">
  <p class="crumbs"><a href="{t["home"]}">Kadraj</a> › <a href="{t["blog"]}">Blog</a></p>
  <h1>{page.h1}</h1>
  {answer}
  <div class="byline">
    <img class="bubble" src="/assets/tugra-avci-96.webp" width="46" height="46" alt="">
    <p>{getattr(page, "by", t["byline"])} · <a rel="me" href="{LINKEDIN}">LinkedIn</a> · <a rel="me" href="{X}">X</a><br>{getattr(page, "note", t["note"])} {t["checked"]}: <time datetime="{page.changed}">{day(page.lang, page.changed)}</time>.</p>
  </div>
  <nav class="toc" aria-label="{t["toc"]}">
    <b>{t["toc"]}</b>
    <ul>
{toc}    </ul>
  </nav>

{rest}

  {get(page.lang)}

  {maker(page.lang, 118)}

  <h2>{t["next"]}</h2>
  <div class="more">
{cards}  </div>
</article>
</main>'''


def other_page(page, pages):
    """Everything that is neither a guide nor a post. {date}, {maker}, {guides} and {posts} in the text stand for parts made here."""
    t = T[page.lang]
    texts = [p for p in pages if p.lang == page.lang and p.kind in ("guide", "post")]
    everything = page.kind == "profile"  # there only the titles, also those of the guides
    posts = "".join(f'    <li><a href="{p.path}"><time datetime="{p.date}">{day(p.lang, p.date)}</time><b>{p.crumb}</b>{"" if everything else f"<span>{p.card}</span>"}</a></li>\n' for p in texts if p.kind == "post" or everything)
    parts = {
        "{date}": f'<time datetime="{page.changed}">{day(page.lang, page.changed)}</time>', "{maker}": maker(page.lang, 118),
        "{guides}": '<div class="more">\n' + "".join(f"    {card(p)}\n" for p in texts if p.kind == "guide") + "  </div>",
        "{posts}": f'<ul class="posts">\n{posts}  </ul>',
    }
    body = keys(pictures(page.body, {"profile": ""}.get(page.kind)))  # on the page about the maker the first picture is in view
    for name, part in parts.items():
        body = body.replace(name, part)
    if page.kind in ("landing", "product"):  # the first paragraph and the download stand on the cover, the rest on a sheet below it
        answer = re.match(r'<p class="answer">.*?</p>', body, re.S)[0]
        rest = body[len(answer):].strip()
        if page.kind == "product":
            rest = f'<section class="wrap">\n<div class="article">\n{rest}\n</div>\n</section>'
        lower = download(page) if page.kind == "product" else f"{buttons(page.lang)}\n      {needs(page.lang)}"
        return f'''<main id="top">
{cover(page, answer, lower)}

<div class="sheet">
{rest}
</div>
</main>'''
    return f'''<main id="top">
<article class="article">
  <p class="crumbs"><a href="{t["home"]}">Kadraj</a></p>
  <h1>{page.h1}</h1>
{body}
</article>
</main>'''


def whole(page, pages):
    other = page.twin or T[T[page.lang]["other"][1]]["home"]
    text = page.kind in ("guide", "post")
    main = article(page, pages) if text else other_page(page, pages)
    return f"{head(page)}\n\n{menu(page.lang, page.path, other, pages)}\n\n{main}\n\n{end(page.lang, page.path, other, pages, not text)}\n\n</body>\n</html>\n"


def lost(pages):
    """404.html: one page for both languages."""
    def part(lang):
        t = T[lang]
        links = "".join(f'      <li><a href="{p.path}">{p.crumb}</a></li>\n' for p in pages if p.lang == lang and p.kind == "guide")
        return f'''  <section class="article" lang="{lang}">
    <h1>{t["lost"][0]}</h1>
    <p>{t["lost"][1]}</p>
    <div class="cta"><a class="btn small" href="{t["home"]}">{t["lost"][2]}</a></div>
    <ul>
{links}      <li><a href="{t["blog"]}">{t["all"]}</a></li>
    </ul>
  </section>'''
    return f'''<!doctype html>
<html lang="tr">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Sayfa bulunamadı · Page not found</title>
<meta name="robots" content="noindex">
{shared_head("tr")}
</head>
<body>

{menu("tr", "/404", "/en", pages)}

<main id="top" class="lost">
{part("tr")}
{part("en")}
</main>

{end("tr", "/404", "/en", pages)}

</body>
</html>
'''


def home(lang, pages):
    """The home pages are written by hand; this renews the parts they share with the others."""
    t = T[lang]
    file = OUT / ("index.html" if lang == "tr" else "en/index.html")
    text = file.read_text(encoding="utf-8")
    guides = "".join(f'    <li><a href="{p.path}">{p.crumb}</a></li>\n' for p in pages if p.lang == lang and p.kind == "guide" and getattr(p, "order", 99) <= 3)
    other = T[t["other"][1]]["home"]
    for pattern, new in (
        (r'<nav aria-label=.*?</nav>', menu(lang, t["home"], other, pages)),
        (r'(?<=class="wrap">\n  )<div class="maker">.*?</div>(?=\n</section>)', maker(lang, 230)),
        (r'<ul class="reads">\n.*?  </ul>', f'<ul class="reads">\n{guides}  </ul>'),
        (r'<div class="(?:pit|morning)">.*?</div>(?=\n\n</body>)', end(lang, t["home"], other, pages)),
        (r'"softwareVersion": "[^"]*"', f'"softwareVersion": "{version()}"'),
    ):
        text, count = re.subn(pattern, lambda _: new, text, flags=re.S)
        assert count == 1, f"{file}: {count} times {pattern}"
    return file, text


def feed(lang, pages):
    t = T[lang]
    texts = sorted((p for p in pages if p.lang == lang and p.kind in ("guide", "post")), key=lambda p: (p.changed, p.path), reverse=True)
    entries = "".join(f'''  <entry>
    <title>{html.escape(plain(p.h1))}</title>
    <link href="{p.address}"/>
    <id>{p.address}</id>
    <published>{p.date}{CLOCK}</published>
    <updated>{p.changed}{CLOCK}</updated>
    <summary>{html.escape(p.description)}</summary>
  </entry>
''' for p in texts)
    return f'''<?xml version="1.0" encoding="UTF-8"?>
<feed xmlns="http://www.w3.org/2005/Atom" xml:lang="{lang}">
  <title>{t["feed_title"]}</title>
  <link href="{SITE}{t["blog"]}"/>
  <link rel="self" href="{SITE}{t["feed"]}"/>
  <id>{SITE}{t["blog"]}</id>
  <updated>{max(p.changed for p in texts)}{CLOCK}</updated>
  <author><name>{NAME}</name><uri>{LINKEDIN}</uri></author>
{entries}</feed>
'''


def sitemap(pages):
    """The home pages change with a release and with a new guide on them."""
    latest = lambda lang: max([RELEASED, HOMES] + [p.date for p in pages if p.lang == lang and p.kind == "guide"])
    days = {"/": latest("tr"), "/en": latest("en"), **{p.path: p.changed for p in pages}}
    rows = "".join(f"  <url><loc>{SITE}{a}</loc><lastmod>{d}{CLOCK}</lastmod></url>\n" for a, d in days.items())
    return f'<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n{rows}</urlset>\n'


def build():
    pages = load()
    files = {OUT / f"{p.path[1:]}.html": whole(p, pages) for p in pages}
    files |= {OUT / "404.html": lost(pages), OUT / "sitemap.xml": sitemap(pages)}
    files |= {OUT / T[lang]["feed"][1:]: feed(lang, pages) for lang in T}
    files |= dict(home(lang, pages) for lang in T)
    return files


def main():
    files = build()
    old = [f for f, text in files.items() if not f.exists() or f.read_text(encoding="utf-8") != text]
    left = [f for f in OUT.rglob("*.html") if f not in files]
    for file in left:
        print("No text makes this page any more, delete it:", file.relative_to(ROOT).as_posix())
    if "--check" in sys.argv:
        for file in old:
            print("Not up to date:", file.relative_to(ROOT).as_posix())
        sys.exit("Run scripts/build_site.py and commit what it writes." if old or left else 0)
    for file in old:
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_bytes(files[file].encode("utf-8"))  # write_text knows newline only since Python 3.10
        print("wrote", file.relative_to(ROOT).as_posix())
    print(f"{len(files)} files, {len(old)} changed")


if __name__ == "__main__":
    main()
