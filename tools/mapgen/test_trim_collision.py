import unittest

import numpy as np

import trim_collision as tc


class EdgeOccupancy:
    """One occupied cell whose upper X bound meets the original wall exactly."""

    def __init__(self):
        self.lo = np.zeros(3)

    def cells_in(self, _b0, _b1):
        return np.array([[7, 0, 0]], dtype=np.int64)


class TrimCollisionTests(unittest.TestCase):
    def test_foliage_is_not_occupancy_but_structural_blends_are(self):
        self.assertFalse(tc.drawn("Grass_M0_Cards_MI"))
        self.assertFalse(tc.drawn("Foliage_9_M0_Ivy_MI"))
        self.assertTrue(tc.drawn("Concrete_M3_StreetSidewalksDark_MI"))
        self.assertTrue(tc.drawn("Concrete_M7_GrassMossBlend_MI"))
        self.assertTrue(tc.drawn("Rock_M1_BasaltGrassD_BlendB_MI"))
        self.assertTrue(tc.drawn("Brick_M13_ArcSmallTilesGrass_MI"))
        self.assertTrue(tc.drawn("Plaster_M6_TempleWall_OrangeBlendMoss_Dark_MI"))
        self.assertTrue(tc.drawn("Roof_M0_TraditionalTileToMoss_MI_V5_MRA1"))
        self.assertTrue(tc.drawn("Door_1_M0_VillageDoubleAFrame_MI"))

    def test_regenerated_input_replaces_stale_backup_and_rerun_is_idempotent(self):
        import json
        import tempfile
        from pathlib import Path
        from unittest.mock import patch

        old = [[0, 0, 0, 1, 3, 1]]
        fresh = [[10, 0, 10, 11, 3, 11], [20, 0, 20, 21, 3, 21]]
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "maps"
            backup = Path(tmp) / "backup"
            folder = root / "testmap"
            saved = backup / "testmap"
            folder.mkdir(parents=True)
            saved.mkdir(parents=True)
            (folder / "collision.json").write_text(json.dumps({"boxes": fresh}))
            (saved / "collision.json").write_text(json.dumps({"boxes": old}))
            inputs = []

            def remove_last(boxes, _occ, floors=False):
                inputs.append(boxes)
                stats = dict.fromkeys(
                    (
                        "walls",
                        "wall_removed",
                        "wall_shrunk",
                        "wall_degenerate",
                        "floors",
                        "floor_phantom",
                        "vol_before",
                        "vol_after",
                    ),
                    0,
                )
                return boxes[:-1], stats

            with (
                patch.object(tc, "build_occupancy", return_value=object()),
                patch.object(tc, "trim", side_effect=remove_last),
            ):
                argv = [
                    "trim_collision.py",
                    str(root),
                    "--backup",
                    str(backup),
                    "testmap",
                ]
                self.assertEqual(tc.main(argv), 0)
                first = json.loads((folder / "collision.json").read_text())["boxes"]
                self.assertEqual(first, fresh[:-1])
                self.assertEqual(tc.main(argv), 0)
                second = json.loads((folder / "collision.json").read_text())["boxes"]
            self.assertEqual(second, first)
            self.assertEqual(inputs, [fresh, fresh])

    def test_occupied_wall_is_not_deleted_when_shrinking_degenerates(self):
        original = [1.0, 0.0, 0.0, 1.34, 2.0, 0.34]
        boxes, stats = tc.trim([original], EdgeOccupancy())
        self.assertEqual(len(boxes), 1)
        self.assertEqual(stats["wall_degenerate"], 1)
        self.assertEqual(stats["wall_removed"], 0)
        self.assertEqual(stats["vol_after"], stats["vol_before"])


if __name__ == "__main__":
    unittest.main()
