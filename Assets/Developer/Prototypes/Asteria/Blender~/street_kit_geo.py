# -*- coding: utf-8 -*-
"""
Asteria 夜の通りのキット（DevelopmentDocs/Plans/AsteriaStreetKit.md）の幾何・仕上げ（finish）・部品の入れ物。bpy に依存しない（Blender の外でも数え方を試せる）。

契約座標 = Blender の座標 (x, y, z)、z が上。壁の部品は frame 'wall'（x = 壁の外装の面から通りへの距離 d、y = 北への距離 s、z = 床からの高さ）。
面の入れ物は build_kit.MB を継ぎ、面ごとに finish の番号と頂点の法線を足す。頂点は面ごとに別（UV0 は面ごとの平面投影のため）で、
Blender へ渡すときに (位置, 法線, UV0, finish) が同じ頂点だけを 1 つにまとめる。
"""
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import build_kit as K

RADIANCE_SCALE = 12.0
SHEET_W_M = K.SHEET_W_M
EDGE_LIMIT = 6.0           # 辺の最長（契約は 6 m 以下。薄い面の対角線は EDGE_TOLERANCE だけ超えてよい）
EDGE_TOLERANCE = 1.005
FLOOR_EDGE_LIMIT = 2.0     # 床の高さの部品（z の最大 < 0.05）は 2 m 以下
VERTEX_LIMIT = 2500
FLOOR_Z = 0.05

COLORS = {
    'cyan': (0.18, 0.78, 1.00),
    'orange': (1.00, 0.42, 0.08),
    'red': (1.00, 0.08, 0.04),
    'white': (0.85, 0.92, 1.00),
    'eye': (0.40, 0.90, 1.00),
}

# paint: (番号, 名前, 色, 金属度, 粗さ, UV2 = extra)。値は契約「3.3」の表（AsteriaStreetLayout の塗り。新しい塗りは暫定）
PAINTS = [
    (0, 'steel', (0.17, 0.18, 0.20), 0.80, 0.42, (0.051, 0.054, 0.060, 1.42)),
    (1, 'metal', (0.06, 0.065, 0.075), 0.75, 0.38, (0.0225, 0.024375, 0.028125, 1.38)),
    (2, 'dark', (0.015, 0.016, 0.02), 0.50, 0.50, (0.01125, 0.012, 0.015, 1.5)),
    (3, 'pipe', (0.20, 0.21, 0.23), 0.90, 0.28, (0.030, 0.0315, 0.0345, 1.28)),
    (4, 'grate', (0.04, 0.04, 0.045), 0.80, 0.45, (0.012, 0.012, 0.0135, 1.45)),
    (5, 'crate', (0.35, 0.22, 0.06), 0.30, 0.50, (0.245, 0.154, 0.042, 1.5)),
    (6, 'body', (0.55, 0.56, 0.58), 0.80, 0.32, (0.165, 0.168, 0.174, 1.32)),
    (7, 'joint', (0.05, 0.05, 0.06), 0.70, 0.40, (0.0225, 0.0225, 0.027, 1.4)),
    (8, 'vehicle', (0.12, 0.13, 0.15), 0.85, 0.25, (0.027, 0.02925, 0.03375, 1.25)),
    (9, 'industrial', (0.85, 0.52, 0.08), 0.30, 0.45, (0.595, 0.364, 0.056, 1.45)),
]
# emit: (番号, 名前, 色, 倍率)。UV2.rgb = 色 × RADIANCE_SCALE × 倍率
EMITS = [
    (16, 'emit_cyan', 'cyan', 1.0),
    (17, 'emit_cyan_055', 'cyan', 0.55),
    (18, 'emit_cyan_02', 'cyan', 0.2),
    (19, 'emit_orange', 'orange', 1.0),
    (20, 'emit_orange_09', 'orange', 0.9),
    (21, 'emit_red', 'red', 1.0),
    (22, 'emit_white', 'white', 1.0),
    (23, 'emit_eye', 'eye', 1.0),
]
FIN = {}
FINISH_TABLE = []
for _i, _n, _c, _m, _r, _x in PAINTS:
    FIN[_n] = _i
    FINISH_TABLE.append({'index': _i, 'name': _n, 'type': 'paint', 'band': -1, 'tag': 0.0, 'extra': [round(v, 6) for v in _x],
                         'blender': {'baseColor': list(_c), 'metallic': _m, 'roughness': _r}})
for _i, _n, _cn, _g in EMITS:
    FIN[_n] = _i
    _col = COLORS[_cn]
    FINISH_TABLE.append({'index': _i, 'name': _n, 'type': 'emit', 'band': -1, 'tag': 1.0,
                         'extra': [round(c * RADIANCE_SCALE * _g, 6) for c in _col] + [0.0],
                         'blender': {'baseColor': [round(c * _g, 6) for c in _col], 'metallic': 0.0, 'roughness': 0.5}})
FINISH_BY_INDEX = {f['index']: f for f in FINISH_TABLE}
EMIT_COLOR = {f[1]: (COLORS[f[2]], f[3]) for f in EMITS}     # emit の finish 名 -> (色, 倍率)

TIER_LAYERS = {   # 層 -> 入る段（契約「2.1」）
    'Pipes': 1, 'Structure': 1, 'Bridges': 1,
    'Fittings': 2, 'Machines': 2, 'Catwalk': 2, 'Rail': 2, 'FloorMarks': 2,
    'Detail': 3, 'Movers': 3,
}


# ---------------------------------------------------------------- ベクトル
def vadd(a, b): return (a[0] + b[0], a[1] + b[1], a[2] + b[2])
def vsub(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def vmul(a, k): return (a[0] * k, a[1] * k, a[2] * k)
def vdot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def vcross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def vlen(a): return math.sqrt(vdot(a, a))


def vnorm(a):
    n = vlen(a)
    return (a[0] / n, a[1] / n, a[2] / n) if n > 1e-12 else (0.0, 0.0, 1.0)


def rot_x(a):
    c, s = math.cos(a), math.sin(a)
    return ((1, 0, 0), (0, c, -s), (0, s, c))


def rot_y(a):
    c, s = math.cos(a), math.sin(a)
    return ((c, 0, s), (0, 1, 0), (-s, 0, c))


def rot_z(a):
    c, s = math.cos(a), math.sin(a)
    return ((c, -s, 0), (s, c, 0), (0, 0, 1))


def mat_apply(m, p): return (m[0][0] * p[0] + m[0][1] * p[1] + m[0][2] * p[2],
                             m[1][0] * p[0] + m[1][1] * p[1] + m[1][2] * p[2],
                             m[2][0] * p[0] + m[2][1] * p[1] + m[2][2] * p[2])


def mat_mul(a, b):
    return tuple(tuple(sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)) for i in range(3))


def basis_columns(x, y, z):
    return ((x[0], y[0], z[0]), (x[1], y[1], z[1]), (x[2], y[2], z[2]))


def split_counts(lu, lv, limit):
    """長方形 lu × lv を、小さな長方形の対角線が limit 以下になる最小の分割（nu, nv）。"""
    nu = nv = 1
    while math.hypot(lu / nu, lv / nv) > limit * EDGE_TOLERANCE:
        if lu / nu >= lv / nv:
            nu += 1
        else:
            nv += 1
    return nu, nv


def planar_uv(pts, n):
    """面ごとの平面投影（面の法線に最も近い軸、m / 32）。"""
    ax = max(range(3), key=lambda i: abs(n[i]))
    ui, vi = {0: (1, 2), 1: (0, 2), 2: (0, 1)}[ax]
    return [(p[ui] / SHEET_W_M, p[vi] / SHEET_W_M) for p in pts]


def newell(pts):
    n = [0.0, 0.0, 0.0]
    for i in range(len(pts)):
        a, b = pts[i], pts[(i + 1) % len(pts)]
        n[0] += (a[1] - b[1]) * (a[2] + b[2])
        n[1] += (a[2] - b[2]) * (a[0] + b[0])
        n[2] += (a[0] - b[0]) * (a[1] + b[1])
    return n


# ---------------------------------------------------------------- 幾何
class Geo(K.MB):
    """面の入れ物。faces = [(pts, uvs)]（build_kit.MB と同じ）、normals = 面ごとの角の法線、finish = 面ごとの finish の番号。"""

    def __init__(self, limit=EDGE_LIMIT):
        super().__init__()
        self.limit = limit
        self.normals = []
        self.finish = []

    # -- 面 1 枚
    def add(self, pts, outward, fin, nrm=None):
        """pts は凸の多角形。outward は面の外向きの目安（巻きをそろえる）。nrm は角ごとの法線（None は面の法線）。"""
        if isinstance(fin, str):
            fin = FIN[fin]
        keep = [i for i in range(len(pts)) if max(abs(pts[i][k] - pts[i - 1][k]) for k in range(3)) > 1e-6]
        if len(keep) < len(pts):
            pts = [pts[i] for i in keep]
            nrm = [nrm[i] for i in keep] if nrm is not None else None
        if len(pts) < 3:
            return
        n = newell(pts)
        area2 = vdot(n, n)
        if area2 < 1e-12:
            return
        if vdot(n, outward) < 0:
            pts = pts[::-1]
            nrm = nrm[::-1] if nrm is not None else None
            n = (-n[0], -n[1], -n[2])
        fn = vnorm(n)
        uvs = planar_uv(pts, fn)
        before = len(self.faces)
        super().face(pts, uvs, fn)
        if len(self.faces) == before:
            return
        rounded = self.faces[-1][0]
        if len(rounded) != len(pts):          # MB が点を落としたときは作り直す（通常は起きない）
            self.faces.pop()
            return
        self.normals.append([tuple(round(c, 6) for c in (vnorm(q) if nrm is not None else fn)) for q in (nrm if nrm is not None else [fn] * len(pts))])
        self.finish.append(fin)

    def grid(self, origin, u, v, outward, fin, nu=None, nv=None):
        """origin から u・v の平行四辺形を、辺の最長（self.limit）を守る格子の四角形にして足す。"""
        if nu is None:
            nu, nv = split_counts(vlen(u), vlen(v), self.limit)
        for i in range(nu):
            for j in range(nv):
                p00 = vadd(origin, vadd(vmul(u, i / nu), vmul(v, j / nv)))
                p10 = vadd(p00, vmul(u, 1.0 / nu))
                p01 = vadd(p00, vmul(v, 1.0 / nv))
                p11 = vadd(p10, vmul(v, 1.0 / nv))
                self.add([p00, p10, p11, p01], outward, fin)

    # -- 箱
    def box(self, c, size, fin, omit='', rot=None):
        """中心 c・大きさ size の箱。omit は作らない面（x = −x の面、X = +x の面、y・Y・z・Z も同様。回転後も箱の局所の軸で数える）。"""
        h = [size[0] / 2, size[1] / 2, size[2] / 2]
        R = rot if rot is not None else ((1, 0, 0), (0, 1, 0), (0, 0, 1))
        for ax in range(3):
            for sg in (-1, 1):
                key = ('x', 'y', 'z')[ax]
                if (key if sg < 0 else key.upper()) in omit:
                    continue
                ua, va = (ax + 1) % 3, (ax + 2) % 3
                ctr = [0.0, 0.0, 0.0]; ctr[ax] = sg * h[ax]
                u = [0.0, 0.0, 0.0]; u[ua] = 2 * h[ua]
                v = [0.0, 0.0, 0.0]; v[va] = 2 * h[va]
                nrm = [0.0, 0.0, 0.0]; nrm[ax] = float(sg)
                o_local = (ctr[0] - u[0] / 2 - v[0] / 2, ctr[1] - u[1] / 2 - v[1] / 2, ctr[2] - u[2] / 2 - v[2] / 2)
                origin = vadd(c, mat_apply(R, o_local))
                self.grid(origin, mat_apply(R, tuple(u)), mat_apply(R, tuple(v)), mat_apply(R, tuple(nrm)), fin)

    def bbox(self, lo, hi, fin, omit='', rot=None):
        """最小・最大の角で指定する箱。"""
        self.box(((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2), (hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]), fin, omit, rot)

    def beam(self, a, b, w, h, fin, up=(0.0, 0.0, 1.0), omit=''):
        """a から b へ伸びる断面 w × h の梁（w は up と軸に直交する向き、h は up に近い向き）。"""
        ax = vnorm(vsub(b, a))
        side = vcross(up, ax)
        if vlen(side) < 1e-6:
            side = vcross((1.0, 0.0, 0.0), ax)
        side = vnorm(side)
        top = vcross(ax, side)
        mid = vmul(vadd(a, b), 0.5)
        self.box(mid, (vlen(vsub(b, a)), w, h), fin, omit, basis_columns(ax, side, top))

    # -- 円柱・円錐
    def tube(self, a, b, r, seg, fin, caps=(True, True), r2=None, smooth=True, phase=0.0):
        """a から b への円柱（r2 を与えると円錐台）。caps = (a 側, b 側)。側面は軸方向に self.limit で分割する。"""
        r2 = r if r2 is None else r2
        axv = vsub(b, a)
        length = vlen(axv)
        ax = vnorm(axv)
        ref = (0.0, 0.0, 1.0) if abs(ax[2]) < 0.9 else (1.0, 0.0, 0.0)
        u = vnorm(vcross(ref, ax))
        v = vcross(ax, u)
        chord = 2 * max(r, r2) * math.sin(math.pi / seg)
        n, _ = split_counts(length, chord, self.limit)
        slope = (r - r2) / length if length > 0 else 0.0
        ang = [phase + 2 * math.pi * j / seg for j in range(seg + 1)]
        rad = [vadd(vmul(u, math.cos(t)), vmul(v, math.sin(t))) for t in ang]

        def ring(k, j):
            f = k / n
            rr = r + (r2 - r) * f
            return vadd(vadd(a, vmul(axv, f)), vmul(rad[j], rr))

        def snorm(j):
            return vnorm(vadd(rad[j], vmul(ax, slope)))
        for k in range(n):
            for j in range(seg):
                p = [ring(k, j), ring(k, j + 1), ring(k + 1, j + 1), ring(k + 1, j)]
                mid = vnorm(vadd(rad[j], rad[j + 1]))
                if smooth:
                    self.add(p, mid, fin, [snorm(j), snorm(j + 1), snorm(j + 1), snorm(j)])
                else:
                    self.add(p, mid, fin)
        if caps[0]:
            self.add([ring(0, j) for j in range(seg)], vmul(ax, -1), fin)
        if caps[1]:
            self.add([ring(n, j) for j in range(seg)], ax, fin)

    def tube_axis(self, axis, c, r, length, seg, fin, caps=(True, True), r2=None, smooth=True, phase=0.0):
        """中心 c・向き axis（'x'・'y'・'z'）・長さ length の円柱。"""
        d = {'x': (1.0, 0.0, 0.0), 'y': (0.0, 1.0, 0.0), 'z': (0.0, 0.0, 1.0)}[axis]
        h = length / 2
        self.tube(vsub(c, vmul(d, h)), vadd(c, vmul(d, h)), r, seg, fin, caps, r2, smooth, phase)

    def sphere(self, c, r, lat, lon, fin, scale=(1.0, 1.0, 1.0)):
        """UV 球（極が z）。滑らかな法線。scale で楕円体にする。"""
        def pt(i, j):
            th = math.pi * i / lat
            ph = 2 * math.pi * j / lon
            d = (math.sin(th) * math.cos(ph), math.sin(th) * math.sin(ph), math.cos(th))
            return (c[0] + r * scale[0] * d[0], c[1] + r * scale[1] * d[1], c[2] + r * scale[2] * d[2]), d
        for i in range(lat):
            for j in range(lon):
                a, na = pt(i, j); b, nb = pt(i, j + 1); cc, nc = pt(i + 1, j + 1); dd, nd = pt(i + 1, j)
                out = vnorm(vadd(vadd(na, nb), vadd(nc, nd)))
                if i == 0:
                    self.add([a, cc, dd], out, fin, [na, nc, nd])
                elif i == lat - 1:
                    self.add([a, b, dd], out, fin, [na, nb, nd])
                else:
                    self.add([a, b, cc, dd], out, fin, [na, nb, nc, nd])

    def poly(self, pts, outward, fin):
        self.add(list(pts), outward, fin)

    # -- 複製・変換
    def append(self, other, rot=None, t=(0.0, 0.0, 0.0), mirror_x=False):
        """other の面を回転 rot・移動 t（mirror_x は先に x を反転して巻きを直す）して足す。"""
        for (pts, uvs), ns, fin in zip(other.faces, other.normals, other.finish):
            np_, nn = [], []
            out = vnorm(newell(pts))
            if mirror_x:
                out = (-out[0], out[1], out[2])
            if rot is not None:
                out = mat_apply(rot, out)
            for p, n in zip(pts, ns):
                if mirror_x:
                    p = (-p[0], p[1], p[2]); n = (-n[0], n[1], n[2])
                if rot is not None:
                    p = mat_apply(rot, p); n = mat_apply(rot, n)
                np_.append(vadd(p, t)); nn.append(n)
            self.add(np_, out, fin, nn)

    # -- 出力
    def arrays(self):
        """(頂点, 三角形, 法線, UV0, finish) を決定的に作る。(位置, 法線, UV0, finish) が同じ頂点は 1 つ。"""
        verts, nrm, uv0, fins, tris = [], [], [], [], []
        index = {}
        for (pts, uvs), ns, fin in zip(self.faces, self.normals, self.finish):
            ids = []
            for p, uv, n in zip(pts, uvs, ns):
                key = (p, tuple(round(c, 5) for c in n), uv, fin)
                i = index.get(key)
                if i is None:
                    i = len(verts); index[key] = i
                    verts.append(p); nrm.append(n); uv0.append(uv); fins.append(fin)
                ids.append(i)
            for k in range(1, len(ids) - 1):
                tris.append((ids[0], ids[k], ids[k + 1]))
        return verts, tris, nrm, uv0, fins

    def stats(self):
        verts, tris, _, _, fins = self.arrays()
        mx = 0.0
        for t in tris:
            for e in range(3):
                mx = max(mx, vlen(vsub(verts[t[e]], verts[t[(e + 1) % 3]])))
        b = K.bounds_of(self) if self.faces else [0.0] * 6
        return {'triangles': len(tris), 'vertices': len(verts), 'bounds': [round(c, 3) for c in b], 'maxEdge': round(mx, 3),
                'finishes': sorted(set(self.finish))}


# ---------------------------------------------------------------- 部品の入れ物
def band_triangles(a, b, flat):
    """Unity の EmitLine の三角形の数え方（契約「2.2」）。"""
    n = max(1, math.ceil(vlen(vsub(b, a)) / 8.0 - 1e-9))
    return 2 * n if flat else (4 * n + 2) * 2


class Variant:
    def __init__(self, name):
        self.name = name
        self.pieces = []          # {'piece','lod','tier','layer','geo'}
        self.bands = []
        self.moving = []
        self.root_motion = None
        self.anchors = []

    def geo(self, piece, lod, layer, tier=None, limit=EDGE_LIMIT):
        for p in self.pieces:
            if p['piece'] == piece and p['lod'] == lod:
                return p['geo']
        if tier is None:
            tier = TIER_LAYERS[layer]
            if lod == 'Glow':
                tier = 2
        g = Geo(limit)
        self.pieces.append({'piece': piece, 'lod': lod, 'tier': tier, 'layer': layer, 'geo': g})
        return g

    def band(self, bid, a, b, fin, radius, layer, tier=None, kind='Unspecified', light=False, flat=False, gain=1.0,
             normal=(1.0, 0.0, 0.0), piece='Static', flow=None):
        if tier is None:
            tier = TIER_LAYERS[layer]
        if any(x['id'] == bid for x in self.bands):
            raise ValueError('duplicate band id ' + bid)
        col, mult = EMIT_COLOR[fin]
        rad = [round(c * RADIANCE_SCALE * mult * gain, 6) for c in col]
        item = {'id': bid, 'a': [round(c, 6) for c in a], 'b': [round(c, 6) for c in b], 'normal': [round(c, 6) for c in normal],
                'radius': radius, 'finish': fin, 'gain': gain, 'radiance': rad, 'kind': kind, 'light': light, 'flat': flat,
                'tier': tier, 'layer': layer, 'piece': piece}
        if flow:
            item['flow'] = flow
        self.bands.append(item)


class Part:
    def __init__(self, name, category, frame, description, caps=None, stretch=(1.0, 1.0), per_bay=0.0):
        self.name = name
        self.category = category
        self.frame = frame
        self.description = description
        self.caps = dict(caps or {})
        self.stretch = stretch
        self.per_bay = per_bay
        self.walk_boxes = []
        self.anchors = []
        self.variants = []
        self.cap_notes = []       # 契約の caps を超えたときの理由 [(lod, contract, actual, reason)]

    def variant(self, name='V0'):
        v = Variant(name)
        self.variants.append(v)
        return v
