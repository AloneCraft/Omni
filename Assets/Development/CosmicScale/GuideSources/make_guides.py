"""CosmicScale: 公式の天体画像から、星を除いた低解像度の「ガイド」(RGBA PNG) を作ります（開発用。配布物には含めない）。

使い方: python make_guides.py <入力画像> <出力PNG> [--size 1024] [--credit 文字列 --license 文字列 --url URL]
  --credit を渡すと、出力PNGの隣に <名前>Credit.txt（1行目 = 出典の表示、2行目 = ライセンス、3行目 = URL）も書きます。

出力チャンネル（値は平方根で符号化。使う側で2乗して戻す）:
  RGB = 星を除いた線形の色（星雲の光。3チャンネルに共通の係数で正規化して色の比率を保つ）、A = 塵（周囲より暗い小さな構造）。
手順:
  1. sRGB を線形へ。2. 星の除去: 半径 4 のグレースケールのオープニング（小さな星と回折の筋）と、半径 12 のオープニングを
     明るい点の周りだけに使う（大きな星の光芒）。3. 空の明るさ（暗い側 3% の値）を引く。4. 面積の比で縮小（既定 1024×1024）。
  5. 塵 = ぼかした明るさに対する局所的な暗さ（星雲が明るい所だけ）。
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


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('src'); ap.add_argument('dst')
    ap.add_argument('--size', type=int, default=1024)
    ap.add_argument('--credit', default='')
    ap.add_argument('--license', default='CC BY 4.0')
    ap.add_argument('--url', default='')
    ap.add_argument('--dust', type=float, default=1.0)
    ap.add_argument('--floor', type=float, default=3.0, help='空の明るさとして引く分位点（%%）。背景の広がった画像は大きく')
    ap.add_argument('--debug', default='')
    a = ap.parse_args()
    img = srgb_to_linear(np.asarray(Image.open(a.src).convert('RGB'), dtype=np.float32) / 255.0)
    # 星の検出: 小さい窓と大きい窓のトップハット（オープニングとの差）。検出した画素は周囲の星でない画素の
    # 正規化畳み込み（重み付きぼかし）で埋めます（オープニングそのものを使うと四角い塊が残るため）。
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
    detected = mask.copy()
    clean = img.copy()
    for sigma in (3.0, 8.0, 20.0):
        weight = (~mask).astype(np.float32)
        fill_w = gaussian(weight, sigma)
        fill = np.stack([gaussian(img[..., c] * weight, sigma) for c in range(3)], axis=-1) / np.maximum(fill_w, 1e-4)[..., None]
        known = fill_w > 0.15
        clean = np.where((mask & known)[..., None], fill, clean)
        mask = mask & ~known
    clean = np.where(mask[..., None], np.minimum(clean, opened), clean)
    # 星を多く消した所（結節や星が密集する所）は、埋めた跡（オープニングの平らな塊、ぼかしのしみ）が 1024² のガイドでは見えるので、
    # 以前の 256² のガイドと同じ細かさ（1 画素 = 元の 5 画素）までぼかした値を使います。星の無い所は細かさをそのまま残します。
    density = gaussian(detected.astype(np.float32), 6.0)
    blend = np.clip((density - 0.1) / 0.4, 0, 1)[..., None]
    coarse = np.stack([gaussian(clean[..., c], 2.5) for c in range(3)], axis=-1)
    clean = clean * (1 - blend) + coarse * blend
    stars = np.clip(lum - luminance(clean), 0, None)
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
