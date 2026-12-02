from __future__ import annotations

from pathlib import Path
import shutil

import numpy as np
from PIL import Image, ImageDraw, ImageEnhance, ImageFont

ROOT = Path(__file__).resolve().parents[2]
DESKTOP = Path(r"C:\Users\berna\OneDrive\Desktop\CA-VAL-AIM-itch.io")
SOURCE = ROOT / ".tmp-selftest" / "youtube-flick.jpg"
OUT = DESKTOP / "CA-VAL-AIM-youtube-thumbnail.png"
REVIEW = ROOT / ".tmp-selftest" / "youtube-thumbnail-review.jpg"
FONTS = ROOT / "tools" / "media" / "fonts"

image = Image.open(SOURCE).convert("RGB").resize((1280, 720), Image.Resampling.LANCZOS)
image = ImageEnhance.Color(image).enhance(1.14)
image = ImageEnhance.Contrast(image).enhance(1.08)
base = image.convert("RGBA")

# Cinematic contrast: preserve the real flick while giving the headline a quiet field.
shade = np.zeros((720, 1280, 4), dtype=np.uint8)
for x in range(1280):
    left = max(0.0, 1.0 - x / 920.0)
    alpha = int(235 * left**1.35 + 35)
    shade[:, x, 3] = np.minimum(245, alpha)
shade[:, :, 2] = 8
base = Image.alpha_composite(base, Image.fromarray(shade, "RGBA"))
bottom = Image.new("RGBA", base.size)
draw = ImageDraw.Draw(bottom)
for y in range(460, 720):
    draw.line((0, y, 1280, y), fill=(4, 10, 16, min(220, int((y - 460) * 0.85))))
base = Image.alpha_composite(base, bottom)
draw = ImageDraw.Draw(base)

display = FONTS / "BigShoulders-Bold.ttf"
body = FONTS / "BricolageGrotesque-Bold.ttf"
small = FONTS / "ArsenalSC-Regular.ttf"


def font(path: Path, size: int) -> ImageFont.FreeTypeFont:
    return ImageFont.truetype(str(path), size)


# Measured impact: one focal gesture, disciplined accents, no stock imagery.
draw.rectangle((0, 0, 12, 720), fill=(255, 70, 85, 255))
draw.rounded_rectangle((48, 34, 348, 78), radius=8, fill=(255, 70, 85, 255))
draw.text((64, 43), "FREE FAN-MADE TRAINER", font=font(small, 24), fill="white")
draw.text((48, 106), "CA-VAL-AIM", font=font(body, 34), fill=(72, 224, 201, 255))

# Large title remains readable at YouTube's smallest result size.
draw.text(
    (44, 148),
    "FIX YOUR",
    font=font(display, 142),
    fill=(245, 247, 250, 255),
    stroke_width=2,
    stroke_fill=(4, 10, 16, 220),
)
draw.rounded_rectangle((38, 288, 394, 454), radius=10, fill=(255, 70, 85, 245))
draw.text(
    (54, 270),
    "AIM",
    font=font(display, 202),
    fill=(255, 255, 255, 255),
    stroke_width=2,
    stroke_fill=(4, 10, 16, 180),
)
draw.text(
    (48, 486),
    "400+ DRILLS  •  13 MAPS",
    font=font(body, 40),
    fill=(255, 210, 64, 255),
    stroke_width=1,
    stroke_fill=(4, 10, 16, 200),
)
draw.text(
    (50, 546), "3D REWIND  +  AI COACH", font=font(body, 27), fill=(229, 238, 242, 255)
)
draw.rounded_rectangle((48, 614, 198, 668), radius=10, fill=(255, 210, 64, 255))
draw.text((76, 621), "FREE", font=font(display, 48), fill=(10, 20, 28, 255))

# A broken reticle emphasizes the decisive instant without hiding the real target.
cx, cy, radius = 966, 344, 112
for start, end in ((8, 78), (98, 168), (188, 258), (278, 348)):
    draw.arc(
        (cx - radius, cy - radius, cx + radius, cy + radius),
        start=start,
        end=end,
        fill=(255, 70, 85, 235),
        width=4,
    )
draw.line((cx - 138, cy, cx - 92, cy), fill=(255, 70, 85, 235), width=4)
draw.line((cx + 92, cy, cx + 138, cy), fill=(255, 70, 85, 235), width=4)
draw.line((cx, cy - 138, cx, cy - 92), fill=(255, 70, 85, 235), width=4)
draw.line((cx, cy + 92, cx, cy + 138), fill=(255, 70, 85, 235), width=4)
draw.text(
    (928, 638), "PLAY WITH PURPOSE", font=font(small, 25), fill=(229, 238, 242, 255)
)

DESKTOP.mkdir(parents=True, exist_ok=True)
base.convert("RGB").save(OUT, optimize=True)
base.convert("RGB").save(REVIEW, quality=74, optimize=True)
if REVIEW.stat().st_size >= 400_000:
    raise RuntimeError(f"Review JPEG exceeds 400 KB: {REVIEW}")

TITLE = "CA-VAL-AIM — Fix Your Aim | Free VALORANT Trainer"
DESCRIPTION = """Train the way you fight.

CA-VAL-AIM is a free, fan-made Windows trainer for VALORANT, built to turn practice into measurable progress. Explore 400+ focused drills across 13 detailed maps, review real telemetry and build a practice plan around your own weaknesses.

WHAT'S IN THE TRAILER
• Flicking, precision, tracking, movement, peeks and Angle Clear drills
• An eight-skill Coach profile with evidence and focused practice
• Optional AI-assisted tasks and real timed playlists
• Matched A/B sensitivity testing
• 3D Rewind to review engagements and retry with purpose

DOWNLOAD CA-VAL-AIM 2.17.0 — FREE
https://ca-next-project.itch.io/ca-val-aim

GitHub Release and source code:
https://github.com/Pyromesis/CA-VAL-AIM/releases/tag/v2.17.0
https://github.com/Pyromesis/CA-VAL-AIM

CHAPTERS
00:00 Train the way you fight
00:02 A free fan-made trainer
00:09 400+ focused drills
00:15 13 detailed maps
00:21 Mechanics with measurable feedback
00:26 Your eight-skill Coach
00:34 Optional AI tasks and timed playlists
00:42 Matched A/B sensitivity testing
00:49 3D Rewind
00:55 One trainer. One plan.

The local Coach works offline. AI analysis is optional and requires your own provider configuration or an explicitly downloaded local model. No API keys are bundled. Other FPS choices express training intent only; CA-VAL-AIM does not import or simulate those games.

Support: ca.next.project@gmail.com
CA-VAL-AIM is free and open source. It is not affiliated with, endorsed by, or sponsored by Riot Games. VALORANT and Riot Games are trademarks of Riot Games, Inc.

#CAVALAIM #AimTraining #VALORANT #FPS #AimCoach #Gaming
"""
TAGS = "CA-VAL-AIM, aim trainer, VALORANT trainer, VALORANT aim training, aim coach, flick training, tracking training, FPS mechanics, 3D rewind, sensitivity test, free aim trainer"
(DESKTOP / "CA-VAL-AIM-youtube-title.txt").write_text(TITLE + "\n", encoding="utf-8")
(DESKTOP / "CA-VAL-AIM-youtube-description.txt").write_text(
    DESCRIPTION, encoding="utf-8"
)
(DESKTOP / "CA-VAL-AIM-youtube-upload-guide.md").write_text(
    "# YouTube upload details\n\n"
    f"## Title\n{TITLE}\n\n"
    f"## Description\n{DESCRIPTION}\n\n"
    f"## Tags\n{TAGS}\n\n"
    "## Files\n"
    "- Video: `CA-VAL-AIM-trailer.mp4`\n"
    "- Thumbnail: `CA-VAL-AIM-youtube-thumbnail.png` (1280×720)\n"
    "- Optional English subtitles: `CA-VAL-AIM-trailer.en.srt`\n\n"
    "The thumbnail uses the approved real flick at 5.75 seconds. No upload or metadata change has been performed.\n",
    encoding="utf-8",
)
(DESKTOP / "CA-VAL-AIM-youtube-thumbnail-design.md").write_text(
    (ROOT / "tools" / "media" / "cover-design.md").read_text(encoding="utf-8"),
    encoding="utf-8",
)
for name in (
    "CA-VAL-AIM-youtube-thumbnail.png",
    "CA-VAL-AIM-youtube-title.txt",
    "CA-VAL-AIM-youtube-description.txt",
    "CA-VAL-AIM-youtube-upload-guide.md",
    "CA-VAL-AIM-youtube-thumbnail-design.md",
):
    shutil.copy2(DESKTOP / name, ROOT / "dist-store" / name)

print(OUT)
print(DESKTOP / "CA-VAL-AIM-youtube-description.txt")
print(REVIEW, REVIEW.stat().st_size)
