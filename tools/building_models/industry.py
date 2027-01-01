"""Modular plant recipes, in metres above the colony deck (glTF Y up)."""
from mesh import Model, paint

STEEL = paint("Graphite steel", (.10, .16, .21))
WHITE = paint("Ceramic cladding", (.83, .87, .87))
GOLD = paint("Sorter ochre", (.97, .53, .05))
BLUE = paint("Water blue", (.04, .39, .87))
TEAL = paint("Hydrogen teal", (.02, .75, .68))
RED = paint("Methane orange", (.93, .22, .05))
YELLOW = paint("Workshop yellow", (.97, .72, .07))
PURPLE = paint("Intake violet", (.52, .31, .87))


def sorter(m, add, lanes, stage):
    for x in lanes:
        if stage >= 2:
            for z in (-4, 0, 4):
                m.box(x, 1.37, z, 2.5, 1.5, .52, STEEL)
        if stage >= 3:
            add("hall_716afe79eb", x, .6, -4.7, (.92, 1.25, .6))
            add("conveyor_8bbda61380", x, 2, 1.9, (.85, .68, .93), turn=1)
        if stage >= 4:
            m.box(x, 5.34, -4.7, 4.9, .28, 6.1, GOLD)
            for dx in (-1.9, 1.9):
                m.box(x+dx, 2.15, 2, .22, .25, 7.7, GOLD)
        if stage == 5:
            add("freight_container_ecfc69c35d", x, .63, 7.4, (.85, .72, 1))
            add("vent_bank_e7dcda74c6", x, 5.48, -5, (.55, 1, 1.5))


def water_plant(m, add, lanes, stage):
    for x in lanes:
        if stage >= 2:
            m.box(x, .85, -4.8, 4.7, .48, 5.2, STEEL)
        if stage >= 3:
            add("settling_pool_77813a9e54", x, .63, 3.5, (.55, .8, .55))
            add("tank_d406956919", x, 1.08, -4.8, (.94, 1.2, .94))
        if stage >= 4:
            for dx in (-1.22, 1.22):
                add("pipeline_221a6bf4e0", x+dx, .62, -.7, (.85, .94, .89))
        if stage == 5:
            m.box(x, .8, 7.35, 4.6, .35, .9, BLUE)
            m.box(x, 6.68, -4.8, 2.1, .2, 2.1, BLUE)


def electrolyzer(m, add, lanes, stage):
    for x in lanes:
        if stage >= 2:
            m.box(x, 1, 0, 4.8, .8, 14, STEEL)
        if stage >= 3:
            for i in range(9):
                m.box(x, 3.08, -3.2+i*.8, 4, 3.4, .58, WHITE if i % 2 else TEAL)
        if stage >= 4:
            for z in (-5.35, 5.35):
                add("tank_d406956919", x, 1.4, z, (.75, 1.35 if z < 0 else .9, .75))
        if stage == 5:
            for dx in (-1.32, 1.32):
                m.beam((x+dx, 4.88, -4.4), (x+dx, 4.88, 4.4), .27, STEEL)
                m.box(x+dx, 4.9, 0, .15, .12, 6.7, TEAL)


def synthesis(m, add, lanes, stage):
    for x in lanes:
        if stage >= 2:
            m.box(x, .85, -3.9, 5.1, .48, 5.1, STEEL)
        if stage >= 3:
            add("tank_c20c7c2aba", x, 1.08, -3.9, (.77, 1 if x == 0 else .8, .77))
        if stage >= 4:
            add("furnace_78d70d035d", x, .65, 4.4, (.84, 1, .84))
            add("pipeline_d7a84719d3", x, .6, .7, (1, 1.2, 1.42))
        if stage == 5:
            for dx in (-1.65, 1.65):
                m.box(x+dx, 3.26, -.8, .32, 5.25, .32, RED)
                m.beam((x+dx, 5.84, -3.9), (x+dx, 5.84, -.8), .32, RED)


def workshop(m, add, lanes, stage):
    width = 5.6 * len(lanes)
    if stage >= 2:
        for x in lanes:
            for dx in (-2.52, 2.52):
                m.box(x+dx, 3, 0, .32, 4.8, 9.2, STEEL)
            m.box(x, 5.28, 0, 5.2, .32, 9.2, YELLOW)
    if stage >= 3:
        add("hall_9368980027", 0, .6, 0, (width/11.28, .81, .61))
    if stage >= 4:
        for x in lanes:
            add("shutter_e983c681ca", x, .6, 5, (.86, 1.15, 1))
            add("factory_skylight_7f9ec7bd59", x, 5.71, 0, (.45, .8, 1.6))
    if stage == 5:
        for x in lanes:
            m.box(x, 4.67, 5, 4.7, .49, .31, YELLOW)
            add("freight_container_5a919ed6df", x, .63, -7, (.9, .85, 1))
        add("crane_5905a445d0", 0, .62, 7.4, (1, .68, width/17), turn=1)


def atmospheric_co2_collector(m, add, lanes, stage):
    for x in lanes:
        if stage >= 2:
            m.box(x, 1, 0, 5.25, .8, 12, STEEL)
        if stage >= 3:
            add("hall_716afe79eb", x, 1.4, 0, (1, 1.05, 1.15))
        if stage >= 4:
            for z in (-2.8, 2.8):
                add("fan_eb3e8e7389", x, 5.36, z)
        if stage == 5:
            for z in (-6.2, 6.2):
                m.box(x, 3.15, z, 4.9, 3.3, .46, PURPLE)
                for i in range(6):
                    m.box(x, 2+i*.46, z*1.04, 4.4, .21, .24, STEEL)


FAMILIES = (sorter, water_plant, electrolyzer, synthesis, workshop, atmospheric_co2_collector)
SIZES = {"_small": [0], "": [-3, 3], "_large": [-5.6, 0, 5.6]}


def plant(parts, recipe, lanes, stage):
    m = Model()

    def add(component, x, y, z, scale=(1, 1, 1), turn=0):
        m.add(parts / (component + ".glb"), (x, y, z), scale=scale, turn=turn)

    add("hex_deck", 0, 0, 0)
    for x in lanes:
        m.box(x, .63, 0, 5.35, .08, 16.4, STEEL)
    recipe(m, add, lanes, stage)
    return m
