#!/usr/bin/env python3
"""
Конвертує GLB-моделі арт-пакета у простий бінарний формат .mmodel, який мод читає при старті
(src/ModelFile.cs), і копіює поруч текстури та іконки.

Запуск (з кореня проєкту):
    python -I tools/convert_models.py art/source src/Assets

Що робить з кожною моделлю:
  * запікає трансформації вузлів у вершини (координати відносно кореня сцени, метри);
  * переводить glTF (права система, +Y вгору, фасад на +Z) у систему Unity (ліва):
    X позицій, нормалей і якорів множиться на -1, порядок вершин трикутника обертається,
    V текстурних координат стає 1 - V (у glTF початок зверху, в Unity — знизу).
    Фасад (Output_*, крани, глек) лишається на +Z;
  * усі завжди видимі деталі зливає в одну сітку "Body"; кожен вузол Working_* та Ready_*
    лишається окремою сіткою зі своїм іменем (масштаб цих вузлів ігнорується: у GLB він
    анімований і в стані спокою дорівнює 0);
  * деталям, що є відкритими поверхнями (є крайові ребра після зварювання за позицією),
    додає копії трикутників зі зворотним обходом і перевернутими нормалями, щоб їх було видно
    з обох боків при відсіканні задніх граней. Закриті деталі не подвоюються;
  * вузли FX_* та Output_* зберігає як якорі (ім'я + позиція).

Формат .mmodel, версія 1 (little-endian):
    char[4]  magic = "MMDL"
    uint32   version = 1
    float32  boundsMin[3], boundsMax[3]     -- габарити сітки Body
    uint32   partCount
    partCount разів:
        uint16   nameLength; byte[nameLength] name (UTF-8)
        uint32   vertexCount
        uint32   indexCount                 -- кратне 3
        float32  positions[vertexCount * 3]
        float32  normals[vertexCount * 3]
        float32  uvs[vertexCount * 2]
        uint32   indices[indexCount]
    uint32   anchorCount
    anchorCount разів:
        uint16   nameLength; byte[nameLength] name (UTF-8)
        float32  position[3]
Першою частиною завжди йде "Body".
"""
import json
import math
import os
import shutil
import struct
import sys
from collections import Counter

MODELS = ["Reducer", "Diluter", "ReductionBase", "DilutionBase"]
STATE_PREFIXES = ("Working_", "Ready_")
ANCHOR_PREFIXES = ("FX_", "Output_")

COMPONENT = {5120: ("b", 1), 5121: ("B", 1), 5122: ("h", 2), 5123: ("H", 2), 5125: ("I", 4), 5126: ("f", 4)}
WIDTH = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


def load_glb(path):
    with open(path, "rb") as f:
        data = f.read()
    magic, _version, length = struct.unpack_from("<4sII", data, 0)
    if magic != b"glTF":
        raise ValueError(f"{path}: not a GLB file")
    offset, gltf, blob = 12, None, None
    while offset < length:
        chunk_length, chunk_type = struct.unpack_from("<I4s", data, offset)
        chunk = data[offset + 8: offset + 8 + chunk_length]
        if chunk_type == b"JSON":
            gltf = json.loads(chunk.decode("utf-8"))
        elif chunk_type == b"BIN\x00":
            blob = chunk
        offset += 8 + chunk_length
    return gltf, blob


def read_accessor(gltf, blob, index):
    accessor = gltf["accessors"][index]
    view = gltf["bufferViews"][accessor["bufferView"]]
    fmt, size = COMPONENT[accessor["componentType"]]
    width = WIDTH[accessor["type"]]
    stride = view.get("byteStride", size * width)
    base = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
    return [struct.unpack_from("<" + fmt * width, blob, base + i * stride) for i in range(accessor["count"])]


# ---- матриці 4x4 (рядки), достатньо для TRS ----

def mat_identity():
    return [[1.0 if r == c else 0.0 for c in range(4)] for r in range(4)]


def mat_mul(a, b):
    return [[sum(a[r][k] * b[k][c] for k in range(4)) for c in range(4)] for r in range(4)]


def mat_from_trs(translation, rotation, scale):
    x, y, z, w = rotation
    sx, sy, sz = scale
    rot = [
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ]
    m = mat_identity()
    for r in range(3):
        m[r][0] = rot[r][0] * sx
        m[r][1] = rot[r][1] * sy
        m[r][2] = rot[r][2] * sz
        m[r][3] = translation[r]
    return m


def node_matrix(node):
    if "matrix" in node:
        flat = node["matrix"]  # column-major
        return [[flat[c * 4 + r] for c in range(4)] for r in range(4)]
    scale = node.get("scale", [1.0, 1.0, 1.0])
    if node.get("name", "").startswith(STATE_PREFIXES):
        scale = [1.0, 1.0, 1.0]  # у GLB масштаб анімований (0 = сховано); нас цікавить повний розмір
    return mat_from_trs(node.get("translation", [0.0, 0.0, 0.0]), node.get("rotation", [0.0, 0.0, 0.0, 1.0]), scale)


def transform_point(m, p):
    return tuple(m[r][0] * p[0] + m[r][1] * p[1] + m[r][2] * p[2] + m[r][3] for r in range(3))


def transform_normal(m, n):
    # Вузли мають лише рівномірний масштаб і повороти, тому верхня 3x3 підходить і для нормалей
    v = tuple(m[r][0] * n[0] + m[r][1] * n[1] + m[r][2] * n[2] for r in range(3))
    length = math.sqrt(sum(c * c for c in v)) or 1.0
    return tuple(c / length for c in v)


def boundary_edge_count(positions, triangles):
    key = lambda i: tuple(round(c, 4) for c in positions[i])
    edges = Counter()
    for tri in triangles:
        k = [key(i) for i in tri]
        for a, b in ((k[0], k[1]), (k[1], k[2]), (k[2], k[0])):
            if a != b:
                edges[frozenset((a, b))] += 1
    return sum(1 for count in edges.values() if count == 1)


class Part:
    def __init__(self, name):
        self.name = name
        self.positions, self.normals, self.uvs, self.triangles = [], [], [], []

    def append(self, positions, normals, uvs, triangles):
        base = len(self.positions)
        self.positions += positions
        self.normals += normals
        self.uvs += uvs
        self.triangles += [(a + base, b + base, c + base) for a, b, c in triangles]


def convert(glb_path):
    gltf, blob = load_glb(glb_path)
    nodes = gltf["nodes"]
    body = Part("Body")
    state_parts, anchors, report = [], [], []

    def visit(index, parent_matrix):
        node = nodes[index]
        name = node.get("name", f"node{index}")
        world = mat_mul(parent_matrix, node_matrix(node))

        if "mesh" in node:
            positions, normals, uvs, triangles = [], [], [], []
            for primitive in gltf["meshes"][node["mesh"]]["primitives"]:
                attributes = primitive["attributes"]
                base = len(positions)
                positions += [transform_point(world, p) for p in read_accessor(gltf, blob, attributes["POSITION"])]
                normals += [transform_normal(world, n) for n in read_accessor(gltf, blob, attributes["NORMAL"])]
                uvs += [tuple(uv) for uv in read_accessor(gltf, blob, attributes["TEXCOORD_0"])]
                flat = [i[0] for i in read_accessor(gltf, blob, primitive["indices"])]
                triangles += [(flat[i] + base, flat[i + 1] + base, flat[i + 2] + base) for i in range(0, len(flat), 3)]

            source_triangles = len(triangles)
            is_open = boundary_edge_count(positions, triangles) > 0
            if is_open:
                # Зворотний бік: ті самі вершини з перевернутою нормаллю і зворотним обходом
                count = len(positions)
                positions += positions[:count]
                normals += [(-n[0], -n[1], -n[2]) for n in normals[:count]]
                uvs += uvs[:count]
                triangles += [(a + count, c + count, b + count) for a, b, c in triangles[:source_triangles]]

            # glTF -> Unity: віддзеркалення по X, зворотний обхід, V = 1 - V
            positions = [(-p[0], p[1], p[2]) for p in positions]
            normals = [(-n[0], n[1], n[2]) for n in normals]
            uvs = [(uv[0], 1.0 - uv[1]) for uv in uvs]
            triangles = [(a, c, b) for a, b, c in triangles]

            is_state = name.startswith(STATE_PREFIXES)
            target = Part(name) if is_state else body
            target.append(positions, normals, uvs, triangles)
            if is_state:
                state_parts.append(target)
            report.append((name, "state" if is_state else "body", source_triangles, len(triangles), is_open))
        elif name.startswith(ANCHOR_PREFIXES):
            p = transform_point(world, (0.0, 0.0, 0.0))
            anchors.append((name, (-p[0], p[1], p[2])))

        for child in node.get("children", []):
            visit(child, world)

    for root in gltf["scenes"][gltf.get("scene", 0)]["nodes"]:
        visit(root, mat_identity())

    bounds_min = tuple(min(p[k] for p in body.positions) for k in range(3))
    bounds_max = tuple(max(p[k] for p in body.positions) for k in range(3))
    return [body] + state_parts, anchors, (bounds_min, bounds_max), report


def write_name(out, name):
    raw = name.encode("utf-8")
    out.write(struct.pack("<H", len(raw)))
    out.write(raw)


def write_model(path, parts, anchors, bounds):
    with open(path, "wb") as out:
        out.write(b"MMDL")
        out.write(struct.pack("<I", 1))
        out.write(struct.pack("<6f", *bounds[0], *bounds[1]))
        out.write(struct.pack("<I", len(parts)))
        for part in parts:
            write_name(out, part.name)
            out.write(struct.pack("<II", len(part.positions), len(part.triangles) * 3))
            for group in (part.positions, part.normals, part.uvs):
                for item in group:
                    out.write(struct.pack(f"<{len(item)}f", *item))
            for tri in part.triangles:
                out.write(struct.pack("<3I", *tri))
        out.write(struct.pack("<I", len(anchors)))
        for name, position in anchors:
            write_name(out, name)
            out.write(struct.pack("<3f", *position))


def fmt3(v):
    return "(" + ", ".join(f"{c:.3f}" for c in v) + ")"


def main():
    if len(sys.argv) != 3:
        sys.exit("usage: convert_models.py <art/source dir> <output Assets dir>")
    source, output = sys.argv[1], sys.argv[2]
    os.makedirs(output, exist_ok=True)

    for model in MODELS:
        parts, anchors, bounds, report = convert(os.path.join(source, "GLB", model + ".glb"))
        target = os.path.join(output, model + ".mmodel")
        write_model(target, parts, anchors, bounds)
        shutil.copyfile(os.path.join(source, "Textures", model + ".png"), os.path.join(output, model + ".png"))
        # Іконка потрібна лише предметам, карта металу необов'язкова — копіюємо, якщо вони є
        for src_name, dst_name in ((os.path.join("Icons", model + ".png"), model + ".icon.png"),
                                   (os.path.join("Textures", model + "_m.png"), model + ".metal.png")):
            src_path = os.path.join(source, src_name)
            if os.path.exists(src_path):
                shutil.copyfile(src_path, os.path.join(output, dst_name))

        size = tuple(bounds[1][k] - bounds[0][k] for k in range(3))
        print(f"== {model}: {os.path.getsize(target)} bytes")
        print(f"   source parts (name, goes to, tris before -> after, open surface):")
        for name, kind, before, after, is_open in report:
            print(f"     {name:16s} {kind:5s} {before:4d} -> {after:4d}  {'OPEN, doubled' if is_open else 'closed'}")
        print(f"   output meshes:")
        for part in parts:
            print(f"     {part.name:16s} {len(part.positions):5d} verts {len(part.triangles):5d} tris")
        total_before = sum(r[2] for r in report)
        total_after = sum(r[3] for r in report)
        print(f"   total tris {total_before} -> {total_after}")
        print(f"   Body bounds min {fmt3(bounds[0])} max {fmt3(bounds[1])} size (w, h, d) {fmt3(size)}")
        for name, position in anchors:
            print(f"   anchor {name:16s} {fmt3(position)}")


if __name__ == "__main__":
    main()
