from __future__ import annotations

import argparse
import hashlib
import json
import math
import shutil
import wave
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
SR = 48_000
SECONDS = 20.0
N = int(SR * SECONDS)


def midi(note: float) -> float:
    return 440.0 * 2.0 ** ((note - 69.0) / 12.0)


def time(seconds: float) -> np.ndarray:
    return np.arange(max(0, int(round(seconds * SR))), dtype=np.float64) / SR


def lowpass(signal: np.ndarray, cutoff: float) -> np.ndarray:
    spectrum = np.fft.rfft(signal)
    frequencies = np.fft.rfftfreq(len(signal), 1.0 / SR)
    response = 1.0 / np.sqrt(1.0 + (frequencies / max(30.0, cutoff)) ** 4)
    return np.fft.irfft(spectrum * response, n=len(signal))


def highpass(signal: np.ndarray, cutoff: float) -> np.ndarray:
    spectrum = np.fft.rfft(signal)
    frequencies = np.fft.rfftfreq(len(signal), 1.0 / SR)
    response = (frequencies / max(10.0, cutoff)) ** 2
    response = response / np.sqrt(1.0 + response**2)
    return np.fft.irfft(spectrum * response, n=len(signal))


def envelope(length: int, attack: float, release: float) -> np.ndarray:
    env = np.ones(length)
    a = min(length, max(1, int(attack * SR)))
    r = min(length, max(1, int(release * SR)))
    env[:a] = np.sin(np.linspace(0.0, np.pi / 2.0, a)) ** 2
    env[-r:] *= np.sin(np.linspace(np.pi / 2.0, 0.0, r)) ** 2
    return env


def pad(note: int, duration: float, brightness: float) -> np.ndarray:
    t = time(duration)
    result = np.zeros(len(t))
    for cents, phase in ((-5.0, 0.2), (0.0, 1.1), (5.0, 2.2)):
        frequency = midi(note) * 2.0 ** (cents / 1200.0)
        result += (
            np.sin(2 * np.pi * frequency * t + phase)
            + 0.26 * np.sin(2 * np.pi * frequency * 2 * t + phase * 0.4)
            + 0.10 * np.sin(2 * np.pi * frequency * 3 * t + phase * 0.7)
            + 0.035 * np.sin(2 * np.pi * frequency * 4 * t)
        ) / 3.0
    result = lowpass(result, brightness)
    return result * envelope(len(t), 0.55, 1.05)


def electric_piano(note: int, duration: float = 1.1) -> np.ndarray:
    t = time(duration)
    frequency = midi(note)
    modulation = 1.15 * np.exp(-5.5 * t) * np.sin(2 * np.pi * frequency * 2.01 * t)
    sound = np.sin(2 * np.pi * frequency * t + modulation)
    sound += 0.22 * np.sin(2 * np.pi * frequency * 2 * t) * np.exp(-8.0 * t)
    sound += 0.08 * np.sin(2 * np.pi * frequency * 3 * t) * np.exp(-11.0 * t)
    return sound * np.exp(-2.7 * t) * envelope(len(t), 0.008, 0.20)


def bass(note: int, duration: float = 0.72) -> np.ndarray:
    t = time(duration)
    frequency = midi(note)
    sound = np.sin(2 * np.pi * frequency * t) + 0.17 * np.sin(
        2 * np.pi * frequency * 2 * t
    )
    sound = lowpass(sound, 240.0)
    return sound * np.exp(-1.8 * t) * envelope(len(t), 0.012, 0.18)


def kick() -> np.ndarray:
    t = time(0.34)
    phase = 2 * np.pi * (46.0 * t + 6.5 * (1.0 - np.exp(-24.0 * t)))
    body = np.sin(phase) * np.exp(-13.0 * t)
    click = highpass(np.random.default_rng(9).standard_normal(len(t)), 2200.0)
    click *= np.exp(-85.0 * t) * 0.055
    return (body + click) * envelope(len(t), 0.002, 0.12)


def snare(seed: int) -> np.ndarray:
    t = time(0.22)
    noise = np.random.default_rng(seed).standard_normal(len(t))
    noise = highpass(noise, 1250.0) * np.exp(-22.0 * t)
    tone = np.sin(2 * np.pi * 185.0 * t) * np.exp(-28.0 * t) * 0.20
    return (noise * 0.55 + tone) * envelope(len(t), 0.002, 0.07)


def hat(seed: int, open_hat: bool = False) -> np.ndarray:
    t = time(0.22 if open_hat else 0.055)
    noise = np.random.default_rng(seed).standard_normal(len(t))
    noise = highpass(noise, 6200.0)
    return (
        noise
        * np.exp(-(18.0 if open_hat else 65.0) * t)
        * envelope(len(t), 0.001, 0.025)
    )


def add(
    track: np.ndarray, signal: np.ndarray, start: float, gain: float, pan: float = 0.0
) -> None:
    first = int(round(start * SR))
    if first >= N or first + len(signal) <= 0:
        return
    source_start = max(0, -first)
    first = max(0, first)
    count = min(len(signal) - source_start, N - first)
    if count <= 0:
        return
    angle = (np.clip(pan, -1.0, 1.0) + 1.0) * np.pi / 4.0
    segment = signal[source_start : source_start + count] * gain
    track[first : first + count, 0] += segment * math.cos(angle)
    track[first : first + count, 1] += segment * math.sin(angle)


def render(bpm: int, seed: int, transpose: int, variant: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    track = np.zeros((N, 2), dtype=np.float64)
    beat = 60.0 / bpm
    bar = beat * 4.0
    bars = math.ceil(SECONDS / bar)
    # Dm9 – Bbmaj9 – Fmaj9 – Cadd9: a restrained, modern four-chord loop.
    chords = (
        [50, 57, 60, 64, 69],
        [46, 53, 57, 60, 65],
        [53, 60, 64, 67, 72],
        [48, 55, 59, 62, 67],
    )
    patterns = (
        (0, 2, 1, 3, 2, 1, 3, 1),
        (0, 1, 2, 3, 1, 3, 2, 1),
        (0, 2, 3, 1, 2, 1, 3, 2),
        (0, 1, 3, 2, 1, 2, 3, 1),
        (0, 2, 1, 3, 2, 3, 1, 2),
    )
    pattern = patterns[variant % len(patterns)]
    for index in range(bars):
        start = index * bar
        chord = [note + transpose for note in chords[index % 4]]
        outro = index >= bars - 2
        intro = index == 0
        brightness = (1150 + 180 * min(index, 5)) if not outro else 1450
        for voice, note in enumerate(chord):
            add(
                track,
                pad(note, bar + 0.35, brightness),
                start,
                0.052,
                (voice - 2) * 0.27,
            )
        if not outro:
            for step in (0, 2):
                add(track, bass(chord[0] - 12), start + step * beat, 0.22, 0.0)
            if variant % 2 == 1:
                add(track, bass(chord[0] - 12, 0.36), start + 3.5 * beat, 0.12, 0.0)
        for step in range(8):
            at = start + step * beat / 2.0
            note = chord[pattern[step]] + 12
            gain = 0.065 if not outro else 0.052
            add(track, electric_piano(note), at, gain, -0.32 if step % 2 == 0 else 0.32)
        if not outro:
            for beat_index in range(4):
                at = start + beat_index * beat
                if not intro or beat_index >= 2:
                    add(track, kick(), at, 0.30 if beat_index in (0, 2) else 0.23, 0.0)
                if beat_index in (1, 3):
                    add(track, snare(seed + index * 11 + beat_index), at, 0.12, 0.08)
            for step in range(8):
                if intro and step % 2:
                    continue
                add(
                    track,
                    hat(seed + index * 31 + step, step == 7),
                    start + step * beat / 2.0,
                    0.020 + float(rng.random()) * 0.008,
                    -0.42 if step % 2 == 0 else 0.42,
                )
        # A short written answer phrase, not random notes.
        if 2 <= index < bars - 2:
            phrase = (chord[2] + 12, chord[3] + 12, chord[1] + 12, chord[2] + 12)
            for step, note in enumerate(phrase):
                add(track, electric_piano(note, 1.45), start + step * beat, 0.072, 0.10)
    # A clean final tonic resolves the loop instead of cutting off mid-phrase.
    final_chord = [note + transpose for note in chords[0]]
    for voice, note in enumerate(final_chord):
        add(track, pad(note, 1.8, 1300), SECONDS - 1.8, 0.035, (voice - 2) * 0.25)
    # Short stereo ambience taps; bass remains centered.
    dry = track.copy()
    for delay, gain in ((0.127, 0.12), (0.239, 0.075), (0.397, 0.045)):
        offset = int(delay * SR)
        track[offset:, 0] += dry[:-offset, 1] * gain
        track[offset:, 1] += dry[:-offset, 0] * gain
    fade_in = int(0.28 * SR)
    fade_out = int(1.15 * SR)
    track[:fade_in] *= np.linspace(0.0, 1.0, fade_in)[:, None]
    track[-fade_out:] *= np.linspace(1.0, 0.0, fade_out)[:, None]
    track = np.tanh(track * 1.08)
    peak = float(np.max(np.abs(track))) or 1.0
    return track * (0.68 / peak)


def write_wav(path: Path, samples: np.ndarray) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with wave.open(str(path), "wb") as output:
        output.setnchannels(2)
        output.setsampwidth(2)
        output.setframerate(SR)
        output.writeframes(
            (np.clip(samples, -1.0, 1.0) * 32767).astype("<i2").tobytes()
        )


def main() -> None:
    parser = argparse.ArgumentParser(
        description="Compose five original cinematic-electronic campaign tracks locally."
    )
    parser.add_argument(
        "--output", type=Path, default=ROOT / ".tmp-selftest" / "music-v2"
    )
    parser.add_argument(
        "--backup", type=Path, default=ROOT / ".tmp-selftest" / "music-original"
    )
    args = parser.parse_args()
    output = args.output.resolve()
    previous = ROOT / "dist-store" / "campaign" / "music"
    if output == previous.resolve() and previous.exists():
        args.backup.mkdir(parents=True, exist_ok=True)
        for source in previous.glob("*.wav"):
            destination = args.backup / source.name
            if not destination.exists():
                shutil.copy2(source, destination)
    definitions = [
        ("01-sensitivity", 96, 7101, 0, 0),
        ("02-ai-coach", 90, 7202, -2, 1),
        ("03-mechanics", 104, 7303, 2, 2),
        ("04-rewind", 84, 7404, -4, 3),
        ("05-get-started", 100, 7505, 0, 4),
    ]
    manifest = []
    for stem, bpm, seed, transpose, variant in definitions:
        samples = render(bpm, seed, transpose, variant)
        path = output / f"{stem}.wav"
        write_wav(path, samples)
        peak = float(np.max(np.abs(samples)))
        if peak > 0.69 or peak <= 0.0:
            raise RuntimeError(f"Unexpected peak for {stem}: {peak}")
        manifest.append(
            {
                "file": path.name,
                "style": "cinematic electronic",
                "bpm": bpm,
                "seed": seed,
                "transpose": transpose,
                "sample_rate": SR,
                "channels": 2,
                "seconds": SECONDS,
                "peak": round(peak, 4),
                "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
            }
        )
        print(f"{path.name}: {bpm} BPM, seed {seed}, peak {peak:.4f}", flush=True)
    (output / "music-manifest.json").write_text(
        json.dumps(manifest, indent=2), encoding="utf-8"
    )
    cards = "\n".join(
        f"<section><h2>{item['file']}</h2><p>{item['style']} · {item['bpm']} BPM · seed {item['seed']}</p>"
        f'<audio controls preload="metadata" src="{item["file"]}"></audio></section>'
        for item in manifest
    )
    (output / "review.html").write_text(
        '<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'
        "<title>CA-VAL-AIM · New campaign music</title><style>body{background:#07111c;color:#f5f7fa;font:16px system-ui;max-width:760px;margin:32px auto;padding:0 20px}section{margin:24px 0;padding:18px;background:#15232d;border-radius:10px}audio{width:100%}p{color:#a9bdc9}</style>"
        "<h1>New original campaign music</h1><p>Five local stereo compositions. Listen with the narration videos before final approval.</p>"
        + cards
        + "</html>",
        encoding="utf-8",
    )
    print(f"Manifest and listening page: {output / 'review.html'}")


if __name__ == "__main__":
    main()
