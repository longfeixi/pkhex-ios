#!/usr/bin/env python3
"""Download HD item icons at build time into Resources/Raw/items_hd/.

Why: the CI workflow clones PokeAPI sprites/items, where old items are
tiny pixel sprites (828 files at 30x30: balls, old mega stones, berries,
medicine...) while newer Z-A/SV items are 160x160. In the bag (40pt) the
old ones look pixelated next to the new HD ones (user report v0.3.17).
Ui.LoadSpriteSourceAsync prefers items_hd/{slug}.png over items/{slug}.png,
so every surface (bag, held-item badge, detail card, editor header,
item/ball pickers, donut berries) gets the HD icon with one change.

Sources, best first, per slug (ItemHdMap.txt: id, slug, English name):
  1. Bulbagarden bag sprites "Bag {Name} {ZA,SV,LA} Sprite.png"
     (160x160 ZA/SV, 128x128 LA) resolved via the Bulbapedia API.
     archives.bulbagarden.net may Cloudflare-challenge datacenter IPs;
     failures are counted and the next sources still run.
  2. pokesprites/all GitHub repo: SV item sprites by item id (160x160).
  3. PokeAPI dream-world artwork (~90px) and berries (48px).
  4. Fandom "Dream {Name} Sprite.png" (~80-110px; covers mega stones
     and other held items PokeAPI dream-world lacks).
Slugs whose existing items/{slug}.png (cloned by CI) is already >=128px
are skipped. Old-generation key items/mail/mulch have no HD source
anywhere (only 24/30px bag sprites ever existed); they keep the old
sprite, smooth-upscaled at runtime, and are listed in the log summary.

Counts by source are always printed. Exit 0 if at least one HD file is
present afterwards, 2 if none (MSBuild turns that into a warning).
Usage: DownloadHdItems.py <output-dir> [--only slug,slug]
"""
import concurrent.futures
import json
import os
import struct
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

PNG_MAGIC = b"\x89PNG\r\n\x1a\n"
UA = {"User-Agent": "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) "
                    "AppleWebKit/605.1.15 (KHTML, like Gecko) "
                    "Version/17.0 Safari/605.1.15"}
# English name -> Bulbagarden/Fandom title name exceptions.
TITLE_EXCEPTIONS = {
    "Upgrade": "Up-Grade",
    "Bike": "Mach Bike",
    "TM Normal": "TM Normal",
}


def png_size(data):
    if len(data) < 24 or data[:8] != PNG_MAGIC:
        return 0
    return max(struct.unpack(">II", data[16:24]))


def fetch(url, tries=3):
    """GET with retry/backoff. Returns bytes or None."""
    for attempt in range(tries):
        try:
            req = urllib.request.Request(url, headers=UA)
            with urllib.request.urlopen(req, timeout=30) as resp:
                data = resp.read()
            if data[:8] == PNG_MAGIC:
                return data
            return None  # e.g. Cloudflare challenge HTML
        except urllib.error.HTTPError as exc:
            if exc.code in (403, 404):
                return None
            if attempt + 1 < tries:
                time.sleep(1.5 * (attempt + 1))
        except Exception:
            if attempt + 1 < tries:
                time.sleep(1.5 * (attempt + 1))
    return None


def api_imageinfo(api_base, titles):
    """{title: (url, width)} via MediaWiki API, batches of 50 in parallel."""
    batches = [titles[i:i + 50] for i in range(0, len(titles), 50)]

    def one(batch):
        params = {"action": "query", "format": "json",
                  "titles": "|".join(batch), "prop": "imageinfo",
                  "iiprop": "url|size"}
        url = api_base + "?" + urllib.parse.urlencode(params)
        for attempt in range(3):
            try:
                req = urllib.request.Request(url, headers=UA)
                with urllib.request.urlopen(req, timeout=20) as resp:
                    return json.load(resp)
            except Exception:
                if attempt < 2:
                    time.sleep(2 * (attempt + 1))
        return {}

    out = {}
    with concurrent.futures.ThreadPoolExecutor(max_workers=8) as ex:
        for data in ex.map(one, batches):
            for page in data.get("query", {}).get("pages", {}).values():
                info = (page.get("imageinfo") or [{}])[0]
                if info.get("url"):
                    out[page["title"]] = (info["url"], info.get("width") or 0)
    return out


def load_map():
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                        "ItemHdMap.txt")
    jobs = {}  # slug -> {"ids": [...], "names": [...]}
    with open(path, encoding="utf-8") as fh:
        for line in fh:
            line = line.rstrip("\n")
            if not line or line.startswith("#"):
                continue
            parts = line.split("\t")
            if len(parts) < 3:
                continue
            item_id, slug, name = int(parts[0]), parts[1], parts[2]
            job = jobs.setdefault(slug, {"ids": [], "names": []})
            job["ids"].append(item_id)
            if name not in job["names"]:
                job["names"].append(name)
    # TM/HM generic icon: HD per-type sprite, Normal as the generic.
    if "tm-normal" in jobs and "TM Normal" not in jobs["tm-normal"]["names"]:
        jobs["tm-normal"]["names"] = ["TM Normal"]
    return jobs


def title_name(name):
    return TITLE_EXCEPTIONS.get(name, name)


def main():
    if len(sys.argv) < 2:
        print("usage: DownloadHdItems.py <output-dir> [--only a,b]")
        return 2
    out_dir = sys.argv[1]
    only = None
    if "--only" in sys.argv:
        only = set(sys.argv[sys.argv.index("--only") + 1].split(","))
    os.makedirs(out_dir, exist_ok=True)
    items_dir = os.path.join(os.path.dirname(out_dir.rstrip("/")), "items")

    jobs = load_map()
    if only:
        jobs = {s: j for s, j in jobs.items() if s in only}
    print(f"HD items: {len(jobs)} slugs in map", flush=True)

    todo = {}
    skipped_hd = 0
    for slug, job in jobs.items():
        dest = os.path.join(out_dir, slug + ".png")
        if os.path.exists(dest) and os.path.getsize(dest) > 0:
            skipped_hd += 1
            continue
        existing = os.path.join(items_dir, slug + ".png")
        if os.path.exists(existing):
            with open(existing, "rb") as fh:
                if png_size(fh.read(24)) >= 128:
                    skipped_hd += 1
                    continue
        todo[slug] = job
    print(f"HD items: {skipped_hd} already HD, {len(todo)} to fetch",
          flush=True)
    if not todo:
        return 0

    got = {}   # slug -> (source, size)
    lock = __import__("threading").Lock()

    def save(slug, source, data):
        size = png_size(data)
        if size < 40:
            return False
        with lock:
            if slug in got and got[slug][1] >= size:
                return False
            with open(os.path.join(out_dir, slug + ".png"), "wb") as fh:
                fh.write(data)
            got[slug] = (source, size)
            return True

    def run_parallel(fn, slugs):
        with concurrent.futures.ThreadPoolExecutor(max_workers=12) as ex:
            list(ex.map(fn, slugs))

    # 1) Bulbagarden ZA/SV/LA bag sprites.
    titles = []
    title_slug = {}
    for slug, job in todo.items():
        for name in job["names"][:1]:
            for suffix in ("ZA", "SV", "LA"):
                title = f"File:Bag {title_name(name)} {suffix} Sprite.png"
                titles.append(title)
                title_slug[title] = slug
    info = api_imageinfo("https://bulbapedia.bulbagarden.net/w/api.php",
                         titles)
    best = {}
    for title, (url, width) in info.items():
        slug = title_slug[title]
        if width >= 96 and (slug not in best or width > best[slug][1]):
            best[slug] = (url, width)
    print(f"HD items: Bulbagarden resolved {len(best)} slugs", flush=True)
    bulba_fail = [0]

    def fetch_bulba(slug):
        if bulba_fail[0] > 40 and slug not in got:
            return  # archives is challenging this IP; stop wasting time
        data = fetch(best[slug][0], tries=2)
        if data and save(slug, "bulbagarden", data):
            return
        with lock:
            bulba_fail[0] += 1

    run_parallel(fetch_bulba, sorted(best))
    print(f"HD items: bulbagarden downloaded "
          f"{sum(1 for s, _ in got.values() if s == 'bulbagarden')}, "
          f"failures {bulba_fail[0]}", flush=True)

    # 2) pokesprites/all SV sprites by item id (160x160).
    def fetch_sv(slug):
        if slug in got:
            return
        for item_id in todo[slug]["ids"]:
            url = ("https://raw.githubusercontent.com/pokesprites/all/main/"
                   f"items/{item_id:04d}.png")
            data = fetch(url, tries=2)
            if data and save(slug, "sv-repo", data):
                return

    run_parallel(fetch_sv, sorted(todo))

    # 3) PokeAPI dream-world / berries.
    def fetch_dream(slug):
        if slug in got:
            return
        for sub in ("dream-world", "berries"):
            url = ("https://raw.githubusercontent.com/PokeAPI/sprites/master/"
                   f"sprites/items/{sub}/{slug}.png")
            data = fetch(url, tries=2)
            if data and save(slug, f"pokeapi-{sub}", data):
                return

    run_parallel(fetch_dream, sorted(todo))

    # 4) Fandom Dream sprites (mega stones etc.).
    remaining = [s for s in todo if s not in got]
    titles = []
    title_slug = {}
    for slug in remaining:
        for name in todo[slug]["names"][:1]:
            title = f"File:Dream {title_name(name)} Sprite.png"
            titles.append(title)
            title_slug[title] = slug
    info = api_imageinfo("https://pokemon.fandom.com/api.php", titles)
    fandom = {}
    for title, (url, width) in info.items():
        slug = title_slug[title]
        if width >= 64 and (slug not in fandom or width > fandom[slug][1]):
            fandom[slug] = (url, width)
    print(f"HD items: Fandom Dream resolved {len(fandom)} slugs", flush=True)

    def fetch_fandom(slug):
        # Fandom serves WebP by default; format=original returns the PNG.
        url = fandom[slug][0]
        url += ("&" if "?" in url else "?") + "format=original"
        data = fetch(url, tries=2)
        if data:
            save(slug, "fandom-dream", data)

    run_parallel(fetch_fandom, sorted(fandom))

    # Summary.
    by_source = {}
    for source, _ in got.values():
        by_source[source] = by_source.get(source, 0) + 1
    missing = sorted(s for s in todo if s not in got)
    total = len([f for f in os.listdir(out_dir) if f.endswith(".png")])
    print(f"HD items: downloaded {len(got)} by source {by_source}; "
          f"items_hd total {total}; still low/missing {len(missing)}",
          flush=True)
    if missing:
        print("HD items: no HD source (sample): " +
              ", ".join(missing[:40]), flush=True)
    return 0 if total > 0 else 2


if __name__ == "__main__":
    sys.exit(main())
