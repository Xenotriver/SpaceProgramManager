# Offline lunar ephemeris

`Sim/Mission/EphemerisAssets/moon_de440_daily.bin` is a compact, embedded
series of the Moon's geocentric ICRF position and velocity. It is generated
from the official [JPL NAIF DE440 kernel](https://naif.jpl.nasa.gov/pub/naif/generic_kernels/spk/planets/de440.bsp)
using `pipeline/spm/ephemeris.py`. The source kernel stays outside the repo.
The [NAIF checksum listing](https://naif.jpl.nasa.gov/pub/naif/generic_kernels/spk/planets/aa_checksums.txt)
publishes MD5 `c9d581bfd84209dbeee8b1583939b148`, which the exporter checks
before it writes anything. The full kernel is needed because the smaller
`de440s.bsp` ends in 2150, before the planned 2200 limit.

The asset has one position and velocity sample per UTC day from 1946-01-01
through 2201-01-01 (the last sample is an interpolation endpoint). The runtime
uses cubic Hermite interpolation and refuses dates outside 1946-01-01 through
2200-12-31. The exporter passes a UTC Julian day directly to the kernel's TDB
time argument; the resulting sub-minute time-scale error is acceptable for
hourly window search, but not for a precision lunar landing solution.
The generated asset's SHA-256 is
`6df1349468ba2f586359b33bfa89714cb9d8badc4702fcf532c6bac4b25aa5cf`.

To reproduce the asset with Python 3.13 and `pipeline/requirements.txt`:

```powershell
$env:PYTHONPATH = 'pipeline'
python -m spm.ephemeris 'D:\LTC Tools\ephemeris\de440.bsp' `
  'Sim\Mission\EphemerisAssets\moon_de440_daily.bin'
```

The current `MoonWindowFinder` ranks launch and first-orbit transfer-burn times
from the launch latitude/longitude, parking orbit and date-dependent Moon
position. It uses a Hohmann flight-time estimate and angular approach risk.
`MissionPlanner` provides an approximate delta-v budget. Neither is yet a
numerical translunar trajectory, capture or landing calculation; their results
must be checked by the later mission executor before any success is awarded.

## M8 strategic freight

The supply planner reads a separate embedded series of heliocentric Earth
and Mars barycenter positions in ICRF km. Each UTC day is six little-endian
float32 values in Earth XYZ, Mars XYZ order. It uses the same DE440 checksum,
start date and final interpolation endpoint as the lunar export. To rebuild
from the repository root with the pipeline dependencies installed, run

```bash
PYTHONPATH=pipeline python -m spm.cargo_ephemeris /path/to/de440.bsp Sim/Mission/EphemerisAssets/cargo_de440_daily.bin
```

The generated SHA-256 is
`206bb7ad587c0a4ce8763d97176b961d32ab7670002f527a6f368947e377e55c`.
The original kernel remains outside version control.

The planner looks for daily departures with a destination direction within
4 degrees of the opposite heliocentric radius vector after 259 days.
Lunar endpoints include the geocentric Moon offset. Freight between Earth
and the Moon uses the next UTC day with duration scaled by lunar distance.
Delta-v values are gameplay allowances. These estimates are independent of
the existing guided-flight records and have no navigation precision guarantee.
