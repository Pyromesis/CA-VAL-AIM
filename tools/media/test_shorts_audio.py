from __future__ import annotations

import math
import os
import struct
import tempfile
import unittest
import wave
from array import array
from pathlib import Path

import shorts_build


class NarrationTimingTests(unittest.TestCase):
    def test_render_narration_produces_five_exact_four_second_segments(self) -> None:
        # Reverting sample-accurate trimming to timestamp-based trimming must fail here:
        # five scenes must remain aligned with their five four-second caption slots.
        temp_root = Path(
            os.environ.get(
                "OPENCODE_TEMP", r"C:\Users\berna\AppData\Local\Temp\opencode"
            )
        )
        temp_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="shorts-audio-", dir=temp_root) as temp:
            root = Path(temp)
            cues = []
            for index in range(5):
                source = root / f"voice-{index + 1}.wav"
                with wave.open(str(source), "wb") as output:
                    output.setnchannels(1)
                    output.setsampwidth(2)
                    output.setframerate(24_000)
                    samples = bytearray()
                    for sample_index in range(9_600):
                        value = int(
                            8_000 * math.sin(2 * math.pi * 440 * sample_index / 24_000)
                        )
                        samples.extend(struct.pack("<h", value))
                    output.writeframes(samples)
                cues.append({"wav": source, "tempo": 1.0})

            original_work = shorts_build.WORK
            try:
                shorts_build.WORK = root / "work"
                (shorts_build.WORK / "timing").mkdir(parents=True)
                try:
                    narration = shorts_build.render_narration(
                        {"filename": "timing.mp4"}, cues
                    )
                except RuntimeError as error:
                    self.fail(f"Narration did not fill the five caption slots: {error}")
            finally:
                shorts_build.WORK = original_work

            self.assertAlmostEqual(
                shorts_build.probe_duration(narration), 20.0, places=3
            )
            for index in range(5):
                segment = narration.parent / f"segment-{index + 1:02}.wav"
                with self.subTest(segment=index + 1):
                    self.assertAlmostEqual(
                        shorts_build.probe_duration(segment), 4.0, places=3
                    )
                    with wave.open(str(segment), "rb") as audio:
                        self.assertEqual(audio.getnframes(), 192_000)


class AudioStemTests(unittest.TestCase):
    def test_mix_exports_audible_voice_and_ducked_music_for_every_scene(self) -> None:
        # Removing either work-only stem, or allowing a silent four-second scene,
        # must fail: integrated loudness alone cannot prove both remain audible.
        temp_root = Path(r"C:\Users\berna\AppData\Local\Temp\opencode")
        temp_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix="shorts-mix-", dir=temp_root) as temp:
            root = Path(temp)
            rate = 48_000
            narration = root / "narration.wav"
            music = root / "music.wav"
            voice_samples = array("h", [0]) * (20 * rate)
            for scene in range(5):
                start = int((scene * 4 + 0.25) * rate)
                for offset in range(19_200):
                    voice_samples[start + offset] = int(
                        8_000 * math.sin(2 * math.pi * 440 * offset / rate)
                    )
            music_samples = array(
                "h",
                (
                    int(5_000 * math.sin(2 * math.pi * 660 * index / rate))
                    for index in range(20 * rate)
                ),
            )
            for path, samples in ((narration, voice_samples), (music, music_samples)):
                with wave.open(str(path), "wb") as output:
                    output.setnchannels(1)
                    output.setsampwidth(2)
                    output.setframerate(rate)
                    output.writeframes(samples.tobytes())

            originals = (shorts_build.WORK, shorts_build.OUT, shorts_build.MUSIC)
            try:
                shorts_build.WORK = root / "work"
                shorts_build.OUT = root / "out"
                shorts_build.MUSIC = music
                (shorts_build.WORK / "timing").mkdir(parents=True)
                shorts_build.render_audio(
                    {"filename": "timing.mp4", "id": "99", "music_offset": 0.0},
                    narration,
                )
            finally:
                shorts_build.WORK, shorts_build.OUT, shorts_build.MUSIC = originals

            work = root / "work/timing"
            with wave.open(str(work / "mixed.wav"), "rb") as mixed:
                self.assertEqual(
                    mixed.getnframes(), 20 * rate, "Wrong duration for mixed.wav"
                )
            for stem in ("voice.wav", "music-ducked.wav"):
                path = work / stem
                self.assertTrue(
                    path.is_file(), f"Missing scene-verification stem: {stem}"
                )
                with wave.open(str(path), "rb") as audio:
                    self.assertEqual(audio.getframerate(), rate)
                    self.assertEqual(
                        audio.getnframes(), 20 * rate, f"Wrong duration for {stem}"
                    )
                    channels = audio.getnchannels()
                    samples = array("h")
                    samples.frombytes(audio.readframes(audio.getnframes()))
                for scene in range(5):
                    start = scene * 4 * rate * channels
                    end = (scene + 1) * 4 * rate * channels
                    peak = max(abs(value) for value in samples[start:end])
                    with self.subTest(stem=stem, scene=scene + 1):
                        self.assertGreater(peak, 500)


if __name__ == "__main__":
    unittest.main(verbosity=2)
