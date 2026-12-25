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
  4. Serebii ItemDex sprites (exact one-to-one icons). Per-game
     directories hold full-size art: za/ and sv/ 160px (Z-A hyper
     berries/key items/mega stones without the black ring, SV
     treats/DNA Splicers), legends/ 128px; the flat directory has
     40px Switch-era / 24-32px older sprites (key items of every
     generation, LGPE candies). Only kept when larger than the
     existing items/ sprite, so it never downgrades an icon; it
     exists so missing icons (blue-candy placeholder) and low-res
     key items from every generation get their exact art.
  5. Fandom "Dream {Name} Sprite.png" (~80-110px) for anything
     still missing. Dream mega stones carry a black outline ring
     the Z-A bag sprites do not have; it is cropped off (circular
     mask) so old stones match the new no-ring stones (v0.3.18).
Slugs whose existing items/{slug}.png (cloned by CI) is already >=128px
are skipped. Anything still without a source keeps the old sprite,
smooth-upscaled at runtime, and is listed in the log summary.

Counts by source are always printed. Exit 0 if at least one HD file is
present afterwards, 2 if none (MSBuild turns that into a warning).
Usage: DownloadHdItems.py <output-dir> [--only slug,slug]
"""
import concurrent.futures
import json
import math
import os
import re
import struct
import sys
import time
import unicodedata
import zlib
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


def serebii_names(name):
    """Serebii ItemDex sprite basenames to try: lowercase alphanumerics
    (Hyper Cheri Berry -> hypercheriberry, Key to Room 202 ->
    keytoroom202, DNA Splicers -> dnasplicers), plus a hyphen-keeping
    variant (N-Solarizer -> n-solarizer, Ho-Oh Treat -> ho-ohtreat)
    and gender signs as f/m (Nidoran♀ Candy -> nidoranfcandy)."""
    norm = unicodedata.normalize("NFD", title_name(name))
    norm = "".join(c for c in norm if unicodedata.category(c) != "Mn")
    norm = norm.replace("♀", "f").replace("♂", "m").lower()
    out = [re.sub(r"[^a-z0-9]", "", norm)]
    hyphen = re.sub(r"[^a-z0-9-]", "", norm.replace(" ", ""))
    if hyphen and hyphen not in out:
        out.append(hyphen)
    # Serebii keeps apostrophes and dots: Lida's Things ->
    # lida'sthings, Briar's Book -> briar'sbook, Exp. Share ->
    # exp.share, Vs. Seeker -> vs.seeker.
    apos = re.sub(r"[^a-z0-9.'-]", "",
                  norm.replace("’", "'").replace(" ", ""))
    if apos and apos not in out:
        out.append(apos)
    # Canari Plush levels: redcanariplushlv.1 (slug is shared by
    # Lv.1-3, keep the Lv.1 art).
    if "canari plush" in norm:
        out.append(out[0] + "lv.1")
    return [b for b in out if b]


# --- Minimal PNG codec (8-bit, non-interlaced) for mega-stone ring
# removal. Dream mega stones are 80x80 RGBA with a ~3px black outline
# ring; the stone itself is a filled circle, so masking everything
# outside (radius - 3px) with a 2px feather removes the ring without
# eating dark swirls that touch it (verified on absolite/charizardite
# -x/tyranitarite/houndoominite/beedrillite: ring gone, swirls intact).

def _png_decode_rgba(data):
    if data[:8] != PNG_MAGIC:
        return None
    pos = 8
    width = height = bit_depth = color_type = None
    palette = trns = None
    idat = b""
    while pos + 8 <= len(data):
        length = struct.unpack(">I", data[pos:pos + 4])[0]
        kind = data[pos + 4:pos + 8]
        chunk = data[pos + 8:pos + 8 + length]
        pos += 12 + length
        if kind == b"IHDR":
            width, height, bit_depth, color_type = struct.unpack(
                ">IIBB", chunk[:10])
            if chunk[12] != 0:  # interlaced
                return None
        elif kind == b"PLTE":
            palette = chunk
        elif kind == b"tRNS":
            trns = chunk
        elif kind == b"IDAT":
            idat += chunk
        elif kind == b"IEND":
            break
    if width is None or bit_depth != 8 or color_type not in (0, 2, 3, 4, 6):
        return None
    channels = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}[color_type]
    raw = zlib.decompress(idat)
    stride = width * channels
    rows = []
    prev = bytearray(stride)
    p = 0
    for _ in range(height):
        filt = raw[p]
        p += 1
        row = bytearray(raw[p:p + stride])
        p += stride
        for i in range(stride):
            left = row[i - channels] if i >= channels else 0
            up = prev[i]
            up_left = prev[i - channels] if i >= channels else 0
            if filt == 1:
                row[i] = (row[i] + left) & 0xFF
            elif filt == 2:
                row[i] = (row[i] + up) & 0xFF
            elif filt == 3:
                row[i] = (row[i] + (left + up) // 2) & 0xFF
            elif filt == 4:
                pa = abs(up - up_left)
                pb = abs(left - up_left)
                pc = abs(left + up - 2 * up_left)
                pred = left if (pa <= pb and pa <= pc) else (
                    up if pb <= pc else up_left)
                row[i] = (row[i] + pred) & 0xFF
        rows.append(row)
        prev = row
    rgba = bytearray(width * height * 4)
    for y, row in enumerate(rows):
        for x in range(width):
            src = x * channels
            dst = (y * width + x) * 4
            if color_type == 6:
                rgba[dst:dst + 4] = row[src:src + 4]
            elif color_type == 2:
                rgba[dst:dst + 3] = row[src:src + 3]
                rgba[dst + 3] = 255
            elif color_type == 4:
                rgba[dst] = rgba[dst + 1] = rgba[dst + 2] = row[src]
                rgba[dst + 3] = row[src + 1]
            elif color_type == 0:
                rgba[dst] = rgba[dst + 1] = rgba[dst + 2] = row[src]
                rgba[dst + 3] = 255
            elif color_type == 3:
                idx = row[src]
                rgba[dst:dst + 3] = palette[idx * 3:idx * 3 + 3]
                rgba[dst + 3] = trns[idx] if trns and idx < len(trns) else 255
    return width, height, rgba


def _png_encode_rgba(width, height, rgba):
    def chunk(kind, payload):
        return (struct.pack(">I", len(payload)) + kind + payload
                + struct.pack(">I", zlib.crc32(kind + payload) & 0xFFFFFFFF))
    raw = b"".join(
        b"\x00" + bytes(rgba[y * width * 4:(y + 1) * width * 4])
        for y in range(height))
    return (PNG_MAGIC
            + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9))
            + chunk(b"IEND", b""))


def strip_mega_ring(data):
    """Remove the black outline ring from a Dream mega-stone sprite.
    Returns processed PNG bytes, or the original on any mismatch."""
    try:
        decoded = _png_decode_rgba(data)
        if decoded is None:
            return data
        width, height, rgba = decoded
        pts = [(i % width, i // width)
               for i in range(width * height) if rgba[i * 4 + 3] > 40]
        if not pts:
            return data
        xs = [p[0] for p in pts]
        ys = [p[1] for p in pts]
        cx = (min(xs) + max(xs)) / 2
        cy = (min(ys) + max(ys)) / 2
        radius = max(math.hypot(x - cx, y - cy) for x, y in pts)
        # Ring thickness scales with sprite size (3px at 80px).
        limit = radius - max(2.0, radius * 0.10)
        for y in range(height):
            for x in range(width):
                dst = (y * width + x) * 4
                alpha = rgba[dst + 3]
                if alpha == 0:
                    continue
                dist = math.hypot(x - cx, y - cy)
                if dist > limit + 1:
                    rgba[dst + 3] = 0
                elif dist > limit - 1:
                    factor = max(0.0, min(1.0, (limit + 1 - dist) / 2))
                    rgba[dst + 3] = int(alpha * factor)
        return _png_encode_rgba(width, height, rgba)
    except Exception:
        return data


def is_mega_stone_slug(slug):
    return slug != "eviolite" and (
        slug.endswith("ite") or slug.endswith("ite-x")
        or slug.endswith("ite-y"))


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
    existing_size = {}
    skipped_hd = 0
    for slug, job in jobs.items():
        dest = os.path.join(out_dir, slug + ".png")
        if os.path.exists(dest) and os.path.getsize(dest) > 0:
            skipped_hd += 1
            continue
        existing = os.path.join(items_dir, slug + ".png")
        if os.path.exists(existing):
            with open(existing, "rb") as fh:
                existing_size[slug] = png_size(fh.read(24))
            if existing_size[slug] >= 128:
                skipped_hd += 1
                continue
        todo[slug] = job
    print(f"HD items: {skipped_hd} already HD, {len(todo)} to fetch",
          flush=True)
    if not todo:
        return 0

    got = {}   # slug -> (source, size)
    lock = __import__("threading").Lock()

    def save(slug, source, data, min_size=40):
        size = png_size(data)
        if size < min_size:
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

    # 4) Serebii ItemDex exact sprites. Per-game directories hold the
    # full-size art (za/ and sv/ 160px, legends/ 128px: Z-A hyper
    # berries/key items/mega stones, SV treats/DNA Splicers, PLA
    # items); the flat directory has 40px Switch-era / 24-32px older
    # sprites (key items of every generation, LGPE candies...).
    # Kept only when larger than the existing items/ sprite so an
    # exact icon replaces the placeholder without downgrading.
    remaining = [s for s in todo if s not in got]

    def fetch_serebii(slug):
        existing = existing_size.get(slug, 0)
        best = None
        for name in todo[slug]["names"]:
            for base in serebii_names(name):
                dirs = ["za/", "sv/", "legends/"]
                if existing < 40:
                    dirs.append("")
                for sub in dirs:
                    url = ("https://www.serebii.net/itemdex/sprites/"
                           + urllib.parse.quote(f"{sub}{base}.png",
                                                safe="/.'-"))
                    data = fetch(url, tries=2)
                    if not data:
                        continue
                    if png_size(data) > existing and (
                            best is None
                            or png_size(data) > png_size(best)):
                        best = data
                    if png_size(data) >= 128:
                        break
                if best is not None and png_size(best) >= 128:
                    break
            if best is not None and png_size(best) >= 128:
                break
        if best is not None:
            save(slug, "serebii", best, min_size=24)

    run_parallel(fetch_serebii, sorted(remaining))
    print(f"HD items: serebii downloaded "
          f"{sum(1 for s, _ in got.values() if s == 'serebii')}",
          flush=True)

    # 5) Fandom Dream sprites (mega stones etc.) for anything the
    # sources above still miss.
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
            if is_mega_stone_slug(slug):
                data = strip_mega_ring(data)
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
