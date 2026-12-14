# Hardware benchmarks and first rocket flights

The test stand is a parameter-to-outcome model, not an engine database. These
published targets bound **specific historical variants**; they do not justify
using an arbitrary design as a flight-qualified replica. Sources below are
secondary summaries and should be checked against primary archives before
tighter accuracy claims. The benchmark catalogue and ±10% regression checks
live in `Sim/Hardware/EngineBenchmarks.cs` and `Sim.Tests/EngineBenchmarkTests.cs`.

| Preset | Published sea-level thrust | Published flight burn | Test-stand result at 0 km | Source |
|---|---:|---:|---:|---|
| XLR11 6000C4 (four chambers) | 26.7 kN | not pinned (aircraft fuel supply varied) | ~26.5 kN | [Reaction Motors XLR11](https://en.wikipedia.org/wiki/Reaction_Motors_XLR11), original 6000C4; not the uprated RM-13 |
| WAC Corporal sustainer | 6.7 kN | 47 s | ~6.8 kN / 46.6 s | [WAC Corporal](https://en.wikipedia.org/wiki/WAC_Corporal), sustainer, not Tiny Tim booster |
| A-4 / V-2 | ~245 kN (25 tonnes-force) | ~65 s | ~255 kN / 67.4 s | [V-2 rocket](https://en.wikipedia.org/wiki/V-2_rocket), powered ascent |
| Viking XLR10-RM-2 | 92.5 kN | 103 s (vehicle figure) | ~91.5 kN / 103.5 s | [Viking sounding rocket](https://en.wikipedia.org/wiki/Viking_(rocket)), first model |

The A-4 and RD-100 no longer share the generic turbopump default; their
chamber/nozzle dimensions and pressure are distinct. RD-100 has no independently
pinned performance benchmark here and remains stylized. Tiny Tim has a
24-nozzle short-impulse booster reference (~220 kN peak for ~0.6 s) that the
current single-equivalent-nozzle SRM evaluator cannot reproduce: it remains
**stylized**, not silently tuned to an impossible target. KS-50 also has no
independently verified performance target. Dry-mass, reliability, gameplay
prices and the flight apogees are **not historically calibrated**.
The WAC preset still uses the available RFNA/aniline pair as a surrogate for
the historical RFNA/furfuryl alcohol mixture; matching thrust and duration
does not validate its chemistry.

## One-stage vertical flight (M6 first vehicle slice)

The Rockets screen under `H` → `F` → Test rockets assembles one **finished**
catalogue or released engine into a rocket, consuming metals and chemicals. An unflown
rocket may be disassembled to return that engine. An operational landing or
offshore pad in the active region allows one vertical flight; flight results
persist and the same rocket cannot be launched or disassembled again.

The initial assembly uses explicit dry structure mass, propellant mass and
diameter. The UI offers preset-specific starting values; CLI automation can
override them. Solid motors carry their own fixed grain mass. The deterministic
flight integrator steps at 0.25 s with inverse-square gravity, altitude-driven
Earth/Mars ambient thrust and a simple exponential-density, constant-Cd drag
law. It reports liftoff, apogee, flight/burn duration, initial TWR and ideal
vacuum delta-v. It stops on ground impact or after two simulated hours.
There is **no** guidance, staging, thrust-curve playback, detailed atmosphere,
wind, terrain launch elevation, payload, orbit insertion or recovery. A
successful vertical test is not a mission completion or an orbital launch.
The default structure masses and coefficients are gameplay approximations;
realistic historical apogees have **not** been established.

The saved `rockets` list belongs to campaign metadata v6, alongside inventory
and factory queues. It stores one engine id, structure/fuel mass, diameter and
an optional immutable flight result per rocket. v1–v5 files migrate in memory
to an empty list; invalid v6 rocket data refuses loading. The region shard
still owns launch-pad placement. A launch never mutates the bake fingerprint.
