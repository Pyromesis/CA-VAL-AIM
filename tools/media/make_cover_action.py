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


def crop_action(image: Image.Image) -> Image.Image:
    # A tighter full-frame action crop, not a graphic background.
    crop_h = (
        int(source_height * 0.92) if (source_height := image.height) else image.height
    )
    crop_w = int(crop_h * (W / H))
    cx, cy = image.width // 2, int(image.height * 0.52)
    left = max(0, min(image.width - crop_w, cx - crop_w // 2))
    top = max(0, min(image.height - crop_h, cy - crop_h // 2))
    return image.crop((left, top, left + crop_w, top + crop_h)).resize(
        (W, H), Image.Resampling.LANCZOS
    )


def make(source_path: Path, echo_path: Path | None, output: Path, review: Path) -> None:
    source = Image.open(source_path).convert("RGB")
    action = crop_action(source)
    action = ImageEnhance.Color(action).enhance(1.22)
    action = ImageEnhance.Contrast(action).enhance(1.16)
    action = action.filter(
        ImageFilter.UnsharpMask(radius=1.2 * S, percent=85, threshold=3)
    ).convert("RGBA")

    if echo_path:
        # A faint real-frame echo reinforces the flick without inventing gameplay.
        echo = crop_action(Image.open(echo_path).convert("RGB")).convert("RGBA")
        echo.putalpha(34)
        shifted = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        shifted.alpha_composite(echo, (22 * S, 0))
        action = Image.alpha_composite(action, shifted)

    # Speed accents radiate away from the action; they are not a backdrop or HUD.
    accents = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ad = ImageDraw.Draw(accents)
    cx, cy = 355 * S, 222 * S
    for index, angle in enumerate((-40, -31, -23, -16, 12, 20, 29, 38)):
        radians = math.radians(angle)
        x1 = cx + int(math.cos(radians) * 145 * S)
        y1 = cy + int(math.sin(radians) * 145 * S)
        x2 = cx + int(math.cos(radians) * 390 * S)
        y2 = cy + int(math.sin(radians) * 390 * S)
        color = (72, 224, 201, 55) if index % 2 else (255, 70, 112, 65)
        ad.line((x1, y1, x2, y2), fill=color, width=(2 if index % 2 else 3) * S)
    action = Image.alpha_composite(action, accents)

    # Only local contrast behind the essential words; gameplay fills the cover.
    shade = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    sp = shade.load()
    for y in range(H):
        top_alpha = max(0.0, 1.0 - y / (190 * S)) * 125
        bottom_alpha = max(0.0, (y - 390 * S) / (110 * S)) * 155
        for x in range(W):
            sp[x, y] = (0, 0, 0, int(min(210, top_alpha + bottom_alpha)))
    action = Image.alpha_composite(action, shade)
    d = ImageDraw.Draw(action)
    white = (247, 250, 249, 255)
    teal = (72, 224, 201, 255)
    pink = (255, 70, 112, 255)

    title_font = font("BigShoulders-Bold.ttf", 86)
    d.text(
        xy((35, 34)),
        "CA-VAL-AIM",
        font=title_font,
        fill=(0, 0, 0, 230),
        stroke_width=4 * S,
        stroke_fill=(0, 0, 0, 230),
    )
    d.text(
        xy((32, 28)),
        "CA-VAL-AIM",
        font=title_font,
        fill=white,
        stroke_width=S,
        stroke_fill=white,
    )
    d.rectangle(xy((38, 123, 282, 128)), fill=pink)
    d.text(
        xy((38, 140)),
        "FLICK. LEARN. REPEAT.",
        font=font("BricolageGrotesque-Bold.ttf", 19),
        fill=teal,
        stroke_width=S,
        stroke_fill=(0, 0, 0, 180),
    )
    d.text(
        xy((38, 447)),
        "400+ DRILLS  ·  13 MAPS  ·  LOCAL COACH",
        font=font("BricolageGrotesque-Bold.ttf", 14),
        fill=white,
        stroke_width=2 * S,
        stroke_fill=(0, 0, 0, 220),
    )
    d.text(
        xy((478, 470)),
        "FREE FAN-MADE",
        font=font("BricolageGrotesque-Bold.ttf", 10),
        fill=pink,
        stroke_width=S,
        stroke_fill=(0, 0, 0, 200),
    )

    final = action.convert("RGB").resize((630, 500), Image.Resampling.LANCZOS)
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
        description="Create a full-frame flick-action cover candidate."
    )
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--echo", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--review", type=Path, required=True)
    args = parser.parse_args()
    make(args.source, args.echo, args.output, args.review)


if __name__ == "__main__":
    main()
