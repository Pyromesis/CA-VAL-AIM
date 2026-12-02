from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
STORE = ROOT / "dist-store"
VOICE = "af_heart"
timeline = json.loads(
    (STORE / "audio" / VOICE / "timeline.json").read_text(encoding="utf-8")
)


def media(path: Path) -> str:
    return path.resolve().relative_to(ROOT.resolve()).as_posix()


def clip(section: dict, start: float = 0.0, end: float | None = None) -> dict:
    duration = section["end"] - section["start"] if end is None else end
    return {
        "src": media(STORE / "clips" / section["clip"]),
        "in": start,
        "out": duration,
    }


sections = timeline["sections"]
clips = []
for section in sections:
    if section["id"] == "maps":
        clips.append(clip(section, end=3.2))
        extra = dict(section)
        extra["clip"] = "04b_angleclear.avi"
        clips.append(clip(extra, end=section["end"] - section["start"] - 3.2))
    else:
        clips.append(clip(section))

labels = {
    "intro": ("FREE FAN-MADE TRAINER", "MEASURABLE PROGRESS"),
    "drills": ("403 FOCUSED DRILLS", "SPEED · PRECISION · CONTROL"),
    "maps": ("13 DETAILED MAPS", "ANGLE CLEAR · DEATHMATCH"),
    "mechanics": ("MECHANICS", "LEARN THE FUNDAMENTALS"),
    "coach": ("YOUR COACH", "8 SKILLS · REAL EVIDENCE"),
    "ai": ("NEW AI SECTION", "TASKS · TIMED PLAYLISTS"),
    "sensitivity": ("MATCHED A/B TESTS", "RESULTS, NOT GUESSES"),
    "rewind": ("3D REWIND", "REVIEW · LEARN · REPEAT"),
}
graphics = [
    {
        "template": "title",
        "title": "CA-VAL-AIM",
        "subtitle": "TRAIN THE WAY YOU FIGHT",
        "start": 0,
        "end": sections[0]["end"],
    },
]
graphics.append(
    {
        "template": "title",
        "title": "ONE TRAINER. ONE PLAN.",
        "subtitle": "BETTER MECHANICS · FREE ON ITCH.IO",
        "start": sections[-1]["start"],
        "end": sections[-1]["end"],
    }
)
project = {
    "output": media(STORE / "CA-VAL-AIM-trailer.mp4"),
    "frame": {"aspect": "16:9", "width": 1920, "fps": 60},
    "clips": clips,
    "transition": {"type": "none"},
    "captions": {
        "srt": media(STORE / f"subtitles_{VOICE}.srt"),
        "font": "Bahnschrift",
        "size": 20,
        "position": "bottom",
        "box": True,
        "max_lines": 2,
        "animate": "fade",
    },
    "graphics": graphics,
    "audio": {
        "replace": media(STORE / "audio" / VOICE / "narration.wav"),
        "voice": "light",
        "music": media(STORE / "audio" / "music.wav"),
        "music_volume": -18,
        "duck": True,
        "music_fade_out": 2.5,
        "stereo": True,
    },
    "loudness": {"lufs": -14, "tp": -1},
    "export": {"preset": "youtube", "normalize": True},
    "check": {"platform": "youtube", "content": True},
    "chapters": [
        {"at": section["start"], "title": section["id"].upper()} for section in sections
    ],
}
path = ROOT / "tools" / "media" / "trailer-project.json"
path.write_text(json.dumps(project, indent=2), encoding="utf-8")
print(f"Wrote {path} with {len(clips)} clips and {len(graphics)} title overlays")
