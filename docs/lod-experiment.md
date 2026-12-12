# Seamless H3 LOD experiment

**M6.5 update.** This document records the earlier experiment. The live
[navigation implementation](planetary-navigation.md) now uses baked biomes
and explicit entry from a locked selection.

**Status:** stages A–C, the D50 five-tier refinement, the D51 seam underlay, the
D52 opt-in setting and the D53 globe integration are implemented and measured.
D53 replaces the isolated D52 view with an automatic high-zoom continuation
inside `Mode.Globe`; the finer tiers remain decorative-only.
**Branch:** `experiment/seamless-h3-lod` in the `seamless-h3-lod` worktree;
D52 authorised the default-off presentation port and D53 replaces its view
topology in both that branch and `main`.
**Brief:** `~/.opencode/plan/experiment_seamless_h3_lod.md`.

## What exists

`Game/Scripts/LodProbe.cs` is an opt-in visual LOD view. Players enable it in
Settings → Visual LOD preview; `--lod` remains an automation override and does
not change the persisted preference. It derives five tiers with the same H3
library the bake uses:

| Tier | Resolution | Cells per parent | Core radius | Parents in core / outer ring |
|---:|---:|---:|---:|---:|
| 0 | 3 | 1 | 4 | 61 / 0 |
| 1 | 4 | 7 | 4 | 61 / 30 |
| 2 | 5 | 49 | 4 | 61 / 30 |
| 3 | 6 | 343 | 2 | 19 / 18 |
| 4 | 7 | 2,401 | 1 | 7 / 12 |

The core of Res 3 parents around the focus is drawn at the selected tier; one
outer ring is drawn one tier coarser. This keeps the density step at 7× between
neighbouring rings instead of the original 343× jump from Res 3 straight to Res 6.
The tier-dependent radius keeps a full rebuild inside the measured budget: Res 4/5
use 61 parents, Res 6 uses 19 and Res 7 uses 7.

Tiers are selected automatically from logarithmic zoom. Up thresholds are spaced
geometrically across zoom 1–128; down thresholds are 5% lower to stop jitter
retriggering a fade:

| Transition | Up | Down |
|---|---:|---:|
| 0 → 1 / 1 → 0 | ≈2.65 | ≈2.52 |
| 1 → 2 / 2 → 1 | ≈6.98 | ≈6.63 |
| 2 → 3 / 3 → 2 | ≈18.45 | ≈17.53 |
| 3 → 4 / 4 → 3 | ≈48.77 | ≈46.33 |

The coarse tier stays opaque underneath while the finer tier fades over it with
a 220 ms smoothstep. This removes the mid-crossfade brightness dip of a
two-way cross-dissolve; an interrupted fade restarts from the visually dominant
tier. Fine-tier fill variation is flattened from ±14% to ±5% around the parent
biome colour. Tier builds are queued and drained against an 8 ms per-frame
budget, with a 96-parent LRU so a short pan-back is a cache hit.

A single coalesced Res 3 underlay mesh fills the active parent window. It is
built from the same real H3 boundary vectors the globe uses in D48, projected
through the same gnomonic basis, and sits below every tier node. Adjacent tier
meshes are still separate `MeshInstance2D` nodes, so independent edge
rasterisation and mixed-tier T-junctions can leave sub-pixel cracks; the underlay
makes those cracks show parent colour instead of the dark canvas. No blur, MSAA,
triangle expansion or per-body rule is involved.

All tiers share one fixed gnomonic projection basis. A boundary shared by two
parents consists of the same H3 vertices on both sides, so it projects to the
same screen polyline even when the parents are at different tiers. That is the
geometric seam fix for this experiment; the underlay covers the raster-level
remainder.

The probe makes no claim about simulation fidelity:

- Res 4–7 are **visual-only**. `Sim`, the save schema, the bake manifest and the
  fingerprint gate are unchanged.
- Fine tiers have no biome samples, so their fills are a small deterministic
  brightness variation of the parent's dominant-biome colour. Enough to judge
  geometry, seams and frame cost, not geography.
- With the setting ON, LOD is a high-zoom overlay inside the normal globe view,
  not a separate mode. It takes over above globe zoom `4.5`, crossfades over
  220 ms, owns mouse input, and hides the globe only once fully opaque. Zooming
  out below the matching `4.25` threshold, turning the setting off, or opening
  another view hands the camera back to the globe and restores input. No save
  mode is ever written.
- All tiers share one gnomonic basis centred on the current focus. If panning or
  zooming carries the focus more than about 1.2 rad from that anchor, the probe
  rebases on the focus and queues a fresh window instead of stretching the old
  basis. Rebase rebuilds are queued, not synchronous.
- Entering the pseudo-heightmesh "3D" presentation remains the existing Area
  view. There is no resolution button: tier selection is automatic from zoom.

## Run it

The worktree has no `data/` directory. Point `SPM_DATA` at the main checkout:

```powershell
$env:SPM_DATA = 'D:\OpenCodeProjects\SpaceProgramManager\data'
$godot = 'D:\LTC Tools\Godot\Godot_v4.7.2-stable_mono_win64.exe'

# Mixed-tier parent boundary screenshot (non-headless; headless --shot hangs).
& $godot --path Game -- --body=earth --save=<slot> --nosave --fresh `
  --lod --region=590241962326491135 --lod-zoom=60 --lod-pan-x=160 `
  --shot=<path.png>

# Full pan + zoom stress with the frame gate.
& $godot --headless --path Game -- --body=earth --save=<slot> --nosave --fresh `
  --lod --region=590241962326491135 --lod-stress=6 --lod-sweep=4 `
  --frame-budget=20 --frames=1200

# Freeze a mid-crossfade for inspection: zoom 12 = Res 4→5,
# zoom 20 = Res 5→6, zoom 60 = Res 6→7.
& $godot --path Game -- --body=earth --save=<slot> --nosave --fresh `
  --lod --region=590241962326491135 --lod-zoom=20 --lod-fade=0.5 `
  --shot=<path.png>
```

Flags: `--lod-zoom=<1..128>` initial zoom, `--lod-sweep=<seconds>` logarithmic
zoom loop, `--lod-stress=<seconds>` scripted pan loop, `--lod-fade=<0..1>` held
crossfade, `--lod-pan-x/y=<pixels>` deterministic starting pan. With `--lod` and
no explicit zoom the probe enters instantly at zoom 1 for repeatable automation
and stays engaged for the whole run; `--region` becomes its initial anchor.
Without `--lod`, the remembered setting takes over only above globe zoom `4.5`,
carrying the current globe camera into the overlay. `--zoom=<0.6..12>` now parses
with the other `=`-style flags, so the automatic threshold is scriptable.

## Measurements (2026-11-23, Earth, region `590241962326491135`)

### Stages A–B — baseline

- Stage A built `1 / 343 / 2401` cells with a 220 ms crossfade; 300-frame p95
  `6.94 ms`.
- Stage B added a 7-parent window, 16-entry LRU and shared projection; 1,200-frame
  p95 `6.94 ms`, max tile load `21 ms`, working set `276–306 MB`.

### D50 — five tiers, overlay fades, tier-dependent window

- Final 1,200-frame run with `--lod-stress=6 --lod-sweep=4`:
  `avg 8.52 ms · p95 16.67 ms · limit 20.00 ms · PASS`. An earlier identical run
  measured `avg 8.09 ms · p95 14.07 ms`, so the larger window has run-to-run
  variance even though both runs pass.
- Two complete `0→1→2→3→4→0` tier cycles logged. Hysteresis held each tier
  through ordinary zoom jitter; the only large jump was the sweep wrapping from
  zoom 128 back to 1.
- Max queued build backlog `23` parents. Headless per-tile loads peaked at
  `27 ms`; non-headless initial Res 7 builds were `35–44 ms` each, still under
  the 100 ms tile-load target.
- `2,220` loads / `1,503` evictions, `185` focus changes over the final stress
  run. The 96-parent LRU capped the cache; working set stayed `276–313 MB`
  headless (`488–517 MB` with the editor window open) with no upward trend.
- Non-headless captures at zoom 12, 20 and 60 with `--lod-fade=0.5` show the
  held coarse-under/fine-over crossfade. A central 200×200 px box contained zero
  background pixels in every capture. Mean luminance differed by less than 0.5%
  between a held 50% fade and its settled tier (zoom 12: `133.7` vs `133.3`;
  zoom 60: `70.4` vs `70.1`), confirming the brightness dip is gone.

### D51 — coalesced Res 3 seam underlay

- Underlay meshes contain `91 / 37 / 19` parents (`1,638 / 666 / 342` vertices)
  at zoom 12 / 20 / 60, rebuilt only when the wanted parent set changes.
- Background pixels inside the sampled world region (x 350–1550, y 80–860)
  before → after: zoom 12 `328,890 → 324,183`, held Res 5→6 fade
  `280,564 → 275,053`, zoom 60 `770 → 0`, held Res 6→7 fade `770 → 0`.
  The zoom-60 result is the mixed-tier parent boundary case that previously
  showed the dark canvas through the seam.
- Final 1,200-frame stress: `avg 8.12 ms · p95 14.99 ms · limit 20.00 ms · PASS`,
  max tile load `21 ms`, peak queue `15`, `2,041` loads / `1,344` evictions,
  working set `279–320 MB` with no upward trend.
- Full verification: clean build, 212/212 C#, 22/22 pipeline, 32/32 headless
  smokes (worst p95 7.14 ms).

### D52 — opt-in setting, isolated view and focus rebase

- Settings → Visual LOD preview persists `enableVisualLod` in `settings.json`,
  outside campaign slots and the bake fingerprint. `--lod` stays an automation
  override. A settings-enabled run without `--lod` started the probe from the
  current globe zoom (`1.19`) and passed a 60-frame gate at p95 `6.90 ms`.
- The isolated Earth stress (normal views hidden) logged
  `avg 8.48 ms · p95 16.67 ms · limit 20.00 ms · PASS`, max tile load `24 ms`,
  peak queue `38`, `2,258` loads / `1,549` evictions, `200` focus changes and
  working set `273–313 MB` with no upward trend. No rebase fired inside the
  stress pattern.
- LOD frame-gate smokes: Moon p95 `6.94 ms`, Mars p95 `6.94 ms`, Earth p95
  `6.90 ms`, all PASS.
- D52 screenshots keep the zero-background result at zoom 60 (`0` pixels in the
  sampled world region), confirming the seam underlay survived the view change.

### D53 — globe-integrated high-zoom continuation

- `Mode.Lod` is gone. With the setting ON the globe remains the campaign mode:
  crossing globe zoom `4.5` enters the overlay, and the LOD camera maps back to
  globe zoom `4.25` before automatic exit. A settings-enabled Earth run with
  `--view=globe --zoom=5` entered at LOD zoom `6.51` and passed p95 `6.90 ms`;
  the same run with `--lod-zoom=1` exited immediately and finished as
  `Earth Globe` at p95 `6.94 ms`.
- View entry and exit use the same 220 ms smoothstep as tier crossfades, inside
  the 150–300 ms requirement. The globe keeps drawing only until the overlay is
  opaque, then is hidden; input ownership flips with it, and the return fade
  gives input back to the globe immediately.
- Left click in the overlay inverts the shared gnomonic basis, resolves the
  baked region parent through `_world.RegionResolution`, and reuses
  `Main.OnRegionSelected` → `ShowArea(regionIndex)`. Hover feeds the same status
  line the globe uses. Local pan and the >1.2 rad rebase are unchanged.
- `--lod` stays a non-persistent automation override: instant entry, zoom 1 by
  default, `--region` as the anchor when supplied, and it suppresses automatic
  zoom-out exit so long gates stay in the overlay.
- LOD gates: Moon `6.94 ms`, Mars `6.94 ms`, Earth `6.94 ms`, all PASS. The
  1,200-frame Earth stress logged `avg 8.57 ms · p95 16.67 ms · limit 20.00 ms ·
  PASS`, max tile load `39 ms`, `2,241` loads / `1,530` evictions, `199` focus
  changes and working set `299–300 MB` with no upward trend. A non-headless
  zoom-60 capture kept the D51 seam result: `0` background pixels in the sampled
  world region. Full verification: clean build, 212/212 C#, 22/22 pipeline,
  32/32 headless smokes (worst p95 `7.14 ms`).

VRAM was not measured directly; GPU memory needs an external tool. The 8 GB RAM
ceiling is met by the working-set figure, but that excludes GPU allocations.

## Stage C / D50–D53 decision

**REVISE for fidelity; PORT the presentation layer as an opt-in globe overlay**
(D49–D53 in [`decisions.md`](decisions.md)). The presentation pop, the
background-through-seam problem, reprojection and isolated timing are addressed;
crossfade, mixed-tier seams, load latency and frame gates all pass. D53 folds the
opt-in view into the globe as a high-zoom continuation with region clicks and a
camera hand back, while keeping the same save-free, body-agnostic presentation.
Res 4–7 detail is still visual-only and VRAM remains unmeasured, so D52’s
override of the D49 “do not port” verdict is narrowed by D53 to this
presentation-only, default-off feature. Real Res 4–7 samples would need a
separate bake, fingerprint, save and migration decision; VRAM instrumentation
remains an open measurement task.
