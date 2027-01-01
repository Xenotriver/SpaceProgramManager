# Roadmap

> **Mirrored in `docs/roadmap.md` and `~/.opencode/plan/game_development_plan.md` — update both.**
>
> This file is the status-and-milestones view. The plan document keeps the full
> design spec (biomes, movement maths, construction rules, hardware outline).

## M8 in progress

The [supply preview](m8-supply.md) spans C0 local inventories, C1 multi-leg
surface routes, C2 contracted and agency freight, C3 power networks and C4 industrial
batches. C5 integration remains open. See the guide for pending work in each
stage. [M7.C14](https://github.com/Xenotriver/SpaceProgramManager/issues/21)
and [M8.C0](https://github.com/Xenotriver/SpaceProgramManager/issues/37)
remain acceptance references.

The [M7.C14 verification on M8](m7-validation.md) covers the automated
scenarios and scale measurements. GitHub issue #21 is closed.

- [M8.C0.1 · Earth access](https://github.com/Xenotriver/SpaceProgramManager/issues/49)
  implemented. Earth city search, local civilian services, coastal and
  river checks, a founding delivery and F4 quotes are covered by the
  [supply guide](m8-supply.md#earth-market-access).
- [M8.C0.2 · Terminal queues](https://github.com/Xenotriver/SpaceProgramManager/issues/50)
  implemented. Physical buffers, partial unloading, cancellation, outages
  and save/resume are covered by the [queue guide](m8-supply.md#unloading-and-queues)
  and `TerminalQueueTests`.
- [M8.C0.3 · Equipment](https://github.com/Xenotriver/SpaceProgramManager/issues/51)
  implemented. [Local hangars](m8-supply.md#equipment-and-local-hangars)
  track serials through production, surface transport, assembly, fuelling,
  qualification, contract delivery and flight. `EquipmentTests` covers
  in-transit resume and additive v10 migration.
- [M8.C0.4 · Recovery](https://github.com/Xenotriver/SpaceProgramManager/issues/52)
  implemented. [Recovery crews](m8-supply.md#recovery-crews) handle
  surviving cargo, dismantled structures and replaced parts. `RecoveryTests`
  covers interruption, loss of staff and resuming a blocked batch.
- [M8.C0.5 · Accounting](https://github.com/Xenotriver/SpaceProgramManager/issues/53)
  implemented. The [ledger](m8-supply.md#material-ledger) tracks
  physical changes, reservations, shortages and live buffers across v10 saves.
  See `MaterialLedgerTests` for coverage of remote recovery during unloading.
- [M8.C0.6 · Calibration](https://github.com/Xenotriver/SpaceProgramManager/issues/54)
  verified. [Starting orders](m8-supply.md#starting-orders-and-terminal-choices)
  and `SupplyCalibrationTests` cover first production, emergency air service,
  bulk loads, upgrades and renewal at the existing rates.
- [M8.C1.1 · River transfers](https://github.com/Xenotriver/SpaceProgramManager/issues/55)
  implemented. [Surface deliveries](m8-supply.md#surface-deliveries) keep one
  identity and reserve space through two ports. `SupplyRiverTransferTests`
  covers a missing barge, blocked unloading and resume on both Earth bakes.
- [M8.C1.2 · SOM routing](https://github.com/Xenotriver/SpaceProgramManager/issues/56)
  implemented. `SupplyRoutingTests` checks cost and time preferences, empty
  approaches, combined loads, priority and return trips.
- [M8.C1.3 · SOM forecasts](https://github.com/Xenotriver/SpaceProgramManager/issues/57)
  implemented. [Supply forecasts](m8-supply.md#som-forecasts) include lead
  times, planned construction, source restrictions and funding requests.
- [M8.C1.4 · Surface rescue](https://github.com/Xenotriver/SpaceProgramManager/issues/58)
  implemented. [Vehicle rescue](m8-supply.md#surface-rescue) covers repairs,
  relief vehicles, loss accounting and local salvage. `SupplyRescueTests`
  checks interrupted rescue, safe positions and replenishment after loss.
- [M8.C1.5 · Logistics centre](https://github.com/Xenotriver/SpaceProgramManager/issues/59)
  implemented. The [traffic map](m8-supply.md#logistics-centre) covers
  dispatch, queued stock, transfer priority and delayed delivery navigation.
- [M8.C3.1 · Terrain and solar generation](https://github.com/Xenotriver/SpaceProgramManager/issues/60)
  implemented. [Live solar generation](m8-supply.md#solar-generation) uses
  cross-region horizons on all three bodies. `SolarGenerationTests` checks
  directional shadows and battery charge in both simulation tiers after reload.
- [M8.C3.2 · Transmission lines](https://github.com/Xenotriver/SpaceProgramManager/issues/61)
  implemented. [Line work](m8-supply.md#transmission-lines) covers construction,
  upgrades, service, environmental faults, alternate routes and SOM repairs.
- [M8.C3.3 · Energy history and lunar night](https://github.com/Xenotriver/SpaceProgramManager/issues/62)
  implemented. [F4 → Power](m8-supply.md#power-history-and-forecast) shows
  body history and circuit deficits by priority. `SupplyPowerForecastTests`
  compares two full lunar nights and a line upgrade with live dispatch.
- [M8.C3.4 · SOM reserve control](https://github.com/Xenotriver/SpaceProgramManager/issues/63)
  implemented. [District permissions](m8-supply.md#som-power-reserves)
  protect emergency power through staged load shedding and a separate restart threshold.
- [M8.C3.5 · Power network map](https://github.com/Xenotriver/SpaceProgramManager/issues/64)
  implemented. [F4 → Power](m8-supply.md#power-network-map) shows current
  dispatch, overloads, affected installations, remote commands and history.
- [M8.C4.1 · Geology and resource surveys](https://github.com/Xenotriver/SpaceProgramManager/issues/65)
  implemented. The [regional map](m8-supply.md#regional-survey-map)
  compares uncertainty before founding and preserves mined deposits across surveys.
- [M8.C4.2 · Martian atmospheric collection](https://github.com/Xenotriver/SpaceProgramManager/issues/66)
  implemented. [Collected CO₂](m8-supply.md#atmospheric-co₂-on-mars)
  enters gas storage and surface freight. `SupplyAtmosphereTests` follows a
  delivery through methane production and checks lunar exclusion.
- [M8.C4.3 · Specialist plants](https://github.com/Xenotriver/SpaceProgramManager/issues/67)
  implemented with research gates, mass balances and continued v10 batches.
- [M8.C4.4 · SOM industry planning](https://github.com/Xenotriver/SpaceProgramManager/issues/68)
  implemented with rolling reservations, source selection and deadlines.
- [M8.C4.5 · Industry centre](https://github.com/Xenotriver/SpaceProgramManager/issues/69)
  implemented with [standard costs, coverage and batch controls](m8-supply.md#industry-and-production-planning).
  `SupplyIndustryTests` checks production, failure recovery, deadlines and accounting.

### Modular buildings and construction controls

The six C4 installations now have three equipment layouts each, with four
construction stages plus the completed model and four LODs per state.
The [model check](development.md#regenerating-building-models) requires the
same coverage for new buildings. Region, Colony and Site share a build
catalogue with nine functional tabs. Layouts persist in installation state.

### Agency space freight

[M8.C2 #70–74](m8-supply.md#agency-space-freight) implemented. Local launcher
assembly, pad work, six ephemeris routes, orbital holds, emergency losses,
diversion, staffed flight programs and the strategic map share the agency
clock. Contracted first landings and guided lunar missions remain available.

### M8 integration order

C0 (#49–54), C1 (#55–59), C2 (#70–74), C3 (#60–64) and C4 (#65–69) are implemented.
Track dependencies by package to keep the current supply
loop playable during development.

| Package | Next dependency |
|---|---|
| Integration #75–79 | Continue save checks as each transport stage lands. Repeat fleet and district benchmarks after automation, then run campaign balance and crisis scenarios before UI acceptance. |

[Save integrity #75](https://github.com/Xenotriver/SpaceProgramManager/issues/75)
has a continuous versus reloaded comparison for simultaneous terminal unloading,
production and salvage. Surface checks cover empty approaches, loaded trips,
a blocked river transfer and a relief vehicle in transit. Cargo checks cover reservations, missed windows, orbit, diverted arrivals
and emergency receipts. A combined end-to-end campaign remains for integration. [Scale #76](https://github.com/Xenotriver/SpaceProgramManager/issues/76)
has a local battery fast path and [industrial measurements](development.md#m8-supply-checks).
Fleet, multi-district and rendered iGPU coverage remain open.

The standalone [Model Lab](development.md#model-lab) compares four construction
stages and the finished structure at four detail levels across 63 bundled
models. The external kit also supports individual parts, a three-building colony
and assembled low and high bridges. [Region construction](m8-supply.md#region-construction)
displays progress in Region, isometric Colony, Area and Site. Each local
installation uses its own progress, including when paused or reloaded.
Below the LOD cutoff the maps keep their 2D status pins. Earth settlement sites
share the 3D depth buffer with installations in all three maps. Adjacent modules share
power and production storage after completion.

[Free construction](development.md#free-construction) is available for
testing layouts in temporary sessions with `--free-build`.

The [performance monitor](development.md#performance-monitor) is available
in the game and Model Lab with Shift+P.

## M7 status snapshot

Anchor: **2026-12-06**. M5 and Earth are complete; M6 C0–C3 shipped the transient hardware test stand and C4b adds ready-made 1940s presets, engine factories and save v5. Tooling adds per-factory learning; the benchmark/vehicle slice calibrates four sourced variants and introduces single-stage vertical rocket tests with save v6. D61–D62 reconcile TEST odds, edited burn summaries and the atmosphere model, and add graded benchmark penalties with uncertainty. The first production contract delivers two XLR11 engines through Missions.

| Area | State | Evidence |
|---|---|---|
| Moon data pipeline | **Done** | `data/moon`: 41,162 regions, 14,117,882 fine hexes, 343 hexes/region, 10 biomes, `fine.bin` 54.6 MB; bake fingerprint unchanged |
| Mars data pipeline | **Done (M4)** | `data/mars`: 41,162 regions, 7 biomes, MOLA elevation, USGS geology and Robbins & Hynek craters; `generatedUtc=2026-11-18T19:35:34+00:00` |
| Earth data pipeline | **Done (D46 and M6.5 biome extension)** | `data/earth` has 41,162 regions and 15 land/water biomes including deserts and dry salt flats. Synthetic tile bytes remain unchanged. |
| Sim core | **Done** | H3, biomes, water placement, movement, terrain-aware routing, world loader, site scoring, per-body building catalogues, local grid, sites, campaign, save store, slot catalogue; coastal centre scoring fixed in D47 |
| Godot runtime | **Done** | Seam-free globe from real H3 boundaries and map-correct east/west orientation (D47/D48), region/colony inspectors, direct fine-hex site entry, shared isometric yaw, body selection, system map, save/load, CLI automation |
| Campaign shell | **Done (M2, extended in M4)** | Main menu, multi-slot saves, Continue, manual save, toasts, pause, search, settings, per-body last slots |
| Simulation loop | **Done (M1)** | `Sim/Time` clock + seeded RNG, construction lifecycle, economy, power/life support, tech enforcement, live controls |
| Site view (per-hex grid) | **Done (M3)** | 37-cell radius-3 disk; multiple installations per fine hex; save v4 with v1–v3 migration chain |
| M5 save contract | **Done (M5 C0)** | `campaign.json` v4 carries contracts, bounded events and rover fleet; region shards carry typed failure/repair; D35–D37 |
| Tech tree | **Done (M5 C1)** | Static `TechCatalogue`, science-point purchases, prerequisite gating, `T`/`--tech` screen; D38 |
| Rover logistics | **Done (M5 C2, extended for Earth)** | Garage/rover and port/barge purchases, terrain-aware cross-region routing, area view, fleet screen and dedicated `V` Move screen; `A`/`R`/`V` keys; D39/D55 |
| Area-first navigation | **Done** | Globe click/`--region` opens the 19-tile area; LMB opens the true region view, RMB recentres, RMB drag pans, `Enter` drills in; `G` toggles flat/isometric area; five overlays area-wide; shared isometric yaw; D40/D54 |
| Missions and events | **Done (M5 C3)** | Static contract/event catalogues, partial-delivery payouts, deadline settlement, seeded events, `C`/`--missions` screen; D41 |
| Failures and repairs | **Done (M5 C4)** | Static failure causes, severity-scaled bills, timed repairs, hazard/event damage, `X`/`--maintenance` screen; D42 |
| Multi-body | **Done (M4, extended for Earth)** | Moon + Mars + Earth, `--body`, system-map travel, body-keyed saves, cross-body refusal, fresh-slot creation; Earth is the launch default |
| Surface imagery | **Done (M4.5, extended for Earth/D46)** | Real Moon/Mars/Earth colour sidecars in globe/region/colony; Earth uses Blue Marble, CI uses a synthetic fixture; `Tab` or `--overlay=biome` falls back; no manifest/save change |
| Water presentation | **Done (Earth)** | Presentation-only `fluid.bin` sidecar, flat water fills, river strokes and water hover text; biome byte stays authoritative |
| CI and performance gate | **Passed locally, hosted run pending** | [M6.5 #5](#surface-integration-results) verified the synthetic data path, build, tests and 56 headless Godot smokes with a 20 ms p95 gate. |
| M5 verification | **Done (M5 C5)** | Clean build, 190/190 C# tests, 5/5 pipeline tests, 25/25 smokes PASS (worst p95 7.14 ms), `git diff --check` clean; D43. Earth verification after D48: 212/212 C#, 22/22 pipeline, 32/32 smokes (worst p95 7.14 ms) |
| Navigation verification | **Done (D54/D55)** | 19-tile flat window measured at p95 6.67 ms, isometric at p95 6.94 ms; shared-yaw, LMB/RMB, site-entry and Move-screen smokes added to CI; 212/212 C#, 22/22 pipeline, 39/39 smokes (worst p95 7.14 ms) |
| Hardware verification | **Done (M6 C0–C4b, plus D61–D62 audit)** | Presets and clusters, bounded TEST odds and graded warnings, curve and flow checks, production/save migration, and a two-launch factory resume smoke |
| Hardware designer | **Done (M6 C0–C3)** | Deterministic liquid/SRM evaluator, Earth-standard test atmosphere, clipped cutaway, exact `#` entry, seeded TEST and thrust-curve editing |
| Engine factories | **Done (M6 C4b, D60)** | Preset browser, powered FIFO production and campaign inventory; save v5 migrates v1–v4 |
| Rocket tests | **First M6 vertical slice** | Finished engines assemble into one-stage test rockets; pad-launched vertical flight records apogee in v6 metadata, with v1–v5 migration |

**M7.C15 merged and verified locally (#40).** [Earth hydrology](hydrology.md)
adds optional classified channels, bank-aware sites and travel, amphibians,
bridges, ports and intakes for new agencies. v7/v8 campaigns retain legacy
terrain. The real and synthetic headless district checks passed at 19–127
regions. Local GPU checks confirmed major rivers stay visible from globe to
LOD on imagery and coarse biomes. Fine biomes show channel geometry.

**M7.C13 complete (#20, vertical tests).** The M6 factory and flight path
now supports versioned custom engines, material bills, the First Kilometre
contract and a separate history with a best-apogee record. Orbital and
lunar missions retain their existing launcher and contract systems.

**M7.C10 implemented (#17).** Both Area projections support whole SOMs,
local offices and visible isolation. Geographic exploration stays available.
[Measurements](planetary-navigation.md#administrative-area-checks-m7c10)
cover 19, 37, 61 and 127 regions. Large initial loads remain synchronous.

**M7.C9 complete (#16).** Isolated offices retain claims and local service
at half capacity. A temporary delegate can restore policy contact and capacity
for an existing office until permanent coverage returns. See
[local autonomy](architecture.md#local-autonomy-and-delegates).

**M7.C8 complete (#15).** Districts can service, improve and rebuild existing
installations and replenish supplies. Manual and automatic actions share
costs. The inspector reports pending and blocked jobs and the last charge.

**M7.C12 complete (#19).** The editor and evaluator share [input bounds](architecture.md#hardware-designer-input-audit-m7c12).
Manual chamber counts, a logarithmic mass control and fitted previews
support designs across the existing catalogue and simulation range.

**M7.C11 complete (#18).** Engine orders use current experience when work
starts. Cancellation refunds unused reservations. Changeovers retain half
of experience, rounded down. Background production follows the same rules.
**M7.C7 complete (#14).** SOM districts share a calendar-month spending
limit and technical and environmental repair permissions. Site controls
change recurring limits, grant one-time supplements and decline requests.
The save retains spending history and pending requests.

**M7.C6 complete (#13).** Weighted workload and coordination costs now
delay automatic responses without limiting claims. Site inspectors show
capacity and delay. See [balance settings](architecture.md#administrative-workload-and-spending).

**M7.C5 complete (#12).** Active headquarters and connected local offices
extend H3 coverage across regions. First claims and manual transfers persist
per body. [Simulation queries](architecture.md#administrative-coverage-and-jurisdiction)
expose district regions and direct responsibility. Rendering is separate.

**M7.C4 complete (#11).** Specialists retain experience and pay across
same-role transfers. Shared payroll, duty hours, competence, management
efficiency and administrative capacity run in observed and background
regions. Site controls support hiring, dismissal and transfer.

**M7.C3 complete (#10).** Site controls upgrade large and small habitats
into SOM Headquarters and Local Administration, retain 70% housing and
fill vacancies. See M7.C5 for cross-region links.

**M7.C2 complete (#9).** Body-specific dust, solar storms and nearby impacts
affect regional power, surface links, vehicle arrivals and physical condition.
Research mitigates losses without changing occurrence. Background regions
share the [environmental model](architecture.md#environmental-events).

**M7.C1 complete (#8).** The region HUD identifies damaged generators and
`X` distinguishes physical damage from reversible operating problems. Minor
damage reduces production across observed and background regions. Earth has
no spontaneous faults. Off-world research cuts technical risk by up to 80%.
See [infrastructure reliability](architecture.md#infrastructure-reliability).
Test tooling: `I` / Pause → Test resources provides a paged, explicit sandbox
override of every defined stockpile material plus credits/science; edits are
validated and saved to the active campaign, without changing the save schema.

### What "done" means today

The player can: start or continue a named campaign from the main menu, keep
several isolated save slots, save manually, rotate the active body's globe, search
an H3 index, open a two-ring area window around a region by default, LMB the
window to drill into the true region view or RMB to recentre it, inspect hexes
across five overlays, click a buildable fine hex to enter its site directly,
buy rovers from a finished garage (or a barge from a finished port on Earth),
choose a ready unit in the `V` Move screen and click a destination region to
dispatch it, watch units cross regions in the area view, switch that view between
a flat map and an isometric 19-tile diorama with the same five overlays as a
region and a yaw shared with colony view, press `Enter` to open a fine hex as a
site, place several installations on its 37-cell local grid, buy tech
upgrades in the `T` tree, accept contracts and answer events in the `C` missions
screen, pay for repairs in the `X` maintenance screen, design a pressure-fed or
turbopump liquid engine or a solid motor in the `H` test-stand designer (with
live thrust/Isp/burn-time results, an animated instability cutaway, a transient
thrust-vs-time curve editor and a seeded TEST run), and have all of it persist
across launches against a fingerprinted bake. The player can start on Moon, Mars
or Earth directly with `--body` or travel between them with the `M` Solar System
Map. Earth also has water-restricted placement, an immediately available
offshore launch pad, flat water surfaces and river strokes.

With a valid imagery sidecar the player sees real Moon, Mars or Earth colour by
default in the globe, region and colony views; CI uses the deterministic
synthetic fixtures. `Tab` (or `--overlay=biome`) switches to the analytical biome
map. Missing or corrupt imagery only produces a warning. A valid Earth fluid
sidecar adds river strokes over the authoritative water biomes; bad sidecars
never change placement, routing or saves. The globe is oriented west/left and
east/right after D47, and its cells share real H3 boundaries with no seams after
D48.

The player can also pass time with pause/1×/2×/4×, watch installations finish
construction, earn/spend credits and stockpile resources, see power or life-support
shortfalls called out in the HUD, and find occupied hexes as aggregate markers in
every region and colony overlay.

The player cannot: rename a campaign, build historical Earth scenarios, or
design hardware (M6). Local Earth play uses the pinned real bake from D46; CI
keeps the synthetic fixture. Seamless H3 LOD was folded into the globe by D53
and extended with sampled geography in M6.5 #6.

### Naming (locked)

- **Colony view** — the region-scale isometric management view that exists today
  (`ManagementView`, `--view=management`, `G` from the region view). It shows all
  343 hexes of one region as prisms. `M` is now the Solar System Map.
- **Site view** — the per-hex local build grid from plan §2.6, shipped in **M3**
  (`SiteView`, `--view=site`, `Enter` from region/colony). It is a different scale,
  not a rename, and is the only place where installations are placed.

## Milestones

Order: **M2 → M1 → M3 → M4 → M5 → Earth → M6**. M2 was chosen ahead of M1 deliberately:
the shell is cheap and makes every later demo presentable, while the clock is the
expensive part and needs the design attention M1 deserves.

### M2 — Campaign shell (done)

**Outcome:** the game has a front end and a save-slot model instead of booting
straight into the last region.

**Status:** shipped 2026-11-16 · **103 tests passing** · decisions D15–D16.

Implemented:

- `ShellOverlay` draws the main menu, slot list, settings, pause, delete
  confirmation, region search and toast log with the existing immediate-mode HUD.
- `CampaignSlotStore` (Sim) lists slots, heals `slot.json`, creates/deletes slot
  directories and orders by last played. `CampaignStore` reads headers and
  summaries without opening a campaign.
- `GameSettings` (`user://settings.json`) stores the save root, last slot, relief
  default and FPS flag outside any campaign.
- `CampaignService` is slot-aware, saves with `F5`, reports failures as toasts and
  tracks the building total in O(1).
- `MoonGlobe` draws visited/active markers; `/` opens H3 search and `Home` focuses
  the active region.
- Continue restores mode, region, globe/colony camera and overlay.

Scope (as planned):

1. **Main menu overlay** — New campaign · Continue · Load slot · Settings · Quit.
   Drawn with the existing immediate-mode HUD style; no scene restructure required.
2. **Save-slot service** over `CampaignStore` — enumerate/create/delete slots under
   `user://saves/`, slot summary (name, created, updated, building count, visited
   regions), last-played ordering. M2 itself kept `campaign.json` **v1-compatible**;
   slot summary is a sibling file or optional additive fields, never a breaking
   change. (M1 later introduced v2 with a tested v1 migration.)
3. **Manual save + visible feedback** — `F5` saves; save/load failures become
   on-screen notifications instead of `GD.PushWarning` only.
4. **Notifications/toasts** — small log for save, load, quarantine, placement errors.
5. **Region search and markers** — jump to an H3 index, "go to active region", and
   visited/active markers drawn on the globe.
6. **Settings panel** — save root, default relief exaggeration, keybind reference.
7. **Pause overlay + time controls, scaffolded** — M2 shipped visible but
   disabled buttons; M1 wired them to the live clock.

**Acceptance criteria** — all verified on 2026-11-16:

- [x] New campaign → place a building → quit → **Continue** restores mode, region,
  camera and buildings.
- [x] Two slots stay fully isolated; deleting a slot removes its directory and is
  reflected in the list.
- [x] A corrupt/incompatible slot is shown as such and is never overwritten.
- [x] `--save`, `--fresh`, `--nosave`, `--shot` automation still behave exactly as today.
- [x] No change to the v1 save schema that breaks an existing `campaign.json`
  (legacy `slot1` with 17 buildings loads and gains a `slot.json`).

### M1 — Simulation loop (done)

**Outcome:** time passes and buildings actually get built and run.

**Status:** shipped 2026-11-17 (updated after M3) · **132 tests passing** ·
resolves open questions 4 and 7.

Implemented:

1. **`Sim/Time`** — `SimulationClock` (game hours, 0.25 h fixed step) and
   `DeterministicRandom` (SplitMix64 with an explicit persisted state).
2. **`CampaignState.Tick(hours)`** — engine-free, fixed-step construction,
   production, maintenance and status transitions. Only regions installed in
   memory are ticked; that keeps the globe cheap and is a documented M1 limitation.
3. **Construction lifecycle** — `Planned → UnderConstruction → Operational` from
   `BuildTimeHours` and `ConstructionStartTime`; zero build time is immediately
   operational; `Paused` freezes construction and production.
4. **Economy** — all-or-nothing `Cost` charge at placement (credits + stockpile),
   per-hour maintenance and throughput, aggregated `RegionEconomy` for the HUD.
5. **Power and life support** — `PowerKw < 0` generates; consumers are idled in a
   deterministic category/Id order when supply, stockpile inputs or maintenance
   are short, with a human-readable `StatusReason`.
6. **Tech unlocks** — `RequiredTech` is enforced in `CampaignState.Preview` and
   `TryPlace`, not only `BuildingRegistry.GetAvailableAtSite`; `UnlockTech` and
   `Meta.UnlockedTechs` provide the minimal research state.
7. **Save v2 + migration** — `GameTimeHours`, `SciencePoints`, `RngSeed`,
   `RngState`, `UnlockedTechs`, per-building `Paused` and `StatusReason`; a tested
   v1 → v2 migration grants starting credits, stockpile and a stable RNG seed.
   M3 superseded the shard layout with v3 while keeping this chain;
   unknown/incompatible saves are still refused, never overwritten.
8. **Live time controls** — pause/1×/2×/4× in the pause overlay, `Space` to toggle
   pause, HUD day/hour and economy line, 5-second autosave, `--time` and
   `--advance` automation hooks.
9. **Pentagon neighbour test** — 5 distinct neighbours on a pentagon cell.
10. **Occupied-region markers** — green rings on the globe and status-coloured
    pins with counts in biome, terrain, score and sites overlays of both the
    region and colony views (aggregate markers after M3).

**Acceptance criteria** — verified on 2026-11-17:

- [x] A habitat plus a solar array reach `Operational` after their build times.
- [x] A region with negative power marks consumers `Idle` and the HUD says why.
- [x] Credits decrease by exactly the building cost; an unaffordable placement is refused.
- [x] Save → reload preserves time, progress, status and treasury.
- [x] Deterministic tick tests: same seed + same tick count = same state.
- [x] A v1 fixture loads and migrates under v2.
- [x] Occupied regions stay findable in every globe/region/colony overlay.

### M3 — Site view (done, plan §2.6)

**Outcome:** selecting a fine hex opens a local build grid inside that hex, and a
hex can hold several installations.

**Status:** shipped 2026-11-17 · **132 tests passing** · decisions D20–D22 ·
resolves open questions 3, 6 and 10.

Implemented:

1. **`LocalGrid` and `SiteState` (Sim)** — a radius-3 axial disk of 37 cells,
   local footprints from `FootprintRadius`, and per-site occupancy independent of
   other fine hexes.
2. **Site-scoped campaign API** — `Preview` / `TryPlace` / `TryRemove` /
   `TryGetAt` take a parent hex plus a local cell; `SiteView` clears one site by
   repeated `TryRemove`. Cost, tech and status semantics from M1 are unchanged.
3. **Save v3** — region shards store `sites` → `installations` with `localCenter`.
   v1/v2 shards convert to one site per legacy centre hex at local `(0,0)`;
   footprints stay derived and v1/v2 files are not overwritten on load.
4. **`SiteView`** — a 37-cell isometric grid reusing `IsoProjection`, hover
   ghost, click-to-place, local-cell removal, `C` site clear, `,`/`.` building
   cycling, and `Enter`/`Esc` navigation from region or colony view.
5. **Inspector views** — `RegionView` and `ManagementView` no longer place or
   remove; they draw one aggregate marker per occupied fine hex with count and
   status. All mutations go through `SiteView` → `CampaignState`.
6. **CLI** — `--view=site --hex=N --active=<defId> --place=q,r`, with repeatable
   `--place`; `--place` outside site view is refused with a warning.

> **Art direction (noted 2026-11-16, still open).** Buildings are **3D models**
> in a **fixed 2.5D isometric view**; the camera does not freely orbit. M3 kept
> procedural prisms and did not integrate assets. Questions 11–12 remain open.

**Acceptance criteria** — verified 2026-11-17:

- [x] Two `air_reclaimer` installations on one hex's grid are saved and restored
  at local `(0,0)` and `(1,0)` with progress/status preserved.
- [x] A v2 shard converts to v3 without losing credits, time, statuses or idle
  reasons; v1 → v2 → v3 stays covered by tests.
- [x] Region and colony views show one aggregate marker per occupied fine hex.
- [x] `--view=site` smoke places installations, advances 24 h, reloads and keeps
  both installations; build + tests are clean.

> §2.5 ("multiple installations per hex") is now reconciled with the no-overlap
> rule: footprints only have to be disjoint **inside one site grid**.

### M4 — Multi-body (done)

**Outcome:** a second body (Mars) bakes and plays alongside the unchanged Moon
bake.

**Status:** shipped 2026-11-18 · **148 tests passing** · decisions D23–D29.
Checkpoints: pipeline `451cc6c`, catalogues `4be9469`, shell `3fc052c` +
`0c3f1b0`, two Mars fixes `300dafc` + `76b94aa`, save isolation `eb17f2f`, frame
gate `ec6bffa`, CI `15e96df`.

Implemented:

1. **Pipeline** — `pipeline/spm/bodies.py` registers Moon and Mars; `bake_mars.py`
   uses MOLA MEGDR 16 ppd, the USGS 15M geologic map and the Robbins & Hynek 2012
   crater catalogue. Mars keeps fine=6 / region=3 (41,162 regions, 7 biomes);
   `--synthetic` generates the full tile layout without downloads for CI. The
   Moon manifest SHA-256 remains
   `12893B7A74D6709B565519F98113E6D3F676A25E253DAEF9DF146B6224B2471A`.
2. **Per-body buildings** — `BuildingCatalogue` clones the 17 canonical Moon
   definitions for Mars with translated biome restrictions; building IDs stay
   stable across bodies, so no save migration is needed.
3. **Body selection and travel** — `--body=<key>`, per-body last-slot settings,
   `KnownBodies`, `SwitchBody()` and the `M` Solar System Map. Moon and Mars are
   READY; unmapped bodies are dim and refuse travel. `G` enters the colony view
   from the region view.
4. **Save safety** — no schema change: `bodyKey` is part of the bake fingerprint.
   Cross-body slots are listed `Incompatible`, refused before any file is
   written, and never overwritten. Fresh Mars slots autosave cleanly; empty H3
   hexes inherit MOLA elevation instead of reading 0 m.
5. **Gate and CI** — `--frame-budget=<ms>` / `--frames=<n>` measure p95 frame time
   against a measured 20.00 ms limit. `.github/workflows/ci.yml` builds/tests,
   bakes synthetic Moon + Mars fixtures, and runs five headless Godot smokes with
   the pinned 4.7.2 mono archive. No `data/` is committed.

**Acceptance criteria** — verified on 2026-11-18:

- [x] `data/moon` and `data/mars` both load; each campaign stores `bodyKey`.
- [x] A Moon save is `Incompatible` under the Mars fingerprint and stays byte-for-byte
  untouched after a refused load; no `regions/` directory is created.
- [x] `--body=mars` creates a fresh slot, and map travel keeps per-body last slots
  separate; the old Mars test save is intentionally incompatible (D27).
- [x] Moon globe p95 was `16.82 / 16.67 / 16.67 ms`; the 20 ms gate passes and a
  1 ms limit fails with exit 1. Build clean, 0 warnings; 148/148 tests.
- [x] CI workflow YAML, embedded shell blocks and the exact five-run smoke script
  were verified locally with synthetic fixtures.

### M4.5 — True-color surface overlay (done)

**Outcome:** globe, region and colony views can show real public-domain surface
imagery instead of schematic biome colours. Biome colours stay available as an
analytical overlay.

**Status:** shipped 2026-11-18 · **148 C# tests + 5 pipeline tests passing** ·
decisions D30–D32. This is a presentation-only cross-cutting milestone after M4 C7.

Implemented:

1. **P0 sources** — NASA SVS CGI Moon Kit 2019 LROC WAC colour
   (`lroc_color_poles_2k.tif`, SHA-256 `13B79742…2C4A`) and USGS Viking MDIM 2.1
   colorized Mars mosaic (`mars_viking_mdim21_clrmosaic_1km.jpg`, SHA-256
   `FDFCD335…ECB2`). Both are north-up −180..180 mosaics; the pipeline applies
   `np.roll(-width // 2)` and no vertical flip.
2. **P1 sidecar bake** — `pipeline/spm/imagery.py` and `pipeline/bake_imagery.py`
   validate the existing manifest/tile index, sample at 16 ppd, average RGB per
   fine hex and write `color.bin` + `imagery.json` without touching `manifest.json`
   or `fine.bin`. `--synthetic` generates deterministic CI fixtures.
3. **P2/P3 runtime** — `Game/Scripts/SurfaceImagery.cs` validates provenance,
   resolutions, hex count, byte length and SHA-256, then precomputes per-region
   means. `RegionView` and `ManagementView` gain per-hex imagery fills and overlay
   mode `4`; `MoonGlobe` swaps one `MultiMesh` instance-colour buffer, never
   rebuilding geometry. `Tab` toggles globe imagery/biome; `1`–`5` and `Tab` work
   in the 2D views; `--overlay=color` (aliases `colour`/`imagery`/`surface`) works
   in all three views.
4. **P4 coverage** — CI bakes synthetic imagery sidecars, runs the 5 Python
   imagery tests, and runs 11 headless Godot frame-gate smokes covering colour and
   biome fallback on all three views for both bodies. `--shot` remains outside CI.

**Acceptance criteria** — verified on 2026-11-18:

- [x] Real Moon and Mars sidecars load; globe, region and colony views show body
  colour, with per-region means used on the globe.
- [x] `--overlay=biome` restores the analytical view; without a sidecar the
  previous per-view defaults remain (biome for globe/region, terrain for colony).
- [x] Missing, short and corrupted sidecars warn and fall back without blocking
  load; save schema, `bodyKey`, `BakeFingerprint` and the manifest are unchanged.
- [x] Eight local Godot smokes plus the expanded CI matrix pass at `--frame-budget=20`;
  Moon manifest SHA-256 and Mars `generatedUtc` remain unchanged.
- [x] Build clean with 0 warnings; 148/148 C# tests and 5/5 Python imagery tests.

### M5 — Content

**Outcome:** a first playable mission loop.

Scope: tech tree UI, contracts/missions, events, science points, rover logistics
between regions, rover fleet state, failure/repair.

- [x] **C0 — save/design gate (complete 2026-11-19).** Bumped `campaign.json` and
  region shards to v4 while keeping v1–v3 readable and the bake fingerprint gate
  intact. v4 adds contract progress, bounded events, a campaign-wide rover fleet
  and typed per-installation failure/repair; `slot.json` stays version 1 and
  rebuildable. Added D35–D37, including the 8 km/h rover default. Clean build,
  153/153 C# tests, no push.
- [x] **C1 — tech tree UI (complete 2026-11-19).** Added a static `TechCatalogue`
  covering all seven existing `RequiredTech` ids, with costs, prerequisites and
  unlock descriptions. `CampaignState.TryPurchaseTech` spends science points
  immediately and refuses unknown, duplicate, locked or unaffordable techs. The
  `T` screen (also in the pause menu and `--tech`) shows live state and saves on
  success. No save schema change; D38 records the design. Clean build, 160/160
  C# tests, no push.
- [x] **C2 — rover logistics + fleet state (complete 2026-11-19).** Resolved the
  open AreaView choice by building it now and rejected starting rovers: rovers
  come only from a finished `rover_garage`. `RegionalRoutePlanner` does coarse H3
  region A* plus local cheapest-time legs, reusing `MovementModel` and
  `RoutePlanner`. `CampaignState` buys, dispatches and completes rover travel;
  `AreaView` draws neighbours, borders, tracks and markers, and the `R` fleet
  screen buys/dispatches with live garage status. Cargo stays persisted/displayed
  only. No save-schema, fingerprint or tile-format change; D39 records the design.
  Clean build, 167/167 C# tests, no push.
  - **Area-first navigation (2026-11-19, confirmed 2026-11-20).** Globe clicks
    and `--region` open `AreaView`; a region click now recentres the area on that
    region, and `Enter` drills into the centred region's single-region view. `G`
    toggles the flat tangent-plane map against a seven-region isometric diorama;
    `1`–`5`/`Tab` apply biome, terrain, site-score, buildings and colour overlays
    with area-wide normalisation, and `--slope` still selects terrain. `Q`/`E`
    orbit and `[`/`]` adjust relief; `--projection`, `--rot` and `--relief` expose
    the same paths to automation. Explicit view flags still win. Visual review
    confirmed the diorama, so D40 is no longer experimental; no save contract
    changed. The centred region's yellow outline is gone and the hover outline is
    a subtle shade rather than a highlight.
- [x] **C3 — contracts, missions, events and science rewards.**
  - `ContractCatalogue` and `EventCatalogue` hold all static content: three
    contracts with stockpile targets, credit/science rewards and completion
    bonuses, plus three seeded events with two choices each. `CampaignState`
    accepts, delivers against, and settles contracts; partial delivery pays
    proportionally, a missed deadline closes the contract once, and a full
    delivery adds the completion bonus. Events roll from the persisted RNG after
    hour 24 with a 72-hour cooldown, pin an optional visited region, and append a
    bounded 50-entry log. `C` or `--missions` opens a shell screen for all of it.
    No save-schema, fingerprint or tile-format change; v4 already carried the
    fields (D41). Clean build, 179/179 C# tests, no push.
- [x] **C4 — failure/repair loop.**
  - `FailureCatalogue` defines four causes with severity ranges, repair hours and
    severity-scaled credit/material bills. `CampaignState.TryDamageBuilding`
    records typed failures on operational installations; severity ≥ 0.85 sets
    `Destroyed`, otherwise `Damaged`. `TryStartRepair` pays the bill and marks the
    start hour; `Tick` completes the repair after the derived duration, restores
    health and status and keeps the typed record with a completion hour. A low
    per-hour hazard rolls from the campaign RNG for active installations, and
    event choices can pin a failure to a region. `X` or `--maintenance` opens the
    repair screen. No save-schema, fingerprint or tile-format change; v4 already
    carried the typed record (D42). Clean build, 190/190 C# tests, no push.
- [x] **C5 — docs, CI and full verification.**
  - Audited and synchronised the docs: corrected the test inventory to include
    `MissionTests`, `RoverTests` and `FailureTests` (190 cases total), added
    `--missions`/`--maintenance` and the `C`/`X` keys to the automation notes,
    described static M5 catalogues versus persisted v4 state in the architecture
    doc, and removed the stale "cannot pick a tech in the UI" claim.
  - CI now runs 25 frame-gate smokes (Moon/Mars `--maintenance` joined the C3
    missions smokes); `docs/development.md` records the complete local gate.
  - Verified: clean build (0 warnings/errors), 190/190 C# tests, 5/5 pipeline
    tests, 25/25 headless smokes PASS (worst p95 7.14 ms vs the 20 ms limit),
    `git diff --check` clean, no push. M5 is complete; D43 records the gate.

### Earth — third playable body (complete)

- [x] Bake Earth with 13 land/water biomes, bathymetric elevations, no craters and
  water-aware manifest export. Only deterministic synthetic imagery/fluid fixtures
  ship; real Earth source URLs and checksums are still unverified, so real bakes
  fail closed (D44).
- [x] Add authoritative water rules to `Sim`: `WaterKind`, per-building
  `buildOnWater` (forbidden by default), water-aware `ScoreSite`/`FindBestSites`
  and `CampaignState.Preview`, without changing TileFormat v1 or the save schema.
- [x] Add terrain-aware movement, a water rover named “barge”, an immediately
  available offshore pad and a Barge Port alongside the Rover Garage. Earth uses
  the shared building catalogue with translated biomes and baseline starting tech.
- [x] Make Earth the launch default when its bake exists; Moon and Mars remain
  selectable. Body-aware panel titles, HUD hover text and fleet capacity reflect
  ports and waterborne units.
- [x] Add a presentation-only fluid sidecar and flat water rendering in the
  region, area and colony views; the globe uses region-mean colours and the site
  grid is unchanged. Bad sidecars warn and fall back.
- [x] Replace the ellipse fixture with a deterministic warped fBm field sampled
  per fine hex, add mid-sized islands and smooth coasts/elevation, and cap
  renderer relief exaggeration for flat Earth terrain without touching H3
  resolutions, TileFormat v1 or the save schema (D45).
- [x] CI bakes synthetic Earth tiles, imagery and fluid sidecars, runs all
  `test_*.py` pipeline tests and seven Earth frame-gate smokes. Verified after
  D45: clean build, 209/209 C# tests, 17/17 pipeline tests, 32/32 headless
  smokes (worst p95 7.14 ms).

**Next:** the seamless H3 LOD presentation layer is authorised for `main` behind
Settings → Visual LOD preview (D52, view topology replaced by D53; brief in
`C:\Users\xenot\.opencode\plan\experiment_seamless_h3_lod.md`). Stages A–C, the
D50 five-tier refinement, the D51 seam underlay, the D52 default-off setting and
the D53 globe integration are implemented and measured in
`experiment/seamless-h3-lod`: automatic Res 3/4/5/6/7 selection with hysteresis,
a tier-dependent parent window, queued builds, a coarse-under/fine-over fade,
one coalesced H3-boundary underlay, focus rebasing, and a high-zoom globe overlay
with region clicks and a camera hand back that never writes a save mode. D49–D51
keep the REVISE verdict for fidelity; D52 overrides it only for the opt-in
presentation port and D53 folds that presentation into `Mode.Globe`. Fine tiers
remain decorative density, not sampled geography, and VRAM is still unmeasured;
see [`lod-experiment.md`](lod-experiment.md).

D54/D55 then completed the M5 navigation polish: the area window grew to centre
plus two rings (19 regions / up to 6,517 fine hexes) in both flat and isometric
presentations; LMB now opens the true region view, RMB recentres while RMB drag
still pans, RegionView LMB enters a buildable fine hex directly, a dedicated
Move screen arms a rover/barge before clicking a destination, and Q/E rotate one
persistent yaw shared by isometric area and colony views. No save schema, bake
fingerprint, tile format or LOD behaviour changed. D56–D59 then shipped the
M6 hardware slices; city flags remain a separate presentation-only sidecar
follow-up.

### M6 — Hardware designer and mission operations (accepted)

The detailed remaining acceptance checklist is in
[`m6-m65-plan.md`](m6-m65-plan.md).

**Implementation update (2026-12-06):** the 1946 founding scenario is selectable
and the HUD shows UTC game time. Godot now loads one v7 agency slot with a shared
clock, economy and contracts, with separate physical inventory and v6 region
shards per baked body. Old root slots remain archived. Mission Control exposes
local tank/payload production, staged launcher assembly, payload integration,
orbital preflight, automatic launch and replay. A deterministic 3D ascent owns
stage separation and a saved result. A numerical DE440-based Earth–Moon transfer
prototype computes an encounter and capture estimate, but is not yet a playable
lunar flight.

**2026-12-07 flight update:** Mission Control can authorize a lunar flyby or
an orbit attempt from a current DE440 window. The agency records the ascent,
closest passage and outcome in v8 metadata; v7 roots migrate in memory while
v1–v6 stay archived. Transfer requires ideal delta-v remaining after the
simulated Earth ascent; lunar capture requires a payload motor with enough
capacity. Satellite payloads enter lunar orbit after successful capture.
Two later-1950s launcher templates demonstrate a reachable flyby and orbiter
path in tests. Landing and the rest of the mission loop remain open.
The templates follow the R-7/8K72 booster, core and upper-stage layout
documented in [NASA's Soviet launch vehicle history](https://www.nasa.gov/wp-content/uploads/static/history/SP-4408pt2.pdf#page=422).
The modeled RD-0105 upper engine is checked against a published
[49.4 kN / 316 s reference](https://www.aerovia.org/propulsion-systems/rd-0105);
the 385.6 kg orbiter mass follows [NASA's Lunar Orbiter 2 record](https://www.nasa.gov/mission/lunar-orbiter-2/).
These are gameplay-calibrated parts, not a reconstruction of a specific flown
8K72 vehicle. Capture remains an impulsive payload-motor check.

**2026-12-08 transfer update:** The ascent result now stores its terminal inertial
position and velocity. After ascent, the transfer solver coasts that achieved
state to the burn time, shoots the lunar trajectory from it, and compares the
required TLI impulse with the rocket's remaining ideal delta-v. A recommended
window leaves ascent time before the burn. The UI command route for lunar
authorization is present; an automated click-to-save regression and the rest
of the flight sequence remain open.

**2026-12-08 test shortcut:** The `I` sandbox menu can grant complete orbital,
lunar flyby and lunar orbiter vehicles with integrated payloads. These are
saved as ordinary launchers without consuming inventory or credits, then open
Flight Control with the new vehicle selected. Launch authorization still checks
for an operational pad. This is a testing aid, not production progression.

**2026-12-09 TLI fuel update:** Successful translunar injection now burns staged
rocket propellant with the vacuum rocket equation and saves the consumed mass,
stage and mass remaining after the impulse. Insufficient fuel prevents TLI;
prediction override cannot supply it. Earlier v8 flight records remain readable
without an invented burn. Powered lunar capture, descent and click-to-save UI
coverage remain open.

**2026-12-11 lunar insertion:** An orbiter spends onboard propellant to
circularize at the lunar approach. The flight records the resulting orbital
elements and distinguishes insufficient capture fuel from a planned flyby,
miss or impact. Lunar telemetry playback shows ascent, transfer and the
recorded outcome. Flight Control shows the estimated launcher and capture
margins, window risk score and reasons when authorization is unavailable.
The Godot authorization smoke checks the actual row click, the reloaded
outcome and the unchanged save after skipping replay. Waiting for departure
now processes normal campaign steps and pauses before launch if a decision,
installation failure or pad outage intervenes.

**M6 delivery:** Flight Control supports editable lunar transfer times and
destination orbits, then guides a payload to a selected Moon hex. The agreed
landing conditions include thrust, propellant and touchdown velocity. A landed
rover can be dispatched through the normal Moon fleet. Module ratings,
qualification tests and the production manager support larger vehicles.
Contract programs fund lunar reconnaissance, landing and relay deployment.
Local orbital launches, Earth recovery, multi-launch constellations and
operational coverage are available in the mission loop.

Playtesting controls now use keys 1–5 for pause and clock speed through 8×.
Tab cycles map overlays and toggles site footprints. Escape handles menus,
Backspace returns to the preceding world view, and Delete refunds the full
construction cost of the removed installation.

**Acceptance (2026-12-12).** The solution build, 335 C# tests and 22 Python
tests passed. The local Godot matrix exercises authorization and reload for
flyby, orbit, landing, no transfer and miss. It checks replay save equality,
dispatch and reload of the delivered rover, a departure blocked by a pending
decision, and factory resume and assembly. All measured scenarios passed the
20 ms p95 frame limit. The C# suite also verifies a lunar landing from produced
tanks and payload, contract progress, Earth capsule recovery, constellation
deployment across launches, and agency migrations. The local test procedure
and coverage boundaries are in [the M6 checklist](m6-m65-plan.md).

The local gate also clicks the Earth Flight Control orbital authorization and
the Hardware vertical launch button. The orbital fixture recorded a
187.48 km periapsis. The vertical fixture recorded a 111.70 km apogee with a
produced XLR11. Both results survived reload.

**M6 core progress:** `Sim/Mission` now has persistent satellite slots,
constellation phasing, finite service life and geometric surface visibility;
catalogued tanks and uncrewed payloads; local FIFO part production; staged
launcher assembly with later payload integration; and a deterministic 3D
point-mass orbital ascent with stage separation and saved flight records.
An embedded [DE440 Moon series](ephemeris.md) covers 1946–2200, and a window
search ranks launch and transfer-burn times using real lunar positions.
The orbital loop is wired into the runtime. Its flight screen accepts exact
periapsis, apoapsis and inclination edits for local targets. A launcher can integrate
one, two, three, four, six or eight satellites; successful insertion saves them at the selected
orbital phase separation. The player can mark a target region on Earth's globe
separately from the launch pad; this sets the deployed orbit's ascending-node
longitude. A new read-only orbital map for Earth, Moon and Mars draws baked
surface colours, satellite ground tracks and the selected horizon footprint.
The transfer preview is evaluated separately from the authorized flight. The
recorded mission can execute capture and powered descent with suitable hardware.
Its capture number is now the three-dimensional circularization impulse at the
closest sampled lunar approach, with minute-scale sampling inside 50,000 km;
the displayed orbit altitude follows that approach rather than an assumed
100 km orbit.
The player-triggered search runs off the Godot frame thread. A measured-perilune
correction now targets the requested approach altitude; a 100 km request is
covered by a 75–125 km regression test. The displayed miss is the error in
closest-approach altitude. Flight Control lets the player edit that approach
altitude from 10 to 60,000 km. This remains a preview, not orbit insertion.
The first optional orbital contract is accepted in Missions, selected in Flight
Control, and completes only when the recorded Earth periapsis reaches 200 km.

**Status: C0–C3 and C4b shipped (D56–D60).** `Sim/Hardware` holds
the engine-free parameter → outcome and transient test-run model:
pressure-fed and turbopump open-exhaust
liquids, plus GALCIT 53 / GALCIT 61-C / Ballistite solid motors with seven grain
curves. The evaluator converts UI units to SI, derives ambient pressure from
0–100 km ASL through `StandardAtmosphere`, solves nozzle flow, integrates the
SRM burn curve, and returns thrust, Isp, burn time, mass flow, mass, cost,
complexity, stability flags and reliability. Designs and test runs are
transient until a design is released through M7.C13. Test runs remain transient.

C1 is a test-stand-only `ShellOverlay` screen (`H`/`--hardware`) with custom
dropdowns, sliders and a `#` exact-entry button; typed values stick until a
slider or arrow key snaps them. The live cutaway draws chamber → throat → nozzle
from the same sampled contour as the thrust model; combustion and exhaust jitter
are clipped inside that outline. C2 adds a deterministic `T`/`Test (T)` run that
hashes the normalized design with an attempt counter, rolls reliability with the
engine-free PRNG and reports nominal, anomaly or RUD outcomes. Burn progress,
live chamber pressure/thrust/Isp and any RUD time appear in the results panel;
the RUD flash and cracks stay inside the same clipped cutaway and the CLI prints
a stable `hardware test:` marker.

C3 adds a transient `Sim.Hardware.EngineCurve` override: normalized, time-ordered,
clamped thrust multipliers over burn fraction that leave mass flow and duration
design-derived. `C`/`Curve (C)` opens a graph editor with point selection, drag,
arrow nudges, `#` exact multiplier entry, add/remove/reset and a TEST playback
marker. The edited profile is resampled into the evaluator's burn curve, so the
results, TEST samples and cutaway playback agree; preset curves are available
through `--hardware-curve` with a stable `hardware curve:` CLI marker. The default
flat curve is `null`, preserving every existing result and TEST seed.

C4b adds `P`/Presets and `F`/Factories under Hardware. Place an Engine Factory,
finish construction, queue a catalogue engine and supply 5 kW to advance
production as the campaign runs. Every installation has an eight-unit FIFO
queue; completed units enter campaign inventory. Save v5 keeps orders, payments
and completed counts in the metadata file and migrates older saves in memory
without changing the bake fingerprint or `slot.json`.

The next M6 slice benchmarks XLR11, WAC Corporal, A-4 and Viking against
published sea-level thrust and (where appropriate) powered duration. A-4 and
RD-100 no longer share generic turbopump geometry. Tiny Tim remains stylized:
its 24-nozzle, short-impulse booster cannot be claimed as calibrated by the
current single-nozzle SRM model. See
[`hardware-calibration.md`](hardware-calibration.md) for target/source and
uncertainty details. A Rockets screen assembles a finished catalogue engine,
consumes inventory, and launches once from an operational pad; save v6 stores
the vehicle and its deterministic, simplified *vertical* flight result.
Guidance, staging and orbital missions remain future work.

The XLR11 research order is the first production contract: Missions accepts
two finished XLR11 engines, delivered from campaign engine inventory one at a
time. Partial progress and the single settlement survive save/reload in v5.

**Factory tooling slice (2026-12-05):** build a factory → install tooling for a
chosen engine → produce units with efficiency improving gradually through
repeated work. Tooling costs 25% of a preset's credits plus 50% of its metals
(both rounded up); changeover requires an empty queue and now retains half of experience (M7.C11).
Each completed matching engine reduces work for subsequent starts by 2.5% up to
10 units (25% maximum). Optional v5 metadata persists tooling and experience;
old paid queues remain playable without retroactive charges. The factory screen's
Install tooling action now dispatches to the campaign and refreshes the UI
(2026-12-06); previously only the CLI path invoked the installation.

D61 makes nominal, anomaly and RUD odds explicit and keeps them within one
probability budget. A TEST below the stand's sustained-flow range is unavailable;
the atmosphere is continuous between layers. Edited thrust curves preserve
authored knots and supply the impulse, local average thrust and Isp readouts.
D62 gives feed and separation warnings a graded anomaly penalty and a displayed
uncertainty range. Their animation no longer adds to RUD odds. Preset model scores
still need historical calibration.

**Remaining from plan §6.2 (parked after the vertical flight slice):** delegated
manager, engine families, TVC, full vehicle integration (staging, control and
orbital missions) and later factory systems (automation and QA). Repository rule: if a
higher-pass simulation becomes too slow, consult the player before reducing
fidelity; `EngineQuality.Interactive` exists for diagnostics but the default
stays `Accurate`.

### M6.5 — Earth biomes and body-aware site/movement scoring

**#6, completed and accepted 2026-12-12** — [Planetary navigation and Earth audit](planetary-navigation.md).
Optional Natural Earth geometry adds detailed shorelines within mixed Res6
cells while preserving the original tile bake and placement rules.
Coastal relief passed manual visual inspection on 2026-12-12. The geography
provider now supplies LOD biome aggregation and one to three area rings.
Globe and LOD clicks lock focus before explicit entry. Real and synthetic
navigation smokes passed. The LOD window now covers the full viewport
at a single detail level and preloads 16% beyond each edge for panning.
Earth, Mars and the Moon share continuous imagery between globe and LOD.
Only the hovered region is outlined in imagery mode. Tab toggles layers
while preserving focus. Cold biome builds prioritise the centre of the viewport.

**2026-12-12** — Issue #1 implemented. RESOLVE Ecoregions 2017 now supplies
taiga, tundra and deserts in real Earth bakes. Natural Earth Playas adds
buildable salt flats. Two full bakes agreed byte for byte on tiles, with 22
global sample checks. [Rebake instructions](development.md#verify-earth-biomes-issue-1).

**Implementation update (2026-12-06):** Site scoring averages daylight across the day and seasonal cycle,
using the selected body's tilt; the old polar 100%-light shortcut is removed.

**2026-12-14 · #2 complete.** The [site sunlight model](architecture.md#site-sunlight)
includes directional lunar shadows from two rings of in-region fine hexes.
The region inspector shows annual usable sunlight on the score overlay.

**2026-12-14 · #3 complete.** [Site communications](architecture.md#site-communications)
use station coverage on Earth, lunar libration and terrain, Martian rotation
and operational satellite passes. Scores average one rotation.

**2026-12-14 · #4 complete.** [Rover routes](architecture.md#rover-and-barge-routing)
use directed fine-cell grades and one travel-time search across region
borders. Missing heights imply level ground. Barges ignore seabed relief.

#### Surface integration results

**2026-12-14 · #5 complete locally.** Issues #1–#4 passed together on Windows
with Godot 4.7.2 .NET. [D63](decisions.md#d63--verify-surface-data-and-simulation-together)
records the assumptions and [the verification guide](development.md#surface-integration)
describes the fixtures. The real Earth tile hash still matches the #1 bake.

| Check | Synthetic CI fixtures | Local real bakes |
|---|---|---|
| Sim with required data | 371/371 | 371/371 |
| Python pipeline | 29 passed, 2 real-only checks skipped | 31/31 |
| Headless Godot | 56/56 workflow scenarios, worst p95 15.13 ms | 14/14 acceptance scenarios, 13 timed, worst p95 7.14 ms |

The solution built with zero errors and NU1900 warnings when the NuGet
audit endpoint was unavailable. Two earlier attempts exceeded the 20 ms
limit in Moon Area and Mars Management. The full Bash smoke block then
passed with output redirected to a file and the original budget unchanged.
These results cover the local workflow commands. GitHub-hosted Linux
verification remains pending.

Changing any Earth fingerprint field blocked load and overwrite and left
the agency file byte-identical. No existing save or playable bake was
replaced. The M8 supply simulation now covers live solar generation and
battery storage. Higher-resolution lunar horizons remain open.

## M7.C0 Background simulation

Implemented and verified locally on 2026-12-14 for #7. The shared clock
advances all developed regions, including during flight and launch waits.
Observed and background runs matched exactly for resources, credits and RNG.
Tests cover remote arrivals and decisions, scheduled pause/resume across
reload, factory management and prepaid part completion. See the
[architecture](architecture.md#background-simulation-m7c0) and
[save contract](save-format.md#m7c0-background-simulation).

| Local Debug check | Result |
|---|---|
| xUnit, three synthetic bodies with one producing installation each, 10,000 quarter-hour steps in the full suite | 2,500 campaign hours in 2.083 s, about 0.21 ms per shared step |
| Headless Godot, real bakes, 60 frames after 12 warmup frames per run, clock paused after CLI advance | Earth site 6.90 ms, Mars globe 6.94 ms, Earth site 6.94 ms p95 against 20 ms |
| Same slot across the three runs | At hour 1 both Earth buildings were under construction. After 672 h on Mars both were operational. Earth reopened and advanced to hour 674. |

The frame gate measures rendering after fast-forward. The xUnit benchmark
measures simulation without disk I/O. Neither establishes a limit for large
settlements. Scheduling currently exposes pause and resume through Sim only.

## Cross-cutting backlog

Not tied to a milestone; pull in when they start hurting.

| Item | Why |
|---|---|
| CI (build + tests + headless smoke) | **Done in M4** — `.github/workflows/ci.yml` with synthetic bakes and frame-gate smoke |
| Screenshot regression harness | `--shot` already works; wire it to reference images |
| Save-corruption fuzz tests | The store already quarantines; prove it under garbage |
| Globe performance budget | **Done in M4** — 20 ms p95 gate; keep it before adding more bodies |
| Real-life surface overlay | **Done in M4.5 (D30–D32)** — optional `color.bin` sidecar, real Moon/Mars imagery, biome fallback, no save/fingerprint change |
| Low-poly terrain test | **Done 2026-11-19 (D33 → D34)** — chamfered prisms were judged unpleasant, so the shipped surface uses corner-averaged hex facets; no raster heightmap, no save/tile change |
| Replay/determinism harness | M1 covers same-seed ticks; extend it to longer event sequences |
| `.editorconfig` + analyzers | Current tree is consistent by convention only |
| Localization, audio, LICENSE, changelog | Release hygiene |

## Open questions

| # | Question | Status |
|---|---|---|
| 1 | Rover default speed: code uses **10 km/h**, plan §2.3 says testing default **8 km/h** | **Decided in M5 C0 (D37):** 8 km/h default; `--speed` still overrides it |
| 2 | Fine hexes per region: plan says ~2,400 (res 7), the bake uses **343** (res 6) | **Drift — plan text is stale; res 6 is the real choice** |
| 3 | Multiple installations per hex (plan §2.5) vs no-overlap footprints | **Decided in M3:** one site per fine hex; overlap is checked only among local cells |
| 4 | Are `RequiredTech` and `Cost` authoritative or advisory? | **Decided in M1:** authoritative; both enforced in `CampaignState.Preview`/`TryPlace` |
| 5 | Slot metadata file vs additive fields in `campaign.json` | **Decided in M2:** sibling `slot.json` cache (D15); v1 stays unchanged |
| 6 | Does the site view replace or complement the colony view? | **Decided in M3:** site view replaces fine-hex placement; colony view stays a region-scale inspector |
| 7 | Time scale: real hours vs accelerated game hours | **Decided in M1:** 1 real s = 1 game h at 1×; 1×/2×/4×, 0.25 h fixed steps |
| 8 | Save migration strategy when the bake fingerprint changes | Open; likely remap by H3 index |
| 9 | Landmark crater special cases (plan §2.3) | Deferred |
| 10 | Site-view build-grid dimensions | **Decided in M3:** radius-3 axial disk, 37 local cells |
| 11 | 3D building layer: migrate the colony view to 3D vs. hybrid 2D terrain + 3D buildings (plan §2.7) | **Open** — deferred until 3D assets are integrated; M3 kept procedural prisms |
| 12 | Art source/licence policy for committed models (plan §2.7) | CC0 preferred; decide before the first asset |
| 13 | Terrain presentation: raised hex vs heightmap vs faceted hex terrain vs multi-region | **Decided 2026-11-19:** chamfer + slope shading was rejected by playtest; corner-averaged faceted hex surface shipped. No heightmap. The multi-region AreaView is **done (M5 C2)** for rover logistics; terrain itself stays 2D facets |
