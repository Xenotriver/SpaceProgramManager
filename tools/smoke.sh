#!/usr/bin/env bash
set -euo pipefail
trap 'echo "Failed at line $LINENO: $BASH_COMMAND" >&2' ERR
: "${RUNNER_TEMP:?set a fresh scratch directory}"
"$GODOT_BIN" --version
"$GODOT_BIN" --headless --path Game --quit-after 120 res://ModelLab.tscn -- --check-buildings \
  | tee "$RUNNER_TEMP/spm-ci-buildings.log"
grep -q 'Building assets: .* variants passed' "$RUNNER_TEMP/spm-ci-buildings.log"
run_smoke() {
  local body="$1"
  local label="$2"
  shift 2
  local slot="$RUNNER_TEMP/spm-ci-$label"
  mkdir -p "$slot"
  "$GODOT_BIN" --headless --path Game -- \
    "--body=$body" "--save=$slot" --nosave --fresh \
    "$@" --frame-budget=20 --frames=30 2>&1 \
    | tee "$RUNNER_TEMP/spm-ci-$label.log"
}

# True-colour coverage on every M4.5 view for both bodies.
run_smoke moon moon-globe-color --view=globe --overlay=color
run_smoke moon moon-region-color --view=region --region=589971619905011711 --overlay=color
run_smoke moon moon-management-color --view=management --region=589971619905011711 --overlay=color
run_smoke mars mars-globe-color --view=globe --overlay=color
run_smoke mars mars-region-color --view=region --region=589971619905011711 --overlay=color
run_smoke mars mars-management-color --view=management --region=589971619905011711 --overlay=color

# Synthetic imagery supplies regional colour means to the globe mesh.
grep -Fq 'globe cell colours: regional means' "$RUNNER_TEMP/spm-ci-moon-globe-color.log"
grep -Fq 'globe cell colours: regional means' "$RUNNER_TEMP/spm-ci-mars-globe-color.log"

# Analytical fallback and unchanged site/grid coverage.
run_smoke moon moon-globe-biome --view=globe --overlay=biome
run_smoke moon moon-region-biome --view=region --region=589971619905011711 --overlay=biome
run_smoke moon moon-site --view=site --region=589971619905011711 --hex=0
run_smoke mars mars-globe-biome --view=globe --overlay=biome
run_smoke mars mars-region-biome --view=region --region=589971619905011711 --overlay=biome

# Toggling back must rebuild the mesh with biome colours.
grep -q 'globe cell colours: biome' "$RUNNER_TEMP/spm-ci-moon-globe-biome.log"
grep -q 'globe cell colours: biome' "$RUNNER_TEMP/spm-ci-mars-globe-biome.log"

# M5 C1 tech screen.
run_smoke moon moon-tech --tech

# M5 C2 area view and rover fleet screens.
run_smoke moon moon-area --view=area
run_smoke mars mars-area --view=area
run_smoke moon moon-fleet --view=area --fleet

# Area-first navigation: slope automation hook.
run_smoke moon moon-area-slope --region=589971619905011711 --slope

# Persistent two-ring area window and mapped mouse actions.
run_smoke moon moon-area-window --view=area --region=589971619905011711
grep -q 'area: 19 regions · 6517 hexes' "$RUNNER_TEMP/spm-ci-moon-area-window.log"
run_smoke moon moon-area-drill --view=area --region=589971619905011711 --drill=589971619905011711
grep -q 'area region left-click: 589971619905011711 → region view' "$RUNNER_TEMP/spm-ci-moon-area-drill.log"
grep -q 'frame budget: Moon Region' "$RUNNER_TEMP/spm-ci-moon-area-drill.log"
run_smoke moon moon-area-recenter --view=area --region=589971619905011711 --recenter=590241962326491135
grep -q 'area region right-click: 590241962326491135 → recentre window' "$RUNNER_TEMP/spm-ci-moon-area-recenter.log"
run_smoke moon moon-region-click-site --view=region --region=589971619905011711 --click-hex=0
grep -q 'region hex left-click: 0' "$RUNNER_TEMP/spm-ci-moon-region-click-site.log"
grep -q 'site view: hex 0' "$RUNNER_TEMP/spm-ci-moon-region-click-site.log"
run_smoke moon moon-move-screen --view=area --move-screen
grep -q 'move screen: choose unit' "$RUNNER_TEMP/spm-ci-moon-move-screen.log"

# One persistent isometric yaw is applied to both isometric views.
run_smoke moon moon-area-iso-yaw --view=area --region=589971619905011711 --projection=iso --rot=120
grep -q '^area camera: 120°' "$RUNNER_TEMP/spm-ci-moon-area-iso-yaw.log"
run_smoke moon moon-management-yaw --view=management --region=589971619905011711 --rot=120
grep -q '^camera: 120°' "$RUNNER_TEMP/spm-ci-moon-management-yaw.log"
grep -q '^area camera: 120°' "$RUNNER_TEMP/spm-ci-moon-management-yaw.log"

# Area-first navigation: isometric diorama overlays.
run_smoke moon moon-area-iso --view=area --region=589971619905011711 --projection=iso
run_smoke moon moon-area-iso-terrain --view=area --region=589971619905011711 --projection=iso --overlay=terrain
run_smoke moon moon-area-iso-score --view=area --region=589971619905011711 --projection=iso --overlay=score
run_smoke moon moon-area-iso-buildings --view=area --region=589971619905011711 --projection=iso --overlay=buildings
run_smoke moon moon-area-iso-color --view=area --region=589971619905011711 --projection=iso --overlay=color

# M5 C3 missions: contract offers and event choices on both bodies.
run_smoke moon moon-missions --missions
run_smoke mars mars-missions --missions
grep -q 'missions: offers=xlr11_research_order' "$RUNNER_TEMP/spm-ci-moon-missions.log"

# M5 C4 maintenance: failure list and repair actions on both bodies.
run_smoke moon moon-maintenance --maintenance
run_smoke mars mars-maintenance --maintenance

# M6 C1 hardware designer: both liquid and solid parameter-to-outcome paths.
run_smoke moon moon-hardware --hardware
grep -q 'hardware designer: architecture=PressureFed' "$RUNNER_TEMP/spm-ci-moon-hardware.log"
run_smoke moon moon-hardware-solid --hardware --hardware-preset=solid
grep -q 'hardware designer: architecture=SolidMotor' "$RUNNER_TEMP/spm-ci-moon-hardware-solid.log"

# M6 C2 hardware TEST: deterministic transient run marker.
run_smoke moon moon-hardware-test --hardware --hardware-test
grep -q 'hardware test: outcome=' "$RUNNER_TEMP/spm-ci-moon-hardware-test.log"
grep -Fq 'hardware test odds: nominal=83.6 % anomaly=13.2 % rud=3.2 %' "$RUNNER_TEMP/spm-ci-moon-hardware-test.log"

# M6 C3 thrust curve editor: transient curve preset marker.
run_smoke moon moon-hardware-curve --hardware --hardware-curve=taper
grep -q 'hardware curve: preset=taper' "$RUNNER_TEMP/spm-ci-moon-hardware-curve.log"

# M6 C4b: load a clustered preset and resume a paid factory order across launches.
# Founding inventory is physically on Earth in v10, so this persistent
# production smoke runs there and checks the local v7 body shard.
run_smoke moon moon-hardware-preset --hardware --hardware-preset=xlr11_rmi6000c4 --hardware-test
grep -q 'hardware preset: id=xlr11_rmi6000c4 chambers=4 stylized=false' "$RUNNER_TEMP/spm-ci-moon-hardware-preset.log"
grep -q 'hardware test flag: code=FEED_LIMIT .* rud=0.0pp range=' "$RUNNER_TEMP/spm-ci-moon-hardware-preset.log"
run_smoke earth earth-freight --smoke-freight
grep -q 'freight map: reciprocal routes and stable flight' "$RUNNER_TEMP/spm-ci-earth-freight.log"
run_smoke earth earth-logistics --view=site --region=590500691156402175 --hex=61 --smoke-logistics
grep -q 'logistics: delayed delivery resumed' "$RUNNER_TEMP/spm-ci-earth-logistics.log"
run_smoke earth earth-supply --view=site --region=590500691156402175 --hex=61 --supply --supply-ledger
grep -q 'supply: earth' "$RUNNER_TEMP/spm-ci-earth-supply.log"
grep -q 'supply ledger: earth metals' "$RUNNER_TEMP/spm-ci-earth-supply.log"
run_smoke mars mars-geology --view=site --region=589971619905011711 --hex=61 --supply --smoke-geology
grep -q 'geology: 343 cells · Orbital' "$RUNNER_TEMP/spm-ci-mars-geology.log"
run_smoke mars mars-collector --free-build --view=site --region=589971619905011711 --hex=61 \
  --place=0,0,atmospheric_co2_collector --advance=0.25 --supply --smoke-geology
grep -q 'Placed Atmospheric CO₂ Collector' "$RUNNER_TEMP/spm-ci-mars-collector.log"
grep -q '1 idled' "$RUNNER_TEMP/spm-ci-mars-collector.log"
run_smoke mars mars-layouts --free-build --view=site --region=589971619905011711 --hex=61 \
  --place=-1,0,workshop,small --place=0,0,workshop,medium --place=1,0,workshop,large
for layout in Small Medium Large; do
  grep -q "Placed Component Workshop .*layout $layout" "$RUNNER_TEMP/spm-ci-mars-layouts.log"
done
run_smoke earth earth-power --view=site --region=590500691156402175 --hex=61 \
  --place=0,0,storage_warehouse --advance=72 --supply --smoke-power
grep -q 'power: selected overloaded line' "$RUNNER_TEMP/spm-ci-earth-power.log"
factory_slot="$RUNNER_TEMP/spm-ci-factory-slot"
"$GODOT_BIN" --headless --path Game -- --body=earth "--save=$factory_slot" --fresh \
  --view=site --region=590500691156402175 --hex=61 \
  --place=0,0,engine_factory --place=1,0,solar_array_small --advance=24 \
  --factory-tool=xlr11_rmi6000c4 --factory-queue=xlr11_rmi6000c4 --factory-work=6 --frame-budget=20 --frames=30 2>&1 \
  | tee "$RUNNER_TEMP/spm-ci-factory-queued.log"
grep -q 'engine factories: count=1 queued=1 inventory=none' "$RUNNER_TEMP/spm-ci-factory-queued.log"
"$GODOT_BIN" --headless --path Game -- --body=earth "--save=$factory_slot" \
  --view=site --region=590500691156402175 --hex=61 \
  --factories --factory-work=6 --frame-budget=20 --frames=30 2>&1 \
  | tee "$RUNNER_TEMP/spm-ci-factory-reloaded.log"
grep -q 'engine factories: count=1 queued=0 inventory=xlr11_rmi6000c4:1' "$RUNNER_TEMP/spm-ci-factory-reloaded.log"
"$GODOT_BIN" --headless --path Game -- --body=earth "--save=$factory_slot" \
  --view=site --region=590500691156402175 --hex=61 \
  --rockets --rocket-assemble=xlr11_rmi6000c4 --frame-budget=20 --frames=30 2>&1 \
  | tee "$RUNNER_TEMP/spm-ci-rocket-assembled.log"
grep -q 'rockets: total=1 ready=1 last-apogee-km=none' "$RUNNER_TEMP/spm-ci-rocket-assembled.log"
python -c "import json,pathlib,sys; root=pathlib.Path(sys.argv[1]); agency=json.loads((root/'campaign.json').read_text()); shard=root/'bodies'/agency['state']['generationId'].replace('-','')/'earth'/'campaign.json'; body=json.loads(shard.read_text()); assert agency['version']==10 and agency['state']['riverDataset'].startswith('1:') and body['version']==7 and len(body['rockets'])==1 and not body['engineInventory'] and not body['stockpile'] and not agency['state']['bodies']['earth']['engineInventory'] and agency['state']['bodies']['earth']['depot']['hex']" "$factory_slot"

# Earth water, fluid overlay and barge/port coverage.
run_smoke earth earth-globe-color --view=globe --overlay=color
grep -Fq 'globe cell colours: regional means' "$RUNNER_TEMP/spm-ci-earth-globe-color.log"
run_smoke earth earth-region-color --view=region --region=590241962326491135 --overlay=color
run_smoke earth earth-region-biome --view=region --region=590231860563410943 --overlay=biome
run_smoke earth earth-management --view=management --region=590500691156402175 --overlay=color
run_smoke earth earth-area --view=area --region=590500691156402175
run_smoke earth earth-area-iso --view=area --region=590500691156402175 --projection=iso
run_smoke earth earth-fleet --view=area --fleet
run_smoke earth earth-hydrology --view=region --region=590516153038667775 --overlay=hydrology
run_smoke earth earth-crossing --view=site --region=590516153038667775 --hex=316 --active=bridge_low --place=0,-3 --place=-3,0
grep -Fq "Placed Low Bridge" "$RUNNER_TEMP/spm-ci-earth-crossing.log"

# M6.5: run the site overlay and timed fine-cell routing together.
for body in moon mars earth; do
  region=589971619905011711
  if [ "$body" = earth ]; then region=590500691156402175; fi
  run_smoke "$body" "$body-site-route" --view=region "--region=$region" --overlay=score --route=84,85
  grep -Fq 'site scores: 343 hexes' "$RUNNER_TEMP/spm-ci-$body-site-route.log"
  grep -Eq 'route: 84 -> 85 · [1-9][0-9]* legs' "$RUNNER_TEMP/spm-ci-$body-site-route.log"
done

# M6 agency flight centre and offline lunar trajectory preview.
run_smoke earth earth-mission-assembly --flight-control=assembly
grep -q 'flight control: body=earth' "$RUNNER_TEMP/spm-ci-earth-mission-assembly.log"
run_smoke earth earth-mission-flight --flight-control=flight
grep -q 'flight control: body=earth' "$RUNNER_TEMP/spm-ci-earth-mission-flight.log"
run_smoke earth earth-moon-window --flight-control=flight --moon-window
grep -q 'moon window: launch=' "$RUNNER_TEMP/spm-ci-earth-moon-window.log"
grep -q 'moon approach: close=' "$RUNNER_TEMP/spm-ci-earth-moon-window.log"

# Orbital ground-track map uses the active body's baked surface.
for body in earth moon mars; do
  run_smoke "$body" "$body-orbit-map" --orbit-map
  grep -q "orbit map texture: body=$body pixels=512x256 source=imagery" \
    "$RUNNER_TEMP/spm-ci-$body-orbit-map.log"
done
