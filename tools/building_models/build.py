"""Run with blender -b --factory-startup --python-exit-code 1 -P tools/building_models/build.py."""
from pathlib import Path
import json
import re
import sys
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

sys.path.insert(0, str(Path(__file__).parent))
from mesh import Model, paint, read, simplify
from industry import FAMILIES, SIZES, plant

ROOT = Path(__file__).resolve().parents[2]
KIT = ROOT / "Solar System Colonies"
ASSETS = KIT / "assets"
PARTS = KIT / "components"
OUTPUT = ROOT / "Game/Models/Buildings.zip"

AMBER = paint("Site yellow", (1, .49, .025))
IRON = paint("Scaffold", (.18, .28, .36))
DARK = paint("Rubber", (.025, .04, .055))
RED = paint("Primer", (.88, .105, .02))
WHITE = paint("Reflector", (.89, .93, .95))


def barrier(m, x, y, z, width=4):
    for sign in (-1, 1):
        u = x + sign * .38 * width
        m.box(u, y+.11, z, .54, .22, .82, DARK)
        m.box(u, y+.68, z, .19, 1.15, .19, IRON)
        m.box(u, y+1.31, z, .26, .21, .26, RED)
    m.box(x, y+.81, z, width, .72, .24, AMBER)
    for i in range(-2, 3):
        u = x + i * width * .18
        m.beam((u-.17, y+.49, z), (u+.17, y+1.13, z), .27, DARK, .28)


def supplies(m, x, y, z):
    for i in range(3):
        u = x + (i-1)*3.25
        m.box(u, y+.12, z, 3, .24, 2.1, IRON)
        m.box(u, y+.93, z, 2.94, 1.42, 2, RED if i != 1 else AMBER)
        for side in (-1, 1):
            m.box(u+side*.96, y+.91, z, .18, 1.53, 2.06, DARK)
        m.box(u, y+1.05, z+1.01, .85, .36, .05, WHITE)
    for i in range(4):
        m.box(x, y+.21, z-1.6-i*.61, 8, .42, .48, IRON)


def hoist(m, x, y, z, height):
    # A mobile lattice jib stands just inside the work deck, clear of the ports.
    m.box(x, y+.3, z, 2.1, .6, 2.1, DARK)
    for i in (-1, 1):
        for j in (-1, 1):
            m.box(x+i*.61, y+height/2, z+j*.61, .24, height, .24, AMBER)
    steps = max(2, round(height/1.9))
    for i in range(steps):
        a, b = y+height*i/steps, y+height*(i+1)/steps
        s = (-1)**i * .61
        for side in (-.61, .61):
            m.beam((x+s, a, z+side), (x-s, b, z+side), .18, IRON)
            m.beam((x+side, a, z+s), (x+side, b, z-s), .18, IRON)
    y += height
    m.box(x, y, z, 2, .54, 2, RED)
    m.box(x-1, y+1, z, 1.56, 1.61, 1.7, AMBER)
    m.box(x-1, y+1.24, z, 1.64, .69, 1.78, DARK)
    m.box(x-3, y+2, z, 11, .56, .88, AMBER)
    m.box(x+1.56, y+1.37, z, 1.59, 1.06, 1.61, IRON)
    m.box(x, y+3, z, .46, 3, .46, RED)
    for tip in (-8.4, 2.4):
        m.beam((x, y+4.4, z), (x+tip, y+2.1, z), .14, DARK)
    m.box(x-7, y+.2, z, .105, 3.2, .105, DARK)
    m.box(x-7, y-1.38, z, .65, .71, .58, RED)


def skeleton(m, path, position):
    # Temporary steel bays follow the actual footprint and height of each hall.
    points = [p for _, _, vertices, _ in read(path)[0] for p in vertices]
    x, y, z = position
    w, h, d = (max(row)-min(row) for row in zip(*points))
    a, b = x-w*.45, x+w*.45
    c, e = z-d*.45, z+d*.45
    top = y + h*.81
    for u in (a, b):
        for v in (c, e):
            m.beam((u, y, v), (u, top, v), .39, IRON)
        m.beam((u, top, c), (u, top, e), .33, RED)
        m.beam((u, y, c), (u, top, e), .24, IRON)
    for v in (c, z, e):
        m.beam((a, top, v), (b, top, v), .33, IRON)
    m.beam((a, y, c), (b, top, c), .29, IRON)


def scaffold(m, x, y, z):
    # Inspection platform and safety rails stay up during final fit-out.
    for dx in (-.74, .74):
        for dz in (-2, 2):
            m.box(x+dx, y+2.55, z+dz, .2, 5.1, .2, AMBER)
        for level in (0, 2):
            m.beam((x+dx, y+level, z-2), (x+dx, y+level+2, z+2), .17, IRON)
            m.beam((x+dx, y+level, z+2), (x+dx, y+level+2, z-2), .17, IRON)
        m.box(x+dx, y+5, z, .18, .24, 4.2, AMBER)
    m.box(x, y+2, z, 1.7, .22, 4.25, IRON)
    m.box(x, y+4, z, 1.8, .32, 4.36, RED)
    for side in (-2, 2):
        m.box(x, y+5, z+side, 1.66, .22, .18, AMBER)


# Earliest installation stage of independent subassemblies. The original, fully
# furnished GLB takes over at completion, including glazing and final equipment.
ORDER = {
    1: "hex_deck foundation pier bridge_piers abutment",
    2: "access panels atrium irrigation_hub habitat_core launch_foot relay_foot "
       "regolith_pit ice_bed lab_core trench_floor pier_access",
    3: "hall tank settling_pool furnace fuel_cylinder wheel_support conveyor "
       "residential_wing habitat_sector farm_sector launch_mount bridge_deck",
    4: "geodesic_frame civic_cupola lab_dome vent_bank pipeline shutter smoke_stack "
       "warehouse_roof_strip hangar_roof factory_skylight control_windows fan roof_window "
       "dish ice_drill guardrail crane deck_stripes launch_cap relay_cap service_arm",
    5: "glazing civic_trim civic_mast quarters_trim relay_spire relay_antennas "
       "crosshead freight_container rover deck_beacons bucket_wheel truss",
}
FIRST = {part: stage for stage, names in ORDER.items() for part in names.split()}


def assemble(m, name, stage):
    recipe = json.loads((PARTS / "assemblies" / f"{name}.json").read_text())
    for item in recipe["parts"]:
        path = PARTS / item["component"]
        part = re.sub(r"_[a-f0-9]{10}$", "", path.stem)
        pos = item["translation"]
        x, y, z = pos
        if part in ("launch_white", "launch_orange", "relay_white", "relay_orange"):
            first = 2 if y < 8 else 3 if y < 16 else 4
        elif part in ("rtg_bank", "trench_wall", "solar_panel", "cargo_container"):
            first = 3 if x < 0 else 4
            if part == "rtg_bank" and x == 0:
                first = 2
            if part == "solar_panel" and 2 <= stage < first:
                for side in (-1, 1):
                    u = x+side*(3.26 if name.endswith("large") else 2.24)
                    m.box(u, 1.96, z, .34, 2.82, .45, IRON)
                    m.beam((u, 1.8, z), (u, 4.2, z-2), .23, DARK)
        elif part == "dish" and name == "telescope_array":
            first = 2 if z < 0 else 3 if x < 0 else 4
        elif part == "tank" and name == "cryogenic_tank_farm":
            first = 2 if z < 0 else 3
        elif part == "fuel_cylinder":
            first = 2
        elif part == "settling_pool":
            first = 2
        elif part == "hall" and y > 4:
            first = 4
        elif part == "landing_surface":
            if stage > 1:
                m.add(path, pos)
                m.trim((0, 0, .94, 1.105, 1.16)[stage], IRON)
            continue
        else:
            first = FIRST[part]
        if stage >= first:
            m.add(path, pos)
        elif part == "hall" and stage == first-1:
            skeleton(m, path, pos)


def construction(source, stage):
    name = source.stem
    m = Model()
    if name.startswith("bridge_"):
        assemble(m, name, stage)
        high = 7.4 if "high" in name else 2.4
        low = .2 if name.endswith("end") else high
        if stage == 2:
            for x in (-2.85, 2.85):
                m.beam((x, low-.65, 16), (x, high-.65, -16), .85, IRON)
        if stage >= 3:
            barrier(m, 0, (high+low)/2, 0)
            if stage == 3:
                barrier(m, 0, (high+low)/2+(high-low)/4, -8)
        return m
    if name in ("airlock", "connector", "straight", "bend-60") or name.startswith("junction-"):
        m.add(source)
        offset = -1.75 if name in ("airlock", "connector") else 0
        m.trim(offset + (0, .52, 1.47, 2.82, 3.43)[stage], IRON)
        if name.startswith("junction-") or name == "bend-60":
            m.box(0, .13, 0, 4.5, .26, 4.5, IRON)
        barrier(m, 1.85 if offset else 0, offset+.12, 1.86, 2.62)
        return m
    if name == "industrial":
        m.add(source)
        base = (0, .79, 3.04, 5.85, 7.12)[stage]
        m.trim(base, IRON)
        barrier(m, 0, base, 6)
        if stage < 3:
            supplies(m, 0, base, 0)
        return m
    if name == "city":
        m.add(source)
        m.trim((0, .65, 3.1, 7.6, 13.5)[stage], IRON)
    elif name in ("habitat", "habitat-five"):
        m.add(ASSETS / "colony/habitat-base.glb",
              include=lambda node, _: node == "Foundation" or (node == "Habitat" and stage >= 2)
              or (node == "Geodesic frame" and stage >= 4))
        if stage >= 3:
            m.add(source, include=lambda node, _: node.startswith(("Airlock_", "Connector_")))
    else:
        assemble(m, name, stage)

    dome = name in ("habitat", "habitat-five", "habitat-base", "hydroponics", "living-quarters", "som")
    base = {"offshore_pad": 4, "river_water_intake": 2, "barge_port": 1.8}.get(name, 2.21 if dome else .62)
    if stage == 1:
        supplies(m, 0, base, -3 if name in ("barge_port", "river_water_intake") else 1)
    if stage in (2, 3):
        height = {"launch_tower": 9, "comms_relay": 9, "launch_hangar": 12,
                  "offshore_pad": 9, "city": 8, "smelter": 8, "cryogenic_tank_farm": 11,
                  "launch_fuel": 10, "telescope_array": 10}.get(name, 5.5)
        x, z = {"barge_port": (8, 5), "river_water_intake": (7.9, -5),
                "offshore_pad": (9.5, 3)}.get(name, (11, -2))
        hoist(m, x, base, z, height + (3 if stage == 3 else 0))
    if stage == 4 and not dome and name != "city":
        x, z = {"barge_port": (8, 5), "river_water_intake": (7.9, -5),
                "offshore_pad": (9.5, 3)}.get(name, (11.85, 0))
        scaffold(m, x, base, z)
    x, z = {"barge_port": (8, 9.5), "river_water_intake": (5, -9.8),
            "offshore_pad": (0, 10), "city": (0, 11)}.get(name, (0, 10.55))
    barrier(m, x, base, z)
    if stage < 4 and name not in ("barge_port", "river_water_intake"):
        barrier(m, -x, base, -z)
    return m


def relay(source, tier):
    # Keep narrow aerials connected at pin scale. The full-detail tower uses
    # separate braces, floors and antennas which collapse independently.
    m = Model()
    m.add(source, include=lambda node, _: not node.startswith("relay_"))
    original = m.bm
    m.bm = simplify(original, tier)
    original.free()
    m.box(0, .85, 0, 4.4, .55, 4.4, IRON)
    for sign in (-1, 1):
        for side in (-1, 1):
            m.box(sign*1.72, 11, side*1.72, .54, 20, .54, WHITE if sign*side > 0 else RED)
        if tier == 2:
            for i in range(5):
                x, y = (-1)**i * 1.72, 1 + 4*i
                m.beam((x, y, sign*1.72), (-x, y+4, sign*1.72), .3, IRON)
                m.beam((sign*1.72, y, x), (sign*1.72, y+4, -x), .3, IRON)
    for y in (5, 13, 21):
        m.box(0, y, 0, 4.3, .46, 4.3, RED)
    m.box(0, 23.5, 0, .62, 5, .62, IRON)
    m.box(0, 26.4, 0, .81, .83, .81, RED)
    data = m.export(read(source)[1])
    m.bm.free()
    return data


def variants(source, stage):
    if stage < 5:
        model = construction(source, stage)
    else:
        model = Model()
        model.add(source)
    for tier, raw in enumerate(model.tiers(read(source)[1], source.stem.startswith("solar_array"))):
        suffix = (f"_stage{stage}" if stage < 5 else "") + (f"_LOD{tier}" if tier else "")
        filename = source.stem + suffix + ".glb"
        original = source.with_name(filename)
        if stage == 5 and source.stem == "comms_relay" and tier >= 2:
            raw = relay(source, tier)
        yield filename, original.read_bytes() if stage == 5 and original.exists() else raw


def plant_variants():
    # Keep all six connector transforms independent of the machinery layout.
    markers = read(ASSETS / "colony/smelter.glb")[1]
    assert len(markers) == 6
    for recipe in FAMILIES:
        for suffix, lanes in SIZES.items():
            name = recipe.__name__ + suffix
            for stage in range(1, 6):
                m = plant(PARTS, recipe, lanes, stage)
                if stage == 1:
                    supplies(m, 0, .68, 0)
                if stage in (2, 3):
                    hoist(m, 10.4, .62, -1, 8 if stage == 2 else 13)
                if stage == 4:
                    scaffold(m, 11, .62, 0)
                if stage < 5:
                    barrier(m, 0, .62, 10.4)
                for tier, raw in enumerate(m.tiers(markers)):
                    tail = (f"_stage{stage}" if stage < 5 else "") + (f"_LOD{tier}" if tier else "")
                    yield name + tail + ".glb", raw
            print(name, flush=True)


def main():
    sources = sorted(p for p in ASSETS.rglob("*.glb") if "_LOD" not in p.stem)
    assert sources and (PARTS / "assemblies").is_dir()
    with ZipFile(OUTPUT.with_suffix(".tmp"), "w") as archive:
        for source in sources:
            for stage in range(1, 6):
                for filename, raw in variants(source, stage):
                    archive.writestr(ZipInfo(filename), raw, compress_type=ZIP_DEFLATED, compresslevel=9)
            print(source.stem, flush=True)
        for filename, raw in plant_variants():
            archive.writestr(ZipInfo(filename), raw, compress_type=ZIP_DEFLATED, compresslevel=9)
        assert len(set(archive.namelist())) == len(archive.namelist())
        count = len(archive.namelist())
    OUTPUT.with_suffix(".tmp").replace(OUTPUT)
    print(f"{count//20} models, {count} GLBs in {OUTPUT}")


if __name__ == "__main__":
    main()
