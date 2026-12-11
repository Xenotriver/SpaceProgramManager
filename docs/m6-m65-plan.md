# M6 and M6.5 completion plan

This is the repository's implementation checklist for the mission-control game
loop. `roadmap.md` records milestone status; this document specifies the
remaining behaviour. The older external design summary is background context
where it agrees with the current res-6 fine hex / res-3 region bake.

## M6 closure order (2026-12-08)

1. Implemented the Godot lunar authorization click and reload smoke on a
   writable Earth test slot. It also checks that skipping replay leaves the
   campaign file intact.
2. Connect ascent to transfer: terminal inertial state, coast-to-burn
   integration and a saved staged TLI fuel debit are implemented, with C#
   flight coverage and the Godot click-to-reload smoke.
3. Implemented impulsive lunar orbit insertion with onboard fuel and saved
   achieved orbital elements. Flight Control reports the result.
4. Add selected-hex lunar descent, fuel use, outcome and surface payload.
5. Finish Flight Control targets, margins, risk and blocking reasons.
6. Lunar ascent and transfer telemetry replay after saving, ending with the
   insertion or flyby outcome. The wait to a launch window advances normal
   simulation steps and stops for pending decisions or installation failures.
   Add descent playback with landing.
7. Finish modular pads, engine-family development, quality control and
   delegated production, while retaining player launch approval.
8. Complete three-body orbital goals, Earth recovery, constellation campaigns,
   programs, contracts and operational satellite communications.
9. Run end-to-end save, migration, bake-fingerprint, Python, C#, Godot and frame
   gates before marking M6 complete. Earth rebake, batteries and refined
   sunlight remain in M6.5.

## Player loop

1. Select the 1946 founding scenario (1969 and 2000 remain disabled until
   their starting economies and inventories exist). The game clock is UTC
   elapsed from the scenario epoch.
2. Produce engines, tanks, structures and uncrewed payloads. Assemble a rocket
   from available parts or choose a produced launcher awaiting payload
   integration. Inventory is physical and belongs to a body. Credits, science,
   programs and engine-family development units are shared by the agency.
3. Optionally select a contract. Select Earth, Moon or Mars and a mission goal.
   The interface is a flight-control centre; there is no manual cockpit.
4. For an Earth-to-Moon flight, choose an Earth launch complex and parking
   orbit (periapsis, apoapsis, inclination), transfer time and approach, then
   choose a lunar orbit with the same elements or a landing hex. Mark existing
   launch complexes on Earth. Check rocket/pad compatibility once multiple pad
   classes exist.
5. The computer recommends a risk-aware window and reports performance ranges,
   margins and blocking reasons. The player can edit the targets and request
   an override of a *prediction*. Override cannot invent missing hardware,
   propellant or an operational pad.
6. Launch is computed from a deterministic 3D guided trajectory, with staging,
   gravity, atmosphere and engine performance. Replay may be watched or
   skipped; both paths commit the same outcome and advance whole game hours.
   Waiting for a window simulates intervening events and stops for an important
   decision or failure. Earth-to-Moon is one way; lunar return and Mars transfer
   are later milestones.

## Orbital and communications goals

- Support orbital missions around Earth, Moon and Mars, plus Earth-to-Moon
  transfer, lunar orbit insertion and landing. Payloads include satellites,
  probes, landers and rovers, with Earth orbital recovery where applicable.
- For geosynchronous satellites, select the target area on the globe. For a
  constellation, select orbital height, inclination and angular separation;
  support several launches and several satellites per launch. Persist each
  satellite, its finite service life and degradation.
- Use one visibility model for ground stations, tracking facilities and active
  satellites. Feed communication availability to mission operations and site
  scores. Tracking installations may support launches from other regions.

## Production and progression

- Launch complexes are modular facilities: pad, hangar, tanks, trench, tower,
  control and tracking modules. Modules in one region form one complex.
- Programs and contracts unlock missions and fund progress. Test runs and
  flights produce shared engine-family development units. A delegated manager
  may queue production and tests; player approval is required for launch.
- Keep `Sim` deterministic and independent of Godot. Building placement and
  removal remain in `CampaignState`; persistence remains behind a campaign
  service.

## Physics and data acceptance

- Use date-indexed offline JPL DE440 ephemeris for Earth/Moon geometry from
  1946 to 2200. Refuse new transfers outside the data range. An approximate
  patched-conic delta-v budget is already implemented, but does not satisfy
  the launch-window or flight-simulation requirement.
- Earth rebake: sample ESA WorldCover 2021 land cover and the 1991–2020 Köppen
  climate map. Preserve Natural Earth water as the authoritative water mask.
  Add desert, savanna and tropical forest biomes, and verify representative
  locations on several continents. Stream source rasters rather than loading
  all source tiles into memory.
- Site solar score is long-term usable-light fraction, including local day,
  seasons, body tilt and terrain horizon. Runtime power uses current sunlight,
  with batteries that charge, discharge and persist. Lunar polar horizon uses
  the LOLA terrain source at a finer angular scale than the fine hex when
  available.
- Rover grades use the elevation difference and travelled distance, including
  cross-region legs. This is implemented; route timing needs gameplay review.

## Save and delivery sequence

1. Finish v7 agency slots with one shared clock/economy and one body state per
   bake; integrate the runtime, slot browser and service. Existing v1–v6 slots
   remain archived and incompatible. Never overwrite them automatically.
   Reject changed bake fingerprints before loading or writing.
2. Add mission assets, planned missions, launch results and satellites to the
   agency root. Lunar flight outcomes use v8 with a tested v7 in-memory migration.
3. If battery state changes the layout, introduce v9 with a v8 migration that
   checks all fingerprints. A new Earth bake invalidates old Earth fingerprints;
   incompatible saves stay untouched.
4. Complete M6 guided flights and mission-control UI before claiming M6 done.
   Complete M6.5 terrain/solar/power/comms/rebake before claiming M6.5 done.
   Run build, C# and Python tests, plus headless frame gates at each integrated
   milestone. Keep README, roadmap, architecture and save-format synchronized.
