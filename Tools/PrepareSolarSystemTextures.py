"""SolarSystem デモの天体テクスチャを NASA の元データから生成する。

入力: ExternalData/SolarSystem/Originals（Tools/Get-SolarSystemOriginal.py で取得、sources.json が正本）
出力: Assets/Omni/Demo/SolarSystem/Textures/*.jpg / SaturnRing.png と
      ExternalData/SolarSystem/derived.manifest.json（出典・処理・検証指標）

全テクスチャは同じ正距円筒の規約に揃える（Tools/SolarSystemReprojection.py の冒頭を参照）:
u=0.5 が経度 0、東へ u が増える、画像の上端が北、画素中心登録。

NASA 3D モデル（VTAD）の内蔵アトラスはモデルの系統ごとに写像が異なることを実測で確認した:
- Mars（2034 頂点の系統）: アトラスは gnomonic の立方体マップ。Viking 図との 2 次元相関で
  gnomonic が最良（緯度倍率 1.00、経度 180° ずれ、鏡像なし）。
- Sun / Saturn（1649 頂点の系統）: アトラスはモデルのメッシュ UV と整合（ガス惑星の帯が最も水平）。
  モデルが表示するとおりにメッシュ UV で再投影する。
検証の閾値は Mars の相関（初回実測 0.59）など、下の VALIDATION に記録した値で固定する。

--self-test: 合成データで再投影器と立方体マップ変換の往復誤差を確かめる（NASA データ不要）。
"""
import argparse
import hashlib
import json
import os
import sys

import numpy as np
from PIL import Image

import SolarSystemGlb as Glb
import SolarSystemReprojection as R

PROJECT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXTERNAL = os.path.join(PROJECT, "ExternalData", "SolarSystem")
ORIGINALS = os.path.join(EXTERNAL, "Originals")
MANIFEST = os.path.join(EXTERNAL, "derived.manifest.json")
TEXTURES = "Assets/Omni/Demo/SolarSystem/Textures"
SCRIPT = "Tools/PrepareSolarSystemTextures.py"
Image.MAX_IMAGE_PIXELS = None

# 検証の合格条件（実測値を記録したうえで決めた下限・上限）。
VALIDATION = {
    "marsMinCorrelation": 0.50,  # 初回実測 0.589（gnomonic、Viking 1440x720 と 512x256 で比較）
    "marsLongitudeShiftDeg": 180.0,
    "marsShiftToleranceDeg": 2.0,
    "venusMaxwellLongitudeToleranceDeg": 15.0,  # Maxwell Montes 65°N 3°E
}

LUMA = np.array([0.2126, 0.7152, 0.0722])


def rel(path):
    return os.path.relpath(path, PROJECT).replace("\\", "/")


def source_path(sources, source_id):
    entry = next(entry for entry in sources["files"] if entry["id"] == source_id)
    return os.path.join(PROJECT, sources["root"], entry["path"])


def to_linear(image):
    return R.srgb_to_linear(np.asarray(image.convert("RGB"), dtype=np.float64) / 255.0)


def to_image(linear):
    return Image.fromarray((R.linear_to_srgb(linear) * 255.0 + 0.5).astype(np.uint8))


def resize_linear(image, size):
    """線形色空間で Lanczos 縮小・拡大する（sRGB のまま補間すると暗部が濁るため）。"""
    linear = to_linear(image).astype(np.float32)
    channels = [Image.fromarray(linear[..., c], mode="F").resize(size, Image.LANCZOS) for c in range(3)]
    return to_image(np.clip(np.stack([np.asarray(c, dtype=np.float64) for c in channels], axis=-1), 0.0, 1.0))


def save_jpeg(image, name, rows, sources, processing, validation=None):
    path = os.path.join(PROJECT, TEXTURES, name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    image.convert("RGB").save(path, quality=95, subsampling=0, optimize=True)
    record(path, rows, sources, processing, validation, image.size)


def record(path, rows, sources, processing, validation, size):
    with open(path, "rb") as stream:
        data = stream.read()
    row = {
        "path": rel(path),
        "bytes": len(data),
        "sha256": hashlib.sha256(data).hexdigest(),
        "size": list(size),
        "sources": sources,
        "processing": processing,
        "script": SCRIPT,
    }
    if validation:
        row["validation"] = validation
    rows.append(row)
    print("wrote", row["path"], size, flush=True)


# ---- NASA 3D モデルのアトラス ---------------------------------------------------------------

def glb_texture(glb, primitive):
    material = primitive.material or {}
    info = material.get("pbrMetallicRoughness", {}).get("baseColorTexture") or material.get("emissiveTexture")
    if info is None:
        raise RuntimeError("no color texture on %s" % primitive.node_name)
    image, name = glb.texture_image(info)
    return image, name


def cube_faces(primitive):
    """立方体展開（4x3 セル）の各面の法線と面内の軸を、モデルのメッシュから求める。"""
    positions = primitive.positions
    equatorial = np.max(np.hypot(positions[:, 0], positions[:, 2]))
    polar = np.max(np.abs(positions[:, 1]))
    unit = positions / np.array([equatorial, polar, equatorial])
    directions = unit / np.linalg.norm(unit, axis=1, keepdims=True)
    uvs = primitive.uvs
    faces = []
    for column in range(4):
        for row in range(3):
            mask = ((uvs[:, 0] >= column / 4 - 1e-6) & (uvs[:, 0] <= (column + 1) / 4 + 1e-6)
                    & (uvs[:, 1] >= row / 3 - 1e-6) & (uvs[:, 1] <= (row + 1) / 3 + 1e-6))
            if mask.sum() < 50:
                continue
            local = np.c_[(uvs[mask, 0] - column / 4) * 8 - 1, (uvs[mask, 1] - row / 3) * 6 - 1]
            face_directions = directions[mask]
            normal = face_directions[np.argmin(np.sum(local ** 2, axis=1))]
            edge_u = face_directions[np.argmin(np.sum((local - [1, 0]) ** 2, axis=1))]
            edge_v = face_directions[np.argmin(np.sum((local - [0, 1]) ** 2, axis=1))]
            axis_u = edge_u - (edge_u @ normal) * normal
            axis_v = edge_v - (edge_v @ normal) * normal
            faces.append((column, row, normal, axis_u / np.linalg.norm(axis_u), axis_v / np.linalg.norm(axis_v)))
    if len(faces) != 6:
        raise RuntimeError("expected 6 cube faces, found %d" % len(faces))
    return faces


def gnomonic_cube_uv(faces, width, height):
    directions = R.pixel_directions(width, height).reshape(-1, 3)
    normals = np.array([face[2] for face in faces])
    nearest = np.argmax(directions @ normals.T, axis=1)
    uv = np.zeros((len(directions), 2))
    for index, (column, row, normal, axis_u, axis_v) in enumerate(faces):
        mask = nearest == index
        selected = directions[mask]
        depth = selected @ normal
        s = (selected @ axis_u) / depth
        t = (selected @ axis_v) / depth
        uv[mask, 0] = (column + (s + 1) / 2) / 4
        uv[mask, 1] = (row + (t + 1) / 2) / 3
    return uv.reshape(height, width, 2)


def mesh_uv_reproject(glb, primitive, width, height):
    image, name = glb_texture(glb, primitive)
    uv_map, missed, fallback = R.reproject_uv(primitive.positions, primitive.uvs, primitive.indices, width, height)
    if missed:
        raise RuntimeError("%d output pixels missed the mesh" % missed)
    return R.sample_bilinear(to_linear(image), uv_map), name, fallback


def luminance(linear):
    return linear @ LUMA


def zscore(values):
    values = values - values.mean()
    return values / np.linalg.norm(values)


def best_longitude_alignment(image, reference, band):
    """経度方向の巡回ずらしと鏡像を総当たりし、最大の相関を返す（すべて同じ寸法の輝度図）。"""
    best = (-2.0, 0, False)
    target = zscore(reference[band])
    for mirror in (False, True):
        source = image[:, ::-1] if mirror else image
        spectrum = np.fft.rfft(source[band], axis=1)
        reference_spectrum = np.fft.rfft(reference[band], axis=1)
        correlation = np.fft.irfft(np.conj(spectrum) * reference_spectrum, n=image.shape[1], axis=1).sum(axis=0)
        shift = int(np.argmax(correlation))
        value = float(np.sum(zscore(np.roll(source, shift, axis=1)[band]) * target))
        if value > best[0]:
            best = (value, shift, mirror)
    return best


# ---- 天体ごとの処理 ----------------------------------------------------------------------------

def prepare_sun(sources, rows):
    glb = Glb.Glb(source_path(sources, "sun-vtad"))
    linear, name, fallback = mesh_uv_reproject(glb, glb.primitives()[0], 2048, 1024)
    save_jpeg(to_image(linear), "Sun.jpg", rows, ["sun-vtad"],
              "glb embedded %s reprojected via model mesh UV (ray cast, barycentric UV, bilinear in linear) "
              "-> 2048x1024 equirectangular; longitude origin arbitrary (model +X)" % name,
              {"missedPixels": 0, "fallbackPixels": fallback})


def prepare_mercury(sources, rows):
    image = Image.open(source_path(sources, "mercury-messenger-pia15063")).convert("L")
    data = np.asarray(image, dtype=np.float64)
    height = data.shape[0]
    # 北極付近に撮影されていない黒い領域がある。上下 4% の行だけ、黒画素を同じ行の有効画素の平均で埋める。
    filled = 0
    polar_rows = int(height * 0.04)
    for row in list(range(polar_rows)) + list(range(height - polar_rows, height)):
        invalid = data[row] < 3
        if invalid.any() and (~invalid).any():
            data[row, invalid] = data[row, ~invalid].mean()
            filled += int(invalid.sum())
    gray = Image.fromarray(np.clip(data + 0.5, 0, 255).astype(np.uint8), mode="L").convert("RGB")
    save_jpeg(resize_linear(gray, (4096, 2048)), "Mercury.jpg", rows, ["mercury-messenger-pia15063"],
              "MESSENGER MDIS global mosaic 6132x3066 simple cylindrical (0 deg at centre); polar no-data pixels "
              "(rows within 4%% of the poles) filled with the row mean; Lanczos in linear -> 4096x2048",
              {"polarPixelsFilled": filled})


def prepare_venus(sources, rows):
    image = Image.open(source_path(sources, "venus-magellan"))
    output = resize_linear(image, (2048, 1024))
    lum = luminance(to_linear(output))
    height, width = lum.shape
    band = slice(int((90 - 75) / 180 * height), int((90 - 55) / 180 * height))
    kernel = np.ones(int(width / 36)) / int(width / 36)
    profile = np.convolve(np.r_[lum[band].mean(0), lum[band].mean(0)], kernel, "same")[:width]
    brightest = (np.argmax(profile) + 0.5) / width * 360 - 180
    delta = (brightest - 3.0 + 180) % 360 - 180
    if abs(delta) > VALIDATION["venusMaxwellLongitudeToleranceDeg"]:
        raise RuntimeError("Venus longitude check failed: brightest 55-75N at %.1f deg" % brightest)
    save_jpeg(output, "Venus.jpg", rows, ["venus-magellan"],
              "Magellan radar mosaic 1440x720 (0 deg at centre); Lanczos in linear -> 2048x1024",
              {"maxwellMontesLongitudeDeg": round(float(brightest), 2), "expectedDeg": 3.0})


# 単球では大気を描かないため、レイリー散乱の光路輝度を近似する線形の加算色（R, G, B）。
EARTH_ATMOSPHERE_HAZE_LINEAR = (0.02, 0.045, 0.12)


def prepare_earth(sources, rows):
    image = Image.open(source_path(sources, "earth-bmng-200412"))
    linear = to_linear(resize_linear(image, (4096, 2048)))
    # BMNG は大気を除いた地表の反射率で、海は sRGB (3, 8, 26) 程度とほぼ黒い。宇宙から見た地球の海が青く見えるのは
    # 大気のレイリー散乱の光路輝度なので、単球（大気なし）の代わりに青い加算を screen 合成で焼き込む。
    haze = np.array(EARTH_ATMOSPHERE_HAZE_LINEAR)
    linear = 1.0 - (1.0 - linear) * (1.0 - haze)
    save_jpeg(to_image(np.clip(linear, 0.0, 1.0)), "Earth.jpg", rows, ["earth-bmng-200412"],
              "Blue Marble NG December 5400x2700 (0 deg at centre); Lanczos in linear -> 4096x2048; "
              "atmosphere haze screen-blended in linear " + str(EARTH_ATMOSPHERE_HAZE_LINEAR),
              {"oceanSrgbMean": [round(float(v), 1) for v in
                                 (R.linear_to_srgb(linear[900:1100, 0:300].reshape(-1, 3).mean(0)) * 255.0)]})


def prepare_moon(sources, rows):
    image = Image.open(source_path(sources, "moon-lroc-4k"))
    data = np.asarray(image)
    if data.dtype != np.uint8:
        data = (data.astype(np.float64) / np.iinfo(data.dtype).max * 255.0 + 0.5).astype(np.uint8)
    moon = Image.fromarray(data[..., :3] if data.ndim == 3 else data).convert("RGB")
    if moon.size != (4096, 2048):
        moon = resize_linear(moon, (4096, 2048))
    save_jpeg(moon, "Moon.jpg", rows, ["moon-lroc-4k"],
              "SVS CGI Moon Kit LROC color 4096x2048 16-bit sRGB (0 deg at centre) -> 8-bit sRGB")


def prepare_mars(sources, rows):
    glb = Glb.Glb(source_path(sources, "mars-vtad"))
    primitive = glb.primitives()[0]
    image, name = glb_texture(glb, primitive)
    atlas = to_linear(image)
    faces = cube_faces(primitive)
    shift_pixels = int(round(VALIDATION["marsLongitudeShiftDeg"] / 360 * 2048))
    linear = np.roll(R.sample_bilinear(atlas, gnomonic_cube_uv(faces, 2048, 1024)), shift_pixels, axis=1)
    # 検証: Viking 図（NASA 3D Resources、0° 中心）と同じ規約に揃ったことを確かめる。
    reference = Image.open(source_path(sources, "mars-reference-viking"))
    reference_lum = luminance(to_linear(reference.resize((512, 256), Image.BILINEAR)))
    small = luminance(R.sample_bilinear(atlas, gnomonic_cube_uv(faces, 512, 256)))
    small = np.roll(small, int(round(VALIDATION["marsLongitudeShiftDeg"] / 360 * 512)), axis=1)
    correlation, residual_shift, mirror = best_longitude_alignment(small, reference_lum, slice(30, 226))
    residual_deg = ((residual_shift * 360 / 512) + 180) % 360 - 180
    if (correlation < VALIDATION["marsMinCorrelation"] or mirror
            or abs(residual_deg) > VALIDATION["marsShiftToleranceDeg"]):
        raise RuntimeError("Mars validation failed: r=%.3f residual=%.1f mirror=%s" % (correlation, residual_deg, mirror))
    save_jpeg(to_image(linear), "Mars.jpg", rows, ["mars-vtad"],
              "glb embedded %s is a gnomonic cube map (4x3 cross); face frames fitted from the model mesh; "
              "converted to 2048x1024 equirectangular, bilinear in linear; longitude shifted by %.0f deg to put "
              "0 deg at the centre" % (name, VALIDATION["marsLongitudeShiftDeg"]),
              {"reference": "mars-reference-viking", "correlation": round(correlation, 4),
               "residualShiftDeg": round(float(residual_deg), 2), "mirror": mirror})


def prepare_jupiter(sources, rows):
    image = Image.open(source_path(sources, "jupiter-cassini-pia07782")).convert("RGB")
    source = to_linear(image)
    source_height, source_width = source.shape[:2]  # 1801 x 3601、両端を含む格子登録
    width, height = 4096, 2048
    lon = (np.arange(width) + 0.5) / width * 360.0 - 180.0
    lat = 90.0 - (np.arange(height) + 0.5) / height * 180.0
    x = (lon + 180.0) / 360.0 * (source_width - 1)
    y = (90.0 - lat) / 180.0 * (source_height - 1)
    grid_x, grid_y = np.meshgrid(x, y)
    x0 = np.floor(grid_x).astype(int)
    y0 = np.floor(grid_y).astype(int)
    fx = (grid_x - x0)[..., None]
    fy = (grid_y - y0)[..., None]
    x1 = np.minimum(x0 + 1, source_width - 1)
    y1 = np.minimum(y0 + 1, source_height - 1)
    linear = ((source[y0, x0] * (1 - fx) + source[y0, x1] * fx) * (1 - fy)
              + (source[y1, x0] * (1 - fx) + source[y1, x1] * fx) * fy)
    # 検証: NASA 3D モデルの木星（メッシュ UV）と経度方向の鏡像がないことを確かめる。
    glb = Glb.Glb(source_path(sources, "jupiter-vtad"))
    vtad, _, _ = mesh_uv_reproject(glb, glb.primitives()[0], 512, 256)
    rows_index = np.arange(256)
    vtad_lum = luminance(vtad)
    stretched = np.array([np.interp(127.5 + (rows_index - 127.5) / 1.3, rows_index, vtad_lum[:, c])
                          for c in range(512)]).T
    cassini_small = luminance(to_linear(image.resize((512, 256), Image.BILINEAR)))
    correlation, _, mirror = best_longitude_alignment(stretched, cassini_small, slice(40, 216))
    if mirror:
        raise RuntimeError("Jupiter Cassini map appears mirrored against the NASA 3D model (r=%.3f)" % correlation)
    save_jpeg(to_image(linear), "Jupiter.jpg", rows, ["jupiter-cassini-pia07782"],
              "Cassini cylindrical map 3601x1801 grid-registered (planetocentric latitude) -> pixel-centred "
              "4096x2048, bilinear in linear; longitude origin as published (Jupiter features drift)",
              {"mirrorCheckAgainst": "jupiter-vtad", "mirror": mirror, "correlation": round(correlation, 4)})


def prepare_saturn(sources, rows):
    glb = Glb.Glb(source_path(sources, "saturn-vtad"))
    primitives = glb.primitives()
    body = next(p for p in primitives if p.node_name.startswith("Saturn"))
    linear, name, fallback = mesh_uv_reproject(glb, body, 4096, 2048)
    save_jpeg(to_image(linear), "Saturn.jpg", rows, ["saturn-vtad"],
              "glb embedded %s reprojected via model mesh UV -> 4096x2048 equirectangular (the atlas is baked "
              "for the model mesh: bands are straightest with mesh UV, row variance ratio lower than gnomonic); "
              "longitude origin arbitrary" % name,
              {"missedPixels": 0, "fallbackPixels": fallback})
    ring = next(p for p in primitives if p.node_name == "RingsTop")
    radius = np.hypot(ring.positions[:, 0], ring.positions[:, 2])
    design = np.c_[radius, np.ones_like(radius)]
    coefficients, _, _, _ = np.linalg.lstsq(design, ring.uvs[:, 0], rcond=None)
    residual = float(np.abs(design @ coefficients - ring.uvs[:, 0]).max())
    if residual > 1e-4:
        raise RuntimeError("ring u is not linear in radius (residual %.2e)" % residual)
    equatorial = float(np.max(np.hypot(body.positions[:, 0], body.positions[:, 2])))
    inner = (0.0 - coefficients[1]) / coefficients[0] / equatorial
    outer = (1.0 - coefficients[1]) / coefficients[0] / equatorial
    strip, strip_name = glb_texture(glb, ring)
    path = os.path.join(PROJECT, TEXTURES, "SaturnRing.png")
    strip.convert("RGBA").save(path, optimize=True)
    record(path, rows, ["saturn-vtad"],
           "glb embedded %s (u = radius, v constant) saved as RGBA; u=0 at %.6f and u=1 at %.6f equatorial "
           "radii, fitted from the model ring mesh" % (strip_name, inner, outer),
           {"innerRadiusInEquatorialRadii": round(inner, 6), "outerRadiusInEquatorialRadii": round(outer, 6),
            "linearFitResidual": residual}, strip.size)


def prepare_ice_giant(sources, rows, source_id, name):
    glb = Glb.Glb(source_path(sources, source_id))
    linear, image_name, fallback = mesh_uv_reproject(glb, glb.primitives()[0], 1024, 512)
    save_jpeg(to_image(linear), name, rows, [source_id],
              "glb embedded %s (cylindrically mapped sphere) reprojected via model mesh UV -> 1024x512; "
              "longitude origin arbitrary" % image_name,
              {"missedPixels": 0, "fallbackPixels": fallback})


# ---- 自己テスト ----------------------------------------------------------------------------

def self_test():
    """合成の緯度経度球と合成立方体マップで、再投影の往復誤差が 0.5 texel 未満であることを確かめる。"""
    width, height = 256, 128
    lon_segments, lat_segments = 96, 48
    lon = np.linspace(-np.pi, np.pi, lon_segments + 1)
    lat = np.linspace(np.pi / 2, -np.pi / 2, lat_segments + 1)
    lon_grid, lat_grid = np.meshgrid(lon, lat)
    positions = np.stack([np.cos(lat_grid) * np.cos(lon_grid), np.sin(lat_grid),
                          -np.cos(lat_grid) * np.sin(lon_grid)], axis=-1).reshape(-1, 3)
    uvs = np.stack([(lon_grid + np.pi) / (2 * np.pi), (np.pi / 2 - lat_grid) / np.pi], axis=-1).reshape(-1, 2)
    indices = []
    stride = lon_segments + 1
    for row in range(lat_segments):
        for column in range(lon_segments):
            a = row * stride + column
            indices += [[a, a + stride, a + 1], [a + 1, a + stride, a + stride + 1]]
    uv_map, missed, _ = R.reproject_uv(positions, uvs, np.array(indices), width, height)
    expected_u = (np.arange(width) + 0.5) / width
    expected_v = (np.arange(height) + 0.5) / height
    # 合成メッシュの極の三角形は頂点が 1 点に縮退して補間が崩れるので、緯度 ±80° 以内で評価する。
    inner = slice(int(height * 10 / 180), int(height * 170 / 180))
    error_u = np.abs(uv_map[inner, :, 0] - expected_u[None, :]).max() * width
    error_v = np.abs(uv_map[inner, :, 1] - expected_v[inner, None]).max() * height
    print("self-test mesh-uv (|lat|<80): missed=%d max|du|=%.3f texel max|dv|=%.3f texel" % (missed, error_u, error_v))
    ok = missed == 0 and error_u < 0.5 and error_v < 0.5
    # 立方体マップの往復: 合成の方向ベクトル場を gnomonic 立方体へ書き、正距円筒へ戻して方向を比べる。
    faces = [(0, 1, np.array([-1.0, 0, 0]), np.array([0, 0, 1.0]), np.array([0, -1.0, 0])),
             (1, 1, np.array([0, 0, 1.0]), np.array([1.0, 0, 0]), np.array([0, -1.0, 0])),
             (2, 1, np.array([1.0, 0, 0]), np.array([0, 0, -1.0]), np.array([0, -1.0, 0])),
             (3, 1, np.array([0, 0, -1.0]), np.array([-1.0, 0, 0]), np.array([0, -1.0, 0])),
             (2, 0, np.array([0, 1.0, 0]), np.array([0, 0, -1.0]), np.array([1.0, 0, 0])),
             (0, 2, np.array([0, -1.0, 0]), np.array([0, 0, 1.0]), np.array([1.0, 0, 0]))]
    atlas_width, atlas_height = 1024, 768
    atlas = np.zeros((atlas_height, atlas_width, 3))
    cell = 256
    for column, row, normal, axis_u, axis_v in faces:
        s = (np.arange(cell) + 0.5) / cell * 2 - 1
        ss, tt = np.meshgrid(s, s)
        direction = normal + ss[..., None] * axis_u + tt[..., None] * axis_v
        atlas[row * cell:(row + 1) * cell, column * cell:(column + 1) * cell] = \
            direction / np.linalg.norm(direction, axis=-1, keepdims=True)
    sampled = R.sample_bilinear(atlas, gnomonic_cube_uv(faces, width, height))
    sampled /= np.linalg.norm(sampled, axis=-1, keepdims=True)
    angle = np.degrees(np.arccos(np.clip(np.sum(sampled * R.pixel_directions(width, height), axis=-1), -1, 1)))
    texel = 90.0 / cell
    print("self-test cube: max angular error %.3f deg (texel %.3f deg)" % (angle.max(), texel))
    return 0 if ok and angle.max() < texel else 1


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--only", nargs="*", help="process only these bodies (e.g. Mars Saturn)")
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    sources = json.load(open(os.path.join(EXTERNAL, "sources.json"), encoding="utf-8"))
    steps = {
        "Sun": prepare_sun, "Mercury": prepare_mercury, "Venus": prepare_venus, "Earth": prepare_earth,
        "Moon": prepare_moon, "Mars": prepare_mars, "Jupiter": prepare_jupiter, "Saturn": prepare_saturn,
        "Uranus": lambda s, r: prepare_ice_giant(s, r, "uranus-vtad", "Uranus.jpg"),
        "Neptune": lambda s, r: prepare_ice_giant(s, r, "neptune-vtad", "Neptune.jpg"),
    }
    selected = args.only or list(steps)
    manifest = {"schemaVersion": 1, "generatedBy": SCRIPT, "convention":
                "equirectangular, pixel-centred, u=0.5 at longitude 0, east increases with u, north at the top",
                "files": []}
    if os.path.exists(MANIFEST) and args.only:
        manifest = json.load(open(MANIFEST, encoding="utf-8"))
    rows = []
    for body in selected:
        steps[body](sources, rows)
    written = {row["path"] for row in rows}
    manifest["files"] = [row for row in manifest["files"] if row["path"] not in written] + rows
    manifest["files"].sort(key=lambda row: row["path"])
    with open(MANIFEST, "w", encoding="utf-8", newline="\n") as stream:
        json.dump(manifest, stream, ensure_ascii=False, indent=2)
        stream.write("\n")
    print("files=%d" % len(manifest["files"]))
    return 0


if __name__ == "__main__":
    sys.exit(main())
