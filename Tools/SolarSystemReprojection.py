"""NASA 3D モデル（glb）の内蔵テクスチャを、正距円筒図（2:1）へ再投影する。

VTAD の天体モデルは球を立方体展開した独自配置のアトラス（4:3）を貼っていて、UV は緯度経度に
線形ではない。ここではモデル自身のメッシュと UV を正本とし、出力画素の方向へ中心から光線を飛ばして
当たった三角形の重心座標で UV を補間し、アトラスを線形色空間で双線形サンプルする。

出力の規約（SolarSystem デモ共通。Assets/Omni/Demo/SolarSystem のメッシュ UV と一致させる）:
- 列 x の画素中心の経度 λ = ((x + 0.5) / W) * 2π − π（u=0.5 が経度 0、東へ u が増える）
- 行 y の画素中心の緯度 φ = π/2 − ((y + 0.5) / H) * π（画像の上端が北）
- glTF（右手系、+Y 上）での方向 d = (cosφ cosλ, sinφ, −cosφ sinλ)（+Y から見て東が反時計回り）
"""
import numpy as np


def srgb_to_linear(values):
    values = np.asarray(values, dtype=np.float64)
    return np.where(values <= 0.04045, values / 12.92, ((values + 0.055) / 1.055) ** 2.4)


def linear_to_srgb(values):
    values = np.clip(np.asarray(values, dtype=np.float64), 0.0, 1.0)
    return np.where(values <= 0.0031308, values * 12.92, 1.055 * values ** (1 / 2.4) - 0.055)


def pixel_directions(width, height, rows=None):
    """出力画素中心の方向（glTF 座標）を返す。rows を指定するとその行だけ。"""
    xs = (np.arange(width) + 0.5) / width * 2 * np.pi - np.pi
    ys = np.arange(height) if rows is None else np.asarray(rows)
    lat = np.pi / 2 - (ys + 0.5) / height * np.pi
    lon_grid, lat_grid = np.meshgrid(xs, lat)
    cos_lat = np.cos(lat_grid)
    return np.stack([cos_lat * np.cos(lon_grid), np.sin(lat_grid), -cos_lat * np.sin(lon_grid)], axis=-1)


def _ray_hits(directions, v0, v1, v2, eps):
    """原点からの光線と三角形の交差（Möller–Trumbore）。重心 (u, v) と命中マスクを返す。"""
    edge1 = v1 - v0
    edge2 = v2 - v0
    p = np.cross(directions, edge2)
    det = p @ edge1
    safe = np.where(np.abs(det) < 1e-18, 1e-18, det)
    inv = 1.0 / safe
    s = -v0
    u = (p @ s) * inv
    q = np.cross(s, edge1)
    v = (directions @ q) * inv
    t = (q @ edge2) * inv
    hit = (np.abs(det) >= 1e-18) & (u >= -eps) & (v >= -eps) & (u + v <= 1 + eps) & (t > 0)
    return u, v, hit


def reproject_uv(positions, uvs, indices, width, height, center=None, eps=1e-9):
    """各出力画素の命中三角形から補間した UV（glTF 規約）を返す。

    戻り値: (uv_map (H, W, 2), missed_count, fallback_count)。
    未命中の画素は許容誤差を広げて再判定し、それでも外れた画素数を missed_count に数える。
    """
    center = np.zeros(3) if center is None else np.asarray(center, dtype=np.float64)
    vertices = positions - center
    uv_map = np.full((height, width, 2), np.nan)
    filled = np.zeros((height, width), dtype=bool)
    tri = vertices[indices]
    # 大円の辺は頂点より極側へ膨らむので、辺上の標本点から緯度・経度の範囲を求める。
    weights = np.linspace(0.0, 1.0, 9)
    samples = []
    for a, b in ((0, 1), (1, 2), (2, 0)):
        samples.append(tri[:, a, None, :] * (1 - weights)[None, :, None] + tri[:, b, None, :] * weights[None, :, None])
    edge_points = np.concatenate(samples, axis=1)
    directions = edge_points / np.linalg.norm(edge_points, axis=2, keepdims=True)
    lon = np.arctan2(-directions[..., 2], directions[..., 0])
    lat = np.arcsin(np.clip(directions[..., 1], -1, 1))
    pole_north = _contains_axis(tri, np.array([0.0, 1.0, 0.0]))
    pole_south = _contains_axis(tri, np.array([0.0, -1.0, 0.0]))
    pixel_lat = np.pi / height
    pixel_lon = 2 * np.pi / width
    for index in range(len(indices)):
        v0, v1, v2 = tri[index]
        lats = lat[index]
        lons = lon[index].copy()
        lat_margin = max(0.25 * (lats.max() - lats.min()), 2 * pixel_lat)
        lat_min = lats.min() - lat_margin
        lat_max = lats.max() + lat_margin
        if pole_north[index] or pole_south[index]:
            lon_min, lon_max = -np.pi, np.pi
            if pole_north[index]:
                lat_max = np.pi / 2
            if pole_south[index]:
                lat_min = -np.pi / 2
        else:
            if lons.max() - lons.min() > np.pi:
                lons = np.where(lons < 0, lons + 2 * np.pi, lons)
            cos_lat = max(np.cos(min(abs(lat_min), abs(lat_max), np.pi / 2 - 1e-6)), 1e-3)
            lon_margin = max(0.25 * (lons.max() - lons.min()), 2 * pixel_lon / cos_lat)
            lon_min = lons.min() - lon_margin
            lon_max = lons.max() + lon_margin
            if lon_max - lon_min >= 2 * np.pi:
                lon_min, lon_max = -np.pi, np.pi
        row0 = max(int(np.floor((np.pi / 2 - min(lat_max, np.pi / 2)) / np.pi * height - 0.5)), 0)
        row1 = min(int(np.ceil((np.pi / 2 - max(lat_min, -np.pi / 2)) / np.pi * height - 0.5)), height - 1)
        col0 = int(np.floor((lon_min + np.pi) / (2 * np.pi) * width - 0.5))
        col1 = int(np.ceil((lon_max + np.pi) / (2 * np.pi) * width - 0.5))
        rows = np.arange(row0, row1 + 1)
        cols = np.arange(col0, col1 + 1) % width
        cols = np.unique(cols)
        sub_lat = np.pi / 2 - (rows + 0.5) / height * np.pi
        sub_lon = (cols + 0.5) / width * 2 * np.pi - np.pi
        lon_grid, lat_grid = np.meshgrid(sub_lon, sub_lat)
        cos_lat = np.cos(lat_grid)
        d = np.stack([cos_lat * np.cos(lon_grid), np.sin(lat_grid), -cos_lat * np.sin(lon_grid)], axis=-1)
        u, v, hit = _ray_hits(d.reshape(-1, 3), v0, v1, v2, eps)
        hit = hit.reshape(len(rows), len(cols))
        if not hit.any():
            continue
        rr, cc = np.meshgrid(rows, cols, indexing="ij")
        target = hit & ~filled[rr, cc]
        if not target.any():
            continue
        uu = u.reshape(hit.shape)[target]
        vv = v.reshape(hit.shape)[target]
        tuv = uvs[indices[index]]
        interpolated = (1 - uu - vv)[:, None] * tuv[0] + uu[:, None] * tuv[1] + vv[:, None] * tuv[2]
        uv_map[rr[target], cc[target]] = interpolated
        filled[rr[target], cc[target]] = True
    missed = int((~filled).sum())
    fallback = 0
    if missed:
        fallback = _fill_missing(uv_map, filled, tri, uvs[indices], width, height)
        missed = int(np.isnan(uv_map[..., 0]).sum())
    return uv_map, missed, fallback


def _contains_axis(tri, axis):
    """三角形が軸方向の光線に当たるか（極を含む三角形の判定）。"""
    result = np.zeros(len(tri), dtype=bool)
    for index, (v0, v1, v2) in enumerate(tri):
        _, _, hit = _ray_hits(axis[None, :], v0, v1, v2, 1e-12)
        result[index] = bool(hit[0])
    return result


def _fill_missing(uv_map, filled, tri, tri_uvs, width, height):
    """数値誤差で外れた画素を、重心座標の最小値が最大の三角形で埋める（件数を返す）。"""
    rows, cols = np.nonzero(~filled)
    directions = pixel_directions(width, height)[rows, cols]
    count = 0
    for pixel, direction in enumerate(directions):
        best = None
        best_score = -np.inf
        for index, (v0, v1, v2) in enumerate(tri):
            u, v, _ = _ray_hits(direction[None, :], v0, v1, v2, 1.0)
            score = min(u[0], v[0], 1 - u[0] - v[0])
            if score > best_score:
                best_score = score
                best = (index, u[0], v[0])
        index, u, v = best
        uv_map[rows[pixel], cols[pixel]] = (1 - u - v) * tri_uvs[index][0] + u * tri_uvs[index][1] + v * tri_uvs[index][2]
        count += 1
    return count


def sample_bilinear(image_linear, uv_map):
    """glTF 規約の UV（v=0 が上端）でアトラスを双線形サンプルする。image_linear は (h, w, c) の線形値。"""
    height, width = image_linear.shape[:2]
    x = uv_map[..., 0] * width - 0.5
    y = uv_map[..., 1] * height - 0.5
    x0 = np.floor(x).astype(np.int64)
    y0 = np.floor(y).astype(np.int64)
    fx = (x - x0)[..., None]
    fy = (y - y0)[..., None]
    x0c = np.clip(x0, 0, width - 1)
    x1c = np.clip(x0 + 1, 0, width - 1)
    y0c = np.clip(y0, 0, height - 1)
    y1c = np.clip(y0 + 1, 0, height - 1)
    top = image_linear[y0c, x0c] * (1 - fx) + image_linear[y0c, x1c] * fx
    bottom = image_linear[y1c, x0c] * (1 - fx) + image_linear[y1c, x1c] * fx
    return top * (1 - fy) + bottom * fy
