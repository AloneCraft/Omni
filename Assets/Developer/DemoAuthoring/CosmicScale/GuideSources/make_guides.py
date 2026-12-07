"""CosmicScale: 公式の天体画像から、星を除いた低解像度の「ガイド」(RGBA PNG) と、除いた星の一覧を作ります（開発用。配布物には含めない）。

使い方: python make_guides.py <入力画像> <出力PNG> [--size 1024] [--credit 文字列 --license 文字列 --url URL] [--stars CSV]
  --credit を渡すと、出力PNGの隣に <名前>Credit.txt（1行目 = 出典の表示、2行目 = ライセンス、3行目 = URL）も書きます。
  --stars を渡すと、ガイドから除いた星の一覧（CSV、下の「星の一覧」）を書きます。

出力チャンネル（値は平方根で符号化。使う側で2乗して戻す）:
  RGB = 星を除いた線形の色（星雲の光。3チャンネルに共通の係数で正規化して色の比率を保つ）、A = 塵（周囲より暗い小さな構造）。
手順:
  1. sRGB を線形へ。
  2. 星の候補（detect_candidates）: 半径 3・10・24 の八角形の窓のトップハット（オープニングとの差）で、小さく明るい物を広めに拾う。
     星雲の結節や繊維のかけらも入る。
  3. 星の判定（classify_stars）: 候補の光（元の画像 − 候補を埋めた画像）を明るさの山ごとの集水域に分け、山ごとに点光源かを判定する。
     点光源 = 山の頂上から半径 3 と 4.5 画素の輪の上で、向かい合う 2 点の暗い方の最大値が、頂上より十分低い（どの向きにも光が続かない。
     星雲の繊維の上の結節は、繊維の向きの 2 点がともに明るいので外れる）。白く飛んだ明るい星は、飛んだ画素の塊が丸く詰まっていて、
     半径 7・10 画素の輪の大部分が頂上より十分低いもの（回折の筋は細いので、輪の上位 25% は見ない）。
     芯が窓より大きく候補に入らない明るい星（bright_cores）は、白く飛んだ画素の丸い塊から直接見つけ、芯のまわりの円と、
     その外の回折の筋・光芒の候補を同じ星にまとめる。
  4. 星だけを、周囲の星でない画素の正規化畳み込みで埋める（fill_stars）。星と判定しなかった候補の光は星雲の光として残す
     （以前は候補をすべて消したので、かに星雲の繊維の結節まで消えてぼけた）。星を多く消した所は、埋めた跡が見えないよう 256² 相当までぼかす。
  5. 空の明るさ（暗い側 3% の値）を引く。6. 面積の比で縮小（既定 1024×1024）。
  7. 塵 = ぼかした明るさに対する局所的な暗さ（星雲が明るい所だけ）。
星の一覧: 星と判定した山ごとに 1 行（明るい順）。
  列: x, y = 元画像の画素の座標（光の重心、左上が原点）、px, py = ガイドの面の座標（-1..1、上が +1）、
  r, g, b = 光の総量（ガイドの RGB と同じ単位 × ガイドの面の面積。面全体 = 4）、peak = 山の高さ（線形）、pixels = 画素数、
  saturated = 芯が白く飛んでいる（1。光の総量は実際より小さい）。
"""
import sys, argparse
import numpy as np
from PIL import Image
from numpy.lib.stride_tricks import sliding_window_view as windows


def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def square_filt(img, r, op):
    """正方形の窓 (2r+1) の最小・最大フィルター（分離可能）。"""
    if r <= 0:
        return img
    pad = np.pad(img, ((r, r), (0, 0)), mode='edge')
    out = op(windows(pad, 2 * r + 1, axis=0), axis=-1)
    pad = np.pad(out, ((0, 0), (r, r)), mode='edge')
    return op(windows(pad, 2 * r + 1, axis=1), axis=-1)


def diagonal_filt(img, h, sign, op):
    """斜めの線分（(t, sign·t)、|t| ≤ h）の窓の最小・最大フィルター。"""
    if h <= 0:
        return img
    pairwise = np.minimum if op is np.min else np.maximum
    pad = np.pad(img, h, mode='edge')
    rows, cols = img.shape
    out = None
    for t in range(-h, h + 1):
        s = pad[h + t:h + t + rows, h + sign * t:h + sign * t + cols]
        out = s.copy() if out is None else pairwise(out, s)
    return out


def filt(img, r, op):
    """半径 r の円に近い八角形の窓の最小・最大フィルター（正方形の窓と、2 方向の斜めの線分の窓を順にかける）。
    正方形の窓だけでは、1024² のガイドを拡大したときにオープニングの跡が四角いブロックとして見えたため（256² では隠れていた）。"""
    a, h = int(round(r * 0.42)), int(round(r * 0.29))
    return diagonal_filt(diagonal_filt(square_filt(img, a, op), h, 1, op), h, -1, op)


def opening(img, r):
    return np.stack([filt(filt(img[..., c], r, np.min), r, np.max) for c in range(img.shape[2])], axis=-1)


def dilate_mask(mask, r):
    return filt(mask.astype(np.float32), r, np.max) > 0.5


def gaussian(img, sigma):
    radius = int(3 * sigma)
    x = np.arange(-radius, radius + 1)
    k = np.exp(-x * x / (2 * sigma * sigma)); k /= k.sum()
    pad = np.pad(img, ((radius, radius), (0, 0)), mode='reflect')
    tmp = np.apply_along_axis(lambda v: np.convolve(v, k, mode='valid'), 0, pad)
    pad = np.pad(tmp, ((0, 0), (radius, radius)), mode='reflect')
    return np.apply_along_axis(lambda v: np.convolve(v, k, mode='valid'), 1, pad)


def luminance(c):
    return c[..., 0] * 0.2126 + c[..., 1] * 0.7152 + c[..., 2] * 0.0722


def bilinear(img, y, x):
    rows, cols = img.shape
    x = np.clip(x, 0, cols - 1.001); y = np.clip(y, 0, rows - 1.001)
    x0 = np.floor(x).astype(int); y0 = np.floor(y).astype(int)
    fx = x - x0; fy = y - y0
    return (img[y0, x0] * (1 - fx) * (1 - fy) + img[y0, x0 + 1] * fx * (1 - fy)
            + img[y0 + 1, x0] * (1 - fx) * fy + img[y0 + 1, x0 + 1] * fx * fy)


def detect_candidates(img):
    """星の候補の画素の印と、半径 3 のオープニング（埋めきれない画素の代わり）を返します。"""
    # 小さい窓と大きい窓のトップハット（オープニングとの差）。
    lum = luminance(img)
    opened = opening(img, 3)
    top_small = lum - luminance(opened)
    top_large = lum - luminance(opening(img, 10))
    # 明るい星の大きな光芒（赤外の画像で目立つ）は、さらに大きい窓で取り、広めに埋めます。
    top_huge = lum - luminance(opening(img, 24))
    # しきい値は周囲の明るさに比例させます（明るい星雲の中の模様そのものを星と見なさない）。
    local = gaussian(luminance(opened), 6.0)
    huge = dilate_mask(top_huge > np.maximum(0.12, 1.5 * gaussian(luminance(opened), 20.0)), 6)
    mask = dilate_mask((top_small > np.maximum(0.012, 0.35 * local)) | (top_large > np.maximum(0.05, 0.8 * local)), 2) | huge
    return mask, opened


def fill_stars(img, mask, opened):
    """印の画素を、周囲の印の無い画素の正規化畳み込み（重み付きぼかし）で埋めます（オープニングそのものを使うと四角い塊が残るため）。"""
    marked = mask.copy()
    clean = img.copy()
    for sigma in (3.0, 8.0, 20.0, 40.0):
        weight = (~mask).astype(np.float32)
        fill_w = gaussian(weight, sigma)
        fill = np.stack([gaussian(img[..., c] * weight, sigma) for c in range(3)], axis=-1) / np.maximum(fill_w, 1e-4)[..., None]
        known = fill_w > 0.15
        clean = np.where((mask & known)[..., None], fill, clean)
        mask = mask & ~known
    clean = np.where(mask[..., None], np.minimum(clean, opened), clean)
    # 星を多く消した所（星が密集する所）は、埋めた跡（オープニングの平らな塊、ぼかしのしみ）が 1024² のガイドでは見えるので、
    # 以前の 256² のガイドと同じ細かさ（1 画素 = 元の 5 画素）までぼかした値を使います。星の無い所は細かさをそのまま残します。
    density = gaussian(marked.astype(np.float32), 6.0)
    blend = np.clip((density - 0.1) / 0.4, 0, 1)[..., None]
    coarse = np.stack([gaussian(clean[..., c], 2.5) for c in range(3)], axis=-1)
    return clean * (1 - blend) + coarse * blend


def components(mask):
    """8 近傍でつながった画素の塊ごとに、塊の中の一番小さい画素の番号を返します（印の無い画素は −1）。"""
    rows, cols = mask.shape
    big = rows * cols
    label = np.where(mask, np.arange(big).reshape(rows, cols), big)
    while True:
        pad = np.pad(label, 1, constant_values=big)
        low = label.copy()
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                low = np.minimum(low, pad[1 + dy:1 + dy + rows, 1 + dx:1 + dx + cols])
        low = np.where(mask, low, big)
        flat = np.append(low.reshape(-1), big)
        low = flat[low]
        if np.array_equal(low, label):
            break
        label = low
    return np.where(mask, label, -1)


def bright_cores(img, lum):
    """白く飛んだ明るい星の芯（白く飛んだ画素の丸く詰まった塊で、周りが十分暗いもの）の中心と半径の一覧。
    明るい星雲の上の大きな星は、芯が窓より大きいのでトップハットの候補に入らない（以前のガイドでは、ぼけた塊として残っていた）。"""
    rows, cols = lum.shape
    white = img.max(axis=-1) >= 0.99
    label = components(white)
    sel = label >= 0
    labels, inverse = np.unique(label[sel], return_inverse=True)
    ys, xs = np.nonzero(sel)
    count = np.bincount(inverse).astype(float)
    mx = np.bincount(inverse, weights=xs) / count
    my = np.bincount(inverse, weights=ys) / count
    dx = xs - mx[inverse]; dy = ys - my[inverse]
    sxx = np.bincount(inverse, weights=dx * dx) / count + 1 / 12
    syy = np.bincount(inverse, weights=dy * dy) / count + 1 / 12
    sxy = np.bincount(inverse, weights=dx * dy) / count
    det = np.maximum(sxx * syy - sxy * sxy, 1e-12)
    half = (sxx + syy) / 2
    disc = np.sqrt(np.maximum(half * half - det, 0))
    roundness = np.sqrt(np.maximum(half - disc, 0) / np.maximum(half + disc, 1e-12))
    fill = count / np.maximum(4 * np.pi * np.sqrt(det), 1)
    radius = np.sqrt(count / np.pi)
    cores = []
    for i in np.nonzero((count >= 4) & (count <= 5000) & (fill >= 0.6) & (roundness >= 0.55))[0]:
        r = 2.5 * radius[i] + 3.0
        t = np.arange(48) * 2 * np.pi / 48
        ring = bilinear(lum, my[i] + r * np.sin(t), mx[i] + r * np.cos(t))
        top = bilinear(lum, np.array([my[i]]), np.array([mx[i]]))[0]
        if (top - np.percentile(ring, 75)) / max(top - ring.min(), 1e-6) >= 0.3:
            cores.append((mx[i], my[i], radius[i]))
    return cores


def basins(residual, mask):
    """候補の光を、各画素から 3×3 の近傍の一番高い画素へ登った先の山（集水域）に分けます。山の頂上の画素の番号を返します。
    白く飛んだ芯の平らな所は、ぼかした値をわずかに足して山を 1 つにします。"""
    rows, cols = mask.shape
    height = gaussian(luminance(residual), 1.0)
    key = height + 1e-3 * gaussian(height, 3.0)
    index = np.arange(rows * cols).reshape(rows, cols)
    pad = np.pad(key, 1, constant_values=-1.0)
    best = key.copy()
    pointer = index.copy()
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            if dy == 0 and dx == 0:
                continue
            neighbour = pad[1 + dy:1 + dy + rows, 1 + dx:1 + dx + cols]
            better = neighbour > best
            best = np.where(better, neighbour, best)
            pointer = np.where(better, index + dy * cols + dx, pointer)
    pointer = pointer.reshape(-1)
    for _ in range(16):
        pointer = pointer[pointer]
    return pointer.reshape(rows, cols), height


def classify_stars(img, candidates, opened, min_peak=0.004, min_flux=0.02):
    """候補の山ごとに点光源かを判定し、星の画素の印と、画素ごとの山の番号（星でなければ −1）を返します。"""
    rows, cols = candidates.shape
    clean = fill_stars(img, candidates, opened)
    residual = np.where(candidates[..., None], np.clip(img - clean, 0, None), 0.0)
    root, height = basins(residual, candidates)
    sel = candidates.reshape(-1)
    roots = root.reshape(-1)[sel]
    labels, inverse = np.unique(roots, return_inverse=True)
    peak = height.reshape(-1)[labels]
    flux = np.bincount(inverse, weights=luminance(residual).reshape(-1)[sel])
    # 判定は元の画像の明るさ（わずかにぼかす）で、山の頂上の近くの一番明るい画素から見ます。
    lum = gaussian(luminance(img), 0.6)
    ys, xs = np.divmod(labels, cols)
    for _ in range(3):
        best = lum[ys, xs]; by, bx = ys.copy(), xs.copy()
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                yy = np.clip(ys + dy, 0, rows - 1); xx = np.clip(xs + dx, 0, cols - 1)
                v = lum[yy, xx]; b = v > best
                best = np.where(b, v, best); by = np.where(b, yy, by); bx = np.where(b, xx, bx)
        ys, xs = by, bx
    top = lum[ys, xs]

    def ring(r, n):
        t = np.arange(n) * 2 * np.pi / n
        return bilinear(lum, ys[:, None] + r * np.sin(t)[None, :], xs[:, None] + r * np.cos(t)[None, :])

    def isolated(r, n=24):
        values = ring(r, n)
        opposite = np.minimum(values[:, :n // 2], values[:, n // 2:]).max(axis=1)
        low = values.min(axis=1)
        return (top - opposite) / np.maximum(top - low, 1e-6), top - low

    def mostly_below(r, n=48):
        values = ring(r, n)
        return (top - np.percentile(values, 75, axis=1)) / np.maximum(top - values.min(axis=1), 1e-6)

    iso3, amp3 = isolated(3.0)
    iso45, _ = isolated(4.5)
    point = (iso3 >= 0.75) & (iso45 >= 0.7) & (amp3 >= 0.03)
    # 白く飛んだ画素の塊の形（明るい星は丸く詰まった円盤、明るい繊維は細長いかまばら）。
    white = (img.max(axis=-1) >= 0.99).reshape(-1)[sel]
    w = white.astype(float)
    py, px = np.divmod(np.arange(rows * cols)[sel], cols)
    count = np.bincount(inverse, weights=w)
    mx = np.bincount(inverse, weights=w * px) / np.maximum(count, 1)
    my = np.bincount(inverse, weights=w * py) / np.maximum(count, 1)
    dx = px - mx[inverse]; dy = py - my[inverse]
    sxx = np.bincount(inverse, weights=w * dx * dx) / np.maximum(count, 1) + 1 / 12
    syy = np.bincount(inverse, weights=w * dy * dy) / np.maximum(count, 1) + 1 / 12
    sxy = np.bincount(inverse, weights=w * dx * dy) / np.maximum(count, 1)
    det = np.maximum(sxx * syy - sxy * sxy, 1e-12)
    half = (sxx + syy) / 2
    disc = np.sqrt(np.maximum(half * half - det, 0))
    roundness = np.sqrt(np.maximum(half - disc, 0) / np.maximum(half + disc, 1e-12))
    fill = count / np.maximum(4 * np.pi * np.sqrt(det), 1)
    bright = (count >= 3) & (fill >= 0.75) & (roundness >= 0.6) & ((mostly_below(7.0) >= 0.5) | (mostly_below(10.0) >= 0.5))
    star = (peak >= min_peak) & (flux >= min_flux) & (point | bright)
    pixel_star = np.full(rows * cols, -1, np.int64)
    pixel_star[np.nonzero(sel)[0]] = np.where(star[inverse], labels[inverse], -1)
    pixel_star = pixel_star.reshape(rows, cols)
    # 白く飛んだ明るい星: 芯の半径の 3 倍（+4 画素）の円は全部、10 倍までの候補（回折の筋と光芒）も同じ星にします。小さい芯から順に置き、
    # 重なったら大きい星が取ります。番号は画素の番号と重ならないよう rows × cols からにします。
    for k, (cx, cy, rc) in sorted(enumerate(bright_cores(img, lum)), key=lambda e: e[1][2]):
        disk = min(60.0, 3.0 * rc + 4.0)
        reach = min(120.0, 10.0 * rc)
        y0, y1 = max(0, int(cy - reach)), min(rows, int(cy + reach) + 1)
        x0, x1 = max(0, int(cx - reach)), min(cols, int(cx + reach) + 1)
        yy, xx = np.mgrid[y0:y1, x0:x1]
        d = np.hypot(xx - cx, yy - cy)
        region = (d <= disk) | ((d <= reach) & candidates[y0:y1, x0:x1])
        pixel_star[y0:y1, x0:x1][region] = rows * cols + k
    return pixel_star >= 0, pixel_star


def find_stars(img, clean, star_mask, pixel_star, scale):
    """星の画素の光（元の画像 − 星を除いた画像）を山ごとに合計して、星の一覧にします。"""
    rows, cols = star_mask.shape
    residual = np.clip(img - clean, 0, None)
    sel = star_mask.reshape(-1)
    labels, inverse = np.unique(pixel_star.reshape(-1)[sel], return_inverse=True)
    weight = luminance(residual).reshape(-1)[sel]
    ys, xs = np.divmod(np.arange(rows * cols)[sel], cols)
    total = np.bincount(inverse, weights=weight)
    cx = np.bincount(inverse, weights=weight * xs) / np.maximum(total, 1e-12)
    cy = np.bincount(inverse, weights=weight * ys) / np.maximum(total, 1e-12)
    rgb = np.stack([np.bincount(inverse, weights=residual[..., c].reshape(-1)[sel]) for c in range(3)], axis=-1)
    pixels = np.bincount(inverse)
    peak = np.zeros(len(labels))
    np.maximum.at(peak, inverse, gaussian(luminance(residual), 1.0).reshape(-1)[sel])
    saturated = np.zeros(len(labels), bool)
    np.logical_or.at(saturated, inverse, img.max(axis=-1).reshape(-1)[sel] >= 0.99)
    area = 4.0 / (rows * cols)
    stars = []
    for i in range(len(labels)):
        stars.append({
            'x': cx[i], 'y': cy[i],
            'px': (cx[i] + 0.5) / cols * 2.0 - 1.0, 'py': 1.0 - (cy[i] + 0.5) / rows * 2.0,
            'r': rgb[i, 0] / scale * area, 'g': rgb[i, 1] / scale * area, 'b': rgb[i, 2] / scale * area,
            'peak': peak[i], 'pixels': int(pixels[i]), 'saturated': int(saturated[i]),
        })
    stars.sort(key=lambda s: -(s['r'] + s['g'] + s['b']))
    return stars


def write_stars(path, stars):
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('x,y,px,py,r,g,b,peak,pixels,saturated\n')
        for s in stars:
            f.write('%.2f,%.2f,%.6f,%.6f,%.6e,%.6e,%.6e,%.5f,%d,%d\n' % (
                s['x'], s['y'], s['px'], s['py'], s['r'], s['g'], s['b'], s['peak'], s['pixels'], s['saturated']))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('src'); ap.add_argument('dst')
    ap.add_argument('--size', type=int, default=1024)
    ap.add_argument('--credit', default='')
    ap.add_argument('--license', default='CC BY 4.0')
    ap.add_argument('--url', default='')
    ap.add_argument('--dust', type=float, default=1.0)
    ap.add_argument('--floor', type=float, default=3.0, help='空の明るさとして引く分位点（%%）。背景の広がった画像は大きく')
    ap.add_argument('--stars', default='')
    ap.add_argument('--debug', default='')
    a = ap.parse_args()
    img = srgb_to_linear(np.asarray(Image.open(a.src).convert('RGB'), dtype=np.float32) / 255.0)
    candidates, opened = detect_candidates(img)
    star_mask, pixel_star = classify_stars(img, candidates, opened)
    clean = fill_stars(img, star_mask, opened)
    unshifted = clean
    floor = np.percentile(clean.reshape(-1, 3), a.floor, axis=0)
    clean = np.clip(clean - floor, 0, None)
    n = a.size
    def shrink(x):
        # 面積の比で縮小します（整数倍のブロック平均だと、1280 → 1024 では左上を切り出すだけになったため）。
        planes = x[..., None] if x.ndim == 2 else x
        out = np.stack([np.asarray(Image.fromarray(planes[..., c].astype(np.float32), 'F').resize((n, n), Image.BOX)) for c in range(planes.shape[2])], axis=-1)
        return out[..., 0] if x.ndim == 2 else out
    c = shrink(clean)
    lum = luminance(c)
    smooth = gaussian(lum, n / 40.0)
    # 塵: 星雲が明るい所の局所的な暗さだけ（暗い空のノイズを塵にしない）。
    nebula = np.clip((smooth / max(np.percentile(smooth, 99), 1e-6) - 0.08) / 0.25, 0, 1)
    dust = np.clip((smooth - gaussian(lum, 0.8)) / (smooth + 1e-6), 0, 1) * nebula
    # 強さは画像ごと（暗黒帯のある散光星雲は 1、繊維の隙間を塵と見誤りやすい惑星状星雲・超新星残骸は 0 前後）。
    dust = np.clip((dust - 0.08) * 3.0 * a.dust, 0, 1)
    # RGB は共通の係数で正規化します（色の比率を保つ）。
    scale = max(np.percentile(c.max(axis=-1), 99.5), 1e-6)
    color = np.clip(c / scale, 0, 1)
    out = np.concatenate([np.sqrt(color), np.sqrt(dust)[..., None]], axis=-1)
    Image.fromarray((out * 255 + 0.5).astype(np.uint8), 'RGBA').save(a.dst)
    if a.stars:
        stars = find_stars(img, unshifted, star_mask, pixel_star, scale)
        write_stars(a.stars, stars)
        print('stars', len(stars), a.stars)
    if a.debug:
        preview = clean / max(np.percentile(clean, 99.7), 1e-6)
        Image.fromarray((np.clip(preview, 0, 1) ** (1 / 2.2) * 255).astype(np.uint8)).save(a.debug)
    if a.credit:
        import os
        stem = os.path.splitext(a.dst)[0]
        with open(stem + 'Credit.txt', 'w', encoding='utf-8', newline='\n') as f:
            f.write('\n'.join([a.credit, a.license, a.url]) + '\n')
    print('ok', a.dst, out.shape, 'floor', floor)


if __name__ == '__main__':
    main()
