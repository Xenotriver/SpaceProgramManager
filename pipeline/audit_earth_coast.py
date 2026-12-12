"""Read-only M6.5 Earth Res6 audit. Requires the real bake and cached archives."""

import argparse
import hashlib
import json
import struct
from pathlib import Path

import geopandas as gpd
from h3.api import basic_int as h3
from shapely.geometry import Point, Polygon
from shapely.ops import unary_union

from spm import config, earth_real, fetch, imagery


SITES = {
    "Orlando": (28.538, -81.379),
    "Lake Okeechobee": (26.95, -80.8),
    "Cape Canaveral land": (28.46, -80.54),
    "Cape Canaveral sea": (28.46, -80.53),
    "Kennedy Space Center": (28.572, -80.649),
    "Key Largo": (25.086, -80.447),
    "Marathon": (24.727, -81.051),
    "Key West": (24.555, -81.78),
    "Atlantic": (28.46, -79.9),
}


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest().upper()


def audit(root: Path, cache: Path) -> None:
    manifest = imagery.read_manifest(root / "manifest.json")
    regions = manifest["regions"]
    fingerprint = (manifest["body"]["key"], manifest["regionResolution"],
                   manifest["fineResolution"], len(regions), manifest["generatedUtc"])
    print("fingerprint", *fingerprint)
    if (fingerprint[:4] != ("earth", 3, 6, h3.get_num_cells(3))
            or manifest["recordBytes"] != config.RECORD_BYTES
            or manifest["tileHeaderBytes"] != config.TILE_HEADER_BYTES):
        raise ValueError("Expected complete Earth Res3/Res6 coverage")

    for key in earth_real.FETCH_KEYS:
        source = fetch.SOURCES[key]
        path = cache / source.filename
        if path.stat().st_size != source.size or digest(path) != source.sha256:
            raise ValueError(f"Unverified source: {key}")

    tiles = root / manifest["tilesFile"]
    tile_hash = digest(tiles)
    print("fine.bin SHA-256", tile_hash)
    if tile_hash != "8C018828F2D6F4947A418F284013A33E8C6CE49143A964BDAD4409E0A10BE7B6":
        raise ValueError("Tiles differ from the audited M6.5 baseline")
    offsets = {}
    with tiles.open("rb") as stream:
        for region in regions:
            parent = int(region["index"])
            if parent in offsets or not h3.is_valid_cell(parent) or h3.get_resolution(parent) != 3:
                raise ValueError(f"Invalid region {parent}")
            count = h3.cell_to_children_size(parent, 6)
            size = config.TILE_HEADER_BYTES + count * config.RECORD_BYTES
            if (region["hexCount"], region["offset"], region["length"]) != (count, stream.tell(), size):
                raise ValueError(f"Invalid index for region {parent}")
            header = struct.unpack("<4sHHHHII", stream.read(config.TILE_HEADER_BYTES))
            if header != (config.TILE_MAGIC, config.TILE_FORMAT_VERSION, 6, 3, 0, count, 0):
                raise ValueError(f"Invalid header for region {parent}")
            offsets[parent] = stream.tell()
            stream.seek(count * config.RECORD_BYTES, 1)
        if stream.tell() != tiles.stat().st_size:
            raise ValueError("Unexpected tile file size")

        for name, key, width in [("imagery", "color", 3), ("fluid", "fluid", 1)]:
            meta = json.loads((root / f"{name}.json").read_text(encoding="utf-8"))
            binary = root / meta[key + "File"]
            if (meta["body"]["key"] != "earth" or meta["source"]["synthetic"]
                    or (meta["regionResolution"], meta["fineResolution"]) != (3, 6)
                    or meta["bytesPerHex"] != width
                    or meta["hexCount"] != h3.get_num_cells(6)
                    or binary.stat().st_size != width * h3.get_num_cells(6)
                    or digest(binary) != meta[key + "Sha256"]):
                raise ValueError(f"Invalid {name} sidecar")
            print(name, meta[key + "Sha256"])

        land = gpd.read_file(cache / fetch.SOURCES["earth_land"].filename,
                             bbox=(-82, 24, -79, 29))
        coast = unary_union(land.clip((-82, 24, -79, 29)).geometry)
        print("site | region/ordinal | biome | m | point on land | centroid on land | land %")
        for name, (lat, lon) in SITES.items():
            cell = h3.latlng_to_cell(lat, lon, 6)
            parent = h3.cell_to_parent(cell, 3)
            pos = h3.cell_to_child_pos(cell, 3)
            stream.seek(offsets[parent] + pos * config.RECORD_BYTES)
            code, height, _ = struct.unpack("<BhB", stream.read(config.RECORD_BYTES))
            polygon = Polygon([(x, y) for y, x in h3.cell_to_boundary(cell)])
            # Local planar estimate for diagnostics only. Inland waters are separate.
            cover = polygon.intersection(coast).area / polygon.area
            center = Point(*reversed(h3.cell_to_latlng(cell)))
            print(f"{name} | {parent}/{pos} | {manifest['biomes'][code]['id']} | {height} "
                  f"| {coast.covers(Point(lon, lat))} | {coast.covers(center)} | {cover:.1%}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=config.DATA_DIR / "earth")
    parser.add_argument("--cache", type=Path, default=config.CACHE_DIR / "earth")
    args = parser.parse_args()
    audit(args.root, args.cache)
