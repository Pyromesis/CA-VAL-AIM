from __future__ import annotations

import argparse
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageEnhance, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[2]
S = 4
W, H = 630 * S, 500 * S


def xy(values):
    return tuple(int(v * S) for v in values)


def font(name, size):
    return ImageFont.truetype(str(ROOT / "tools/media/fonts" / name), int(size * S))


def make(source_path: Path, output: Path, review: Path) -> None:
    background = Image.new("RGBA", (W, H))
    px = background.load()
    for y in range(H):
        for x in range(W):
            magenta = math.exp(
                -(((x - 70 * S) / (330 * S)) ** 2 + ((y - 30 * S) / (300 * S)) ** 2)
            )
            teal = math.exp(
                -(((x - 560 * S) / (350 * S)) ** 2 + ((y - 470 * S) / (320 * S)) ** 2)
            )
            px[x, y] = (
                int(5 + 38 * magenta + 0 * teal),
                int(13 + 5 * magenta + 64 * teal),
                int(24 + 32 * magenta + 57 * teal),
                255,
            )

    source = Image.open(source_path).convert("RGB")
    crop_w = int(source.height * (W / H))
    left = max(0, min(source.width - crop_w, (source.width - crop_w) // 2 + 70 * S))
    source = source.crop((left, 0, left + crop_w, source.height)).resize(
        (W, H), Image.Resampling.LANCZOS
    )
    source = ImageEnhance.Color(source).enhance(1.24)
    source = ImageEnhance.Contrast(source).enhance(1.17)
    source = ImageEnhance.Brightness(source).enhance(0.93).convert("RGBA")

    mask = Image.new("L", (W, H), 0)
    md = ImageDraw.Draw(mask)
    md.polygon([xy((236, 0)), xy((630, 0)), xy((630, 500)), xy((102, 500))], fill=255)
    mask = mask.filter(ImageFilter.GaussianBlur(1.2 * S))
    base = Image.composite(source, background, mask)

    # Deliberate dark reading field: a gradient, never an interface panel.
    shade = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    sp = shade.load()
    for y in range(H):
        for x in range(W):
            left_alpha = max(0.0, 1.0 - x / (470 * S))
            bottom_alpha = max(0.0, (y - 390 * S) / (110 * S))
            sp[x, y] = (3, 8, 15, min(244, int(225 * left_alpha + 150 * bottom_alpha)))
    base = Image.alpha_composite(base, shade)

    # Fine kinetic lines and a restrained luminous edge.
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.line([xy((232, 0)), xy((98, 500))], fill=(72, 224, 201, 105), width=3 * S)
    gd.line([xy((257, 0)), xy((123, 500))], fill=(255, 70, 112, 80), width=S)
    for offset in range(-2, 5):
        gd.line(
            [xy((470 + offset * 42, 0)), xy((336 + offset * 42, 500))],
            fill=(120, 210, 205, 16),
            width=S,
        )
    base = Image.alpha_composite(base, glow)
    d = ImageDraw.Draw(base)
    d.polygon([xy((0, 0)), xy((166, 0)), xy((0, 86))], fill=(255, 70, 112, 230))
    d.polygon(
        [xy((630, 424)), xy((630, 500)), xy((500, 500))], fill=(72, 224, 201, 210)
    )

    white = (247, 250, 249, 255)
    teal = (72, 224, 201, 255)
    pink = (255, 70, 112, 255)
    shadow = (0, 0, 0, 190)

    # Product name as the dominant architectural shape.
    d.text(
        xy((43, 64)),
        "CA-VAL",
        font=font("BigShoulders-Bold.ttf", 96),
        fill=shadow,
        stroke_width=2 * S,
    )
    d.text(xy((40, 58)), "CA-VAL", font=font("BigShoulders-Bold.ttf", 96), fill=white)
    d.text(
        xy((43, 153)),
        "AIM",
        font=font("BigShoulders-Bold.ttf", 136),
        fill=shadow,
        stroke_width=2 * S,
    )
    d.text(xy((40, 145)), "AIM", font=font("BigShoulders-Bold.ttf", 136), fill=pink)
    d.rectangle(xy((46, 281, 300, 286)), fill=teal)
    d.text(
        xy((46, 303)),
        "PRECISION STARTS HERE",
        font=font("BricolageGrotesque-Bold.ttf", 18),
        fill=white,
    )
    d.text(
        xy((47, 337)),
        "TRAIN  ·  MEASURE  ·  IMPROVE",
        font=font("BricolageGrotesque-Bold.ttf", 12),
        fill=teal,
    )

    # One quiet proof line, still readable at store-thumbnail scale.
    d.rounded_rectangle(
        xy((38, 423, 448, 473)),
        radius=8 * S,
        fill=(4, 12, 20, 210),
        outline=(72, 224, 201, 90),
        width=S,
    )
    d.text(
        xy((52, 438)),
        "400+ DRILLS  ·  13 MAPS  ·  LOCAL COACH",
        font=font("BricolageGrotesque-Bold.ttf", 13),
        fill=white,
    )
    d.text(
        xy((486, 461)),
        "FREE FAN-MADE",
        font=font("BricolageGrotesque-Bold.ttf", 10),
        fill=white,
    )

    final = base.convert("RGB").resize((630, 500), Image.Resampling.LANCZOS)
    output.parent.mkdir(parents=True, exist_ok=True)
    review.parent.mkdir(parents=True, exist_ok=True)
    final.save(output, optimize=True)
    final.save(review, quality=75, optimize=True)
    if review.stat().st_size >= 400_000:
        raise RuntimeError(f"Review JPEG exceeds 400 KB: {review}")
    print(output)
    print(f"{review} ({review.stat().st_size} bytes)")


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Create a bold kinetic CA-VAL-AIM cover candidate."
    )
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--review", type=Path, required=True)
    args = parser.parse_args()
    make(args.source, args.output, args.review)


if __name__ == "__main__":
    main()
