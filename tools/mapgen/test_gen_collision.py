import unittest

import numpy as np

import gen_collision as gc


class GenCollisionTests(unittest.TestCase):
    @staticmethod
    def covers(boxes, voxel):
        i, j, k = voxel
        cell = 0.5
        center = ((i + 0.5) * cell, (k + 0.5) * cell, (j + 0.5) * cell)
        return any(
            box[0] <= center[0] <= box[3]
            and box[1] <= center[1] <= box[4]
            and box[2] <= center[2] <= box[5]
            for box in boxes
        )

    def test_vertical_merging_does_not_drop_voxels_next_to_a_done_cell(self):
        grid = gc.Grid(0.5)
        grid.add_wall(0, 0, 0.0, 1.0)  # layers 0 and 1
        grid.add_wall(0, 1, 0.5, 1.0)  # only layer 1, beside an already emitted cell
        boxes = gc.build_boxes(grid)
        self.assertTrue(self.covers(boxes, (0, 0, 0)))
        self.assertTrue(self.covers(boxes, (0, 0, 1)))
        self.assertTrue(self.covers(boxes, (0, 1, 1)))

    def test_small_wall_fragment_is_not_discarded(self):
        grid = gc.Grid(0.5)
        # This 0.28 m high, 0.239 m² fragment is part of a continuous visible wall in Abyss.
        gc.rasterise(
            grid,
            np.array([0.0, 0.0, 0.0]),
            np.array([0.0, 0.28, 0.0]),
            np.array([0.0, 0.0, 1.71]),
        )
        self.assertTrue(grid.walls)

    def test_foliage_and_hidden_prototypes_are_not_collision(self):
        for name in (
            "Grass_M0_Cards_MI",
            "Plant_1_M1_MossOvergrowth_MI",
            "Tree_3_M1_Conifer_MI",
            "Foliage_9_M0_Ivy_MI",
            "RangeGrass_4_Small_MI",
            "RangeFoliage_1_M0_VegetationLeaves_MI",
            "MI_Infinity_GlowingLeaves",
            "LotusProps_0_M0_LotusFlowerDecorLargeA_MI",
            "Vegetation_0_M0_TreePalmA_MI",
            "Garden_0_M0_PlantPotted_MI",
            "Sack_0_M0_TeaLeaves_MI",
            "VinesTech_0_M0_CablesLeafs_MI",
        ):
            self.assertFalse(gc.collision_material(name), name)
        self.assertFalse(gc.collision_material("EnvCollision_MAT"))
        self.assertFalse(gc.level_drawn("Canyon_APathNoMid"))
        self.assertFalse(gc.level_drawn("Canyon_ASidePath"))

    def test_manifest_clip_covers_the_whole_map_not_only_one_drill(self):
        clip = (-80.0, -12.0, -70.0, 90.0, 20.0, 120.0)
        self.assertEqual(gc.clip_for({"clip": clip}, "abyss"), clip)

    def test_structural_materials_stay_collidable(self):
        for name in (
            "Concrete_M3_StreetSidewalksDark_MI",
            "Rock_M1_BasaltGrassD_BlendB_MI",
            "Concrete_M7_GrassMossBlend_MI",
            "TreeBark_M1_Striation_MI",
            "Planter_0_M0_A_MI",
            "Mural_M1_Tree_MI",
            "Jam_M0_GravelGrass_MI",
            "Brick_M13_ArcSmallTilesGrass_MI",
            "Brick_M6_HerringBoneGrass_MI",
            "Plaster_M6_TempleWall_OrangeBlendMoss_Dark_MI",
            "Roof_M0_TraditionalTileToMoss_MI_V5_MRA1",
            "Door_1_M0_VillageDoubleAFrame_MI",
            "Door_2_M0_CastleDoubleAFrame_MI",
            "Grass_M0_DirtblendDarkPitt_MI",
            "Moss_M0_MossToRock_MI",
            "Tree_1_M0_VistaTreeTrunkA_MI",
            "Signs_1_M0_PlantsLabA_MI",
        ):
            self.assertTrue(gc.collision_material(name), name)

    def test_hidden_floor_sealing_preserves_exposed_edges(self):
        def quad(grid, x0, z0, x1, z1, y):
            gc.rasterise(
                grid,
                np.array([x0, y, z0]),
                np.array([x1, y, z1]),
                np.array([x0, y, z1]),
            )
            gc.rasterise(
                grid,
                np.array([x1, y, z1]),
                np.array([x1, y, z0]),
                np.array([x0, y, z0]),
            )

        partial = gc.Grid(0.5)
        quad(partial, 0, 0, 1, 1, -1.8)
        quad(partial, 0, 0, 0.4, 0.4, -0.8)
        gc.seal_hidden_floors(partial)
        self.assertIn(
            -1.8,
            partial.floors[(0, 0)],
            "an exposed lower floor edge must not be sealed",
        )

        covered = gc.Grid(0.5)
        quad(covered, 0, 0, 1, 1, -1.8)
        quad(covered, 0, 0, 1, 1, -0.8)
        gc.seal_hidden_floors(covered)
        self.assertNotIn(
            -1.8, covered.floors[(0, 0)], "fully hidden ground must still be sealed"
        )

    def test_fine_coverage_does_not_create_new_hidden_regions(self):
        def quad(grid, x0, z0, x1, z1, y):
            gc.rasterise(
                grid,
                np.array([x0, y, z0]),
                np.array([x1, y, z1]),
                np.array([x0, y, z1]),
            )
            gc.rasterise(
                grid,
                np.array([x1, y, z1]),
                np.array([x1, y, z0]),
                np.array([x0, y, z0]),
            )

        grid = gc.Grid(0.5)
        quad(grid, 0, 0, 1, 1, 5.5)
        # This small raised fragment has fine coverage but no sample in the original coarse lattice.
        quad(grid, 0, 0, 0.1, 0.1, 9.0)
        gc.seal_hidden_floors(grid)
        self.assertIn(
            5.5,
            grid.floors[(0, 0)],
            "fine coverage must not create a seal absent from the coarse candidates",
        )

    def test_fine_only_height_cannot_create_a_hidden_floor_candidate(self):
        fine_only = gc.Grid(0.5)
        fine_only.floors[(0, 0)].add(5.5)
        fine_only.flat[(0, 0)][9.0] = 0xFFFF
        gc.seal_hidden_floors(fine_only)
        self.assertIn(5.5, fine_only.floors[(0, 0)])

        coarse = gc.Grid(0.5)
        coarse.floors[(0, 0)].add(5.5)
        coarse.flat[(0, 0)][9.0] = 0xFFFF
        coarse.flat_candidates[(0, 0)].add(9.0)
        gc.seal_hidden_floors(coarse)
        self.assertNotIn(5.5, coarse.floors[(0, 0)])

    def test_finished_brick_floor_is_not_sealed_as_hidden_terrain(self):
        from unittest.mock import patch

        def quad(y):
            pos = np.array(
                [[0, y, 0], [1, y, 1], [0, y, 1], [1, y, 1], [1, y, 0], [0, y, 0]],
                dtype=float,
            )
            return pos, np.array([[0, 1, 2], [3, 4, 5]], dtype=np.int64)

        def triangles(_js, _filter=None, with_names=False):
            for y, material in (
                (-1.8, "Brick_M13_ArcSmallTilesGrass_MI"),
                (-0.8, "Dirt_M1_GravelSmallGrass_MI"),
            ):
                pos, tri = quad(y)
                yield (pos, tri, material) if with_names else (pos, tri)

        manifest = {"clip": (-1, -3, -1, 2, 1, 2)}
        with (
            patch.object(
                gc, "map_levels", return_value=(["level"], (0, 0, 0), manifest)
            ),
            patch.object(gc, "read_glb", return_value={}),
            patch.object(gc, "world_triangles", side_effect=triangles),
            patch.object(gc.os.path, "exists", return_value=True),
            patch.object(gc.os.path, "getsize", return_value=1024),
        ):
            boxes, _ = gc.generate("unused", verbose=False)
        self.assertTrue(
            any(abs(box[4] + 1.8) < 0.001 for box in boxes),
            "finished Brick must remain a floor",
        )

    def test_environment_clip_overrides_the_manifest(self):
        import os
        from unittest.mock import patch

        manifest = {"clip": (-80.0, -12.0, -70.0, 90.0, 20.0, 120.0)}
        custom = "-1,-2,-3,4,5,6"
        with patch.dict(os.environ, {"MAPGEN_CLIP": custom}):
            self.assertEqual(gc.clip_for(manifest, "abyss"), (-1, -2, -3, 4, 5, 6))
        with patch.dict(os.environ, {"MAPGEN_CLIP": "0"}):
            self.assertIsNone(gc.clip_for(manifest, "abyss"))

    def test_vista_override_is_shared_by_every_pipeline_stage(self):
        import os
        from unittest.mock import patch

        with patch.dict(os.environ, {"MAPGEN_INCLUDE_VISTA": "1"}):
            self.assertTrue(gc.level_drawn("Bind_Vista"))
            self.assertFalse(gc.level_drawn("Canyon_APathNoMid"))
        with patch.dict(os.environ, {"MAPGEN_INCLUDE_VISTA": "0"}):
            self.assertFalse(gc.level_drawn("Bind_Vista"))

    def test_normal_regeneration_does_not_resurrect_discarded_boxes(self):
        import json
        import os
        import tempfile
        from pathlib import Path
        from unittest.mock import patch

        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp) / "testmap"
            folder.mkdir()
            old = {"boxes": [[0, 0, 0, 1, 3, 1]]}
            (folder / "collision.json").write_text(json.dumps(old))
            (folder / "collision.json.orig").write_text(json.dumps(old))
            fresh = [[10, 0, 10, 11, 0.3, 11]]
            env = {
                k: v
                for k, v in os.environ.items()
                if k not in ("MAPGEN_FRESH", "MAPGEN_MERGE_EXISTING")
            }
            with (
                patch.dict(os.environ, env, clear=True),
                patch.object(gc, "generate", return_value=(fresh, 1)),
                patch.object(
                    gc, "merge_with_existing", wraps=gc.merge_with_existing
                ) as merge,
            ):
                self.assertEqual(gc.main(["gen_collision.py", tmp, "testmap"]), None)
            boxes = json.loads((folder / "collision.json").read_text())["boxes"]
            self.assertEqual(boxes, fresh)
            merge.assert_not_called()
            self.assertEqual(
                json.loads((folder / "collision.json.orig").read_text()), old
            )


if __name__ == "__main__":
    unittest.main()
