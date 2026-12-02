from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "docs/screenshots/v2.17"
OUT = ROOT / ".tmp-selftest/ui-final/gallery-sheet.jpg"
OUT.parent.mkdir(parents=True, exist_ok=True)
files = sorted(SOURCE.glob("*.jpg"))
if len(files) != 12:
    raise RuntimeError(f"Expected 12 gallery JPEGs, found {len(files)}")
font = ImageFont.truetype(
    str(ROOT / "tools/media/fonts/BricolageGrotesque-Bold.ttf"), 14
)
sheet = Image.new("RGB", (1280, 3 * 204), (5, 12, 20))
draw = ImageDraw.Draw(sheet)
for index, path in enumerate(files):
    x, y = (index % 4) * 320, (index // 4) * 204
    image = Image.open(path).convert("RGB").resize((320, 180), Image.Resampling.LANCZOS)
    sheet.paste(image, (x, y))
    draw.text((x + 6, y + 183), path.name, font=font, fill=(72, 224, 201))
sheet.save(OUT, quality=74, optimize=True)
if OUT.stat().st_size >= 400_000:
    raise RuntimeError(f"Gallery sheet exceeds 400 KB: {OUT}")
print(OUT, OUT.stat().st_size)
