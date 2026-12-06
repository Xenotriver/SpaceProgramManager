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
