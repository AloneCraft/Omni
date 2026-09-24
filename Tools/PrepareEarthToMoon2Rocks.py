"""EarthToMoon2 の月面の岩の型を、Poly Haven(CC0) のスキャン岩 moon_rock_01〜07(glTF)から作る。

PlanetSurface の岩は 1 個 60 頂点(20 面体の 20 三角形)の固定レイアウトで描かれる。そのため形状は減らさずに写すのではなく、
20 面体の 12 頂点を、それぞれの方向でスキャン岩の表面(中心から見て角度 35 度以内の頂点の、方向に沿った距離の 70 パーセンタイル)まで伸ばす。
面の構成は 20 面体のままなので、既存のメッシュ生成器にそのまま入る。

座標: 岩の中心(頂点の重心)を原点、glTF の +Y を上とし、水平方向の最大直径が 1 になるよう正規化する。
出力: Assets/Omni/Demo/EarthToMoon2/Data/moon-rock-shapes.json({"shapes": [[x,y,z]*12]*7, "flat": 同じ値の平らな配列})
記録: ExternalData/EarthToMoon2/derived.manifest.json
"""
import base64
import hashlib
import json
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "ExternalData/EarthToMoon2/Originals/PolyHaven"
OUTPUT = ROOT / "Assets/Omni/Demo/EarthToMoon2/Data/moon-rock-shapes.json"
MANIFEST = ROOT / "ExternalData/EarthToMoon2/derived.manifest.json"
SCRIPT = "Tools/PrepareEarthToMoon2Rocks.py"
CONE_DEGREES = 35.0
# 円錐内の支持距離の百分位。最遠点(100)だと、飛び出した1点に引っ張られてピラミッド状に尖った(観測)。
PERCENTILE = 70.0
GOLDEN = (1 + 5 ** 0.5) / 2
# SurfaceRockMeshBuilder の 20 面体と同じ頂点の並び(面の添字 Faces がこの順を前提にする)。
ICOSAHEDRON = np.array([
    (-1, GOLDEN, 0), (1, GOLDEN, 0), (-1, -GOLDEN, 0), (1, -GOLDEN, 0),
    (0, -1, GOLDEN), (0, 1, GOLDEN), (0, -1, -GOLDEN), (0, 1, -GOLDEN),
    (GOLDEN, 0, -1), (GOLDEN, 0, 1), (-GOLDEN, 0, -1), (-GOLDEN, 0, 1),
], dtype=np.float64)


def sha256(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def read_positions(gltf_path):
    """glTF の全メッシュの POSITION を、ノードの変換を掛けずに読み出す(Poly Haven の岩は単一ノード・単位変換)。"""
    document = json.loads(gltf_path.read_text(encoding="utf-8"))
    buffers = []
    for buffer in document["buffers"]:
        uri = buffer["uri"]
        if uri.startswith("data:"):
            buffers.append(base64.b64decode(uri.split(",", 1)[1]))
        else:
            buffers.append((gltf_path.parent / uri).read_bytes())
    points = []
    for mesh in document["meshes"]:
        for primitive in mesh["primitives"]:
            accessor = document["accessors"][primitive["attributes"]["POSITION"]]
            view = document["bufferViews"][accessor["bufferView"]]
            data = buffers[view["buffer"]]
            offset = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
            stride = view.get("byteStride", 12)
            count = accessor["count"]
            raw = np.frombuffer(data, dtype=np.uint8, count=stride * (count - 1) + 12, offset=offset)
            rows = np.lib.stride_tricks.as_strided(raw, shape=(count, 12), strides=(stride, 1))
            points.append(np.frombuffer(rows.copy().tobytes(), dtype="<f4").reshape(count, 3).astype(np.float64))
    return np.vstack(points)


def shrink_wrap(points):
    center = points.mean(axis=0)
    local = points - center
    distance = np.linalg.norm(local, axis=1)
    unit = local / np.maximum(distance[:, None], 1e-12)
    cone = np.cos(np.radians(CONE_DEGREES))
    shape = []
    for direction in ICOSAHEDRON / np.linalg.norm(ICOSAHEDRON, axis=1)[:, None]:
        inside = unit @ direction >= cone
        if not inside.any():
            inside = unit @ direction >= np.max(unit @ direction) - 1e-6
        # 方向に沿った支持距離の70パーセンタイルを、その方向の半径にする。
        radius = float(np.percentile(local[inside] @ direction, PERCENTILE))
        shape.append(direction * max(radius, 1e-4))
    shape = np.array(shape)
    horizontal = np.max(np.linalg.norm(shape[:, [0, 2]], axis=1)) * 2
    return shape / horizontal


def main():
    shapes = []
    sources = []
    for index in range(1, 8):
        folder = SOURCE / ("moon_rock_%02d" % index)
        gltf = next(folder.glob("*.gltf"))
        shape = shrink_wrap(read_positions(gltf))
        shapes.append([[round(float(v), 5) for v in p] for p in shape])
        sources.append(folder.name)
        height = shape[:, 1].max() - shape[:, 1].min()
        print(folder.name, "height/diameter=%.2f" % height)
    # Unity の JsonUtility は入れ子の配列を読めないので、平らな配列(型ごとに12頂点x3成分)も書く。
    flat = [v for shape in shapes for p in shape for v in p]
    OUTPUT.write_text(json.dumps({"cone": CONE_DEGREES, "sources": sources, "shapes": shapes, "flat": flat}, indent=1) + "\n", encoding="utf-8", newline="\n")
    record = {"path": OUTPUT.relative_to(ROOT).as_posix(), "bytes": OUTPUT.stat().st_size, "sha256": sha256(OUTPUT),
              "source": "polyhaven:" + ",".join(sources),
              "processing": "icosahedron shrink-wrap (12 radial supports, cone %g deg, percentile %g), unit horizontal diameter" % (CONE_DEGREES, PERCENTILE),
              "script": SCRIPT}
    manifest = {"schemaVersion": 1, "files": []}
    if MANIFEST.exists():
        manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    manifest["files"] = [e for e in manifest.get("files", []) if e.get("script") != SCRIPT] + [record]
    MANIFEST.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
