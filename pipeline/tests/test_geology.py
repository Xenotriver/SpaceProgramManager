"""Keep the baked regional proxy compatible with the simulation reader."""

import json
import sys
import tempfile
import unittest
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from spm import export, hexify  # noqa: E402
from spm.bodies import MARS  # noqa: E402


class GeologyTests(unittest.TestCase):
    def test_geology_version_and_regional_grade_use_local_relief_and_impacts(self):
        grid = hexify.enumerate_grid(0, 1)
        elevation = np.zeros(grid.total)
        craters = np.zeros(grid.total, dtype=np.uint8)
        start, end = grid.region_slice(1)
        elevation[start] = 1000
        craters[start:end] = 1
        with tempfile.TemporaryDirectory() as directory:
            path = export.write_tiles(
                MARS, grid, dominant=np.zeros(grid.total), elevation_m=elevation,
                crater_kinds=craters, region_dominant=np.zeros(len(grid.region_ids)),
                out_dir=Path(directory),
            )
            manifest = json.loads(path.read_text(encoding="utf-8"))
        self.assertEqual(1, manifest["geologyVersion"])
        self.assertEqual(10, manifest["regions"][0]["oreGradeV1"])
        self.assertEqual(34, manifest["regions"][1]["oreGradeV1"])
