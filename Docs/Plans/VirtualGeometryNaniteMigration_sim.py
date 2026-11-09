"""
VG の選択の試算(平面近似)。PlanetCellSelector と同じ規則で、Cell を N quad にしたときの
選択数・三角形数・画素あたりの三角形数を数える。校正: N=64 の選択数が実測(選択器単体)に合うか。
  stand8: 4px=480, 3px=748, 2px=1376, 1px=4708, 0.75px=7914 (L22/L22/L23/L24/L24)
  cm5   : 4px=610, 3px=958, 2px=1756, 1px=6070, 0.75px=10212
"""
import math, sys
import numpy as np

NODE_CAP = 400000   # これを超えたら打ち切る(node 数が 99 階層で示される)
R = 1737400.0
H_AMP = 11000.0
E = R * math.pi / 2.0          # 面の一辺の弧長(中央)
PROJ = 691.6
W, HP = 1280, 720
HYST = 0.1


# E3(幾何誤差)の模型: Moon の高さの構成から、間隔 s の格子が落とす高さの上界 e(s) を解析的に求める(仮定は文書の §3.2.1)。
def _band(wl, s):
    t = min(1.0, max(0.0, (wl / s - 2.0) / 2.0))
    return t * t * (3.0 - 2.0 * t)

def _octaves(cutoff, amp, hurst, minwl):
    n = 1 + int(math.floor(math.log(cutoff / minwl, 2.0) + 1e-9))
    return [(cutoff * 2.0 ** -k, amp * 2.0 ** (-hurst * k)) for k in range(n)]

_DETAIL = _octaves(2 * (math.pi * 0.5 * R / 16 / 64), 30.0, 0.87, 0.0026)   # 実データ(L4)の 2 quad 波長から
_REGO = _octaves(1.0, 0.05, 0.8, 3.0e-5)
BASIS_QUAD = math.pi * 0.5 * R / 16 / 64   # 実データの 1 quad(約 2665 m)
MAGNITUDE = 1.0                            # gradient noise の |値| の上界(PlanetGradientNoise.MaximumMagnitude)
DISPLACE = 0.03                            # 変位の山谷の差(m)
BASIS_ERROR = 500.0                        # 実データより粗い間隔での、実データの補間誤差(未測定の仮定、m)

def geo_error(s, magnitude=None):
    m = MAGNITUDE if magnitude is None else magnitude
    e = 0.0
    for wl, a in _DETAIL + _REGO:
        e += (1.0 - _band(wl, s)) * a * m
    e += DISPLACE * min(1.0, s / 0.005)
    if s > BASIS_QUAD:
        e += BASIS_ERROR
    return e

def make_view(alt, pitch_deg):
    p = math.radians(pitch_deg)
    fwd = np.array([0.0, -math.sin(p), math.cos(p)])
    right = np.array([1.0, 0.0, 0.0])
    up = np.cross(fwd, right) * -1.0  # 上
    up = np.array([0.0, math.cos(p), math.sin(p)])
    thx = (W * 0.5) / PROJ
    thy = (HP * 0.5) / PROJ
    # 視錐台の4側面(法線は内向き)
    planes = []
    for sx in (-1, 1):
        n = right * (-sx) + fwd * thx  # 内向き
        n = n / np.linalg.norm(n)
        planes.append(n)
    for sy in (-1, 1):
        n = up * (-sy) + fwd * thy
        n = n / np.linalg.norm(n)
        planes.append(n)
    cam = np.array([0.0, alt, 0.0])
    return cam, fwd, right, up, planes, thx, thy


def run(N, target, alt, pitch, max_level=40, budget=0, cull=True, metric='quad', smin=0.1):
    cam, fwd, right, up, planes, thx, thy = make_view(alt, pitch)
    to_horizon = math.sqrt((alt + H_AMP) * (alt + H_AMP + 2 * (R - H_AMP)))
    beyond = math.sqrt(2 * H_AMP * 2 * R)
    selected = []

    def info(level, cx, cz):
        side = E * 2.0 ** (-level)
        q = side / N
        skirt = 2 * q
        radius = side * 0.75 + skirt
        c = np.array([cx, 0.0, cz]) - cam
        dist = max(0.03, np.linalg.norm(c) - radius)
        err = q * PROJ / dist
        if metric == 'geo':
            err = geo_error(q, GEO_MAG) * PROJ / dist
        if metric == 'area':
            sphi = min(1.0, max(smin, alt / max(dist, 1e-6)))
            err *= math.sqrt(sphi)
        return side, q, c, radius, err

    def culled(c, radius):
        for n in planes:
            if np.dot(n, c) < -radius:
                return True
        if np.linalg.norm(c) - radius > to_horizon + beyond:
            return True
        return False

    # 深さ優先(上限なし)。誤差 > target*(1+hyst) で細分化(履歴なし)
    stack = [(0, 0.0, 0.0)]
    while stack:
        if len(selected) + len(stack) > NODE_CAP:
            selected.append((99, 0, 0))   # 打ち切りの印
            break
        level, cx, cz = stack.pop()
        side, q, c, radius, err = info(level, cx, cz)
        if culled(c, radius):
            continue
        if level < max_level and err > target * (1 + HYST):
            h = side * 0.25
            for dx in (-1, 1):
                for dz in (-1, 1):
                    stack.append((level + 1, cx + dx * h, cz + dz * h))
        else:
            selected.append((level, cx, cz))
    return selected


def ideal_tris(target, alt, pitch):
    """画面の地面画素ごとに、quad の一辺が target 画素になる三角形の数(2/(t² sinφ))。画素は 160x90 の格子で標本。"""
    cam, fwd, right, up, planes, thx, thy = make_view(alt, pitch)
    to_horizon = math.sqrt(alt * (alt + 2 * R))
    total = 0.0
    ground_px = 0
    for j in range(90):
        for i in range(160):
            nx = ((i + 0.5) / 160 * 2 - 1) * thx
            ny = -(((j + 0.5) / 90) * 2 - 1) * thy
            d = fwd + right * nx + up * ny
            d = d / np.linalg.norm(d)
            if d[1] >= -1e-9:
                continue
            t = alt / -d[1]
            if t > to_horizon:
                continue
            sinphi = -d[1]
            # 画素 64 個ぶん
            ground_px += 64
            total += 64 * 2.0 / (target * target * sinphi)
    return total, ground_px


METRIC="quad";SMIN=0.1;GEO_MAG=None
if __name__ == "__main__":
    import os
    METRIC=os.environ.get("METRIC","quad");SMIN=float(os.environ.get("SMIN","0.1"))
    GEO_MAG=float(os.environ["GEO_MAG"]) if "GEO_MAG" in os.environ else None
    poses = {"stand8": (1.7, 8.0), "cm5": (0.05, 8.0), "look60": (1.7, 60.0), "crouch15": (1.0, 15.0)}
    pose_names = sys.argv[1].split(",") if len(sys.argv) > 1 else ["stand8"]
    Ns = [int(x) for x in sys.argv[2].split(",")] if len(sys.argv) > 2 else [64, 16, 8]
    targets = [float(x) for x in sys.argv[3].split(",")] if len(sys.argv) > 3 else [4, 2, 1]
    for name in pose_names:
        alt, pitch = poses[name]
        print("== pose", name, "alt", alt, "pitch", pitch)
        for t in targets:
            ideal, gpx = ideal_tris(t, alt, pitch)
            row = "target %.2fpx ground_px=%d ideal_tris(metric)=%.3gM (%.2f/px_all)" % (t, gpx, ideal / 1e6, ideal / (W * HP))
            print(row)
            for N in Ns:
                sel = run(N, t, alt, pitch, metric=METRIC, smin=SMIN)
                tris = len(sel) * (N * N * 2)
                skirt = len(sel) * (4 * N * 4)
                levels = [s[0] for s in sel]
                print("   N=%2d  nodes=%7d deepest=L%d  grid_tris=%.3gM (%.2f/px_all) skirt_tris=%.3gM  grid/ideal=%.1f" % (
                    N, len(sel), max(levels), tris / 1e6, tris / (W * HP), skirt / 1e6, tris / ideal))
