"""Coastline geometry controls for synthetic land and an optional real bake."""

import hashlib
import json
import os
from pathlib import Path
import struct
import sys
import unittest

from h3.api import basic_int as h3
import numpy as np
import shapely as shp

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from bake_coast import clip_cells, patches  # noqa: E402
from audit_earth_coast import SITES  # noqa: E402


class CoastTests(unittest.TestCase):
    def test_island_with_hole_survives_inside_one_ocean_cell(self):
        cell = h3.latlng_to_cell(25, -81, 6)
        lat, lon = h3.cell_to_latlng(cell)
        island = shp.box(lon + .002, lat, lon + .012, lat + .01)
        hole = shp.box(lon + .004, lat + .002, lon + .009, lat + .006)
        land = island.difference(hole)
        result = dict(patches(np.array([land])))
        self.assertEqual(list(result), [cell])
        surface = shp.union_all(shp.polygons(result[cell]))
        self.assertLess(surface.symmetric_difference(land).area / land.area, .002)
        self.assertFalse(surface.covers(hole.centroid))
        self.assertFalse(surface.covers(shp.Point(lon, lat)))

    def test_uniform_cells_do_not_emit_geometry(self):
        cell = h3.latlng_to_cell(0, 0, 6)
        self.assertFalse(list(clip_cells([cell], shp.box(-1, -1, 1, 1))))
        self.assertFalse(list(clip_cells([cell], shp.box(20, 20, 21, 21))))

    def test_island_across_date_line_stays_local(self):
        land = np.array([shp.box(179.96, 0, 180, .04), shp.box(-180, 0, -179.96, .04)])
        results = dict(patches(land))
        self.assertTrue(results)
        area = sum(shp.area(shp.polygons(t)).sum() for t in results.values())
        self.assertAlmostEqual(area, .08 * .04, delta=.00001)

    @unittest.skipUnless(os.getenv("SPM_REAL_EARTH"), "requires a real Earth bake")
    def test_real_render_triangles_and_fingerprint(self):
        root = Path(os.environ["SPM_REAL_EARTH"])
        if not (root / "coast.json").exists():
            self.skipTest("optional coastline unavailable")
        meta = json.loads((root / "coast.json").read_text(encoding="utf-8"))
        manifest = json.loads((root / "manifest.json").read_text(encoding="utf-8"))
        self.assertEqual(meta["generatedUtc"], manifest["generatedUtc"])
        self.assertEqual(meta["regionCount"], len(manifest["regions"]))
        for key, file in [("tilesSha256", "fine.bin"), ("coastSha256", "coast.bin")]:
            with (root / file).open("rb") as stream:
                self.assertEqual(meta[key], hashlib.file_digest(stream, "sha256").hexdigest().upper())
        data = (root / "coast.bin").read_bytes()
        offsets = {}
        cursor = 0
        while cursor < len(data):
            cell, count = struct.unpack_from("<QI", data, cursor)
            self.assertGreater(count, 0)
            self.assertNotIn(cell, offsets)
            offsets[cell] = (cursor + 12, count)
            cursor += 12 + count * 24
        self.assertEqual(cursor, len(data))
        self.assertEqual(len(offsets), meta["cellCount"])
        for name, (lat, lon) in SITES.items():
            with self.subTest(name=name):
                cell = h3.latlng_to_cell(lat, lon, 6)
                if name in {"Orlando", "Lake Okeechobee", "Atlantic"}:
                    self.assertNotIn(cell, offsets)
                    continue
                start, n = offsets[cell]
                xy = np.frombuffer(data, "<f4", n * 6, start).reshape(-1, 3, 2)
                surface = shp.union_all(shp.polygons(xy))
                self.assertEqual(surface.covers(shp.Point(lon, lat)), name != "Cape Canaveral sea")
