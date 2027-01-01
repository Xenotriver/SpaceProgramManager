"""Blender helpers for the kit's flat, untextured, indexed GLBs. Keep glTF Y up."""
from collections import defaultdict
from functools import cache
import json
import struct

import bmesh
import bpy
from mathutils import Quaternion, Vector


@cache
def read(path):
    raw = path.read_bytes()
    length = struct.unpack_from("<I", raw, 12)[0]
    doc = json.loads(raw[20:20 + length])

    def values(index, fmt):
        accessor = doc["accessors"][index]
        view = doc["bufferViews"][accessor["bufferView"]]
        start = 28 + length + view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
        assert "byteStride" not in view
        return list(struct.iter_unpack(fmt, raw[start:start + accessor["count"] * struct.calcsize(fmt)]))

    pieces, sockets = [], []
    for node in doc["nodes"]:
        if "mesh" not in node:
            sockets.append(node)
            continue
        x, y, z, w = node.get("rotation", (0, 0, 0, 1))
        rotation = Quaternion((w, x, y, z))
        origin = Vector(node.get("translation", (0, 0, 0)))
        scale = Vector(node.get("scale", (1, 1, 1)))
        for p in doc["meshes"][node["mesh"]]["primitives"]:
            points = [tuple(origin + rotation @ (Vector(v) * scale))
                      for v in values(p["attributes"]["POSITION"], "<3f")]
            assert doc["accessors"][p["indices"]]["componentType"] == 5123
            indices = [i for i, in values(p["indices"], "<H")]
            pieces.append((node["name"], doc["materials"][p["material"]], points, indices))
    return pieces, sockets


def paint(name, rgb):
    return dict(name=name, pbrMetallicRoughness=dict(baseColorFactor=[*rgb, 1],
                                                     metallicFactor=.25, roughnessFactor=.48))


class Model:
    def __init__(self):
        self.bm = bmesh.new()
        self.materials = []

    def slot(self, material):
        if material not in self.materials:
            self.materials.append(material)
        return self.materials.index(material)

    def add(self, path, offset=(0, 0, 0), include=lambda node, mat: True, *, scale=(1, 1, 1), turn=0):
        # Weld within each part only. Adjacent modules often have coincident faces.
        from math import pi
        rotation = Quaternion((0, 1, 0), turn * pi / 2)
        origin, stretch = Vector(offset), Vector(scale)
        lookup = {}
        for node, material, points, indices in read(path)[0]:
            if not include(node, material["name"]):
                continue
            slot = self.slot(material)
            verts = []
            for point in points:
                if point not in lookup:
                    lookup[point] = self.bm.verts.new(rotation @ (Vector(point) * stretch) + origin)
                verts.append(lookup[point])
            for i in range(0, len(indices), 3):
                face = tuple(verts[j] for j in indices[i:i+3])
                if len(set(face)) == 3 and not self.bm.faces.get(face):
                    self.bm.faces.new(face).material_index = slot

    def beam(self, a, b, width, material, depth=None):
        a, b = Vector(a), Vector(b)
        axis = (b-a).normalized()
        side = axis.cross(Vector((0, 1, 0) if abs(axis.y) < .99 else (0, 0, 1))).normalized()
        up = axis.cross(side) * ((depth or width) / 2)
        side *= width / 2
        v = [self.bm.verts.new(p + side*i + up*j) for p in (a, b)
             for i, j in ((-1,-1), (1,-1), (1,1), (-1,1))]
        for indices in ((3,2,1,0), (4,5,6,7), (0,1,5,4), (1,2,6,5), (2,3,7,6), (3,0,4,7)):
            self.bm.faces.new([v[i] for i in indices]).material_index = self.slot(material)

    def box(self, x, y, z, width, height, depth, material):
        self.beam((x-width/2, y, z), (x+width/2, y, z), depth, material, height)

    def trim(self, height, cap=None):
        bm = self.bm
        cut = bmesh.ops.bisect_plane(bm, geom=[*bm.verts, *bm.edges, *bm.faces],
                                     plane_co=(0, height, 0), plane_no=(0, 1, 0), clear_outer=True)
        if cap:
            edges = [e for e in cut["geom_cut"] if isinstance(e, bmesh.types.BMEdge) and e.is_boundary]
            for f in bmesh.ops.holes_fill(bm, edges=edges)["faces"]:
                f.material_index = self.slot(cap)
                f.normal_update()
                if f.normal.y < 0:
                    f.normal_flip()

    def export(self, sockets):
        bm = self.bm
        bm.normal_update()
        bmesh.ops.triangulate(bm, faces=list(bm.faces))
        return encode(bm, self.materials, sockets)

    def tiers(self, sockets, solar=False):
        bm = self.bm
        yield self.export(sockets)
        for tier in (1, 2, 3):
            if solar and tier == 1:
                # Replace the many individual cells by their common blue backplate.
                # A partially decimated array would flicker from blue to white.
                cells = next((i for i, mat in enumerate(self.materials) if mat["name"] == "Cell blue"), None)
                if cells is not None:
                    drop = [f for f in bm.faces if f.material_index == cells]
                    bmesh.ops.delete(bm, geom=drop, context="FACES")
                    for f in bm.faces:
                        if f.normal.y > .85 and abs(f.normal.z) > .25 and f.calc_area() > 10:
                            f.material_index = cells
            reduced = simplify(bm, tier)
            yield encode(reduced, self.materials, sockets)
            reduced.free()
        bm.free()


def islands(bm):
    for v in bm.verts:
        v.tag = False
    for v in bm.verts:
        if v.tag:
            continue
        group = [v]
        v.tag = True
        for point in group:
            for edge in point.link_edges:
                other = edge.other_vert(point)
                if not other.tag:
                    other.tag = True
                    group.append(other)
        yield group


def simplify(source, tier):
    # Drop small fittings as whole solids before collapsing edges on curved shells.
    # Long, thin silhouettes (antennae, pylons and beams) get a length bonus.
    bm = source.copy()
    target = int(len(bm.faces) * (1, .60, .24, .10)[tier])
    budget = int(len(bm.faces) * (1, .73, .37, .16)[tier])
    groups = []
    for group in islands(bm):
        faces = {f for v in group for f in v.link_faces}
        dx, dy, dz = (max(row)-min(row) for row in zip(*(v.co for v in group)))
        area = sum(sorted(f.calc_area() for f in faces))
        span = max(dx, dy, dz)
        # Rank a repeated bank of tanks, dishes or panels as a group. Preserve
        # vertical landmarks and count curved solids at their reduced cost.
        score = (area + .09 * span**2 + .28 * dy**2) / max(1, min(len(faces), 48))**.27
        groups.append((round(score, 2), group, len(faces)))
    # Keep one substantial solid at each extremity even when it would fall
    # outside the area budget (bridge piles, aerials and angled hallway arms).
    ordered = sorted(groups, key=lambda x: -x[0])
    required = set()
    for axis in range(3):
        for sign in (-1, 1):
            limit = max(sign*v.co[axis] for v in bm.verts)
            for _, group, _ in ordered:
                if any(sign*v.co[axis] > limit-.12 for v in group):
                    required.add(group[0])
                    break
    drop = []
    last_score = None
    for score, group, count in ordered:
        if budget > 0 or score == last_score or group[0] in required:
            budget -= min(count, (0, 144, 60, 36)[tier])
            last_score = score
        else:
            drop.extend(group)
    bmesh.ops.delete(bm, geom=drop, context="VERTS")
    if len(bm.faces) > target:
        mesh = bpy.data.meshes.new("Reduction")
        bm.to_mesh(mesh)
        obj = bpy.data.objects.new("Reduction", mesh)
        bpy.context.collection.objects.link(obj)
        modifier = obj.modifiers.new("LOD", "DECIMATE")
        # Very aggressive collapse can fold a thin deck into a single edge.
        modifier.ratio = max((0, .56, .36, .24)[tier], target / len(bm.faces))
        modifier.use_collapse_triangulate = True
        edge = limits(bm)
        while True:
            graph = bpy.context.evaluated_depsgraph_get()
            bm.clear()
            bm.from_mesh(obj.evaluated_get(graph).data)
            if modifier.ratio >= .8 or all(abs(a-b) < .85 for a, b in zip(edge, limits(bm))):
                break
            modifier.ratio += .09
        bpy.data.objects.remove(obj, do_unlink=True)
        bpy.data.meshes.remove(mesh)
    bm.normal_update()
    return bm


def limits(bm):
    return [op(row) for row in zip(*(v.co for v in bm.verts if v.link_faces)) for op in (min, max)]


def encode(bm, materials, sockets):
    """Write one primitive per material, with flat shading and original mount transforms."""
    data = bytearray()
    views, accessors, primitives, palette = [], [], [], []

    def accessor(rows, fmt, component, kind):
        start = len(data)
        for row in rows:
            data.extend(struct.pack(fmt, *row))
        views.append(dict(buffer=0, byteOffset=start, byteLength=len(data)-start))
        data.extend(bytes(-len(data) % 4))
        accessors.append(dict(bufferView=len(views)-1, componentType=component, type=kind,
                              count=len(rows), min=list(map(min, zip(*rows))), max=list(map(max, zip(*rows)))))
        return len(accessors)-1

    groups = defaultdict(list)
    for face in bm.faces:
        if face.calc_area() > 1e-8:
            groups[face.material_index].append(face)
    for slot, faces in sorted(groups.items()):
        vertices, ids = {}, []
        for face in faces:
            assert len(face.verts) == 3
            for v in face.verts:
                ids.append((vertices.setdefault((tuple(v.co), tuple(face.normal)), len(vertices)),))
        positions, normals = zip(*vertices)
        attrs = dict(POSITION=accessor(positions, "<3f", 5126, "VEC3"),
                     NORMAL=accessor(normals, "<3f", 5126, "VEC3"))
        primitives.append(dict(attributes=attrs, material=len(palette),
                               indices=accessor(ids, "<H", 5123, "SCALAR")))
        palette.append(materials[slot])
    nodes = [dict(name="Structure", mesh=0), *sockets]
    doc = dict(asset=dict(version="2.0"), scene=0, nodes=nodes,
               scenes=[dict(nodes=list(range(len(nodes))))], materials=palette,
               meshes=[dict(primitives=primitives)], buffers=[dict(byteLength=len(data))],
               bufferViews=views, accessors=accessors)
    raw = json.dumps(doc, separators=(",", ":")).encode()
    raw += b" " * (-len(raw) % 4)
    return (struct.pack("<4sIII4s", b"glTF", 2, 28+len(raw)+len(data), len(raw), b"JSON")
            + raw + struct.pack("<I4s", len(data), b"BIN\0") + data)
