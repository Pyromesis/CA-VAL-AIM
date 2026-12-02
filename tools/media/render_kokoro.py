from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np
import soundfile as sf
from kokoro_onnx import Kokoro

ROOT = Path(__file__).resolve().parents[2]
STORE = ROOT / "dist-store" / "audio"


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--preview", action="store_true")
    parser.add_argument("--voice", default="af_heart")
    parser.add_argument("--speed", type=float, default=0.95)
    args = parser.parse_args()
    lines = json.loads(
        (ROOT / "tools" / "media" / "voice-lines.json").read_text(encoding="utf-8")
    )
    kokoro = Kokoro(
        str(ROOT / "tools" / "media" / "models" / "kokoro-v1.0.fp16.onnx"),
        str(ROOT / "tools" / "media" / "models" / "voices-v1.0.bin"),
    )
    if args.preview:
        for voice in ("af_heart", "af_bella"):
            samples, rate = kokoro.create(
                lines[1]["text"], voice=voice, speed=args.speed, lang="en-us"
            )
            if rate != 24000 or not np.isfinite(samples).all() or len(samples) < 1000:
                raise RuntimeError(f"Invalid Kokoro output for {voice}")
            path = STORE / f"preview_{voice}.wav"
            sf.write(path, samples, rate)
            print(f"{voice}: {path} ({len(samples) / rate:.2f}s)")
        return
    output = STORE / args.voice
    output.mkdir(parents=True, exist_ok=True)
    for index, line in enumerate(lines, 1):
        samples, rate = kokoro.create(
            line["text"], voice=args.voice, speed=args.speed, lang="en-us"
        )
        if rate != 24000 or not np.isfinite(samples).all() or len(samples) < 1000:
            raise RuntimeError(f"Invalid Kokoro output for {line['id']}")
        path = output / f"{index:02}_{line['id']}.wav"
        sf.write(path, samples, rate)
        print(f"{args.voice}: {path.name} ({len(samples) / rate:.2f}s)")


if __name__ == "__main__":
    main()
