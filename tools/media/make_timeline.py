from __future__ import annotations

import argparse
import json
from pathlib import Path
import wave

ROOT = Path(__file__).resolve().parents[2]
STORE = ROOT / "dist-store"
AUDIO = STORE / "audio"
LINES = json.loads(
    (ROOT / "tools" / "media" / "voice-lines.json").read_text(encoding="utf-8")
)


def timestamp(seconds: float) -> str:
    millis = round(seconds * 1000)
    hours, millis = divmod(millis, 3_600_000)
    minutes, millis = divmod(millis, 60_000)
    secs, millis = divmod(millis, 1000)
    return f"{hours:02}:{minutes:02}:{secs:02},{millis:03}"


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--voice-dir", default="lines")
    args = parser.parse_args()
    voice_dir = AUDIO / args.voice_dir
    sections = []
    narration_parts = []
    params = None
    cursor = 0.0
    for index, line in enumerate(LINES, 1):
        path = voice_dir / f"{index:02}_{line['id']}.wav"
        with wave.open(str(path), "rb") as source:
            current = source.getparams()
            signature = (current.nchannels, current.sampwidth, current.framerate)
            if params is None:
                params = current
            elif signature != (params.nchannels, params.sampwidth, params.framerate):
                raise RuntimeError(f"Voice format differs in {path.name}")
            frames = source.readframes(source.getnframes())
            duration = source.getnframes() / source.getframerate()
        narration_start = cursor + 0.25
        narration_end = narration_start + duration
        section_end = narration_end + (2.0 if index == len(LINES) else 0.35)
        sections.append(
            {
                "id": line["id"],
                "clip": f"{index:02}_{line['id']}.avi",
                "start": round(cursor, 3),
                "end": round(section_end, 3),
                "narration_start": round(narration_start, 3),
                "narration_end": round(narration_end, 3),
                "text": line["text"],
            }
        )
        narration_parts.append((cursor, frames))
        cursor = section_end
    if params is None:
        raise RuntimeError("No voice lines found")
    with wave.open(str(voice_dir / "narration.wav"), "wb") as output:
        output.setparams(params)
        position = 0
        for start, frames in narration_parts:
            target = round(start * params.framerate)
            if target < position:
                raise RuntimeError("Overlapping narration")
            output.writeframes(
                b"\0" * (target - position) * params.sampwidth * params.nchannels
            )
            output.writeframes(frames)
            position = target + len(frames) // (params.sampwidth * params.nchannels)
        target = round(cursor * params.framerate)
        output.writeframes(
            b"\0" * (target - position) * params.sampwidth * params.nchannels
        )
    timeline = {
        "width": 1920,
        "height": 1080,
        "fps": 60,
        "duration": round(cursor, 3),
        "sections": sections,
    }
    (voice_dir / "timeline.json").write_text(
        json.dumps(timeline, indent=2), encoding="utf-8"
    )
    cues = []
    for index, section in enumerate(sections, 1):
        cues.extend(
            (
                str(index),
                f"{timestamp(section['narration_start'])} --> {timestamp(section['narration_end'])}",
                section["text"],
                "",
            )
        )
    suffix = "" if args.voice_dir == "lines" else f"_{args.voice_dir}"
    (STORE / f"subtitles{suffix}.srt").write_text("\n".join(cues), encoding="utf-8")
    (STORE / f"voice-script{suffix}.txt").write_text(
        "\n\n".join(section["text"] for section in sections) + "\n", encoding="utf-8"
    )
    print(
        f"Timeline: {len(sections)} sections, {cursor:.3f}s, narration and English SRT written"
    )


if __name__ == "__main__":
    main()
