"""Create a Blender reference scene per model from the embedded ZIP, without the source kit."""
from pathlib import Path
import math
import sys
import zipfile

import bpy
from mathutils import Quaternion, Vector

sys.path.insert(0, str(Path(__file__).parent))
from mesh import read

ROOT = Path(__file__).resolve().parents[2]
PLANTS_ONLY = "--plants" in sys.argv
OUT = ROOT / "output" / ("Industry.blend" if PLANTS_ONLY else "Buildings.blend")
OUT.parent.mkdir(exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
materials = {}


def material(spec):
    pbr = spec["pbrMetallicRoughness"]
    color = tuple(pbr["baseColorFactor"])
    key = spec["name"], color, pbr.get("metallicFactor", 1), pbr.get("roughnessFactor", 1)
    if key not in materials:
        mat = bpy.data.materials.new(key[0])
        mat.diffuse_color, mat.metallic, mat.roughness = color, key[2], key[3]
        mat.use_nodes = True
        inputs = mat.node_tree.nodes.get("Principled BSDF").inputs
        inputs["Base Color"].default_value = (*color[:3], 1)
        inputs["Alpha"].default_value = color[3]
        inputs["Metallic"].default_value = key[2]
        inputs["Roughness"].default_value = key[3]
        if color[3] < 1:
            mat.surface_render_method = "BLENDED"
        materials[key] = mat
    return materials[key]


def xyz(p):
    return p[0], -p[2], p[1]


def place(collection, path, location):
    mesh = bpy.data.meshes.new(path.stem)
    parts, markers = read(path)
    vertices, faces, slots = [], [], []
    for _, spec, points, indices in parts:
        start = len(vertices)
        vertices.extend(map(xyz, points))
        faces.extend(tuple(start+i for i in indices[j:j+3]) for j in range(0, len(indices), 3))
        slots.extend([len(mesh.materials)] * (len(indices)//3))
        mesh.materials.append(material(spec))
    mesh.from_pydata(vertices, [], faces)
    mesh.polygons.foreach_set("material_index", slots)
    obj = bpy.data.objects.new(path.stem, mesh)
    collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler.z = math.radians(-24)
    for marker in markers:
        socket = bpy.data.objects.new(marker["name"], None)
        socket.empty_display_size = .25
        socket.parent = obj
        socket.location = xyz(marker["translation"])
        x, y, z, w = marker.get("rotation", [0, 0, 0, 1])
        socket.rotation_mode = "QUATERNION"
        socket.rotation_quaternion = Quaternion((w, x, -z, y))
        collection.objects.link(socket)
    read.cache_clear()


def label(collection, text, x, y, size=3):
    data = bpy.data.curves.new(text, "FONT")
    data.body, data.size, data.align_x = text, size, "CENTER"
    data.materials.append(material(dict(name="Legend", pbrMetallicRoughness=dict(
        baseColorFactor=[.45, .81, 1, 1], metallicFactor=0, roughnessFactor=.8))))
    obj = bpy.data.objects.new(text, data)
    obj.location = (x, y, 0)
    obj.rotation_euler.x = math.radians(42)
    collection.objects.link(obj)


def studio():
    rig = bpy.data.collections.new("Studio")
    camera = bpy.data.objects.new("Overview", bpy.data.cameras.new("Overview"))
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 226
    camera.rotation_euler.x = math.radians(42)
    camera.location = Vector((-6, 0, 9)) + camera.rotation_euler.to_matrix() @ Vector((0, 0, 300))
    rig.objects.link(camera)
    for direction, energy in [((.4, .45, -1), 4), ((-.6, -.6, -.4), 2)]:
        sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
        sun.data.energy = energy
        sun.rotation_euler = Vector(direction).to_track_quat("-Z", "Y").to_euler()
        rig.objects.link(sun)
    return rig, camera


def industry_sheet():
    from industry import FAMILIES, SIZES
    rig, camera = studio()
    scene = bpy.context.scene
    scene.collection.children.link(rig)
    scene.camera = camera
    camera.data.ortho_scale = 215
    camera.location.x = -12
    scene.render.resolution_x, scene.render.resolution_y = 1500, 2150
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = True
    scene.world = bpy.data.worlds.new("Studio")
    scene.world.color = (.025, .04, .065)
    scene.view_settings.view_transform = "AgX"
    scene.render.filepath = str(OUT.with_name("Industry.png"))
    with zipfile.ZipFile(ROOT / "Game/Models/Buildings.zip") as archive:
        for i, recipe in enumerate(FAMILIES):
            name = recipe.__name__
            title = name.replace("atmospheric_co2_collector", "CO2 collector").replace("_", " ").capitalize()
            y = (2.5-i)*41
            label(scene.collection, title.replace("Co2", "CO2"), -66, y, 3.2)
            for column, suffix in enumerate(SIZES):
                x = (column-1)*38
                if i == 0:
                    label(scene.collection, (suffix[1:] or "medium").upper(), x, 140, 3.6)
                place(scene.collection, zipfile.Path(archive, name+suffix+".glb"), (x, y, 0))
    bpy.ops.render.render(write_still=True)


if "--industry" in sys.argv:
    industry_sheet()
    sys.exit(0)


rig, camera = studio()
with zipfile.ZipFile(ROOT / "Game/Models/Buildings.zip") as archive:
    names = sorted(n[:-4] for n in archive.namelist() if "_stage" not in n and "_LOD" not in n)
    if PLANTS_ONLY:
        from industry import FAMILIES, SIZES
        names = [recipe.__name__ + suffix for recipe in FAMILIES for suffix in SIZES]
    for index, name in enumerate(names):
        scene = bpy.context.scene if index == 0 else bpy.data.scenes.new(name)
        scene.name = name
        scene.collection.children.link(rig)
        scene.camera = camera
        scene.render.resolution_x, scene.render.resolution_y = 2260, 1800
        legend = bpy.data.collections.new(name + " • Labels")
        scene.collection.children.link(legend)
        label(legend, name, 0, 112, 4)
        for tier in range(4):
            row = bpy.data.collections.new(f"{name} • LOD{tier}")
            scene.collection.children.link(row)
            y = (1.5 - tier)*52
            label(legend, f"LOD{tier}", -101, y)
            for stage in range(1, 6):
                x = (stage-3)*40
                if tier == 0:
                    label(legend, f"Stage {stage}" if stage < 5 else "Ready", x, 102)
                suffix = (f"_stage{stage}" if stage < 5 else "") + (f"_LOD{tier}" if tier else "")
                place(row, zipfile.Path(archive, name + suffix + ".glb"), (x, y, 0))

for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type == "VIEW_3D":
            space = area.spaces.active
            space.shading.color_type = "MATERIAL"
            space.overlay.show_overlays = False
            space.region_3d.view_perspective = "CAMERA"
            space.region_3d.view_camera_zoom = 0
print(f"Saving {len(names)} model scenes in {OUT}")
bpy.ops.wm.save_as_mainfile(filepath=str(OUT), compress=True)
