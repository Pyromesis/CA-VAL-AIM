import unittest
from unittest.mock import patch

import numpy as np

import audit_spawns as audit


class SpawnAuditTests(unittest.TestCase):
    def test_player_start_gets_a_clean_replacement(self):
        data = {
            "start": {"authored": [0, 0, 0], "resolved": [0, 0, 0]},
            "nav": {"pos": [0, 0, 0, 1, 2.5, 0], "pool": [0, 1]},
        }

        # Collision accepts both nodes, but visible art covers the first one's head.
        def check_point(_index, _normals, point):
            return (["UNDER"] if point[0] == 0 else []), 0

        with (
            patch.object(audit, "full_pool", True),
            patch.object(
                audit,
                "load_triangles",
                return_value=(np.zeros((1, 3, 3)), None, np.array(["Stone"])),
            ),
            patch.object(audit, "TriIndex"),
            patch.object(audit, "load_mask", return_value=None),
            patch.object(audit, "check_point", side_effect=check_point),
        ):
            result = audit.audit_map(
                "unused", "test", data, {}, 0, np.random.default_rng(7)
            )
        self.assertEqual(result["start"], ["UNDER"])
        self.assertEqual(result["moves"][0]["name"], "start:start")
        self.assertEqual(result["moves"][0]["to"], [1, 2.5, 0])
        self.assertEqual(result["dm"]["ok"], 1)
        self.assertEqual(result["dm_excluded"][0][0], [0, 0, 0])

    def test_intentional_door_cut_is_not_a_wall_leak(self):
        nav = np.array([[2.75, -0.15, 20.75], [2.75, 0.15, 21.25]], dtype=float)
        pairs = audit.leak_pairs(
            nav, np.random.default_rng(7), 20, audit.load_cuts("lotus")
        )
        self.assertEqual(pairs, [])

    def test_crate_top_is_not_a_spawn_surface(self):
        tris = np.array([[[-2, 2.5, -2], [-2, 2.5, 2], [2, 2.5, -2]]], dtype=float)
        normals = np.array([[0, 1, 0]], dtype=float)
        idx = audit.TriIndex(tris, ["Crate_6_M0_KingdomA2_MI"])
        flags, floor_y = audit.check_point(idx, normals, [0, 2.5, 0])
        self.assertIn("PROP", flags)
        self.assertEqual(floor_y, 2.5)

    def test_hidden_materials_are_not_spawn_surfaces(self):
        js = {
            "nodes": [{"mesh": 0, "translation": [1, 2, 3]}],
            "materials": [
                {"name": name} for name in ("Stone", "EnvCollision_MAT", "Decal_Paint")
            ],
            "meshes": [
                {
                    "primitives": [
                        {"material": i, "attributes": {"POSITION": 0}, "indices": 1}
                        for i in range(3)
                    ]
                }
            ],
        }
        positions = np.array([[0, 0, 0], [1, 0, 0], [0, 0, 1]], dtype=float)
        arrays = [positions, np.array([0, 1, 2])]
        with patch.object(audit.gc, "accessor", side_effect=lambda _, i: arrays[i]):
            triangles = list(audit.drawn_triangles(js))
        self.assertEqual(len(triangles), 1)
        np.testing.assert_allclose(triangles[0][0], positions + [1, 2, 3])

    def test_wall_leaks_and_bad_drill_spots_fail_the_command(self):
        import json
        import tempfile
        from pathlib import Path

        base = {
            "tris": 0,
            "start": [],
            "dm": {"ok": 1},
            "dm_sampled": 1,
            "dm_examples": {},
            "dm_excluded": [],
            "leaks": 0,
            "pairs": 1,
            "leak_clusters": [],
            "bad": [],
            "moves": [],
            "seconds": 0,
        }
        cases = (
            {"leaks": 1},
            {
                "bad": [
                    {
                        "group": "enemies",
                        "name": "Site",
                        "p": [0, 0, 0],
                        "flags": ["INWALL"],
                    }
                ]
            },
        )
        for changes in cases:
            with self.subTest(changes=changes), tempfile.TemporaryDirectory() as tmp:
                dump = Path(tmp) / "spawns.json"
                dump.write_text(json.dumps({"maps": {"testmap": {"real": True}}}))
                report = dict(base)
                report.update(changes)
                with (
                    patch.object(audit, "minimap_calibration", return_value={}),
                    patch.object(audit, "audit_map", return_value=report),
                ):
                    code = audit.main(
                        ["audit_spawns.py", tmp, str(dump), "testmap", "--pairs", "0"]
                    )
                self.assertEqual(code, 1)

    def test_minimap_outside_note_does_not_fail_an_otherwise_clean_map(self):
        import json
        import tempfile
        from pathlib import Path

        report = {
            "tris": 0,
            "start": [],
            "dm": {"ok": 1, "OUTSIDE": 1},
            "dm_sampled": 1,
            "dm_examples": {},
            "dm_excluded": [],
            "leaks": 0,
            "pairs": 1,
            "leak_clusters": [],
            "bad": [
                {
                    "group": "enemies",
                    "name": "Off map",
                    "p": [0, 0, 0],
                    "flags": ["OUTSIDE"],
                }
            ],
            "moves": [],
            "seconds": 0,
        }
        with tempfile.TemporaryDirectory() as tmp:
            dump = Path(tmp) / "spawns.json"
            dump.write_text(json.dumps({"maps": {"testmap": {"real": True}}}))
            with (
                patch.object(audit, "minimap_calibration", return_value={}),
                patch.object(audit, "audit_map", return_value=report),
            ):
                code = audit.main(
                    ["audit_spawns.py", tmp, str(dump), "testmap", "--pairs", "0"]
                )
        self.assertEqual(code, 0)


if __name__ == "__main__":
    unittest.main()
