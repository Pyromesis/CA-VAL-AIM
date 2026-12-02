from __future__ import annotations

import math
import os
import tempfile
import unittest
import wave
from array import array
from pathlib import Path

import shorts_verify


class PcmSceneMeasurementTests(unittest.TestCase):
    def test_pcm_scene_peaks_reports_duration_and_five_independent_peaks(self) -> None:
        # Using an integrated average instead of per-scene maxima would miss a
        # silent scene; using the wrong channel stride would corrupt these values.
        temp_root = Path(
            os.environ.get(
                "OPENCODE_TEMP", r"C:\Users\berna\AppData\Local\Temp\opencode"
            )
        )
        temp_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(
            prefix="shorts-verify-", dir=temp_root
        ) as temp:
            path = Path(temp) / "known.wav"
            rate = 48_000
            amplitudes = (1_000, 2_000, 4_000, 8_000, 16_000)
            samples = array("h")
            for amplitude in amplitudes:
                samples.extend([amplitude, -amplitude] * (2 * rate))
            with wave.open(str(path), "wb") as output:
                output.setnchannels(1)
                output.setsampwidth(2)
                output.setframerate(rate)
                output.writeframes(samples.tobytes())

            try:
                result = shorts_verify.pcm_scene_peaks(path)
            except AttributeError as error:
                self.fail(f"Missing real PCM scene measurement: {error}")

            self.assertEqual(result["duration_seconds"], 20.0)
            self.assertEqual(result["channels"], 1)
            self.assertEqual(result["sample_rate"], rate)
            self.assertEqual(len(result["scene_peak_db"]), 5)
            for index, amplitude in enumerate(amplitudes):
                with self.subTest(scene=index + 1):
                    expected = 20 * math.log10(amplitude / 32_768)
                    self.assertAlmostEqual(
                        result["scene_peak_db"][index], expected, places=4
                    )


if __name__ == "__main__":
    unittest.main(verbosity=2)
