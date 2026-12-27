"""Rebuild the small, offline civilian service directory used by Sim.

Natural Earth 1:10m cultural vectors, public domain.
https://www.naturalearthdata.com/downloads/10m-cultural-vectors/
The proximity thresholds are game rules, not a timetable or a historical survey.
"""
import argparse
from pathlib import Path

import geopandas as gpd
import numpy as np
import pooch
import shapely

ROOT = Path(__file__).resolve().parents[1]
SOURCES = {
    "populated_places": "cd149186f03d2603e0410da399b980a4357d0ac32d3a2305a49ed3dffcc41d7b",
    "railroads": "0bce64d1bb7ce1178810f0a341322b0459acb0689a61016259ef38f75abed0a4",
    "ports": "1824cccd897a6c2ad546abbaf1f3545d51cff4bddfbda40244a1ad1ab1e4371d",
    "airports": "a29e335cb67e1e4c131ded1772e0d7074cf1c677bd27d25cf2f2c440c27d7db3",
}


def layer(name, cache):
    filename = f"ne_10m_{name}.zip"
    archive = pooch.retrieve(
        f"https://naturalearth.s3.amazonaws.com/10m_cultural/{filename}",
        known_hash="sha256:" + SOURCES[name], path=cache, fname=filename,
    )
    return gpd.read_file(archive)


def directory(cache):
    places = layer("populated_places", cache)
    places = places[~places.FEATURECLA.isin(
        ["Historic place", "Meteorological Station", "Scientific station"])]
    # Estimate local distances in metres with the Mercator scale at each city.
    points = places.to_crs(3857).geometry.to_numpy()
    scale = np.cos(np.radians(places.geometry.y.to_numpy()))

    def nearby(features, metres):
        shapes = features.to_crs(3857).geometry.to_numpy()
        closest = shapely.STRtree(shapes).nearest(points)
        return shapely.distance(points, shapes[closest]) * scale <= metres

    rail = layer("railroads", cache)
    airports = layer("airports", cache)
    services = {
        "R": nearby(rail[rail.featurecla == "Railroad"], 5000),
        "P": nearby(layer("ports", cache), 15000),
        "A": nearby(airports[airports["type"].isin(
            ["major", "mid", "small", "major and military", "mid and military"])], 30000),
    }
    # Prefer the largest settlement when a short search name is ambiguous.
    rows = []
    for i, city in enumerate(places.itertuples()):
        codes = "".join(code for code, mask in services.items() if mask[i])
        if not codes:
            continue
        alias = city.NAMEASCII if city.NAMEASCII != city.NAME else ""
        fields = [city.NAME, alias, city.ADM0_A3,
                  f"{city.geometry.y:.6f}", f"{city.geometry.x:.6f}", codes]
        if any(not isinstance(s, str) or "\t" in s or "\n" in s for s in fields):
            raise ValueError(f"Bad settlement record: {fields}")
        rows.append((-city.POP_MAX, "\t".join(fields)))
    return "\n".join(row for _, row in sorted(rows)) + "\n"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cache", type=Path, default=ROOT / "pipeline/.cache/earth")
    parser.add_argument("--output", type=Path, default=ROOT / "Sim/World/earth-terminals.tsv")
    args = parser.parse_args()
    data = directory(args.cache)
    args.output.write_text(data, encoding="utf-8", newline="\n")
    print(f"Wrote {len(data.splitlines())} settlements to {args.output}")
