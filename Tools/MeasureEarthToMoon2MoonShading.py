"""EarthToMoon2 の月の写真(LROC カラー、LrocGlobal4k)に焼き込まれた地形の陰影の強さを、標高(LOLA 16ppd)の勾配への回帰で測る。

目的: 生成クレーターと実データの凹みを実時間で照らすとき、写真の陰影と二重にならないかを確かめる(設計書の「月面の足元」の節)。
方法: 写真の輝度の対数と標高の勾配(東・北)から、それぞれ約 45 km の箱フィルタを引いた高域を作り、
経度 30 度 x 緯度 10 度の区画ごとに「写真の高域 = a*東の勾配 + b*北の勾配」を最小二乗で当てはめる。
予測値の標準偏差が、写真に焼き込まれた陰影の強さ(輝度の割合)の目安になる。
入力: ExternalData/EarthToMoon/NASA/Prepared/lola-5760x2880-meters.raw(Tools/PrepareEarthToMoonData.py)、
      Assets/Omni/Demo/EarthToMoon/SurfaceTrial/Textures/LrocGlobal4k.png
出力: 標準出力(到着地点 0N/0E の周りと、陰影の強い区画)。ダウンロードはしない。
2026-09-26 の結果: 到着地点の周り(緯度 -10〜+10、経度 -30〜+30)は 0.13〜0.54%、2% 以上は 144 区画中 28 区画で、すべて緯度 40 度以上。
"""
import math
import sys
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
PHOTO = ROOT / "Assets/Omni/Demo/EarthToMoon/SurfaceTrial/Textures/LrocGlobal4k.png"
LOLA = ROOT / "ExternalData/EarthToMoon/NASA/Prepared/lola-5760x2880-meters.raw"
RADIUS = 1737400.0
BOX = 8  # 箱フィルタの半幅(画素)。4k の写真で約 45 km。


def box(a, k):
    """経度は周期、緯度は端をのばす箱フィルタです。"""
    p = np.pad(a, ((k, k), (0, 0)), mode="edge")
    p = np.concatenate([p[:, -k:], p, p[:, :k]], 1)
    s = np.pad(np.cumsum(np.cumsum(p, 0), 1), ((1, 0), (1, 0)))
    n = 2 * k + 1
    return (s[n:, n:] - s[:-n, n:] - s[n:, :-n] + s[:-n, :-n]) / (n * n)


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    photo = np.asarray(Image.open(PHOTO).convert("RGB"), dtype=np.float64) / 255
    linear = np.where(photo <= 0.04045, photo / 12.92, ((photo + 0.055) / 1.055) ** 2.4)
    luminance = linear @ np.array([0.2126, 0.7152, 0.0722])
    rows, columns = luminance.shape
    lola = np.fromfile(LOLA, dtype="<f4").reshape(2880, 5760).astype(np.float64)
    # 写真の画素中心の経緯度で標高を双線形に読みます。
    u = (np.arange(columns) + 0.5) / columns * 5760 - 0.5
    v = (np.arange(rows) + 0.5) / rows * 2880 - 0.5
    c0 = np.floor(u).astype(int)
    r0 = np.floor(v).astype(int)
    fu = u - c0
    fv = v - r0
    c1 = (c0 + 1) % 5760
    c0 = c0 % 5760
    r1 = np.clip(r0 + 1, 0, 2879)
    r0 = np.clip(r0, 0, 2879)
    top = lola[r0][:, c0] * (1 - fu) + lola[r0][:, c1] * fu
    bottom = lola[r1][:, c0] * (1 - fu) + lola[r1][:, c1] * fu
    height = top * (1 - fv[:, None]) + bottom * fv[:, None]
    latitude = (0.5 - (np.arange(rows) + 0.5) / rows) * math.pi
    longitude = ((np.arange(columns) + 0.5) / columns - 0.5) * 360
    east = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / (2 * RADIUS * np.cos(latitude)[:, None] * 2 * math.pi / columns)
    north = (np.roll(height, 1, 0) - np.roll(height, -1, 0)) / (2 * RADIUS * math.pi / rows)
    log_luminance = np.log(np.maximum(luminance, 1e-4))
    photo_high = log_luminance - box(log_luminance, BOX)
    east_high = east - box(east, BOX)
    north_high = north - box(north, BOX)
    tiles = []
    for lat0 in range(-60, 60, 10):
        in_lat = (np.degrees(latitude) >= lat0) & (np.degrees(latitude) < lat0 + 10)
        for lon0 in range(-180, 180, 30):
            in_lon = (longitude >= lon0) & (longitude < lon0 + 30)
            y = photo_high[in_lat][:, in_lon].ravel()
            x = np.stack([east_high[in_lat][:, in_lon].ravel(), north_high[in_lat][:, in_lon].ravel()], 1)
            coefficients, *_ = np.linalg.lstsq(x, y, rcond=None)
            predicted = x @ coefficients
            r2 = 1 - ((y - predicted) ** 2).sum() / ((y - y.mean()) ** 2).sum()
            tiles.append((lat0, lon0, r2, predicted.std(), y.std()))
    print("到着地点(0N/0E)の周り:")
    for t in tiles:
        if t[0] in (-10, 0) and t[1] in (-30, 0):
            print("  緯度%+3d 経度%+4d: 焼き込み陰影 %.2f%% (R2=%.3f、写真の高域 %.1f%%)" % (t[0], t[1], t[3] * 100, t[2], t[4] * 100))
    strong = sorted((t for t in tiles if t[3] >= 0.02), key=lambda t: -t[3])
    print("焼き込み陰影が 2%% 以上の区画: %d / %d" % (len(strong), len(tiles)))
    for t in strong[:8]:
        print("  緯度%+3d 経度%+4d: %.2f%% (R2=%.3f)" % (t[0], t[1], t[3] * 100, t[2]))


if __name__ == "__main__":
    main()
