from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import re
import subprocess
import sys
import textwrap
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MEDIA = ROOT / "tools" / "media"
CONFIG_PATH = MEDIA / "shorts_campaign.json"
CLIPS = ROOT / "dist-store" / "clips"
MUSIC = ROOT / "dist-store" / "audio" / "music.wav"
MAPS = ROOT / "dist-maps" / "maps"
OUT = ROOT / "dist-store" / "campaign"
WORK = OUT / "_work"
REVIEW = ROOT / ".tmp-selftest" / "campaign"
FFMPEG = MEDIA / "ffmpeg-full" / "ffmpeg-9.1-essentials_build" / "bin" / "ffmpeg.exe"
FFPROBE = MEDIA / "ffmpeg-full" / "ffmpeg-9.1-essentials_build" / "bin" / "ffprobe.exe"
TITLE_FONT = MEDIA / "fonts" / "BigShoulders-Bold.ttf"
BODY_FONT = MEDIA / "fonts" / "ArsenalSC-Regular.ttf"
VOICE_MODEL = MEDIA / "models" / "kokoro-v1.0.fp16.onnx"
VOICES = MEDIA / "models" / "voices-v1.0.bin"
SCENE_SECONDS = 4.0
VOICE_LEAD = 0.22
MAX_VOICE_SECONDS = 3.42


def run(
    command: list[str], log: Path | None = None
) -> subprocess.CompletedProcess[str]:
    env = os.environ.copy()
    env.setdefault("PYTHONHASHSEED", "0")
    result = subprocess.run(
        [str(part) for part in command],
        cwd=ROOT,
        env=env,
        text=True,
        encoding="utf-8",
        errors="replace",
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
    )
    if log:
        log.parent.mkdir(parents=True, exist_ok=True)
        log.write_text(result.stdout + "\n" + result.stderr, encoding="utf-8")
    if result.returncode:
        tail = (result.stderr or result.stdout)[-6000:]
        raise RuntimeError(
            f"Command failed ({result.returncode}): {' '.join(str(part) for part in command)}\n{tail}"
        )
    return result


def rel(path: Path) -> str:
    return path.resolve().relative_to(ROOT.resolve()).as_posix()


def probe_duration(path: Path) -> float:
    result = run(
        [
            FFPROBE,
            "-v",
            "error",
            "-show_entries",
            "format=duration",
            "-of",
            "default=noprint_wrappers=1:nokey=1",
            path,
        ]
    )
    return float(result.stdout.strip())


def srt_time(seconds: float) -> str:
    milliseconds = max(0, int(round(seconds * 1000)))
    hours, milliseconds = divmod(milliseconds, 3_600_000)
    minutes, milliseconds = divmod(milliseconds, 60_000)
    secs, milliseconds = divmod(milliseconds, 1000)
    return f"{hours:02}:{minutes:02}:{secs:02},{milliseconds:03}"


def ass_time(seconds: float) -> str:
    centiseconds = max(0, int(round(seconds * 100)))
    hours, centiseconds = divmod(centiseconds, 360_000)
    minutes, centiseconds = divmod(centiseconds, 6000)
    secs, centiseconds = divmod(centiseconds, 100)
    return f"{hours}:{minutes:02}:{secs:02}.{centiseconds:02}"


def caption_lines(text: str) -> list[str]:
    lines = textwrap.wrap(
        text,
        width=34,
        break_long_words=False,
        break_on_hyphens=False,
    )
    if len(lines) > 2:
        # Balance long but still readable cues over exactly two lines.
        words = text.split()
        best: tuple[int, list[str]] | None = None
        for split in range(1, len(words)):
            candidate = [" ".join(words[:split]), " ".join(words[split:])]
            score = max(len(candidate[0]), len(candidate[1]))
            if best is None or score < best[0]:
                best = (score, candidate)
        if best and best[0] <= 43:
            lines = best[1]
    if not lines or len(lines) > 2 or max(len(line) for line in lines) > 43:
        raise ValueError(f"Caption cannot fit safely in two lines: {text}")
    return lines


def voice_key(video: dict, scene: dict, config: dict) -> str:
    payload = {
        "text": scene["narration"],
        "voice": config["voice"],
        "speed": config["voice_speed"],
        "language": "en-us",
        "model": VOICE_MODEL.name,
    }
    return hashlib.sha256(
        json.dumps(payload, sort_keys=True).encode("utf-8")
    ).hexdigest()


def synthesize(
    config: dict, only: set[str] | None, force: bool = False
) -> dict[str, list[dict]]:
    import numpy as np
    import soundfile as sf
    from kokoro_onnx import Kokoro

    np.random.seed(0)
    kokoro = Kokoro(str(VOICE_MODEL), str(VOICES))
    all_cues: dict[str, list[dict]] = {}
    for video in config["videos"]:
        if only and video["id"] not in only:
            continue
        video_dir = WORK / Path(video["filename"]).stem
        voice_dir = video_dir / "voice"
        voice_dir.mkdir(parents=True, exist_ok=True)
        cues: list[dict] = []
        for index, scene in enumerate(video["scenes"]):
            wav = voice_dir / f"{index + 1:02}.wav"
            meta_path = voice_dir / f"{index + 1:02}.json"
            key = voice_key(video, scene, config)
            if (
                force
                or not wav.exists()
                or not meta_path.exists()
                or json.loads(meta_path.read_text(encoding="utf-8")).get("key") != key
            ):
                samples, rate = kokoro.create(
                    scene["narration"],
                    voice=config["voice"],
                    speed=config["voice_speed"],
                    lang="en-us",
                )
                if (
                    rate != 24000
                    or not np.isfinite(samples).all()
                    or len(samples) < 1000
                ):
                    raise RuntimeError(
                        f"Invalid Kokoro output for {video['id']} scene {index + 1}"
                    )
                sf.write(wav, samples, rate, subtype="PCM_16")
                raw_duration = len(samples) / rate
                meta_path.write_text(
                    json.dumps({"key": key, "raw_duration": raw_duration}, indent=2),
                    encoding="utf-8",
                )
            else:
                raw_duration = float(
                    json.loads(meta_path.read_text(encoding="utf-8"))["raw_duration"]
                )
            tempo = max(1.0, raw_duration / MAX_VOICE_SECONDS)
            if tempo > 1.18:
                raise RuntimeError(
                    f"Narration needs excessive tempo ({tempo:.3f}) for {video['id']} scene {index + 1}; "
                    f"shorten the line. Raw duration: {raw_duration:.3f}s"
                )
            start = index * SCENE_SECONDS + VOICE_LEAD
            fitted_duration = raw_duration / tempo
            end = min(
                start + fitted_duration + 0.06, (index + 1) * SCENE_SECONDS - 0.05
            )
            cue = {
                "index": index + 1,
                "wav": rel(wav),
                "text": scene["narration"],
                "start": start,
                "end": end,
                "raw_duration": raw_duration,
                "tempo": tempo,
                "fitted_duration": fitted_duration,
            }
            cues.append(cue)
            print(
                f"{video['id']} cue {index + 1}: raw={raw_duration:.3f}s "
                f"tempo={tempo:.3f} slot={start:.2f}-{end:.2f}s",
                flush=True,
            )
        all_cues[video["id"]] = cues
        write_subtitles(video, cues)
    return all_cues


def write_subtitles(video: dict, cues: list[dict]) -> None:
    stem = Path(video["filename"]).stem
    video_dir = WORK / stem
    video_dir.mkdir(parents=True, exist_ok=True)
    srt_blocks = []
    ass_events = []
    for cue in cues:
        lines = caption_lines(cue["text"])
        srt_text = "\n".join(lines)
        srt_blocks.append(
            f"{cue['index']}\n{srt_time(cue['start'])} --> {srt_time(cue['end'])}\n{srt_text}\n"
        )
        ass_text = r"\N".join(lines).replace(",", r"\,")
        # Commonly used ASS event fields do not require escaping commas in dialogue;
        # restore them after protecting any accidental line-break construction.
        ass_text = ass_text.replace(r"\,", ",")
        ass_events.append(
            f"Dialogue: 0,{ass_time(cue['start'])},{ass_time(cue['end'])},English,,0,0,0,,{ass_text}"
        )
    (OUT / f"{stem}.srt").write_text(
        "\n".join(srt_blocks), encoding="utf-8", newline="\n"
    )
    ass = (
        """[Script Info]
Title: CA-VAL-AIM English captions
ScriptType: v4.00+
PlayResX: 1080
PlayResY: 1920
WrapStyle: 0
ScaledBorderAndShadow: yes
YCbCr Matrix: TV.709

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: English,Arsenal SC,58,&H00FFFFFF,&H00FFFFFF,&H78061118,&H78061118,0,0,0,0,100,100,0,0,3,10,0,2,85,150,330,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""
        + "\n".join(ass_events)
        + "\n"
    )
    (video_dir / "english.ass").write_text(ass, encoding="utf-8", newline="\n")
    (video_dir / "cues.json").write_text(json.dumps(cues, indent=2), encoding="utf-8")


def make_background(video: dict) -> Path:
    from PIL import Image, ImageDraw, ImageFilter

    stem = Path(video["filename"]).stem
    path = WORK / stem / "background.png"
    path.parent.mkdir(parents=True, exist_ok=True)
    palettes = {
        "01": ((15, 8, 35), (255, 70, 100), (30, 190, 170)),
        "02": ((5, 25, 38), (30, 210, 190), (80, 100, 255)),
        "03": ((24, 7, 35), (255, 70, 120), (255, 145, 65)),
        "04": ((5, 18, 40), (50, 160, 255), (145, 80, 255)),
        "05": ((28, 10, 20), (255, 90, 80), (255, 195, 75)),
    }
    dark, accent, second = palettes[video["id"]]
    w, h = 540, 960
    image = Image.new("RGB", (w, h))
    pixels = image.load()
    for y in range(h):
        for x in range(w):
            diagonal = min(1.0, (x / w * 0.45 + y / h * 0.55))
            pixels[x, y] = tuple(
                int(dark[c] * (1 - diagonal) + second[c] * diagonal * 0.42)
                for c in range(3)
            )
    glow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    draw = ImageDraw.Draw(glow)
    draw.ellipse((-150, -110, 330, 370), fill=accent + (105,))
    draw.ellipse((250, 560, 690, 1020), fill=second + (75,))
    glow = glow.filter(ImageFilter.GaussianBlur(75))
    image = Image.alpha_composite(image.convert("RGBA"), glow)
    overlay = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    draw = ImageDraw.Draw(overlay)
    for x in range(-900, 900, 72):
        draw.line((x, 0, x + 900, 960), fill=(255, 255, 255, 13), width=1)
    for y in range(0, 960, 72):
        draw.line((0, y, 540, y), fill=(255, 255, 255, 8), width=1)
    draw.rectangle((24, 24, 516, 936), outline=(255, 255, 255, 20), width=1)
    image = Image.alpha_composite(image, overlay)
    image.convert("RGB").save(path)
    return path


def write_graphics(video: dict) -> None:
    stem = Path(video["filename"]).stem
    make_background(video)
    text_dir = WORK / stem / "text"
    text_dir.mkdir(parents=True, exist_ok=True)
    (text_dir / "kicker.txt").write_text(video["kicker"], encoding="utf-8")
    (text_dir / "disclosure.txt").write_text(
        "FREE FAN-MADE • NOT AFFILIATED WITH RIOT GAMES", encoding="utf-8"
    )
    for index, scene in enumerate(video["scenes"], 1):
        (text_dir / f"title-{index}-1.txt").write_text(
            scene["title"][0], encoding="utf-8"
        )
        (text_dir / f"title-{index}-2.txt").write_text(
            scene["title"][1], encoding="utf-8"
        )
        (text_dir / f"info-{index}.txt").write_text(scene["info"], encoding="utf-8")
        for note_index, line in enumerate(scene.get("note", []), 1):
            (text_dir / f"note-{index}-{note_index}.txt").write_text(
                line, encoding="utf-8"
            )


def graphic_filters(video: dict) -> list[str]:
    stem = Path(video["filename"]).stem
    text_dir = WORK / stem / "text"
    title_font = rel(TITLE_FONT)
    body_font = rel(BODY_FONT)
    filters: list[str] = []
    # Five hard-cut progress markers, all below the title-safe header.
    for index in range(5):
        x = 60 + index * 180
        filters.append(f"drawbox=x={x}:y=374:w=164:h=6:color=0x35414D@0.85:t=fill")
    for index, scene in enumerate(video["scenes"]):
        start = index * SCENE_SECONDS
        end = (index + 1) * SCENE_SECONDS - 0.02
        enable = f"'between(t,{start:.2f},{end:.2f})'"
        active_x = 60 + index * 180
        filters.extend(
            [
                f"drawbox=x=48:y=110:w=900:h=238:color=0x07111C@1.0:t=fill:enable={enable}",
                f"drawbox=x=48:y=110:w=8:h=238:color=0xFF4655:t=fill:enable={enable}",
                f"drawbox=x={active_x}:y=374:w=164:h=6:color=0xFF4655:t=fill:enable={enable}",
                f"drawtext=fontfile={body_font}:textfile={rel(text_dir / 'kicker.txt')}:x=82:y=132:fontsize=25:fontcolor=0xFF7380:enable={enable}",
                f"drawtext=fontfile={title_font}:textfile={rel(text_dir / f'title-{index + 1}-1.txt')}:x='80-420*pow(1-min(1,max(0,(t-{start:.2f})/0.35)),3)':y=170:fontsize=72:fontcolor=0xF5F7FA:enable={enable}",
                f"drawtext=fontfile={title_font}:textfile={rel(text_dir / f'title-{index + 1}-2.txt')}:x='80-420*pow(1-min(1,max(0,(t-{start:.2f})/0.35)),3)':y=250:fontsize=72:fontcolor=0xF5F7FA:enable={enable}",
            ]
        )
        if scene["layout"] not in {"module", "stack", "mapstack"}:
            filters.extend(
                [
                    f"drawbox=x=60:y=1050:w=900:h=100:color=0x07111C@0.82:t=fill:enable={enable}",
                    f"drawbox=x=60:y=1050:w=8:h=100:color=0xFF4655:t=fill:enable={enable}",
                    f"drawtext=fontfile={title_font}:textfile={rel(text_dir / f'info-{index + 1}.txt')}:x='88+300*pow(1-min(1,max(0,(t-{start:.2f})/0.45)),2)':y=1074:fontsize=38:fontcolor=0xF5F7FA:enable={enable}",
                ]
            )
        if scene.get("note"):
            cover_x, cover_y, cover_w, cover_h = scene.get(
                "note_cover", [0, 540, 1080, 90]
            )
            note_y = int(scene.get("note_y", 990))
            filters.extend(
                [
                    f"drawbox=x={cover_x}:y={cover_y}:w={cover_w}:h={cover_h}:color=0x07111C@1.0:t=fill:enable={enable}",
                    f"drawbox=x=60:y={note_y}:w=960:h=230:color=0x07111C@0.96:t=fill:enable={enable}",
                    f"drawbox=x=60:y={note_y}:w=8:h=230:color=0xFF4655:t=fill:enable={enable}",
                ]
            )
            for note_index, _ in enumerate(scene["note"], 1):
                filters.append(
                    f"drawtext=fontfile={body_font}:textfile={rel(text_dir / f'note-{index + 1}-{note_index}.txt')}:x=92:y={note_y + 16 + (note_index - 1) * 58}:fontsize=32:fontcolor=0xF5F7FA:enable={enable}"
                )
        if scene["layout"] == "ui":
            filters.append(
                f"drawbox=x=32:y=460:w=1016:h=579:color=0xE8FFFF@0.48:t=2:enable={enable}"
            )
    disclosure_ranges = [
        f"between(t,{index * SCENE_SECONDS:.2f},{(index + 1) * SCENE_SECONDS - 0.02:.2f})"
        for index, scene in enumerate(video["scenes"])
        if scene["layout"] not in {"module", "stack", "mapstack"}
    ]
    disclosure_enable = "'" + "+".join(disclosure_ranges) + "'"
    filters.extend(
        [
            f"drawbox=x=60:y=1188:w=740:h=60:color=0x07111C@0.82:t=fill:enable={disclosure_enable}",
            f"drawtext=fontfile={body_font}:textfile={rel(text_dir / 'disclosure.txt')}:x=76:y=1202:fontsize=26:fontcolor=0xE4EAF0:enable={disclosure_enable}",
            f"ass={rel(WORK / stem / 'english.ass')}:fontsdir={rel(MEDIA / 'fonts')}",
        ]
    )
    return filters


def render_video(video: dict) -> Path:
    stem = Path(video["filename"]).stem
    video_dir = WORK / stem
    output = video_dir / "picture.mp4"
    command: list[str] = [FFMPEG, "-hide_banner", "-y"]
    for scene in video["scenes"]:
        command.extend(
            [
                "-ss",
                f"{scene['in']:.3f}",
                "-t",
                f"{SCENE_SECONDS:.3f}",
                "-i",
                CLIPS / scene["source"],
            ]
        )
    command.extend(["-loop", "1", "-framerate", "30", "-i", make_background(video)])
    map_indexes: dict[int, int] = {}
    next_input = len(video["scenes"]) + 1
    for index, scene in enumerate(video["scenes"]):
        if scene.get("map_image"):
            map_indexes[index] = next_input
            next_input += 1
            command.extend(
                ["-loop", "1", "-framerate", "30", "-i", MAPS / scene["map_image"]]
            )
    filters: list[str] = []
    for index, scene in enumerate(video["scenes"]):
        base = (
            f"[{index}:v]fps=30,tpad=stop_mode=clone:stop_duration={SCENE_SECONDS:.3f},"
            f"trim=duration={SCENE_SECONDS:.3f},setpts=PTS-STARTPTS"
        )
        if scene["layout"] == "gameplay":
            filters.append(
                base
                + ",crop=608:1080:656:0,scale=1080:1920:flags=lanczos:"
                + "in_range=pc:out_range=tv:in_color_matrix=bt470bg:out_color_matrix=bt709,"
                + "eq=contrast=1.08:brightness=0.025:saturation=1.28,unsharp=5:5:0.55,"
                + f"setsar=1,settb=AVTB[v{index}]"
            )
        elif scene["layout"] == "mapcompare":
            ui_crop = scene.get("crop", "608:1080:656:0")
            filters.extend(
                [
                    base
                    + f",crop={ui_crop},scale=1080:1920:flags=lanczos:in_range=pc:out_range=tv:"
                    + "in_color_matrix=bt470bg:out_color_matrix=bt709,eq=contrast=1.08:brightness=0.02:saturation=1.2,"
                    + "unsharp=5:5:0.35[fgx]",
                    f"[{map_indexes[index]}:v]scale=320:320:flags=lanczos,pad=336:336:8:8:color=0x1B2633,setsar=1[mapx{index}]",
                    f"[fgx][mapx{index}]overlay=696:580:format=auto:shortest=1,setsar=1,settb=AVTB[v{index}]",
                ]
            )
        elif scene["layout"] == "mapstack":
            filters.extend(
                [
                    f"[{len(video['scenes'])}:v]scale=1080:1920:flags=bicubic,trim=duration={SCENE_SECONDS:.3f},"
                    + f"setpts=PTS-STARTPTS,setsar=1[bgx{index}]",
                    base + f",split=2[map_full{index}][map_close{index}]",
                    f"[map_full{index}]scale=1000:563:flags=lanczos:in_range=pc:out_range=tv:"
                    + "in_color_matrix=bt470bg:out_color_matrix=bt709,eq=contrast=1.08:brightness=0.02:saturation=1.12,"
                    + f"unsharp=5:5:0.35[map_overview{index}]",
                    f"[map_close{index}]crop=608:329:224:300,scale=1000:540:flags=lanczos:in_range=pc:out_range=tv:"
                    + "in_color_matrix=bt470bg:out_color_matrix=bt709,eq=contrast=1.08:brightness=0.02:saturation=1.12,"
                    + f"unsharp=5:5:0.35[map_closeup{index}]",
                    f"[bgx{index}][map_overview{index}]overlay=40:390:shortest=1[map_top{index}]",
                    f"[map_top{index}][map_closeup{index}]overlay=40:970:shortest=1,setsar=1,settb=AVTB[v{index}]",
                ]
            )
        elif scene["layout"] == "stack":
            filters.extend(
                [
                    f"[{len(video['scenes'])}:v]scale=1080:1920:flags=bicubic,trim=duration={SCENE_SECONDS:.3f},"
                    + f"setpts=PTS-STARTPTS,setsar=1[bgx{index}]",
                    base + f",split=2[left_src{index}][right_src{index}]",
                    f"[left_src{index}]crop=960:730:0:120,scale=1080:820:flags=lanczos:in_range=pc:out_range=tv:"
                    + "in_color_matrix=bt470bg:out_color_matrix=bt709,eq=contrast=1.08:brightness=0.02:saturation=1.12,"
                    + f"unsharp=5:5:0.35[leftx{index}]",
                    f"[right_src{index}]crop=960:730:960:120,scale=1080:820:flags=lanczos:in_range=pc:out_range=tv:"
                    + "in_color_matrix=bt470bg:out_color_matrix=bt709,eq=contrast=1.08:brightness=0.02:saturation=1.12,"
                    + f"unsharp=5:5:0.35[rightx{index}]",
                    f"[bgx{index}][leftx{index}]overlay=0:430:shortest=1[topx{index}]",
                    f"[topx{index}][rightx{index}]overlay=0:960:shortest=1,setsar=1,settb=AVTB[v{index}]",
                ]
            )
        else:
            ui_crop = scene.get("crop", "608:1080:656:0")
            filters.append(
                base
                + f",crop={ui_crop},scale=1080:1920:flags=lanczos:in_range=pc:out_range=tv:"
                + "in_color_matrix=bt470bg:out_color_matrix=bt709,"
                + "eq=contrast=1.08:brightness=0.02:saturation=1.18,unsharp=5:5:0.35,"
                + f"setsar=1,settb=AVTB[v{index}]"
            )
    filters.append(
        "".join(f"[v{index}]" for index in range(5)) + "concat=n=5:v=1:a=0,fps=30[cut]"
    )
    graphics = graphic_filters(video)
    filters.append("[cut]" + ",".join(graphics) + ",format=yuv420p[final]")
    command.extend(
        [
            "-filter_complex",
            ";".join(filters),
            "-map",
            "[final]",
            "-an",
            "-c:v",
            "libx264",
            "-preset",
            "faster",
            "-crf",
            "18",
            "-profile:v",
            "high",
            "-level",
            "4.2",
            "-pix_fmt",
            "yuv420p",
            "-r",
            "30",
            "-frames:v",
            "600",
            "-g",
            "60",
            "-keyint_min",
            "30",
            "-sc_threshold",
            "0",
            "-threads",
            "4",
            "-x264-params",
            "threads=4:lookahead_threads=1",
            "-color_primaries",
            "bt709",
            "-color_trc",
            "bt709",
            "-colorspace",
            "bt709",
            "-movflags",
            "+faststart",
            output,
        ]
    )
    print(f"Rendering picture: {video['filename']}", flush=True)
    run(command, video_dir / "picture.log")
    return output


def render_narration(video: dict, cues: list[dict]) -> Path:
    video_dir = WORK / Path(video["filename"]).stem
    output = video_dir / "narration.wav"
    command: list[str] = [FFMPEG, "-hide_banner", "-y"]
    for cue in cues:
        command.extend(["-i", ROOT / cue["wav"]])
    segment_files = []
    for index, cue in enumerate(cues):
        segment = video_dir / f"segment-{index + 1:02}.wav"
        delay = int(round(VOICE_LEAD * 1000))
        run(
            [
                FFMPEG,
                "-hide_banner",
                "-y",
                "-i",
                ROOT / cue["wav"],
                "-af",
                f"aresample=48000,atempo={cue['tempo']:.8f},"
                f"adelay={delay}:all=1,apad,atrim=end_sample=192000,asetpts=N/SR/TB",
                "-c:a",
                "pcm_s16le",
                "-ar",
                "48000",
                "-ac",
                "1",
                segment,
            ],
            video_dir / f"segment-{index + 1:02}.log",
        )
        segment_files.append(segment)
    concat_file = video_dir / "segments.txt"
    concat_file.write_text(
        "\n".join(f"file '{path.as_posix()}'" for path in segment_files) + "\n",
        encoding="utf-8",
    )
    run(
        [
            FFMPEG,
            "-hide_banner",
            "-y",
            "-f",
            "concat",
            "-safe",
            "0",
            "-i",
            concat_file,
            "-c",
            "copy",
            output,
        ],
        video_dir / "narration.log",
    )
    if output.stat().st_size < 1_000_000 or abs(probe_duration(output) - 20.0) > 0.05:
        raise RuntimeError(f"Narration must contain 20 seconds of audio: {output}")
    for index in range(5):
        measured = run(
            [
                FFMPEG,
                "-hide_banner",
                "-nostats",
                "-ss",
                str(index * 4),
                "-t",
                "1",
                "-i",
                output,
                "-af",
                "volumedetect",
                "-f",
                "null",
                "NUL",
            ]
        )
        peak = re.search(r"max_volume: (-?[0-9.]+) dB", measured.stderr)
        if not peak or float(peak.group(1)) < -45:
            raise RuntimeError(f"Narration is inaudible in scene {index + 1}: {output}")
    return output


def loudness(path: Path) -> dict[str, float]:
    result = run(
        [
            FFMPEG,
            "-hide_banner",
            "-nostats",
            "-i",
            path,
            "-af",
            "loudnorm=I=-14:TP=-1.5:LRA=11:print_format=json",
            "-f",
            "null",
            "NUL",
        ]
    )
    matches = re.findall(r"\{\s*\"input_i\".*?\}", result.stderr, flags=re.DOTALL)
    if not matches:
        raise RuntimeError(f"Could not parse loudness for {path}")
    values = json.loads(matches[-1])
    return {
        key: float(value)
        for key, value in values.items()
        if key != "normalization_type"
    }


def render_audio(video: dict, narration: Path) -> Path:
    video_dir = WORK / Path(video["filename"]).stem
    mixed = video_dir / "mixed.wav"
    normalized = video_dir / "normalized.wav"
    voice_stem = video_dir / "voice.wav"
    music_stem = video_dir / "music-ducked.wav"
    music = OUT / "music" / f"{video_dir.name}.wav"
    music_offset = 0.0 if music.exists() else float(video["music_offset"])
    if not music.exists():
        music = MUSIC
    command = [
        FFMPEG,
        "-hide_banner",
        "-y",
        "-i",
        narration,
        "-ss",
        f"{music_offset:.3f}",
        "-i",
        music,
        "-filter_complex",
        "[0:a]highpass=f=65,acompressor=threshold=0.1:ratio=2:attack=8:release=100:makeup=1,asplit=2[voice][key];"
        "[voice]pan=stereo|c0=c0|c1=c0,apad,atrim=end_sample=960000,asetpts=N/SR/TB,"
        "asplit=2[voice_mix][voice_stem];"
        "[key]pan=stereo|c0=c0|c1=c0[key_stereo];"
        "[1:a]aresample=48000,pan=stereo|c0=c0|c1=c0,volume=0.30,"
        "afade=t=in:st=0:d=0.30,afade=t=out:st=18.5:d=1.5,"
        "apad,atrim=end_sample=960000,asetpts=N/SR/TB[music];"
        "[music][key_stereo]sidechaincompress=threshold=0.018:ratio=8:attack=20:release=350:makeup=1,"
        "apad,atrim=end_sample=960000,asetpts=N/SR/TB[compressed];"
        "[compressed]asplit=2[ducked_mix][ducked_stem];"
        "[voice_mix][ducked_mix]amix=inputs=2:duration=longest:dropout_transition=0:normalize=0,"
        "apad=whole_dur=20,atrim=duration=20[mix]",
        "-map",
        "[mix]",
        "-c:a",
        "pcm_s16le",
        "-ar",
        "48000",
        "-ac",
        "2",
        mixed,
        "-map",
        "[voice_stem]",
        "-c:a",
        "pcm_s16le",
        "-ar",
        "48000",
        "-ac",
        "2",
        voice_stem,
        "-map",
        "[ducked_stem]",
        "-c:a",
        "pcm_s16le",
        "-ar",
        "48000",
        "-ac",
        "2",
        music_stem,
    ]
    run(command, video_dir / "mix.log")
    measured = loudness(mixed)
    (video_dir / "loudness-first-pass.json").write_text(
        json.dumps(measured, indent=2), encoding="utf-8"
    )
    norm_filter = (
        "loudnorm=I=-14:TP=-1.5:LRA=11:"
        f"measured_I={measured['input_i']:.6f}:"
        f"measured_LRA={measured['input_lra']:.6f}:"
        f"measured_TP={measured['input_tp']:.6f}:"
        f"measured_thresh={measured['input_thresh']:.6f}:"
        f"offset={measured['target_offset']:.6f}:linear=true:print_format=summary,"
        "aresample=48000"
    )
    run(
        [
            FFMPEG,
            "-hide_banner",
            "-y",
            "-i",
            mixed,
            "-af",
            norm_filter,
            "-c:a",
            "pcm_s24le",
            "-ar",
            "48000",
            "-ac",
            "2",
            normalized,
        ],
        video_dir / "normalize.log",
    )
    final_measure = loudness(normalized)
    (video_dir / "loudness-normalized.json").write_text(
        json.dumps(final_measure, indent=2), encoding="utf-8"
    )
    if abs(final_measure["input_i"] + 14.0) > 0.05:
        adjusted = video_dir / "normalized-final.wav"
        gain = -14.0 - final_measure["input_i"]
        run(
            [
                FFMPEG,
                "-hide_banner",
                "-y",
                "-i",
                normalized,
                "-af",
                f"volume={gain:.6f}dB",
                "-c:a",
                "pcm_s24le",
                "-ar",
                "48000",
                "-ac",
                "2",
                adjusted,
            ],
            video_dir / "final-gain.log",
        )
        normalized = adjusted
        final_measure = loudness(normalized)
    (video_dir / "loudness-final.json").write_text(
        json.dumps(final_measure, indent=2), encoding="utf-8"
    )
    print(
        f"Audio {video['id']}: {final_measure['input_i']:.2f} LUFS, "
        f"{final_measure['input_tp']:.2f} dBTP before AAC",
        flush=True,
    )
    return normalized


def mux(video: dict, picture: Path, audio: Path) -> Path:
    stem = Path(video["filename"]).stem
    output = OUT / video["filename"]
    srt = OUT / f"{stem}.srt"
    run(
        [
            FFMPEG,
            "-hide_banner",
            "-y",
            "-i",
            picture,
            "-i",
            audio,
            "-i",
            srt,
            "-map",
            "0:v:0",
            "-map",
            "1:a:0",
            "-map",
            "2:s:0",
            "-c:v",
            "copy",
            "-c:a",
            "aac",
            "-b:a",
            "192k",
            "-ar",
            "48000",
            "-ac",
            "2",
            "-c:s",
            "mov_text",
            "-metadata:s:v:0",
            "language=eng",
            "-metadata:s:a:0",
            "language=eng",
            "-metadata:s:a:0",
            "title=English narration and ducked music",
            "-metadata:s:s:0",
            "language=eng",
            "-metadata:s:s:0",
            "title=English",
            "-disposition:s:0",
            "0",
            "-movflags",
            "+faststart",
            "-t",
            "20.0",
            output,
        ],
        WORK / stem / "mux.log",
    )
    return output


def contact_sheet(video: dict) -> Path:
    stem = Path(video["filename"]).stem
    output = REVIEW / f"{stem}-sheet.jpg"
    REVIEW.mkdir(parents=True, exist_ok=True)
    select = "+".join(f"eq(n\\,{frame})" for frame in (60, 180, 300, 420, 540, 585))
    run(
        [
            FFMPEG,
            "-hide_banner",
            "-y",
            "-i",
            OUT / video["filename"],
            "-vf",
            f"select='{select}',scale=360:640:flags=lanczos,tile=3x2:nb_frames=6:margin=8:padding=8:color=0x080D14",
            "-frames:v",
            "1",
            "-fps_mode",
            "vfr",
            "-q:v",
            "8",
            output,
        ],
        WORK / stem / "contact-sheet.log",
    )
    if output.stat().st_size >= 400_000:
        raise RuntimeError(f"Review image exceeds 400 KB: {output}")
    return output


def validate_picture(path: Path, probe_data: dict | None = None) -> None:
    if probe_data is None:
        probe_data = json.loads(
            run(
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
            ).stdout
        )
    videos = [
        stream for stream in probe_data["streams"] if stream["codec_type"] == "video"
    ]
    if len(videos) != 1:
        raise RuntimeError(f"Picture must contain exactly one video stream: {path}")
    stream = videos[0]
    duration = float(probe_data["format"]["duration"])
    valid = (
        (stream["width"], stream["height"]) == (1080, 1920)
        and int(stream.get("nb_frames", "0")) == 600
        and abs(duration - 20.0) <= 0.05
    )
    if not valid:
        raise RuntimeError(
            f"Picture must be one 20-second 1080x1920 stream with 600 frames: {path}"
        )


def build(
    video: dict, cues: list[dict], narration_only: bool, reuse_picture: bool = False
) -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    REVIEW.mkdir(parents=True, exist_ok=True)
    if narration_only:
        return
    write_graphics(video)
    existing_picture = WORK / Path(video["filename"]).stem / "picture.mp4"
    picture = (
        existing_picture
        if reuse_picture and existing_picture.exists()
        else render_video(video)
    )
    validate_picture(picture)
    narration = render_narration(video, cues)
    audio = render_audio(video, narration)
    output = mux(video, picture, audio)
    sheet = contact_sheet(video)
    print(f"Finished: {rel(output)}", flush=True)
    print(f"Review: {rel(sheet)} ({sheet.stat().st_size} bytes)", flush=True)


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Build the five deterministic CA-VAL-AIM vertical shorts."
    )
    parser.add_argument("--only", help="Comma-separated video IDs, for example 01,04")
    parser.add_argument("--narration-only", action="store_true")
    parser.add_argument("--force-voice", action="store_true")
    parser.add_argument(
        "--reuse-picture",
        action="store_true",
        help="Reuse an existing rendered picture for audio/mux iterations",
    )
    args = parser.parse_args()
    config = json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
    only = set(args.only.split(",")) if args.only else None
    if only:
        unknown = only - {video["id"] for video in config["videos"]}
        if unknown:
            raise ValueError(f"Unknown video IDs: {sorted(unknown)}")
    OUT.mkdir(parents=True, exist_ok=True)
    WORK.mkdir(parents=True, exist_ok=True)
    REVIEW.mkdir(parents=True, exist_ok=True)
    all_cues = synthesize(config, only, args.force_voice)
    if args.narration_only:
        return
    for video in config["videos"]:
        if video["id"] in all_cues:
            build(video, all_cues[video["id"]], args.narration_only, args.reuse_picture)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        raise
