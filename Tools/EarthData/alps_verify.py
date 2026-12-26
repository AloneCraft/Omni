"""alps_bake.py が焼いたファイルを読み直し、元のデータと比べて結果を書き出す。

使い方: C:/Python314/python.exe -I alps_verify.py [--dir 焼いたファイルのフォルダー] [--out 結果の書き出し先]
標準ライブラリだけで動く。入力・焼いたファイルは読み取りだけ。
確かめる内容:
  (a) 細かい標高の無作為な 2,000 点を、元の画素と比べた最大の差（量子化だけなので 0.05 m 以内のはず）
  (b) 粗い標高の無作為な 2,000 点（うち 200 点は範囲の端）を、元の 3x3 の平均と比べた最大の差
  (c) 川・湖の数と、主な 7 つの湖の湖面の高さ（HydroLAKES の Elevation 項目との比較つき）
  (d) 川の並びと、下流で高さが増えていないこと
"""
import math
import os
import random
import struct
import sys
import time
from array import array
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # -I では隣のファイルが見えないため
import geotiff  # noqa: E402
import shapefile_reader as sr  # noqa: E402

DATA = r'D:\CodexTemp\earth-vo\data'
DEM_DIR = DATA + r'\dem'
LAKES_ZIP = DATA + r'\lakes\HydroLAKES_polys_v10_shp.zip'
BAKED = str(Path(__file__).resolve().parents[2] / 'Assets/Developer/Prototypes/Earth/Data/Alps')
OUT = DATA + r'\alps\bake-verify.txt'
BBOX = (6.0, 45.0, 12.0, 48.0)


class Source:
    """元のタイル群を、タグの基準点だけを頼りに引く（ファイル名の約束には頼らない）。"""

    def __init__(self):
        self.tiles = []  # (tie_lat_as, tie_lon_as, GeoTiff)
        for n in sorted(os.listdir(DEM_DIR)):
            if not n.endswith('_DEM.tif'):
                continue
            g = geotiff.GeoTiff(os.path.join(DEM_DIR, n))
            if not g.pixel_is_point:
                raise ValueError('PixelIsPoint ではない: ' + n)
            _i, _j, _, x, y, _ = g.tags[33922][:6]
            self.tiles.append((round(y * 3600), round(x * 3600), g))
        self.cache = {}

    def get(self, lat_as, lon_as):
        """秒角の整数で指定した点の元の値。画素が無ければ None。"""
        for tl, tn, g in self.tiles:
            r, c = tl - lat_as, lon_as - tn
            if 0 <= r < g.height and 0 <= c < g.width:
                key = (id(g), r // g.th, c // g.tw)
                blk = self.cache.get(key)
                if blk is None:
                    blk = self.cache[key] = g.read_tile(c // g.tw, r // g.th)
                return blk[(r % g.th) * g.tw + (c % g.tw)]
        return None


def read_dem(path):
    with open(path, 'rb') as f:
        head = f.read(64)
        magic, ver, north, south, west, east, w, h, step, off, sc = struct.unpack('<4sI4d2Id2f', head)
        if magic != b'EDEM' or ver != 1:
            raise ValueError('EDEM ではない: ' + path)
        data = array('H')
        data.frombytes(f.read(w * h * 2))
    if len(data) != w * h:
        raise ValueError('大きさが合わない: ' + path)
    return dict(north=north, south=south, west=west, east=east, w=w, h=h, step=step, off=off, sc=sc, data=data)


def read_rivers(path):
    with open(path, 'rb') as f:
        buf = f.read()
    magic, ver, n = struct.unpack_from('<4sII', buf, 0)
    if magic != b'ERIV' or ver != 1:
        raise ValueError('ERIV ではない')
    pos, segs = 12, []
    for _ in range(n):
        i, nd, o, dis, up, vc = struct.unpack_from('<IIB3xffI', buf, pos)
        pos += 24
        v = [struct.unpack_from('<iif', buf, pos + 12 * k) for k in range(vc)]
        pos += 12 * vc
        segs.append(dict(id=i, nd=nd, ord=o, dis=dis, up=up, v=v))
    if pos != len(buf):
        raise ValueError('川の末尾に余りがある')
    return segs


def read_lakes(path):
    with open(path, 'rb') as f:
        buf = f.read()
    magic, ver, n = struct.unpack_from('<4sII', buf, 0)
    if magic != b'ELAK' or ver != 1:
        raise ValueError('ELAK ではない')
    pos, lakes = 12, []
    for _ in range(n):
        i, surf, area, nl = struct.unpack_from('<IffH', buf, pos)
        pos += 14
        name = buf[pos:pos + nl].decode('utf-8')
        pos += nl
        rc, = struct.unpack_from('<I', buf, pos)
        pos += 4
        rings = []
        for _ in range(rc):
            vc, = struct.unpack_from('<I', buf, pos)
            pos += 4
            rings.append(struct.unpack_from('<%di' % (2 * vc), buf, pos))
            pos += 8 * vc
        lakes.append(dict(id=i, surf=surf, area=area, name=name, rings=rings))
    if pos != len(buf):
        raise ValueError('湖の末尾に余りがある')
    return lakes


def main():
    d, out = BAKED, OUT
    if '--dir' in sys.argv:
        d = sys.argv[sys.argv.index('--dir') + 1]
    if '--out' in sys.argv:
        out = sys.argv[sys.argv.index('--out') + 1]
    rnd = random.Random(20261116)
    L = ['アルプス焼き直しの確認 (alps_verify.py)', '焼いたファイル: ' + d, '']
    t0 = time.time()
    src = Source()
    fine = read_dem(os.path.join(d, 'AlpsDem30m.bytes'))
    coarse = read_dem(os.path.join(d, 'AlpsDem90m.bytes'))
    for name, g in (('細かい', fine), ('粗い', coarse)):
        L.append('%s標高: %d x %d、北 %.1f 南 %.1f 西 %.1f 東 %.1f、step %.0f 秒角、offset %.1f scale %.2f' % (
            name, g['w'], g['h'], g['north'], g['south'], g['west'], g['east'], g['step'], g['off'], g['sc']))

    def height(g, r, c):
        return g['off'] + g['sc'] * g['data'][r * g['w'] + c]

    # (a) 細かい標高
    mx, worst, nmiss = 0.0, None, 0
    for _ in range(2000):
        r, c = rnd.randrange(fine['h']), rnd.randrange(fine['w'])
        lat_as = round(fine['north'] * 3600) - r
        lon_as = round(fine['west'] * 3600) + c
        v = src.get(lat_as, lon_as)
        if v is None:
            nmiss += 1
            continue
        e = abs(height(fine, r, c) - v)
        if e > mx:
            mx, worst = e, (r, c, v, height(fine, r, c))
    L += ['', '(a) 細かい標高 2,000 点 vs 元の画素: 最大の差 %.5f m（元の画素が無かった点 %d）%s' % (
        mx, nmiss, '' if worst is None else '  最大の点 (行%d, 列%d) 元 %.4f 焼 %.1f' % worst),
        '    判定: %s（量子化の 0.05 m + float 誤差 以内か）' % ('合格' if mx <= 0.0501 else '不合格')]

    # (b) 粗い標高: 無作為 1,800 点 + 端の 200 点
    pts = [(rnd.randrange(coarse['h']), rnd.randrange(coarse['w'])) for _ in range(1800)]
    for k in range(200):
        side = k % 4
        pts.append([(0, rnd.randrange(coarse['w'])), (coarse['h'] - 1, rnd.randrange(coarse['w'])),
                    (rnd.randrange(coarse['h']), 0), (rnd.randrange(coarse['h']), coarse['w'] - 1)][side])
    mx_all = mx_edge = 0.0
    worst = None
    nfew = 0
    for k, (r, c) in enumerate(pts):
        lat_as = round(coarse['north'] * 3600) - r * 3
        lon_as = round(coarse['west'] * 3600) + c * 3
        vals = [v for dy in (-1, 0, 1) for dx in (-1, 0, 1)
                for v in [src.get(lat_as + dy, lon_as + dx)] if v is not None]
        if len(vals) < 9:
            nfew += 1
        e = abs(height(coarse, r, c) - sum(vals) / len(vals))
        if k >= 1800:
            mx_edge = max(mx_edge, e)
        if e > mx_all:
            mx_all, worst = e, (r, c, len(vals), sum(vals) / len(vals), height(coarse, r, c))
    L += ['', '(b) 粗い標高 2,000 点（うち 200 点は範囲の端）vs 元の 3x3 の平均: 最大の差 %.5f m（端の 200 点だけでは %.5f m）' % (
        mx_all, mx_edge),
        '    窓の中の画素が 9 個未満だった点: %d 点（範囲の端）  最大の点 (行%d, 列%d, 画素数%d) 元の平均 %.4f 焼 %.1f' % ((nfew,) + worst),
        '    判定: %s（量子化の 0.05 m + float 誤差 以内か）' % ('合格' if mx_all <= 0.0501 else '不合格')]
    L.append('    元データを引くのにかかった時間: %.1f 秒' % (time.time() - t0))

    # (c) 川と湖
    rivers_path = os.path.join(d, 'AlpsRivers.bytes')  # 川は配らないので、無いのが普通
    rivers = read_rivers(rivers_path) if os.path.exists(rivers_path) else []
    lakes = read_lakes(os.path.join(d, 'AlpsLakes.bytes'))
    nv = sum(len(s['v']) for s in rivers)
    nan_v = sum(1 for s in rivers for v in s['v'] if math.isnan(v[2]))
    rises = 0
    for s in rivers:
        cur = None
        for _la, _lo, z in s['v']:
            if math.isnan(z):
                continue
            if cur is not None and z > cur + 1e-4:
                rises += 1
            cur = z
    L += ['', '(c) 川: %d 区間、頂点 %d 個（高さが NaN の頂点 %d 個）、下流へ向かって高さが増える箇所 %d 個（0 のはず）' % (
        len(rivers), nv, nan_v, rises),
        '    湖: %d 個、輪 %d 本、頂点 %d 個、名前のある湖 %d 個' % (
            len(lakes), sum(len(k['rings']) for k in lakes), sum(len(r) // 2 for k in lakes for r in k['rings']),
            sum(1 for k in lakes if k['name']))]
    # 並びの確認（焼いた後の先頭と末尾の高さ）
    dn = sum(1 for s in rivers if not math.isnan(s['v'][0][2]) and not math.isnan(s['v'][-1][2]) and s['v'][0][2] > s['v'][-1][2])
    upn = sum(1 for s in rivers if not math.isnan(s['v'][0][2]) and not math.isnan(s['v'][-1][2]) and s['v'][0][2] < s['v'][-1][2])
    L.append('    焼いた後の並び: 先頭が高い %d 本 / 先頭が低い %d 本（0 のはず）' % (dn, upn))

    # 主な湖。HydroLAKES の Elevation 項目（元データの値）も並べる
    zf = sr.open_zip(LAKES_ZIP)
    recs = [(i, bb) for i, bb, _ in sr.iter_shp(zf, sr.find_member(zf, '.shp'), BBOX)]
    rows, _f = sr.read_dbf_rows(zf, sr.find_member(zf, '.dbf'), [i for i, _ in recs], encoding='latin-1')
    elev = {int(r['Hylak_id']): r['Elevation'] for r in rows.values()}
    want = [('Geneva', ('geneva',)), ('Constance', ('constance',)), ('Garda', ('garda',)), ('Maggiore', ('maggiore',)),
            ('Como', ('como',)), ('Luzern', ('luzern', 'lucerne')), ('Wangen Lachen (Zürichsee と推定)', ('wangen lachen',))]
    L.append('    主な湖の湖面の高さ（焼いた値 / 元データの Elevation 項目）:')
    for disp, keys in want:
        hit = [k for k in lakes if k['name'].lower() in keys]
        for k in sorted(hit, key=lambda k: -k['area']):
            L.append('      %-34s Hylak_id=%-6d 名前=%-14s 面積 %7.2f km2  焼 %8.2f m / Elevation %s m' % (
                disp, k['id'], k['name'], k['area'], k['surf'], elev.get(k['id'])))
        if not hit:
            L.append('      %-34s 見つからない' % disp)
    L.append('')
    L.append('かかった時間: %.1f 秒' % (time.time() - t0))
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, 'w', encoding='utf-8') as f:
        f.write('\n'.join(L) + '\n')
    print('\n'.join(L))


if __name__ == '__main__':
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8')
    main()
