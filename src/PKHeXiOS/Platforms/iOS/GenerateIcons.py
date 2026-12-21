#!/usr/bin/env python3
"""Generate iOS app-icon PNGs + splash ball PNGs at build time.

Why: binary PNGs cannot be pushed through the text-only GitHub API used to
update this repo, and the MAUI resizetizer MauiIcon output was missing from
the v2.1 IPA (no CFBundleIcons / Assets.car / icon PNGs in the bundle).
So the icons are drawn here, pixel-wise, with the Python standard library
only (zlib/struct PNG encoder; no PIL on the CI runner), and the csproj
target adds the results as BundleResource + CFBundleIcons in Info.plist.

The drawing replicates Resources/AppIcon/appicon.svg + appiconfg.svg
(1024x1024 design space): dark-blue disc background + Poke-ball.
Supersampling gives anti-aliased edges.

Usage: python3 GenerateIcons.py <output-dir>
"""
import os
import struct
import sys
import zlib

# Palette sampled from the approved pre-rendered icon set
# (preview/icon-set/*.png; same geometry as appicon.svg/appiconfg.svg).
BG = (0x12, 0x1C, 0x36)
DISC1 = (0x18, 0x26, 0x48)
DISC2 = (0x1E, 0x30, 0x58)
WHITE = (0xF5, 0xF7, 0xFC)
RED = (0xEE, 0x42, 0x50)
INK = (0x14, 0x18, 0x26)


def sample(x, y, ball_only):
    """Color at design-space point (x, y), or None for transparent."""
    dx = x - 512.0
    dy = y - 512.0
    d2 = dx * dx + dy * dy
    if ball_only:
        col = None
    else:
        col = BG
        if d2 <= 512 * 512:
            col = DISC1
        if d2 <= 420 * 420:
            col = DISC2
    # Ball body: white disc, red top half, black center band.
    if d2 <= 330 * 330:
        col = RED if y < 512 else WHITE
        if 486 <= y < 538:
            col = INK
    # Ball outline ring: inner edge r=312, outer r=330 (measured from
    # the approved pre-rendered icon set).
    if 312 * 312 < d2 <= 330 * 330:
        col = INK
    # Center button (also measured): ink ring to r=105, white to r=79,
    # ink ring to r=48, red core to r=34.
    if d2 <= 105 * 105:
        col = INK
    if d2 <= 79 * 79:
        col = WHITE
    if d2 <= 48 * 48:
        col = INK
    if d2 <= 34 * 34:
        col = RED
    return col


def render(size, ball_only):
    """Return raw RGBA bytes (size x size), supersampled."""
    ss = 4 if size <= 256 else 2
    scale = 1024.0 / size
    out = bytearray(size * size * 4)
    for py in range(size):
        for px in range(size):
            r = g = b = a = 0
            for sy in range(ss):
                y = (py + (sy + 0.5) / ss) * scale
                for sx in range(ss):
                    x = (px + (sx + 0.5) / ss) * scale
                    col = sample(x, y, ball_only)
                    if col is not None:
                        r += col[0]
                        g += col[1]
                        b += col[2]
                        a += 255
            i = (py * size + px) * 4
            if a:
                # Un-premultiply so transparent-edge pixels keep their hue.
                out[i] = min(255, r * 255 // a)
                out[i + 1] = min(255, g * 255 // a)
                out[i + 2] = min(255, b * 255 // a)
                out[i + 3] = a // (ss * ss)
    return bytes(out)


def write_png(path, size, rgba, with_alpha):
    """Minimal PNG writer (filter 0 rows, zlib). Icons are opaque RGB
    (App Store / iOS icon PNGs must not have an alpha channel)."""
    bpp = 4 if with_alpha else 3
    raw = bytearray()
    stride = size * 4
    for py in range(size):
        raw.append(0)
        row = rgba[py * stride:(py + 1) * stride]
        if with_alpha:
            raw += row
        else:
            for px in range(size):
                raw += row[px * 4:px * 4 + 3]

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6 if with_alpha else 2, 0, 0, 0)
    png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr)
           + chunk(b"IDAT", zlib.compress(bytes(raw), 9))
           + chunk(b"IEND", b""))
    with open(path, "wb") as f:
        f.write(png)


ICONS = [
    ("AppIcon60x60@2x.png", 120),
    ("AppIcon60x60@3x.png", 180),
    ("AppIcon76x76@2x.png", 152),
    ("AppIcon83.5x83.5@2x.png", 167),
    ("AppIcon1024.png", 1024),
]
# Splash ball shown at 160pt in LaunchScreen.storyboard.
SPLASH = [
    ("SplashBall.png", 160),
    ("SplashBall@2x.png", 320),
    ("SplashBall@3x.png", 480),
]


def main():
    outdir = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(outdir, exist_ok=True)
    for name, size in ICONS:
        write_png(os.path.join(outdir, name), size, render(size, False), False)
        print("icon", name, size)
    for name, size in SPLASH:
        write_png(os.path.join(outdir, name), size, render(size, True), True)
        print("splash", name, size)


if __name__ == "__main__":
    main()
