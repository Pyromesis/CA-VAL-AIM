from __future__ import annotations

import argparse
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
parser = argparse.ArgumentParser()
parser.add_argument("source", type=Path)
parser.add_argument("output", type=Path)
args = parser.parse_args()
image = Image.open(args.source).convert("RGB")
scale = 960 / image.width
image = image.resize((960, int(image.height * scale)), Image.Resampling.LANCZOS)
draw = ImageDraw.Draw(image, "RGBA")
font = ImageFont.truetype(
    str(ROOT / "tools/media/fonts/BricolageGrotesque-Bold.ttf"), 15
)
for x in (0, 300, 600, 900, 1200, 1500, 1800):
    sx = int(x * scale)
    draw.line((sx, 0, sx, image.height), fill=(255, 70, 112, 180), width=1)
    draw.rectangle((sx + 3, 3, sx + 73, 25), fill=(0, 0, 0, 180))
    draw.text((sx + 6, 5), f"x={x}", font=font, fill=(255, 255, 255, 255))
args.output.parent.mkdir(parents=True, exist_ok=True)
image.save(args.output, quality=75, optimize=True)
if args.output.stat().st_size >= 400_000:
    raise RuntimeError("Guide exceeds 400 KB")
print(args.output, args.output.stat().st_size)
