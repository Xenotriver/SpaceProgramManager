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
4. Implemented selected-hex descent, orbital lowering, fuel and thrust checks,
   recorded telemetry, and lunar surface delivery. A rover payload joins the
   fleet when its destination body is loaded.
5. Flight Control accepts lunar approach, apoapsis, inclination, transfer time
   and landing hex edits. It shows estimated margins, risk and blockers.
6. Lunar ascent and transfer telemetry replay after saving, ending with the
   insertion or flyby outcome. The wait to a launch window advances normal
   simulation steps and stops for pending decisions or installation failures.
   The landed flight also replays recorded descent.
7. Regional pad modules determine heavy-launch eligibility. Factory
   qualification and flights award shared engine-family development units.
   The production manager queues work and qualification on the loaded body.
8. Local orbit is covered on all three bodies. Earth capsules have a deorbit
   and entry model. Multi-launch constellations use a common nominal orbit.
   Flight programs award contracts for measured milestones. Satellite and
   ground network availability feed site suitability and Flight Control.
9. The acceptance gate checks the solution build, C#, Python and Godot on all
   three bodies. The Godot matrix covers a flyby, lunar orbit, selected-hex
   landing, failed transfer and lunar miss through the authorization row. It
   checks save equality after playback and skipping, dispatches the landed
   rover, reopens its saved fleet, and verifies that a pending decision
   prevents a future departure. It also checks factory queue resume and
   assembly. The C# landing fixture produces tanks and payload, assembles and
   launches the vehicle from supplied engine inventory, and reloads the
   landing and completed contract. Save tests cover v7 migration and bake
   mismatch rejection. Earth rebake, batteries and refined sunlight remain
   in M6.5.

The UI matrix uses prepared lunar test launchers and fixed departure windows.
It covers representative failures and does not play a new unfunded campaign
from its first factory through every flight result. The seed and real Earth
and Moon regions used by this local gate are in `tools/accept-m6.ps1`.

The descent uses a mean lunar sphere and the target tile elevation. It does
not model intervening terrain, irregular gravity or detailed lunar orientation.
Earth recovery uses a conic deorbit, an entry envelope and a simplified
parachute recovery phase. The reported coordinates mark entry. The ground
network uses operational installations in loaded regions, and the constellation
model brings arrivals inside its documented tolerance onto a common nominal
orbit. Those gameplay approximations are described in the architecture guide.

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
- **Site communications complete (#3).** [Site forecasts](architecture.md#site-communications)
  combine direct visibility, loaded ground stations and active satellites over
  one rotation. Mission network status remains instantaneous.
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
- Earth cold biomes (#1) verified with RESOLVE Ecoregions 2017, which directly
  maps taiga and tundra. Natural Earth remains authoritative for water.
  Deserts and dry salt flats now use plains placement rules. Savanna and
  tropical forest remain separate work.
  See [the repeat bake and global checks](development.md#verify-earth-biomes-issue-1).
- **Site sunlight complete (#2).** The long-term usable-light fraction includes
  local day, seasons, body tilt and a [tile-scale lunar horizon](architecture.md#site-sunlight).
  **Follow-up:** runtime power should use current sunlight,
  with batteries that charge, discharge and persist. Refine the polar horizon with
  the LOLA terrain source at a finer angular scale than the fine hex when
  available.
- **Rover grade complete (#4).** Preview and dispatch share [directed grade
  costs](architecture.md#rover-and-barge-routing). Tests cover elevation-driven
  detours, boundary crossings, missing samples and water-only barge travel.
- **Surface integration verified locally (#5, 2026-12-14).** [Results](roadmap.md#surface-integration-results)
  cover the three exported worlds, placement rules, site factors, movement,
  fingerprint refusal and both Godot matrices. Runtime power and storage
  remain open.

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
