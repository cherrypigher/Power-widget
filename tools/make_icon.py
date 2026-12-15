from __future__ import annotations

import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[1]
OUT_DIR = ROOT / "assets" / "icon"
FONT_CN = r"C:\Windows\Fonts\msyh.ttc"
FONT_CN_BOLD = r"C:\Windows\Fonts\msyhbd.ttc"

ICON_SIZES = [16, 20, 24, 32, 48, 64, 128, 256]


def _gradient(size: int, top_left: tuple[int, int, int], bottom_right: tuple[int, int, int]) -> Image.Image:
    """Diagonal linear gradient rendered small and upscaled (smooth enough)."""
    small = Image.new("RGB", (2, 2))
    mid = tuple((a + b) // 2 for a, b in zip(top_left, bottom_right))
    small.putpixel((0, 0), top_left)
    small.putpixel((1, 0), mid)
    small.putpixel((0, 1), mid)
    small.putpixel((1, 1), bottom_right)
    return small.resize((size, size), Image.Resampling.BICUBIC).convert("RGBA")


def _three_stop_gradient(
    size: int,
    start: tuple[int, int, int],
    middle: tuple[int, int, int],
    end: tuple[int, int, int],
) -> Image.Image:
    strip = Image.new("RGB", (1, 256))
    px = strip.load()
    for i in range(256):
        t = i / 255.0
        if t < 0.55:
            k = t / 0.55
            color = tuple(int(round(a + (b - a) * k)) for a, b in zip(start, middle))
        else:
            k = (t - 0.55) / 0.45
            color = tuple(int(round(a + (b - a) * k)) for a, b in zip(middle, end))
        px[0, i] = color
    return strip.resize((size, size), Image.Resampling.BICUBIC).convert("RGBA")


def build_master(scale: int = 4) -> Image.Image:
    master = 1024
    s = master * scale

    def sc(value: float) -> int:
        return int(round(value * scale))

    def pts(points: list[tuple[float, float]]) -> list[tuple[int, int]]:
        return [(sc(x), sc(y)) for x, y in points]

    canvas = Image.new("RGBA", (s, s), (0, 0, 0, 0))

    # --- Soft shadow under the rounded tile ---------------------------------
    tile_left, tile_top, tile_right, tile_bottom = sc(58), sc(54), sc(966), sc(964)
    tile_radius = sc(218)
    shadow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    shadow_draw = ImageDraw.Draw(shadow)
    shadow_draw.rounded_rectangle(
        (tile_left, tile_top + sc(20), tile_right, tile_bottom + sc(20)),
        radius=tile_radius,
        fill=(74, 58, 46, 78),
    )
    shadow = shadow.filter(ImageFilter.GaussianBlur(sc(26)))
    canvas.alpha_composite(shadow)

    # --- Tile content layer --------------------------------------------------
    tile = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    tile_base_grad = _gradient(s, (255, 250, 241), (246, 235, 215))
    tile.alpha_composite(tile_base_grad)

    # Watercolor washes.
    washes = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    wd = ImageDraw.Draw(washes)
    wd.ellipse((sc(620), sc(-60), sc(1120), sc(360)), fill=(160, 216, 245, 195))
    wd.ellipse((sc(760), sc(110), sc(1080), sc(400)), fill=(198, 233, 250, 150))
    wd.ellipse((sc(730), sc(740), sc(1120), sc(1090)), fill=(247, 204, 96, 88))
    washes = washes.filter(ImageFilter.GaussianBlur(sc(56)))
    tile.alpha_composite(washes)

    # --- Timer ring mask -----------------------------------------------------
    cx, cy = 512.0, 526.0
    mid_radius = 182.0
    stroke = 86.0
    outer_radius = mid_radius + stroke / 2.0
    gap_half = 25.0
    start_angle = 270.0 + gap_half
    end_angle = 270.0 - gap_half + 360.0

    ring_mask = Image.new("L", (s, s), 0)
    rd = ImageDraw.Draw(ring_mask)
    bbox = (
        sc(cx - outer_radius),
        sc(cy - outer_radius),
        sc(cx + outer_radius),
        sc(cy + outer_radius),
    )
    rd.arc(bbox, start=start_angle, end=end_angle, fill=255, width=sc(stroke))
    for angle in (start_angle, end_angle):
        rad = math.radians(angle)
        ex = cx + mid_radius * math.cos(rad)
        ey = cy + mid_radius * math.sin(rad)
        cap_r = stroke / 2.0
        rd.ellipse(
            (sc(ex - cap_r), sc(ey - cap_r), sc(ex + cap_r), sc(ey + cap_r)),
            fill=255,
        )

    # Ring gradient with a soft light-to-warm sunflower tone.
    ring_grad = _three_stop_gradient(s, (250, 214, 98), (244, 192, 56), (236, 172, 36))
    tile.paste(ring_grad, (0, 0), ring_mask)

    # Ring highlight arc on the upper-left shoulder.
    highlight = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    hd = ImageDraw.Draw(highlight)
    h_bbox = (
        sc(cx - (mid_radius + 26)),
        sc(cy - (mid_radius + 26)),
        sc(cx + (mid_radius + 26)),
        sc(cy + (mid_radius + 26)),
    )
    hd.arc(h_bbox, start=176, end=238, fill=(255, 244, 196, 165), width=sc(15))
    highlight = highlight.filter(ImageFilter.GaussianBlur(sc(2.4)))
    tile.alpha_composite(highlight)

    # Subtle inner shade along the lower-right to give the ring volume.
    shade = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    sd = ImageDraw.Draw(shade)
    s_bbox = (
        sc(cx - (mid_radius - 22)),
        sc(cy - (mid_radius - 22)),
        sc(cx + (mid_radius - 22)),
        sc(cy + (mid_radius - 22)),
    )
    sd.arc(s_bbox, start=10, end=92, fill=(186, 124, 18, 85), width=sc(14))
    shade = shade.filter(ImageFilter.GaussianBlur(sc(3.2)))
    tile.alpha_composite(shade)

    # --- Power stroke --------------------------------------------------------
    bar_half = 40.0
    bar_top, bar_bottom = 300.0, 522.0
    bar_mask = Image.new("L", (s, s), 0)
    bmd = ImageDraw.Draw(bar_mask)
    bmd.rounded_rectangle(
        (sc(cx - bar_half), sc(bar_top), sc(cx + bar_half), sc(bar_bottom)),
        radius=sc(bar_half),
        fill=255,
    )
    bar_grad = _gradient(s, (99, 76, 58), (66, 50, 38))
    tile.paste(bar_grad, (0, 0), bar_mask)

    # Tiny top highlight on the power stroke.
    bar_light = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    bld = ImageDraw.Draw(bar_light)
    bld.rounded_rectangle(
        (sc(cx - 24), sc(bar_top + 18), sc(cx - 4), sc(bar_top + 132)),
        radius=sc(10),
        fill=(255, 255, 255, 40),
    )
    bar_light = bar_light.filter(ImageFilter.GaussianBlur(sc(5)))
    tile.alpha_composite(bar_light)

    # --- Clip tile to rounded rectangle -------------------------------------
    tile_mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(tile_mask).rounded_rectangle(
        (tile_left, tile_top, tile_right, tile_bottom),
        radius=tile_radius,
        fill=255,
    )
    clipped = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    clipped.paste(tile, (0, 0), tile_mask)
    canvas.alpha_composite(clipped)

    # Inner hairline highlight for a crisp, tactile edge.
    edge = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ed = ImageDraw.Draw(edge)
    ed.rounded_rectangle(
        (tile_left + sc(5), tile_top + sc(5), tile_right - sc(5), tile_bottom - sc(5)),
        radius=tile_radius - sc(5),
        outline=(255, 252, 245, 165),
        width=sc(5),
    )
    canvas.alpha_composite(edge)

    return canvas.resize((master, master), Image.Resampling.LANCZOS)


def build_contact_sheet(icon: Image.Image) -> None:
    width, height = 1400, 800
    sheet = Image.new("RGB", (width, height), "#F3EADB")
    draw = ImageDraw.Draw(sheet)
    title_font = ImageFont.truetype(FONT_CN_BOLD, 34)
    label_font = ImageFont.truetype(FONT_CN, 18)
    small_font = ImageFont.truetype(FONT_CN, 15)

    draw.text((60, 38), "App Icon  ·  定时关机", font=title_font, fill="#4A3A2E")
    draw.text(
        (60, 86),
        "奶油底 + 水彩天蓝晕染 + 向日葵黄计时环 + 暖棕电源符号",
        font=label_font,
        fill="#8D7B6B",
    )

    light_x, dark_x = 60, 740
    card_w, card_h = 600, 352
    for x, bg, label in ((light_x, "#FBF5E9", "浅色背景"), (dark_x, "#39322C", "深色背景")):
        draw.rounded_rectangle((x, 140, x + card_w, 140 + card_h), radius=26, fill=bg)
        ink = "#8D7B6B" if bg == "#FBF5E9" else "#CFC2B3"
        draw.text((x + 26, 158), label, font=small_font, fill=ink)

        icon_256 = icon.resize((256, 256), Image.Resampling.LANCZOS)
        icon_128 = icon.resize((128, 128), Image.Resampling.LANCZOS)
        sheet.paste(icon_256, (x + 34, 190), icon_256)
        sheet.paste(icon_128, (x + 330, 226), icon_128)
        draw.text((x + 330, 366), "128 px", font=small_font, fill=ink)
        draw.text((x + 34, 458), "256 px", font=small_font, fill=ink)

    draw.text((60, 514), "小尺寸实际像素（16 / 20 / 24 / 32 / 48 / 64 px）", font=label_font, fill="#4A3A2E")
    strip_y = 556
    strip_h = 126
    for x, bg, ink in ((60, "#FBF5E9", "#8D7B6B"), (740, "#39322C", "#CFC2B3")):
        draw.rounded_rectangle((x, strip_y, x + card_w, strip_y + strip_h), radius=20, fill=bg)
        cursor = x + 30
        for size in (16, 20, 24, 32, 48, 64):
            small = icon.resize((size, size), Image.Resampling.LANCZOS)
            sheet.paste(small, (cursor, strip_y + 26 + (64 - size) // 2), small)
            draw.text((cursor, strip_y + 98), f"{size}", font=small_font, fill=ink)
            cursor += max(size, 32) + 28

    draw.text(
        (60, 724),
        "说明：图标母版 1024×1024；导出 16/20/24/32/48/64/128/256 多尺寸 ICO，用于 exe、窗口与托盘。",
        font=small_font,
        fill="#8D7B6B",
    )
    sheet.save(OUT_DIR / "icon-sheet.png")


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    master = build_master()
    master.save(OUT_DIR / "app-icon-1024.png")
    master.resize((256, 256), Image.Resampling.LANCZOS).save(OUT_DIR / "app-icon-256.png")
    master.resize((128, 128), Image.Resampling.LANCZOS).save(OUT_DIR / "app-icon-128.png")
    master.save(
        OUT_DIR / "app.ico",
        format="ICO",
        sizes=[(size, size) for size in ICON_SIZES],
    )
    build_contact_sheet(master)
    print(f"icon: {OUT_DIR / 'app.ico'}")


if __name__ == "__main__":
    main()
