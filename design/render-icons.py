"""Render the Joruvo app icon (SVG-equivalent geometry) to PNG and ICO.

The mark is deliberately simple geometry, so it is rasterised here instead of
being rendered by a browser: every size gets its own pixel-accurate pass and
the small sizes (16/24) use a heavier variant that survives downscaling.

Run:  python design/render-icons.py
"""

from __future__ import annotations

import os
import struct
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent
PNG_DIR = ROOT / "png"

ACCENT = (0x5C, 0xC8, 0xFF)
INK = (0x0B, 0x0E, 0x12)
ACCENT_LIGHT = (0x12, 0x72, 0xA8)

# --- geometry in the 128-unit design grid -----------------------------------

MAIN = dict(
    tile_radius=30,
    axis=dict(x=64, y0=26, y1=102, width=2.5, dash=4.0, gap=9.0, alpha=0.26),
    panels=dict(x=(22, 72), y=30, w=34, h=68, radius=10, stroke=5.0, left_alpha=0.45),
)

# 16/24/32 px: thicker stroke, wider gap and a solid axis. A dashed 1 px line
# disappears at these sizes, so the small variant trades the dashes for a plain
# divider and keeps the two-panel rhythm.
SMALL = dict(
    tile_radius=28,
    axis=dict(x=64, y0=24, y1=104, width=4.0, dash=200.0, gap=0.0, alpha=0.38),
    panels=dict(x=(18, 74), y=28, w=36, h=72, radius=11, stroke=7.5, left_alpha=0.55),
)

SUPERSAMPLE = 8


def _rgba(color: tuple[int, int, int], alpha: float) -> tuple[int, int, int, int]:
    return (*color, max(0, min(255, round(alpha * 255))))


def render(size: int, spec: dict, light: bool = False) -> Image.Image:
    canvas = size * SUPERSAMPLE
    k = canvas / 128.0
    ink = (0xF2, 0xF5, 0xF9) if light else INK
    accent = ACCENT_LIGHT if light else ACCENT

    image = Image.new("RGBA", (canvas, canvas), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)

    # Tile
    draw.rounded_rectangle(
        (0, 0, canvas - 1, canvas - 1),
        radius=spec["tile_radius"] * k,
        fill=(*ink, 255),
    )

    panels = spec["panels"]
    stroke = panels["stroke"] * k
    inset = stroke / 2

    # Mirror axis (dashed)
    axis = spec["axis"]
    layer = Image.new("RGBA", (canvas, canvas), (0, 0, 0, 0))
    ldraw = ImageDraw.Draw(layer)
    dash, gap = axis["dash"] * k, axis["gap"] * k
    y = axis["y0"] * k
    end = axis["y1"] * k
    while y < end:
        ldraw.line(
            (axis["x"] * k, y, axis["x"] * k, min(y + dash, end)),
            fill=_rgba(accent, axis["alpha"]),
            width=max(1, round(axis["width"] * k)),
        )
        y += dash + gap
    image.alpha_composite(layer)

    # Panels
    for index, x in enumerate(panels["x"]):
        alpha = 1.0 if index else panels["left_alpha"]
        box = (
            x * k + inset,
            panels["y"] * k + inset,
            (x + panels["w"]) * k - inset,
            (panels["y"] + panels["h"]) * k - inset,
        )
        layer = Image.new("RGBA", (canvas, canvas), (0, 0, 0, 0))
        ImageDraw.Draw(layer).rounded_rectangle(
            box,
            radius=max(1, panels["radius"] * k - inset),
            outline=_rgba(accent, alpha),
            width=max(1, round(stroke)),
        )
        image.alpha_composite(layer)

    return image.resize((size, size), Image.LANCZOS)


def write_ico(path: Path, images: list[Image.Image]) -> None:
    """Assemble a Vista-style ICO with PNG-compressed entries."""
    entries, payload, offset = [], b"", 6 + 16 * len(images)
    for img in images:
        temp = path.with_suffix(f".{img.width}.png")
        img.save(temp, format="PNG")
        data = temp.read_bytes()
        temp.unlink()
        side = 0 if img.width >= 256 else img.width
        entries.append(
            struct.pack("<BBBBHHII", side, side, 0, 0, 1, 32, len(data), offset)
        )
        payload += data
        offset += len(data)
    path.write_bytes(
        struct.pack("<HHH", 0, 1, len(images)) + b"".join(entries) + payload
    )


def main() -> None:
    PNG_DIR.mkdir(parents=True, exist_ok=True)

    # PNG masters used by the site and documentation.
    for size in (16, 24, 32, 48, 64, 128, 256, 512):
        spec = SMALL if size <= 32 else MAIN
        render(size, spec).save(PNG_DIR / f"joruvo-{size}.png")

    # Windows icon: 16/24/32 use the small variant, the rest the main one.
    icons = [
        render(size, SMALL if size <= 32 else MAIN)
        for size in (16, 24, 32, 48, 64, 128, 256)
    ]
    write_ico(ROOT / "joruvo.ico", icons)

    render_social_card(ROOT / "og.png")

    print("wrote", len(list(PNG_DIR.glob('*.png'))), "png files, joruvo.ico and og.png")


def render_social_card(path: Path) -> None:
    """1200x630 link preview card."""
    width, height = 1200, 630
    card = Image.new("RGBA", (width, height), (*INK, 255))
    draw = ImageDraw.Draw(card)

    # Accent hairline across the top.
    draw.rectangle((0, 0, width, 6), fill=(*ACCENT, 255))

    icon = render(160, MAIN)
    card.alpha_composite(icon, (96, 236))

    title_font = ImageFont.truetype(r"C:\Windows\Fonts\segoeuib.ttf", 92)
    body_font = ImageFont.truetype(r"C:\Windows\Fonts\msyh.ttc", 32, index=0)
    small_font = ImageFont.truetype(r"C:\Windows\Fonts\msyh.ttc", 24, index=0)

    draw.text((300, 246), "Joruvo", font=title_font, fill=(0xE6, 0xED, 0xF5, 255))
    draw.text(
        (302, 360),
        "Windows 上的 Android 投屏与键位映射",
        font=body_font,
        fill=(0x8F, 0xA3, 0xB8, 255),
    )
    draw.text(
        (302, 408),
        "低延迟硬解 · 键鼠控制 · 12 种映射按钮 · 投屏内编辑器",
        font=small_font,
        fill=(0x5C, 0x70, 0x85, 255),
    )
    draw.text(
        (302, 500),
        "开源 · AGPL-3.0 · 不需要 root",
        font=small_font,
        fill=(0x5C, 0x70, 0x85, 255),
    )

    card.convert("RGB").save(path)


if __name__ == "__main__":
    main()
