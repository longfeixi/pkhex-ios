#!/usr/bin/env python3
"""Download HD Pokemon artwork (all species/forms, normal + shiny) at build time.

Invoked from PKHeXiOS.csproj (DownloadHdSprites target) before bundle
resources / Android assets are collected; the downloaded files are then
registered as BundleResource (iOS) / AndroidAsset (Android) under
sprites_hd/. Ui.PokemonSprite prefers sprites_hd/{species}[-{form}][s].png
and falls back to the embedded pixel form sprites / sprites/{id}[s].png,
so a failed or partial download never breaks the app -- it just keeps the
old pixel sprites for whatever is missing. Counts are always printed so a
bad download is visible in the CI log.

Sources (PokeAPI/sprites repo, raw files):
  1. sprites/pokemon/other/official-artwork[/shiny]/<source>.png  (475px)
  2. sprites/pokemon/other/home[/shiny]/<source>.png              (512px)
<source> per species/form comes from HdSpriteMap.txt next to this script
(base species default to their own id). Destination names are
{species}[s].png and {species}-{form}[s].png.

Artwork is downscaled to at most MAX_DIM px (default 256: covers the
72pt detail sprite at 3x retina) with PIL if available, else macOS sips,
else ImageMagick magick/convert, else kept at original size. Existing
destination files are skipped (incremental builds / CI cache friendly).

Usage: DownloadHdSprites.py <output-dir> [--only 493-8,670-5,25] [--size N]
Exit code: 0 if at least one HD file is present afterwards, 2 if none
(the MSBuild target turns that into a warning, not a build failure).
"""
import concurrent.futures
import os
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.request

BASE_URL = "https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/pokemon/other"
MAX_SPECIES = 1025
DEFAULT_SIZE = int(os.environ.get("PKHEX_HD_SPRITE_SIZE", "192"))
PNG_MAGIC = b"\x89PNG\r\n\x1a\n"


def load_map():
    """Return {key: [source basenames]} from HdSpriteMap.txt next to script."""
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "HdSpriteMap.txt")
    mapping = {}
    try:
        with open(path, encoding="utf-8") as fh:
            for line in fh:
                line = line.strip()
                if not line or line.startswith("#"):
                    continue
                parts = line.split()
                if len(parts) >= 2:
                    mapping[parts[0]] = parts[1:]
    except OSError as exc:
        print(f"WARNING: cannot read {path} ({exc}); base species only", flush=True)
    return mapping


def build_jobs(mapping, only):
    """Jobs: (dest filename, [source basenames], shiny)."""
    jobs = []
    keys = []
    for species in range(1, MAX_SPECIES + 1):
        keys.append((f"{species}", mapping.get(f"{species}-0", [str(species)])))
    for key in sorted(mapping, key=lambda k: (int(k.split("-")[0]), int(k.split("-")[1]))):
        if key.endswith("-0"):
            continue  # form-0 entries already handled as base override
        keys.append((key, mapping[key]))
    if only:
        wanted = set(only)
        keys = [(k, v) for k, v in keys if k in wanted]
    for key, sources in keys:
        jobs.append((f"{key}.png", sources, False))
        jobs.append((f"{key}s.png", sources, True))
    return jobs


def fetch(url):
    req = urllib.request.Request(url, headers={"User-Agent": "PKHeX-iOS-build"})
    with urllib.request.urlopen(req, timeout=30) as resp:
        return resp.read()


def detect_resizer(size):
    if size <= 0:
        return "none"
    try:
        import PIL.Image  # noqa: F401
        return "PIL"
    except Exception:
        pass
    for tool in ("sips", "magick", "convert"):
        if shutil.which(tool):
            return tool
    return "none (keeping original size)"


def resize(path, size, tool):
    """Downscale PNG at path in place to max dimension `size`. Best effort."""
    if size <= 0 or tool.startswith("none"):
        return
    tmp = path + ".resize.png"
    try:
        if tool == "PIL":
            from PIL import Image
            with Image.open(path) as im:
                im = im.convert("RGBA")
                if max(im.size) <= size:
                    return
                im.thumbnail((size, size), Image.LANCZOS)
                im.save(tmp, "PNG", optimize=True)
        elif tool == "sips":
            subprocess.run(["sips", "-Z", str(size), path, "--out", tmp],
                           check=True, capture_output=True, timeout=60)
        else:  # magick / convert
            subprocess.run([tool, path, "-resize", f"{size}x{size}>", tmp],
                           check=True, capture_output=True, timeout=60)
        if os.path.getsize(tmp) > 0:
            os.replace(tmp, path)
    except Exception:
        try:
            os.remove(tmp)
        except OSError:
            pass
        # keep original artwork; runtime alpha-trim handles any size


def download_one(job, out_dir, size, tool):
    dest_name, sources, shiny = job
    dest = os.path.join(out_dir, dest_name)
    if os.path.isfile(dest) and os.path.getsize(dest) > 500:
        return ("skipped", dest_name, None)
    # Prefer official-artwork for any candidate source, then HOME renders.
    for kind in ("official-artwork", "home"):
        sub = f"{kind}/shiny" if shiny else kind
        for source in sources:
            url = f"{BASE_URL}/{sub}/{source}.png"
            for attempt in range(6):
                try:
                    data = fetch(url)
                except urllib.error.HTTPError as exc:
                    if exc.code == 404:
                        break  # no such file; try next source/kind
                    time.sleep(1.5 * (attempt + 1))  # transient / rate limit
                    continue
                except Exception:
                    time.sleep(1.5 * (attempt + 1))
                    continue
                if len(data) > 500 and data.startswith(PNG_MAGIC):
                    tmp = dest + ".tmp"
                    with open(tmp, "wb") as fh:
                        fh.write(data)
                    resize(tmp, size, tool)
                    os.replace(tmp, dest)
                    return (kind, dest_name, None)
                break  # not a PNG; try next source/kind
    return ("failed", dest_name, sources)


def main(argv):
    if len(argv) < 2:
        print("usage: DownloadHdSprites.py <output-dir> [--only k1,k2] [--size N]")
        return 2
    out_dir = argv[1]
    only = None
    size = DEFAULT_SIZE
    args = argv[2:]
    while args:
        if args[0] == "--only" and len(args) > 1:
            only = [x for x in args[1].split(",") if x]
            args = args[2:]
        elif args[0] == "--size" and len(args) > 1:
            size = int(args[1])
            args = args[2:]
        else:
            print(f"WARNING: ignoring unknown argument {args[0]}")
            args = args[1:]

    os.makedirs(out_dir, exist_ok=True)
    mapping = load_map()
    jobs = build_jobs(mapping, only)
    tool = detect_resizer(size)
    print(f"HD sprites: {len(jobs)} files wanted "
          f"({MAX_SPECIES} species + {sum(1 for k in mapping if not k.endswith('-0'))} forms, "
          f"normal+shiny), max {size}px, resizer={tool}, out={out_dir}", flush=True)

    start = time.time()
    counts = {"official-artwork": 0, "home": 0, "skipped": 0, "failed": 0}
    failed = []
    with concurrent.futures.ThreadPoolExecutor(max_workers=12) as pool:
        futures = [pool.submit(download_one, job, out_dir, size, tool) for job in jobs]
        for fut in concurrent.futures.as_completed(futures):
            kind, dest_name, sources = fut.result()
            counts[kind] += 1
            if kind == "failed":
                failed.append((dest_name, sources))

    # Second pass for transient failures (build-165 lost 177 files to
    # rate limiting); known-missing artwork 404s quickly again.
    if failed:
        by_name = {job[0]: job for job in jobs}
        retry = [by_name[name] for name, _ in failed if name in by_name]
        print(f"HD sprites: retrying {len(retry)} failed downloads", flush=True)
        time.sleep(5)
        still_failed = []
        with concurrent.futures.ThreadPoolExecutor(max_workers=8) as pool:
            futures = [pool.submit(download_one, job, out_dir, size, tool) for job in retry]
            for fut in concurrent.futures.as_completed(futures):
                kind, dest_name, sources = fut.result()
                if kind == "failed":
                    still_failed.append((dest_name, sources))
                else:
                    counts[kind] += 1
                    counts["failed"] -= 1
        failed = still_failed

    present = [f for f in os.listdir(out_dir) if f.endswith(".png")]
    total_mb = sum(os.path.getsize(os.path.join(out_dir, f)) for f in present) / 1e6
    print(f"HD sprites done in {time.time() - start:.0f}s: "
          f"official-artwork={counts['official-artwork']} home={counts['home']} "
          f"skipped-existing={counts['skipped']} failed={counts['failed']}; "
          f"{len(present)} files present, {total_mb:.1f} MB total", flush=True)
    if failed:
        failed.sort()
        shown = ", ".join(f"{name}({','.join(src)})" for name, src in failed[:50])
        print(f"WARNING: {len(failed)} HD sprites missing (pixel/embedded fallback will show): {shown}"
              + (" ..." if len(failed) > 50 else ""), flush=True)
    return 0 if present else 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
