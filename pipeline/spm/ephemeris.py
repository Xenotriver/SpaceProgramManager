"""Bake a compact, daily geocentric Moon series from an official DE440 SPK.

The source kernel is kept outside the repository. The output is an embedded
runtime asset: position in km and velocity in km/s, both in the ICRF frame.
Hermite interpolation uses the velocity to retain smooth hourly geometry.
"""

from __future__ import annotations

import argparse
import hashlib
import struct
from datetime import date
from pathlib import Path

SOURCE_MD5 = "c9d581bfd84209dbeee8b1583939b148"
MAGIC = b"SPMEPH1\0"
START = date(1946, 1, 1)
END = date(2201, 1, 2)  # exclusive; extra endpoint interpolates all of 2200
SECONDS_PER_DAY = 86_400


def bake(kernel_path: Path, output_path: Path) -> int:
    from jplephem.spk import SPK

    digest = hashlib.md5()  # noqa: S324 - compare with NAIF's published checksum
    with kernel_path.open("rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(block)
    if digest.hexdigest() != SOURCE_MD5:
        raise ValueError("DE440 kernel checksum differs from the NAIF release")

    kernel = SPK.open(str(kernel_path))
    count = END.toordinal() - START.toordinal()
    output_path.parent.mkdir(parents=True, exist_ok=True)
    try:
        moon = kernel[3, 301]
        earth = kernel[3, 399]
        with output_path.open("wb") as output:
            output.write(struct.pack("<8siii", MAGIC, START.toordinal(),
                                     count, SECONDS_PER_DAY))
            for offset in range(count):
                day = date.fromordinal(START.toordinal() + offset)
                # JPL SPK accepts Julian Ephemeris Date. UTC-to-TDB is below
                # one minute for this game's window-resolution use case.
                julian_day = day.toordinal() + 1721424.5
                moon_pos, moon_vel = moon.compute_and_differentiate(julian_day)
                earth_pos, earth_vel = earth.compute_and_differentiate(julian_day)
                position = moon_pos - earth_pos
                velocity = (moon_vel - earth_vel) / SECONDS_PER_DAY
                output.write(struct.pack("<6d", *position, *velocity))
    finally:
        kernel.close()
    return count


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("kernel", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    count = bake(args.kernel, args.output)
    print(f"wrote {count} DE440 Moon samples to {args.output}")


if __name__ == "__main__":
    main()
