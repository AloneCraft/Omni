"""CosmicScale: 星雲の主な星（中心星・パルサー・トラペジウム・R136）の奥行きを、星の一覧（Guides/<Id>Stars.csv）の z 列に書きます（開発用）。

使い方: python key_stars.py <Guides のフォルダ>   （make_all.sh が make_guides.py の後に呼ぶ）
主な星の天球座標（J2000）を、画像の中心・視野・北の向き（各機関の画像のページの値、SOURCES.md）で元画像の画素へ写し、
予測の位置から KEY_RADIUS 画素以内で一番明るい星をその星とみなして、z（画像の面の座標の奥行き。-1..1、主役のカメラは −z の側）を入れます。
Gaia の一覧（GuideSources/Gaia）がある画像は、Gaia の星で合わせた変換（gaia_members.register）で写し、REGISTERED_RADIUS 画素か REGISTERED_ARCSEC 秒角の大きい方の中を探します
（タランチュラの画像はページの値から約 50 画素ずれていて、30 画素以内の一番明るい星は R136 の外の星だった）。
他の星の z は空のまま（描くときに形の模型の密度から奥行きを選ぶ）。z の列が既にあれば書き直します。
"""
import csv, math, os, sys

sys.dont_write_bytecode = True  # Assets の中に __pycache__ を作らない（Unity が取り込む）


def ra(h, m, s):
    return (h + m / 60 + s / 3600) * 15


def dec(sign, d, m, s):
    return sign * (d + m / 60 + s / 3600)


# 画像: 中心の赤経・赤緯（度）、視野の幅・高さ（分角）、北の向き（度。+ は上から左へ傾く）、元画像の画素数。
FIELDS = {
    'Ring': (ra(18, 53, 35.21), dec(1, 33, 1, 44.13), 2.10, 2.10, 11.7, 1280, 1280),
    'Crab': (ra(5, 34, 32.53), dec(1, 22, 0, 54.87), 6.41, 6.41, 0.0, 1280, 1280),
    'CatsEye': (ra(17, 58, 33.26), dec(1, 66, 37, 58.15), 1.17, 1.17, 144.6, 1280, 1280),
    'Helix': (ra(22, 29, 38.61), dec(-1, 20, 50, 14.0), 37.51, 37.51, 0.0, 1280, 1280),
    'Orion': (ra(5, 35, 9.73), dec(-1, 5, 24, 50.32), 30.03, 30.03, 0.0, 1280, 1280),
    'Tarantula': (ra(5, 38, 42.61), dec(-1, 69, 6, 3.89), 13.43, 13.70, -134.7, 1280, 1305),
}
# 主な星: 星雲、名前、赤経・赤緯、奥行き z。惑星状星雲の中心星・かにのパルサー・R136 は中心（z = 0）。
# トラペジウム（θ1 Ori C）はオリオンの奥の壁（放物面、中心で z ≈ 0.2〜0.28）の手前の空洞（O'Dell 2001）。
KEYS = [
    ('Ring', 'central star', ra(18, 53, 35.08), dec(1, 33, 1, 45.0), 0.0),
    ('Helix', 'central star', ra(22, 29, 38.55), dec(-1, 20, 50, 13.6), 0.0),
    ('CatsEye', 'central star', ra(17, 58, 33.42), dec(1, 66, 37, 59.5), 0.0),
    ('Crab', 'Crab pulsar', ra(5, 34, 31.94), dec(1, 22, 0, 52.2), 0.0),
    ('Orion', 'theta1 Ori C', ra(5, 35, 16.46), dec(-1, 5, 23, 22.8), 0.1),
    ('Tarantula', 'R136a1', ra(5, 38, 42.39), dec(-1, 69, 6, 2.9), 0.0),
]
KEY_RADIUS = 30.0
REGISTERED_RADIUS = 10.0
REGISTERED_ARCSEC = 1.5  # キャッツアイ（0.055 秒角/画素）の中心星はカタログの位置から約 0.8 秒角（15 画素）


def to_pixel(field, a, d):
    a0, d0, w, h, north, W, H = field
    east = (a - a0) * math.cos(math.radians(d0)) * 60
    north_off = (d - d0) * 60
    t = math.radians(north)
    up = north_off * math.cos(t) - east * math.sin(t)
    left = east * math.cos(t) + north_off * math.sin(t)
    return W / 2 - left / w * W, H / 2 - up / h * H


def registered_pixel(Id, rows, a, d):
    """Gaia の星で合わせた変換で天球座標を画素へ写します。Gaia の一覧が無ければ None。"""
    import gaia_members as gm  # gaia_members は FIELDS をこのファイルから読むので、ここで読む
    if Id not in gm.FIELDS or not os.path.exists(os.path.join(gm.GAIA_DIR, 'gaia_%s.csv' % Id)):
        return None
    field = gm.FIELDS[Id]
    stars = [{'x': float(r['x']), 'y': float(r['y']), 'flux': float(r['r']) + float(r['g']) + float(r['b']),
              'saturated': r.get('saturated', '0') == '1'} for r in rows]
    gaia = gm.load_gaia(Id)
    W, H = field[5], field[6]
    for g in gaia:
        g['px'], g['py'] = gm.project(field, g['ra'], g['dec'])
    gaia = [g for g in gaia if -20 <= g['px'] <= W + 20 and -20 <= g['py'] <= H + 20]
    transform, _, _ = gm.register(stars, gaia, field[2] * 60 / W)
    return gm.apply(transform, *gm.project(field, a, d))


def main():
    folder = sys.argv[1]
    for Id in FIELDS:
        path = os.path.join(folder, Id + 'Stars.csv')
        if not os.path.exists(path):
            continue
        with open(path, encoding='utf-8') as f:
            rows = list(csv.DictReader(f))
        fields = list(rows[0].keys()) if rows else []
        if 'z' not in fields:
            fields.append('z')
        for row in rows:
            row['z'] = ''
        for key_id, name, a, d, z in KEYS:
            if key_id != Id:
                continue
            registered = registered_pixel(Id, rows, a, d)
            x, y = registered if registered is not None else to_pixel(FIELDS[Id], a, d)
            field = FIELDS[Id]
            limit = max(REGISTERED_RADIUS, REGISTERED_ARCSEC / (field[2] * 60 / field[5])) if registered is not None else KEY_RADIUS
            near = [r for r in rows if math.hypot(float(r['x']) - x, float(r['y']) - y) <= limit]
            if not near:
                print('not found', Id, name)
                continue
            best = max(near, key=lambda r: float(r['r']) + float(r['g']) + float(r['b']))
            best['z'] = '%g' % z
            print(Id, name, 'x=%s y=%s z=%g' % (best['x'], best['y'], z))
        with open(path, 'w', encoding='utf-8', newline='\n') as f:
            writer = csv.DictWriter(f, fieldnames=fields, lineterminator='\n')
            writer.writeheader()
            writer.writerows(rows)


if __name__ == '__main__':
    main()
