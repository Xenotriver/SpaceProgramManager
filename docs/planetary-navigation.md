# Planetary navigation (#6)

Accepted on 2026-12-12 at implementation commit `18f60e9` on
`codex/m65-planetary-navigation`.

## Earth data audit, 2026-12-12

**Decision: keep the authoritative bake.** The installed Res6 cells support
navigation and simulation. Faithful rendering of narrow islands requires
additional coastline geometry, now available as an optional presentation layer.
Changing zoom or re-running the current centroid bake cannot recover it.

Run `pipeline/.venv/Scripts/python pipeline/audit_earth_coast.py` from the repo
root with the real Earth cache present. The command reads local files only.
Use `--root` for another Earth folder and `--cache` for the source directory.
The check intentionally targets the #1 desert and salt flat baseline.

- Fingerprint: `earth`, region Res3, fine Res6, 41,162 regions,
  `generatedUtc=2026-12-12T12:55:33+00:00`. All 14,117,882 children are
  accounted for by unique parents, H3 child counts, offsets and tile headers.
- `fine.bin` SHA-256: `8C018828F2D6F4947A418F284013A33E8C6CE49143A964BDAD4409E0A10BE7B6`.
  The audit checks both sidecars against their metadata and all seven input
  archives against the size and SHA-256 pins in `pipeline/spm/fetch.py`.
  See [reproduction and licences](development.md#verify-earth-biomes-issue-1).
- Natural Earth 1:10m land, lakes, rivers and playas and RESOLVE 2017 zones
  are rasterised at 60 pixels/degree. ETOPO1 ice surface (one arcminute)
  and Blue Marble December 2004 colour are sampled at 16 pixels/degree
  for classification. Each H3 record stores just one biome and elevation.
  Inland water elevations are clamped to at most −5 m by the current pipeline.

### Florida controls

Coverage is the approximate planar area of the cell inside the source land
polygon, before subtracting lakes and rivers. It diagnoses mixed cells and
must never become a placement threshold. Coordinates live in the audit script.

| Site | Res3 / child ordinal | Baked biome | Metres | Land cover |
|---|---|---|---:|---:|
| Orlando | 591179502147600383 / 1 | Forest | 31 | 100% |
| Okeechobee | 591179708306030591 / 182 | Lake | −5 | 100% |
| Cape Canaveral, both points | 591179639586553855 / 197 | Ocean | 7 | 22.3% |
| Kennedy Space Center | 591179639586553855 / 204 | Shore | 5 | 94.6% |
| Key Largo | 591179227269693439 / 97 | Ocean | 1 | 12.4% |
| Marathon | 591169400384520191 / 124 | Ocean | 0 | 12.0% |
| Key West | 591169400384520191 / 288 | Ocean | −9 | 18.0% |
| Atlantic | 591179639586553855 / 311 | Ocean | −206 | 0% |

At 28.46°N, the source contains 80.54°W on land and 80.53°W at sea in the
same cell. All three Keys points lie on mapped land with offshore centroids.
The positive ocean sample and negative island sample rule out elevation sign
as a land mask. Before the relief fix, AreaView included bathymetry in the
relief range and sent water to the window minimum, exaggerating coastal cliffs.

## Coastal relief implemented on 2026-12-12

Area, colony and region terrain colours use a visual range. In a window
containing ocean, sea level is 0 m and negative land samples render at 0 m.
Inland-only windows use the lowest land sample as the base, or zero with no
land. Lakes and rivers sit at that base because their baked heights do not
reliably describe water surfaces. This approximation can change between
windows. All corners touching water stay at the base on both sides of the
edge. The area diorama scales the same centre and corner heights as the flat
view. Tile elevations, hover data, route costs and building rules are unchanged.

Headless Godot checks with real data, terrain overlay, 30 measured frames
and a 20 ms p95 budget gave the following results. The ranges compare raw
samples with the displayed surface in metres.

| Region | View | Raw | Surface | p95 |
|---|---|---|---|---|
| 591179639586553855 | Area iso | −1080…68 | 0…68 | 6.94 ms |
| 591179639586553855 | Management | −775…12 | 0…12 | 6.94 ms |
| 591169400384520191 | Area flat | −2780…427 | 0…427 | 6.67 ms |
| 591169400384520191 | Management | −1033…0 | 0…0 | 6.94 ms |

The coastal relief fix (`c15f47b`) passed manual visual inspection on
2026-12-12. The optional geometry below adds island and peninsula outlines.

## Geography provider and coastline rendering

1. `BodyWorld.Geography.Resolve` returns the parent, ordinal and stored
   record. Look up water kind through `BodyWorld.Biomes[record.BiomeCode]`.
   `Biomes` counts Res6 descendants for Res4/5 and breaks ties by lowest
   code. Res3 uses the manifest. Finer display detail keeps
   the Res6 identity. A window query takes a focus and a region selection
   policy, returns unique parent IDs in stable order and permits a later M7
   jurisdiction policy. No campaign mutations or settlement logic.
2. Globe and LOD share the focus. A click selects it. Only an explicit open
   action passes the same selection to Area/Diorama. Future landing, settlement
   and orbital planning tools can query the same authoritative coordinates.
3. The local map projects the globe's Res3 mesh behind the detailed window.
   A single zoom tier covers the viewport plus 16% of its width and height
   beyond each edge. Panning or zooming out triggers a window refresh when
   the remaining margin falls below 8%. Res3 parent bounds include children
   that extend across the edge. Only spare parents count toward the 96-entry
   history limit. On cold entry, biome meshes appear from the centre out.
   Existing meshes fade together once the replacement batch is ready.
   The closest zoom band retains Res6 with coastline geometry loaded.
   Otherwise Res7 children inherit the Res6 biome.

Run `pipeline/.venv/Scripts/python pipeline/bake_coast.py` against an existing
real Earth bake. It clips pinned Natural Earth 1:10m land polygons to nonpolar
Res6 cells in two-degree batches. Each little-endian record in `coast.bin`
contains a uint64 H3 ID, a uint32 triangle count and three float32 longitude,
latitude pairs in degrees per triangle. Two runs produced 119,421 mixed cells
and 18,354,036 bytes with identical SHA-256
`34AA978875810DE79F867C7483E42EADD7DEA262CBD5E4DF9AEB58A2B755FB03`.
The original tile hash above stayed unchanged. Godot checks the version,
bake fingerprint and source, tile and payload hashes in `coast.json`.
Missing or mismatched geometry falls back to the baked map.

Biome, Terrain and Imagery show sandy land over flat sea in mixed cells.
Lake and river cells keep their inland treatment. Buildings and Site Score
retain the authoritative cells. A visible island in an ocean-class cell
still cannot host a land building.

With `$env:SPM_REAL_EARTH='data/earth'`, run
`pipeline/.venv/Scripts/python -m unittest discover -s pipeline/tests`.
The real geometry test distinguishes both Cape points in one hex, finds
all three Keys and Kennedy on land, and checks that Orlando, Okeechobee
and the Atlantic control have no patches.

## Continuous colour on the globe and in Visual LOD

The globe's overlay selection carries into LOD. Tab toggles between biomes
and surface imagery. Real imagery bakes supply a north-up, east-positive
0–360° raster shared by both views. The globe shader normalises interpolated
body coordinates. The local map reverses the gnomonic projection per pixel.
Both sample the same mipmapped texture, wrapping longitude and its derivatives
and clamping latitude to the polar pixel centres. Biome meshes load in the
background. Without a valid raster, the globe uses regional imagery means
when available and the local map falls back to biomes.

Imagery shows just the hovered Res3 outline. Both projections pick the Res3
polygon under the pointer. The locked selection survives pointer movement
and Tab, and Enter or A opens it. Biome mode keeps its H3 fills and lock outline.

Earth uses NASA Blue Marble December 2004 with shaded relief and bathymetry.
The default 7920 × 3960 raster softens at high zoom. Thin islands can differ
from the Natural Earth outlines in biome mode. In a 1600 × 900 capture of
Florida at 18.9×, the first frame showed imagery with no initial mesh builds.

## Navigation checks

From the repo root, set `$godot` as in [development](development.md).
Run once with real data and again with `SPM_DATA` pointing to the parent
of a synthetic Earth bake. Optional imagery and fluid files may be absent.

```powershell
$common = @('--body=earth','--nosave','--region=591179639586553855','--frame-budget=20','--frames=180')
& $godot --headless --path Game -- @common --view=globe --smoke-navigation
& $godot --headless --path Game -- @common --lod --lod-zoom=32 --smoke-navigation
& $godot --headless --path Game -- @common --lod --lod-zoom=8 --lod-sweep=1.5
& $godot --headless --path Game -- @common --lod --lod-zoom=23.4 --lod-stress=1.5
```

During fixed-zoom drag tests, check the cumulative `coverageMisses` counter.
It samples a 9 by 5 grid once per second, extending 5% past the viewport.
Each sampled H3 child should have an active parent at the requested resolution.

The click must leave campaign selection unchanged until Enter. The area must
match the provider's 7/19/37-region windows at the Cape and switch to isometric.
The sweep traverses all five tiers. Each run gates p95 at 20 ms after 12 warmup
frames. In the 480-frame full-viewport follow-up at Florida region
`591179089830739967`, headless p95 was 7.26 ms while panning at 23.4×,
8.33 ms at 4.5× and 11.67 ms during the zoom sweep. Both drag runs
reported zero sampled coverage misses. The 1600×900 render at 23.4×
included 180 parents with overscan.

Earlier measurements before viewport expansion, in ms, with coastline detail on real Earth:

| Input | Globe → Area p95 | LOD → Area p95 | Zoom sweep p95 |
|---|---:|---:|---:|
| Real | 6.90 | 6.94 | 8.33 |
| Synthetic | 6.94 | 6.94 | 11.98 |

These headless frame times exclude synchronous setup. Click plus hover took
20–22 ms, opening the preloaded window 4–6 ms and the three consecutive
resizes together 502–546 ms. These timings do not establish GPU performance.

## Administrative area checks (M7.C10)

Use a synthetic Earth bake with imagery and fluid sidecars. The smoke creates
staffed offices in memory using the normal campaign upgrade and hiring APIs.
It opens the district via D, visits a local office with L when available,
returns with D and pauses and resumes HQ. It verifies the union against the
provider window, checks office states and rejects any geometry reload during
the outage. A geometry log line times AreaView.Load, including tile reads,
projection, shared corners, terrain shading and mesh setup. Screen caches,
the first draw and office creation are outside that timer.

```powershell
$district = @('--body=earth','--fresh','--nosave','--region=590500691156402175',
    '--view=area','--overlay=terrain','--frame-budget=20','--frames=180')
foreach ($projection in 'flat','iso') {
    foreach ($rings in 2,3,4,6) {
        & $godot --headless --path Game -- @district "--projection=$projection" "--smoke-district=$rings"
        if ($LASTEXITCODE) { throw "District check failed for $projection at $rings rings" }
    }
}
& $godot --headless --path Game -- @district --projection=iso --smoke-district=5 --district-outage
```

One Linux cloud run with two CPU cores, Godot 4.7.2 .NET, Debug build,
12 warmup frames and 180 forced redraws per process gave the following
results. Load columns show the first district load after the initial
geographic view. Each process runs one projection.

| Regions | Fine hexes | Offices | Flat load (ms) | Iso load (ms) | Flat p95 (ms) | Iso p95 (ms) |
|---:|---:|---:|---:|---:|---:|---:|
| 19 | 6,517 | 1 | 214 | 342 | 8.33 | 7.58 |
| 37 | 12,691 | 13 | 382 | 429 | 8.11 | 7.14 |
| 61 | 20,923 | 31 | 610 | 777 | 11.11 | 8.33 |
| 127 | 43,561 | 85 | 2,480 | 2,041 | 14.91 | 16.67 |

All eight runs met the existing 20 ms p95 gate. The 127-region flat and
iso cases initially measured 61.09 and 41.67 ms p95 over 60 frames before
caching the grid mesh and river strokes. Short runs under concurrent load
still showed spikes. The frame gate measures steady redraw with the
simulation clock held fixed. It does not measure GPU performance, pan/zoom,
tick throughput or end-to-end entry latency. First entry can visibly stall
for large districts. Prioritize reusing projected tiles and moving preparation
off the main thread if these stalls affect play. Very distant sites still
share a single tangent plane.

The optional outage scenario uses a narrow chain with four offices, breaks
one relay and appoints one delegate. On the fixture above it shows 28 unique
regions and all four map colours. Synthetic tiles exercise the biome fallback.
The real Natural Earth coast sidecar and its fine-cell classification checks
require the separate real bake described above.
