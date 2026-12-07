"""CosmicScale: 星雲の画像の星（Guides/<Id>Stars.csv）を Gaia DR3 の星と照合し、星雲の仲間かどうかを gaia 列に書きます（開発用）。

使い方: python gaia_members.py <Guides のフォルダ> [--report <json>]   （make_all.sh が key_stars.py の後に呼ぶ）
Gaia の一覧は GuideSources/Gaia/gaia_<Id>.csv（ESA Gaia Archive の gaiadr3.gaia_source と external.gaiaedr3_distance、
取得は SOURCES.md）。出典表示は「ESA/Gaia/DPAC」。

手順:
1. Gaia の星を、画像の中心・視野・北の向き（key_stars.FIELDS）で画素へ写す。
2. 画像のページの中心・視野の値はずれていることがある（わしは約 3 分角）ので、明るい星どうしの位置の差の投票でずれを求め、
   近い組から相似変換（拡大・回転・平行移動）を最小二乗で合わせ直す。
3. 画像の星ごとに、合わせ直した位置の近く（MATCH_PIXELS 画素か MATCH_ARCSEC 秒角の大きい方）で一番明るい Gaia の星を対応とする。
4. Bailer-Jones ほか 2021 の幾何距離の 16〜84% の範囲 [r_lo, r_hi] と、星雲の距離の幅 [d (1 − f), d (1 + f)] を比べる。
   - 重なる → member、すべて手前 → foreground、すべて奥 → background。
   - 距離の無い星・対応の無い星 → nodistance・unmatched（仲間とみなす。計画の判断 4）。
   - タランチュラ（大マゼラン雲、約 50 kpc）は Gaia の距離が使えないので、すべて member。
描くとき（CosmicVolumeAtlas.WriteStars）は foreground と background を使わない（背景の星は空が描く）。
"""
import csv, json, math, os, sys

sys.dont_write_bytecode = True  # Assets の中に __pycache__ を作らない（Unity が取り込む）

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from key_stars import FIELDS as KEY_FIELDS, ra, dec  # noqa: E402

# 画像の中心・視野・北の向き。key_stars.FIELDS に無いわしは eso0926a のページの値（北は上）。
FIELDS = dict(KEY_FIELDS)
FIELDS['Eagle'] = (ra(18, 18, 48.01), dec(-1, 13, 49, 11.83), 32.08, 32.08, 0.0, 1280, 1280)

# 星雲の距離（pc）と、星雲・星団の奥行きと距離の不確かさを合わせた幅 f。
DISTANCES = {
    'Eagle': (1700.0, 0.15, 'Kuhn ほか 2019（Gaia DR2、NGC 6611）'),
    'Orion': (390.0, 0.10, 'Kounkel ほか 2017（VLBA、ONC）'),
    'Ring': (790.0, 0.15, 'Gaia の中心星（約 790 pc）'),
    'Crab': (2000.0, 0.25, 'Trimble 1973 ほか（約 2 kpc、不確か）'),
    'CatsEye': (1300.0, 0.25, 'Gaia の中心星（約 1.3 kpc。Reed ほか 1999 の 1.0 ± 0.27 kpc より遠い）'),
    'Helix': (200.0, 0.10, 'Gaia の中心星（約 200 pc）'),
}
ALL_MEMBERS = {'Tarantula'}
MATCH_PIXELS = 3.0
MATCH_ARCSEC = 0.6
SEARCH_PIXELS = 640.0
POLY_MIN_PAIRS = 40
SIMILARITY_MIN_PAIRS = 8
MAG_TOLERANCE = 1.5
GAIA_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'Gaia')


def project(field, a, d):
    """天球座標（度）を元画像の画素（x 右、y 下）へ。key_stars.to_pixel と同じ規約（小さな視野の接平面近似）。"""
    a0, d0, w, h, north, W, H = field
    east = (a - a0) * math.cos(math.radians(d0)) * 60
    north_off = (d - d0) * 60
    t = math.radians(north)
    up = north_off * math.cos(t) - east * math.sin(t)
    left = east * math.cos(t) + north_off * math.sin(t)
    return W / 2 - left / w * W, H / 2 - up / h * H


def fit_similarity(pairs):
    """(gx, gy, ix, iy) の組から ix + i iy ≈ a (gx + i gy) + b の複素の最小二乗（拡大・回転・平行移動）。"""
    n = len(pairs)
    mg = complex(sum(p[0] for p in pairs) / n, sum(p[1] for p in pairs) / n)
    mi = complex(sum(p[2] for p in pairs) / n, sum(p[3] for p in pairs) / n)
    num = 0j
    den = 0.0
    for gx, gy, ix, iy in pairs:
        g = complex(gx, gy) - mg
        i = complex(ix, iy) - mi
        num += i * g.conjugate()
        den += abs(g) ** 2
    a = num / den if den > 0 else 1 + 0j
    return a, mi - a * mg


def apply(transform, x, y):
    """変換で Gaia の画素の位置を画像の画素へ。transform = (a, b, poly)。poly があれば 2 次の多項式、無ければ相似変換 a z + b。"""
    a, b, poly = transform
    if poly is not None:
        f = features(x, y)
        return float(f @ poly[0]), float(f @ poly[1])
    z = a * complex(x, y) + b
    return z.real, z.imag


def features(x, y):
    """2 次の多項式の項（座標は 1000 画素で割って条件を良くする）。"""
    u, v = np.asarray(x, dtype=float) / 1000.0, np.asarray(y, dtype=float) / 1000.0
    return np.stack([np.ones_like(u), u, v, u * u, u * v, v * v], axis=-1)


def fit_polynomial(pairs):
    g = np.array([[p[0], p[1]] for p in pairs])
    i = np.array([[p[2], p[3]] for p in pairs])
    f = features(g[:, 0], g[:, 1])
    cx, _, _, _ = np.linalg.lstsq(f, i[:, 0], rcond=None)
    cy, _, _, _ = np.linalg.lstsq(f, i[:, 1], rcond=None)
    return cx, cy


class Grid:
    def __init__(self, points, cell):
        self.cell = cell
        self.cells = {}
        for k, (x, y) in enumerate(points):
            self.cells.setdefault((int(x // cell), int(y // cell)), []).append(k)

    def near(self, x, y, radius):
        c = self.cell
        r = int(radius // c) + 1
        cx, cy = int(x // c), int(y // c)
        for i in range(cx - r, cx + r + 1):
            for j in range(cy - r, cy + r + 1):
                yield from self.cells.get((i, j), ())


def register(stars, gaia, scale):
    """
    画像の星と Gaia の星の位置を合わせる変換と、その残差（画素）、使った組の数を返します。
    相似変換で合わせた後、組が POLY_MIN_PAIRS 以上あれば 2 次の多項式で合わせ直します（わし・タランチュラの画像は、
    相似変換だけでは 5〜9 画素の歪みが残った）。
    """
    bright_stars = sorted(stars, key=lambda s: -s['flux'])[:200]
    bright_gaia = sorted(gaia, key=lambda g: g['G'])[:400]
    if not bright_stars or not bright_gaia:
        return (1 + 0j, 0j, None), float('nan'), 0
    # 位置の差の投票。わしは画像のページの中心から約 130 画素（3 分角）ずれていたので、まず画像全体を粗く、次にその周りを細かく数える。
    # 票は明るい星どうしの組ほど重くする（星の少ないキャッツアイでは、星雲の結節どうしの偶然の組が同じ票数の山を作った）。
    # 票数が同じならずれの小さい方を選ぶ。
    s_xy = np.array([[s['x'], s['y']] for s in bright_stars])
    g_xy = np.array([[g['px'], g['py']] for g in bright_gaia])
    diff = (s_xy[:, None, :] - g_xy[None, :, :]).reshape(-1, 2)
    weight = (1.0 / np.sqrt(np.outer(np.arange(1, len(s_xy) + 1), np.arange(1, len(g_xy) + 1)))).reshape(-1)
    span, coarse = SEARCH_PIXELS, 8.0
    bins = int(2 * span / coarse)
    hist, _, _ = np.histogram2d(diff[:, 0], diff[:, 1], bins=bins, range=[[-span, span], [-span, span]], weights=weight)
    centers = -span + (np.arange(bins) + 0.5) * coarse
    distance = np.hypot(centers[:, None], centers[None, :])
    i, j = np.unravel_index(np.argmax(hist - 1e-4 * distance), hist.shape)
    cx, cy = centers[i], centers[j]
    fine = 2.0
    hist, _, _ = np.histogram2d(diff[:, 0], diff[:, 1], bins=int(4 * coarse / fine),
                                range=[[cx - 2 * coarse, cx + 2 * coarse], [cy - 2 * coarse, cy + 2 * coarse]], weights=weight)
    i, j = np.unravel_index(np.argmax(hist), hist.shape)
    transform = (1 + 0j, complex(cx - 2 * coarse + (i + 0.5) * fine, cy - 2 * coarse + (j + 0.5) * fine), None)
    radius = 3 * fine
    rms = float('nan')
    pairs = []
    grid = Grid([(s['x'], s['y']) for s in bright_stars], 8.0)
    for step in range(10):
        pairs = []
        for g in bright_gaia:
            x, y = apply(transform, g['px'], g['py'])
            best_k, best_d = None, radius
            for k in grid.near(x, y, radius):
                d = math.hypot(bright_stars[k]['x'] - x, bright_stars[k]['y'] - y)
                if d < best_d:
                    best_k, best_d = k, d
            if best_k is not None:
                pairs.append((g['px'], g['py'], bright_stars[best_k]['x'], bright_stars[best_k]['y']))
        if len(pairs) < 2:
            break
        # 込み合った視野（わし・タランチュラ）では、半径の中に偶然の組が入る。残差の中央値から広がりを見積もり、
        # 3 倍を超える組を外して合わせ直す。半径は最初の 3 × fine より広げない（広げると偶然の組が増え、残差がさらに膨らんだ）。
        for _ in range(2):
            if step >= 4 and len(pairs) >= POLY_MIN_PAIRS:
                transform = (transform[0], transform[1], fit_polynomial(pairs))
            elif len(pairs) >= SIMILARITY_MIN_PAIRS:
                a, b = fit_similarity(pairs)
                transform = (a, b, None)
            else:
                # 組が少ない（キャッツアイ。組の一部は星雲の結節）ときは、拡大・回転を合わせず平行移動だけにする。
                shift = complex(float(np.median([p[2] - p[0] for p in pairs])), float(np.median([p[3] - p[1] for p in pairs])))
                transform = (1 + 0j, shift, None)
            res = np.array([math.hypot(x - ix, y - iy) for (x, y), (_, _, ix, iy) in ((apply(transform, p[0], p[1]), p) for p in pairs)])
            sigma = float(np.median(res)) / 1.1774  # 2 次元の正規分布の距離の中央値は 1.1774 σ
            kept = [p for p, r in zip(pairs, res) if r <= max(3 * sigma, 1.0)]
            if len(kept) < 2 or len(kept) == len(pairs):
                break
            pairs = kept
        rms = sigma
        radius = min(3 * fine, max(MATCH_PIXELS, 3 * sigma))
    return transform, rms, len(pairs)


def match(stars, gaia, placed, radius, zero):
    """
    画像の星ごとに、半径 radius 画素の中で明るさも合う、一番近い Gaia の星の番号（無ければ None）を返します。
    明るさ: G − (zero − 2.5 log10(画像の光束)) が ±MAG_TOLERANCE の中（込み合ったわしでは、半径の中に偶然の星がほぼ 1 つ入る）。
    白く飛んだ星は画像の光束が実際より小さいので、G が予測より明るい側は制限しない。zero が None なら位置だけで選ぶ。
    """
    grid = Grid(placed, 8.0)
    result = []
    for s in stars:
        best, best_d = None, radius
        predicted = zero - 2.5 * math.log10(max(s['flux'], 1e-30)) if zero is not None else None
        for k in grid.near(s['x'], s['y'], radius):
            d = math.hypot(placed[k][0] - s['x'], placed[k][1] - s['y'])
            if d > best_d:
                continue
            if predicted is not None:
                dm = gaia[k]['G'] - predicted
                if dm > MAG_TOLERANCE or (not s['saturated'] and dm < -MAG_TOLERANCE):
                    continue
            best, best_d = k, d
        result.append(best)
    return result


def magnitude_zero_point(stars, gaia, placed, grid, radius):
    """
    白く飛んでいない画像の星と、一番近い Gaia の星の組から、G ≈ zero − 2.5 log10(画像の光束) の zero と、
    差の広がり（中央値からの絶対偏差 × 1.4826）を返します。組が少なければ (None, None)。
    """
    diffs = []
    for s in stars:
        if s['saturated'] or s['flux'] <= 0:
            continue
        best, best_d = None, radius
        for k in grid.near(s['x'], s['y'], radius):
            d = math.hypot(placed[k][0] - s['x'], placed[k][1] - s['y'])
            if d <= best_d:
                best, best_d = k, d
        if best is not None:
            diffs.append(gaia[best]['G'] + 2.5 * math.log10(s['flux']))
    if len(diffs) < 5:
        return None, None
    diffs = np.array(diffs)
    zero = float(np.median(diffs))
    return zero, 1.4826 * float(np.median(np.abs(diffs - zero)))


def load_gaia(Id):
    path = os.path.join(GAIA_DIR, 'gaia_%s.csv' % Id)
    rows = []
    with open(path, encoding='utf-8') as f:
        for r in csv.DictReader(f):
            def num(key):
                try:
                    return float(r[key])
                except (TypeError, ValueError):
                    return None
            rows.append({'id': r['source_id'], 'ra': num('ra'), 'dec': num('dec'), 'G': num('phot_g_mean_mag') or 99.0,
                         'r_med': num('r_med_geo'), 'r_lo': num('r_lo_geo'), 'r_hi': num('r_hi_geo')})
    return rows


def classify(Id, g):
    if Id in ALL_MEMBERS:
        return 'member'
    if g is None:
        return 'unmatched'
    if g['r_lo'] is None or g['r_hi'] is None:
        return 'nodistance'
    d, f, _ = DISTANCES[Id]
    near, far = d * (1 - f), d * (1 + f)
    if g['r_hi'] < near:
        return 'foreground'
    if g['r_lo'] > far:
        return 'background'
    return 'member'


def main():
    folder = sys.argv[1]
    report_path = sys.argv[sys.argv.index('--report') + 1] if '--report' in sys.argv else None
    report = {}
    for Id, field in FIELDS.items():
        path = os.path.join(folder, Id + 'Stars.csv')
        if not os.path.exists(path) or not os.path.exists(os.path.join(GAIA_DIR, 'gaia_%s.csv' % Id)):
            print('skip', Id)
            continue
        with open(path, encoding='utf-8') as f:
            rows = list(csv.DictReader(f))
        fields = [c for c in (list(rows[0].keys()) if rows else []) if c not in ('gaia', 'gaia_id', 'gaia_g', 'gaia_r')]
        fields += ['gaia', 'gaia_id', 'gaia_g', 'gaia_r']
        stars = [{'x': float(r['x']), 'y': float(r['y']), 'flux': float(r['r']) + float(r['g']) + float(r['b']),
                  'saturated': r.get('saturated', '0') == '1'} for r in rows]
        gaia = load_gaia(Id)
        W, H = field[5], field[6]
        scale = field[2] * 60 / W  # 秒角 / 画素
        for g in gaia:
            g['px'], g['py'] = project(field, g['ra'], g['dec'])
        gaia = [g for g in gaia if -20 <= g['px'] <= W + 20 and -20 <= g['py'] <= H + 20]
        transform, rms, pairs = register(stars, gaia, scale)
        radius = max(MATCH_PIXELS, MATCH_ARCSEC / scale, min(6.0, 2.0 * rms) if rms == rms else 0)
        placed = [apply(transform, g['px'], g['py']) for g in gaia]
        zero, spread = magnitude_zero_point(stars, gaia, placed, Grid(placed, 8.0), min(radius, max(MATCH_PIXELS, 2 * rms)))
        matches = match(stars, gaia, placed, radius, zero)
        # 偶然の対応の見積もり: Gaia の位置を 40 画素ずらして同じ照合をし、対応した数の平均。
        chance = sum(sum(k is not None for k in match(stars, gaia, [(x + dx, y + dy) for x, y in placed], radius, zero))
                     for dx, dy in ((40, 0), (0, 40), (-40, 0), (0, -40))) / 4
        counts = {}
        for row, best in zip(rows, matches):
            g = gaia[best] if best is not None else None
            kind = classify(Id, g)
            counts[kind] = counts.get(kind, 0) + 1
            row['gaia'] = kind
            row['gaia_id'] = g['id'] if g else ''
            row['gaia_g'] = '%.3f' % g['G'] if g else ''
            row['gaia_r'] = '%.0f' % g['r_med'] if g and g['r_med'] is not None else ''
        key = [r for r in rows if r.get('z', '') != '']
        a = transform[0]
        info = {
            'stars': len(rows), 'gaia_in_frame': len(gaia), 'registration_pairs': pairs, 'rms_px': round(rms, 2),
            'scale': round(abs(a), 4), 'rotation_deg': round(math.degrees(math.atan2(a.imag, a.real)), 3),
            'shift_px': [round(transform[1].real, 1), round(transform[1].imag, 1)],
            'polynomial': transform[2] is not None, 'match_radius_px': round(radius, 2),
            'mag_zero': None if zero is None else round(zero, 2), 'mag_spread': None if spread is None else round(spread, 2),
            'matched': sum(k is not None for k in matches), 'chance_matches': round(chance), 'counts': counts,
            'key_stars': [{'x': r['x'], 'y': r['y'], 'gaia': r['gaia'], 'gaia_g': r['gaia_g'], 'gaia_r': r['gaia_r']} for r in key],
        }
        if Id in DISTANCES:
            info['distance_pc'], info['width'], info['source'] = DISTANCES[Id]
        report[Id] = info
        print(Id, json.dumps(info, ensure_ascii=False))
        with open(path, 'w', encoding='utf-8', newline='\n') as f:
            writer = csv.DictWriter(f, fieldnames=fields, lineterminator='\n')
            writer.writeheader()
            writer.writerows(rows)
    if report_path:
        with open(report_path, 'w', encoding='utf-8') as f:
            json.dump(report, f, ensure_ascii=False, indent=1)


if __name__ == '__main__':
    main()
