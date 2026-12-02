from __future__ import annotations

import argparse
from pathlib import Path

from PIL import Image, ImageDraw, ImageEnhance, ImageFont

ROOT = Path(__file__).resolve().parents[2]
S = 4
W, H = 630 * S, 500 * S


def xy(values):
    return tuple(int(v * S) for v in values)


def font(name, size):
    return ImageFont.truetype(str(ROOT / "tools/media/fonts" / name), int(size * S))


def make_cover(source_path: Path, output: Path, review: Path) -> None:
    source = Image.open(source_path).convert("RGB")
    crop_w = int(source.height * (W / H))
    # Centre the real aim/target space. The source was captured with --cinematic:
    # no HUD, crosshair, ADS overlay or dev label is painted back into this cover.
    left = max(0, min(source.width - crop_w, (source.width - crop_w) // 2))
    source = source.crop((left, 0, left + crop_w, source.height)).resize(
        (W, H), Image.Resampling.LANCZOS
    )
    source = ImageEnhance.Color(source).enhance(1.08)
    source = ImageEnhance.Contrast(source).enhance(1.13)
    source = ImageEnhance.Brightness(source).enhance(0.91)
    base = source.convert("RGBA")

    # Cinematic quiet zones, not interface panels: the gameplay remains full bleed.
    shade = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    pixels = shade.load()
    for y in range(H):
        top = max(0.0, 1.0 - y / (245 * S))
        bottom = max(0.0, (y - 340 * S) / (160 * S))
        for x in range(W):
            left = max(0.0, 1.0 - x / (500 * S))
            alpha = int(min(238, 175 * top + 205 * bottom + 45 * left))
            pixels[x, y] = (3, 9, 14, alpha)
    base = Image.alpha_composite(base, shade)
    draw = ImageDraw.Draw(base)

    white = (246, 249, 247, 255)
    soft = (199, 216, 214, 255)
    teal = (72, 224, 201, 255)
    pink = (255, 70, 112, 255)

    draw.rectangle(xy((48, 44, 104, 50)), fill=pink)
    draw.text(
        xy((46, 61)), "CA-VAL-AIM", font=font("BigShoulders-Bold.ttf", 78), fill=white
    )
    draw.text(
        xy((51, 153)),
        "TRAIN. MEASURE. IMPROVE.",
        font=font("BricolageGrotesque-Bold.ttf", 18),
        fill=teal,
    )
    draw.text(
        xy((50, 405)),
        "FREE FAN-MADE AIM TRAINER",
        font=font("BricolageGrotesque-Bold.ttf", 15),
        fill=white,
    )
    draw.line(xy((50, 435, 580, 435)), fill=(120, 158, 157, 150), width=S)
    draw.text(
        xy((50, 454)),
        "400+ DRILLS  ·  13 MAPS  ·  LOCAL COACH",
        font=font("BricolageGrotesque-Bold.ttf", 12),
        fill=soft,
    )

    output.parent.mkdir(parents=True, exist_ok=True)
    review.parent.mkdir(parents=True, exist_ok=True)
    final = base.convert("RGB").resize((630, 500), Image.Resampling.LANCZOS)
    final.save(output, optimize=True)
    final.save(review, quality=74, optimize=True)
    if review.stat().st_size >= 400_000:
        raise RuntimeError(f"Review JPEG exceeds 400 KB: {review}")
    print(output)
    print(f"{review} ({review.stat().st_size} bytes)")


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Build a clean cinematic CA-VAL-AIM cover candidate."
    )
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--review", type=Path, required=True)
    args = parser.parse_args()
    make_cover(args.source, args.output, args.review)


if __name__ == "__main__":
    main()
