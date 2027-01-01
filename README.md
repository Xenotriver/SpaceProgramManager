# Space Program Manager

## Per aspera ad astra, infinitum

A space-agency management game built in **Godot 4.7 (.NET / C#)**. Real Solar
System bodies are baked offline into an **H3** hexagonal grid; the runtime renders
a globe, a multi-region **area view** for situational awareness and rover logistics,
a per-region hex map, a region-scale isometric colony view, and a close-up per-hex
**site view** where installations are placed on a local grid. Campaign state is
engine-free and saved as JSON. Moon, Mars and Earth are playable; Earth adds
water placement rules, an offshore launch pad and barge/port logistics.

Use the standalone [Model Lab](docs/development.md#model-lab) to compare four
construction stages and the completed model at LOD0–LOD3 without a campaign.

## M8 supply preview

See the [M7 integration checks on M8](docs/m7-validation.md) for district
capacity, recovery, save compatibility and performance measurements.

On the Earth globe press **/**, type a city such as `Gdansk` and press Enter.
Open **F4 → Terminals** to preview access, then found a depot in **Inventory**.
Civilian terminals serve the city hex and neighbouring land. A remote start
has one paid founding delivery. **F4 → Queue** shows cargo waiting at each
dock and the progress of unloading. Use [F4 → Logistics](docs/m8-supply.md#logistics-centre) to filter orders,
follow vehicles and locate delays across the body. Open **Dispatch** at the receiving
site to [transfer individual equipment](docs/m8-supply.md#equipment-and-local-hangars)
or [route cargo through two river ports](docs/m8-supply.md#surface-deliveries).
SOM can compare fleet cost and delivery time, combine loads and use return trips.
Use [SOM forecasts](docs/m8-supply.md#som-forecasts) to plan construction
stock and check time to depletion. For [stranded cargo](docs/m8-supply.md#surface-rescue),
repair the carrier, send a replacement or recover materials locally.
Compare [modeled deposits and survey uncertainty](docs/m8-supply.md#regional-survey-map) in **F4 → Industry** before founding a depot.
Use [specialist plants](docs/m8-supply.md#industry-and-production-planning) to make parts or fuel.
Assemble an empty cargo launcher in **Flight Control** and [book a flight](docs/m8-supply.md#agency-space-freight) at the destination in **F4 → Freight**. Press **M** to inspect arrivals, divert a mission or check SOM supply risks.
Give SOM a delivery deadline in **Dispatch** and inspect costs, shortages and batch priorities in **Industry**.
On Mars, [collect atmospheric CO₂](docs/m8-supply.md#atmospheric-co₂-on-mars) for local methane production or delivery by rover.
Build, isolate and repair [transmission lines](docs/m8-supply.md#transmission-lines) between neighbouring stores.
Select a site or overloaded line on the [power map](docs/m8-supply.md#power-network-map) to see affected loads and manage remote circuits.
Check [solar generation](docs/m8-supply.md#solar-generation) in **F4 → Power** for night, terrain shadows, weather and damage.
Browse past energy use and [forecast shortages](docs/m8-supply.md#power-history-and-forecast) by priority through the next sunrise.
Authorize [SOM power reserves](docs/m8-supply.md#som-power-reserves) to protect life support and radio links during shortages.
Assign [recovery crews](docs/m8-supply.md#recovery-crews) in **F4 → Inventory**.
Use **F4 → Ledger** to [trace a material shortage](docs/m8-supply.md#material-ledger)
or check the body balance.
The [supply guide](docs/m8-supply.md) covers local stock, orders,
freight, energy, mining and current limitations. Earlier slots remain archived.

## Status at a glance

Moon, Mars and Earth are playable in one v10 agency campaign, with a shared
1946 UTC clock and economy and local inventory per body. Flight Control
supports local orbital launches, recovery capsules on Earth, and DE440 lunar
missions through insertion and selected-hex landing. Flight records preserve
the outcome and telemetry for replay. Factory qualification, delegated
production, launch complex ratings and flight programs support progression.
The orbital map shows ground tracks and coverage for active satellites.
See the development guide for verification commands.

| Area | State |
|---|---|
| Moon data pipeline | **Done** — 41,162 regions, 14,117,882 fine hexes, biome + crater + elevation |
| Mars data pipeline | **Done (M4)** — 41,162 regions, 7 biomes, MOLA elevation, geology and craters |
| Earth data pipeline | 41,162 regions, 15 land/water biomes including deserts and dry salt flats, Natural Earth coasts/water, ETOPO1 relief and Blue Marble colour. Deterministic synthetic fixtures for CI. |
| Sim core (engine-free) | **Done** — H3, biomes, water placement, movement, routing, tiles, site scoring, per-body building catalogues, sites, campaign, save store, slot catalogue |
| Godot runtime | **Done** — main menu, slots, body selection, system map, seam-free H3-boundary globe, region/colony inspectors, site placement, save/load, CLI automation |
| Campaign shell | **Done (M2, extended in M4)** — new/continue/load, manual save, toasts, pause, region search, settings, per-body last slots |
| Campaign saves | **v10 agency** with local v7 shards. Earlier agency campaigns are archived. |
| Tech tree | **Done (M5 C1)** — science-point purchases, prerequisites, `T` screen and `--tech` automation |
| Rover logistics | **Done (M5 C2, extended for Earth)** — garage/rover and port/barge purchases, terrain-aware cross-region routing, fleet and Move screens, `A`/`R`/`V` keys, area view; D39/D55 |
| Missions and events | **Done (M5 C3)** — contract offers, partial-delivery payouts, deadlines, seeded events, `C`/`--missions` screen; D41 |
| Infrastructure reliability | **Done (M7.C1)** — research reduces off-world faults, minor damage reduces output, and `X` shows repair bills and operational problems |
| Environmental events | **Done (M7.C2)** — regional storms and impacts affect power, surface communications, damage and vehicle travel |
| Administration | **Done (M7.C3)** — upgrade habitats and staff regional headquarters and local offices |
| Jurisdiction | **Done (M7.C5)** — connected H3 districts, first claim and manual transfers in Sim |
| Administrative workload | **Done (M7.C6)** — weighted infrastructure load scales automatic response time |
| Local autonomy | **M7.C9** — disconnected offices retain claims and operate at half capacity. A temporary delegate can restore SOM contact without expanding coverage. |
| Infrastructure service | **Done (M7.C8)** — shared permissions for prevention, upgrades, rebuilding and supplies |
| Test flight program | **Done (M7.C13)** — custom revisions, paid assembly, flight records and First Kilometre |
| SOM spending | **Done (M7.C7)** — shared monthly limits, repair permissions and funding requests |
| Specialists | **Done (M7.C4)** — transfer or dismiss administrators, pay salaries and grow capacity through experience |
| M5 verification | **Done (M5 C5)** — synced docs, 25 CI smokes, clean build/tests/diff; D43. Earth adds 7 smokes (32 total). |
| Administrative area | **M7.C10** — view a whole SOM or a single local office in either projection. [Benchmark results](docs/planetary-navigation.md#administrative-area-checks-m7c10). |
| Area navigation | Globe and LOD clicks lock the focus. Enter or A opens a resizable area. G toggles the isometric diorama. |
| Simulation loop | **Done (M1)** — deterministic clock, construction, economy, power/life support, tech enforcement |
| Site view (per-hex grid) | **Done (M3)** — 37-cell radius-3 local grid; multiple installations per fine hex |
| Multi-body | **Shared agency** — Moon + Mars + Earth in one slot, with local physical inventory and bake fingerprint checks |
| Surface imagery | **Done (M4.5, extended for Earth/D46)** — real Moon/Mars/Earth colour sidecars in globe, region and colony views; Earth CI uses a synthetic fixture; biome fallback |
| Water presentation | **Done (Earth)** — presentation-only fluid sidecar with flat water fills and river strokes; biome byte remains authoritative |
| Hardware designer | **Done (M6 C0–C3)** — deterministic liquid/SRM test stand with an Earth-standard atmosphere, clipped live cutaway, exact `#` entry, seeded TEST runs and a transient curve editor |
| Engine factories | **Done (M6 C4b)** — seven catalogue entries, powered FIFO queues and local hangars |
| Rocket tests | **Orbital M6 slice** — staged launchers, uncrewed payloads, guided ascent, persisted flight and replay from Mission Control |
| Mission planning | Local orbits, Earth recovery, lunar transfer and orbit insertion, selected-hex lunar landing, recorded lunar replay, and multi-launch relay programs. |
| CI and performance gate | Synthetic tiles, imagery and fluid data, 56 headless Godot checks including site scores and rover routes on all three bodies, 20 ms p95 frame budget. See [integration results](docs/roadmap.md#surface-integration-results). |

The full milestone plan lives in [`docs/roadmap.md`](docs/roadmap.md) and is
mirrored in the working plan at `~/.opencode/plan/game_development_plan.md`.

## Repository layout

| Path | Purpose |
|---|---|
| `Sim/` | Engine-free simulation core (C# class library). **No Godot references** — deterministic and unit-testable. |
| `Sim.Tests/` | xUnit tests for the simulation core. |
| `Game/` | Godot 4.7.2 project (C#). References `Sim`. |
| `pipeline/` | Python 3.13 offline data pipeline (H3, rasterio, geopandas). |
| `data/` | Generated tiles and optional colour/fluid sidecars (gitignored). The game uses `data/moon/`, `data/mars/` and `data/earth/`; CI generates synthetic fixtures. |
| `docs/` | Architecture, save format, roadmap, development notes, decisions. |

## Requirements

- **Godot 4.7.2** — the **.NET/mono build** (the standard build has no C# support).
- **.NET SDK 8+** — projects target `net8.0` (matches Godot 4.7).
- **Python 3.13** — pipeline only (`h3` has no Python 3.15 wheel yet).

## Build & test

```sh
dotnet build SpaceProgramManager.slnx
dotnet test Sim.Tests/Sim.Tests.csproj
```

## Run the game

Open `Game/project.godot` in the Godot .NET editor, or from the command line:

```sh
godot --path Game
```

The game expects `data/<body>/manifest.json` + `data/<body>/fine.bin` for the
selected body (`earth` by default when baked, otherwise `moon`; `mars` remains
selectable). Optional `data/<body>/color.bin` and `imagery.json` add true-colour
surface imagery; `data/earth/fluid.bin` and `fluid.json` add presentation-only
river strokes. Missing or invalid sidecars warn and fall back to biome water
colours. Data root resolution searches upward from the executable and honours
the `SPM_DATA` environment variable (pointing at the folder that contains
`moon/`, `mars/` and `earth/`).

### Controls

**Shift+P** toggles the [performance monitor](docs/development.md#performance-monitor)
in the game and Model Lab. It starts hidden.

A launch without arguments opens the main menu. The menu and pause screens use
`↑` `↓` (or `W` `S`) to select, `Enter` to choose, `Esc` to go back, and the
mouse for the same actions.

**Menus**

| Input | Action |
|---|---|
| Continue | Open the last-played slot |
| New campaign | Create an auto-named slot and start immediately |
| Load campaign | Pick a slot; `×` deletes after confirmation |
| Settings | Save root, keybind reference, open save folder |
| Pause (`Esc` in game) | Resume, time speed (`1`–`5`), save now (`F5`), tech, missions, maintenance, fleet, move, hardware, load, settings, main menu, quit |
| `/` on the globe | Search a region or fine-hex H3 index, or an Earth city by name |
| `M` | Open/close the schematic Solar System Map (Moon, Mars and Earth are ready) |
| `T` | Open/close the tech tree |
| `C` | Open/close missions (contracts and events) |
| `X` | Open/close maintenance (failures and repairs) |
| `A` | Open the area view (the default drill-in from the globe) |
| `R` | Open the fleet screen (garage/rover and port/barge) |
| `V` | Open the Move screen (choose a ready unit, then click a destination region) |
| `H` | Open the hardware designer (sliders/dropdowns, `#` exact entry, live cutaway, `C` curve editor, `T` TEST run) |

**Hardware designer**

The editor uses the [simulation input ranges](docs/architecture.md#hardware-designer-input-audit-m7c12).
Liquid designs support one to four chambers. Test mass uses a logarithmic
slider. Exact entry shows the range for the selected parameter.

`↑`/`↓` selects a control, `←`/`→` steps a slider or cycles a dropdown, and
`#` (or `Enter`) opens exact numeric entry; typed values stick until a drag or
arrow key snaps them to the control step. Pressure-fed/turbopump liquids use
Aniline/RFNA, Tonka-250/SV-Stoff, 75% ethanol/LOX or gasoline/kerosene + LOX;
solid motors use GALCIT 53, GALCIT 61-C or Ballistite with seven grain shapes.
Test altitude runs from 0–100 km ASL and derives ambient pressure from a
deterministic Earth-standard atmosphere. The result panel and clipped cutaway
come from the same `Sim.Hardware` evaluation; combustion and exhaust stay inside
the chamber/nozzle outline. `C` or `Curve (C)` opens the transient thrust-vs-time
editor: points are a fraction of burn time and a multiplier of nominal thrust,
drag or arrow keys move the selected point, `+`/`-` add/remove points, `R` resets
the curve and `#` accepts an exact multiplier. The edited profile feeds results,
TEST samples and the cutaway, with a playback marker on the curve graph. `T` or
`Test (T)` runs a deterministic transient TEST. The displayed nominal, anomaly and
RUD odds are the chances used for the seeded roll. They are game-model estimates,
including for historical presets. Feed and separation warnings show how much
they add to anomaly odds and the possible range of that contribution. The
range is informational; the roll uses the central estimate. TEST is unavailable when the simulation cannot
sustain exhaust at the selected altitude. The results panel uses the edited curve's
impulse for local average thrust and Isp. Test runs remain transient. Releasing a design saves its parameters and curve.

**Engine production**

Place an **Engine Factory** from the site building catalogue, then finish
construction and give it 5 kW of regional power. Open `H` → `F` (**Factories**),
cycle to the installation and the engine you want, choose **Install tooling**,
then **Queue one engine**. Choose **Release designer snapshot** first to
use your edited design. Each distinct revision is available on that body
for tooling, production and vertical tests. Qualification, production managers
and orbital launchers still use catalogue engines.
Each factory holds up to eight prepaid orders. Return to the map and run the clock
to produce them. Finished units go to the factory site’s hangar. You can see the count
for each design by changing the selected preset. Cancel pending orders before
demolishing a factory. Confirming cancellation returns credits and metals for
unstarted orders. Earlier saves treat existing orders as committed. Each
completed unit cuts the next production duration by 2.5% up to 25%, even in a batch.
Retooling keeps half the experience points, rounded down.
`H` → `P` (**Presets**) loads a catalogue design for transient testing.
`H` → `F` → **Test rockets** assembles one finished engine into a one-stage
vehicle; an operational landing/offshore pad can launch a vertical test and
save its apogee. Assembly also spends one metal per started 100 kg of
structure and one chemical per started 100 kg of propellant. Disassembly
returns only the engine. Accept **First Kilometre** before a test, reach
at least 1 km and claim the reward in Missions. Browse past results and
the best apogee below the active hangar. See [model limits and historical targets](docs/hardware-calibration.md).

**Globe**

| Input | Action |
|---|---|
| Left drag | Rotate the active body |
| Wheel | Zoom |
| Right drag | Pan |
| Left click | Lock the region under the cursor. Hovering elsewhere keeps the selection. |
| `Enter` / `A` | Open the locked area, or the camera focus if nothing is selected |
| `Tab` | Toggle surface imagery / biome colours (when a sidecar is available) |
| `/` | Jump to an H3 index |
| `Home` | Focus the active region |
| `Space` | Pause / resume time (resumes at 1×) |
| `F5` | Save now |
| F12 | Screenshot to `user://<body>_overview.png` |
| `1` / `2` / `3` / `4` / `5` | Pause / 1× / 2× / 4× / 8× |
| `Esc` | Open Pause from gameplay or go back one menu level. From Pause, return to the same view. |

**Missions (`C`)**

| Input | Action |
|---|---|
| `↑` `↓` / mouse | Select an offer, delivery, claim or event choice |
| `Enter` | Accept, deliver, settle or resolve the selected row |
| `C` / Esc | Close the screen |

Contracts deliver from the global stockpile. A full delivery earns the credit
bonus; a partial one still pays proportionally when it is settled or when its
deadline passes. Event choices apply credits, science and stockpile effects and
append the bounded campaign log. Some choices can damage an installation in the
event's region.

Natural hazards run automatically, even while a decision is pending. The region
HUD shows the current hazard and any surface link outage. Mars has dust storms,
all three bodies have solar storms, and Moon and Mars outposts can suffer
nearby impacts. Use non-solar generators to keep relays powered. A failed
link at either end suspends rover and barge trips until service returns.
Advanced Habitats halves dust and impact losses. Deep Space Comms protects
radios against solar storms and halves the associated solar power loss.

**Maintenance (`X`)**

| Input | Action |
|---|---|
| `↑` `↓` / mouse | Select an open failure |
| `Enter` | Start the repair, paying credits and materials |
| `X` / Esc | Close the screen |

Earth has no spontaneous technical failures. Off-world, each researched technology
reduces the risk. Environmental events and player choices can still cause damage.
Below 50% damage an installation can work at reduced capacity. At 50% it shuts
down and at 85% it is destroyed. Both remain repairable. Repairs take the
installation offline and resume after loading. For an idle building, check
power, supplies and upkeep in `X`. Restoring them clears the outage automatically.

**Test resources and launchers (`I`)**

While playing, press `I` (or choose **Test resources** from Pause) to open the
sandbox stockpile editor. Select a resource, type an exact non-negative amount,
and press Enter to save it to the active campaign. The paged list includes
starting resources, materials used by building/rover/repair definitions, and
resources already present in the save, plus credits and science points. It
includes metals even when your stockpile is empty; it does not treat electricity
as stored cargo. This overrides normal economy rules for testing and changes
the current save immediately; it is not a reward or a cheat-free gameplay action.
The **Ready test launchers** row adds a complete vehicle with its payload and
opens Flight Control with that vehicle selected. The choices are a local orbital
satellite launcher on any body, plus lunar flyby, lunar orbiter, lunar landing,
and Earth recovery vehicles on Earth.
They consume no parts or credits and are saved as ordinary launchers; an
operational local pad is still required to authorize a flight.

**Region view**

To test layouts, add `--free-build` after Godot’s `--` separator.
This starts an unsaved session with instant construction, zero building
costs and all building technologies unlocked. Terrain rules still apply.

Press **B** to build on empty hexes. Place the first building on Earth land
and expand next to its depot. [Automatic connections](docs/m8-supply.md#region-construction)
carry power and give production access to storage after construction.
Buildings change appearance at 25%, 50%, 75% and completion. Zooming out
reduces detail independently of construction progress. Site shows each local
installation. Region, Colony and Area show a representative per occupied hex
and retain status pins at long range. All 63 model sets are bundled in
[`Buildings.zip`](Game/Models/Buildings.zip). See [map model LOD](docs/development.md#map-model-lod).
The **Build** catalogue groups available installations by function in Region,
Colony and Site. Point at a tab to see its buildings. Select **Layout** to
choose small, medium or large versions of the sorter, water plant, electrolyzer,
methane reactor, workshop or Martian CO₂ collector. Layout affects appearance
only. All three use the same site, power, price and production rules.

On Earth, cities and installations share the same 3D view. A tower in front
of a solar array hides the part of the array behind it.

On the site score overlay, **annual usable sun** is the percentage of time
the Sun clears the 5° threshold and any modelled lunar terrain. It averages
the selected hex and its in-region neighbours. See the
[sunlight model](docs/architecture.md#site-sunlight) for limits near region edges.

The score also includes [communications](docs/architecture.md#site-communications)
over the next rotation. Earth sites rely on your stations and satellites.
Mars rotates through contact windows. On the Moon, a ridge can hide Earth
near the limb. Cycle back to the overlay to refresh the network forecast.

| Input | Action |
|---|---|
| Wheel / right drag | Zoom / pan |
| Left click | Open a buildable site, or place the chosen building in build mode |
| `B` | Toggle region construction |
| `,` / `.` | Cycle building types in build mode |
| `Delete` | Remove the single central building under the cursor in build mode |
| `Tab` | Cycle biome, terrain, site score, sites and surface imagery overlays |
| `Enter` | Open the selected fine hex as a site (hex 0 when none is selected) |
| `G` | Enter the colony view |
| `M` | Open the Solar System Map |
| `Backspace` | Return to the area map, or to the globe if the region was opened directly |

**Area view (rover logistics, flat map or isometric diorama)**

Rovers choose routes by travel time. A longer path around a steep climb
can be faster, and the return trip can take a different route. Barges stay
on water and ignore seabed elevation. See [route costs](docs/architecture.md#rover-and-barge-routing).

| Input | Action |
|---|---|
| `D` | Show the SOM at the hovered region or map centre. From local focus return to its district. Press again to cycle overlapping SOMs at that region. |
| `L` | Focus the hovered local office or the first in the district. Press again to cycle local offices. |
| `A` | Return to geographic exploration at the current centre. Resizing or recentring also returns to geography. |
| Wheel / right drag | Zoom / pan |
| Hover | Shade a region outline and describe the rover or region under the cursor |
| Left click a rover | Select it as the source of the next dispatch |
| Left click a region | Open the true region view, or dispatch the selected rover to its centre |
| Right click a region | Recentre the window on that region (right-drag still pans) |
| `,` / `.` | Shrink / expand the area from one to three rings (two by default) |
| `Enter` | Open the centred region's region view |
| `G` | Toggle flat tangent-plane map ↔ isometric diorama |
| `Tab` | Cycle biome, terrain, site score, buildings and colour overlays |
| `Q` / `E` | Rotate the shared isometric yaw in 60° steps (also used by colony view) |
| `[` / `]` | Decrease / increase isometric relief |
| `R` | Open the fleet screen to buy rovers or choose a rover |
| `V` | Open the Move screen to choose a rover/barge before clicking a region |
| `Backspace` | Clear the selected rover and return to the globe |

On the administrative map, filled labels mark office locations. Dark labels
identify the office responsible for a region. Green means active, amber
isolated, blue temporarily linked and red suspended. Hover for details.
Temporary outages preserve the footprint. A local view includes its host
even when another office administers that region.

The navigation order is **globe → area → region → site**. Enable Visual LOD
preview in Settings to explore baked biomes at high zoom. With real imagery,
`Tab` switches between continuous surface imagery and biomes on the globe
and in LOD. With [hydrology](docs/hydrology.md) enabled, major rivers remain
visible through the transition. In imagery mode only the region under the pointer is outlined.
Clicking keeps the selection locked when the pointer moves. The selected detail
level covers the viewport and a margin for panning. Click and press
`Enter`, or start with `--region`, to open an area. The default two rings
include up to 6,517 fine hexes. In that window LMB opens the
clicked region's true region view, RMB recentres on it, `Enter` opens the
centred region, and `G` toggles the flat map and the isometric diorama. Colony
view is reached from the region view (or with `--view=management`). Both
isometric presentations use the same persistent `Q`/`E` yaw, so rotating the
diorama carries into colony view and back. `--view=region`, `--view=management`,
`--view=site` and `--view=globe` still open those views directly.

Visual review confirmed the multi-region diorama, so D40 is no longer
experimental; D54 widened it to two rings and mapped the mouse actions.

**Colony view (isometric)**

| Input | Action |
|---|---|
| Wheel / right drag | Zoom / pan |
| Left click | Select a hex or place the chosen building in build mode |
| `B` | Toggle construction using the same rules as Region View |
| `,` / `.` | Cycle building types in build mode |
| `Delete` | Remove the single central building under the cursor in build mode |
| `Q` / `E` | Orbit the camera by 60° |
| `[` / `]` | Decrease / increase relief exaggeration |
| `Tab` | Cycle biome, terrain, site score, sites and surface imagery overlays |
| `Enter` | Open the selected fine hex as a site (hex 0 when none is selected) |
| `M` | Open the Solar System Map |
| `Backspace` | Back to the region view |

**Site view (per-hex grid)**

| Input | Action |
|---|---|
| Wheel / right drag | Zoom / pan |
| **Build** | Open or close the tabbed catalogue and select a layout |
| Hover | Preview the active building's local footprint |
| `U` | Upgrade the hovered operational large habitat to SOM Headquarters or a small habitat to Local Administration |
| `J` | Hire the hovered office's Site Operations Manager or local administrator |
| `L` | Give the hovered office direct responsibility for its region |
| `B` / `Shift+B` | Raise or lower the SOM's monthly service limit by 10,000 credits |
| `P` / `Ctrl+Shift+P` | Toggle automatic technical / environmental repairs for the whole district |
| `F10` | Appoint or recall the hovered isolated office’s administrator as a temporary SOM delegate |
| `F6` / `F7` | Toggle preventive service / reliability upgrades over an office |
| `F8` / `F9` | Toggle rebuilding / supply purchases over an office |
| `Shift+F6` through `Shift+F9` | Perform the corresponding operation once on the hovered installation. Restock at HQ |
| `N` | Grant the requested shortfall for this month, or add 10,000 credits if no request is pending |
| `Shift+N` | Decline the request and mute further requests until the next month or policy change |
| `Shift+J` | Dismiss the hovered specialist and end their salary |
| `K` | Select a specialist, then press again over a matching vacancy on this body to transfer. Repeat over the source to cancel |
| Left click | Select a local cell and place the active building there |
| `,` / `.` | Cycle the active building definition |
| `Tab` | Toggle filled installation footprints on the site surface |
| `Delete` | Remove the selected or hovered installation and refund its full construction cost |
| `Backspace` | Back to the region or colony view |

On Moon and Mars, upgrade a large habitat first. A local office needs
operational headquarters in its region or an active district reaching it.
Staff headquarters before hiring local administrators. Headquarters cover
two H3 rings. Each connected local office adds its own one-ring disk.
Press `L` over a local office to [delegate its region](docs/architecture.md#administrative-coverage-and-jurisdiction).
Offices retain 70% of housing capacity and suspend work
when their habitat or headquarters goes offline. Remove local offices before
demolishing their headquarters.

Hover over an office to inspect the specialist's hours, pay, competence,
efficiency and administrative capacity. Managers cost 40 credits per hour
and local administrators cost 20, including during outages. If the agency
cannot cover a pay period, the specialist stops work until funded. Only
active duty builds experience. Transfers retain the same career. Dismissal
or demolition ends it.

The site panel shows workload, capacity and estimated response time.
Overload slows automatic decisions. Manual repairs remain available immediately.
Automatic repairs start disabled with a zero spending limit. Hover over any
office to change the district's settings. The limit authorizes spending
from the agency treasury. Only successful repairs consume the allowance.
See [workload and spending](docs/architecture.md#administrative-workload-and-spending).

Region and colony views are **inspectors**: they draw one aggregate marker per
occupied fine hex with a count and the most urgent status. All placement and
removal happens in the site view through `CampaignState`.

Rovers are not granted at campaign start. Build and finish a **Rover Garage**,
then buy Rover Mk I units from the `R` fleet screen. Open the `V` Move screen,
choose an available rover or barge, then click a destination region in the area
view to dispatch it; travel completes on the simulation clock. The cross-region
route is derived from H3 neighbours and movement costs and is never stored in the
save. Cargo is persisted and shown in the fleet screen; transfer rules belong to
a later content step.

A session starts at 1×. `Space` pauses or resumes the clock. Keys `1` through
`5` select Pause, 1×, 2×, 4× and 8× in gameplay or in the pause menu.
At 1× one real second is one
game hour; steps are 0.25 h. The bottom-left HUD shows the day/hour, speed and credits, plus power
supply/demand, idle count and the first status reason when a region is open.
The bottom-right HUD shows the current save status. Saving is immediate on every
placement or removal, on pause, every 5 seconds, and on exit.

## Command-line automation

Everything after `--` is read as a user argument. Typical headless capture:

```sh
godot --path Game -- --region=589971619905011711 --view=management \
  --overlay=terrain --rot=120 --shot=C:/tmp/colony.png

# Site: two installations in one fine hex, then advance construction.
godot --path Game -- --region=589971619905011711 --view=site --hex=0 \
  --active=air_reclaimer --place=0,0 --place=1,0 --advance=24 \
  --shot=C:/tmp/site.png
```

| Flag | Meaning |
|---|---|
| `--body=<moon\|mars\|earth>` | Select the baked body to load (default `earth` when available, otherwise `moon`) |
| `--region=<h3>` | Open the area around a region by H3 index (restores the last active region when omitted) |
| `--view=globe\|region\|management\|site\|area` | Select the active view; `--iso` aliases `management` |
| `--hex=<ordinal>` | Fine-hex ordinal whose site opens with `--view=site` (default `0`) |
| `--overlay=biome\|terrain\|score\|buildings\|color` | Select the overlay; `color`, `colour`, `imagery` and `surface` are aliases, globe accepts `color`/`biome`, and all five work in area, region and colony views |
| `--slope` | Toggle the area terrain overlay (terrain ↔ biome); `Tab` cycles all five area overlays |
| `--projection=flat\|iso` | Select the area projection (`iso` aliases `isometric`); `G` toggles it at runtime |
| `--rot=<degrees>` | Colony or isometric-area camera angle, quantised to the nearest 60° |
| `--relief=<scale>` | Colony or isometric-area relief exaggeration (default `1.0`) |
| `--supply` | Open supply management at the selected site. Add `--supply-ledger` for the body balance. |
| `--active=<defId>` | Select the building definition to place; site view only |
| `--place=<q>,<r>[,<building-id>[,<layout>]]` | Place at a site cell. Repeat for more installations. For example, `--place=1,0,workshop,large`. |
| `--route=<from>,<to>` | Plan a rover route between two fine-hex ordinals in the region view |
| `--dispatch=<rover-id>,<region>,<hex>` | Dispatch a rover along a planned cross-region route |
| `--speed=<km/h>` | Rover base speed (default `8`) |
| `--yaw=<deg>` `--pitch=<deg>` `--zoom=<factor>` | Initial globe camera |
| `--slot=<id>` | Open a slot under the save root directly |
| `--continue` | Open the last-played slot directly |
| `--menu` | Force the main menu (pair with `--shot` to capture it) |
| `--map` | Open the Solar System Map after startup |
| `--tech` | Open the tech tree after startup |
| `--fleet` | Open the fleet/garage/port screen after startup |
| `--missions` | Open the contracts and events screen after startup |
| `--flight-control[=manufacturing\|assembly\|flight]` | Open Mission Control or one of its pages |
| `--moon-window` | Compute an Earth-to-Moon window and numerical approach preview; no launch |
| `--maintenance` | Open the failures and repairs screen after startup |
| `--hardware` | Open the hardware designer and print its result line after startup |
| `--hardware-curve=<flat\|boost\|taper\|spike>` | With `--hardware`, apply a transient thrust-curve preset and print its marker |
| `--hardware-test` | With `--hardware`, print the deterministic TEST outcome, model odds and any feed/separation penalty ranges |
| `--hardware-preset=<id>` | Designer preset for `--hardware`: `pressure-fed`, `turbopump`, `solid` or a catalogue id such as `xlr11_rmi6000c4` |
| `--rockets --rocket-assemble=<id>` | Assemble one finished engine into a saved test rocket; `--rocket-launch` flies the first unflown rocket from a finished pad |
| `--factories` | Open the factory screen and print the active region's queue count and campaign inventory |
| `--factory-queue=<id>` | Queue one catalogue unit in a completed factory in the open region; repeat for more. `--factory-index=<n>` selects a factory (1-based, default 1) |
| `--factory-work=<hours>` | With `--factories` or `--factory-queue`, advance the campaign after startup orders |
| `--save=<dir>` | Override the slot **directory** (default `user://saves/<slotId>`) |
| `--fresh` | Clear the selected slot's region shards and start a new campaign |
| `--nosave` | Disable persistence for this run |
| `--time=<0\|1\|2\|4\|8>` | Starting speed (default `1×`; `0` pauses) |
| `--advance=<hours>` | Advance every developed region on the shared campaign clock, save, then continue |
| `--shot=<png>` | Render a few frames, save a screenshot, quit |
| `--frame-budget=<ms>` | Run the p95 frame-time gate (12 warmup frames, exit 1 on failure) |
| `--frames=<n>` | Measured frames for the gate, clamped to 30–3600 (default 180) |
| `--fps` / `--redraw` / `--spin` | Print FPS + draw timings / force redraws / spin the globe |

Any user argument except `--menu` skips the menu and starts the selected slot, so
pre-M2 automation is unchanged. With a valid imagery sidecar, true colour is the
default in globe/region/colony views; `--overlay=biome` or `Tab` selects the
analytical view. Without imagery, the previous per-view defaults remain. Cross-body
slots are listed as incompatible and refused; they are never overwritten.

## Saving

One agency slot under `user://saves/<slotId>/` covers every baked body.
Construction, resource use, production, repairs, rover trips and factory managers
continue while you view another body. Missions lists decisions by body. Pausing
stops the whole campaign. Time spent outside the game adds no progress.

`campaign.json` holds the v10 agency clock, shared economy, physical inventories,
decisions and scheduled operations. Each `bodies/<generationId>/<bodyKey>/`
directory holds v7 metadata and region shards. The derived `slot.json` holds
summary and camera information. Saves run on placement, removal, pause, every
five seconds of play, F5 and exit.
See [`docs/save-format.md`](docs/save-format.md).

## Data pipeline

```sh
py -3.13 -m venv pipeline/.venv
pipeline/.venv/Scripts/python -m pip install -r pipeline/requirements.txt

# fast smoke bake (16 ppd)
pipeline/.venv/Scripts/python pipeline/bake_moon.py --dem 16

# full-fidelity bake (64 ppd, ~41k regions)
pipeline/.venv/Scripts/python pipeline/bake_moon.py --dem 64 --jobs 4

# Mars uses the same resolutions with MOLA / USGS geology / Robbins craters
pipeline/.venv/Scripts/python pipeline/bake_mars.py --dem 16

# Earth uses Natural Earth / RESOLVE / ETOPO1 / Blue Marble data
pipeline/.venv/Scripts/python pipeline/bake_earth.py
pipeline/.venv/Scripts/python pipeline/bake_rivers.py
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=earth --ppd=16
pipeline/.venv/Scripts/python pipeline/bake_fluid.py --body=earth
pipeline/.venv/Scripts/python pipeline/bake_coast.py

# deterministic no-download fixtures (used by CI)
pipeline/.venv/Scripts/python pipeline/bake_moon.py --synthetic --out _ci/moon
pipeline/.venv/Scripts/python pipeline/bake_mars.py --synthetic --out _ci/mars
pipeline/.venv/Scripts/python pipeline/bake_earth.py --synthetic --out _ci/earth
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=moon --synthetic --out _ci/moon
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=mars --synthetic --out _ci/mars
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=earth --synthetic --out _ci/earth
pipeline/.venv/Scripts/python pipeline/bake_fluid.py --body=earth --synthetic --out _ci/earth

# optional real colour sidecars after the tile bake exists
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=moon
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=mars

# deterministic Earth CI fixtures (no downloads)
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=earth --synthetic --out _ci/earth
pipeline/.venv/Scripts/python pipeline/bake_fluid.py --body=earth --synthetic --out _ci/earth

# optional equirectangular previews
pipeline/.venv/Scripts/python pipeline/preview_moon.py
```

Sources: LOLA LDEM, USGS Unified Geologic Map of the Moon 2020 and Robbins (2019)
lunar craters; MOLA MEGDR 16 ppd, USGS Mars 15M Geologic Map and Robbins & Hynek
(2012) Mars craters. Colour sidecars use NASA SVS CGI Moon Kit LROC WAC and the
USGS Viking MDIM 2.1 colorized Mars mosaic; both are public-domain/non-copyright
US government imagery with attribution recorded in `imagery.json`. Earth bakes
real coastlines and water from Natural Earth 1:10m vectors, relief from NOAA
ETOPO1 and colour from NASA Blue Marble Next Generation. Natural Earth Playas
supplies dry salt flats. Both salt flats and deserts use plains building rules.
Deserts, taiga and tundra are
adapted from [RESOLVE Ecoregions 2017](https://ecoregions.world/) by Dinerstein
et al. ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)).
All inputs are pinned by SHA-256. Rebuild Earth to see the new biomes.
`--synthetic` still produces the D45 CI fixture. Sidecars are presentation-only
and never change `manifest.json`, `fine.bin` or a save. See
[`docs/development.md`](docs/development.md).

## Surface imagery

Earth terrain views keep the ocean at sea level. The renderer excludes
seafloor depths from coastal relief. Optional `coast.bin` and `coast.json`
show narrow islands and peninsulas within mixed Res6 cells. The baked biome
still determines buildability. See [Florida checks](docs/planetary-navigation.md).

`bake_imagery.py` writes optional files beside an existing tile bake:

```
data/<body>/
├─ manifest.json   # unchanged by the imagery bake
├─ fine.bin        # unchanged by the imagery bake
├─ color.bin       # 3 bytes per fine hex, in fine.bin child order
├─ lod.jpg         # continuous LOD map for real imagery only
└─ imagery.json    # provenance, resolutions, hex count and colour SHA-256
```

The runtime validates the body key, resolutions, hex count, file length and hash.
A missing, short, wrong-body, wrong-resolution or corrupt sidecar prints a warning
and falls back to biome colours without blocking the load. The globe and LOD
share a continuous raster on Earth, Mars and the Moon. Without a valid
`lod.jpg`, the globe uses regional means and LOD uses biomes. Region and
colony views use per-hex colours. The local site grid
and all placement rules are unchanged.

## Fluid overlay

`bake_fluid.py` writes two more optional files beside an existing tile bake:

```
data/earth/
├─ manifest.json   # unchanged by the fluid bake
├─ fine.bin        # unchanged by the fluid bake
├─ fluid.bin       # 1 byte per fine hex, in fine.bin child order
└─ fluid.json      # provenance, resolutions, hex count and fluid SHA-256
```

The low three bits encode flow direction (`1..6` = H3 direction `K..IJ`, `7` =
outlet, `0` = none); the high five bits encode width class. Water presence and
class stay in the biome byte of `fine.bin`, so the sidecar never affects placement,
routing or saves. Region, area and colony views draw flat water fills and river
strokes. The globe and site grid do not use the fluid overlay.
Missing Earth, wrong-body, wrong-resolution or corrupt sidecars warn and fall back
to biome colours; other bodies ignore the optional sidecar silently. Water
placement is per building (`buildOnWater=0` by default);
only Earth's offshore pad and barge port require water.

## Design notes

- **Fine hex** — H3 resolution 6 on the Moon (~0.9 km edge): a site container,
  not a single-building slot.
- **Site** — a radius-3 axial disk of **37** local cells inside one fine hex.
  Installations occupy local cells; footprints are derived from the definition.
- **Region** — H3 resolution 3 (~60 km): the data tile and overview unit. Each
  region contains **343** fine hexes (286 on the 12 pentagons). Mars keeps the
  same resolutions, so saves and tile code are identical; only ground area and
  body-specific data differ.
- Biomes are assigned by area share, then neighbour majority, then distance,
  then a deterministic priority list.
- Movement uses a vessel-speed model: uphill ×0.8, downhill ×1.15, crater rims
  apply a non-stacking penalty (single-cell 30%, multi-cell 20%).
- Craters are a movement overlay, not a biome.

## Documentation

| Document | Contents |
|---|---|
| [`docs/architecture.md`](docs/architecture.md) | Layers, data flow, coordinate systems, rendering, extension points |
| [`docs/save-format.md`](docs/save-format.md) | Save schema, invariants, atomicity, compatibility policy |
| [`docs/roadmap.md`](docs/roadmap.md) | Milestone status and open questions; [`docs/m6-m65-plan.md`](docs/m6-m65-plan.md) has the current M6/M6.5 acceptance checklist |
| [`docs/development.md`](docs/development.md) | Build/test, automation, pipeline, conventions, troubleshooting |
| [`docs/decisions.md`](docs/decisions.md) | Decision log (ADR-style) with rationale and commit references |
| [`AGENTS.md`](AGENTS.md) | Repository rules for AI coding sessions |
