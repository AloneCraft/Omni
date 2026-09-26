"""glTF 2.0 バイナリ（.glb）を numpy だけで読む最小のリーダー。

SolarSystem デモが NASA の 3D モデル（VTAD）から内蔵テクスチャとメッシュを取り出し、
正距円筒図へ再投影するために使う（Tools/PrepareSolarSystemTextures.py）。
対応範囲: 非圧縮の頂点属性（float / 正規化整数）、索引 u8/u16/u32、node の TRS / matrix、
bufferView 埋め込みの PNG / JPEG。圧縮拡張（Draco / meshopt）が必須なファイルは読めないので止める。
"""
import io
import json
import struct

import numpy as np
from PIL import Image

_COMPONENT = {
    5120: (np.int8, 127.0),
    5121: (np.uint8, 255.0),
    5122: (np.int16, 32767.0),
    5123: (np.uint16, 65535.0),
    5125: (np.uint32, None),
    5126: (np.float32, None),
}
_WIDTH = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}
_UNSUPPORTED = {"KHR_draco_mesh_compression", "EXT_meshopt_compression", "KHR_mesh_quantization"}


class GlbError(RuntimeError):
    pass


class Primitive:
    """ワールド座標へ変換済みの三角形 primitive。"""

    def __init__(self, node_name, mesh_name, positions, uvs, indices, material):
        self.node_name = node_name
        self.mesh_name = mesh_name
        self.positions = positions  # (N, 3) float64、glTF の右手系・+Y 上
        self.uvs = uvs  # (N, 2) float64、glTF 規約（v=0 が画像の上端）
        self.indices = indices  # (T, 3) int64
        self.material = material  # dict または None


class Glb:
    def __init__(self, path):
        with open(path, "rb") as stream:
            data = stream.read()
        magic, version, length = struct.unpack_from("<4sII", data, 0)
        if magic != b"glTF" or version != 2 or length != len(data):
            raise GlbError("not a glTF 2.0 binary: %s" % path)
        offset = 12
        self.json = None
        self.bin = b""
        while offset < length:
            chunk_length, chunk_type = struct.unpack_from("<II", data, offset)
            body = data[offset + 8: offset + 8 + chunk_length]
            if chunk_type == 0x4E4F534A:
                self.json = json.loads(body.decode("utf-8"))
            elif chunk_type == 0x004E4942:
                self.bin = body
            offset += 8 + chunk_length
        if self.json is None:
            raise GlbError("missing JSON chunk: %s" % path)
        required = set(self.json.get("extensionsRequired", []))
        if required & _UNSUPPORTED:
            raise GlbError("unsupported required extensions %s in %s" % (sorted(required), path))
        self.path = path

    def accessor(self, index):
        accessor = self.json["accessors"][index]
        if "sparse" in accessor:
            raise GlbError("sparse accessors are not supported")
        view = self.json["bufferViews"][accessor["bufferView"]]
        if view.get("buffer", 0) != 0:
            raise GlbError("external buffers are not supported")
        dtype, normalizer = _COMPONENT[accessor["componentType"]]
        width = _WIDTH[accessor["type"]]
        item = np.dtype(dtype).itemsize * width
        stride = view.get("byteStride") or item
        start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
        count = accessor["count"]
        raw = np.frombuffer(self.bin, dtype=np.uint8, count=stride * (count - 1) + item, offset=start)
        rows = np.lib.stride_tricks.as_strided(raw, shape=(count, item), strides=(stride, 1))
        values = np.ascontiguousarray(rows).view(dtype).reshape(count, width)
        if accessor.get("normalized") and normalizer:
            values = np.maximum(values.astype(np.float64) / normalizer, -1.0)
        return values.astype(np.float64) if dtype == np.float32 or accessor.get("normalized") else values

    def image(self, index):
        entry = self.json["images"][index]
        if "bufferView" not in entry:
            raise GlbError("external image URIs are not supported")
        view = self.json["bufferViews"][entry["bufferView"]]
        start = view.get("byteOffset", 0)
        blob = self.bin[start: start + view["byteLength"]]
        image = Image.open(io.BytesIO(blob))
        image.load()
        return image, entry.get("name", "image%d" % index)

    def texture_image(self, texture_info):
        texture = self.json["textures"][texture_info["index"]]
        if texture_info.get("texCoord", 0) != 0:
            raise GlbError("only TEXCOORD_0 is supported")
        if "KHR_texture_transform" in texture_info.get("extensions", {}):
            raise GlbError("KHR_texture_transform is not supported")
        return self.image(texture["source"])

    def primitives(self):
        """scene のルートから node 変換を掛けた三角形 primitive を列挙する。"""
        scene = self.json["scenes"][self.json.get("scene", 0)]
        result = []
        for root in scene["nodes"]:
            self._walk(root, np.identity(4), result)
        return result

    def _walk(self, node_index, parent, result):
        node = self.json["nodes"][node_index]
        world = parent @ _node_matrix(node)
        if "mesh" in node:
            mesh = self.json["meshes"][node["mesh"]]
            for primitive in mesh["primitives"]:
                if primitive.get("mode", 4) != 4:
                    raise GlbError("only triangle lists are supported")
                attributes = primitive["attributes"]
                positions = self.accessor(attributes["POSITION"])
                uvs = self.accessor(attributes["TEXCOORD_0"])
                if "indices" in primitive:
                    indices = self.accessor(primitive["indices"]).reshape(-1, 3).astype(np.int64)
                else:
                    indices = np.arange(len(positions), dtype=np.int64).reshape(-1, 3)
                homogeneous = np.c_[positions, np.ones(len(positions))]
                transformed = (homogeneous @ world.T)[:, :3]
                if np.linalg.det(world[:3, :3]) < 0:
                    indices = indices[:, ::-1]
                material = None
                if "material" in primitive:
                    material = self.json["materials"][primitive["material"]]
                result.append(Primitive(node.get("name", ""), mesh.get("name", ""),
                                        transformed, uvs, indices, material))
        for child in node.get("children", []):
            self._walk(child, world, result)


def _node_matrix(node):
    if "matrix" in node:
        return np.array(node["matrix"], dtype=np.float64).reshape(4, 4).T
    translation = np.array(node.get("translation", [0.0, 0.0, 0.0]), dtype=np.float64)
    x, y, z, w = node.get("rotation", [0.0, 0.0, 0.0, 1.0])
    scale = np.array(node.get("scale", [1.0, 1.0, 1.0]), dtype=np.float64)
    rotation = np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ])
    matrix = np.identity(4)
    matrix[:3, :3] = rotation * scale
    matrix[:3, 3] = translation
    return matrix
