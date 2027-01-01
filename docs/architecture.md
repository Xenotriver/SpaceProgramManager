# Architecture

The pipeline bakes Moon, Mars and Earth. Earth is the launch default when its
bake exists. See the [roadmap](roadmap.md) and [save contract](save-format.md).

## Regional modules

`CampaignState.RegionPlacement` checks an empty parent hex and uses the
existing placement transaction at local (0, 0). The regional and site
interfaces share the same installations, region change events and saves.
`CampaignState.Connections` derives edges from loaded central modules
using H3 neighbours. Installing or editing a region invalidates the
topology. Eligibility follows the current state of both buildings.
Automatic cables participate in grid allocation without entering the
persisted manual link list. See [supply rules](m8-supply.md#region-construction).

`MapModels` draws a transparent orthographic viewport over the Region, Colony, Area and Site maps,
anchored to projected cell centres. Scale is schematic. A multi-building site shows its
central module or one representative with a count on regional maps. Site draws each
local installation independently and skips regional link alignment. Bridges with
both bank anchors in view fit two opposed ramps and a middle span between them.
The shared `ColonyModelCatalog` resolves loose files in `res://Models`, then the
optional `Solar System Colonies/assets/colony` kit, then the archive embedded in
the game assembly. `habitat_module_large` aliases `living-quarters`. Missing tiers
use the nearest available tier, preferring finer detail.

`ConstructionStage` maps the existing planned and under-construction progress
to quarters. Other statuses use the completed model. Pausing, restoring a save
and instant construction use the same path. The finished bounds and sockets
anchor LOD selection and alignment across stages. Each construction mesh loads
on first use and falls back to its completed tier if absent.
GLB meshes are
merged once per material into shared `ArrayMesh` resources with cached `Marker_*` sockets.
`ModelLodPolicy` picks LOD0–LOD3 from projected screen extent (160/64/24/10 px with 0.8
hysteresis). Below the cutoff the 2D status pin is the lowest tier. Instances are grouped by
model, construction stage and tier into `MultiMesh` batches, culled with rotation-safe projected bounds, and
drawn without shadows or MSAA. The shared `BuildPicker` passes the selected layout to
`CampaignState` on placement. `MapModels` resolves the saved layout before
looking up its per-model cache, so multiple sizes of one installation type
can coexist in the same site. The viewport texture is cached and re-rendered only when the
viewport, camera, scale/pan, occupancy/connections, stage or LOD assignments change, and no 3D pass
runs when every site is at pin detail and no city is visible. Status pins return to their centred normal form when a
model is not shown. Simulation and status markers work without loose model files, and the
renderer uses the same socket ordering as the simulation.

`CityMarkers` resolves visible Earth settlements to map cells in Region, Management
and Area. `MapModels` batches `res://Models/City.glb` in the same viewport as modules
and connectors so the depth buffer resolves overlaps as the camera turns.
A rendered installation takes priority on its own hex. If its status pin would
land on a city's projected bounds, the pin moves to the installation centre.
Cities never participate in module connections. Non-Earth bodies, headless runs
and missing city models skip city rendering.

## M8 economy

[Supply and industrial operations](m8-supply.md#accounting-and-simulation)
describes the authoritative inventories, route ownership, power allocation
and fixed-step integration. The F4 site window submits operations against
the live agency and persists them through CampaignService. Earlier sections
below describe the original milestone implementations.

District service uses the same simulation clock in observed and background
regions. A staffed office needs a functioning habitat. Check local power and
supplies before interpreting zero administrative capacity as a staffing issue.
The office budget limits spending, the agency pays credits and the damaged
site supplies parts. The [M7 integration checks](m7-validation.md) compare
those balances across tier switches and a mid-response reload.

## Hardware designer input audit (M7.C12)

The following are game input bounds. `DesignLimits` owns the numeric
ranges used by `EngineDesign.Normalized()`, exact entry and sliders.
Presets and manual edits both reach the evaluator through this record.
A future generator can use the same path. No new technology unlocks are
implied. Production eligibility still uses the catalogue technology gate.

| Input | Accepted range | Reason |
|---|---|---|
| Liquid chamber count | 1–4 | Existing clustered model with identical chambers. Solids use one. |
| Chamber diameter and length | 40–1200 and 60–3000 mm | Positive bounded geometry for the dimensions mode |
| Target L* | 0.1–20 m | Bounded alternative to explicit length |
| Chamber pressure and injector drop | 1–120 and 0.1–40 bar | Positive simulation inputs. Catalogue-specific warnings still apply |
| Pump margin | 0–100% | Percentage input for the pump architecture |
| Throat and exit diameters | 5–600 mm and normalized throat + 1 to 3000 mm | Positive geometry with distinct contour endpoints |
| Nozzle length | 20–4000 mm | Positive axial extent for contour sampling |
| Test altitude | 0–100 km | Existing atmosphere model domain |
| Test mass | 1–100,000 kg | Positive finite load across five decades |
| Solid diameter, length and web | 50–2000, 100–6000 and 5–900 mm | Existing bounded inputs for the solid evaluation |
| Development pace | 0–1 | Normalized gameplay factor |

Ten sliders previously excluded part of this domain. The numeric endpoints
remain simulation bounds, not engineering guarantees. The evaluator handles
incompatible combinations and reports warnings. Exact entry rejects
non-finite numbers. The mass slider uses logarithmic travel so small values
remain selectable. Keyboard steps and typed precision are independent of
slider travel. The cutaway fits a single representative chamber and reserves
22–68% of its width for the body to keep both sections legible. This
presentation limit never changes evaluated geometry.

## Habitat administration

`CampaignState.TryUpgradeHabitat` adds an office to an operational Moon or
Mars habitat in place. The installation ID, region, parent H3 cell and local
centre locate it. Power, storage, maintenance, footprint and life support
still use the habitat definition. Effective crew capacity retains 70% without
rounding (11.2 large, 2.8 small) for aggregate housing and shortage priority.

Local Administration links to an operational SOM Headquarters in the same
region or to one whose active district reaches the host. The site view chooses staffed headquarters first, then lowest GUID.
The simulation also accepts an explicit parent ID. Remove subordinate habitats
before removing headquarters. Clearing a headquarters region is blocked while remote subordinates exist.

`TryHireAdministrator` fills the role fixed by habitat size. A local hire
requires an active parent. `IsOfficeActive` checks staffing, operation, pause
and damage capacity up the chain. Restoring operation resumes the assignment.
Upgrades and hires are immediate with no upfront fee.

## Specialists and payroll

`Specialist` holds identity, role, assignment, base competence, service
hours, salary and pay status. The office holds the assigned person.
`CampaignState.Specialists` enumerates employees across developed regions.
Transfers move a specialist to an operational vacancy of the same role on
the same body. Both assignments change before the save notification.
Dismissal or demolition ends employment. Other residents remain aggregate.

After each region's economy step, employees draw 40 credits per hour for a
Site Operations Manager or 20 for a local administrator, even while the
building is offline. The agency bridge carries the deduction into the
shared treasury for observed and background bodies. Within the existing
body and region order, headquarters receive priority, then local offices.
Installation GUID breaks ties. If a full step's salary is unavailable,
the employee takes unpaid leave for that step without accruing debt.

Each hour of paid active duty adds 0.0005 to competence, starting at
0.60 and reaching 1.00 after 800 hours. Inactive offices have zero
efficiency and capacity. Otherwise management efficiency equals competence
times the host's physical capacity fraction. Administrative capacity is
20 times efficiency at headquarters or 8 times efficiency locally.

## Local autonomy and delegates

Permanent coverage is computed first. A staffed, paid and functional office
with a permanent connection is Operational. Loss of the host or staff
suspends operations and preserves claims. Removing the office dissolves its
jurisdiction. An outage alone never removes infrastructure.

An otherwise working local office outside its SOM coverage is Degraded.
It continues accruing experience and servicing existing claims with half its
normal AC. The last received permissions and monthly ceiling still apply.
Spending also respects current shared district funds, resources and treasury.
The original supplement expires at month end. Isolated offices cannot change
policy or request new funds.

With an active parent SOM, F10 gives the assigned local administrator a
temporary mandate for that office. This restores current policy and full AC.
The office remains Degraded because permanent coverage is broken. Neither
isolated nor delegated offices can claim regions or relay coverage. F10
revokes the mandate. Loss of either endpoint or restoration of permanent
coverage ends it automatically. No employee is hired or moved.

## Administrative maps

`CampaignState.AreaForOffice` snapshots direct claims and office homes.
An HQ includes every linked local office, including suspended and isolated
members. A local focus includes only that office. The home comes first,
followed by unique H3 IDs in numeric order. Homes locate offices without
granting ownership. Claims come from the same geography disks used for
jurisdiction. A snapshot therefore preserves disconnected components,
overlap decisions and gaps without flooding from a centre.

Main compares the ordered IDs after simulation steps and when returning
from a region. A changed set reloads and fits the mosaic. The same set
retains geometry, pan and zoom while ownership and status labels refresh.
AreaView uses the same corner keys as AreaDiorama to trace each region rim.
Hit testing uses the projected rims to exclude gaps. Only the outer edges
of the union and edges bordering holes get skirt walls. Grid lines and
river strokes are cached until the screen transform changes. The existing
relief, water and coast paths still consume the original fine tiles.
Administrative focus is session UI state and requires no save changes.

## Administrative coverage and jurisdiction

`CampaignState.AdministrativeCoverage(officeId)` returns a snapshot of H3
region IDs. SOM Headquarters start with two rings (normally 19 regions).
A local office adds one ring (normally 7 including its centre) when its host
is reachable from its own SOM. Both use `GeographyProvider.Window`, including
pentagon distortion and bake boundaries. A queue expands each SOM's district
through paid, operating offices until no new centres are reachable. All
locals report directly to the SOM regardless of distance. An isolated cycle
cannot sustain coverage. Payroll settles across the body before duty accrues.

`Jurisdiction()` maps each claimed region to its SOM, direct office and
activity. `ResponsibleOffice(region, installationId)` uses that assignment
for every installation there. These are operational duties only. Each office
claims unassigned regions in its own disk, centre first. Existing claims survive loss of capacity, pay or connection,
with suspended offices marked inactive. Demolition releases their claims.
When several offices first qualify together, headquarters precede relays,
with stable GUID order for headquarters and colocated relays.

`TryReassignRegion(region, officeId)` moves the direct duty to a reachable
office covering the region in its own disk. The same operation delegates within
a district or transfers between SOMs. Overlap alone never moves a claim.
The renderer can consume these snapshots without loading additional tiles.

## Administrative workload and spending

M7.C6 replaces the earlier claim limit. Expansion, hiring, construction and
manual repairs remain available at any workload. Each installation in a
claimed region contributes once to the direct office, including damaged and
paused buildings. A SOM pays a separate coordination cost for each attached
local office. Delegation transfers the entire region's infrastructure load.

Set `CampaignState.Administration` at construction to tune the simulation.
`AdministrationSettings.Weights` maps building categories to capacity points.

| Category | Default points |
|---|---:|
| Storage | 0.5 |
| Habitat and unlisted categories | 1 |
| Power | 1.5 |
| Logistics and life support | 2 |
| Production and science | 3 |

`CoordinationCost` defaults to 1. For active offices, response hours equal
`BaseResponseHours × (1 + OverloadSlope × max(0, load / capacity − 1))`.
Defaults of 1 game hour and 20 double the delay at 105% utilization.
Each eligible failure accrues a fraction of a response per step, using the
current workload and staff capacity. Inactive offices and disabled repair
classes pause progress. A completed response waits for authorization,
credits and materials. The normal repair timer starts only after payment.
No production multiplier depends on administrative load.

M7.C8 schedules at most one service job per installation per step. Damage
takes priority. Destroyed installations require explicit rebuild permission
and follow the normal repair bill and timer. Healthy headquarters can buy
shortfalls to 6 electronics, 12 metals and 4 chemicals for 1,000 credits
per unit, credited to the shared body inventory. Preventive work
costs 2,000 credits and one chemical and halves technical risk for 168 hours.
A permanent reliability upgrade needs smelting, 10,000 credits, two metals
and two electronics and multiplies that risk by 0.75. The effects stack.
All four permissions default off. Manual service bypasses response time
and district limits. The next step checks live needs before spending.

M7.C7 provides independent technical and environmental repair permissions,
both off initially. The SOM and its locals share one monthly credit limit
(initially zero). Limits and supplements reserve no money. Payroll and
manual repairs remain separate. The common simulation step processes
regions in H3 order and competing repairs by installation GUID, rechecking
the remaining limit and agency treasury before each ordinary repair payment.
Successful automatic repairs log the game hour, direct office, target,
cause and credits. The site panel shows the latest expense.

A blocked district raises one notification with the repair count, estimated
cost and shortfall. Further blocked bills update that request. Declining
mutes funding requests while monitoring continues. Policy changes and
one-time supplements reopen consideration on the next step. A new UTC
calendar month resets spending, supplements and declines, preserving the
recurring limit, permissions and expense history. The same policy runs
in observed and background simulation.

## Infrastructure reliability

Every developed region uses the same fixed step. Earth skips the technical
roll entirely. Elsewhere, let m be the fraction of known catalogue technologies
unlocked by the agency. Each running, undamaged installation rolls once per step
with probability `hours × HazardPerBuildingHour × (1 − m × (1 − MatureHazardFraction))`.
Set `CampaignState.Reliability` at construction with `ReliabilitySettings(baseRate,
matureFraction)` to tune risk without changing saves. The defaults in
`CampaignDefaults` give 0.000020 per hour initially, 0.000012
halfway through research and 0.000004 at full research. Only power surges and
leaks enter this draw. Dust and impacts are environmental damage. Explicit
event outcomes bypass the roll on every body. Research never changes open damage.

An open failure below `FailureOfflineSeverity` (0.50) leaves capacity equal to
one minus severity. This scales generated power, material inputs and outputs,
science and factory work. Consumers still require rated power. The shared
parts queue uses the best available factory on its body. More severe damage,
destruction (0.85) and ongoing repairs stop work. An unmet operating requirement
sets an idle reason independently of damage. The next step checks it again.
Only physical damage appears in the repair queue.

## Environmental events

At each 24-hour boundary, `EnvironmentalCatalogue.ForDay` uses the campaign
seed, exposure flags and day number to select at most one regional event per
developed body. A second value from the same local generator indexes sorted
developed regions. Neither draw consumes the campaign RNG. Research, open
decisions and the viewed region do not enter the schedule. These probabilities
are game balance settings.

| Exposure | Daily chance | Duration | Regional effect |
|---|---:|---:|---|
| Airborne dust on Mars | 3.5% | 24 h | Solar output falls 80% and surface travel slows 50% |
| Solar activity on all three bodies | 1.5% | 8 h | Solar output falls 30% and surface radios lose contact |
| Little atmospheric protection on Moon and Mars | 0.5% | 6 h | Debris slows travel 60%. One undamaged installation takes 65% damage at onset |

Advanced Habitats halves dust and impact losses. Deep Space Comms prevents
radio blackout and halves storm-related solar loss. Solar losses multiply
physical capacity before power allocation. Non-solar sources retain their
normal output. Local radios work without a tower. Once towers are built, one
must be running. Loss of contact blocks dispatch and suspends trips. The
slower endpoint determines how much time is added to the saved arrival hour.
No secondary failure roll runs. Orbital geometry and site scoring are unchanged.

## Background simulation (M7.C0)

Each baked body has a `BodyWorld`, a `CampaignState` and a `CampaignService`.
Startup enumerates region shard files independently of the view cache, validates
each against a temporary tile, and retains the installations. The foreground
alone owns the rendered scene. Changing bodies checkpoints and reopens the same
generation. With `--nosave`, the scene handoff transfers metadata and installations
in memory. A failed checkpoint cancels a normal body switch.

| Tier | Selection | Work |
|---|---|---|
| 0 | Active region on the viewed body | Render, accept commands and simulate installations |
| 1 | Every other developed region | Same simulation step without rendering |
| 2 | Other undeveloped regions | Load terrain on demand, no periodic hex work |

`AgencySimulation.Advance` divides game time into at most 0.25 h steps. Each
body reads the same starting hour, in ordinal body order. A sorted index of
populated regions drives construction, maintenance, power, production and
consumption. Rover arrivals run even without installations. The metadata
bridge carries shared credits, science and RNG forward between bodies while
keeping physical inventory local. Part queues use current factory availability.
The agency clock advances once, then managers, contract deadlines, one global
event roll and due operations run. The same path handles launch waits, flight
durations and CLI advances. Distance and wall time never select a tier.

The current RNG state selects a developed body for a decision, with the first
baked body in ordinal order as fallback. Region targets use developed regions.
Missions resolves choices against the origin, including local stock and damage.
The global toast stream reports decisions, construction, failures, repairs,
qualifications, scheduled operations and arrivals. Toasts are transient.
The first scheduled command supports installation pause/resume via the Sim API.
There is no scheduling UI. See [save compatibility](save-format.md#m7c0-background-simulation).

Memory includes each body's region directory plus developed installations.
Startup and checkpoint cost grow with stored shards. Long advances process
every step synchronously. See [measurements](roadmap.md#m7c0-background-simulation).

## 1. Principles

1. **`Sim` is engine-free.** No Godot types, no file-system side effects beyond
   the tile/save loaders, no rendering. Everything deterministic and unit-testable.
2. **The pipeline bakes, the runtime loads.** Heavy geometry, biome classification,
   land-cover aggregation, bathymetry and crater detection happen offline in
   Python. The runtime reads compact tiles. Imagery and fluid sidecars are
   presentation-only and never enter gameplay state or the save contract.
3. **Campaign state has one owner.** `CampaignState` is the single source of truth
   for installations and the rover fleet. `SiteView` is the only view that routes
   placement/removal mutations into it; `RegionView`, `ManagementView` and
   `AreaView` are read-only inspectors. Rover purchases and dispatch also go
   through `CampaignState`, which saves via `CampaignService`.
4. **Saves are guarded.** A campaign is tied to the exact body and bake it was
   created against (`bodyKey` plus fingerprint), written atomically, and never
   silently overwritten when unreadable or cross-body.

## 2. Layers and dependencies

```
┌──────────────────────────────────────────────────────────────┐
│ Game (Godot 4.7.2, net8.0)                                   │
│  Main · MoonGlobe · RegionView · AreaView · ManagementView     │
│  SiteView · ShellOverlay · CampaignService · GameSettings      │
└───────────────────────────────┬──────────────────────────────┘
                                │ ProjectReference
┌───────────────────────────────▼──────────────────────────────┐
│ Sim (net8.0, pocketken.H3 4.5.0.1)                           │
│  Hex · Biomes · Movement · World · Site · Buildings · Campaign │
└───────────────────────────────┬──────────────────────────────┘
                                │ reads
┌───────────────────────────────▼──────────────────────────────┐
│ data/<body>/manifest.json + fine.bin                         │
│ optional color.bin/imagery.json + Earth fluid.bin/fluid.json │
│ (both presentation only; biome byte stays authoritative)      │
└───────────────────────────────▲──────────────────────────────┘
                                │ writes
┌───────────────────────────────┴──────────────────────────────┐
│ pipeline/ (Python 3.13: h3, rasterio, numpy, Pillow)         │
└──────────────────────────────────────────────────────────────┘
```

Projects: `SpaceProgramManager.slnx` → `Sim`, `Sim.Tests`, `Game`.

## 3. Sim modules

| Module | Responsibility |
|---|---|
| `Sim/Hex` | `HexGrid`: H3 index ↔ lat/long, neighbours, parent/children, distance |
| `Sim/Biomes` | `Biome`, `WaterKind`, `WaterPlacement`, `DominantBiomeResolver` (area share → neighbour majority → distance → priority); `Biome.IsWater` derives from the authoritative byte |
| `Sim/Movement` | `MovementModel` (directed grade, crater and water rules), `TerrainMode`, `RoutePlanner` (minimum-time A*), `RegionalRoutePlanner` (H3 corridor and fine-cell graph) |
| `Sim/World` | `BodyManifest`, `BodyWorld`, `KnownBodies`, `RegionTile`, `HexRecord`, `TileFormat`, `BiomeRegistry` |
| `Sim/Site` | `LocalGrid` (37-cell axial disk), `SiteScore`, `SiteFactors`, `SiteScorerConfig`, `RegionTileScoring` (sunlight, comms, terrain, resources, crater clearance, water exclusion by default) |
| `Sim/Buildings` | `BuildingDef` (18 shared IDs including `engine_factory`, plus Earth `offshore_pad`/`barge_port`), `BuildingCatalogue`, `BuildingRegistry`, `BuildingInstance` (`ParentHex` + `LocalCenter`), `BuildingStatus`, per-body biome restrictions, `buildOnWater` and local placement validation |
| `Sim/Campaign` | `CampaignState`, site/region and save state, technology, rovers/barges, missions, failures/repairs, `CampaignFactories` for prepaid FIFO production/inventory and `CampaignRockets` for assembled/used engines |
| `Sim/Campaign/CampaignTestResources.cs` | Explicit test-only override of credits, science and stockpile, with IDs derived from campaign data and gameplay definitions; uses the existing metadata save, not a new schema |
| `Sim/Hardware` | `EngineDesign`, `EnginePresetCatalogue`, `EngineBenchmarks`, `VerticalFlight`, `EngineCurve`, `HardwareCatalogue`, `BurnAreaCatalogue`, `NozzleMath`, `StandardAtmosphere`, `EngineEvaluator` and `EngineTestRunner`; engine-free evaluations, benchmark comparisons and simplified one-stage flights |

`EngineTestRunner` reports and samples the same outcome distribution: nominal
probability plus anomaly and RUD from the remaining budget. Feed and nozzle
separation warnings allocate their graded contribution to anomalies before
the remaining failure probability is split. Their visible instability
still affects the cutaway. A design outside the sustained-flow model has no
TEST roll. `EngineCurve` retains edit points
in the sampled profile and derives local mean thrust and Isp from the profile's
impulse.

M5 gameplay definitions (tech, contracts, events, failure causes) are static
catalogues in `Sim`; only generated or player-owned state — unlocks, contracts,
pending events, rover fleet and typed failure records — is persisted in the save.
Derived values such as repair duration and cost come from the static cause plus
severity, so tuning never changes the save contract or bake fingerprint.

M6 C4b adds a shared `engine_factory` to the placement catalogue. Queues are
typed state keyed by installation GUID, and completed units are counted by preset
id. Both live alongside the treasury and stockpile in the atomic v5 metadata
file. The region shard supplies placement, pause, power and damage state. The
simulation advances queues after the region's operating status is resolved;
all developed regions participate regardless of view. A prepaid reservation
remains refundable until the first productive step, when current learning
fixes the work required. Leftover time after completion uses the newly earned
experience for the next order. `ShellOverlay` renders the factory view supplied by
`Main`, and `Main` routes order/cancel commands through `CampaignState` and
`CampaignService`.

M7.C13 stores released snapshots in body metadata. Each started 10 kg of
engine dry mass adds 5,000 credits, one metal and one hour to the base
production bill of 50,000 credits, four metals and six hours. The normal
tooling and experience rules apply. Test assembly rounds each 100 kg of
structure or propellant up to one metal or chemical respectively. A flight
reaching 1 km completes an active First Kilometre contract. The normal
claim action pays its reward once.

Save v6 adds a campaign-wide rocket hangar. Assembly consumes one finished
catalogue or released custom engine plus metals and chemicals. New test
assemblies allow at most 100,000 kg each of structure and propellant.
Existing vehicles keep their saved dimensions. Launch requires an operational pad in a loaded region, and
the deterministic vertical flight result is saved once. Older saves migrate
with an empty hangar. See [`hardware-calibration.md`](hardware-calibration.md)
for historical reference limits and the deliberately reduced flight model.
The XLR11 research order uses a typed `engine:<presetId>` contract counter:
`CampaignState.TryDeliverContract` removes one whole unit from engine inventory
and updates the saved progress, never the resource stockpile. Missions also
shows completed but unclaimed contracts so the player can collect the payout.

`Sim/Time` defines scenario epochs and deterministic UTC conversion. The v10
`AgencyCampaign` root owns shared funds, research, contracts, events, clock and
per-body physical inventories. `AgencySlotStore` lists playable v10 slots and
archived v1–v9 roots. `Main` loads a body-specific v7 shard through
`CampaignService`. `AgencyMetaBridge` synchronizes shared fields and binds
the primary depot and finished engine dictionaries by reference. Body switching keeps the agency slot and its generation ID, while
the bake fingerprint gate applies to every body. See
[`save-format.md`](save-format.md) for ownership and layout.

`Sim/Mission` includes staged vehicle and payload catalogues, a preflight
delta-v budget, 3D guided point-mass ascent, orbital satellites and the
embedded DE440 Moon position series. `MoonWindowFinder` ranks launch and
first-orbit burn times. Mission Control connects part production, assembly,
payload integration, counted satellite clusters, target-area choice, an optional
measured Earth-orbit contract, orbital launch and replay to the agency. The numerical
`TranslunarTrajectory` currently computes an Earth–Moon close approach and
corrects its transfer impulse against the measured perilune altitude. Its miss
value is the absolute error from the requested closest-approach altitude. The
circularization impulse is measured at that approach. Flight Control sends the
player's approach-altitude target to the background search; the preview itself
does not launch a mission. The older vertical test rocket remains a separate
hardware path.
The v8 agency flight path now records a lunar flyby or capture attempt after
the guided Earth ascent. It uses remaining stage propellant to gate transfer.
At the closest sampled lunar approach, the onboard payload motor spends
propellant on an impulsive circularization. The post-impulse state determines
the achieved orbital elements and satellite deployment. If the required fuel
exceeds the supply, the mission records a passage without capture.
The guided ascent stores its inertial terminal position and velocity. The
transfer coasts that state to the scheduled burn, solves a new lunar trajectory,
and burns the required impulse from the remaining stages. The resulting fuel,
mass and active stage are saved with the flight. A close passage
means entering the Moon's approximate sphere of influence; the actual perilune
may differ from the requested altitude. After saving, the shell replays ascent
and transfer samples and shows the insertion result. Before committing a
future departure, Godot advances the loaded campaign in its usual quarter-hour
steps, synchronizing agency production each step. A pending decision, new
installation failure or unavailable pad stops the wait before launch.
Lunar landing lowers a high capture orbit to a circular approach about 100 km
above the selected hex. The solver searches available passes and integrates
the thrust requirement along a guided path to the rotating surface. It checks
altitude, thrust, fuel and the terminal velocity relative to the surface.
Predicted descent failures retain the payload in its insertion orbit. A
successful descent records the landed payload in the agency and exposes a
mobile rover through the Moon's normal fleet state.

Earth recovery capsules compute a fueled deorbit from the flown state, assess
entry speed and angle, and apply a simplified parachute phase. Constellation
flights within 30 km or 2% of the first insertion share its nominal altitude
and epoch. This models station keeping at gameplay scale. Relay reliability
and ground station visibility contribute to regional site and mission network
status. Ground station searches use loaded campaign regions. A predicted
downlink is required for a routine descent. The override can authorize an
autonomous descent with valid hardware and fuel.
Flight Control's orbital map projects the active body's baked region imagery
(or biome colours) to an equirectangular texture on demand. It draws satellite
ground tracks from persisted orbital slots and the selected satellite's
geometric horizon footprint using the shared orbit clock. The view is read-only
and supports Earth, Moon and Mars without additional bake or save fields.
The interactive window search runs on a worker task and returns to the Godot
main loop when ready. The CLI smoke path computes synchronously before frame
sampling so its output is deterministic.

### Rover and barge routing

The region preview and fleet dispatch share the same fine-cell A* search.
For each adjacent pair, `HexGrid.DistanceKm` measures great-circle distance
between cell centres using the manifest radius in km. Directed grade
`g = (destination metres − origin metres) / (1000 × distance km)` is a ratio.
Leg time in hours is `km / (base speed in km/h × multiplier)`.

| Leg | Speed multiplier |
|---|---|
| Level or climbing | max(0.25, 1 − 4g) |
| Descending | min(1.15, 1 − 3g) |
| Entering a single-cell / multi-cell crater on land | 0.70 / 0.80, replacing grade |
| Waterborne, both cells water | 1.10 regardless of depth or crater |
| Amphibious, either cell water | 0.65 regardless of grade or crater |

Both endpoints must allow the unit. Land rovers cannot cross water and
barges cannot touch land. A 50 m rise over 1 km yields 0.80, over 2 km
0.90. A missing elevation provider or a non-finite endpoint implies zero
grade for that leg. Access and crater rules still apply. The bake stores
signed metre values, including valid zero and negative heights, without
a missing-value marker. Biome ranks play no role. Non-positive or non-finite
leg distances and base speeds are invalid. Cell means cannot resolve cliffs
or obstacles inside a hex.

For distant trips, coarse A* selects a corridor using region-centre
distances in km and checks for traversable borders on mixed terrain.
Alternative middle regions connecting the same two-step endpoints are
included. Fine A* then compares approaches, crossings and exits together.
Its time lower bound uses direct distance at the fastest permitted speed
(×1.15 on land or amphibious, ×1.10 for barges). Only the winning fine
legs count toward arrival. Each regional leg carries actual H3 cell IDs.
The search is optimal within this corridor. A faster or only connected
route outside it can be missed, for example along a winding coastline.

### Site sunlight

`SiteFactors.Sunlight` is the mean usable fraction of time (0–1) over the
footprint, shown as a percentage in the region score overlay. Each cell has
equal weight. The default threshold is 5° above local horizontal. The score
measures duration and does not scale panel power or account for incidence,
solar distance, weather, refraction, eclipses or the Sun's angular diameter.

One seasonal period is a full 360° orbit around the Sun (Earth's year for
the Moon). One local solar day is a 360° hour-angle cycle from noon to noon.
The model averages these cycles independently, without a campaign date or
an assumption that a lunar day lasts 24 hours. Orbital phase starts at
northern spring equinox. Declination obeys sin δ = sin(tilt) × sin(phase).
The effective tilts are 1.54° for the Moon, 23.44° for Earth and 25.19° for
Mars. At each of 96 uniformly spaced orbital midpoints, the hour-angle
crossings give daylight duration, including polar day and night.

Earth and Mars use an open horizon. On the Moon, each observer uses the
highest apparent elevation per 15° azimuth sector, clockwise from north.
The model projects H3 resolution 6 centre heights (metres) onto the local
tangent frame using the manifest radius converted from kilometres to metres.
First-ring cells cover about 60° each and second-ring cells 30°. Terrain
can only raise the minimum angle. The model samples 24 midpoints on each
potentially shadowed morning and evening arc. Time above the tallest
obstruction is counted analytically.

Only the loaded tile contributes. Missing neighbours at edges and ridges
beyond two rings can make sites look too bright. Baked cell averages cannot
resolve sub-cell crater rims or establish permanent shadow. This estimate
requires no extra DEM files, rebake or save migration.

### Live solar generation

The bound agency uses the simulation clock for each installed array on
Earth, Mars and the Moon. The seasonal geometry above gives solar elevation
and azimuth at every step. The local solar days are 24, 24.6597 and
708.734 hours respectively. The simulation samples two rings across region
boundaries with the same spherical projection and 24 sectors. It caches
coordinates and horizon angles by fine cell in the campaign. Closing the
view has no effect on generation. The next load rebuilds the cache from
the fingerprinted bake.

Direct generation is zero at night and whenever the Sun is below the
local skyline. Otherwise clear output is rated kW times the sine of
elevation. The simulation applies weather and damage in sequence and
uses the result in both the local power grid and the site readout.
The finite two-ring radius and cell averages limit the simulated shadows.
The annual placement score retains its local tile rules.

### Site communications

The former site score assigned every body a fixed Earth above (0°, 0°).
`CommunicationVisibility.AtHour` now returns instantaneous link quality.
`SiteFactors.Comms` averages `MeanQuality` across footprint cells. Each cell
uses the best available link at each time, on a scale from 0 to 1. Hours
start at campaign hour zero. Coordinates are degrees north and east.

| Body | Rotation (game hours) | Direct link model |
|---|---:|---|
| Earth | 23.9344696 | No implicit link. Ground stations rotate with sites. Satellites move relative to the rotating surface. |
| Moon | 655.728 | Tidally locked with approximate libration. Sub-Earth longitude is 7° × sin(phase), latitude 6° × cos(phase). Earth must clear both 5° and the local [terrain horizon](#site-sunlight). |
| Mars | 24.622962 | A distant Earth lies in the equatorial plane, overhead at longitude zero at hour zero. Its subpoint moves west one turn per spin. |

Phase advances uniformly from zero to 2π per spin. The 5° mask gives Mars
an exact direct fraction of acos(min(1, sin(5°)/cos(latitude))) / π, with
acos in radians. All longitudes at one latitude have equal direct time.
The model omits orbital drift, conjunctions, atmosphere, signal delay and
link budgets. The libration amplitudes are gameplay approximations.

The forecast covers the next spin from the current game hour (default 0).
It takes the next occurrence of each of 96 fixed phase midpoints. During
direct outages it averages the better of local station quality and the
best same-body operational satellite's age-adjusted reliability, using
`OrbitGeometry` and a 5° satellite mask. Short passes can fall between
samples. Only the direct lunar link checks terrain. Active, unpaused
tracking stations (0.1 km) and relay towers (0.035 km) in loaded regions
use spherical line of sight with quality decreasing to zero at the horizon.
Their state is held fixed for the forecast. A local relay implies onward
connectivity. No multi-hop path is traced. Without a network, Earth sites
and the lunar far side receive zero. Unknown bodies use local stations only.

Placement computes a fresh score. The overlay snapshots the network on
entry. Mission Control retains its instantaneous network display and lunar
descent keeps its separate flight-specific downlink check.

### World loading

`BodyWorld.Open(bodyKey, dataRoot)` resolves `bodyKey` through `KnownBodies`,
finds the data root (explicit path, `SPM_DATA`, or upward search), loads
`data/<bodyKey>/manifest.json`, validates it, and keeps `fine.bin` open via a
`RandomAccess` handle. `GetRegion(index)` slices the region's bytes and builds a
`RegionTile` on demand. Only one region tile is held at a time by the runtime.
The manifest's `bodyKey`, resolutions, region count and `generatedUtc` form the
bake fingerprint used by the save gate.

The [surface integration tests](development.md#surface-integration) select
one data root per run. In CI the pipeline writes synthetic fixtures to
`SPM_DATA`. At matching coordinates the tests compare H3 identity, biome
access, signed heights, score factors and travel times. Only real Earth
uses named geographic expectations. See [D63](decisions.md#d63--verify-surface-data-and-simulation-together)
for the model limits and save policy.

### Tile format (v1)

`manifest.json` lists every region with `index`, `dominantBiome`, `hexCount`,
`offset`, `length`. Each tile is a 20-byte header (`SPMF` magic, version,
resolutions, hex count) followed by 4-byte records: biome `u8`, elevation `i16`
little-endian, crater `u8`. Pentagons have 286 children instead of 343. Earth
uses the same tile records: its 15 land/water biomes and water class are encoded
in the biome byte, bathymetry uses the elevation field, and craters stay `None`.
`TileFormat` remains v1; flow detail lives only in the optional fluid sidecar.

## 4. Runtime modules

| Class | Role |
|---|---|
| `Main` | Body selection and system-map travel, mode state machine (`Globe` / `Area` / `Region` / `Management` / `Site`), area-first drill-in, HUD, input dispatch, shell commands (tech, missions, maintenance, fleet, move), shared isometric yaw, CLI parsing and frame gate; owns the body's `BuildingRegistry`, `CampaignState`, `CampaignService` |
| `MoonGlobe` | Renders all 41,162 H3 region boundaries of the active body as one static `ArrayMesh` rotated by a canvas-item shader; hover/select, yaw/pitch/zoom, pan, per-region imagery/biome colour toggle (class name predates Mars) |
| `SurfaceImagery` | Optional presentation-only sidecar loader: validates `imagery.json`/`color.bin`, exposes per-hex region colours and per-region means, never touches `Sim` or save state |
| `FluidOverlay` | Optional presentation-only Earth fluid loader: validates `fluid.json`/`fluid.bin`, builds screen-space river strokes from the low direction/width bits; never touches `Sim`, placement or saves |
| `RegionView` | One region's 343 hexes in a gnomonic tangent plane; five overlays (including surface imagery), flat water fills, hover/select, LMB entry into a buildable fine hex, `--route` dev hook, aggregate site markers (read-only) |
| `AreaView` | Geographic windows (19 tiles by default) or administrative snapshots on one tangent plane or as one isometric diorama; region hover/outlines, rover/barge markers and cross-region tracks, flat/isometric water surfaces and river strokes, optional faceted terrain-slope shading. LMB opens a region (or dispatches an armed mover), RMB recentres, RMB drag pans; shared 60° yaw (read-only) |
| `ManagementView` | Isometric diorama of the same region: one painter-sorted `ArrayMesh`, relief (flattened over water), overlays, river strokes, pan/zoom/pick, shared 60° orbit, aggregate site markers (read-only) |
| `SiteView` | One fine hex as a 37-cell isometric local grid; nearest-centre picking, footprint ghost, placement/removal via `CampaignState`; reuses `IsoProjection` |
| `CampaignService` | Binds the campaign to one save slot: gates on the bake fingerprint, loads shards before a view, saves immediately on change, keeps `slot.json` current, quarantines corrupt shards, reports status |
| `GameSettings` | `user://settings.json`: save root, last slot, relief default, FPS flag. Never inside a slot |
| `ShellOverlay` | Immediate-mode front end: main menu, slot list, schematic Solar System Map, pause, settings, search, tech tree, missions/events, maintenance/repairs, fleet (garage/rover and port/barge capacity plus purchase rows), Move (choose a ready unit) and toasts. Views are supplied by `Main` through providers; the shell owns no game state, emits `Command` to `Main` and takes exclusive input while open |
| `IsoProjection` | Pure helpers for the isometric projection, inverse projection, painter depth and plane rotation |

### Startup and slot flow

```
launch
  → GameSettings.Load()                 # user://settings.json, per-body last slots
  → bodyKey = --body / pending body / "earth" if baked, else "moon"
  → BodyWorld.Open(bodyKey)
  → SurfaceImagery.TryLoad(world)           # optional; warns and falls back
  → FluidOverlay.TryLoad(world)             # optional Earth sidecar; warns and falls back
  → no user args (or --menu)  → ShellOverlay main menu
      Continue / Play slot    → store pending slot, ReloadCurrentScene
      System Map travel       → validate target bake, store pending slot + body, reload
  → any other user arg        → StartCampaign(slot) directly (automation)
StartCampaign(slotId)
  → CampaignService.Load()              # campaign.json through bodyKey + fingerprint gate
  → slot.json view snapshot            # restore mode, region, cameras, selected site hex
  → RegionView / ManagementView load the region on demand
  → ColonyRotationSteps restores one shared isometric yaw (0–5)
  → AreaView loads the active region plus two rings of neighbours
  → SiteView loads the selected fine hex when mode is "site"
```

Cross-body slots are listed as `Incompatible` and refused by `Load()` before any
file is written; map travel creates a fresh slot when the target body has none.
Slot switching, body switching, returning to the main menu and starting a new
campaign all use `SceneTree.ReloadCurrentScene()`. `_ExitTree` flushes the current
slot and writes its view snapshot; static pending-slot/body flags are read by the
new scene. One campaign service therefore lives per scene, and no half-swapped
state exists.

## 5. Data flow

### Input → state → disk

```
mouse/keyboard
   → Main input dispatch
   → SiteView hit-testing (local grid cell)       # only in site mode
   → CampaignState.Preview / TryPlace / TryRemove(parentHex, localCell)
   → CampaignState.RegionChanged
   → CampaignService: CampaignStore.SaveRegion + SaveMeta + SaveSummary
   → <slot>/regions/<h3>.json + <slot>/campaign.json + <slot>/slot.json
```

`RegionView` hit-tests for selection and buildable-hex site entry, `AreaView`
hit-tests for region navigation and dispatch targets, and `ManagementView`
hit-tests for selection; none mutates `RegionState` directly. Route preview is a
dev hook (`--route`), not the default left-click. `SiteView` calls campaign
methods and then refreshes its cached installation list.

### Disk → state → view

```
CampaignSlotStore.List()
   → CampaignStore.TryReadHeader()        # metadata only, never opens a slot
   → CampaignStore.TryReadSummary()       # slot.json cache, rebuilt when stale
CampaignService.Load()
   → CampaignStore.LoadMeta(fingerprint)
   → CampaignState.RestoreMeta(meta)
CampaignService.EnsureRegionLoaded(regionIndex)
   → CampaignStore.LoadRegion(regionIndex)
   → CampaignState.InstallRegion(stored, tile)   # rebuild local footprints, drop invalid records
RegionView.Load(world, regionIndex)              # must run after EnsureRegionLoaded
world.Geography.Window(regionIndex, rings) or campaign.AreaForOffice(id).Regions
  → EnsureRegionLoaded(index) for every tile      # building markers stay complete
AreaView.Load(world, campaign, regionIndices)    # diorama/flat window + rover markers
ManagementView.Load(world, regionIndex)
SiteView.Load(world, tile, hexOrdinal, campaign, registry)  # site mode only
```

Imagery and Earth fluid detail follow a parallel, presentation-only path that
never enters the campaign or fingerprint gate:

```
data/<body>/imagery.json + color.bin
  → SurfaceImagery.TryLoad(world)      # body/resolution/hex-count/length/hash checks
  → RegionView/AreaView/ManagementView per-hex fills
  → MoonGlobe precomputed per-region means for legacy imagery bakes
  → optional lod.jpg shared by MoonGlobe and LodProbe through GlobeCells.gdshader

data/earth/fluid.json + fluid.bin
  → FluidOverlay.TryLoad(world)        # same validation shape; biome byte unchanged
  → RegionView/AreaView/ManagementView river strokes
```

## 6. Coordinate systems

### H3

- Region: resolution 3, 41,162 per body (roughly 60 km on the Moon; ground area
  differs on Mars and Earth).
- Fine hex: resolution 6, 343 per region (286 on pentagons); ~0.9 km edge on the
  Moon. Mars and Earth deliberately keep the same resolutions.
- `RegionTile.Cells` is in H3 child order, matching the Python pipeline; the
  order is covered by `ChildOrderTests`.

### Local site grid

Inside a site, cells are axial `(q, r)` in the disk
`max(|q|, |r|, |q + r|) <= 3` — 37 cells. `LocalGrid.IsInside` is the only
boundary authority; `LocalGrid.Footprint` expands a centre and radius, and
`CampaignState.Preview` rejects footprints that leave the disk or clash with an
existing installation in the same site. The disk is independent of H3 geometry:
a fine hex is the container, not a footprint cell.

### Region tangent plane (2D views)

The region is projected gnomonic-style onto the tangent plane at the region
centre: `plane = (v·east, v·north) / (v·centre)`, in radians. Screen mapping is
`center + pan + (x·scale, -y·scale)`. Elevation is converted to plane units by
dividing by the body radius before being used by the isometric view.

### Globe projection

The globe rotates the same east-positive unit vectors in yaw and pitch, then
maps `(-x1, y)` to screen `(x, -y)`. The screen-X inversion is deliberate: the
camera looks down `+z1`, so raw `x1` increases westward. Drawing, hover picking,
outlines and `FocusRegion` all use the same `Rotate` convention, so the flip
keeps interaction aligned and makes west/left and east/right match a map. Region
fills use the real H3 boundary vertices (already cached for outlines) rather
than a shared flat regular hexagon; adjacent cells therefore share edges and the
globe has no seams. The shader discards fragments with rotated `z <= 0`, which
clips the limb exactly even for cells straddling the horizon.

### Isometric projection (colony view)

```csharp
Project(plane, z) = ((x - y) * cos30, -(x + y) * sin30 - z)
Unproject(iso, z) = inverse of the above
Depth(plane)      = x + y        // larger = farther, drawn first
Rotate(plane, pivot, cos, sin)   // orbit about a pivot in plane space
```

A 60° orbit maps the hex lattice onto itself, so prisms keep their shape and only
the terrain silhouette changes. Rotation is applied to centres and corners before
projection; the depth sort and wall normals use the rotated plane. `Main` owns one
0–5 yaw step: `Q`/`E` update both `ManagementView` and the isometric `AreaView`,
and `slot.json`'s existing `colonyRotationSteps` restores it. Flat area and region
views remember the value without drawing it.

`SiteView` reuses these helpers for its 37 local cells; it does not add a second
isometric engine. Picking in the region, colony and site views is nearest
projected cell centre within a radius, not polygon containment.

## 7. Rendering and performance

- **Globe** — one static `ArrayMesh` of every region's real H3 boundary, rotated
  by `Shaders/GlobeCells.gdshader` with four uniforms (`yaw`, `pitch`, centre,
  scale). Camera changes cost no geometry rebuilds; toggling imagery/biome
  rebuilds the static mesh once with new vertex colours. Hover/selected outlines
  and markers stay in the parent `_Draw` above the mesh (`ZIndex = -1`).
- **Region view** — fills are batched into an `ArrayMesh` (rebuilt when the overlay
  changes); outlines, site markers and route are drawn per frame. Imagery colours
  are copied per region at load. Site scores refresh on overlay entry.
- **Colony view** — the entire terrain is a single `ArrayMesh` with painter-sorted
  triangles, so the region costs one mesh draw; overlays only swap vertex colours
  (mesh rebuild). Each hex is a six-triangle fan from its own elevation to corner
  heights averaged across incident hexes, so neighbours share edges instead of
  forming stairs. Only the region rim has a skirt. This is a non-authoritative
  low-poly surface, not a raster heightmap; imagery, site markers and aggregate
  markers stay on the same mesh/marker path. Orbit rebuilds geometry arrays once
  per step.
- **Site view** — 37 local tiles in one small `ArrayMesh` with painter-sorted
  tops/walls; installation markers, hover/selection outlines and the footprint
  ghost are drawn per frame using `IsoProjection`.
- `--fps` prints frame time plus per-view draw timings (`LastDrawMs`,
  `AverageDrawMs`), and `--redraw` forces continuous redraws for benchmarking.
- `--frame-budget=<ms>` forces redraws, compares p95 frame time with the 20.00 ms
  limit and exits 0/1; `--frames` selects the measured-frame count (30–3600). CI
  runs 12 smokes covering colour and biome across both bodies, the site view and
  the tech screen.

## 8. Extension points

| Change | Where to start |
|---|---|
| New body | `pipeline/spm/bodies.py`, `KnownBodies`, `BuildingCatalogue`, the Solar System Map entry, then bake and launch with `--body=<key>` |
| New water rules | `WaterKind`/`WaterPlacement`, `Biome.IsWater`, `BuildingDef.buildOnWater`, `MovementModel`, `RegionTileScoring` and the `BuildingCatalogue` entry; keep TileFormat v1 and sidecars presentation-only |
| New overlay | `RegionViewMode`, palette in `RegionPalettes`, fill computation in `RegionView`/`AreaView`/`ManagementView`, globe routing in `Main.SetOverlay` |
| New imagery source | `pipeline/spm/imagery.py` `SOURCES` + `pipeline/spm/fetch.py`; keep the sidecar format and validation rules unchanged |
| New building | Add a `BuildingDef` to `MoonBuildings`, keep `MoonBuildings_AreConsistent` green |
| Simulation tick | `Sim/Time/SimulationClock.cs` + `AgencySimulation.Advance(hours)` from `Main._Process`, CLI and flight paths |
| Site grid size | `Sim/Site/LocalGrid.cs`; footprint validation in `CampaignState.Preview` |
| Site view | `Game/Scripts/SiteView.cs`; reuses `IsoProjection` and the campaign shard |
| Save migration | `CampaignStore.Version` + `EnsureSupported` + migration tests |

## 9. Known constraints

- Three bodies (Moon, Mars and Earth) with one rendered region and all developed
  regions simulated. The pre-elevation-fix Mars test save is intentionally
  incompatible; no migration or archive exists.
- Earth water is authoritative only in the biome byte: placement defaults to
  forbidden on water, while `offshore_pad` and `barge_port` opt in. Fluid sidecar
  data is ignored by gameplay; rivers are drawn as flat surface strokes.
- Real Earth bakes read pinned Natural Earth 1:10m land/lake/river vectors, NOAA
  ETOPO1 relief, Natural Earth Playas, RESOLVE Ecoregions 2017 cold and desert
  biomes and NASA Blue Marble colour through
  `pipeline/spm/earth_real.py`; the deterministic synthetic field remains only
  for `--synthetic` CI fixtures. Both paths sample every fine hex centroid, so
  biome, elevation and colour stay aligned. The globe samples continuous
  imagery when available. Flat views use the individual children per region.
  Desert (code 13) and Salt Flat (14) follow plains placement rules. Dry
  playas override elevation bands but never replace water or shore. Existing
  synthetic tile codes stay unchanged. The manifest lists both new biomes.
  `Game/Scripts/ReliefMath.cs` floors Earth's elevation span for presentation so
  gentle terrain is not exaggerated into spikes (D45, D46).
- Installations may share a fine hex only if their local footprints are disjoint
  inside its 37-cell site grid (plan §2.5, resolved in M3). H3-scale footprints
  are no longer used for placement.
- `RequiredTech` and `Cost` are enforced at placement. M5 C1 adds the tech screen:
  `TechCatalogue` holds static definitions and `CampaignState.TryPurchaseTech`
  spends `sciencePoints` immediately to set an unlocked id. `UnlockTech` remains
  the low-level marker used by code, tests and migration.
- Building models in Region, Colony and Area use the optional shared colony
  catalog (`res://Models`, then the external kit) with batched screen-space LOD
  and 2D status-pin fallback; see Regional modules. SiteView assets and the fixed
  2.5D art pipeline remain open (roadmap questions 11–12).
- `Main.cs` owns world HUD/input, simulation clock, mode wiring and startup;
  `ShellOverlay` owns the menu/pause/time/settings screens since M2 and the M6
  hardware designer screen. `HardwareDesigner.cs` is a transient, engine-facing
  view model: it holds one in-memory `EngineDesign`, calls `EngineEvaluator` on
  every change, draws the clipped cutaway/results and never touches campaign
  state or disk. Test altitude feeds `StandardAtmosphere` before evaluation;
  `C` opens a transient thrust-vs-time curve editor whose normalized points feed
  the same evaluator; `T` runs a seeded `EngineTestRunner` test whose RUD animation
  stays inside the same cutaway and whose playback marker follows the edited
  curve. Nothing is written to a save. Further screen splitting remains deferred.
- CI covers build, C# and imagery tests, synthetic tile/imagery bakes and 43
  headless frame-gate smokes (including liquid, solid, curve-preset and TEST designer markers).
  Analyzers and automated screenshot regression are still absent.
