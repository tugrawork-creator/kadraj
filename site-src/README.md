# The pages of kadraj.space

One file in `pages/` is one page: `pages/blog/otomatik-zoom.html` becomes https://kadraj.space/blog/otomatik-zoom, everything
under `pages/en/` is English. The home pages (`site/index.html`, `site/en/index.html`) are written by hand.

```bash
python scripts/og_pictures.py             # the picture for chats and social networks (Pillow and numpy, on Windows)
python3 scripts/build_site.py             # makes site/ from the texts: pages, lists, feeds, sitemap.xml
python3 scripts/check_site.py --links     # looks for mistakes, also in links to other websites
python3 scripts/check_site.py --serve 8767
```

On Windows the command is `python` (or `py`); `python3` is its name on a Mac.

Commit the text together with what the scripts made. A push to `main` publishes both.

Once the pages are online, `python3 scripts/indexnow.py 2026-12-14` tells Bing, Yandex and others what has changed since that day.
Google reads the sitemap and can be asked for a single page in Search Console. Search Console reports the
`SoftwareApplication` data as invalid for the missing rating. That is expected: Kadraj has no ratings, so none are marked up.

## A page

The comment at the top says what the page is, then comes its text in HTML.

| | |
|---|---|
| `kind` | `guide` (a lasting how-to), `post` (blog), `landing` (a page with a colored cover and free sections), `product`, `profile`, `hub` (the list), `page` |
| `twin` | the address of the same page in the other language, or `null` |
| `title`, `description` | for search results: 45 to 62 and 120 to 158 characters |
| `h1`, `crumb`, `card` | the heading, the short name for menus and lists, one sentence for the lists |
| `og_title`, `og_alt` | the words on the social picture, and what it shows |
| `date`, `changed` | first published; last time somebody checked or changed the facts (leave it out until then) |
| `order` | guides only: their place in the lists |
| `system` | products only, and needed there: `mac` or `windows` |
| `tone`, `scene`, `alt` | landings and products: the color of the cover (`blue`, `orange`, `violet`, `mint`, `rose`), the film beside the heading (`kayit`, `claude`, `oyun`, `dikey`, `yayin` in `site/assets/set`) and what it shows |
| `related` | optional: addresses of the two pages shown at the end |
| `by`, `note` | optional: another byline, another sentence below it |
| `script` | optional: a script in `site/assets` that only this page needs |
| `draft` | `true`: the page is not made and nothing may link to it. `build_site.py --drafts` shows it |

A guide or a post begins with `<p class="answer">`: the complete answer in two to four sentences. Headings are questions
or name the thing (`<h2 id="…">`), the last one is the list of sources. Pictures are `.webp` files and need only `src`
and `alt`; the script adds the size. Except in guides and posts, `{guides}`, `{posts}`, `{maker}` and `{date}`
stand for parts that the script makes.

Landings and products begin with `<p class="answer">`, too: it goes on the cover, with the download buttons below it.

## The toys

The pictures and films in `site/assets/set` are drawn by this project itself. Each scene in `toys/` is a formula that says how
far every point is from the nearest thing; a small path tracer follows the light through it on the graphics card, in a Chrome
without a window.

```bash
python site-src/toys/render.py hero look w=960 h=540 spp=60     # a quick look, as look/hero.png
python site-src/toys/render.py oyun                             # the film as it is on the site, about ten minutes
python site-src/toys/render.py --encode oyun                    # writes its files into site/assets/set (Pillow, ffmpeg)
```

`kayit`, `claude`, `oyun`, `dikey` and `yayin` are films of four seconds that run in a circle, `hero` is the opening picture, `pit` the
ground under every page. Things that appear in several scenes are in `toys.glsl`.

## What belongs here

- A page answers one question that people have, with something they do not find everywhere: a rule or a number from
  Kadraj's code, a calculation, a command that works. No page for another wording of the same question.
- Every statement can be checked. Facts about other programs come from their own documentation, with the link and the
  day it was read. What Kadraj cannot do is said where a reader needs it, with the version.
- If the system's own tools are enough, they come first.
- A translation is written anew in the other language. A page without a twin is fine.
- Nothing invented: no quotes, no reviews, no numbers without a source, no promises about what has not been tried.
