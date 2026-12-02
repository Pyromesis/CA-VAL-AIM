from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / ".tmp-selftest/ui-final"
FONT = ImageFont.truetype(
    str(ROOT / "tools/media/fonts/BricolageGrotesque-Bold.ttf"), 16
)
GROUPS = [
    (
        "onboarding-sheet.jpg",
        [
            f"onboarding-step{step}-{window}_0.jpg"
            for window in ("1280x720", "1600x900")
            for step in (0, 1, 2)
        ],
        3,
    ),
    (
        "menu-settings-sheet.jpg",
        [
            f"{name}-{window}_0.jpg"
            for window in ("1280x720", "1600x900")
            for name in ("menu", "settings-local")
        ],
        2,
    ),
]

for output_name, filenames, columns in GROUPS:
    rows = (len(filenames) + columns - 1) // columns
    sheet = Image.new("RGB", (columns * 640, rows * 388), (5, 12, 20))
    draw = ImageDraw.Draw(sheet)
    for index, filename in enumerate(filenames):
        x, y = (index % columns) * 640, (index // columns) * 388
        image = (
            Image.open(SOURCE / filename)
            .convert("RGB")
            .resize((640, 360), Image.Resampling.LANCZOS)
        )
        sheet.paste(image, (x, y))
        draw.text((x + 8, y + 362), filename, font=FONT, fill=(72, 224, 201))
    destination = SOURCE / output_name
    sheet.save(destination, quality=74, optimize=True)
    if destination.stat().st_size >= 400_000:
        raise RuntimeError(f"Review sheet exceeds 400 KB: {destination}")
    print(destination, destination.stat().st_size)
