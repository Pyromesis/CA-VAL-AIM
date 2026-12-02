from __future__ import annotations

import argparse
import json
import subprocess
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
FFMPEG = ROOT / "tools/media/ffmpeg-full/ffmpeg-9.1-essentials_build/bin/ffmpeg.exe"


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Select the strongest real flick frame from a cinematic capture."
    )
    parser.add_argument("source", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    source = args.source.resolve()
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    width, height = 240, 135
    raw = subprocess.run(
        [
            str(FFMPEG),
            "-v",
            "error",
            "-i",
            str(source),
            "-vf",
            f"scale={width}:{height},format=gray",
            "-f",
            "rawvideo",
            "-",
        ],
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        check=True,
    ).stdout
    frames = np.frombuffer(raw, dtype=np.uint8).reshape((-1, height, width))
    differences = np.zeros(len(frames), dtype=np.float32)
    differences[1:] = np.mean(
        np.abs(frames[1:].astype(np.int16) - frames[:-1].astype(np.int16)), axis=(1, 2)
    )
    differences[: 3 * 60] = -1
    differences[12 * 60 :] = -1

    selected = []
    for _ in range(6):
        frame = int(np.argmax(differences))
        if differences[frame] < 0:
            break
        selected.append(frame)
        differences[max(0, frame - 24) : min(len(frames), frame + 25)] = -1
    if not selected:
        raise RuntimeError("No active flick frames found")

    records = []
    thumbs = []
    for rank, frame in enumerate(selected):
        seconds = frame / 60
        destination = out / (
            "flick-action.jpg" if rank == 0 else f"alternate-{rank + 1}.jpg"
        )
        subprocess.run(
            [
                str(FFMPEG),
                "-v",
                "error",
                "-y",
                "-ss",
                f"{seconds:.6f}",
                "-i",
                str(source),
                "-frames:v",
                "1",
                "-q:v",
                "3",
                str(destination),
            ],
            check=True,
        )
        image = Image.open(destination).convert("RGB")
        image.save(destination, quality=75, optimize=True)
        records.append(
            {
                "rank": rank + 1,
                "frame": frame,
                "seconds": seconds,
                "motion": float(
                    np.mean(
                        np.abs(
                            frames[frame].astype(np.int16)
                            - frames[frame - 1].astype(np.int16)
                        )
                    )
                ),
            }
        )
        thumbs.append((seconds, image.resize((384, 216), Image.Resampling.LANCZOS)))

    best = selected[0]
    subprocess.run(
        [
            str(FFMPEG),
            "-v",
            "error",
            "-y",
            "-ss",
            f"{(best - 1) / 60:.6f}",
            "-i",
            str(source),
            "-frames:v",
            "1",
            "-q:v",
            "3",
            str(out / "flick-echo.jpg"),
        ],
        check=True,
    )
    Image.open(out / "flick-echo.jpg").convert("RGB").save(
        out / "flick-echo.jpg", quality=75, optimize=True
    )

    sheet = Image.new("RGB", (384 * 3, 242 * 2), (5, 12, 20))
    draw = ImageDraw.Draw(sheet)
    font = ImageFont.truetype(
        str(ROOT / "tools/media/fonts/BricolageGrotesque-Bold.ttf"), 15
    )
    for index, (seconds, thumb) in enumerate(thumbs):
        x, y = (index % 3) * 384, (index // 3) * 242
        sheet.paste(thumb, (x, y))
        draw.text(
            (x + 8, y + 219),
            f"#{index + 1}  {seconds:.3f}s",
            font=font,
            fill=(72, 224, 201),
        )
    sheet.save(out / "flick-candidates.jpg", quality=74, optimize=True)
    (out / "selection.json").write_text(
        json.dumps({"source": str(source), "selected": records}, indent=2),
        encoding="utf-8",
    )
    if (out / "flick-action.jpg").stat().st_size >= 400_000 or (
        out / "flick-candidates.jpg"
    ).stat().st_size >= 400_000:
        raise RuntimeError("Review JPEG exceeds 400 KB")
    print(out / "flick-action.jpg")
    print(out / "flick-candidates.jpg")


if __name__ == "__main__":
    main()
