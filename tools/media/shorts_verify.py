from __future__ import annotations

import argparse
import hashlib
import json
import math
import re
import subprocess
import sys
import wave
from array import array
from fractions import Fraction
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MEDIA = ROOT / "tools" / "media"
CONFIG_PATH = MEDIA / "shorts_campaign.json"
OUT = ROOT / "dist-store" / "campaign"
WORK = OUT / "_work"
REVIEW = ROOT / ".tmp-selftest" / "campaign"
FFMPEG = MEDIA / "ffmpeg-full" / "ffmpeg-9.1-essentials_build" / "bin" / "ffmpeg.exe"
FFPROBE = MEDIA / "ffmpeg-full" / "ffmpeg-9.1-essentials_build" / "bin" / "ffprobe.exe"


def run(command: list[object]) -> subprocess.CompletedProcess[str]:
    result = subprocess.run(
        [str(part) for part in command],
        cwd=ROOT,
        text=True,
        encoding="utf-8",
        errors="replace",
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )
    if result.returncode:
        raise RuntimeError(
            f"Command failed: {' '.join(str(part) for part in command)}\n{result.stderr[-5000:]}"
        )
    return result


def probe(path: Path) -> dict:
    result = run(
        [
            FFPROBE,
            "-v",
            "error",
            "-show_streams",
            "-show_format",
            "-of",
            "json",
            path,
        ]
    )
    return json.loads(result.stdout)


def loudness(path: Path) -> dict[str, float]:
    result = run(
        [
            FFMPEG,
            "-hide_banner",
            "-nostats",
            "-i",
            path,
            "-map",
            "0:a:0",
            "-af",
            "loudnorm=I=-14:TP=-1.5:LRA=11:print_format=json",
            "-f",
            "null",
            "NUL",
        ]
    )
    matches = re.findall(r"\{\s*\"input_i\".*?\}", result.stderr, flags=re.DOTALL)
    if not matches:
        raise RuntimeError(f"Could not parse final loudness for {path}")
    values = json.loads(matches[-1])
    return {
        key: float(value)
        for key, value in values.items()
        if key != "normalization_type"
    }


def stream_of(probe_data: dict, kind: str) -> dict:
    matches = [
        stream for stream in probe_data["streams"] if stream["codec_type"] == kind
    ]
    if len(matches) != 1:
        raise AssertionError(
            f"Expected exactly one {kind} stream, found {len(matches)}"
        )
    return matches[0]


def pcm_scene_peaks(path: Path) -> dict:
    """Measure each four-second scene independently in a work-only PCM s16 stem."""
    with wave.open(str(path), "rb") as audio:
        channels = audio.getnchannels()
        rate = audio.getframerate()
        frames = audio.getnframes()
        if audio.getsampwidth() != 2:
            raise ValueError(f"Expected PCM s16 samples: {path}")
        samples = array("h")
        samples.frombytes(audio.readframes(frames))
    if sys.byteorder != "little":
        samples.byteswap()
    scene_stride = 4 * rate * channels
    peaks = []
    for scene in range(5):
        segment = samples[scene * scene_stride : (scene + 1) * scene_stride]
        peak = max((abs(value) for value in segment), default=0)
        peaks.append(20 * math.log10(peak / 32_768) if peak else -120.0)
    return {
        "duration_seconds": frames / rate,
        "sample_rate": rate,
        "channels": channels,
        "scene_peak_db": peaks,
    }


def check_srt(path: Path) -> int:
    text = path.read_text(encoding="utf-8")
    blocks = [block for block in re.split(r"\r?\n\r?\n", text.strip()) if block.strip()]
    previous_end = -1.0
    for expected, block in enumerate(blocks, 1):
        lines = block.splitlines()
        assert int(lines[0]) == expected, f"Unexpected SRT cue number in {path}"
        match = re.fullmatch(
            r"(\d{2}):(\d{2}):(\d{2}),(\d{3}) --> (\d{2}):(\d{2}):(\d{2}),(\d{3})",
            lines[1],
        )
        assert match, f"Invalid SRT timing in {path}"
        values = [int(value) for value in match.groups()]
        start = values[0] * 3600 + values[1] * 60 + values[2] + values[3] / 1000
        end = values[4] * 3600 + values[5] * 60 + values[6] + values[7] / 1000
        assert start >= previous_end and end > start and end <= 20.0
        assert 1 <= len(lines[2:]) <= 2, f"Unsafe caption line count in {path}"
        previous_end = end
    return len(blocks)


def verify_video(video: dict) -> dict:
    stem = Path(video["filename"]).stem
    path = OUT / video["filename"]
    srt = OUT / f"{stem}.srt"
    sheet = REVIEW / f"{stem}-sheet.jpg"
    work = WORK / stem
    work.mkdir(parents=True, exist_ok=True)
    assert path.exists() and path.stat().st_size > 100_000, (
        f"Missing or empty video: {path}"
    )
    assert srt.exists(), f"Missing SRT: {srt}"
    probe_data = probe(path)
    (work / "final-probe.json").write_text(
        json.dumps(probe_data, indent=2), encoding="utf-8"
    )
    video_stream = stream_of(probe_data, "video")
    audio_stream = stream_of(probe_data, "audio")
    subtitle_stream = stream_of(probe_data, "subtitle")
    duration = float(probe_data["format"]["duration"])
    fps = float(Fraction(video_stream["avg_frame_rate"]))
    cue_count = check_srt(srt)
    decode = run(
        [
            FFMPEG,
            "-v",
            "error",
            "-i",
            path,
            "-map",
            "0:v:0",
            "-map",
            "0:a:0",
            "-f",
            "null",
            "NUL",
        ]
    )
    loud = loudness(path)
    (work / "final-loudness.json").write_text(
        json.dumps(loud, indent=2), encoding="utf-8"
    )
    work_audio = {
        "narration": pcm_scene_peaks(work / "narration.wav"),
        "voice": pcm_scene_peaks(work / "voice.wav"),
        "music_ducked": pcm_scene_peaks(work / "music-ducked.wav"),
    }
    checks = {
        "h264_video": video_stream["codec_name"] == "h264",
        "1080x1920": (video_stream["width"], video_stream["height"]) == (1080, 1920),
        "30_or_60_fps": fps in (30.0, 60.0),
        "duration_exactly_20_seconds": abs(duration - 20.0) <= 0.05,
        "video_stream_exactly_20_seconds_and_600_frames": abs(
            float(video_stream["duration"]) - 20.0
        )
        <= 0.05
        and int(video_stream.get("nb_frames", "0")) == 600,
        "yuv420p": video_stream["pix_fmt"] == "yuv420p",
        "aac_audio": audio_stream["codec_name"] == "aac",
        "stereo_48khz": audio_stream["sample_rate"] == "48000"
        and audio_stream["channels"] == 2,
        "english_audio": audio_stream.get("tags", {}).get("language") == "eng",
        "selectable_english_mov_text": subtitle_stream["codec_name"] == "mov_text"
        and subtitle_stream.get("tags", {}).get("language") == "eng",
        "five_cue_srt_sidecar": cue_count == 5,
        "decode_without_errors": not decode.stderr.strip(),
        "loudness_around_minus_14_lufs": -14.6 <= loud["input_i"] <= -13.4,
        "true_peak_at_or_below_minus_1_dbtp": loud["input_tp"] <= -1.0,
        "work_audio_exactly_20_seconds": all(
            abs(stem["duration_seconds"] - 20.0) <= 0.001
            for stem in work_audio.values()
        ),
        "voice_audible_in_every_scene": all(
            peak >= -45.0 for peak in work_audio["voice"]["scene_peak_db"]
        ),
        "music_audible_in_every_scene": all(
            peak >= -45.0 for peak in work_audio["music_ducked"]["scene_peak_db"]
        ),
        "jpeg_contact_sheet_under_400kb": sheet.exists()
        and sheet.suffix.lower() == ".jpg"
        and sheet.stat().st_size < 400_000,
    }
    return {
        "id": video["id"],
        "file": path.relative_to(ROOT).as_posix(),
        "srt": srt.relative_to(ROOT).as_posix(),
        "review_sheet": sheet.relative_to(ROOT).as_posix(),
        "bytes": path.stat().st_size,
        "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
        "srt_sha256": hashlib.sha256(srt.read_bytes()).hexdigest(),
        "duration_seconds": duration,
        "video": {
            "codec": video_stream["codec_name"],
            "width": video_stream["width"],
            "height": video_stream["height"],
            "fps": fps,
            "frames": int(video_stream.get("nb_frames", "0")),
            "pix_fmt": video_stream["pix_fmt"],
        },
        "audio": {
            "codec": audio_stream["codec_name"],
            "sample_rate": int(audio_stream["sample_rate"]),
            "channels": audio_stream["channels"],
            "integrated_lufs": loud["input_i"],
            "true_peak_dbtp": loud["input_tp"],
            "loudness_range_lu": loud["input_lra"],
        },
        "subtitle": {
            "codec": subtitle_stream["codec_name"],
            "language": subtitle_stream.get("tags", {}).get("language"),
            "srt_cues": cue_count,
        },
        "work_audio": work_audio,
        "checks": checks,
        "all_passed": all(checks.values()),
    }


def write_plan(config: dict, results: list[dict]) -> None:
    by_id = {result["id"]: result for result in results}
    lines = [
        "# CA-VAL-AIM — 10-day vertical video campaign",
        "",
        "Five finished English 9:16 videos for manual TikTok-style posting. This is a schedule and copy guide only; it contains no credentials and performs no upload or publishing action.",
        "",
        "## 10-day staggered schedule",
        "",
        "| Day | Date | Time | Video | Duration | CTA |",
        "|---:|---|---|---|---:|---|",
    ]
    for video in config["videos"]:
        if video["id"] not in by_id:
            continue
        result = by_id[video["id"]]
        schedule = video["schedule"]
        lines.append(
            f"| {schedule['day']} | {schedule['date']} | {schedule['time']} | `{video['filename']}` | "
            f"{result['duration_seconds']:.2f} s | {video['cta']} |"
        )
    lines.extend(
        [
            "",
            "All times are local to the person posting. Keep the staggered order so each topic has its own hook and follow-up.",
            "",
            "## Post copy by video",
            "",
        ]
    )
    for video in config["videos"]:
        if video["id"] not in by_id:
            continue
        result = by_id[video["id"]]
        lines.extend(
            [
                f"### {video['id']} — {video['topic']}",
                "",
                f"- **Filename:** `dist-store/campaign/{video['filename']}`",
                f"- **Subtitle sidecar:** `dist-store/campaign/{Path(video['filename']).stem}.srt`",
                f"- **Measured duration:** {result['duration_seconds']:.2f} seconds",
                f"- **CTA:** {video['cta']}",
                f"- **Post caption:** {video['post_caption']}",
                f"- **Hashtags:** {' '.join(video['hashtags'])}",
                "",
            ]
        )
    lines.extend(
        [
            "## Disclosure and production notes",
            "",
            "- Narration in all five videos is **locally synthesized** with the existing Kokoro FP16 runtime and the `af_heart` English voice. No cloud narration service is used.",
            "- **AI features are optional.** Video 02 presents optional AI-assisted focused tasks; the Coach evidence and training workflow do not require viewers to enable AI.",
            "- CA-VAL-AIM is a free, fan-made trainer and is **not affiliated with Riot Games**.",
            "- Video 05 uses actual first-run wizard captures for language, training intent and read-only VALORANT versus standard configuration, followed by real gameplay. Other FPS choices are presented as intent only.",
            "- Each MP4 includes burned English captions, a selectable English `mov_text` subtitle stream, and the matching `.srt` sidecar listed above.",
            "- Each video has a different original local cinematic-electronic arrangement (five BPM/seeds in `music/music-manifest.json`), ducked beneath narration. Final audio is stereo AAC at 48 kHz and normalized around −14 LUFS with true peak at or below −1 dBTP.",
            "",
            "## Measured delivery summary",
            "",
            "| File | Video | Audio | Integrated | True peak | Subtitles | Checks |",
            "|---|---|---|---:|---:|---|---|",
        ]
    )
    for video in config["videos"]:
        if video["id"] not in by_id:
            continue
        result = by_id[video["id"]]
        lines.append(
            f"| `{video['filename']}` | H.264 {result['video']['width']}×{result['video']['height']}, "
            f"{result['video']['fps']:.0f} fps | AAC stereo 48 kHz | {result['audio']['integrated_lufs']:.2f} LUFS | "
            f"{result['audio']['true_peak_dbtp']:.2f} dBTP | Burned + English mov_text + SRT | "
            f"{'PASS' if result['all_passed'] else 'FAIL'} |"
        )
    (OUT / "campaign-plan.md").write_text(
        "\n".join(lines) + "\n", encoding="utf-8", newline="\n"
    )


def write_report(results: list[dict], visual_reviewed: bool) -> None:
    lines = [
        "# Campaign verification",
        "",
        "Measured with the bundled FFmpeg 9.1 `ffprobe` full-stream probe, a complete H.264/AAC decode, SRT timing checks, and EBU R128 `loudnorm` analysis of each final AAC track.",
        "",
        f"Visual contact-sheet review: **{'completed' if visual_reviewed else 'pending'}**.",
        "",
        "| File | Duration | Size (MiB) | Frames | LUFS | dBTP | Result |",
        "|---|---:|---:|---:|---:|---:|---|",
    ]
    for result in results:
        lines.append(
            f"| `{Path(result['file']).name}` | {result['duration_seconds']:.3f} s | "
            f"{result['bytes'] / 1_048_576:.2f} | {result['video']['frames']} | "
            f"{result['audio']['integrated_lufs']:.2f} | {result['audio']['true_peak_dbtp']:.2f} | "
            f"{'PASS' if result['all_passed'] else 'FAIL'} |"
        )
    lines.extend(["", "## Individual checks", ""])
    for result in results:
        lines.append(f"### {Path(result['file']).name}")
        lines.append("")
        for name, passed in result["checks"].items():
            lines.append(f"- {'PASS' if passed else 'FAIL'} — `{name}`")
        lines.append("")
    (OUT / "verification.md").write_text(
        "\n".join(lines), encoding="utf-8", newline="\n"
    )


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Probe and verify all finished CA-VAL-AIM shorts."
    )
    parser.add_argument("--only", help="Comma-separated video IDs")
    parser.add_argument(
        "--visual-reviewed",
        action="store_true",
        help="Set only after inspecting the JPEG contact sheets",
    )
    args = parser.parse_args()
    config = json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
    only = set(args.only.split(",")) if args.only else None
    results = []
    for video in config["videos"]:
        if only and video["id"] not in only:
            continue
        result = verify_video(video)
        results.append(result)
        print(
            f"{video['filename']}: {result['duration_seconds']:.3f}s, "
            f"{result['audio']['integrated_lufs']:.2f} LUFS, "
            f"{result['audio']['true_peak_dbtp']:.2f} dBTP — "
            f"{'PASS' if result['all_passed'] else 'FAIL'}",
            flush=True,
        )
    # A full-campaign run writes the plan and top-level reports. Partial runs only write per-video probes.
    if not only:
        verification = {
            "method": "ffprobe streams/format; full video/audio decode; SRT parse; EBU R128 loudnorm on final AAC",
            "visual_review": "completed" if args.visual_reviewed else "pending",
            "all_passed": all(result["all_passed"] for result in results)
            and len(results) == 5,
            "videos": results,
        }
        (OUT / "verification.json").write_text(
            json.dumps(verification, indent=2), encoding="utf-8", newline="\n"
        )
        write_plan(config, results)
        write_report(results, args.visual_reviewed)
    if any(not result["all_passed"] for result in results) or (
        not only and len(results) != 5
    ):
        sys.exit(1)


if __name__ == "__main__":
    main()
