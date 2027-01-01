# Development

Build, test, automate, and bake. For design context read
[`architecture.md`](architecture.md); for what to build next read
[`roadmap.md`](roadmap.md).

## 1. Requirements

| Tool | Version | Notes |
|---|---|---|
| Godot | **4.7.2 .NET (mono) build** | The standard build cannot run C#. Steam/Epic builds are the standard build. |
| .NET SDK | **9.0.200+** | Required for `.slnx`. CI uses SDK 10 and also installs the .NET 8 runtime for `net8.0`. |
| Python | **3.13** | Pipeline only. `h3` has no 3.15 wheel yet. |
| GPU | Vulkan 1.0 capable | Godot 4.7 forward+ renderer. |

Machine-specific Godot path used in this repo's examples:

```powershell
$godot = 'D:\LTC Tools\Godot\Godot_v4.7.2-stable_mono_win64.exe'
```

## 2. Build and test

```powershell
dotnet build SpaceProgramManager.slnx
dotnet test Sim.Tests/Sim.Tests.csproj
```

The M6.5 #5 suite has 371 cases. Bake-dependent tests return early when
data is absent unless `SPM_REQUIRE_DATA=1`. Set `SPM_DATA` to the parent
of the three body directories to select a specific set. Tests treat an
explicit root as exclusive so a local bake cannot hide a missing CI fixture.

`dotnet build` builds `Sim`, `Sim.Tests`, and `Game`. Building `Game` requires the
Godot .NET SDK (`Godot.NET.Sdk/4.7.2`) to be resolvable, which the mono editor
installs.

### Performance monitor

Press **Shift+P** in the game or Model Lab to toggle the top-right panel.
It refreshes four times per second using the last 120 frame intervals.
The graph marks the 60 FPS target (16.67 ms). Amber bars exceed that
target. Bars clip at 33.33 ms while mean, p95 and maximum use full timings.
Draw calls, primitives, managed heap size and available GPU memory usage
counters are sampled separately. Hiding the panel stops sampling. Opening
it starts a new history. The CLI frame budget and `--fps` log remain independent.

### Free construction

Run `godot-mono --path Game -- --body=earth --region=591169675262427135 --view=management --free-build`.
Press **B** to place buildings. The session uses a separate building catalogue
with zero costs, no construction time and no building research requirements.
This also covers Region and Site views. The flag implies `--nosave` and
does not load campaign progress. Terrain, occupancy, power and operating
inputs still apply. Other purchases retain their usual costs.

### Model Lab

After building, open `Game/ModelLab.tscn` in Godot .NET and press **F6**, or run
`godot-mono --path Game res://ModelLab.tscn` from the repository root.
The default **Buildings** library contains 63 model sets. **1–4** select the
four work stages, **5** shows the completed structure and **↑ / ↓** switch LOD.
Both selectors preserve the camera. The info line includes triangle counts.
No separate asset directory, bake or save is required.

With the optional `Solar System Colonies/` directory beside `Game/`, **Models**
scans its `assets/` tree and **Parts** scans `components/` for standalone GLBs.
The first entry in **Models** connects three buildings to a junction using the kit's dock
and port markers. The low and high bridge previews each join two ramps
to a middle span at the deck markers. Select an individual model from the menu or use **← / →**.
Drag with the left button to orbit, right to pan and scroll to zoom.
**F** frames the selection and **R** rescans and reloads files after edits.
The dimensions are axis-aligned mesh bounds in metres. Hide the 5 m grid
to inspect the underside.

### Map model LOD

Region, Colony, Area and Site share `ColonyModelCatalog` and `ModelLodPolicy`.
Loose GLBs in `res://Models` and then `Solar System Colonies/assets/colony/`
override individual files in the embedded `Game/Models/Buildings.zip`.
`habitat_module_large` aliases `living-quarters`. For example, the third
stage at LOD2 is `living-quarters_stage3_LOD2.glb`. Omit the stage suffix for
completed models and the LOD suffix for LOD0. Stage 1 starts at placement.
Stages 2–4 start at 25%, 50% and 75%. Instant construction goes straight to
the completed mesh. Cities and automatic connectors only use the completed set
in play. The Buildings library also exposes their construction previews.

To open all twenty variants of a building side by side, generate an editable
Blender catalogue directly from the ZIP. Run
`blender -b --factory-startup --python-exit-code 1 -P tools/building_models/catalog.py`
and open `output/Buildings.blend`. Select the model from Blender's scene menu.
Rows run from LOD0 to LOD3. Columns run from stage 1 to completion. The
overview rotates each object for display and keeps its attachment points as
local children. Use the original GLB files for game-space transforms.

Instances are batched with `MultiMesh` per model, stage and tier in a transparent no-MSAA
`SubViewport`. Screen-space LOD uses projected extents of 160/64/24/10 px with
0.8 hysteresis; below 10 px the pin is the lowest detail tier. The cached
viewport texture is reused until viewport size, camera, zoom/pan or model
transforms change, and no 3D pass runs when no site is visible above the pin
cutoff and no city is visible. The catalog merges GLB surfaces by material
once and caches socket markers.

### Regenerating building models

The original GLBs, components and assembly recipes come from the separate
`Solar System Colonies` kit (revision `86a31c4`). Keep it beside `Game/` to
rebuild the archive. From the repository root, run the following commands
with Blender 5.2 and Godot .NET.

```powershell
& 'D:\LTC Tools\Blender\blender.exe' -b --factory-startup --python-exit-code 1 -P tools/building_models/build.py
dotnet build SpaceProgramManager.slnx
& $godot --headless --path Game res://ModelLab.tscn -- --check-buildings
```

New buildings use three layouts by default. Keep the simulation ID as the
medium model stem and append `_small` and `_large` for the other two. The
single-layout list in `BuildingAssets` preserves older installations.
Register a recipe in `tools/building_models/industry.py` for an installation
on a standard hex deck. Each stage places components in metres and the same
recipe supplies the finished building. Keep all six sockets aligned across
layouts. Model Lab checks all three layouts, the build tabs and each mesh.

For the comparison sheet, run the Blender catalogue command above with
`-- --industry` appended. It renders `output/Industry.png`. Use `-- --plants`
instead for an editable `output/Industry.blend` containing the 18 industrial
layouts with all 360 GLBs. Neither operation needs the external kit.

The builder keeps original LOD0 files and the three existing hand-authored
LOD sets. It assembles construction components, adds temporary equipment and
simplifies the geometry of each stage separately. Every ZIP entry is a
standalone GLB in metres with glTF Y up. Extract individual entries to inspect
in Blender. Rebuild the .NET project after regenerating the ZIP. The headless
check verifies catalogue coverage, imports each variant in Godot, compares
mount transforms and checks decreasing triangle counts at every stage.

### Historical test inventory

| File | Tests | Covers |
|---|---:|---|
| `BuildingTests.cs` | 32 | Registry consistency, placement rejection paths, footprint shape, tech filtering, per-body catalogues, Mars biome restrictions, water placement/scoring, Earth catalogue, real-bake biome ids |
| `CampaignSlotTests.cs` | 16 | Slot discovery/ordering, `slot.json` creation + rebuild, fingerprint/cross-body/unreadable states, delete safety, view-state round-trip |
| `CampaignStoreTests.cs` | 35 | Metadata/shards, migration to v5, contracts/events/rovers and repairs, fingerprint and format checks, malformed and future saves, backups and site state |
| `CampaignTests.cs` | 16 | Site-scoped place/remove/clear, local preview footprint, two installations in one hex, independent sites, local overlap/clipping, install-from-save validation, visited tracking, change events |
| `ChildOrderTests.cs` | 2 | H3 child enumeration order matches h3-py (343 and 286 cells) |
| `DominantBiomeResolverTests.cs` | 7 | Area share, neighbour majority, distance fallback, priority order |
| `EngineDesignerTests.cs` | 30 | Presets, four-chamber XLR11, nozzle and atmosphere continuity, no sustained thrust at or below ambient, smooth benchmark penalties and their ranges |
| `EngineCurveTests.cs` | 11 | Curve normalization, interpolation, edited summary and sample agreement, narrow spikes, stability effects and deterministic seeds |
| `EngineTestRunTests.cs` | 10 | Deterministic seeds, normalized outcome probabilities, benchmark anomaly allocation, unavailable runs, disturbed samples and time ordering |
| `FailureTests.cs` | 11 | Static cause catalogue, damaged/destroyed thresholds, repair bills and timing, event-linked damage, hazard guards, v4 shard round-trip |
| `HexGridTests.cs` | 5 | H3 index ↔ lat/long round-trip, 6 neighbours on a normal cell, region parent/children, canonical H3 example |
| `KnownBodiesTests.cs` | 6 | Ready bodies are Moon + Mars + Earth; case-insensitive normalization rejects unknown keys |
| `LocalGridTests.cs` | 7 | 37-cell disk, centre-first order, boundary rejection, axial distance, local footprint sizes and ring-3 clipping |
| `MissionTests.cs` | 12 | Contract catalogue, accept/deliver/partial payouts, deadline settlement, event cooldowns, v4 persistence |
| `MovementModelTests.cs` | 9 | Uphill/downhill multipliers, crater penalties, non-stacking rule, waterborne terrain multipliers |
| `RoutePlannerTests.cs` | 6 | Cheapest-time path, crater on destination, unreachable goal, empty route, leg totals |
| `RoverTests.cs` | 11 | Garage/port purchases, barge capacity, terrain-aware cross-region routing, travel progress and persisted fleet state |
| `SimulationTests.cs` | 15 | Clock, construction, power, payments, tech/science, deterministic replay, pentagon neighbours, persistent factory queue, XLR11 contract deliveries and inventory |
| `SiteScoringTests.cs` | 6 | Composite factors, viability threshold, weight presets, resource deposit, config defaults |
| `TechCatalogueTests.cs` | 3 | Tech ids/prerequisites/unlocks, coverage of every building tech requirement, deterministic display order |
| `WorldLoaderTests.cs` | 20 | Data-root resolution, manifest + tile-header validation, synthetic bake (343 + 286), real Moon, Mars and Earth bakes, water biome parsing, sampled Mars empty-hex elevation |

The inventory above predates the latest rocket, calendar, agency save, orbital
budget, route grade, solar exposure, orbital assets, staged assembly, guided
ascent, the DE440 lunar window tests, lunar outcomes and v7–v9 archive protection.
See [surface integration](#surface-integration) for the M6.5 checks.

## 3. Run the game

```powershell
& $godot --path Game
```

**User arguments go after `--`.** Anything before it is parsed by Godot itself.

```powershell
& $godot --path Game -- --region=589971619905011711 --view=management
```

The runtime needs `data/<body>/manifest.json` and `data/<body>/fine.bin` for the
selected body. Data root resolution order (`BodyWorld.FindDataRoot`):

1. explicit path passed to `BodyWorld.Open`,
2. `SPM_DATA` environment variable (must contain `<body>/manifest.json`),
3. walk up from `AppContext.BaseDirectory` and the current directory.

`--body=moon|mars|earth` selects the body; with no flag, Earth loads when its
bake exists and otherwise falls back to Moon. Unknown keys fall back to Earth
with a warning. `M` opens the schematic Solar System Map, where only baked
bodies are travellable. Per-body last-slot settings keep Continue on the same
body.

Saves default to the slot root `user://saves/`, which on this machine resolves to
`C:\Users\xenot\AppData\Roaming\Godot\app_userdata\Space Program Manager\saves`.
Each campaign is a child directory (`slot1`, or `slot-<timestamp>` for campaigns
started from the menu). A launch without arguments opens the main menu; arguments
select a slot and start directly. The startup log prints the resolved directory
(`campaign: loaded …`).

Controls are listed in the [README](../README.md#controls).

## 4. Automation

The runtime is built for headless-ish capture: it accepts a full starting state on
the command line, renders a few frames, writes a PNG, and quits.

```powershell
$shot = 'C:\Users\xenot\AppData\Local\Temp\opencode\spm\colony.png'
& $godot --path Game -- --region=589971619905011711 --view=management `
    --overlay=terrain --rot=120 --relief=1.4 --shot=$shot

# Fine hex 0 as a site: two installations, finish construction, capture.
$siteShot = 'C:\Users\xenot\AppData\Local\Temp\opencode\spm\site.png'
& $godot --path Game -- --region=589971619905011711 --view=site --hex=0 `
    --active=air_reclaimer --place=0,0 --place=1,0 --advance=24 --shot=$siteShot
```

| Flag | Meaning |
|---|---|
| `--body=<moon\|mars\|earth>` | Select the baked body (default `earth` when baked, otherwise `moon`). |
| `--region=<h3>` | Open the two-ring area window around a region by H3 index. Without it the last active region is restored. |
| `--view=globe\|region\|management\|site\|area` | Select the active view; `--iso` aliases `management`. |
| `--hex=<ordinal>` | Fine-hex ordinal whose site opens with `--view=site` (default `0`). |
| `--area-rings=1..3` | Initial area radius. Two rings by default. Change it with comma and period. |
| `--smoke-district=2..6` | Build and verify a temporary district. Requires `--fresh --nosave --view=area`, a region and a frame budget. Add `--district-outage` with radius 5 for an irregular chain. See [measurements](planetary-navigation.md#administrative-area-checks-m7c10). |
| `--smoke-navigation` | Exercise click, hover, explicit entry and resizing. Requires `--nosave`, `--region`, default two rings and a frame budget. See [benchmarks](planetary-navigation.md#navigation-checks). |
| `--overlay=biome\|terrain\|score\|buildings\|color` | Area ramps are normalised across the current window. `color`/`colour`/`imagery`/`surface` also drive the globe surface/biome toggle. |
| `--slope` | Toggle the area terrain overlay (terrain ↔ biome); `Tab` cycles all five area overlays. |
| `--projection=flat\|iso` | Select the area projection (`iso` or `isometric`); `G` toggles it at runtime. |
| `--rot=<deg>` | Persistent isometric yaw shared by colony and area views, quantised to the nearest 60°. Flat views store it without drawing it. |
| `--relief=<scale>` | Colony or isometric-area relief exaggeration (default `1.0`). |
| `--active=<defId>` | Building definition to place. Requires `--view=site`. |
| `--place=<q>,<r>[,<building-id>[,<layout>]]` | Place at a local grid cell in Site View. Pass small, medium or large for modular layouts. Repeat for additional installations. |
| `--route=<from>,<to>` | Plan a rover route between two fine-hex ordinals in the region view. Logs the leg count, distance in km and travel hours or an unreachable result. Reverse the ordinals to compare directed grades. |
| `--dispatch=<rover-id>,<region>,<hex>` | Send a rover along a planned cross-region route. |
| `--drill=<region>` | Dev hook: call the AreaView left-click handler for a region (opens the true region view). |
| `--recenter=<region>` | Dev hook: call the AreaView right-click handler for a region (recentres the 19-tile window). |
| `--click-hex=<ordinal>` | Dev hook: call the RegionView left-click handler for a fine hex (opens buildable sites). |
| `--move-screen` | Open the dedicated move picker after startup. |
| `--speed=<km/h>` | Rover base speed (default `8`). |
| `--yaw=<deg>` `--pitch=<deg>` `--zoom=<factor>` | Initial globe camera. |
| `--slot=<id>` | Open a slot under the save root directly (default: last played, then `slot1`). |
| `--continue` | Open the last-played slot directly. |
| `--menu` | Force the main menu even with other arguments (useful with `--shot`). |
| `--map` | Open the Solar System Map after startup. |
| `--tech` | Open the tech tree after startup. |
| `--missions` | Open the contracts and events screen after startup. |
| `--flight-control[=manufacturing\|assembly\|flight]` | Open Mission Control or one of its production, assembly or flight pages. |
| `--moon-window` | On Earth, compute a DE440 lunar window and numerical close-approach preview; does not launch. |
| `--smoke-lunar-click[=Flyby\|Orbit\|Landing]` | Click lunar authorization, compare the reloaded outcome and verify that playback and skipping preserve the save. An explicit goal expects success unless `--smoke-lunar-expected` selects another outcome. Use a disposable writable Earth slot with a powered pad and a suitable vehicle. |
| `--smoke-launch-click=orbital\|vertical` | Click the Flight Control orbital authorization or the Hardware vertical test launch row. Verify the successful flight in a disposable writable slot. |
| `--orbit-map` | Open the active body's orbital map with baked surface colours, satellite tracks and coverage. `O` opens it in gameplay. |

For the current M6 integration gate, run `dotnet build SpaceProgramManager.slnx`,
`dotnet test Sim.Tests/Sim.Tests.csproj`, the pipeline unittest discovery command
above, and a headless flight-control smoke such as:

```powershell
& $godot --headless --path Game -- --body=earth --nosave --flight-control=flight --moon-window --frame-budget=20 --frames=30
```

The December 2026 checkpoint passed 318 C# tests, 22 pipeline tests and the
30-frame Earth gate (p95 7.14 ms versus 20 ms). The window command performs a
numerical trajectory search before the frame sample begins, so its wall time is
not represented by p95. In a sandbox, Godot may warn that it cannot write
`user://` settings or log files; use a writable explicit `--save` root to
exercise persistence.
The Mission Control button performs the same search on a worker task and updates
the screen on the main thread; `--moon-window` stays synchronous for automation.

On the real Earth bake, a disposable fixture for the authorization smoke can
be created in one run. Use the Windows console Godot executable for headless
output. The smoke sets an immediate departure window to isolate authorization
from the game events that can interrupt a future launch wait. It accepts a
recorded flight failure when invoked without an explicit goal or expected
outcome. It fails if the click does not dispatch, the save differs or replay
writes to the save.

Run the complete local Godot M6 matrix from the repository root with the
real Earth, Moon and Mars bakes available. Logs and independent test slots
are kept under `output/m6-acceptance-*`.

```powershell
& tools/accept-m6.ps1 -Godot $godot
```

Add `-LaunchButtonsOnly` to run only the orbital and vertical button checks.
The vertical fixture produces an engine and assembles its rocket before the
click.

For a manual landing attempt, open a Moon site, note its displayed hexadecimal
H3 index, and return to an Earth pad on the same slot. Grant the lunar landing
test launcher from `I`, enter the landing hex in Flight Control and choose a
low approach altitude. Use the resulting window and preflight to check
whether the payload can insert and descend. On a successful landing the flight
report identifies the hex and the rover appears in the Moon fleet after a body
switch.

```powershell
& $godot --headless --path Game -- --body=earth "--save=$testSlot" --fresh --view=site --region=591169675262427135 --hex=0 --place=0,0,landing_pad --place=2,0,solar_array_small --advance=673 --grant-test-launcher=lunar-orbiter --smoke-lunar-click --frame-budget=20 --frames=30
```
The persistent factory/reload/rocket CI smoke now starts on Earth region
`590500691156402175`, fine hex ordinal `61`, because the v10 founding campaign
starts with physical materials on Earth only. This hex is buildable in the
synthetic Earth fixture. The assertion checks v10 root metadata and the v7
Earth body shard.
| `--maintenance` | Open the failures and repairs screen after startup. |
| `--test-resources` | Open the paged sandbox resource editor (`I` in gameplay). Its Ready test launchers page grants complete orbital or lunar vehicles with payloads and opens Flight Control; an operational pad remains required. |
| `--grant-test-launcher=<preset>` | Grant a complete sandbox vehicle and open Flight Control. Presets: `quick-orbit`, `lunar-flyby`, `lunar-orbiter`, `lunar-landing`, `earth-recovery`. Only `quick-orbit` is available outside Earth. |

Power is regional, not campaign-wide. A damaged solar array supplies no power
until repaired, including after a save/reload; a factory with a queued order
then reports a power deficit. In the region HUD an unavailable power producer
is highlighted ahead of its consumers' deficit. Press `X` to open Maintenance,
start the array's repair, and advance game time until it completes. Check the
building's status and failure reason before treating a post-load power deficit
as a save failure. Spontaneous failure risk is now 0.00002 per active
building-hour, 50× below the early testing value; this only affects future
rolls. Player-selected event failures and already-saved damage are unaffected.
| `--fleet` | Open the rover fleet/garage screen after startup. |
| `--hardware` | Open the transient hardware designer after startup and print its deterministic result line. |
| `--hardware-curve=<flat\|boost\|taper\|spike>` | With `--hardware`, apply a transient thrust-curve preset and print its stable marker. |
| `--hardware-test` | With `--hardware`, print the deterministic TEST outcome, `hardware test odds:` and any `hardware test flag:` penalty ranges. |
| `--hardware-preset=<id>` | Initial designer preset: `pressure-fed`, `turbopump`, `solid` or a catalogue id such as `xlr11_rmi6000c4`; use with `--hardware`. |
| `--factories` | Open the factory screen and emit `engine factories:` with local queue count and hangar inventory. |
| `--factory-queue=<id>` | Prepay one order at the selected site; repeat for more. `--factory-index=<n>` selects a factory (1-based, default 1). |
| `--factory-tool=<id>` | Install/change tooling in a finished factory before queueing; changeover needs an empty queue. |
| `--factory-work=<hours>` | With `--factories`, `--factory-tool` or `--factory-queue`, advance loaded regions after submitting startup orders. |
| `--rockets` | Open the Rockets screen and print the persistent rocket count and last apogee. |
| `--rocket-assemble=<presetId>` | Consume one finished engine from campaign inventory and assemble a single-stage test rocket. |
| `--rocket-structure=<kg>`, `--rocket-propellant=<kg>`, `--rocket-diameter=<m>` | Optional assembly dimensions (defaults come from the selected preset; solids have fixed grain mass). |
| `--rocket-launch` | Launch the first unflown rocket from an operational pad in the active region and save its result. |
| `--save=<dir>` | Override the slot **directory** (default `user://saves/<slotId>`). |
| `--fresh` | Clear the selected slot's region shards and start a new campaign. |
| `--nosave` | Disable persistence for this run. |
| `--time=<0\|1\|2\|4\|8>` | Starting clock speed (default `1×`; `0` pauses). |
| `--advance=<hours>` | Advance all developed regions across bodies, save, then continue (e.g. finish a 24 h build). |
| `--shot=<png>` | Wait a few frames, save a screenshot, quit. |
| `--frame-budget=<ms>` | Run the p95 frame-time gate; exits 1 on failure. |
| `--frames=<n>` | Measured frames for the gate, clamped to 30–3600 (default 180). |
| `--fps` | Print FPS plus per-view draw timings. |
| `--redraw` | Force a redraw every frame (benchmarking). |
| `--spin` | Spin the globe. |

Notes:

- `--shot` already waits ~4 frames before capturing; no external sleep is needed.
- Any user argument other than `--menu` skips the main menu, so all pre-M2
  automation keeps working unchanged. `--menu --shot=<png>` captures the front end.
- `--view` overrides the mode restored from `slot.json`, so automation can switch
  away from a saved site view with `--view=region` or `--view=management`.
- `--place`, `--active` and `--hex` only apply with `--view=site`. Region and
  colony views are inspectors; placement there is refused with a warning.
- `--place` takes a local axial cell (`q,r`), not a fine-hex ordinal. Repeating
  `--place` places several installations in the same site in command order.
- `--rot` applies **after** `Load`, so the log can print `camera: 0°` first and
  the effective `camera: <n>°` / `area camera: <n>°` afterwards. That is expected.
- `M` toggles the Solar System Map from any view; `C`, `X`, `R`, `V` and `H` open
  the missions, maintenance, fleet, move and hardware-designer screens, and `A`
  opens the area view from any gameplay view. Globe and LOD clicks select a
  region. Enter opens it. `--region` still opens the area by default.
  In area view, LMB opens the true region view unless a mover is armed,
  RMB recentres the window on the clicked region, and RMB drag still
  pans. `G` toggles the area between its flat tangent-plane map and the same
  window drawn as an isometric diorama. Colony view is entered from
  region view. In region view, LMB enters a buildable fine hex directly;
  non-buildable biome clicks show a status message instead.
- In the hardware designer, `↑`/`↓` selects a control, `←`/`→` steps or cycles
  it, and `#`/`Enter` opens exact numeric entry. Typed values are kept verbatim
  (subject to the control's range) until a slider drag or arrow key snaps them
  to the step. `Test altitude` replaces direct ambient pressure: 0–100 km ASL
  maps through `StandardAtmosphere` to ambient pressure for thrust/separation.
  `T` or `Test (T)` rolls the displayed nominal, anomaly and RUD odds from the
  design and attempt seed. An unavailable TEST has no outcome roll or samples.
  `C` or `Curve (C)` opens the transient thrust-vs-time editor: points are
  burn fractions with multipliers from `0` to `2x`, drag/arrow keys move them,
  `+`/`-` add/remove points, `R` resets to flat and `#` takes an exact multiplier.
  The edited curve feeds result readouts, TEST samples and cutaway playback, and
  a TEST marker follows the curve during playback (`T` also works here). `Reset`
  restores the loaded preset and clears the curve and run. `P` browses the
  ready-made presets; `F` opens factory production for the selected site.
- `Tab` toggles surface imagery/biome on the globe and cycles overlays in area,
  region and colony views; `1`–`5` select an overlay directly in those views.
  `Q`/`E` rotate the shared isometric yaw in 60° steps in both isometric area
  and colony view (flat views keep the value for their next isometric
  transition); `[`/`]` adjust isometric relief.
  With a valid sidecar, true colour is the default for every slot unless
  `--overlay` is passed.
- Screenshot and save scratch space for this repo:
  `C:\Users\xenot\AppData\Local\Temp\opencode\spm`.
- `F12` writes `user://moon_overview.png`.

### Performance checks

```powershell
# Exploratory timing: frame time plus per-view draw timings.
& $godot --path Game -- --region=589971619905011711 --view=management --fps --redraw

# Automated gate: 12 warmup + 180 measured frames by default.
& $godot --path Game -- --view=globe --frame-budget=20 --frames=180
```

`--fps` prints frame time and `LastDrawMs` / `AverageDrawMs` for the active view.
`--frame-budget=<ms>` forces redraws, measures p95 frame time and exits 0 on PASS
or 1 on FAIL. The current **20.00 ms** limit came from three Moon globe runs with
p95 `16.82 / 16.67 / 16.67 ms` (about 19% headroom). CI uses `--frames=30` across
53 smokes: colour and biome for globe/region on Moon and Mars, colour for colony
on Moon and Mars, the unchanged Moon site view, the tech tree, the missions and
maintenance screens on both legacy bodies, the area view on Moon and Mars, the
fleet screen, the area terrain-slope toggle, five isometric area-overlay runs,
the 19-tile window (flat and isometric), shared-yaw checks for both isometric
views, the mapped LMB/RMB navigation hooks, direct fine-hex site entry, the move
screen, liquid and solid hardware-designer runs, hardware TEST and curve markers,
the XLR11 preset, a two-launch factory save/resume check, and seven Earth runs covering
globe colour, region colour/biome, colony colour, flat/isometric area and the
fleet screen.

### Full verification

Run these before closing a milestone; CI runs the same set in
`.github/workflows/ci.yml` with synthetic fixtures:

```powershell
dotnet build SpaceProgramManager.slnx
dotnet test Sim.Tests/Sim.Tests.csproj
pipeline/.venv/Scripts/python.exe -m unittest discover -s pipeline/tests -p 'test_*.py' -v
git diff --check
```

Use the Python 3.13 environment with `pipeline/requirements.txt` installed (the
`pipeline/.venv` path above on this machine); the system Python may lack `numpy`.

Expect a successful build, 371 C# cases and 31 pipeline cases with all
real inputs enabled. Git may warn about LF → CRLF on checkout. Check for
whitespace errors separately. Run all 56 headless smokes with `--frame-budget=20
--frames=30` and `--save` pointed at a scratch directory, using the same
argument sets as the CI step. Each must exit 0 and print `PASS`; any `FAIL`
means the milestone is not done. The CI step also greps each new log for its
navigation or yaw marker, so a smoke that renders but silently drops the action
fails the gate.

## 5. Data pipeline

### Earth terminal directory

Sim embeds `Sim/World/earth-terminals.tsv`, so a new campaign runs offline
with existing tiles. To regenerate it after installing the pipeline
dependencies, run `python pipeline/bake_terminals.py`. Use `--cache DIR` to
reuse downloaded archives and `--output FILE` for a comparison build.
The generator pins SHA-256 hashes for the [Natural Earth 1:10m cultural
layers](https://www.naturalearthdata.com/downloads/10m-cultural-vectors/)
under their [public domain terms](https://www.naturalearthdata.com/about/terms-of-use/).

Populated places with rail lines within about 5 km, ports within 15 km or
civilian airports within 30 km receive the corresponding R/P/A flags.
The script uses local scale corrections in Web Mercator and excludes historic
places, stations, rail ferries and exclusively military airports. These
thresholds and modern source layers approximate game services in every era.
The runtime resolves coordinates at the active fine H3 resolution and
checks the actual campaign shoreline and river data again for ports.

### Bake the planetary tiles

First-time setup:

```powershell
py -3.13 -m venv pipeline/.venv
pipeline/.venv/Scripts/python -m pip install -r pipeline/requirements.txt
```

Bake:

```powershell
# fast smoke bake (16 ppd)
pipeline/.venv/Scripts/python pipeline/bake_moon.py --dem 16

# full-fidelity bake (64 ppd, ~41k regions)
pipeline/.venv/Scripts/python pipeline/bake_moon.py --dem 64 --jobs 4

# Mars uses MOLA + USGS geology + Robbins & Hynek craters at the same H3 resolutions
pipeline/.venv/Scripts/python pipeline/bake_mars.py --dem 16
pipeline/.venv/Scripts/python pipeline/bake_mars.py --dem 16 --jobs 4

# Earth bakes real geography: Natural Earth and RESOLVE vectors + NOAA ETOPO1 relief +
# NASA Blue Marble colour. Regenerate optional layers after changing the tile bake.
pipeline/.venv/Scripts/python pipeline/bake_earth.py
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=earth --ppd=16
pipeline/.venv/Scripts/python pipeline/bake_fluid.py --body=earth
# Optional coast geometry for real Earth only (Shapely >= 2.1, GEOS >= 3.10).
# Run this step alone to add coastlines to an existing real bake.
pipeline/.venv/Scripts/python pipeline/bake_coast.py

# The deterministic CI fixture stays available and byte-identical (D45).
pipeline/.venv/Scripts/python pipeline/bake_earth.py --synthetic --out _ci/earth

# Earth's synthetic field is sampled per fine hex and shared with the imagery
# baker (pipeline/spm/synthetic_earth.py). Re-run the tile, imagery and fluid
# bakes together after changing it so biome, colour and flow stay aligned.

# deterministic no-download fixtures for CI / local smoke tests
pipeline/.venv/Scripts/python pipeline/bake_moon.py --synthetic --out _ci/moon
pipeline/.venv/Scripts/python pipeline/bake_mars.py --synthetic --out _ci/mars
pipeline/.venv/Scripts/python pipeline/bake_earth.py --synthetic --out _ci/earth
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=moon --synthetic --out _ci/moon
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=mars --synthetic --out _ci/mars
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=earth --synthetic --out _ci/earth
pipeline/.venv/Scripts/python pipeline/bake_fluid.py --body=earth --synthetic --out _ci/earth

# optional real colour sidecars after the tile bake exists
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=moon --ppd=16
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=mars --ppd=16

# CI fixtures for Earth sidecars (no downloads)
pipeline/.venv/Scripts/python pipeline/bake_imagery.py --body=earth --synthetic --out _ci/earth
pipeline/.venv/Scripts/python pipeline/bake_fluid.py --body=earth --synthetic --out _ci/earth

# optional equirectangular previews
pipeline/.venv/Scripts/python pipeline/preview_moon.py
```

| Flag | Default | Meaning |
|---|---|---|
| `--body` | `moon` | Body key; must match `pipeline/spm/bodies.py`. |
| `--dem` | `16` | LOLA DEM resolution: `4`, `16`, `64` pixels/degree. |
| `--fine-res` | per body | Override fine H3 resolution (Moon: 6). |
| `--region-res` | per body | Override region H3 resolution (Moon: 3). |
| `--rim-rings` | `0` | Half-width of the multi-cell crater rim band, in rings. |
| `--jobs` | `1` | Parallel workers for pixel → hex. |
| `--block-rows` | `512` | Raster rows per aggregation block. |
| `--skip-craters` | off | Skip the crater overlay. |
| `--synthetic` | off | Generate deterministic in-memory terrain instead of downloading sources; full tile layout, no real imagery or science fidelity. |
| `--out` | `data/<body>` | Output directory. |
| `--force` | off | Re-download cached sources. |

Output (one tree per body, same layout):

```
data/moon/            # or data/mars/ or data/earth/
├─ manifest.json      # 4.2 MB: body, biomes, sources, every region entry
├─ fine.bin           # 54.6 MB: 4-byte record per fine hex, region tiles concatenated
├─ color.bin          # optional 42.4 MB: 3 RGB bytes per fine hex, same child order
├─ imagery.json       # optional provenance + validation metadata
├─ lod.jpg            # optional continuous globe and LOD texture from real imagery
├─ fluid.bin          # optional 14.1 MB for Earth: 1 flow byte per fine hex
├─ fluid.json         # optional provenance + validation metadata
└─ preview_*.png      # optional equirectangular previews
```

`bake_imagery.py` accepts `--body`, `--out`, `--synthetic`, `--force`, `--ppd`
(`4`, `16` or `64`, default `16`), `--jobs` and `--block-rows`. It reads the
existing manifest, refuses a body/resolution/region-count mismatch and never
writes `manifest.json` or `fine.bin`. The runtime validates the body key,
resolutions, hex count, file length and `colorSha256`; any failure logs a warning
and falls back to biome colours. Re-run just the imagery step to add continuous
globe and LOD rendering to an older bake. The default 16 ppd Earth bake samples the map
separately at 22 ppd. The optional `lodTexture` metadata stores dimensions and
SHA-256 for `lod.jpg`. A missing or invalid map leaves per-hex colours intact.

`bake_fluid.py` takes `--body`, `--out` and `--synthetic`. Without `--synthetic`
it derives flow directions and widths from the authoritative `earth.river`
biome byte for a real Earth bake, and fails closed for other bodies. It writes
`fluid.bin`/`fluid.json` with the same validation shape and never changes the
authoritative biome byte or a save. `aggregate_to_hex` samples sliced source
blocks with the full grid's row spacing (`raster.global_latlon(dlat=...)`); a
regression test covers the latitude alignment. The real Moon, Mars and Earth
colour sidecars were rebaked after that fix; only `color.bin`/`imagery.json`
changed for Moon and Mars, never their manifests or save fingerprints.

Sources are cached per body under `pipeline/.cache/<body>/`: Moon uses LDEM
16/64, USGS geology and the Robbins 2019 CSV + zip; Mars uses MOLA MEGDR 16 ppd,
the USGS 15M geologic map and the Robbins & Hynek 2012 catalogue. Colour sidecars
use NASA SVS CGI Moon Kit `lroc_color_poles_2k.tif` and USGS Viking MDIM 2.1
`mars_viking_mdim21_clrmosaic_1km.jpg`; Earth uses Natural Earth 1:10m vectors,
NOAA ETOPO1 Ice-surface grid-registered relief and NASA Blue Marble Next
Generation. Exact URLs, SHA-256 pins and attribution are in `pipeline/spm/fetch.py`,
`pipeline/spm/imagery.py` and the generated sidecars. Both `data/` and
`pipeline/.cache/` are gitignored. The Moon bake is deliberately unchanged
(`generatedUtc=2026-11-11T21:48:07+00:00`) so old Moon saves stay valid; the
current Mars bake was regenerated after the empty-hex elevation fix
(`generatedUtc=2026-11-18T19:35:34+00:00`), so the old Mars test slot is
intentionally incompatible. The real Earth bake likewise changes Earth's
`generatedUtc` fingerprint; existing Earth slots are refused and left untouched,
and fresh slots must be created.

### Verify Earth biomes (issue #1)

The real bake adapts [RESOLVE Ecoregions 2017](https://ecoregions.world/)
([Dinerstein et al.](https://doi.org/10.1093/biosci/bix014),
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)). Retain the
attribution and modification notice in `manifest.json` when distributing tiles.
The [source archive](https://storage.googleapis.com/teow2016/Ecoregions2017.zip)
is 149,248,653 bytes. The local SHA-256 pin in `spm/fetch.py` is
`BE36D6209E443038D02E309F0447C6E7F2A62F5FE60C605FFE90D064952F2A60`.

We rasterise the ecological zones `Boreal Forests/Taiga`, `Tundra` and
`Deserts & Xeric Shrublands` at 60 pixels per degree and sample the pixel
at each fine H3 centroid. Matching names excludes Rock and Ice, which shares
number 11 with tundra. Natural Earth water and shores, ETOPO1 mountains above
950 m and the existing polar caps from ±66.5° take precedence. Elsewhere,
including gaps, Blue Marble greenness and relief still select forest, hills
or plains.

[Natural Earth Playas](https://www.naturalearthdata.com/downloads/10m-physical-vectors/)
1:10m v5.0.0 (public domain, 101,634 bytes, SHA-256
`74E366D0042ECFA742BF787475A78442B44AE554DFCD3366CFA35254959E873C`)
maps salt pans and intermittent lakes. The game models their dry phase as
buildable `earth.salt_flat` even above 950 m, preserving ETOPO1 elevation.
Water, shores and polar caps still win. Standing saline lakes remain water.
The global layer omits smaller playas such as Rogers and Groom. Both
`earth.desert` and `earth.salt_flat` use the same building rules as plains.
Inspect Bonneville with `--body=earth --nosave --region=590687676852600831
--view=site --hex=231` or Uyuni with region `593123576144461823`, hex `149`.

Run this isolated check from the repository root before replacing playable data.
The first bake downloads missing inputs. The tests read the exported bytes at
22 sites listed in `pipeline/tests/test_earth_real.py`, including Canadian taiga
at 64°N 110°W and tundra at 64°N 105°W.

```powershell
$env:SPM_REAL_EARTH = 'pipeline/.cache/check-earth'
pipeline/.venv/Scripts/python pipeline/bake_earth.py --out $env:SPM_REAL_EARTH
pipeline/.venv/Scripts/python -m unittest discover -s pipeline/tests
pipeline/.venv/Scripts/python pipeline/bake_earth.py --out pipeline/.cache/repeat-earth
Get-FileHash pipeline/.cache/check-earth/fine.bin, pipeline/.cache/repeat-earth/fine.bin
Remove-Item Env:SPM_REAL_EARTH
```

Both default-resolution runs produced SHA-256
`8C018828F2D6F4947A418F284013A33E8C6CE49143A964BDAD4409E0A10BE7B6`.
Only `generatedUtc` differed between manifests. To install, preserve the old
Earth bake if needed for existing saves, then run all three Earth stages above
and start a new Earth slot.

### Surface integration

After generating all three synthetic bakes in a scratch directory, run the
following in a fresh PowerShell session from the repository root. Replace
`_ci` with that directory. The workflow sets the same variables on Linux.

```powershell
$env:SPM_REQUIRE_DATA = '1'
$env:SPM_DATA = (Resolve-Path _ci).Path
Remove-Item Env:SPM_REAL_EARTH -ErrorAction SilentlyContinue
pipeline/.venv/Scripts/python.exe -m unittest discover -s pipeline/tests -p 'test_*.py'
dotnet build SpaceProgramManager.slnx
dotnet test Sim.Tests/Sim.Tests.csproj --no-build
```

The synthetic run skips two real-Earth checks. To run those too, point
`SPM_DATA` at the local full data root and `SPM_REAL_EARTH` at its Earth
directory, then rerun both test commands. The optional coast check needs
`coast.json` and its matching binary. Run the Godot matrix separately from
CPU-intensive baking or test jobs when measuring frame times.

`test_surface_integration.py` reads signed elevation, crater and biome bytes
at 12 coordinates per body. `SurfaceIntegrationTests` checks 14 coordinates
per body through Sim, including both sides of the Canadian treeline, dry
playas, deserts, lakes, ocean and polar terrain on real Earth. The same
coordinates on synthetic Earth verify placement and transport against the
generated biome. The agency regression changes each fingerprint field in
turn and checks both read and write refusal against the original file.

### H3 compatibility

The pipeline's H3 (`h3==4.5.0`) and the runtime's (`pocketken.H3 4.5.0.1`) must
stay on the same H3 major version — the child-order test guards the tile layout,
not the library version. Bump both together.

## 6. Continuous integration

`.github/workflows/ci.yml` runs on pushes to `main` and on pull requests. The
bake step sets `SPM_DATA` under `RUNNER_TEMP` and writes it to `GITHUB_ENV` for
later steps. With `SPM_REQUIRE_DATA=1`, CI bakes synthetic Moon, Mars and Earth
tile fixtures plus imagery sidecars and the Earth fluid sidecar,
runs all Python sidecar unit tests, builds and tests .NET, then downloads the
pinned Godot 4.7.2 mono Linux archive
(SHA-256 `129f82db7bafd54ae14bb5bb284041c73860e8c7a009a3a026ca5e946cbff247`).
The Godot step runs 59 `--frame-budget=20 --frames=30` smokes covering
surface overlays, navigation, the supply ledger, hardware and factory
persistence, Mission Control, the lunar preview and the three orbital maps.
Headless `--shot` is deliberately not used because it
hangs in automation; the frame-gate run is the smoke and exit-code check. No
`data/` is committed.

### Focused checks

Run from the repository root with the pipeline Python environment active.
The runner reuses existing bakes under `SPM_DATA` (default `data/`). For CI
coverage prepare the synthetic fixtures listed above, including the river,
imagery and fluid sidecars. Use the same fixtures across comparisons.
Set `GODOT_BIN` to the Godot .NET executable or put `godot` on PATH.

| Command | Coverage |
|---|---|
| `python tools/check.py focus supply` | Filtered xUnit supply, recovery, ledger and terminal tests |
| `python tools/check.py focus rendering` | Build and check Moon globe, Mars region and Earth area |
| `python tools/check.py focus pipeline` | Python pipeline tests |
| `python tools/check.py perf` | Existing Release supply benchmark on synthetic Earth |
| `python tools/check.py full` | Pipeline, solution build, all xUnit tests and the CI Godot suite |

The full run uses [the shared smoke script](../tools/smoke.sh) with Bash,
grep, tee and python on PATH (Git Bash on Windows). Run it separately from
CPU-heavy work. Each invocation prints its temporary log directory and one
summary per stage. On failure inspect the named log before retrying. The
runner stops on the first failure. CI still provisions clean fixtures and
runs all mandatory checks.

### Codex Plus workflow

Local and cloud sessions [share the allowance](https://developers.openai.com/codex/pricing/).
Use local sessions for iterative edits and hardware checks. Reserve cloud
sessions for self-contained packages or independent verification. Reuse
results for the same revision, inputs and environment. Avoid repeating a
whole local run in a second chat just to summarize it.

Start at Standard speed. Where selectable, use a small model and low effort
for bounded edits, medium effort for routine implementation and a stronger
model with high effort for architecture, determinism and difficult failures.
These are session choices. Repository instructions cannot set account limits
or automatically switch the active model.

To compare workflows, record the remaining five-hour percentage in Usage
before and after each package, along with local/cloud, model, effort, test
result and follow-up fixes. Exclude windows crossing a reset or overlapping
other usage. Compare median percentage points spent per completed package
across at least three comparable samples per workflow. Include rework and
check that regression rates have not increased.

## 7. Repository conventions

- **LF line endings.** Git may warn that LF will become CRLF; ignore the warning.
  **Do not** rewrite files with `Get-Content -Raw | Set-Content` — it has caused
  encoding damage (mojibake in comments) in this repo before. Use an editor or the
  edit tool.
- C# `net8.0`, nullable enabled, implicit usings, file-scoped namespaces.
- Sim namespaces mirror folders: `Sim.World`, `Sim.Campaign`, `Sim.Buildings`, …
- Godot `.uid` files are **tracked**; commit them with new scripts.
- Tests: xUnit, one file per subsystem, descriptive `Subject_ExpectedBehaviour` names.
- Commits: imperative subject, body explaining why and how it was verified.

## 8. Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| `Could not find '<body>/manifest.json'` | No bake for the selected body, or wrong working directory | Run the matching bake, or set `SPM_DATA` to the folder containing `moon/`, `mars/` and `earth/` |
| `Manifest ... describes body ...` | `--body` / directory mismatch | Match the folder name to the manifest's `body.key` |
| `Tile file for body ... not found` | `fine.bin` missing but manifest present | Re-run the bake |
| `surface imagery unavailable: ... using biome colours` | Missing/short/wrong-body/wrong-resolution/corrupt `color.bin` or `imagery.json` | Re-run `bake_imagery.py` for this body, or ignore: the game remains playable with biome colours |
| `fluid overlay unavailable: ... using biome water only` | Missing/short/wrong-body/wrong-resolution/corrupt `fluid.bin` or `fluid.json` | Re-run `bake_fluid.py --body=earth --synthetic`, or ignore: placement and routing use the authoritative biome byte |
| `--shot` never exits / `Parameter "t" is null` | Screenshot path hangs locally in `Main.SaveScreenshot` | Use `--frame-budget=20 --frames=30` for automation and screenshots from the editor until fixed |
| Save status `save · disabled · incompatible` | Version, format, or fingerprint mismatch | Keep the save; re-bake with the same inputs or start a new slot with `--fresh` |
| `.corrupt` files appear in `regions/` | Unreadable shard was quarantined | Inspect the JSON; the live region was installed empty |
| `InvalidDataException` on load | Manifest/tile header validation failed | Check `TileFormat.Version` matches `pipeline/spm/config.py` |
| Godot says C# is unavailable | Standard (non-.NET) Godot build | Use the mono/.NET build |
| `--rot` seems ignored | It only applies in the colony view | Use `--view=management` or press `M` first |
| `--place` warns "requires --view=site" | Region/colony views no longer place buildings | Add `--view=site --hex=<ordinal>` and pass `--place=<q>,<r>` |
| Installation vanishes after reload | Local footprint could not be rebuilt (unknown def, invalid parent hex, outside the 37-cell disk, or local overlap) | Check the `campaign:` warnings printed on load |
| Tests fail only on another machine | Real-bake tests assume `data/moon` and `data/mars` | They skip when absent; with `SPM_REQUIRE_DATA=1` they must run, so bake both bodies first |

## M8 supply checks

Use F4 on a site or run the CI smoke with
`--body=earth --view=site --region=590500691156402175 --hex=61 --supply --supply-ledger`.
Replace `--supply --supply-ledger` with `--smoke-logistics --fresh --nosave
--frame-budget=20 --frames=30` to check the delayed filter and delivery
after storage reopens. Look for `logistics: delayed delivery resumed`.

Run `--body=earth --smoke-freight --fresh --nosave --frame-budget=20 --frames=30`
with Earth and Moon bakes. The smoke opens reciprocal bookings on the system
map and compares the clock, credits, stage and times before and after viewing
a shipment. Look for `freight map: reciprocal routes and stable flight`.
`SupplyCargoFlightTests` covers the physical mission lifecycle, including
local pad outages, competing staffed districts and reloading after diversion.

For a pre-depot survey, run `--body=mars --view=site --region=589971619905011711
--hex=61 --fresh --nosave --supply --smoke-geology --frame-budget=20 --frames=30`.
The map picks the selected polygon by its centre and logs `geology: 343 cells · Orbital`.
Add `--free-build --place=0,0,atmospheric_co2_collector --advance=0.25` to
check placement and idle status without filter chemicals. Model Lab checks
the Mars catalogue as well as Earth. The collector uses the bundled air
reclaimer model.

Use the same Earth site with `--fresh --nosave --place=0,0,storage_warehouse
--advance=72 --supply --smoke-power --frame-budget=20 --frames=30` to test
the Power map. The fixture moves the battery to a neighbour,
limits the line to 0.1 kW and selects the segment midpoint. The log prints
`power: selected overloaded line` when the blocked warehouse appears in
the details.

Run the supply tests and optional Release workload with the synthetic
Earth bake available in SPM_DATA.

```bash
dotnet test Sim.Tests --filter 'FullyQualifiedName~Supply|FullyQualifiedName~RecoveryTests|FullyQualifiedName~MaterialLedgerTests|FullyQualifiedName~TerminalQueueTests'
SPM_SUPPLY_BENCHMARK=1 dotnet test Sim.Tests -c Release --filter FullyQualifiedName~SupplyScaleTests --logger 'console;verbosity=detailed'
```

The workload uses ten active installations per site, one miner and nine
relays with a charged local battery, no random failures, one simulated
warmup hour and 20 measured quarter-hour steps. It measures the complete
agency step without rendering. During development, two Release runs on
the cloud runner measured 0.40–0.65 ms per step at 1,000 installations,
9.69–10.40 ms at 10,000 and 61.74–73.42 ms at 50,000. These measurements
do not establish a performance gate. A large synchronous step can still
stall a frame. Fleet and district workloads require separate benchmarks.

With connected modules and the C0.5 ledger, a Linux cloud run (AMD EPYC
9V74, two CPU quota, .NET 8.0.34, Release, synthetic Earth) measured
1.15, 10.56 and 96.03 ms per step respectively. A connected site with
sufficient local battery power now skips graph traversal when the grid
has no generation. The original connected Debug workload was stopped
after three minutes. The earlier Release figures used a different setup,
so there is no matched before/after speedup measurement.

Run the Godot smokes separately from CPU-heavy tests on this runner.
The Moon tech view measured 21.14 ms p95 with xUnit active and 7.05 ms
when repeated alone. All 59 final headless checks passed the 20 ms gate
with Godot 4.7.2 .NET. The Earth ledger measured 7.13 ms p95 and the
highest p95 was 19.56 ms in Earth Region colour mode. These frame checks
exclude real iGPU presentation and large active fleets.
