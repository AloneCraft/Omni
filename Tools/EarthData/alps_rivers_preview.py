"""川の寄せ込みの確認画像を作る。細かい標高の一部（北緯 46.3〜46.6・東経 9.6〜9.9）の陰影図に、
寄せる前（赤・細い線、HydroRIVERS の元の頂点）と寄せた後（青、焼いた AlpsRivers.bytes）の川（次数 2 以上）を重ねる。

川のデータは同梱していない。先に alps_bake.py --with-rivers で作る。
使い方: C:/Python314/python.exe -I alps_rivers_preview.py [--out 画像の出力先]
"""
import os
import sys
from array import array

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # -I では隣のファイルが見えないため
import alps_bake as ab  # noqa: E402
import alps_inspect as ai  # noqa: E402
import alps_verify as av  # noqa: E402
import shapefile_reader as sr  # noqa: E402

BOX = (9.6, 46.3, 9.9, 46.6)  # 経度最小, 緯度最小, 経度最大, 緯度最大
PPD = 4000  # 1 度あたりの画素数 -> 1200 x 1200


def main():
    out = r'D:\CodexTemp\earth-vo\data\alps\rivers-snap.png'
    if '--out' in sys.argv:
        out = sys.argv[sys.argv.index('--out') + 1]
    fine = ab.read_grid(os.path.join(ab.OUT_DIR, 'AlpsDem30m.bytes'))
    W = H = round((BOX[2] - BOX[0]) * PPD)
    z = array('f', [0.0]) * (W * H)
    for y in range(H):
        lat = BOX[3] - (y + 0.5) / PPD
        for x in range(W):
            z[y * W + x] = ab.bilinear_height(fine, lat, BOX[0] + (x + 0.5) / PPD)
    rgb = ai.hillshade_rgb(z, W, H, BOX[3], PPD, 1.0)

    def lines(rv_pts, width, color):
        px = [((lo - BOX[0]) * PPD, (BOX[3] - la) * PPD) for la, lo in rv_pts]
        for (ax, ay), (bx, by) in zip(px, px[1:]):
            if max(ax, bx) < -5 or min(ax, bx) > W + 5 or max(ay, by) < -5 or min(ay, by) > H + 5:
                continue
            ai.draw_line(rgb, W, H, ax, ay, bx, by, width, color)

    zf = sr.open_zip(ab.RIVERS_ZIP)
    shp, dbf = sr.find_member(zf, '.shp'), sr.find_member(zf, '.dbf')
    recs = [(i, p) for i, _bb, p in sr.iter_shp(zf, shp, (BOX[0], BOX[1], BOX[2], BOX[3]))]
    rows, _ = sr.read_dbf_rows(zf, dbf, [i for i, _ in recs])
    n_before = 0
    for i, parts in recs:
        if int(rows[i]['ORD_STRA']) >= 2:
            n_before += 1
            for part in parts:
                lines([(la, lo) for lo, la in part], 1, (255, 0, 0))
    n_after = 0
    for s in av.read_rivers(os.path.join(ab.OUT_DIR, 'AlpsRivers.bytes')):
        if s['ord'] >= 2:
            pts = [(la / 1e7, lo / 1e7) for la, lo, _z in s['v']]
            if any(BOX[1] <= la <= BOX[3] and BOX[0] <= lo <= BOX[2] for la, lo in pts):
                n_after += 1
                lines(pts, 2, (0, 90, 255))
    ai.write_png(out, W, H, rgb)
    print('できた: %s（赤 %d 区間、青 %d 区間）' % (out, n_before, n_after))


if __name__ == '__main__':
    main()
