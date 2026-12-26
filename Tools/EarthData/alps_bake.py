"""アルプス周辺の標高・川・湖を、Unity のデモが読む小さなバイナリへ焼き直す。

使い方: C:/Python314/python.exe -I alps_bake.py [--out 出力先] [--with-rivers（川も作る）] [--rivers-only（焼いた標高を読み戻し、川と湖だけ作り直す）]
川は既定では作らない。HydroRIVERS の使用条件がデモの配り方と合わないので、作った物を Assets へ入れない。
標準ライブラリだけで動く。入力は読み取りだけ。メモリは「タイル 1 枚ずつ」＋標高の 1 行帯（約 310 MB）で収まる。

出力（すべてリトルエンディアン。形式の詳細は各 write_* 関数のコメントを参照）:
  AlpsDem30m.bytes  細かい標高 (北緯 46〜47・東経 9〜10、1 秒角、3601 x 3601)
  AlpsDem90m.bytes  粗い標高   (北緯 45〜48・東経 6〜12、3 秒角、7201 x 3601。元の 3x3 画素の平均)
  AlpsRivers.bytes  川の区間（折れ線を細かくし、流れに直角な線上で谷底へ寄せ、水面の高さを付ける）
  AlpsLakes.bytes   湖の輪郭と湖面の高さ

標高の格子の約束（タグで確認済み。PixelIsPoint で画素の中心が整数の秒角）:
  タイル N{a}_E{b} の (0,0) 画素の中心は 緯度 a+1・経度 b ちょうど。1 枚は 3600 x 3600 で、
  北端の行（緯度 a+1）を含み南端（緯度 a）を含まない。西端の列（経度 b）を含み東端（経度 b+1）を含まない。
  よって「北緯 45 の行」「東経 12 の列」は手元のタイルには画素が無い（N44 と E012 が必要）。
  粗い格子のこの端の点は、3x3 のうち「ある画素だけの平均」になる。
"""
import math
import os
import struct
import sys
import time
from array import array
from operator import add
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # -I では隣のファイルが見えないため
import geotiff  # noqa: E402
import shapefile_reader as sr  # noqa: E402

DATA = r'D:\CodexTemp\earth-vo\data'
DEM_DIR = DATA + r'\dem'
RIVERS_ZIP = DATA + r'\rivers\HydroRIVERS_v10_eu_shp.zip'
LAKES_ZIP = DATA + r'\lakes\HydroLAKES_polys_v10_shp.zip'
OUT_DIR = str(Path(__file__).resolve().parents[2] / 'Assets/Developer/Prototypes/Earth/Data/Alps')

BBOX = (6.0, 45.0, 12.0, 48.0)  # 経度最小, 緯度最小, 経度最大, 緯度最大（粗い標高・川・湖の範囲）
OFFSET, SCALE = -100.0, 0.1  # 高さ m = OFFSET + SCALE * 値
TILE = 3600  # タイル 1 枚の画素数（1 辺）
M_PER_ARCSEC_LAT = 6371008.8 * math.pi / 180.0 / 3600.0  # 緯度 1 秒角の長さ（約 30.89 m、球近似）


def log(msg):
    print(msg, flush=True)


# ================================================================ 標高
class Grid:
    """量子化した標高の格子。点 (r, c) の緯度 = north - r*step 秒角、経度 = west + c*step 秒角。"""

    def __init__(self, north, south, west, east, step, data):
        self.north, self.south, self.west, self.east, self.step = north, south, west, east, step
        self.n_as = round(north * 3600)  # 秒角の整数
        self.w_as = round(west * 3600)
        self.width = round((east - west) * 3600 / step) + 1
        self.height = round((north - south) * 3600 / step) + 1
        self.data = data
        assert len(data) == self.width * self.height


def load_tile(lat_name, lon):
    """タイル N{lat_name}_E{lon} を 3600*3600 個の float32 配列として返す。タグが約束どおりか確かめる。"""
    path = os.path.join(DEM_DIR, 'Copernicus_DSM_COG_10_N%02d_00_E%03d_00_DEM.tif' % (lat_name, lon))
    g = geotiff.GeoTiff(path)
    try:
        if (g.width, g.height) != (TILE, TILE) or g.typecode != 'f':
            raise ValueError('想定外のタイル: %s' % path)
        t = g.tags
        i, j, _, x, y, _ = t[33922][:6]
        # 画素の中心（PixelIsPoint）が、北端 lat_name+1 ・西端 lon ちょうどであること
        if not (g.pixel_is_point and (i, j) == (0, 0) and abs(x - lon) < 1e-9 and abs(y - (lat_name + 1)) < 1e-9
                and abs(t[33550][0] - 1 / 3600) < 1e-12 and abs(t[33550][1] - 1 / 3600) < 1e-12):
            raise ValueError('タグが約束と違う: %s tie=%r point=%r' % (path, t[33922], g.pixel_is_point))
        out = array('f', bytes(4 * TILE * TILE))
        for ty in range(g.tiles_y):
            for tx in range(g.tiles_x):
                blk = g.read_tile(tx, ty)
                ww = min(g.tw, TILE - tx * g.tw)
                hh = min(g.th, TILE - ty * g.th)
                for r in range(hh):
                    o = (ty * g.th + r) * TILE + tx * g.tw
                    out[o:o + ww] = blk[r * g.tw:r * g.tw + ww]
        return out
    finally:
        g.close()


def quantize_row(values, what):
    """float の並びを uint16 の並びにする（四捨五入）。NaN／無限／範囲外ならエラー。"""
    s = sum(values)
    if not math.isfinite(s):
        raise ValueError('%s: NaN か無限の値がある' % what)
    q = [int((v - OFFSET) / SCALE + 0.5) for v in values]  # 値は -OFFSET 以上なので負数の丸めは問題にならない
    lo, hi = min(q), max(q)
    if lo < 0 or hi > 65535 or min(values) - OFFSET < 0:
        raise ValueError('%s: 範囲外の値 (量子化 %d〜%d)' % (what, lo, hi))
    return q


def bake_dem():
    """標高を 3 本の帯（N47, N46, N45 のタイル行）に分けて読み、細かい格子と粗い格子を同時に作る。"""
    W = 6 * TILE  # 帯の幅 21600（東経 6〜12 の手前まで）
    NB = 3
    ROWS = NB * TILE  # 元の行数 10800（北緯 48 〜 45+1 秒角）
    fine = array('H')
    coarse = array('H')
    acc = {}  # 粗い行 R -> 列ごとの合計（array 'd'）。完成した行はすぐ量子化して捨てる
    stats = dict(min=1e30, max=-1e30)
    nrows_c = 3600 + 1  # 粗い格子の行数
    ncols_c = 7200 + 1

    # 窓の画素数（範囲の端は欠けるので、ある画素だけ数える）
    def cnt(k, n):  # 点 k の 3 画素窓のうち [0, n-1] に収まる数
        return min(3 * k + 1, n - 1) - max(3 * k - 1, 0) + 1
    col_cnt = [cnt(c, W) for c in range(ncols_c)]

    def finish_row(R):
        sums = acc.pop(R)
        nr = cnt(R, ROWS)
        vals = [s / (nr * col_cnt[c]) for c, s in enumerate(sums)]
        coarse.extend(quantize_row(vals, '粗い標高 行 %d' % R))

    zero1 = array('f', [0.0])
    zero2 = array('f', [0.0, 0.0])
    for bi, lat_name in enumerate((47, 46, 45)):
        t0 = time.time()
        band = array('f', bytes(4 * TILE * W))
        for tx in range(6):
            tile = load_tile(lat_name, 6 + tx)
            for r in range(TILE):
                band[r * W + tx * TILE:r * W + (tx + 1) * TILE] = tile[r * TILE:(r + 1) * TILE]
            del tile
        log('  帯 N%d を読んだ (%.1f 秒)' % (lat_name, time.time() - t0))
        t0 = time.time()
        for i in range(TILE):
            gi = bi * TILE + i  # 元の全体での行番号（0 = 北緯 48）
            row = band[i * W:(i + 1) * W]
            # 細かい格子: 北緯 47〜46（帯 N46 の全行と、帯 N45 の先頭行 = 北緯 46）、東経 9〜10（列 10800〜14400）
            if lat_name == 46 or (lat_name == 45 and i == 0):
                seg = row[3 * TILE:4 * TILE + 1]
                fine.extend(quantize_row(seg, '細かい標高 行 %d' % (len(fine) // 3601)))
            # 粗い格子: 窓は 3 画素ずつ（点 C は列 3C-1〜3C+1）。列ごとの合計を作る
            p = array('f', zero1)
            p.extend(row)
            p.extend(zero2)  # p[k] = row[k-1]。長さ 3*7201
            colsum = list(map(add, map(add, p[0::3], p[1::3]), p[2::3]))
            R = (gi + 1) // 3
            cur = acc.get(R)
            acc[R] = array('d', colsum) if cur is None else array('d', map(add, cur, colsum))
            if gi % 3 == 1:  # 行 3R+1 まで来たので、R の窓が完成した
                finish_row(R)
        del band
        log('  帯 N%d の集計 (%.1f 秒)' % (lat_name, time.time() - t0))
    for R in sorted(acc):  # 最後の行だけを含む窓（北緯 45 + 1 秒角のみ）の分も窓が閉じる
        finish_row(R)
    if len(fine) != 3601 * 3601 or len(coarse) != nrows_c * ncols_c:
        raise ValueError('行数が合わない fine=%d coarse=%d' % (len(fine), len(coarse)))
    return (Grid(47.0, 46.0, 9.0, 10.0, 1, fine), Grid(48.0, 45.0, 6.0, 12.0, 3, coarse))


def read_grid(path):
    """焼いた EDEM を Grid として読み戻す（--rivers-only 用。標高を焼き直さずに川だけ作り直す）。"""
    with open(path, 'rb') as f:
        _m, _v, north, south, west, east, w, h, step, _o, _s = struct.unpack('<4sI4d2Id2f', f.read(64))
        data = array('H')
        data.frombytes(f.read(w * h * 2))
    return Grid(north, south, west, east, round(step), data)


def write_dem(path, g):
    """EDEM: magic, version u32=1, north/south/west/east f64, width/height u32, step f64, offset/scale f32,
    値 u16 x width x height（北から南、西から東）。"""
    head = struct.pack('<4sI4d2Id2f', b'EDEM', 1, g.north, g.south, g.west, g.east, g.width, g.height,
                       float(g.step), OFFSET, SCALE)
    assert len(head) == 64
    data = array('H', g.data)
    if sys.byteorder != 'little':
        data.byteswap()
    with open(path, 'wb') as f:
        f.write(head)
        f.write(data.tobytes())


# ================================================================ 川
SNAP_HALF_WIDTH_M = 200.0  # 流れに直角な線の片側の長さ
SNAP_PENALTY = 0.2  # 中心から 1 m 離れるごとの不利（標高 m）
SMOOTH_HALF = 2  # 移動平均の前後の点数


def choose_grid(lat, lon, grids):
    """この点で使う格子。±200 m が細かい格子に収まれば細かい格子、粗い範囲に入れば粗い格子、外なら None。"""
    fine, coarse = grids
    if not (coarse.south <= lat <= coarse.north and coarse.west <= lon <= coarse.east):
        return None
    m_lon = M_PER_ARCSEC_LAT * math.cos(math.radians(lat))
    ry = SNAP_HALF_WIDTH_M / M_PER_ARCSEC_LAT  # 秒角（細かい格子の画素数と同じ）
    rx = SNAP_HALF_WIDTH_M / m_lon
    if (fine.south * 3600 + ry <= lat * 3600 <= fine.north * 3600 - ry
            and fine.west * 3600 + rx <= lon * 3600 <= fine.east * 3600 - rx):
        return fine
    return coarse


def cell_height(g, lat, lon):
    """点に最も近い格子点の高さ (m)。格子の外は端へ丸める。"""
    r = min(max(round((g.n_as - lat * 3600) / g.step), 0), g.height - 1)
    c = min(max(round((lon * 3600 - g.w_as) / g.step), 0), g.width - 1)
    return OFFSET + SCALE * g.data[r * g.width + c]


def bilinear_height(g, lat, lon):
    """点の高さ (m)。格子点の値を双一次補間する。"""
    fy = min(max((g.n_as - lat * 3600) / g.step, 0.0), g.height - 1.0)
    fx = min(max((lon * 3600 - g.w_as) / g.step, 0.0), g.width - 1.0)
    r0, c0 = min(int(fy), g.height - 2), min(int(fx), g.width - 2)
    ty, tx = fy - r0, fx - c0
    d, W = g.data, g.width
    a, b = d[r0 * W + c0], d[r0 * W + c0 + 1]
    c, e = d[(r0 + 1) * W + c0], d[(r0 + 1) * W + c0 + 1]
    q = (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + e * tx) * ty
    return OFFSET + SCALE * q


def densify(pts, grids):
    """折れ線 [(lat, lon)] に、使う格子の間隔おきの点を足す（元の頂点も残す）。"""
    out = [pts[0]]
    for (la0, lo0), (la1, lo1) in zip(pts, pts[1:]):
        mid_lat, mid_lon = (la0 + la1) / 2, (lo0 + lo1) / 2
        g = choose_grid(mid_lat, mid_lon, grids)
        if g is not None:
            m_lon = M_PER_ARCSEC_LAT * math.cos(math.radians(mid_lat))
            length = math.hypot((la1 - la0) * 3600 * M_PER_ARCSEC_LAT, (lo1 - lo0) * 3600 * m_lon)
            n = math.ceil(length / (g.step * M_PER_ARCSEC_LAT))
            for k in range(1, n):
                t = k / n
                out.append((la0 + (la1 - la0) * t, lo0 + (lo1 - lo0) * t))
        out.append((la1, lo1))
    return out


def snap_polyline(pts, grids):
    """各点を、流れに直角な線の上で「標高 + 0.2 x 距離」が最小の位置へ寄せる。
    戻り値: 点ごとの (新しい緯度, 新しい経度) または None（粗い範囲の外で寄せない点）。"""
    res = []
    n = len(pts)
    last_tan = (0.0, 1.0)
    for k, (lat, lon) in enumerate(pts):
        g = choose_grid(lat, lon, grids)
        if g is None:
            res.append(None)
            continue
        m_lon = M_PER_ARCSEC_LAT * math.cos(math.radians(lat))
        pa, pb = pts[max(k - 1, 0)], pts[min(k + 1, n - 1)]
        te, tn = (pb[1] - pa[1]) * 3600 * m_lon, (pb[0] - pa[0]) * 3600 * M_PER_ARCSEC_LAT
        ln = math.hypot(te, tn)
        if ln > 1e-9:
            last_tan = (te / ln, tn / ln)
        te, tn = last_tan
        pe, pn = -tn, te  # 直角（東成分, 北成分）
        step_m = g.step * M_PER_ARCSEC_LAT
        K = int(SNAP_HALF_WIDTH_M // step_m)
        best = None
        for j in range(-K, K + 1):
            t = j * step_m
            la = lat + pn * t / (M_PER_ARCSEC_LAT * 3600)
            lo = lon + pe * t / (m_lon * 3600)
            cost = cell_height(g, la, lo) + SNAP_PENALTY * abs(t)
            if best is None or cost < best[0] - 1e-9:  # 同じなら中心に近い方（j が 0 から遠い方を後に見るので）
                best = (cost, la, lo, abs(t))
            elif abs(cost - best[0]) <= 1e-9 and abs(t) < best[3]:
                best = (cost, la, lo, abs(t))
        res.append((best[1], best[2]))
    return res


def smooth(snapped, pts):
    """前後 2 点ずつの移動平均（両端は動かさない）。寄せていない点は元の位置のまま動かさない。"""
    n = len(snapped)
    pos = [s if s is not None else p for s, p in zip(snapped, pts)]
    out = list(pos)
    for k in range(1, n - 1):
        if snapped[k] is None:
            continue
        h = min(SMOOTH_HALF, k, n - 1 - k)
        while h > 0 and any(x is None for x in snapped[k - h:k + h + 1]):
            h -= 1  # 寄せていない点（範囲外）は窓に入れない。遠い点に引かれないように
        win = pos[k - h:k + h + 1]
        out[k] = (sum(w[0] for w in win) / len(win), sum(w[1] for w in win) / len(win))
    return out


def percentile(sorted_vals, p):
    if not sorted_vals:
        return float('nan')
    k = (len(sorted_vals) - 1) * p
    lo = int(math.floor(k))
    hi = min(lo + 1, len(sorted_vals) - 1)
    return sorted_vals[lo] + (sorted_vals[hi] - sorted_vals[lo]) * (k - lo)


def bake_rivers(grids):
    """川の区間を 1 区間ずつ、細かくして → 谷底へ寄せて → 端を共有して → なめらかにして → 高さを引き直す。"""
    t0 = time.time()
    fine = grids[0]
    zf = sr.open_zip(RIVERS_ZIP)
    shp, dbf = sr.find_member(zf, '.shp'), sr.find_member(zf, '.dbf')
    recs = [(i, parts) for i, _bb, parts in sr.iter_shp(zf, shp, BBOX)]
    rows, _fields = sr.read_dbf_rows(zf, dbf, [i for i, _ in recs])
    log('  川の区間 %d 本を読んだ (%.1f 秒)' % (len(recs), time.time() - t0))
    multipart = sum(1 for _, p in recs if len(p) != 1)
    segs = []
    for i, parts in recs:
        r = rows[i]
        pts = [(lat, lon) for part in parts for lon, lat in part]  # 部品が複数あれば連結（実際は 1 部品のはず）
        segs.append(dict(id=int(r['HYRIV_ID']), nd=int(r['NEXT_DOWN']), ord=int(r['ORD_STRA']),
                         dis=float(r['DIS_AV_CMS']), up=float(r['UPLAND_SKM']), pts=densify(pts, grids)))
    log('  細かくした (%.1f 秒)' % (time.time() - t0))
    for sg in segs:
        sg['snap'] = snap_polyline(sg['pts'], grids)
    log('  寄せた (%.1f 秒)' % (time.time() - t0))

    # 端点の共有: 同じ緯度経度の端点は、次数が最大（同じなら流量が最大）の区間の寄せ先に揃える
    def key(p):
        return (round(p[0] * 1e7), round(p[1] * 1e7))
    owner = {}
    for sg in segs:
        for idx in (0, -1):
            k = key(sg['pts'][idx])
            rank = (sg['ord'], sg['dis'])
            if k not in owner or rank > owner[k][0]:
                owner[k] = (rank, sg['snap'][idx])
    for sg in segs:
        for idx in (0, -1):
            sg['snap'][idx] = owner[key(sg['pts'][idx])][1]

    # なめらかにして、距離（寄せた量）を測り、高さを引き直す
    dist = {'fine': [], 'coarse': []}
    used = {'fine': 0, 'coarse': 0, 'none': 0}
    for sg in segs:
        sm = smooth(sg['snap'], sg['pts'])
        v = []
        for (la0, lo0), (la, lo), s in zip(sg['pts'], sm, sg['snap']):
            g = choose_grid(la0, lo0, grids)
            if s is None or g is None:
                used['none'] += 1
                v.append([la0, lo0, None])
                continue
            name = 'fine' if g is fine else 'coarse'
            used[name] += 1
            m_lon = M_PER_ARCSEC_LAT * math.cos(math.radians(la0))
            dist[name].append(math.hypot((la - la0) * 3600 * M_PER_ARCSEC_LAT, (lo - lo0) * 3600 * m_lon))
            gh = choose_grid(la, lo, grids) or g
            v.append([la, lo, bilinear_height(gh, la, lo)])
        sg['v'] = v
    log('  なめらかにして高さを引き直した (%.1f 秒)' % (time.time() - t0))

    # 並びの向き: 両端の高さが分かる区間で「先頭 > 末尾」かを数える
    down = up = flat = down_big = up_big = 0
    for sg in segs:
        q = [x[2] for x in sg['v'] if x[2] is not None]
        if len(q) < 2:
            continue
        d = q[0] - q[-1]
        if d > 0:
            down += 1
            down_big += d >= 5
        elif d < 0:
            up += 1
            up_big += d <= -5
        else:
            flat += 1
    reversed_order = up > down
    if reversed_order:
        for sg in segs:
            sg['v'].reverse()
    log('  並びの確認: 先頭が高い %d 本 / 先頭が低い %d 本 / 同じ %d 本 (5 m 以上の差: %d / %d) -> %s' % (
        down, up, flat, down_big, up_big, '逆にした' if reversed_order else 'そのまま'))

    # 下流へ向かって高さが増えないようにする
    clamped = 0
    for sg in segs:
        cur = None
        for x in sg['v']:
            if x[2] is None:
                continue
            if cur is not None and x[2] > cur:
                x[2] = cur
                clamped += 1
            cur = x[2]

    out = bytearray()
    out += struct.pack('<4sII', b'ERIV', 1, len(segs))
    for sg in segs:
        out += struct.pack('<IIB3xffI', sg['id'], sg['nd'], sg['ord'], sg['dis'], sg['up'], len(sg['v']))
        for lat, lon, z in sg['v']:
            out += struct.pack('<iif', round(lat * 1e7), round(lon * 1e7), float('nan') if z is None else z)
    for d in dist.values():
        d.sort()
    info = dict(count=len(segs), vertices=sum(len(s['v']) for s in segs), orig_vertices=0, multipart=multipart,
                used=used, clamped=clamped, order=(down, up, flat, down_big, up_big, reversed_order),
                stats={k: (len(d), percentile(d, 0.5), percentile(d, 0.9), d[-1] if d else float('nan'))
                       for k, d in dist.items()})
    return bytes(out), info


# ================================================================ 湖
def interior_values(grid, parts):
    """多角形（全部の輪を偶奇規則で合成）の内側にある格子点の値を、奇数番目と偶数番目の交点で拾って返す。"""
    s = grid.step
    xs = [((lon * 3600 - grid.w_as) / s, (grid.n_as - lat * 3600) / s) for ring in parts for lon, lat in ring]
    ymin = max(0, math.ceil(min(y for _, y in xs)))
    ymax = min(grid.height - 1, math.floor(max(y for _, y in xs)))
    rings = [[((lon * 3600 - grid.w_as) / s, (grid.n_as - lat * 3600) / s) for lon, lat in ring] for ring in parts]
    W, data = grid.width, grid.data
    out = []
    for r in range(ymin, ymax + 1):
        cross = []
        for ring in rings:
            for (ax, ay), (bx, by) in zip(ring, ring[1:] + ring[:1]):
                if (ay <= r) != (by <= r):
                    cross.append(ax + (r - ay) * (bx - ax) / (by - ay))
        cross.sort()
        for a, b in zip(cross[0::2], cross[1::2]):
            c0, c1 = max(0, math.ceil(a)), min(W - 1, math.floor(b))
            if c1 >= c0:
                out.extend(data[r * W + c0:r * W + c1 + 1])
    return out


def median(vals):
    vals = sorted(vals)
    n = len(vals)
    return vals[n // 2] if n % 2 else (vals[n // 2 - 1] + vals[n // 2]) / 2.0


def bake_lakes(grids):
    t0 = time.time()
    fine, coarse = grids
    zf = sr.open_zip(LAKES_ZIP)
    shp, dbf = sr.find_member(zf, '.shp'), sr.find_member(zf, '.dbf')
    recs = [(i, bb, parts) for i, bb, parts in sr.iter_shp(zf, shp, BBOX)]
    rows, _fields = sr.read_dbf_rows(zf, dbf, [i for i, _, _ in recs])
    log('  湖 %d 個を読んだ (%.1f 秒)' % (len(recs), time.time() - t0))
    out = bytearray()
    out += struct.pack('<4sII', b'ELAK', 1, len(recs))
    n_fine = n_coarse = n_attr = 0
    lakes = []
    for i, bb, parts in recs:
        r = rows[i]
        xmin, ymin, xmax, ymax = bb
        # 境界箱が細かい格子に完全に入る湖だけ細かい格子で、他は粗い格子で測る（混ぜない）
        in_fine = fine.west <= xmin and xmax <= fine.east and fine.south <= ymin and ymax <= fine.north
        vals = interior_values(fine if in_fine else coarse, parts)
        if vals:
            surf = OFFSET + SCALE * median(vals)
            if in_fine:
                n_fine += 1
            else:
                n_coarse += 1
        else:
            surf = float(r['Elevation'])
            n_attr += 1
        name = (r['Lake_name'] or '').encode('utf-8')
        out += struct.pack('<IffH', int(r['Hylak_id']), surf, float(r['Lake_area']), len(name)) + name
        out += struct.pack('<I', len(parts))
        for ring in parts:
            out += struct.pack('<I', len(ring))
            for lon, lat in ring:
                out += struct.pack('<ii', round(lat * 1e7), round(lon * 1e7))
        lakes.append((int(r['Hylak_id']), r['Lake_name'], surf, float(r['Lake_area']), len(vals)))
    log('  湖の湖面の高さ完了 (%.1f 秒)' % (time.time() - t0))
    return bytes(out), dict(count=len(recs), fine=n_fine, coarse=n_coarse, attr=n_attr, lakes=lakes)


# ================================================================ 本体
def main():
    out_dir = OUT_DIR
    if '--out' in sys.argv:
        out_dir = sys.argv[sys.argv.index('--out') + 1]
    os.makedirs(out_dir, exist_ok=True)
    t_all = time.time()
    times = {}
    if '--rivers-only' in sys.argv:  # 焼いた標高を読み戻し、川だけ作り直す
        fine = read_grid(os.path.join(out_dir, 'AlpsDem30m.bytes'))
        coarse = read_grid(os.path.join(out_dir, 'AlpsDem90m.bytes'))
    else:
        log('標高を焼く')
        t0 = time.time()
        fine, coarse = bake_dem()
        times['標高の読み取りと集計'] = time.time() - t0
        t0 = time.time()
        write_dem(os.path.join(out_dir, 'AlpsDem30m.bytes'), fine)
        write_dem(os.path.join(out_dir, 'AlpsDem90m.bytes'), coarse)
        times['標高の書き出し'] = time.time() - t0
    with_rivers = '--with-rivers' in sys.argv or '--rivers-only' in sys.argv
    if with_rivers:
        log('川を焼く')
        t0 = time.time()
        rb, rinfo = bake_rivers((fine, coarse))
        with open(os.path.join(out_dir, 'AlpsRivers.bytes'), 'wb') as f:
            f.write(rb)
        times['川'] = time.time() - t0
    log('湖を焼く')
    t0 = time.time()
    lb, linfo = bake_lakes((fine, coarse))
    with open(os.path.join(out_dir, 'AlpsLakes.bytes'), 'wb') as f:
        f.write(lb)
    times['湖'] = time.time() - t0
    times['全体'] = time.time() - t_all

    log('')
    log('== 結果 ==')
    for n in ('AlpsDem30m.bytes', 'AlpsDem90m.bytes', 'AlpsLakes.bytes') + (('AlpsRivers.bytes',) if with_rivers else ()):
        log('  %-18s %12d バイト' % (n, os.path.getsize(os.path.join(out_dir, n))))
    if with_rivers:
        log('川: %d 区間、点（細かくした後）%d 個、複数部品の区間 %d、使った格子 %r' % (
            rinfo['count'], rinfo['vertices'], rinfo['multipart'], rinfo['used']))
        for k, (n, med, p90, mx) in rinfo['stats'].items():
            log('川の寄せた量 (m) %s格子 点数 %d: 中央値 %.1f / 90%%点 %.1f / 最大 %.1f' % ('細かい' if k == 'fine' else '粗い', n, med, p90, mx))
        log('川の並び (先頭高/先頭低/同じ/5m以上高/5m以上低/逆にしたか): %r' % (rinfo['order'],))
        log('川の高さを下流で増えないよう直した頂点: %d' % rinfo['clamped'])
    log('湖: %d 個（細かい格子 %d、粗い格子 %d、内側の点が無く Elevation を使った %d）' % (
        linfo['count'], linfo['fine'], linfo['coarse'], linfo['attr']))
    for k, v in times.items():
        log('時間 %s: %.1f 秒' % (k, v))


if __name__ == '__main__':
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8')  # 日本語の経過表示が端末の文字コードで化けないように
    main()
