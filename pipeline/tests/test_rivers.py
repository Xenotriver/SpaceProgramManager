import sys
import unittest
from pathlib import Path
import shapely as shp
from h3.api import basic_int as h3

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from bake_rivers import river_class, partitions


class RiverTests(unittest.TestCase):
    def test_rank_and_special_features(self):
        self.assertEqual([river_class(r, 'River') for r in range(13)],
                         [5, 5, 5, 4, 4, 3, 3, 2, 2, 1, 1, 1, 1])
        self.assertEqual(river_class(1, 'River (Intermittent)'), 1)
        self.assertEqual(river_class(8, 'Canal'), 3)

    def test_confluence_partitions_area_without_overlap(self):
        cell = h3.latlng_to_cell(44, 24, 6)
        y, x = h3.cell_to_latlng(cell)
        shape = shp.Polygon([(b, a) for a, b in h3.cell_to_boundary(cell)])
        water = [(5, shp.box(x-.006, y-1, x+.006, y+1)),
                 (2, shp.box(x-1, y-.001, x, y+.001))]
        pieces = list(partitions(cell, water))
        self.assertEqual([k for k, _ in pieces].count(0), 3)
        triangles = [shp.Polygon(t) for _, coords in pieces for t in coords]
        self.assertAlmostEqual(sum(t.area for t in triangles), shape.area, places=10)
        self.assertAlmostEqual(shp.union_all(triangles).area, shape.area, places=10)
