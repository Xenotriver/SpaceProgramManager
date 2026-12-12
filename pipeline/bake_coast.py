"""Bake optional land triangles for mixed Earth Res6 cells. Never writes tiles."""

import argparse
from collections import defaultdict
import hashlib
import json
from pathlib import Path
import struct

import geopandas as gpd
from h3.api import basic_int as h3
import numpy as np
import shapely as shp

from spm import config, fetch, imagery
from spm.bodies import EARTH


def coastal_cells(land):
    """Cover boundary segments and their neighbours, including tiny islands."""
    points = shp.get_coordinates(shp.segmentize(shp.boundary(land), 0.02))
    seeds = {h3.latlng_to_cell(lat, lon, 6) for lon, lat in points
             if abs(lat) < EARTH.pole_latitude_deg + 0.2}
    cells = set()
    for seed in seeds:
        cells.update(h3.grid_disk(seed, 1))
    groups = defaultdict(list)
    for cell in sorted(cells):
        lat, lon = h3.cell_to_latlng(cell)
        if abs(lat) < EARTH.pole_latitude_deg:
            groups[(int(lon // 2), int(lat // 2))].append(cell)
    return groups


def clip_cells(cells, land):
    """Intersect one batch with land. Store only mixed cells in lon/lat degrees."""
    polygons = []
    for cell in cells:
        _, center = h3.cell_to_latlng(cell)
        polygons.append(shp.Polygon([(x + 360 * round((center - x) / 360), y)
                                     for y, x in h3.cell_to_boundary(cell)]))
    clipped = shp.intersection(polygons, land)
    fraction = shp.area(clipped) / shp.area(polygons)
    mixed = np.flatnonzero((fraction > 1e-8) & (fraction < 1 - 1e-8))
    triangles = shp.constrained_delaunay_triangles(clipped[mixed])
    for i, shape in zip(mixed, triangles, strict=True):
        # Triangles are closed rings. Omit their repeated final point.
        xy = shp.get_coordinates(shape).reshape(-1, 4, 2)[:, :3]
        if len(xy):
            yield cells[i], xy.astype("<f4")


def patches(land):
    tree = shp.STRtree(land)
    groups = coastal_cells(land)
    print(f"[coast] {len(groups)} coastal batches", flush=True)
    for x, y in sorted(groups):
        # Clip locally so each cell avoids intersecting a whole continent.
        parts = []
        for shift in ([0, 360] if x == 89 else [0, -360] if x == -90 else [0]):
            left, bottom = 2*x - 0.25 - shift, 2*y - 0.25
            bounds = (left, bottom, left + 2.5, bottom + 2.5)
            ids = tree.query(shp.box(*bounds))
            local = shp.clip_by_rect(land[ids], *bounds)
            if shift:
                local = shp.transform(local, lambda xy: xy + [shift, 0])
            parts.extend(shp.make_valid(local))
        yield from clip_cells(groups[x, y], shp.union_all(parts))


def bake(root: Path):
    manifest = imagery.read_manifest(root / "manifest.json")
    if (manifest["body"]["key"], manifest["regionResolution"], manifest["fineResolution"],
            len(manifest["regions"])) != ("earth", 3, 6, h3.get_num_cells(3)) or (
            "Natural Earth" not in manifest["sources"].get("geology", "")):
        raise ValueError("Requires a real Earth Res3/6 bake")
    archive = fetch.fetch("earth_land", body_key="earth")
    land = shp.get_parts(gpd.read_file(archive).geometry.values)
    temporary = root / "coast.bin.part"
    count = 0
    with temporary.open("wb") as stream:
        for cell, triangles in patches(land):
            stream.write(struct.pack("<QI", cell, len(triangles)))
            stream.write(triangles.tobytes())
            count += 1
    if not count:
        raise ValueError("No mixed cells found")
    meta = {
        "format": "spm-coast", "version": 1, "bodyKey": "earth",
        "generatedUtc": manifest["generatedUtc"], "regionCount": len(manifest["regions"]),
        "regionResolution": 3, "fineResolution": 6, "cellCount": count,
        "source": "Natural Earth 1:10m land (public domain)",
        "sourceUrl": fetch.SOURCES["earth_land"].url,
        "sourceSha256": fetch.SOURCES["earth_land"].sha256,
        "tilesSha256": imagery._sha256(root / manifest["tilesFile"]),
        "coastSha256": imagery._sha256(temporary),
    }
    sidecar = root / "coast.json.part"
    sidecar.write_text(json.dumps(meta, indent=2), encoding="utf-8")
    temporary.replace(root / "coast.bin")
    sidecar.replace(root / "coast.json")
    print(f"[coast] {count} mixed cells, SHA-256 {meta['coastSha256']}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, default=config.DATA_DIR / "earth")
    bake(parser.parse_args().out)
