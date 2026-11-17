"""アルプス周辺（北緯 45〜48 度、東経 6〜12 度）の標高・川・湖を読み、中身の一覧と確認用の画像を作る。

使い方: C:/Python314/python.exe -I alps_inspect.py [--use-cache] [--out 出力先]
標準ライブラリだけで動く。入力は読み取りだけで、出力先（既定 D:\\CodexTemp\\earth-vo\\data\\alps）にだけ書く。
タイルは 1 枚ずつ読んで縮めるので、メモリは数百 MB に収まる。
"""
import math
import multiprocessing as mp
import os
import pickle
import struct
import sys
import time
import zlib
from array import array

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # -I では隣のファイルが見えないため
import geotiff  # noqa: E402
import shapefile_reader as sr  # noqa: E402

DATA = r'D:\CodexTemp\earth-vo\data'
DEM_DIR = DATA + r'\dem'
RIVERS_ZIP = DATA + r'\rivers\HydroRIVERS_v10_eu_shp.zip'
LAKES_ZIP = DATA + r'\lakes\HydroLAKES_polys_v10_shp.zip'
BBOX = (6.0, 45.0, 12.0, 48.0)  # 経度最小, 緯度最小, 経度最大, 緯度最大
OV_PPD = 250  # 全体図: 1 度あたりの画素数（6 度 x 3 度 -> 1500 x 750）
ZOOM_BOX = (9.0, 46.0, 10.0, 47.0)
ZOOM_PPD = 1200  # 拡大図: 1 度 -> 1200 画素

MAJOR_LAKES = [  # (表示名, 名前に含まれる語（小文字）, 中心の経度, 緯度)
    ('Geneva / Léman', ('geneva', 'léman', 'leman'), 6.55, 46.45),
    ('Constance / Bodensee', ('constance', 'bodensee', 'boden'), 9.35, 47.6),
    ('Como', ('como',), 9.27, 46.0),
    ('Maggiore', ('maggiore',), 8.6, 45.95),
    ('Garda', ('garda',), 10.7, 45.65),
    ('Zurich', ('zurich', 'zürich'), 8.7, 47.25),
    ('Lucerne / Vierwaldstättersee', ('lucerne', 'luzern', 'vierwald'), 8.4, 47.0),
]


# ---------------------------------------------------------------- 標高の読み取り
def tile_name(lat, lon):
    return 'Copernicus_DSM_COG_10_N%02d_00_E%03d_00_DEM.tif' % (lat, lon)


def process_dem(args):
    """標高 1 枚を読み、タグ・統計・全体図用の縮小値（と、必要なら拡大図用の縮小値）を返す。"""
    lat, lon, want_zoom = args
    t0 = time.time()
    g = geotiff.GeoTiff(os.path.join(DEM_DIR, tile_name(lat, lon)))
    W, H, tw, th = g.width, g.height, g.tw, g.th
    step = W / OV_PPD
    xs = [(i, int(i * step + step * 0.25)) for i in range(OV_PPD)] + \
         [(i, int(i * step + step * 0.75)) for i in range(OV_PPD)]  # 1 出力画素につき 2 x 2 点の平均
    ys = list(xs)
    ov = array('d', [0.0]) * (OV_PPD * OV_PPD)
    zstep = W // ZOOM_PPD
    zx = [(i, i * zstep + zstep // 2) for i in range(ZOOM_PPD)]
    zoom = array('f', [0.0]) * (ZOOM_PPD * ZOOM_PPD) if want_zoom else None
    mn, mx, nan, bad, inf, total = 1e30, -1e30, 0, 0, 0, 0
    isnan, isinf = math.isnan, math.isinf
    for ty in range(g.tiles_y):
        for tx in range(g.tiles_x):
            t = g.read_tile(tx, ty)
            ww = min(tw, W - tx * tw)  # 端のタイルは余白つきなので、有効な範囲だけ数える
            hh = min(th, H - ty * th)
            if ww == tw and hh == th:
                valid = t
            else:
                valid = array(g.typecode)
                for r in range(hh):
                    valid.extend(t[r * tw:r * tw + ww])
            total += len(valid)
            n_nan = sum(map(isnan, valid))
            nan += n_nan
            if n_nan:
                valid = array(g.typecode, [v for v in valid if v == v])
            inf += sum(map(isinf, valid))
            if len(valid):
                mn, mx = min(mn, min(valid)), max(mx, max(valid))
                bad += sum(1 for v in valid if v < -500 or v > 9000)
            for oy, y in ys:
                if y // th != ty:
                    continue
                base = (y - ty * th) * tw - tx * tw
                for ox, x in xs:
                    if x // tw == tx:
                        ov[oy * OV_PPD + ox] += t[base + x]
            if want_zoom:
                for oy in range(ZOOM_PPD):
                    y = oy * zstep + zstep // 2
                    if y // th != ty:
                        continue
                    base = (y - ty * th) * tw - tx * tw
                    for ox, x in zx:
                        if x // tw == tx:
                            zoom[oy * ZOOM_PPD + ox] = t[base + x]
    g.close()
    return dict(lat=lat, lon=lon, desc=g.describe(), min=mn, max=mx, nan=nan, bad=bad, inf=inf,
                total=total, ov=array('f', (v / 4.0 for v in ov)), zoom=zoom, secs=time.time() - t0)


# ---------------------------------------------------------------- 川と湖の読み取り
def process_rivers(_):
    t0 = time.time()
    zf = sr.open_zip(RIVERS_ZIP)
    shp = sr.find_member(zf, '.shp')
    dbf = sr.find_member(zf, '.dbf')
    recs = [(i, parts) for i, _bb, parts in sr.iter_shp(zf, shp, BBOX)]
    rows, fields = sr.read_dbf_rows(zf, dbf, [i for i, _ in recs])
    out = [dict(id=i, parts=parts, ord=rows[i].get('ORD_STRA'), upland=rows[i].get('UPLAND_SKM'),
                dis=rows[i].get('DIS_AV_CMS')) for i, parts in recs]
    return dict(kind='rivers', items=out, fields=fields, secs=time.time() - t0)


def process_lakes(_):
    t0 = time.time()
    zf = sr.open_zip(LAKES_ZIP)
    shp = sr.find_member(zf, '.shp')
    dbf = sr.find_member(zf, '.dbf')
    recs = [(i, bb, parts) for i, bb, parts in sr.iter_shp(zf, shp, BBOX)]
    rows, fields = sr.read_dbf_rows(zf, dbf, [i for i, _, _ in recs])
    out = []
    for i, bb, parts in recs:
        r = rows[i]
        out.append(dict(id=i, bbox=bb, parts=parts, name=r.get('Lake_name', ''), area=r.get('Lake_area'),
                        country=r.get('Country', ''), hylak=r.get('Hylak_id'),
                        lon=r.get('Pour_long'), lat=r.get('Pour_lat')))
    return dict(kind='lakes', items=out, fields=fields, secs=time.time() - t0)


def dispatch(job):
    if job[0] == 'dem':
        return process_dem(job[1])
    if job[0] == 'rivers':
        return process_rivers(None)
    return process_lakes(None)


# ---------------------------------------------------------------- 画像
def write_png(path, w, h, rgb):
    def chunk(tag, data):
        c = struct.pack('>I', len(data)) + tag + data
        return c + struct.pack('>I', zlib.crc32(tag + data) & 0xffffffff)
    raw = bytearray()
    stride = w * 3
    for y in range(h):
        raw.append(0)
        raw += rgb[y * stride:(y + 1) * stride]
    png = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) + \
        chunk(b'IDAT', zlib.compress(bytes(raw), 6)) + chunk(b'IEND', b'')
    with open(path, 'wb') as f:
        f.write(png)


_PALETTE = [(0, (98, 140, 82)), (500, (150, 165, 100)), (1200, (170, 150, 105)), (2000, (150, 125, 100)),
            (2800, (170, 165, 160)), (3600, (245, 245, 250))]


def elev_color(z):
    if z <= _PALETTE[0][0]:
        return _PALETTE[0][1]
    for (z0, c0), (z1, c1) in zip(_PALETTE, _PALETTE[1:]):
        if z <= z1:
            f = (z - z0) / (z1 - z0)
            return tuple(c0[k] + (c1[k] - c0[k]) * f for k in range(3))
    return _PALETTE[-1][1]


def hillshade_rgb(z, W, H, lat_top, ppd, zfac):
    """陰影図（北西から高度 45 度で照らす）に標高の色をかけた RGB を返す。"""
    alt, az = math.radians(45), math.radians(315)
    lx, ly, lz = math.cos(alt) * math.sin(az), math.cos(alt) * math.cos(az), math.sin(alt)
    dy = 110950.0 / ppd  # 緯度 1 度は約 111 km
    rgb = bytearray(W * H * 3)
    for y in range(H):
        lat = lat_top - (y + 0.5) / ppd
        dx = 111320.0 * math.cos(math.radians(lat)) / ppd
        r0, r1, r2 = z[max(y - 1, 0) * W:max(y - 1, 0) * W + W], z[y * W:y * W + W], \
            z[min(y + 1, H - 1) * W:min(y + 1, H - 1) * W + W]
        for x in range(W):
            xm, xp = max(x - 1, 0), min(x + 1, W - 1)
            gx = ((r0[xp] + 2 * r1[xp] + r2[xp]) - (r0[xm] + 2 * r1[xm] + r2[xm])) / (8 * dx) * zfac
            gy = ((r0[xm] + 2 * r0[x] + r0[xp]) - (r2[xm] + 2 * r2[x] + r2[xp])) / (8 * dy) * zfac
            inv = 1.0 / math.sqrt(gx * gx + gy * gy + 1.0)
            s = (-gx * lx - gy * ly + lz) * inv
            s = max(s, 0.0) / 0.7071
            m = min(1.0, 0.15 + 0.65 * s)
            c = elev_color(r1[x])
            o = (y * W + x) * 3
            rgb[o] = int(c[0] * m)
            rgb[o + 1] = int(c[1] * m)
            rgb[o + 2] = int(c[2] * m)
    return rgb


def fill_polygon(rgb, W, H, box, ppd, parts, color):
    """多角形（穴は偶奇規則で抜く）を塗る。座標は box の左上を原点にした画素へ変換する。"""
    x0, y_top = box[0], box[3]
    polys = [[((lo - x0) * ppd, (y_top - la) * ppd) for lo, la in p] for p in parts]
    ymin = max(0, int(math.floor(min(p[1] for q in polys for p in q))))
    ymax = min(H - 1, int(math.ceil(max(p[1] for q in polys for p in q))))
    r, g, b = color
    for y in range(ymin, ymax + 1):
        yc = y + 0.5
        xsx = []
        for q in polys:
            for (ax, ay), (bx, by) in zip(q, q[1:] + q[:1]):
                if (ay <= yc) != (by <= yc):
                    xsx.append(ax + (yc - ay) * (bx - ax) / (by - ay))
        xsx.sort()
        for a, b2 in zip(xsx[0::2], xsx[1::2]):
            for x in range(max(0, int(math.floor(a + 0.5))), min(W, int(math.floor(b2 + 0.5)))):
                o = (y * W + x) * 3
                rgb[o], rgb[o + 1], rgb[o + 2] = r, g, b


def draw_line(rgb, W, H, x0, y0, x1, y1, width, color):
    n = int(max(abs(x1 - x0), abs(y1 - y0))) + 1
    rad = (width - 1) / 2.0
    lo, hi = -int(math.floor(rad)), int(math.floor(rad)) + 1
    r, g, b = color
    for k in range(n + 1):
        t = k / n
        px, py = int(x0 + (x1 - x0) * t), int(y0 + (y1 - y0) * t)
        for dy in range(lo, hi):
            yy = py + dy
            if 0 <= yy < H:
                for dx in range(lo, hi):
                    xx = px + dx
                    if 0 <= xx < W:
                        o = (yy * W + xx) * 3
                        rgb[o], rgb[o + 1], rgb[o + 2] = r, g, b


def overlay(rgb, W, H, box, ppd, lakes, rivers, min_ord, width_of):
    for lk in lakes:
        b = lk['bbox']
        if b[2] < box[0] or b[0] > box[2] or b[3] < box[1] or b[1] > box[3]:
            continue
        fill_polygon(rgb, W, H, box, ppd, lk['parts'], (120, 200, 255))
    for rv in rivers:
        if rv['ord'] is None or rv['ord'] < min_ord:
            continue
        wd = width_of(rv['ord'])
        for pts in rv['parts']:
            px = [((lo - box[0]) * ppd, (box[3] - la) * ppd) for lo, la in pts]
            for (ax, ay), (bx, by) in zip(px, px[1:]):
                if max(ax, bx) < -5 or min(ax, bx) > W + 5 or max(ay, by) < -5 or min(ay, by) > H + 5:
                    continue
                draw_line(rgb, W, H, ax, ay, bx, by, wd, (0, 60, 255))


# ---------------------------------------------------------------- 一覧の文章
def lake_name(lk):
    return lk['name'] or '(名前なし)'


def build_report(dems, rivers, lakes, times):
    L = ['アルプス周辺データの確認（範囲: 北緯 45〜48 度、東経 6〜12 度）',
         '作成: alps_inspect.py（標準ライブラリのみ）', '']
    L.append('== 標高 (Copernicus GLO-30 COG) ==')
    first = dems[0]
    L.append('タイル数: %d 枚' % len(dems))
    L.append('タグ（全タイルで同じかは下の一覧で確認）:')
    for s in first['desc']:
        L.append('  ' + s)
    diff = [d for d in dems if d['desc'][1:6] != first['desc'][1:6]]
    L.append('  他タイルとタグ（大きさ以外）が違うタイル: %s' % (', '.join('N%d E%d' % (d['lat'], d['lon']) for d in diff) or 'なし'))
    L.append('')
    L.append('タイルごとの標高と欠け（m）。NaN=数値でない画素、範囲外=-500 未満か 9000 超の画素')
    L.append('  タイル    最小      最大   NaN  範囲外  無限  画素数      秒   左上の角(経度,緯度)')
    for d in sorted(dems, key=lambda d: (-d['lat'], d['lon'])):
        pos = [s for s in d['desc'] if s.startswith('地理参照')][0].split('lon=')[1].split(',')[0].replace(' lat=', ',')
        L.append('  N%d E%03d %8.1f %9.1f %5d %6d %5d %9d %6.1f  %s' % (
            d['lat'], d['lon'], d['min'], d['max'], d['nan'], d['bad'], d['inf'], d['total'], d['secs'], pos))
    L.append('全体: 最小 %.1f m、最大 %.1f m、NaN 合計 %d、範囲外合計 %d' % (
        min(d['min'] for d in dems), max(d['max'] for d in dems),
        sum(d['nan'] for d in dems), sum(d['bad'] for d in dems)))
    L.append('')
    L.append('== 川 (HydroRIVERS v10 eu) ==')
    L.append('項目: ' + ', '.join(rivers['fields']))
    items = rivers['items']
    L.append('範囲と境界箱が重なる川の区間: %d 本' % len(items))
    cnt = {}
    for r in items:
        cnt[r['ord']] = cnt.get(r['ord'], 0) + 1
    for k in sorted(cnt, key=lambda k: (k is None, k)):
        L.append('  ORD_STRA=%s: %d 本' % (k, cnt[k]))
    big = sorted(items, key=lambda r: -(r['dis'] or 0))[:5]
    L.append('流量(DIS_AV_CMS)が大きい上位 5 区間: ' + ', '.join('%.0f m3/s (ORD %s)' % (r['dis'], r['ord']) for r in big))
    L.append('')
    L.append('== 湖 (HydroLAKES v10) ==')
    L.append('項目: ' + ', '.join(lakes['fields']))
    litems = lakes['items']
    inside = [lk for lk in litems if BBOX[0] <= (lk['bbox'][0] + lk['bbox'][2]) / 2 <= BBOX[2]
              and BBOX[1] <= (lk['bbox'][1] + lk['bbox'][3]) / 2 <= BBOX[3]]
    L.append('範囲と境界箱が重なる湖: %d 個（うち境界箱の中心が範囲内: %d 個）' % (len(litems), len(inside)))
    L.append('名前のある湖: %d 個' % sum(1 for lk in litems if lk['name']))
    L.append('面積の大きい順 上位 15（面積は km2、Lake_area）')
    for k, lk in enumerate(sorted(litems, key=lambda lk: -(lk['area'] or 0))[:15], 1):
        b = lk['bbox']
        L.append('  %2d. %-30s %9.2f km2  国=%s  Hylak_id=%s  箱=(%.2f,%.2f)-(%.2f,%.2f)' % (
            k, lake_name(lk), lk['area'] or 0, lk['country'], lk['hylak'], b[0], b[1], b[2], b[3]))
    L.append('')
    L.append('主な湖が入っているか（名前に語を含む湖 / 中心の近く ±0.15 度で最大の湖）')
    for disp, words, lo, la in MAJOR_LAKES:
        hit = [lk for lk in litems if any(w in (lk['name'] or '').lower() for w in words)]
        near = [lk for lk in litems if abs((lk['bbox'][0] + lk['bbox'][2]) / 2 - lo) < 0.15
                and abs((lk['bbox'][1] + lk['bbox'][3]) / 2 - la) < 0.15]
        best = max(near, key=lambda lk: lk['area'] or 0) if near else None
        L.append('  %s' % disp)
        L.append('    名前で一致: %s' % (', '.join('%s (%.1f km2)' % (lake_name(h), h['area'] or 0) for h in hit) or 'なし'))
        L.append('    近くの最大: %s' % ('%s (%.1f km2, Hylak_id=%s)' % (lake_name(best), best['area'] or 0, best['hylak'])
                                          if best else 'なし'))
    L.append('')
    L.append('== かかった時間 ==')
    for k, v in times.items():
        L.append('  %s: %.1f 秒' % (k, v))
    return L


# ---------------------------------------------------------------- 本体
def main():
    out = r'D:\CodexTemp\earth-vo\data\alps'
    use_cache = '--use-cache' in sys.argv
    if '--out' in sys.argv:
        out = sys.argv[sys.argv.index('--out') + 1]
    os.makedirs(out, exist_ok=True)
    cache = os.path.join(out, '_cache.pkl')
    t_all = time.time()
    times = {}
    if use_cache and os.path.exists(cache):
        with open(cache, 'rb') as f:
            dems, rivers, lakes, times = pickle.load(f)
        print('キャッシュを読んだ')
    else:
        jobs = [('lakes', None), ('rivers', None)]
        for lat in (45, 46, 47):
            for lon in range(6, 12):
                jobs.append(('dem', (lat, lon, (lat, lon) == (46, 9))))
        dems = []
        t0 = time.time()
        with mp.Pool(min(8, len(jobs))) as pool:
            for r in pool.imap_unordered(dispatch, jobs):
                if r.get('kind') == 'rivers':
                    rivers = r
                    times['川の読み取り'] = r['secs']
                elif r.get('kind') == 'lakes':
                    lakes = r
                    times['湖の読み取り'] = r['secs']
                else:
                    dems.append(r)
                print('完了 %.0f 秒: %s' % (time.time() - t0, r.get('kind') or 'N%d E%d' % (r['lat'], r['lon'])), flush=True)
        times['標高 18 枚の読み取り（並列、合計の経過）'] = time.time() - t0
        times['標高 1 枚あたりの平均'] = sum(d['secs'] for d in dems) / len(dems)
        with open(cache, 'wb') as f:
            pickle.dump((dems, rivers, lakes, times), f)

    # 全体図の標高を 1 枚に貼る
    OW, OH = 6 * OV_PPD, 3 * OV_PPD
    z = array('f', [0.0]) * (OW * OH)
    zoom_z = None
    for d in dems:
        ox0, oy0 = (d['lon'] - 6) * OV_PPD, (47 - d['lat']) * OV_PPD
        for y in range(OV_PPD):
            z[(oy0 + y) * OW + ox0:(oy0 + y) * OW + ox0 + OV_PPD] = d['ov'][y * OV_PPD:(y + 1) * OV_PPD]
        if d['zoom'] is not None:
            zoom_z = d['zoom']
    t0 = time.time()
    rgb = hillshade_rgb(z, OW, OH, BBOX[3], OV_PPD, 1.5)
    overlay(rgb, OW, OH, BBOX, OV_PPD, lakes['items'], rivers['items'], 4, lambda o: max(1, o - 3))
    write_png(os.path.join(out, 'preview.png'), OW, OH, rgb)
    ZW = ZOOM_PPD
    rgb = hillshade_rgb(zoom_z, ZW, ZW, ZOOM_BOX[3], ZOOM_PPD, 1.0)
    overlay(rgb, ZW, ZW, ZOOM_BOX, ZOOM_PPD, lakes['items'], rivers['items'], 2,
            lambda o: 1 if o <= 3 else o - 2)
    write_png(os.path.join(out, 'preview-zoom.png'), ZW, ZW, rgb)
    times['画像 2 枚の作成'] = time.time() - t0
    times['全体（この実行）'] = time.time() - t_all
    with open(os.path.join(out, 'inspect.txt'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(build_report(dems, rivers, lakes, times)) + '\n')
    print('できた:', out)


if __name__ == '__main__':
    main()
