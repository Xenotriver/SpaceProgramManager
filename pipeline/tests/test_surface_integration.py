"""Verify the tile contract consumed by site scoring and route planning."""

import json
import os
from pathlib import Path
import struct
import sys
import unittest

import h3.api.basic_int as h3

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from spm.bodies import EARTH, MARS, MOON  # noqa: E402


class SurfaceIntegrationTests(unittest.TestCase):
    def test_signed_heights_and_biome_codes_at_matching_h3_cells(self):
        root = Path(os.environ.get("SPM_DATA", Path(__file__).resolve().parents[2] / "data"))
        bodies = (MOON, MARS, EARTH)
        if not all((root / body.key / "manifest.json").is_file() for body in bodies):
            if os.getenv("SPM_REQUIRE_DATA") == "1":
                self.fail(f"Missing full Moon, Mars or Earth bake under {root}")
            self.skipTest("requires all three bakes")

        # Sample the same indices on every body. Only real Earth has the
        # expected geography. The CI Earth uses a procedural surface.
        samples = [
            (49, 3, "forest"), (64, -110, "taiga"), (64, -105, "tundra"),
            (-20.2, -67.5, "salt_flat"), (-18.85, 16.3, "salt_flat"),
            (23, 15, "desert"), (-25, 135, "desert"), (62, 130, "taiga"),
            (31.5, 35.5, "lake"), (0, -30, "ocean"), (-80, 10, "pole_south"),
            # The synthetic Mars volcanic province differs from the Moon here.
            (10, -125, "ocean"),
        ]
        profiles = set()
        for body in bodies:
            folder = root / body.key
            manifest = json.loads((folder / "manifest.json").read_text(encoding="utf-8"))
            self.assertEqual(manifest["body"]["key"], body.key)
            self.assertEqual((manifest["fineResolution"], manifest["regionResolution"]), (6, 3))
            self.assertEqual((manifest["tileHeaderBytes"], manifest["recordBytes"]), (20, 4))
            self.assertEqual([b["id"] for b in manifest["biomes"]], list(body.biome_ids))
            regions = {int(r["index"]): r for r in manifest["regions"]}
            heights = []
            with (folder / manifest["tilesFile"]).open("rb") as tiles:
                for lat, lon, expected in samples:
                    with self.subTest(body=body.key, lat=lat, lon=lon):
                        cell = h3.latlng_to_cell(lat, lon, 6)
                        region = regions[h3.cell_to_parent(cell, 3)]
                        pos = h3.cell_to_child_pos(cell, 3)
                        self.assertLess(pos, region["hexCount"])
                        tiles.seek(region["offset"] + 20 + 4 * pos)
                        code, height, crater = struct.unpack("<BhB", tiles.read(4))
                        heights.append(height)
                        self.assertIn(crater, (0, 1, 2))
                        biome = manifest["biomes"][code]
                        self.assertEqual(biome["code"], code)
                        self.assertEqual(biome.get("waterKind", "none"), body.biomes[code].water_kind)
                        if body is EARTH and "ecoregions" in manifest["sources"]:
                            self.assertEqual(biome["id"], "earth." + expected)
                            if expected == "salt_flat":
                                self.assertGreater(height, 950)
                                self.assertTrue(biome["buildable"])
                            if expected in ("lake", "ocean"):
                                self.assertLess(height, 0)
            self.assertLess(min(heights), 0)
            self.assertGreater(max(heights), 0)
            profiles.add(tuple(heights))
        self.assertEqual(len(profiles), len(bodies))
