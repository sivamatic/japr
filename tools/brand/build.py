#!/usr/bin/env python3
"""Builds every Japr brand asset from the geometry below.

Writes SVG sources and PNG renders to docs/brand/, and the multi-size Windows icon to
apps/windows/src/Japr/Assets/app.ico.

    pip install resvg-py pillow
    python tools/brand/build.py
"""
from __future__ import annotations

import io
import struct
from pathlib import Path

import resvg_py
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "docs" / "brand"
ASSETS = ROOT / "apps" / "windows" / "src" / "Japr" / "Assets"
ICO = ASSETS / "app.ico"

SAFFRON, EMBER, ROSE = "#FFB23F", "#FF6A3D", "#E8366F"
INK, PAPER = "#17151C", "#F7F4EF"
TAGLINE = "Speak softly. Write clearly."
SUBLINE = "Free, self-hosted voice dictation"


def gradient(gid: str) -> str:
    return (
        f'<linearGradient id="{gid}" x1="0" y1="0" x2="1" y2="1">'
        f'<stop offset="0" stop-color="{SAFFRON}"/><stop offset=".52" stop-color="{EMBER}"/>'
        f'<stop offset="1" stop-color="{ROSE}"/></linearGradient>'
    )


def mark(color: str = "#fff", small: bool = False) -> str:
    """A j whose dot is a voice wave: speech above, written text below. Drawn on a 1024 grid."""
    if small:  # 16-24 px: drop the side bars and thicken the stroke so it stays crisp
        return (
            f'<g fill="none" stroke="{color}" stroke-linecap="round" stroke-width="150">'
            '<path d="M574 452 V690 C574 800 508 850 420 850 C380 850 350 842 322 828"/>'
            '<path d="M574 196 V262"/></g>'
        )
    bars = "".join(
        f'<path d="M{x} {262 - h / 2:g} V{262 + h / 2:g}"/>'
        for x, h in ((358, 24), (462, 96), (670, 120), (774, 40))
    )
    return (
        f'<g fill="none" stroke="{color}" stroke-linecap="round" transform="translate(-28 0)">'
        '<path stroke-width="100" d="M566 478 V694 C566 796 506 842 424 842 C388 842 360 834 334 820"/>'
        '<path stroke-width="72" d="M566 172 V352"/>'
        f'<g stroke-width="72">{bars}</g></g>'
    )


def icon_body(small: bool = False) -> str:
    return (
        f'<defs>{gradient("g")}'
        '<radialGradient id="h" cx=".28" cy=".18" r=".75"><stop offset="0" stop-color="#fff" stop-opacity=".32"/>'
        '<stop offset="1" stop-color="#fff" stop-opacity="0"/></radialGradient></defs>'
        '<rect width="1024" height="1024" rx="236" fill="url(#g)"/>'
        '<rect width="1024" height="1024" rx="236" fill="url(#h)"/>'
        f"{mark(small=small)}"
    )


def icon_svg(small: bool = False) -> str:
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024">{icon_body(small)}</svg>'


def wordmark_paths(color: str) -> str:
    """Monoline lowercase "japr" on a 300-unit x-height, baseline at y=420."""
    return (
        f'<g fill="none" stroke="{color}" stroke-width="64" stroke-linecap="round">'
        '<path d="M130 152 V440 C130 515 95 552 35 552"/>'
        '<circle cx="382" cy="270" r="118"/><path d="M500 152 V388"/>'
        '<path d="M634 152 V560"/><circle cx="752" cy="270" r="118"/>'
        '<path d="M1004 388 V152 M1004 262 C1004 192 1050 152 1134 152"/></g>'
        f'<circle cx="130" cy="58" r="38" fill="{color}"/>'
    )


def wordmark_svg(color: str) -> str:
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1180 600">{wordmark_paths(color)}</svg>'


def lockup_svg(color: str) -> str:
    """Icon beside the wordmark, for README headers."""
    return (
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1840 640">'
        f'<g transform="translate(0 64) scale(.5)">{icon_body()}</g>'
        f'<g transform="translate(640 82) scale(.86)">{wordmark_paths(color)}</g></svg>'
    )


def social_svg() -> str:
    """1280x640 GitHub social preview."""
    font = 'font-family="Segoe UI, Inter, Helvetica, Arial, sans-serif"'
    return (
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1280 640">'
        f'<defs>{gradient("s")}</defs>'
        f'<rect width="1280" height="640" fill="{INK}"/>'
        '<circle cx="1180" cy="-40" r="420" fill="url(#s)" opacity=".18"/>'
        '<circle cx="80" cy="700" r="300" fill="url(#s)" opacity=".12"/>'
        f'<g transform="translate(120 140) scale(.3125)">{icon_body()}</g>'
        f'<g transform="translate(480 136) scale(.5)">{wordmark_paths(PAPER)}</g>'
        f'<text x="124" y="530" {font} font-size="56" font-weight="600" fill="{PAPER}">{TAGLINE}</text>'
        f'<text x="124" y="590" {font} font-size="34" fill="#B9B3AA">{SUBLINE}</text></svg>'
    )


def png(svg: str, width: int, height: int | None = None) -> bytes:
    return bytes(resvg_py.svg_to_bytes(svg_string=svg, width=width, height=height or width))


def write_ico(path: Path, sizes: list[int]) -> None:
    """PNG-compressed ICO (Windows Vista and later); small sizes use the simplified mark."""
    images = [png(icon_svg(small=s <= 24), s) for s in sizes]
    header = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries, blobs = b"", b""
    for s, data in zip(sizes, images):
        dim = 0 if s >= 256 else s
        entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        blobs += data
        offset += len(data)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(header + entries + blobs)


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    mark_svg = f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024">{mark("currentColor")}</svg>'
    svgs = {
        "japr-icon.svg": icon_svg(),
        "japr-mark.svg": mark_svg,
        "japr-wordmark-light.svg": wordmark_svg(INK),
        "japr-wordmark-dark.svg": wordmark_svg(PAPER),
        "japr-logo-light.svg": lockup_svg(INK),
        "japr-logo-dark.svg": lockup_svg(PAPER),
        "japr-social.svg": social_svg(),
    }
    for name, svg in svgs.items():
        (OUT / name).write_text(svg + "\n", encoding="utf-8")
    (OUT / "japr-icon-512.png").write_bytes(png(icon_svg(), 512))
    (OUT / "japr-social.png").write_bytes(png(social_svg(), 1280, 640))
    write_ico(ICO, [16, 20, 24, 32, 40, 48, 64, 96, 128, 256])
    (ASSETS / "logo.png").write_bytes(png(icon_svg(), 96))
    Image.open(io.BytesIO(ICO.read_bytes())).verify()
    print(f"wrote {len(svgs)} SVGs, 2 PNGs and {ICO.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
