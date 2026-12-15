from __future__ import annotations

import random
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
SRC_DIR = ROOT / "vibe_images"
ILLUSTRATION_DIR = ROOT / "assets" / "illustrations"
TEXTURE_DIR = ROOT / "assets" / "textures"


def _latest_motif() -> Path:
    candidates = sorted(SRC_DIR.glob("watercolor-motif_*.png"))
    if not candidates:
        raise FileNotFoundError("No generated watercolor-motif image found in vibe_images/")
    return candidates[-1]


def white_to_alpha(image: Image.Image) -> Image.Image:
    """Turn a white-paper watercolor scan into a transparent RGBA image."""
    rgb = image.convert("RGB")
    width, height = rgb.size
    src = rgb.load()
    out = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    dst = out.load()

    for y in range(height):
        for x in range(width):
            r, g, b = src[x, y]
            m = min(r, g, b)
            if m >= 246:
                continue
            alpha = 1.0 - m / 255.0
            # Slight curve so the pale washes still read on a cream card.
            alpha = min(1.0, alpha * 1.04)
            if alpha < 0.035:
                continue
            fr = (r - m) / alpha
            fg = (g - m) / alpha
            fb = (b - m) / alpha
            dst[x, y] = (
                max(0, min(255, int(round(fr)))),
                max(0, min(255, int(round(fg)))),
                max(0, min(255, int(round(fb)))),
                max(0, min(255, int(round(alpha * 255)))),
            )
    return out


def build_illustration() -> Path:
    source = Image.open(_latest_motif())
    rgba = white_to_alpha(source)

    bbox = rgba.getbbox()
    if not bbox:
        raise RuntimeError("Illustration is empty after white-to-alpha conversion")
    pad = 18
    left = max(0, bbox[0] - pad)
    top = max(0, bbox[1] - pad)
    right = min(rgba.width, bbox[2] + pad)
    bottom = min(rgba.height, bbox[3] + pad)
    cropped = rgba.crop((left, top, right, bottom))

    target_h = 420
    scale = target_h / cropped.height
    resized = cropped.resize(
        (max(1, int(round(cropped.width * scale))), target_h),
        Image.Resampling.LANCZOS,
    )

    ILLUSTRATION_DIR.mkdir(parents=True, exist_ok=True)
    output = ILLUSTRATION_DIR / "watercolor-motif.png"
    resized.save(output)

    # A small reference composite helps verify the transparency on the card color.
    check = Image.new("RGBA", (resized.width + 48, resized.height + 48), (251, 245, 233, 255))
    check.alpha_composite(resized, (24, 24))
    check.convert("RGB").save(ILLUSTRATION_DIR / "watercolor-motif-check.png")
    return output


def build_paper() -> Path:
    width, height = 720, 960
    bands = [66, 78, 54, 72, 60, 84, 48, 66, 54, 78, 60]
    tones = [
        "#F8F1E2",
        "#F2E8D4",
        "#F7EFDF",
        "#F1E6D1",
        "#F6EDDC",
        "#F9F2E4",
        "#F2E9D6",
        "#F7EFE0",
        "#F0E5CF",
        "#F7EFDE",
        "#F4EAD8",
    ]
    paper = Image.new("RGB", (width, height), "#F6EEDD")
    draw = ImageDraw.Draw(paper)
    x = 0
    for band_width, tone in zip(bands, tones):
        draw.rectangle((x, 0, x + band_width, height), fill=tone)
        x += band_width

    # Soft watercolor washes peeking out from behind the glass card.
    washes = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    wash_draw = ImageDraw.Draw(washes)
    wash_draw.ellipse((455, -150, 880, 215), fill=(186, 226, 245, 120))
    wash_draw.ellipse((500, 40, 800, 300), fill=(207, 235, 248, 90))
    wash_draw.ellipse((-140, -130, 250, 180), fill=(246, 199, 80, 65))
    wash_draw.ellipse((530, 760, 900, 1090), fill=(190, 228, 244, 75))
    washes = washes.filter(ImageFilter.GaussianBlur(58))
    paper = Image.alpha_composite(paper.convert("RGBA"), washes).convert("RGBA")

    # Fine paper grain and a handful of soft fibers.
    rng = random.Random(20261215)
    fibers = Image.new("RGBA", (width, height), (0, 0, 0, 0))
    fiber_draw = ImageDraw.Draw(fibers)
    for _ in range(140):
        fx = rng.randint(0, width)
        fy = rng.randint(0, height)
        length = rng.randint(12, 46)
        dx = rng.randint(-5, 5)
        light = rng.choice([(255, 255, 255, 18), (120, 92, 62, 10)])
        fiber_draw.line((fx, fy, fx + dx, fy + length), fill=light, width=1)
    fibers = fibers.filter(ImageFilter.GaussianBlur(0.6))
    paper = Image.alpha_composite(paper, fibers)

    rgb = paper.convert("RGB")
    pixels = rgb.load()
    for y in range(height):
        for x in range(width):
            r, g, b = pixels[x, y]
            n = rng.randint(-2, 2)
            pixels[x, y] = (
                max(0, min(255, r + n)),
                max(0, min(255, g + n)),
                max(0, min(255, b + n)),
            )

    TEXTURE_DIR.mkdir(parents=True, exist_ok=True)
    output = TEXTURE_DIR / "paper-bg.png"
    rgb.save(output)
    return output


def main() -> None:
    illustration = build_illustration()
    paper = build_paper()
    print(f"illustration: {illustration}")
    print(f"paper:        {paper}")


if __name__ == "__main__":
    main()
