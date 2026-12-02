from __future__ import annotations

import json
import unittest
from pathlib import Path
from unittest.mock import patch

import shorts_build


ROOT = Path(__file__).resolve().parents[2]


class CampaignLayoutTests(unittest.TestCase):
    def test_every_video_opens_with_real_gameplay(self) -> None:
        # Replacing an opening gameplay hook with a menu must fail: viewers should
        # see the trainer in action before any settings or results interface.
        config = json.loads(
            (ROOT / "tools/media/shorts_campaign.json").read_text(encoding="utf-8")
        )
        self.assertEqual(len(config["videos"]), 5)
        for video in config["videos"]:
            with self.subTest(video=video["filename"]):
                opening = video["scenes"][0]
                self.assertIn(
                    opening["layout"],
                    {"gameplay", "mapcompare"},
                    f"{video['filename']} must open with gameplay, not {opening['layout']}",
                )
                self.assertTrue(
                    (ROOT / "dist-store/clips" / opening["source"]).is_file()
                )

    def test_stacked_wizard_graph_has_one_split_and_unique_labels_per_scene(
        self,
    ) -> None:
        # Bare split outputs become accidental MP4 streams through FFmpeg auto-mapping.
        # Repeating labels also makes scenes consume the wrong wizard branch.
        video = {
            "filename": "05-test.mp4",
            "scenes": [
                {"source": f"wizard-{index}.avi", "in": 0.0, "layout": "stack"}
                for index in range(5)
            ],
        }
        with (
            patch.object(
                shorts_build, "make_background", return_value=Path("background.png")
            ),
            patch.object(shorts_build, "run") as mocked_run,
        ):
            shorts_build.render_video(video)
        command = mocked_run.call_args.args[0]
        graph = command[command.index("-filter_complex") + 1]
        self.assertEqual(graph.count("split=2"), 5)
        self.assertEqual(graph.count("shortest=1"), 10)
        for index in range(5):
            with self.subTest(scene=index + 1):
                self.assertIn(f"split=2[left_src{index}][right_src{index}]", graph)
                self.assertIn(f"[left_src{index}]crop=960:730:0:120", graph)
                self.assertIn(f"[right_src{index}]crop=960:730:960:120", graph)
        self.assertNotIn("split=2,", graph)

    def test_looping_map_overlay_is_bounded_to_its_scene(self) -> None:
        # An infinite PNG secondary input makes overlay run forever unless shortest=1.
        # concat then never advances beyond that scene, regardless of the 600-frame cap.
        video = {
            "filename": "03-test.mp4",
            "scenes": [
                {
                    "source": "game.avi",
                    "in": 0.0,
                    "layout": "mapcompare",
                    "map_image": "ascent.png",
                },
                *[
                    {"source": f"next-{index}.avi", "in": 0.0, "layout": "gameplay"}
                    for index in range(4)
                ],
            ],
        }
        with (
            patch.object(
                shorts_build, "make_background", return_value=Path("background.png")
            ),
            patch.object(shorts_build, "run") as mocked_run,
        ):
            shorts_build.render_video(video)
        command = mocked_run.call_args.args[0]
        graph = command[command.index("-filter_complex") + 1]
        self.assertIn("overlay=696:580:format=auto:shortest=1", graph)

    def test_map_picker_stack_preserves_overview_and_readable_closeup(self) -> None:
        # The complete matrix proves the map count; the closeup makes Random and
        # individual map artwork readable. Both looping overlays must end at 4 s.
        video = {
            "filename": "03-map-test.mp4",
            "scenes": [
                {"source": "maps.avi", "in": 0.0, "layout": "mapstack"},
                *[
                    {"source": f"next-{index}.avi", "in": 0.0, "layout": "gameplay"}
                    for index in range(4)
                ],
            ],
        }
        with (
            patch.object(
                shorts_build, "make_background", return_value=Path("background.png")
            ),
            patch.object(shorts_build, "run") as mocked_run,
        ):
            shorts_build.render_video(video)
        command = mocked_run.call_args.args[0]
        graph = command[command.index("-filter_complex") + 1]
        self.assertIn("scale=1000:563", graph)
        self.assertIn("crop=608:329:224:300,scale=1000:540", graph)
        self.assertIn("overlay=40:390:shortest=1", graph)
        self.assertIn("overlay=40:970:shortest=1", graph)


class PictureValidationTests(unittest.TestCase):
    def test_picture_validation_rejects_accidental_extra_streams(self) -> None:
        # A valid audio mix cannot compensate for a four-second landscape picture.
        # Reject that intermediate before muxing so the final file is never misleading.
        probe = {
            "streams": [
                {
                    "codec_type": "video",
                    "width": 1920,
                    "height": 1080,
                    "nb_frames": "120",
                },
                {
                    "codec_type": "video",
                    "width": 1080,
                    "height": 1920,
                    "nb_frames": "600",
                },
            ],
            "format": {"duration": "4.0"},
        }
        with self.assertRaisesRegex(RuntimeError, "exactly one video stream"):
            shorts_build.validate_picture(Path("picture.mp4"), probe)


if __name__ == "__main__":
    unittest.main(verbosity=2)
