# M7.C15 Earth waterways

## Enable a new campaign

Run `python pipeline/bake_rivers.py --out data/earth` after baking Earth.
Use the same directory as the existing manifest and add `--synthetic` for
a synthetic bake. This reads the pinned Natural Earth river centre lines
and leaves the tile bake intact. Keep both generated files locally.
An existing campaign continues using its original water rules.

Tab cycles to Hydrology in Area, Region and Colony. The legend reports
nominal width, depth and access. These are gameplay classes derived from
Natural Earth scale ranks. They do not measure a specific reach.

| Class | Rank | Width (m) | Depth (m) | Rover | Barge | Bridge cost and duration |
|---|---|---:|---:|---|---|---:|
| I | 9–12 | 50 | 0.3 | ford at 50% | no | ×1 |
| II | 7–8 | 150 | 0.7 | ford at 25% | no | ×1.5 |
| III | 5–6 | 350 | 2 | bridge | yes | ×2 |
| IV | 3–4 | 750 | 4 | bridge | yes | ×3 |
| V | 0–2 | 1500 | 8 | bridge | yes | ×5 |

Intermittent rivers use I and canals use III. Override the defaults with
five positive values each for `--widths` and `--depths`. A barge needs
30 m of width, 1.5 m of depth and 5 m of overhead clearance. No seasonal
changes are modelled.

## Operations

* Open a site. Choose a bridge with comma or period, select a site on
  one bank, then select another site across the channel in the same or a
  neighbouring fine hex. Click the first anchor again to cancel. A low
  bridge costs 500,000 credits and 40 metals for 96 hours of work before
  scaling. It leaves 1 m clearance. A high bridge costs 1,500,000 credits
  and 100 metals for 240 hours and leaves 12 m. Hover before committing
  to check the scaled price and affected barge count.
* A bridge is one installation owned by the first bank. The far endpoint
  is reserved. Service or remove the bridge at the first anchor. Damage
  closes the road and collapse also blocks the channel. The simulation
  checks active routes, replans from the last safe node and notifies the
  player when a crossing becomes unavailable.
* Build a four-slot barge port on open lake or sea water or a navigable river
  bank. The water intake occupies a river bank or the outer ring facing
  a lake. It costs 250,000 credits, 15 metals and 5 electronics, takes
  48 hours, consumes 10 kW and supplies 10 water per hour to body stock.
* The Amphibian Mk I shares garage slots with land rovers. It costs
  750,000 credits, 35 metals and 15 electronics and travels at 10 km/h
  on level ground and 6.5 km/h in water. Select a unit in Area and click
  the destination bank or channel. Zoom in for precise placement.

## Data and limits

The sidecar stores an 80-byte little-endian profile header followed by
records keyed by H3 resolution 6. Each record has a uint64 cell ID and
uint32 payload length. Each part stores a byte class (zero for dry land),
uint32 triangle count and three float64 longitude/latitude pairs per
triangle in degrees. The largest dry component comes first. The reader
indexes offsets and loads geometry on demand. The JSON file carries
checksums, version, bake timestamp, cell count and simplified globe lines.
At junctions the widest class owns the overlap. Lakes and ocean use
existing baked cells. Sparse source lines can end short of a shoreline.
A low bridge blocks entry to the affected connected channel component
within its hex. Search is bounded at 50,000 expanded nodes. Local route
previews stay inside the selected region.

## Globe to LOD

Enable Visual LOD in Settings. Start a fresh Earth campaign with
`--body=earth --fresh --nosave --view=globe --yaw=-64 --pitch=45 --zoom=4`.
Zoom past 4.5× over the Danube and back out. Check both layers with Tab.
The same class IV and V lines should remain visible on imagery and coarse
biomes. At resolution 6, biome tiles replace the lines with channel triangles
as each tile fades in. Imagery retains the simplified lines at all zooms.

## Repeatable visual checks

Use a real Earth bake, a fresh unsaved campaign and the arguments below
after `-- --body=earth --fresh --nosave`. The bridge example places
construction orders. Add `--shot=<absolute PNG path>` for a capture.

| View | Arguments |
|---|---|
| Danube | `--region=590515740721807359 --view=region --overlay=hydrology` |
| Two banks | `--region=590515740721807359 --view=site --hex=153 --active=bridge_low --place=0,-2 --place=0,2 --place=2,0,river_water_intake --place=-2,0,barge_port` |
| Mississippi | `--region=590644521021210623 --view=management --overlay=hydrology` |
| Nile | `--region=591069069948485631 --view=area --overlay=hydrology --projection=flat` |
| Amazon | `--region=592416246570418175 --view=area --overlay=hydrology --projection=iso` |

## Cloud measurements

Godot 4.7.2 .NET headless, terrain overlay, administrative district,
12 warm-up frames and 180 measured frames. These are p95 milliseconds,
excluding initial geometry load. The real centre is 590515740721807359,
the synthetic centre is 590500691156402175. Use `--view=area`,
`--smoke-district=2` (or 3, 4, 6), `--frame-budget=20 --frames=180` and
the corresponding projection. Headless results do not measure GPU rendering.

| Regions | Real flat | Real iso | Synthetic flat | Synthetic iso |
|---:|---:|---:|---:|---:|
| 19 | 7.56 | 8.33 | 6.94 | 6.94 |
| 37 | 8.33 | 6.94 | 6.94 | 7.78 |
| 61 | 6.94 | 6.94 | 6.94 | 6.94 |
| 127 | 15.85 | 8.33 | 7.41 | 6.94 |
