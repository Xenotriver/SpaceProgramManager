"""Unit tests for the pinned real-Earth sampler.

These tests never download inputs. They exercise the
geographic conventions and the per-hex classification with small in-memory
stand-ins, so the real bake can be verified without network access.
"""

from __future__ import annotations

import json
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import numpy as np

PIPELINE_DIR = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PIPELINE_DIR))

from spm import earth_real, fetch, hexify, synthetic_earth  # noqa: E402
from spm.bodies import EARTH  # noqa: E402


def tiny_grid() -> hexify.Grid:
    offsets = np.array([0, 2, 4], dtype=np.int64)
    hex_ids = np.arange(4, dtype=np.int64)
    return hexify.Grid(
        region_resolution=3,
        fine_resolution=6,
        region_ids=np.array([1, 2], dtype=np.int64),
        hex_ids=hex_ids,
        offsets=offsets,
        sorted_hex=hex_ids.copy(),
        order=np.arange(4, dtype=np.int32),
    )


class EarthRealTests(unittest.TestCase):
    @unittest.skipUnless(os.getenv("SPM_REAL_EARTH"), "set SPM_REAL_EARTH to a real bake")
    def test_real_bake_at_resolution_six(self) -> None:
        import h3.api.basic_int as h3

        root = Path(os.environ["SPM_REAL_EARTH"])
        manifest = json.loads((root / "manifest.json").read_text(encoding="utf-8"))
        self.assertIn("RESOLVE", manifest["sources"]["ecoregions"])
        regions = {int(r["index"]): r for r in manifest["regions"]}
        samples = [
            ("France", 49, 3, "forest"),
            ("Germany", 52, 13, "forest"),
            ("Poland", 52, 20, "plains"),
            ("Alps", 46.5, 10, "mountains"),
            ("Finland", 62, 26, "taiga"),
            ("Siberia", 62, 130, "taiga"),
            ("Canada west of treeline", 64, -110, "taiga"),
            ("Canada east of treeline", 64, -105, "tundra"),
            ("Lake Superior", 47.7, -87, "lake"),
            ("Great Salt Lake", 41.2, -112.6, "lake"),
            ("Dead Sea", 31.5, 35.5, "lake"),
            ("Bonneville Salt Flats", 40.78, -113.85, "salt_flat"),
            ("Salar de Uyuni", -20.2, -67.5, "salt_flat"),
            ("Etosha Pan", -18.85, 16.3, "salt_flat"),
            ("Bristol Dry Lake", 34.45, -115.7, "salt_flat"),
            ("Atlantic", 0, -30, "ocean"),
            ("Sahara", 23, 15, "desert"),
            ("Amazon", -4, -63, "forest"),
            ("Australia", -25, 135, "desert"),
            ("Tierra del Fuego", -54, -68, "forest"),
            ("Arctic", 70, 10, "pole_north"),
            ("Antarctica", -80, 10, "pole_south"),
        ]
        with (root / manifest["tilesFile"]).open("rb") as tiles:
            for name, lat, lon, expected in samples:
                with self.subTest(name=name):
                    cell = h3.latlng_to_cell(lat, lon, 6)
                    region = regions[h3.cell_to_parent(cell, 3)]
                    pos = h3.cell_to_child_pos(cell, 3)
                    tiles.seek(region["offset"] + manifest["tileHeaderBytes"]
                               + pos * manifest["recordBytes"])
                    code = tiles.read(1)[0]
                    self.assertEqual(manifest["biomes"][code]["id"], "earth." + expected)

    def test_ecoregions_distinguish_rock_and_ice_from_tundra(self) -> None:
        import geopandas as gpd
        from shapely.geometry import box

        frame = gpd.GeoDataFrame(
            {"BIOME_NAME": ["Boreal Forests/Taiga", "Tundra", "N/A", "Deserts & Xeric Shrublands"],
             "BIOME_NUM": [6, 11, 11, 13]},
            geometry=[box(x, 60, x + 1, 61) for x in (-1, 0, 1, 2)],
            crs="EPSG:4326",
        )
        with mock.patch.object(gpd, "read_file", return_value=frame):
            mask = earth_real.read_ecoregions(Path("source.zip"), ppd=1)
        np.testing.assert_array_equal(mask[29, [-1, 0, 1, 2]], [6, 11, 0, 13])

    def test_indices_use_zero_to_360_north_up_convention(self) -> None:
        lat = np.array([90.0, 0.0, -90.0])
        lon = np.array([0.0, 180.0, 359.9])
        rows, cols = earth_real._indices(lat, lon, 4)
        np.testing.assert_array_equal(rows, [0, 360, 719])
        np.testing.assert_array_equal(cols, [0, 720, 1439])

    def test_every_real_earth_source_is_pinned(self) -> None:
        import hashlib

        for key in earth_real.FETCH_KEYS:
            source = fetch.SOURCES[key]
            self.assertIsNotNone(source.sha256, f"{key} has no SHA-256 pin")
            self.assertIsNotNone(source.size, f"{key} has no size pin")
            cached = fetch.cache_dir("earth") / source.filename
            if cached.is_file():
                digest = hashlib.sha256(cached.read_bytes()).hexdigest().upper()
                self.assertEqual(digest, source.sha256.upper(), f"{key} cache mismatch")

    def test_read_mask_rolls_minus_180_180_onto_zero_360(self) -> None:
        import geopandas as gpd
        from shapely.geometry import box

        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "land.geojson"
            gpd.GeoDataFrame(
                {"id": [1]}, geometry=[box(-20.0, -10.0, 0.0, 10.0)], crs="EPSG:4326"
            ).to_file(path, driver="GeoJSON")
            mask = earth_real.read_mask(path, ppd=2)

        self.assertEqual(mask.shape, (360, 720))
        # The -20..0 box lands at columns 680..719 after the roll (340..360E).
        self.assertEqual(int(mask[170, 690]), 1)
        self.assertEqual(int(mask[170, 100]), 0)

    def test_land_classes_respect_relief_and_water_at_same_latitude(self) -> None:
        shape = (180, 360)
        land = np.ones(shape, dtype=bool)
        land[30, 0] = False
        lakes = np.zeros_like(land)
        lakes[30, 4] = True
        rivers = np.zeros_like(land)
        rivers[30, 5] = True
        elevation = np.zeros(shape, dtype=np.float32)
        elevation[30, 6] = 1200
        elevation[30, 9] = 3650
        playas = np.zeros_like(land)
        playas[30, [0, 1, 2, 4, 5, 9]] = True
        zones = np.full(shape, earth_real.TUNDRA, dtype=np.uint8)
        zones[30, 7:9] = [earth_real.TAIGA, 0]
        zones[30, 9:11] = earth_real.DESERT
        batches = [(0, 11, np.full(11, 60.0), np.arange(11))]
        with (
            mock.patch.object(earth_real, "read_mask", side_effect=[land, lakes, rivers, playas]),
            mock.patch.object(earth_real, "read_ecoregions", return_value=zones),
            mock.patch.object(earth_real, "read_elevation", return_value=elevation),
            mock.patch.object(earth_real.imagery, "load_source_rgb",
                              return_value=np.zeros((*shape, 3))),
            mock.patch.object(synthetic_earth, "latlon_batches", return_value=batches),
        ):
            paths = {key.removeprefix("earth_"): Path(key) for key in earth_real.FETCH_KEYS}
            codes, heights = earth_real.sample(EARTH, mock.Mock(total=11), paths,
                                         land_ppd=1, raster_ppd=1)
        self.assertEqual(
            [EARTH.biomes[int(code)].id for code in codes],
            ["earth.ocean", "earth.shore", "earth.shore", "earth.tundra",
             "earth.lake", "earth.river", "earth.mountains", "earth.taiga", "earth.plains",
             "earth.salt_flat", "earth.desert"],
        )
        self.assertEqual(heights[9], 3650)

    def test_sample_classifies_real_land_and_water(self) -> None:
        grid = tiny_grid()
        land = np.zeros((360, 720), dtype=bool)
        land[160:180, 330:370] = True  # near 5N, 170E after the roll
        lakes = np.zeros_like(land)
        rivers = np.zeros_like(land)
        elevation = np.full((360, 720), -4000.0, dtype=np.float32)
        elevation[160:180, 330:370] = 200.0
        colour = np.zeros((360, 720, 3), dtype=np.uint8)
        colour[..., 0] = 210  # ocean blue
        colour[..., 2] = 230
        colour[160:180, 330:370] = [110, 110, 90]  # neutral lowland

        batches = [
            (0, 2, np.array([5.0, 5.0]), np.array([170.0, 171.0])),
            (2, 4, np.array([0.0, 0.0]), np.array([10.0, 20.0])),
        ]
        with (
            mock.patch.object(
                earth_real, "read_mask", side_effect=[land, lakes, rivers, np.zeros_like(land)]
            ),
            mock.patch.object(earth_real, "read_ecoregions", return_value=np.zeros_like(land)),
            mock.patch.object(earth_real, "read_elevation", return_value=elevation),
            mock.patch.object(earth_real.imagery, "load_source_rgb", return_value=colour),
            mock.patch.object(synthetic_earth, "latlon_batches", return_value=batches),
        ):
            paths = {key.removeprefix("earth_"): Path(key) for key in earth_real.FETCH_KEYS}
            codes, heights = earth_real.sample(EARTH, grid, paths, land_ppd=2, raster_ppd=2)

        names = [EARTH.biomes[int(code)].id for code in codes]
        self.assertEqual(names[:2], ["earth.plains", "earth.plains"])
        self.assertEqual(names[2:], ["earth.ocean", "earth.ocean"])
        np.testing.assert_allclose(heights[:2], [200.0, 200.0])
        np.testing.assert_allclose(heights[2:], [-4000.0, -4000.0])


if __name__ == "__main__":
    unittest.main()
