"""Generate versioned Earth river geometry without modifying the terrain bake."""
import argparse
from collections import defaultdict
import json
from pathlib import Path
import struct

import geopandas as gpd
from h3.api import basic_int as h3
import numpy as np
import shapely as shp

from spm import fetch, imagery
from spm.synthetic_earth import RIVERS

WIDTHS = (50, 150, 350, 750, 1500)
DEPTHS = (0.3, 0.7, 2, 4, 8)


def river_class(rank, kind):
    if kind == "River (Intermittent)":
        return 1
    if kind == "Canal":
        return 3
    return 5 - sum(rank >= threshold for threshold in (3, 5, 7, 9))


def lines(synthetic):
    if synthetic:
        for i, (axis, start, end, cross, slope, amplitude, _) in enumerate(RIVERS):
            t = np.linspace(.03, .97, 512)
            x = start + t * (end - start)
            y = cross + slope * (x - start) + amplitude * np.sin(2 * np.pi * t)
            yield shp.LineString(np.column_stack((x, y) if axis == 'lon' else (y, x))), (5, 5, 4, 3, 2, 4, 5)[i]
        return
    archive = fetch.fetch("earth_rivers", body_key="earth")
    for row in gpd.read_file(archive).itertuples():
        for segment in shp.get_parts(row.geometry):
            yield segment, river_class(row.scalerank, row.featurecla)


def channels(synthetic, widths):
    # Short chunks limit the variation in metres per longitude degree.
    for line, level in lines(synthetic):
        points = shp.get_coordinates(shp.segmentize(line, .015))
        for start in range(0, len(points) - 1, 64):
            xy = points[start:start + 65]
            scale = np.array([np.cos(np.radians(xy[:, 1].mean())), 1.])
            path = shp.LineString(xy * scale)
            shape = path.buffer(widths[level - 1] / 222390, quad_segs=3)
            yield shp.transform(shape, lambda coords: coords / scale), level, xy


def partitions(cell, water):
    lat, lon = h3.cell_to_latlng(cell)
    boundary = shp.Polygon([(x + round((lon - x) / 360) * 360, y)
                            for y, x in h3.cell_to_boundary(cell)])
    remaining = boundary
    parts = []
    for level, polygon in water:
        if not polygon.intersects(remaining):
            continue
        wet = remaining.intersection(polygon)
        parts.extend((level, p) for p in shp.get_parts(wet) if p.area > 1e-14)
        remaining = remaining.difference(polygon)
    if not parts:
        return
    parts.extend((0, p) for p in shp.get_parts(remaining) if p.area > 1e-14)
    # Part IDs are stable for this fingerprint. The largest dry bank is the default.
    for level, poly in sorted(parts, key=lambda p: (p[0], -p[1].area)):
        vertices = shp.get_coordinates(shp.constrained_delaunay_triangles(poly))
        if len(vertices):
            yield level, vertices.reshape(-1, 4, 2)[:, :3].astype('<f8')


def records(synthetic, widths):
    groups = defaultdict(set)
    shapes, classes = [], []
    for poly, level, coords in channels(synthetic, widths):
        shapes.append(poly)
        classes.append(level)
        for cell in {h3.latlng_to_cell(y, x, 6) for x, y in coords}:
            for neighbor in h3.grid_disk(cell, 1):
                y, x = h3.cell_to_latlng(neighbor)
                groups[(int(x), int(y))].add(neighbor)
    tree = shp.STRtree(shapes)
    for x, y in sorted(groups):
        ids = sorted(tree.query(shp.box(x - 1.6, y - 1.6, x + 1.6, y + 1.6)))
        water = []
        for level in range(5, 0, -1):
            selected = [shapes[i] for i in ids if classes[i] == level]
            if selected:
                shape = shp.union_all(selected)
                shp.prepare(shape)
                water.append((level, shape))
        for cell in sorted(groups[x, y]):
            parts = list(partitions(cell, water))
            if parts:
                yield cell, parts


def globe_lines(synthetic):
    # The overview only needs major channels. Keep enough samples to follow
    # the globe's curvature, even along very straight reaches.
    for line, level in lines(synthetic):
        if level >= 4:
            simple = shp.segmentize(shp.simplify(line, .08), 1)
            yield np.round(shp.get_coordinates(simple), 5).tolist()


def bake(root, synthetic=False, widths=WIDTHS, depths=DEPTHS):
    manifest = imagery.read_manifest(root / 'manifest.json')
    if (manifest['body']['key'], manifest['regionResolution'], manifest['fineResolution']) != ('earth', 3, 6):
        raise ValueError('Earth Res3/6 required')
    if synthetic != ('Synthetic' in manifest['sources']['dem']):
        raise ValueError('Use --synthetic only for a synthetic Earth bake')
    if any(not np.isfinite(v) or v <= 0 for v in (*widths, *depths)):
        raise ValueError('Invalid channel profile')
    temp = root / 'rivers.bin.part'
    count = 0
    with temp.open('wb') as out:
        out.write(struct.pack('<10d', *widths, *depths))
        for cell, parts in records(synthetic, widths):
            data = b''.join(struct.pack('<BI', level, len(t)) + t.tobytes() for level, t in parts)
            out.write(struct.pack('<QI', cell, len(data)))
            out.write(data)
            count += 1
    if not count:
        raise ValueError('No river channels')
    meta = dict(format='spm-rivers', version=1, generatedUtc=manifest['generatedUtc'],
                globe=list(globe_lines(synthetic)), cellCount=count, tilesSha256=imagery._sha256(root / manifest['tilesFile']),
                source='synthetic' if synthetic else fetch.SOURCES['earth_rivers'].sha256,
                riversSha256=imagery._sha256(temp))
    header = root / 'rivers.json.part'
    header.write_text(json.dumps(meta, indent=2), encoding='utf8')
    temp.replace(root / 'rivers.bin')
    header.replace(root / 'rivers.json')
    print(count, 'river cells', meta['riversSha256'])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out', dest='root', type=Path, default=Path('data/earth'))
    parser.add_argument('--synthetic', action='store_true')
    parser.add_argument('--widths', type=float, nargs=5, default=WIDTHS)
    parser.add_argument('--depths', type=float, nargs=5, default=DEPTHS)
    bake(**vars(parser.parse_args()))
