# -*- coding: utf-8 -*-
"""
Asteria の都市キット（基礎メッシュ + 基準テクスチャ）を Blender で決定論的に作る。

  blender --background --factory-startup --python build_kit.py -- --out <dir> [--res 4096] [--preview <dir>]

出力（<dir>）:
  Textures/T_AsteriaTrim_{BaseColor,Normal,ORM,Emission}.png   トリムシート（8 帯 x 4096 px、1 m = 128 px、幅 32 m で水平に繰り返す）
  Models/<Type>_V<n>.fbx                                        建物の型 x 変種。LOD0〜2 を 1 本の FBX に入れる（Unity が LODGroup にする）
  kit.json                                                      寸法・LOD・UV 規約・各ファイルの SHA-256（時刻を含まない）
決定論: 乱数は固定 seed の random.Random / numpy の Generator、PNG は自前の書き出し（zlib 固定）、FBX は日時を固定して書き出す。
同じ Blender の版で 2 回実行すると全ファイルがバイト一致する（Invoke-BuildKit.ps1 -Verify が確かめる）。

座標は Blender の Z up・メートル。FBX は Unity の Y up（-Z forward）へ変換して書く。建物の原点は足元の中心。
寸法の契約（kit.json の型ごとの fit）: 建物は水平 0.75〜1.35 倍・垂直 0.6〜1.6 倍の拡縮までを想定する（窓の縦横比が崩れすぎない範囲）。
リング・スパイア・副塔は実物の 1/100 で作るので 50〜150 倍（一様）で使う。
"""
import sys, os, json, math, zlib, struct, hashlib, random, datetime

import bpy
import numpy as np

KIT_VERSION = 1
SEED = 20261018

# ----------------------------------------------------------------------------------------------
# 引数
# ----------------------------------------------------------------------------------------------
def parse_args():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    opt = {'out': None, 'res': 4096, 'preview': None, 'engine': 'cycles', 'samples': 32, 'threads': 0, 'only': None}
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == '--out': opt['out'] = argv[i + 1]; i += 2
        elif a == '--res': opt['res'] = int(argv[i + 1]); i += 2
        elif a == '--preview': opt['preview'] = argv[i + 1]; i += 2
        elif a == '--engine': opt['engine'] = argv[i + 1]; i += 2
        elif a == '--samples': opt['samples'] = int(argv[i + 1]); i += 2
        elif a == '--threads': opt['threads'] = int(argv[i + 1]); i += 2
        elif a == '--only': opt['only'] = argv[i + 1]; i += 2   # textures|models（開発用）
        else: raise SystemExit('unknown argument: ' + a)
    if not opt['out']: raise SystemExit('--out is required')
    return opt

def stable_seed(*parts):
    return zlib.crc32('|'.join(str(p) for p in parts).encode('utf-8')) ^ SEED

# ----------------------------------------------------------------------------------------------
# PNG（自前。決定論のため Blender の書き出しに頼らない）
# ----------------------------------------------------------------------------------------------
def write_png(path, arr):
    """arr: uint8 (H, W, 3)。フィルター 1（Sub）+ zlib level 6。"""
    h, w, c = arr.shape
    assert arr.dtype == np.uint8 and c == 3
    rows = arr.reshape(h, w * c).copy()
    sub = rows.copy()
    sub[:, c:] = rows[:, c:] - rows[:, :-c]            # uint8 の巻き戻りが Sub フィルターの定義
    raw = np.concatenate([np.ones((h, 1), np.uint8), sub], axis=1).tobytes()
    def chunk(tag, data):
        body = tag + data
        return struct.pack('>I', len(data)) + body + struct.pack('>I', zlib.crc32(body) & 0xffffffff)
    png = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 2, 0, 0, 0)) \
        + chunk(b'IDAT', zlib.compress(raw, 6)) + chunk(b'IEND', b'')
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'wb') as f: f.write(png)

# ----------------------------------------------------------------------------------------------
# トリムシート
# ----------------------------------------------------------------------------------------------
BANDS = ['curtain_a', 'curtain_b', 'panels', 'fins', 'plinth', 'circuit', 'greeble', 'trim']
B_CURTAIN_A, B_CURTAIN_B, B_PANELS, B_FINS, B_PLINTH, B_CIRCUIT, B_GREEBLE, B_TRIM = range(8)
SHEET_W_M = 32.0          # 帯の水平の繰り返し（m）
BAND_H_M = 4.0            # 帯の高さ（m）= 1 階
TRIM7 = {'plain': (0.02, 0.38), 'light': (0.42, 0.58), 'warn': (0.62, 0.98)}   # 帯 7 の v 区画（割合）

# 色は sRGB の値で持つ（PNG にそのまま書き、Unity は sRGB として読む）。
# 値は拡散の反射率そのもの（見えている明るさ）で、大きな面の金属度は小さく保つ。Unity の AsteriaStructure は環境の映り込みを持たず、
# 金属度で拡散を 0.35 倍まで弱めるだけ（Blender の Principled は金属度 1 で拡散が 0）なので、金属度が大きいと両者の明るさが食い違う。
C_CLAD = np.array([0.62, 0.65, 0.70], np.float32)         # 外装のパネル（塗装の金属・セラミック）
C_CLAD_LIGHT = np.array([0.76, 0.78, 0.81], np.float32)
C_FRAME = np.array([0.50, 0.53, 0.58], np.float32)        # 窓枠・方立
C_GLASS = np.array([0.42, 0.50, 0.60], np.float32)        # ガラス（青みの灰。映り込みの無い経路でも窓と読める明るさ）
C_RECESS = np.array([0.22, 0.24, 0.27], np.float32)       # 通気口・凹みの奥
C_EDGE = np.array([0.88, 0.88, 0.88], np.float32)         # 擦れた縁（素地の金属）
C_ROOF = np.array([0.38, 0.39, 0.42], np.float32)         # 屋根（回路の帯）
C_TRACE = np.array([0.62, 0.48, 0.32], np.float32)        # 回路の配線（銅）
C_WARN = np.array([0.90, 0.48, 0.12], np.float32)         # 警告の縞
C_ORANGE = np.array([1.00, 0.52, 0.14], np.float32)       # 灯り（発光）
C_WHITE = np.array([0.82, 0.90, 1.00], np.float32)

# 帯ごとの平均の明るさ（線形の輝度。Unity の見え方 = 反射率 × (1 − 0.65 × 金属度)）。finish がこの値へ較正する。
# 値は旧版（暗い金属のシート × AlbedoGain 140、2026-10-21 に都市の基本の壁の明るさへ較正済み）の Unity 上の見え方の実測で、外装の明るさを変えないための不変条件。
BAND_TARGET = [0.367, 0.315, 0.353, 0.399, 0.344, 0.118, 0.380, 0.487]


def to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((np.maximum(c, 0.04045) + 0.055) / 1.055) ** 2.4).astype(np.float32)


def to_srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(np.maximum(c, 0.0031308), 1 / 2.4) - 0.055).astype(np.float32)


class Sheet:
    def __init__(self, res):
        self.W = res
        self.BH = res // 8
        self.ppm = res / SHEET_W_M
        self.X = (np.arange(self.W, dtype=np.float32) + 0.5) / self.ppm
        self.Y = (self.BH - 1 - np.arange(self.BH, dtype=np.float32) + 0.5) / self.ppm   # 配列の 0 行目が帯の上端

    def _dx(self, cx, period):
        # period が None か非常に大きいときは巻かない（float32 の桁落ちで小さな形が潰れるため、巻く計算に通さない）。
        if period is None or period >= 1e8:
            return self.X - np.float32(cx)
        return ((self.X.astype(np.float64) - cx + period / 2) % period - period / 2).astype(np.float32)

    # 1D の被覆（0〜1）。x は周期 period で巻く。
    def cov_x(self, cx, hw, period=SHEET_W_M):
        return np.clip((hw - np.abs(self._dx(cx, period))) * self.ppm + 0.5, 0, 1)

    def cov_y(self, cy, hh):
        return np.clip((hh - np.abs(self.Y - cy)) * self.ppm + 0.5, 0, 1)

    def rect(self, cx, cy, hw, hh, period=SHEET_W_M):
        return np.outer(self.cov_y(cy, hh), self.cov_x(cx, hw, period)).astype(np.float32)

    def bevel(self, cx, cy, hw, hh, b, period=SHEET_W_M):
        """面取りの断面（0〜1）。矩形の縁から内側へ b m で 0 から 1 へ上がる（法線に面の幅を持たせる）。"""
        b = max(b, 1.0 / self.ppm)
        px = np.clip((hw - np.abs(self._dx(cx, period))) / b, 0, 1)
        py = np.clip((hh - np.abs(self.Y - cy)) / b, 0, 1)
        return np.minimum(py[:, None], px[None, :]).astype(np.float32)

    def groove_x(self, cx, hw, period=SHEET_W_M):
        """縦の V 字の目地（中心で 1）。"""
        g = np.clip(1 - np.abs(self._dx(cx, period)) / max(hw, 1.0 / self.ppm), 0, 1)
        return np.broadcast_to(g[None, :], (self.BH, self.W)).astype(np.float32)

    def groove_y(self, cy, hh):
        g = np.clip(1 - np.abs(self.Y - cy) / max(hh, 1.0 / self.ppm), 0, 1)
        return np.broadcast_to(g[:, None], (self.BH, self.W)).astype(np.float32)

    def window(self, cx, cy, rx, ry):
        """(cx, cy) の周り ±(rx, ry) m の局所の画素: 行・列（列は巻いた添字）と、中心からの dx・dy（m）。"""
        c0 = int(math.floor((cx - rx) * self.ppm)) - 1
        c1 = int(math.ceil((cx + rx) * self.ppm)) + 1
        cols = np.arange(c0, c1 + 1)
        dx = ((cols + 0.5) / self.ppm - cx).astype(np.float32)
        r0 = max(0, int(math.floor(self.BH - 0.5 - (cy + ry) * self.ppm)) - 1)
        r1 = min(self.BH - 1, int(math.ceil(self.BH - 0.5 - (cy - ry) * self.ppm)) + 1)
        rows = np.arange(r0, r1 + 1)
        return rows, cols % self.W, dx, (self.Y[rows] - cy).astype(np.float32)

    def dome(self, L, cx, cy, r, h, albedo=None, rough=None, metal=None):
        """半球の頭（鋲・ボルト）。高さは足し、色は円の被覆で塗る。"""
        rows, cols, dx, dy = self.window(cx, cy, r, r)
        d = np.sqrt(dy[:, None] ** 2 + dx[None, :] ** 2) / r
        prof = np.sqrt(np.clip(1 - d * d, 0, 1)).astype(np.float32)
        cover = np.clip((1 - d) * r * self.ppm + 0.5, 0, 1).astype(np.float32)
        ix = np.ix_(rows, cols)
        L['H'][ix] += h * prof
        if albedo is not None: L['A'][ix] += (np.asarray(albedo, np.float32) - L['A'][ix]) * cover[..., None]
        if rough is not None: L['R'][ix] += (rough - L['R'][ix]) * cover
        if metal is not None: L['M'][ix] += (metal - L['M'][ix]) * cover

    def new_layer(self, albedo, rough, metal):
        s = (self.BH, self.W)
        return {'A': np.broadcast_to(albedo, s + (3,)).astype(np.float32).copy(),
                'H': np.zeros(s, np.float32),
                'R': np.full(s, rough, np.float32),
                'M': np.full(s, metal, np.float32),
                'E': np.zeros(s + (3,), np.float32),
                'G': np.zeros(s, np.float32)}     # 汚れ（0〜1。finish が色を暗く・粗さを上げる）

    @staticmethod
    def paint(L, mask, albedo=None, rough=None, metal=None, height=None, emis=None):
        m = mask
        if albedo is not None: L['A'] += (np.asarray(albedo, np.float32) - L['A']) * m[..., None]
        if rough is not None: L['R'] += (rough - L['R']) * m
        if metal is not None: L['M'] += (metal - L['M']) * m
        if height is not None: L['H'] += (height - L['H']) * m
        if emis is not None: L['E'] += (np.asarray(emis, np.float32) - L['E']) * m[..., None]

    @staticmethod
    def cut(L, prof, depth, darken=0.0):
        """目地を刻む（高さを depth m 下げ、奥を暗くする）。"""
        L['H'] -= depth * prof
        if darken: L['A'] *= (1.0 - darken * prof)[..., None]

    def pnoise(self, rng, cell_x, cell_y=None):
        """滑らかな値の雑音（0〜1）。x は 32 m で巻く（帯を水平に繰り返しても継ぎ目が出ない）。cell は格子の間隔（m）。"""
        cell_y = cell_x if cell_y is None else cell_y
        nx = max(2, int(round(SHEET_W_M / cell_x)))
        ny = max(1, int(round(BAND_H_M / cell_y)))
        g = rng.random((ny + 1, nx)).astype(np.float32)
        fx = self.X.astype(np.float64) / SHEET_W_M * nx
        ix = np.floor(fx).astype(np.int64)
        tx = (fx - ix).astype(np.float32)
        tx = tx * tx * (3 - 2 * tx)
        a = g[:, ix % nx] * (1 - tx) + g[:, (ix + 1) % nx] * tx
        fy = np.clip(self.Y / BAND_H_M * ny, 0, ny - 1e-4)
        iy = np.floor(fy).astype(np.int64)
        ty = (fy - iy).astype(np.float32)
        ty = (ty * ty * (3 - 2 * ty))[:, None]
        return (a[iy] * (1 - ty) + a[iy + 1] * ty).astype(np.float32)

    def fbm(self, rng, cell, octaves=3):
        acc, amp, total = np.zeros((self.BH, self.W), np.float32), 1.0, 0.0
        for o in range(octaves):
            acc += amp * self.pnoise(rng, cell / (2 ** o))
            total += amp; amp *= 0.5
        return acc / total

    def streaks(self, rng, y_top, length, density=0.5, cell=0.12):
        """y_top（m）から下へ垂れる雨だれの汚れ（0〜1）。列ごとの強さは x を巻く雑音、下へ指数で薄れる。"""
        col = self.pnoise(rng, cell, 1e3)[0]
        col = np.clip((col - (1 - density)) / density, 0, 1) ** 1.5
        drop = self.Y - np.float32(y_top)
        fall = np.where(drop <= 0, np.exp(drop / length), 0).astype(np.float32)
        return np.outer(fall, col).astype(np.float32)

    def blur(self, a, r):
        # 箱ぼかし（x は巻く、y は端を伸ばす）。r は半径 px。
        if r < 1: return a
        k = 2 * r + 1
        ax = np.concatenate([a[:, -r:], a, a[:, :r]], axis=1)
        cs = np.cumsum(ax, axis=1, dtype=np.float64)
        cs = np.concatenate([np.zeros((a.shape[0], 1)), cs], axis=1)
        a = ((cs[:, k:] - cs[:, :-k]) / k).astype(np.float32)
        ay = np.concatenate([np.repeat(a[:1], r, 0), a, np.repeat(a[-1:], r, 0)], axis=0)
        cs = np.cumsum(ay, axis=0, dtype=np.float64)
        cs = np.concatenate([np.zeros((1, a.shape[1])), cs], axis=0)
        return ((cs[k:] - cs[:-k]) / k).astype(np.float32)

    def finish(self, L, rng, target):
        """塗りの仕上げ: 縁の擦れ・凹みと雨だれの汚れ・むら・塗装の肌を足し、帯の明るさを target へ較正し、高さから法線と AO を作る。"""
        H = L['H'] + 0.0006 * (self.pnoise(rng, 0.04) - 0.5)          # 塗装の肌（細かな起伏）
        curv = H - self.blur(H, max(1, int(round(0.025 * self.ppm))))  # 凸 > 0（縁）、凹 < 0（目地・隅）
        A, R, M = L['A'], L['R'], L['M']
        patch = np.clip((self.fbm(rng, 0.6) - 0.38) * 3.0, 0, 1)        # 擦れはまだらに出る
        edge = np.clip(curv * 90.0, 0, 1) * patch
        cavity = np.clip(-curv * 90.0, 0, 1)
        A += (C_EDGE - A) * (0.50 * edge)[..., None]
        R -= 0.18 * edge
        grime = np.clip(L['G'] + 0.45 * cavity, 0, 1) * (0.55 + 0.45 * self.fbm(rng, 0.3, 2))
        A *= (1.0 - 0.45 * grime)[..., None]
        R += 0.22 * grime
        macro = self.fbm(rng, 2.0) - 0.5                                 # 大きな尺度の色と粗さのむら
        A *= (1.0 + 0.12 * macro)[..., None]
        R += 0.12 * macro
        grain = self.pnoise(rng, 0.05) - 0.5
        A *= (1.0 + 0.05 * grain)[..., None]
        R = np.clip(R + 0.06 * grain, 0.04, 1)
        M = np.clip(M, 0, 1)
        # 帯の平均の明るさを target へ（2 回。上限で切れた分を 2 回目で埋める）
        lin = to_linear(np.clip(A, 0, 1))
        for _ in range(2):
            eff = (lin * (1.0 - 0.65 * M)[..., None]) @ np.array([0.2126, 0.7152, 0.0722], np.float32)
            lin = np.clip(lin * (target / max(float(eff.mean()), 1e-6)), 0, 1)
        albedo = to_srgb(lin)
        step = 1.0 / self.ppm
        hp = np.concatenate([H[:, 1:], H[:, :1]], axis=1)
        hm = np.concatenate([H[:, -1:], H[:, :-1]], axis=1)
        dhdx = (hp - hm) / (2 * step)
        dhdy = -np.gradient(H, axis=0) / step                           # 行は下向きなので上向きに直す（OpenGL の +Y = v の増える向き）
        n = np.stack([-dhdx, -dhdy, np.ones_like(H)], axis=-1)
        n /= np.linalg.norm(n, axis=-1, keepdims=True)
        normal = ((n * 0.5 + 0.5) * 255.0 + 0.5).astype(np.uint8)
        ao = np.clip(1.0 + (H - self.blur(H, max(2, int(0.06 * self.ppm)))) * 12.0, 0.45, 1.0)
        orm = np.stack([ao, R, M], axis=-1)
        u8 = lambda a: (np.clip(a, 0, 1) * 255.0 + 0.5).astype(np.uint8)
        return u8(albedo), normal, u8(orm), u8(L['E'])


def lit_color(rng):
    t = rng.random()
    if t < 0.70: return C_ORANGE * (0.55 + 0.45 * rng.random())
    return C_WHITE * (0.55 + 0.45 * rng.random())


def lit_albedo(e):
    """灯った窓の昼の色（ガラスに灯りの色が少し透ける）。"""
    return C_GLASS * 0.92 + e * 0.05


def paint_curtain_a(S, rng):
    """窓の壁 A: 2 m の柱間ごとに、枠の縁から奥まったガラス（十字の方立）、窓台、腰壁のパネル。"""
    L = S.new_layer(C_CLAD, 0.48, 0.10)
    P = 2.0
    S.cut(L, S.groove_x(1.0, 0.012, P), 0.008, 0.25)                  # 柱間の縦の目地
    S.cut(L, S.groove_y(0.03, 0.02), 0.008, 0.25)                     # 階の境の横の目地
    S.cut(L, S.groove_y(3.97, 0.02), 0.008, 0.25)
    S.paint(L, S.rect(0, 2.4, 0.93, 1.47, P), albedo=C_FRAME, rough=0.34, metal=0.2)
    S.paint(L, S.bevel(0, 2.4, 0.93, 1.47, 0.015, P), height=0.012)   # 枠の縁
    glass = S.rect(0, 2.4, 0.85, 1.4, P)
    S.paint(L, glass, albedo=C_GLASS, rough=0.06, metal=0.0)
    S.paint(L, S.bevel(0, 2.4, 0.85, 1.4, 0.025, P), height=-0.05)     # 枠の見込み（奥へ 6 cm）
    mull = np.maximum(S.rect(0, 2.4, 0.025, 1.4, P), S.rect(0, 2.4, 0.85, 0.025, P)) * glass
    S.paint(L, mull, albedo=C_FRAME, rough=0.34, metal=0.2)
    S.paint(L, np.maximum(S.bevel(0, 2.4, 0.03, 1.4, 0.012, P), S.bevel(0, 2.4, 0.85, 0.03, 0.012, P)) * glass, height=-0.02)
    S.paint(L, S.rect(0, 0.975, 0.95, 0.025, P), albedo=C_CLAD_LIGHT, rough=0.4)   # 窓台
    S.paint(L, S.bevel(0, 0.975, 0.95, 0.025, 0.012, P), height=0.03)
    S.cut(L, S.groove_y(0.5, 0.008), 0.004, 0.15)                     # 腰壁のパネルの割り
    L['G'] += 0.55 * S.streaks(rng, 0.95, 0.45) + 0.35 * S.streaks(rng, 3.97, 0.6, 0.4)
    for i in range(int(SHEET_W_M / P)):
        if rng.random() < 0.15:
            e = lit_color(rng)
            win = S.rect(i * P + P / 2, 2.4, 0.82, 1.37, 1e9)
            win *= 1.0 - np.maximum(S.rect(i * P + P / 2, 2.4, 0.03, 1.4, 1e9), S.rect(i * P + P / 2, 2.4, 0.9, 0.03, 1e9))
            S.paint(L, win, emis=e, albedo=lit_albedo(e))
    return L


def paint_curtain_b(S, rng):
    """窓の壁 B: 0.5 m ごとの細い窓（奥まったガラス）と、その間の面取りしたリブ、上下の帯。"""
    L = S.new_layer(C_FRAME, 0.42, 0.15)
    P = 0.5
    S.paint(L, S.rect(0.25, 2.0, 0.09, 1.76, P), albedo=C_CLAD_LIGHT * 0.95, rough=0.42)
    S.paint(L, S.bevel(0.25, 2.0, 0.09, 1.76, 0.02, P), height=0.03)    # 縦のリブ
    slit = S.rect(0, 2.0, 0.14, 1.7, P)
    S.paint(L, slit, albedo=C_GLASS, rough=0.06, metal=0.0)
    S.paint(L, S.bevel(0, 2.0, 0.14, 1.7, 0.02, P), height=-0.04)
    for cy in (0.12, 3.88):                                           # 上下の帯（面取り）
        S.paint(L, S.rect(0, cy, 1e9, 0.12), albedo=C_CLAD, rough=0.5, metal=0.1)
        S.paint(L, S.bevel(0, cy, 1e9, 0.12, 0.02, None), height=0.02)
    S.cut(L, S.groove_x(0.0, 0.01, 4.0) * (S.rect(0, 0.12, 1e9, 0.12) + S.rect(0, 3.88, 1e9, 0.12)), 0.006, 0.2)   # 帯の継ぎ目（4 m ごと）
    L['G'] += 0.45 * S.streaks(rng, 3.76, 0.9, 0.45) + 0.3 * S.streaks(rng, 0.24, 0.15)
    for i in range(int(SHEET_W_M / P)):
        if rng.random() < 0.10:
            e = lit_color(rng)
            S.paint(L, S.rect(i * P + P / 2, 2.0, 0.12, 1.66, 1e9), emis=e, albedo=lit_albedo(e))
    return L


def paint_panels(S, rng):
    """機械のパネル: 2 m 角の面取りしたパネル（色むら）、鋲、通気口のルーバー、点検口、表示灯。"""
    L = S.new_layer(C_CLAD * 0.85, 0.45, 0.12)
    P = 2.0
    for i in range(int(SHEET_W_M / P)):
        for j in range(2):
            cx, cy = i * P + P / 2, j * 2.0 + 1.0
            tone = 0.88 + 0.24 * rng.random()
            S.paint(L, S.rect(cx, cy, 0.97, 0.97, 1e9), albedo=C_CLAD * tone, rough=0.36 + 0.2 * rng.random())
            S.paint(L, S.bevel(cx, cy, 0.975, 0.975, 0.025, 1e9), height=0.015)
            t = rng.random()
            if t < 0.20:      # 通気口（凹みの中に斜めの羽根）
                box = S.rect(cx, cy, 0.62, 0.62, 1e9)
                S.paint(L, box, albedo=C_RECESS)
                S.paint(L, S.bevel(cx, cy, 0.62, 0.62, 0.015, 1e9), height=-0.02)
                for k in range(8):
                    y = cy - 0.53 + k * 0.15
                    slat = S.rect(cx, y, 0.6, 0.05, 1e9)
                    slope = np.clip((S.Y - (y - 0.05)) / 0.10, 0, 1)[:, None]
                    S.paint(L, slat, albedo=C_FRAME * 0.9)
                    L['H'] += (-0.02 + 0.03 * slope - L['H']) * slat
                L['G'] += 0.5 * box
            elif t < 0.30:    # 表示灯（小さな箱と灯り）
                e = lit_color(rng)
                S.paint(L, S.bevel(cx - 0.7, cy + 0.7, 0.09, 0.06, 0.01, 1e9), height=0.025)
                S.paint(L, S.rect(cx - 0.7, cy + 0.7, 0.05, 0.03, 1e9), emis=e, albedo=lit_albedo(e))
            elif t < 0.42:    # 点検口（溝の枠と取っ手）
                ring = S.rect(cx, cy, 0.47, 0.62, 1e9) - S.rect(cx, cy, 0.45, 0.60, 1e9)
                S.cut(L, ring, 0.006, 0.35)
                S.dome(L, cx + 0.36, cy, 0.03, 0.012, albedo=C_EDGE * 0.8, metal=0.4)
            for (dx, dy) in ((-0.88, -0.88), (0.88, -0.88), (-0.88, 0.88), (0.88, 0.88)):   # 鋲
                S.dome(L, cx + dx, cy + dy, 0.022, 0.012, albedo=C_EDGE * 0.85, metal=0.4)
    L['G'] += 0.4 * S.streaks(rng, 4.0, 1.2, 0.45) + 0.3 * S.streaks(rng, 2.0, 0.6, 0.35)
    return L


def paint_fins(S, rng):
    """縦のフィンの壁: 1 m ごとの面取りした厚いフィン（中央に継ぎ目）と、その間の細い窓。"""
    L = S.new_layer(C_CLAD * 0.9, 0.45, 0.10)
    P = 1.0
    fin = S.rect(0, 2.0, 0.40, 1.9, P)
    S.paint(L, fin, albedo=C_CLAD_LIGHT, rough=0.4, metal=0.15)
    S.paint(L, S.bevel(0, 2.0, 0.40, 1.9, 0.05, P), height=0.06)
    S.cut(L, S.groove_x(0.0, 0.008, P) * fin, 0.004, 0.2)
    S.cut(L, S.groove_y(1.0, 0.008) * fin + S.groove_y(3.0, 0.008) * fin, 0.004, 0.2)   # フィンの横の継ぎ目（2 m ごと）
    slit = S.rect(0.50, 2.0, 0.07, 1.85, P)
    S.paint(L, slit, albedo=C_GLASS, rough=0.06, metal=0.0)
    S.paint(L, S.bevel(0.50, 2.0, 0.07, 1.85, 0.015, P), height=-0.03)
    L['G'] += 0.45 * S.streaks(rng, 3.9, 1.6, 0.5)
    for i in range(int(SHEET_W_M / P)):
        if rng.random() < 0.25:
            e = lit_color(rng)
            S.paint(L, S.rect(i * P + 0.50, 2.0, 0.055, 1.82, 1e9), emis=e, albedo=lit_albedo(e))
    return L


def paint_plinth(S, rng):
    """地上階: 丸みのある水平のリブ、8 m ごとの奥まった扉（枠と中央の方立）、扉の上の灯り、上端の見切り。"""
    L = S.new_layer(C_CLAD * 0.8, 0.5, 0.15)
    for k in range(8):                                   # 水平のリブ（半円の断面）
        y = 0.25 + k * 0.5
        dy = np.clip((S.Y - y) / 0.07, -1, 1)
        L['H'] += (np.sqrt(1 - dy * dy) * 0.035)[:, None] * np.ones((1, S.W), np.float32)
        S.paint(L, S.rect(0, y, 1e9, 0.07), albedo=C_CLAD_LIGHT * 0.9)
    P = 8.0
    S.paint(L, S.rect(4.0, 1.55, 1.64, 1.58, P), albedo=C_FRAME, rough=0.35, metal=0.2)
    S.paint(L, S.bevel(4.0, 1.55, 1.64, 1.58, 0.02, P), height=0.02)       # 扉の枠
    door = S.rect(4.0, 1.5, 1.5, 1.5, P)
    S.paint(L, door, albedo=C_GLASS, rough=0.08, metal=0.0)
    S.paint(L, S.bevel(4.0, 1.5, 1.5, 1.5, 0.04, P), height=-0.08)
    S.paint(L, S.rect(4.0, 1.5, 0.03, 1.5, P) * door, albedo=C_FRAME)
    S.paint(L, S.bevel(4.0, 1.5, 0.035, 1.5, 0.012, P) * door, height=-0.05)
    S.paint(L, S.rect(4.0, 3.2, 1.65, 0.12, P), albedo=np.array([0.92, 0.80, 0.62], np.float32), emis=C_ORANGE * 0.9)
    S.paint(L, S.bevel(4.0, 3.2, 1.70, 0.15, 0.02, P), height=0.03)
    for i in range(int(SHEET_W_M / P)):                  # 扉のランプの明るさを少し変える
        S.paint(L, S.rect(i * P + 4.0, 3.2, 1.65, 0.12, 1e9), emis=C_ORANGE * (0.5 + 0.5 * rng.random()))
    S.paint(L, S.rect(0, 3.62, 1e9, 0.1), albedo=C_CLAD_LIGHT, rough=0.4)   # 上端の見切り
    S.paint(L, S.bevel(0, 3.62, 1e9, 0.1, 0.025, None), height=0.05)
    splash = np.exp(-S.Y / 0.35)[:, None] * (0.5 + 0.5 * S.fbm(rng, 0.25, 2))   # 足元の跳ね返りの汚れ
    L['G'] += 0.55 * splash + 0.4 * S.streaks(rng, 3.52, 0.8, 0.45)
    return L


def paint_circuit(S, rng):
    """屋根: 2 m 角の板（色むら・目地）に、銅の配線と端子（灯りの色の発光）、水の跡の汚れ。"""
    L = S.new_layer(C_ROOF, 0.6, 0.2)
    W, BH = S.W, S.BH
    for i in range(int(SHEET_W_M / 2.0)):
        for j in range(2):
            S.paint(L, S.rect(i * 2.0 + 1.0, j * 2.0 + 1.0, 0.99, 0.99, 1e9), albedo=C_ROOF * (0.92 + 0.16 * rng.random()))
    S.cut(L, S.groove_x(0.0, 0.015, 2.0) + S.groove_y(2.0, 0.015), 0.006, 0.35)   # 2 m 格子の目地
    trace = np.zeros((BH, W), np.float32)
    pad = np.zeros((BH, W), np.float32)
    tcol = np.zeros((BH, W, 3), np.float32)
    g = max(2, int(0.125 * S.ppm))
    hw = max(1, int(0.012 * S.ppm))
    for t in range(int(70 * S.W / 4096)):
        gx, gy = rng.integers(0, W // g), rng.integers(2, BH // g - 2)
        x, y = gx * g, gy * g
        col = (C_ORANGE if rng.random() < 0.88 else C_WHITE) * (0.30 + 0.45 * rng.random())
        horizontal = rng.random() < 0.5
        for s in range(int(rng.integers(3, 9))):
            ln = int(rng.integers(2, 14)) * g
            if horizontal:
                xs = np.arange(x, x + ln + 1) % W
                trace[max(0, y - hw):y + hw + 1, xs] = 1; tcol[max(0, y - hw):y + hw + 1, xs] = col
                x = (x + ln) % W
            else:
                y2 = int(np.clip(y + (ln if rng.random() < 0.5 else -ln), 2 * g, BH - 2 * g))
                lo, hi = min(y, y2), max(y, y2)
                xs = np.arange(x - hw, x + hw + 1) % W
                trace[lo:hi + 1, xs] = 1; tcol[lo:hi + 1, xs] = col
                y = y2
            horizontal = not horizontal
        p = 3 * hw
        xs = np.arange(x - p, x + p + 1) % W
        pad[max(0, y - p):y + p + 1, xs] = 1; tcol[max(0, y - p):y + p + 1, xs] = col
    S.paint(L, trace, albedo=C_TRACE, height=0.004, rough=0.32, metal=0.5)
    S.paint(L, pad, albedo=C_TRACE * 1.1, height=0.007, rough=0.3, metal=0.5)
    L['E'] = tcol * np.maximum(trace, pad)[..., None]
    L['G'] += 0.6 * np.clip((S.fbm(rng, 1.2) - 0.52) * 3.0, 0, 1)        # 水の跡
    return L


def paint_greeble(S, rng):
    """設備の壁: 継ぎ手のある配管（円の断面）と、面取りした設備の箱（ボルト・表示灯）。"""
    L = S.new_layer(C_CLAD * 0.78, 0.5, 0.12)
    for k in range(6):                                  # 配管
        y = 0.3 + k * 0.62
        r = 0.09 + 0.03 * rng.random()
        x0 = rng.random() * SHEET_W_M
        ln = 4.0 + 18.0 * rng.random()
        body = S.rect(x0 + ln / 2, y, ln / 2, r)
        dy = np.clip((S.Y - y) / r, -1, 1)
        prof = np.sqrt(1 - dy * dy)[:, None] * 0.07
        S.paint(L, body, albedo=C_FRAME * (0.9 + 0.25 * rng.random()), rough=0.30, metal=0.3, height=0.0)
        L['H'] += body * prof
        for c in range(int(ln / 2.5)):                  # 継ぎ手（帯状の厚み）
            xc = x0 + 1.0 + c * 2.5
            ring = S.rect(xc, y, 0.04, r * 1.15)
            S.paint(L, ring, albedo=C_EDGE * 0.8, metal=0.4)
            L['H'] += ring * (prof + 0.012)
    for k in range(70):                                 # 設備の箱
        cx, cy = rng.random() * SHEET_W_M, 0.3 + 3.4 * rng.random()
        hw, hh = 0.25 + 0.9 * rng.random(), 0.12 + 0.5 * rng.random()
        hgt = 0.04 + 0.08 * rng.random()
        S.paint(L, S.rect(cx, cy, hw, hh, 1e9), albedo=C_CLAD * (0.75 + 0.35 * rng.random()), rough=0.4)
        S.paint(L, S.bevel(cx, cy, hw, hh, 0.02, 1e9), height=hgt)
        S.paint(L, S.bevel(cx, cy, hw * 0.8, hh * 0.8, 0.015, 1e9), height=hgt + 0.03)
        if hw > 0.6 and hh > 0.3:
            for sx in (-1, 1):
                for sy in (-1, 1):
                    S.dome(L, cx + sx * (hw - 0.05), cy + sy * (hh - 0.05), 0.016, 0.008, albedo=C_EDGE * 0.8, metal=0.4)
        if rng.random() < 0.18:
            e = lit_color(rng)
            S.paint(L, S.rect(cx - hw * 0.6, cy + hh * 0.5, 0.04, 0.03, 1e9), emis=e, albedo=lit_albedo(e))
    L['G'] += 0.4 * S.streaks(rng, 3.9, 1.0, 0.5)
    return L


def paint_trim(S, rng):
    """縁の帯（帯 7）: 無地の区画（面取りの見切り）、灯りの帯（筐体と拡散板）、警告の縞。"""
    L = S.new_layer(C_CLAD * 0.9, 0.45, 0.12)
    a, b = TRIM7['plain']
    S.cut(L, S.groove_y(a * 4.0, 0.012) + S.groove_y(b * 4.0, 0.012), 0.005, 0.2)
    a, b = TRIM7['light']
    cy, hh = (a + b) * 2.0, (b - a) * 2.0
    S.paint(L, S.rect(0, cy, 1e9, hh), albedo=C_FRAME, rough=0.35, metal=0.2)
    S.paint(L, S.bevel(0, cy, 1e9, hh, 0.03, None), height=0.03)
    S.paint(L, S.rect(0, cy, 1e9, hh * 0.5), albedo=C_WHITE * 0.9, emis=C_WHITE * 0.95, rough=0.2, metal=0.0)
    a, b = TRIM7['warn']
    cy, hh = (a + b) * 2.0, (b - a) * 2.0
    stripes = np.clip(np.sin((S.X[None, :] + S.Y[:, None]) * (2 * math.pi / 0.5) * 1.0) * 6 + 0.5, 0, 1)   # 周期 0.5 m（32 の約数）
    zone = S.rect(0, cy, 1e9, hh)
    S.paint(L, zone, albedo=C_CLAD * 0.6, height=0.01)
    S.paint(L, S.bevel(0, cy, 1e9, hh, 0.02, None), height=0.012)
    S.paint(L, zone * stripes, albedo=C_WARN, rough=0.55, metal=0.0, emis=C_ORANGE * 0.12)
    L['G'] += 0.35 * S.streaks(rng, cy - hh, 0.3, 0.5)
    return L


PAINTERS = [paint_curtain_a, paint_curtain_b, paint_panels, paint_fins, paint_plinth, paint_circuit, paint_greeble, paint_trim]


def build_textures(out_dir, res):
    S = Sheet(res)
    maps = [[], [], [], []]
    for i, painter in enumerate(PAINTERS):
        rng = np.random.default_rng(stable_seed('sheet', i))
        L = painter(S, rng)
        for k, m in enumerate(S.finish(L, rng, BAND_TARGET[i])):
            maps[k].append(m)
    names = ['BaseColor', 'Normal', 'ORM', 'Emission']
    files = []
    for k, n in enumerate(names):
        path = os.path.join(out_dir, 'Textures', 'T_AsteriaTrim_%s.png' % n)
        write_png(path, np.concatenate(maps[k][::-1], axis=0))   # 帯 7 が最上段
        files.append(path)
    return files


# ----------------------------------------------------------------------------------------------
# メッシュ
# ----------------------------------------------------------------------------------------------
PAD = 6.0 / 512.0         # 帯の上下の余白（帯の高さに対する割合）


def band_v(band, frac0=0.0, frac1=1.0):
    """帯 band の v 区画（frac は帯の中の割合）。余白を除いた範囲へ写す。"""
    lo, hi = band / 8.0 + PAD / 8.0, (band + 1) / 8.0 - PAD / 8.0
    return lo + (hi - lo) * frac0, lo + (hi - lo) * frac1


class MB:
    """面だけを持つ簡単なメッシュ作り（頂点は面ごとに別。平面の硬い形だけを扱う）。"""
    def __init__(self):
        self.faces = []          # [(points[], uvs[])]

    def face(self, pts, uvs, outward):
        # 連続する同じ点（クリップで境界上の頂点が重なる）を除き、面積のない面は作らない（Unity が取り込みで落とし、三角形数が食い違うため）。
        keep = [i for i in range(len(pts)) if max(abs(pts[i][k] - pts[i - 1][k]) for k in range(3)) > 1e-6]
        if len(keep) < len(pts): pts, uvs = [pts[i] for i in keep], [uvs[i] for i in keep]
        if len(pts) < 3: return
        n = [0.0, 0.0, 0.0]
        for i in range(len(pts)):
            a, b = pts[i], pts[(i + 1) % len(pts)]
            n[0] += (a[1] - b[1]) * (a[2] + b[2]); n[1] += (a[2] - b[2]) * (a[0] + b[0]); n[2] += (a[0] - b[0]) * (a[1] + b[1])
        if n[0] * n[0] + n[1] * n[1] + n[2] * n[2] < 1e-12: return    # 面積が 0（一直線）
        if n[0] * outward[0] + n[1] * outward[1] + n[2] * outward[2] < 0:
            pts, uvs = pts[::-1], uvs[::-1]
        self.faces.append(([tuple(round(c, 6) for c in p) for p in pts], [tuple(round(c, 6) for c in u) for u in uvs]))

    def tri_count(self):
        return sum(len(p) - 2 for p, _ in self.faces)

    def vert_count(self):
        return sum(len(p) for p, _ in self.faces)


def poly_edges(poly):
    for i in range(len(poly)):
        yield poly[i], poly[(i + 1) % len(poly)]


def snap_offset(rng, snap=2.0):
    return snap * rng.randrange(int(SHEET_W_M / snap))


def wall(mb, a, b, z0, floors, band, rng, lod, band_top=None, top_floors=0):
    """辺 a→b（多角形は反時計回り。外向きは進行方向の右）の壁。1 階 = 1 枚の帯。LOD2 は面ごとに 1 枚（帯 3 の縦の線を伸ばす）。"""
    dx, dy = b[0] - a[0], b[1] - a[1]
    ln = math.hypot(dx, dy)
    if ln < 1e-6: return
    out = (dy / ln, -dx / ln, 0.0)
    if lod >= 2:
        v0, v1 = band_v(B_FINS)
        u0 = snap_offset(rng) / SHEET_W_M
        mb.face([(a[0], a[1], z0), (b[0], b[1], z0), (b[0], b[1], z0 + floors * BAND_H_M), (a[0], a[1], z0 + floors * BAND_H_M)],
                [(u0, v0), (u0 + ln / SHEET_W_M, v0), (u0 + ln / SHEET_W_M, v1), (u0, v1)], out)
        return
    for k in range(floors):
        bd = band_top if (band_top is not None and k >= floors - top_floors) else band
        v0, v1 = band_v(bd)
        u0 = snap_offset(rng) / SHEET_W_M
        za, zb = z0 + k * BAND_H_M, z0 + (k + 1) * BAND_H_M
        mb.face([(a[0], a[1], za), (b[0], b[1], za), (b[0], b[1], zb), (a[0], a[1], zb)],
                [(u0, v0), (u0 + ln / SHEET_W_M, v0), (u0 + ln / SHEET_W_M, v1), (u0, v1)], out)


def clip_poly_y(poly, y0, y1):
    def clip(pts, keep, inter):
        res = []
        for i in range(len(pts)):
            p, q = pts[i], pts[(i + 1) % len(pts)]
            kp, kq = keep(p), keep(q)
            if kp: res.append(p)
            if kp != kq: res.append(inter(p, q))
        return res
    at = lambda y: (lambda p, q: (p[0] + (q[0] - p[0]) * (y - p[1]) / (q[1] - p[1]), y))
    pts = clip(poly, lambda p: p[1] >= y0 - 1e-9, at(y0))
    if len(pts) < 3: return []
    pts = clip(pts, lambda p: p[1] <= y1 + 1e-9, at(y1))
    return pts if len(pts) >= 3 else []


def roof(mb, poly, z, band, rng, strip=BAND_H_M):
    """凸多角形の水平面（上向き）。奥行き方向に 4 m の帯へ分け、帯ごとに u をずらして敷く（トリムシートは v を繰り返せないため）。"""
    ys = [p[1] for p in poly]
    y0, y1 = min(ys), max(ys)
    n = max(1, int(math.ceil((y1 - y0) / strip - 1e-9)))
    for k in range(n):
        ya, yb = y0 + k * strip, min(y1, y0 + (k + 1) * strip)
        pts = clip_poly_y(poly, ya, yb)
        if not pts: continue
        v0, v1 = band_v(band)
        off = snap_offset(rng) / SHEET_W_M
        uvs = [(off + p[0] / SHEET_W_M, v0 + (p[1] - ya) / strip * (v1 - v0)) for p in pts]
        P3 = [(p[0], p[1], z) for p in pts]
        for i in range(1, len(P3) - 1):
            mb.face([P3[0], P3[i], P3[i + 1]], [uvs[0], uvs[i], uvs[i + 1]], (0, 0, 1))


def rect_poly(cx, cy, w, d):
    return [(cx - w / 2, cy - d / 2), (cx + w / 2, cy - d / 2), (cx + w / 2, cy + d / 2), (cx - w / 2, cy + d / 2)]


def prism(mb, poly, z0, floors, bands, rng, lod, top_band=B_PANELS, top_floors=0, roof_band=B_CIRCUIT, roofed=True):
    edges = list(poly_edges(poly))
    for i, (a, b) in enumerate(edges):
        bd = bands[i % len(bands)] if isinstance(bands, (list, tuple)) else bands
        wall(mb, a, b, z0, floors, bd, rng, lod, band_top=top_band if top_floors else None, top_floors=top_floors)
    if roofed: roof(mb, poly, z0 + floors * BAND_H_M, roof_band, rng)


def box(mb, cx, cy, z0, sx, sy, sz, band, vstart=0.0):
    """軸に沿う直方体（底は作らない）。壁面の v は高さの実寸（4 m = 帯 1 枚）で切り出す。"""
    hx, hy = sx / 2, sy / 2
    z1 = z0 + sz
    c = [(cx - hx, cy - hy), (cx + hx, cy - hy), (cx + hx, cy + hy), (cx - hx, cy + hy)]
    frac = min(1.0 - vstart, sz / BAND_H_M)
    v0, v1 = band_v(band, vstart, vstart + frac)
    for i in range(4):
        a, b = c[i], c[(i + 1) % 4]
        dx, dy = b[0] - a[0], b[1] - a[1]
        ln = math.hypot(dx, dy)
        out = (dy / ln, -dx / ln, 0.0)
        mb.face([(a[0], a[1], z0), (b[0], b[1], z0), (b[0], b[1], z1), (a[0], a[1], z1)],
                [(0.0, v0), (ln / SHEET_W_M, v0), (ln / SHEET_W_M, v1), (0.0, v1)], out)
    vt0, vt1 = band_v(band, 0.1, 0.9)
    mb.face([(p[0], p[1], z1) for p in c], [(0, vt0), (sx / SHEET_W_M, vt0), (sx / SHEET_W_M, vt1), (0, vt1)], (0, 0, 1))


def ledges(mb, w, d, cx, cy, z0, floors, lod):
    """各階の床の縁の出っ張り（LOD0 のみ）。帯 7 の無地の区画を使う。"""
    if lod > 0: return
    t, out = 0.18, 0.25
    p0, p1 = TRIM7['plain']
    for k in range(1, floors):
        z = z0 + k * BAND_H_M - t / 2
        box(mb, cx, cy - d / 2 - out / 2, z, w + 2 * out, out, t, B_TRIM, p0)
        box(mb, cx, cy + d / 2 + out / 2, z, w + 2 * out, out, t, B_TRIM, p0)
        box(mb, cx - w / 2 - out / 2, cy, z, out, d, t, B_TRIM, p0)
        box(mb, cx + w / 2 + out / 2, cy, z, out, d, t, B_TRIM, p0)


def fin_boxes(mb, poly_rect, z0, height, lod, rng):
    """壁から出る縦のフィン（LOD0 のみ。矩形の 4 辺、2 m ごと）。"""
    if lod > 0: return
    cx, cy, w, d = poly_rect
    pr, wd = 0.40, 0.30
    n = int(w // 2)
    for i in range(n):
        x = cx - w / 2 + (i + 0.5) * w / n
        box(mb, x, cy - d / 2 - pr / 2, z0, wd, pr, height, B_PANELS)
        box(mb, x, cy + d / 2 + pr / 2, z0, wd, pr, height, B_PANELS)
    n = int(d // 2)
    for i in range(n):
        y = cy - d / 2 + (i + 0.5) * d / n
        box(mb, cx - w / 2 - pr / 2, y, z0, pr, wd, height, B_PANELS)
        box(mb, cx + w / 2 + pr / 2, y, z0, pr, wd, height, B_PANELS)


def roof_equipment(mb, cx, cy, w, d, z, rng, lod, count=4, margin=3.0):
    if lod >= 2: return
    for i in range(count):
        hw = 0.8 + 1.4 * rng.random(); hd = 0.8 + 1.4 * rng.random(); h = 1.2 + 2.0 * rng.random()
        rx, ry = w / 2 - margin - hw, d / 2 - margin - hd
        if rx <= 0 or ry <= 0: continue
        x = cx + (rng.random() * 2 - 1) * rx
        y = cy + (rng.random() * 2 - 1) * ry
        box(mb, x, y, z, hw * 2, hd * 2, h, B_GREEBLE)


def mast(mb, cx, cy, z, rng, lod, height=14.0):
    box(mb, cx, cy, z, 0.5, 0.5, height, B_PANELS, 0.0) if lod < 2 else box(mb, cx, cy, z, 0.5, 0.5, height, B_FINS)


# ---- 型 ---------------------------------------------------------------------------------------
TOWER_PODIUM = (80.0, 80.0, 5)     # 基壇: 幅・奥行き（m）・階数
TOWER_SHAFT = (48.0, 48.0)
TOWER_FLOORS = 50                  # 基壇を含む総階数
SLAB_SIZE = (96.0, 36.0)
SLAB_FLOORS = 15


def chamfer_rect(cx, cy, w, d, c):
    return [(cx - w / 2 + c, cy - d / 2), (cx + w / 2 - c, cy - d / 2), (cx + w / 2, cy - d / 2 + c), (cx + w / 2, cy + d / 2 - c),
            (cx + w / 2 - c, cy + d / 2), (cx - w / 2 + c, cy + d / 2), (cx - w / 2, cy + d / 2 - c), (cx - w / 2, cy - d / 2 + c)]


def podium(mb, rng_w, rng_d, lod):
    pw, pd, pf = TOWER_PODIUM
    poly = rect_poly(0, 0, pw, pd)
    # 1 階: 基部の帯 4、2〜5 階: 窓の帯 0
    prism(mb, poly, 0.0, 1, B_PLINTH, rng_w, lod, roofed=False)
    prism(mb, poly, BAND_H_M, pf - 1, B_CURTAIN_A, rng_w, lod, roofed=True, roof_band=B_CIRCUIT)
    ledges(mb, pw, pd, 0, 0, 0.0, pf, lod)
    roof_equipment(mb, 0, 0, pw, pd, pf * BAND_H_M, rng_d, lod, 3, 14.0)


def build_tower(variant, lod):
    mb = MB()
    rw = random.Random(stable_seed('tower', variant, 'walls'))
    rd = random.Random(stable_seed('tower', variant, 'detail'))
    pf = TOWER_PODIUM[2]
    z = pf * BAND_H_M
    podium(mb, rw, rd, lod)
    sw, sd = TOWER_SHAFT
    total = TOWER_FLOORS - pf
    if variant == 0:       # 単純な塔: 窓の壁、最上部 2 階は機械階
        prism(mb, rect_poly(0, 0, sw, sd), z, total, B_CURTAIN_A, rw, lod, top_floors=2)
        ledges(mb, sw, sd, 0, 0, z, total, lod)
        roof_equipment(mb, 0, 0, sw, sd, z + total * BAND_H_M, rd, lod, 3)
        mast(mb, 0, 0, z + total * BAND_H_M, rd, lod)
    elif variant == 1:     # 3 段のセットバック: 細い窓の壁
        parts = [(sw, sd, 24), (sw * 0.75, sd * 0.75, 12), (sw * 0.5, sd * 0.5, 8)]
        zz = z
        for i, (w, d, f) in enumerate(parts):
            prism(mb, rect_poly(0, 0, w, d), zz, f, B_CURTAIN_B, rw, lod, top_floors=1 if i == len(parts) - 1 else 0)
            ledges(mb, w, d, 0, 0, zz, f, lod)
            zz += f * BAND_H_M
        roof_equipment(mb, 0, 0, sw * 0.5, sd * 0.5, zz, rd, lod, 2)
        mast(mb, 0, 0, zz, rd, lod, 18.0)
    elif variant == 2:     # 面取りの塔: フィンの壁と縦の出っ張り、頂部に冠
        poly = chamfer_rect(0, 0, sw, sd, 8.0)
        prism(mb, poly, z, total - 2, B_FINS, rw, lod)
        fin_boxes(mb, (0, 0, sw - 16.0, sd - 16.0), z, (total - 2) * BAND_H_M, lod, rd)  # 平らな 4 面だけ
        zc = z + (total - 2) * BAND_H_M
        prism(mb, rect_poly(0, 0, sw * 0.7, sd * 0.7), zc, 2, B_PANELS, rw, lod, roof_band=B_CIRCUIT)
        mast(mb, 0, 0, zc + 2 * BAND_H_M, rd, lod, 22.0)
    else:                  # 双子の塔 + 連絡橋
        gap = 4.0
        wa, wb = (sw - gap) / 2, (sw - gap) / 2
        ha, hb = total, int(total * 0.8)
        for (cx, h, bd) in ((-(wa + gap) / 2, ha, B_CURTAIN_A), ((wb + gap) / 2, hb, B_CURTAIN_B)):
            prism(mb, rect_poly(cx, 0, wa, sd), z, h, bd, rw, lod, top_floors=1)
            ledges(mb, wa, sd, cx, 0, z, h, lod)
            roof_equipment(mb, cx, 0, wa, sd, z + h * BAND_H_M, rd, lod, 2)
        bridge_floor = int(total * 0.55)
        box(mb, 0, 0, z + bridge_floor * BAND_H_M, gap + 0.6, sd * 0.5, BAND_H_M, B_PANELS)
    return mb


def build_slab(variant, lod):
    mb = MB()
    rw = random.Random(stable_seed('slab', variant, 'walls'))
    rd = random.Random(stable_seed('slab', variant, 'detail'))
    w, d = SLAB_SIZE
    f = SLAB_FLOORS
    if variant == 0:       # 窓の壁、基部の帯、屋上設備
        prism(mb, rect_poly(0, 0, w, d), 0.0, 1, B_PLINTH, rw, lod, roofed=False)
        prism(mb, rect_poly(0, 0, w, d), BAND_H_M, f - 1, B_CURTAIN_A, rw, lod, top_floors=1)
        ledges(mb, w, d, 0, 0, 0.0, f, lod)
        roof_equipment(mb, 0, 0, w, d, f * BAND_H_M, rd, lod, 4)
    elif variant == 1:     # 細い窓の長辺、短辺は機械パネルの妻壁
        poly = rect_poly(0, 0, w, d)
        prism(mb, poly, 0.0, 1, B_PLINTH, rw, lod, roofed=False)
        edges = list(poly_edges(poly))
        for i, (a, b) in enumerate(edges):
            bd = B_CURTAIN_B if i in (0, 2) else B_PANELS
            wall(mb, a, b, BAND_H_M, f - 1, bd, rw, lod)
        roof(mb, poly, f * BAND_H_M, B_CIRCUIT, rw)
        roof_equipment(mb, 0, 0, w, d, f * BAND_H_M, rd, lod, 3)
    elif variant == 2:     # バルコニー状の帯（各階の出っ張りを大きく）+ フィンの短辺
        poly = rect_poly(0, 0, w, d)
        prism(mb, poly, 0.0, 1, B_PLINTH, rw, lod, roofed=False)
        wall_bands = [B_CURTAIN_A, B_FINS, B_CURTAIN_A, B_FINS]
        for i, (a, b) in enumerate(poly_edges(poly)):
            wall(mb, a, b, BAND_H_M, f - 1, wall_bands[i], rw, lod)
        roof(mb, poly, f * BAND_H_M, B_CIRCUIT, rw)
        if lod == 0:
            p0 = TRIM7['warn'][0]
            for k in range(1, f):
                z = k * BAND_H_M - 0.15
                box(mb, 0, -d / 2 - 0.6, z, w, 1.2, 0.3, B_TRIM, p0)      # 出っ張りは grammar の足元から 1.2 m（敷地の後退の内側）
                box(mb, 0, d / 2 + 0.6, z, w, 1.2, 0.3, B_TRIM, p0)
        roof_equipment(mb, 0, 0, w, d, f * BAND_H_M, rd, lod, 3)
    else:                  # 段状の屋根（長手方向に 15・12・9 階）
        seg = w / 3
        for i, fl in enumerate((f, 12, 9)):
            cx = -w / 2 + seg * (i + 0.5)
            prism(mb, rect_poly(cx, 0, seg, d), 0.0, 1, B_PLINTH, rw, lod, roofed=False)
            prism(mb, rect_poly(cx, 0, seg, d), BAND_H_M, fl - 1, B_CURTAIN_A, rw, lod, top_floors=1)
            ledges(mb, seg, d, cx, 0, 0.0, fl, lod)
            roof_equipment(mb, cx, 0, seg, d, fl * BAND_H_M, rd, lod, 2)
    return mb


# ---- M2: 残りの建物 8 種（grammar の Parts と同じ箱の展開）、リングの 1 区画、スパイア -----------------------------------
def bar(mb, a, b, w, h, band, vstart=0.0):
    """a→b を軸とする直方体の梁（断面 w × h。w の向きは水平寄り）。端の面も作る。"""
    d = [b[i] - a[i] for i in range(3)]
    ln = math.sqrt(sum(c * c for c in d))
    if ln < 1e-6: return
    d = [c / ln for c in d]
    up = (0.0, 0.0, 1.0) if abs(d[2]) < 0.99 else (1.0, 0.0, 0.0)
    s = [d[1] * up[2] - d[2] * up[1], d[2] * up[0] - d[0] * up[2], d[0] * up[1] - d[1] * up[0]]
    sl = math.sqrt(sum(c * c for c in s)); s = [c / sl for c in s]
    u2 = [d[1] * s[2] - d[2] * s[1], d[2] * s[0] - d[0] * s[2], d[0] * s[1] - d[1] * s[0]]
    def P(p, sx, sy): return tuple(p[i] + s[i] * sx * w / 2 + u2[i] * sy * h / 2 for i in range(3))
    frac = min(0.95, max(h, w) / BAND_H_M)
    v0, v1 = band_v(band, vstart, vstart + frac)
    ue = ln / SHEET_W_M
    corners = [(1, 1), (-1, 1), (-1, -1), (1, -1)]       # 断面の周回
    for i in range(4):
        (sx0, sy0), (sx1, sy1) = corners[i], corners[(i + 1) % 4]
        out = tuple(s[k] * (sx0 + sx1) / 2 + u2[k] * (sy0 + sy1) / 2 for k in range(3))
        mb.face([P(a, sx0, sy0), P(b, sx0, sy0), P(b, sx1, sy1), P(a, sx1, sy1)], [(0, v0), (ue, v0), (ue, v1), (0, v1)], out)
    cap_uv = [(0, v0), (w / SHEET_W_M, v0), (w / SHEET_W_M, v1), (0, v1)]
    mb.face([P(a, sx, sy) for sx, sy in corners], cap_uv, tuple(-c for c in d))
    mb.face([P(b, sx, sy) for sx, sy in corners], cap_uv, tuple(d))


def floors_of(height):
    return max(1, int(round(height / BAND_H_M)))


def part(mb, cx, cy, w, d, floors, bands, rw, lod, ground=True, top_floors=1, ledge=True, roof_band=B_CIRCUIT, top_band=B_PANELS, z0=0.0):
    """grammar の箱 1 つ: 1 階を基部の帯、残りを bands の壁で積み、屋根を張る。"""
    poly = rect_poly(cx, cy, w, d)
    if ground and floors > 1:
        prism(mb, poly, z0, 1, B_PLINTH, rw, lod, roofed=False)
        prism(mb, poly, z0 + BAND_H_M, floors - 1, bands, rw, lod, top_floors=min(top_floors, floors - 1), top_band=top_band, roof_band=roof_band)
    else:
        prism(mb, poly, z0, floors, bands, rw, lod, top_floors=top_floors if floors > 1 else 0, top_band=top_band, roof_band=roof_band)
    if ledge: ledges(mb, w, d, cx, cy, z0, floors, lod)


def court_bars(w, d, bar_ratio, steps):
    bw = max(12.0, bar_ratio * min(w, d))
    return [(0, -(d - bw) / 2, w, bw, steps[0]), (0, (d - bw) / 2, w, bw, steps[1]),
            (-(w - bw) / 2, 0, bw, d - 2 * bw, steps[2]), ((w - bw) / 2, 0, bw, d - 2 * bw, steps[3])]


def build_court_like(type_name, variant, lod, w, d, h, steps, ratios, wall_sets, ledge_flags, equip, stepped):
    mb = MB()
    rw = random.Random(stable_seed(type_name, variant, 'walls'))
    rd = random.Random(stable_seed(type_name, variant, 'detail'))
    for i, (cx, cy, bw, bd, st) in enumerate(court_bars(w, d, ratios[variant], steps)):
        fl = floors_of(h * st)
        ws = wall_sets[variant]
        bands = ws[i] if isinstance(ws, (list, tuple)) else ws
        part(mb, cx, cy, bw, bd, fl, bands, rw, lod, ledge=ledge_flags[variant])
        roof_equipment(mb, cx, cy, bw, bd, fl * BAND_H_M, rd, lod, equip[variant], 4.0)
    return mb


def build_court(variant, lod):
    return build_court_like('Court', variant, lod, 96.0, 96.0, 40.0, (1, 1, 1, 1), (0.28, 0.22, 0.28, 0.34),
                            [B_CURTAIN_A, B_CURTAIN_B, [[B_CURTAIN_A, B_CURTAIN_A, B_CURTAIN_B, B_CURTAIN_B]] * 4, B_FINS],
                            (True, False, True, False), (1, 1, 2, 0), False)


def build_stepcourt(variant, lod):
    return build_court_like('StepCourt', variant, lod, 96.0, 96.0, 48.0, (1.0, 0.7, 0.85, 0.85), (0.28, 0.24, 0.30, 0.26),
                            [B_CURTAIN_A, B_CURTAIN_B, [[B_FINS, B_CURTAIN_A, B_CURTAIN_A, B_FINS]] * 4, B_CURTAIN_A],
                            (True, True, False, True), (1, 2, 1, 2), True)


def build_block(variant, lod):
    mb = MB()
    rw = random.Random(stable_seed('Block', variant, 'walls'))
    rd = random.Random(stable_seed('Block', variant, 'detail'))
    w = d = 64.0
    h = 60.0
    base = [B_CURTAIN_A, B_CURTAIN_B, B_FINS, B_PANELS][variant]
    crown = [B_PANELS, B_CURTAIN_A, B_PANELS, B_CURTAIN_B][variant]
    part(mb, 0, 0, w, d, floors_of(h * 0.8), base, rw, lod, ledge=variant != 3)
    zc = floors_of(h * 0.8) * BAND_H_M
    part(mb, 0, 0, w * 0.7, d * 0.7, floors_of(h * 0.2), crown, rw, lod, ground=False, top_floors=0, ledge=False, z0=zc)
    roof_equipment(mb, 0, 0, w, d, zc, rd, lod, 2, 3.0)
    mast(mb, 0, 0, zc + floors_of(h * 0.2) * BAND_H_M, rd, lod, 10.0)
    return mb


def build_terrace(variant, lod):
    mb = MB()
    rw = random.Random(stable_seed('Terrace', variant, 'walls'))
    rd = random.Random(stable_seed('Terrace', variant, 'detail'))
    w, d, h = 96.0, 72.0, 36.0
    dd = d / 3
    wall_band = [B_CURTAIN_A, B_CURTAIN_B, B_FINS, B_CURTAIN_A][variant]
    for k in range(3):
        cy = -d / 2 + dd * (k + 0.5)
        fl = floors_of(h * (1 - k / 3.0))
        part(mb, 0, cy, w, dd, fl, wall_band, rw, lod, ledge=variant in (0, 2))
        roof_equipment(mb, 0, cy, w, dd, fl * BAND_H_M, rd, lod, [2, 1, 3, 2][variant], 3.0)
    return mb


def build_campus(variant, lod):
    mb = MB()
    rw = random.Random(stable_seed('Campus', variant, 'walls'))
    rd = random.Random(stable_seed('Campus', variant, 'detail'))
    w, d, h = 96.0, 96.0, 24.0
    heights = random.Random(stable_seed('Campus', variant, 'heights'))
    wall_band = [B_CURTAIN_A, B_CURTAIN_B, B_FINS, B_PANELS][variant]
    for sx, sy in ((-1, -1), (1, -1), (-1, 1), (1, 1)):
        hh = h * (0.8 + 0.4 * heights.random())
        part(mb, sx * w * 0.27, sy * d * 0.27, w * 0.4, d * 0.4, floors_of(hh), wall_band, rw, lod, ledge=variant != 3)
        roof_equipment(mb, sx * w * 0.27, sy * d * 0.27, w * 0.4, d * 0.4, floors_of(hh) * BAND_H_M, rd, lod, 1, 3.0)
    return mb


def build_civic(variant, lod):
    mb = MB()
    rw = random.Random(stable_seed('Civic', variant, 'walls'))
    rd = random.Random(stable_seed('Civic', variant, 'detail'))
    w = d = 80.0
    h = 36.0
    main_band = [B_PANELS, B_CURTAIN_A, B_FINS, B_PANELS][variant]
    part(mb, 0, 0, w * 0.7, d * 0.7, floors_of(h), main_band, rw, lod, ledge=True)
    roof_equipment(mb, 0, 0, w * 0.7, d * 0.7, floors_of(h) * BAND_H_M, rd, lod, [1, 2, 0, 1][variant], 4.0)
    tower_h = h + min(0.25 * h, 2.5 * 0.12 * min(w, d))
    for sx, sy in ((-1, -1), (1, -1), (-1, 1), (1, 1)):
        part(mb, sx * w * 0.42, sy * d * 0.42, w * 0.12, d * 0.12, floors_of(tower_h), B_FINS if variant != 1 else B_CURTAIN_B, rw, lod, ledge=False, top_floors=0)
    mast(mb, 0, 0, floors_of(h) * BAND_H_M, rd, lod, [12.0, 8.0, 18.0, 12.0][variant])
    return mb


def build_hall(variant, lod):
    mb = MB()
    rw = random.Random(stable_seed('Hall', variant, 'walls'))
    rd = random.Random(stable_seed('Hall', variant, 'detail'))
    w, d, h = 96.0, 64.0, 16.0
    wall_band = [B_CURTAIN_A, B_PANELS, B_FINS, B_CURTAIN_B][variant]
    part(mb, 0, 0, w, d, floors_of(h), wall_band, rw, lod, ledge=variant in (0, 3), top_floors=1 if variant != 1 else 0)
    # 大屋根の天窓（箱）。V2 は屋根いっぱいの採光塔を 2 本
    roof_equipment(mb, 0, 0, w, d, floors_of(h) * BAND_H_M, rd, lod, [6, 4, 2, 6][variant], 6.0)
    if variant == 2 and lod < 2:
        for sx in (-1, 1): box(mb, sx * w * 0.25, 0, floors_of(h) * BAND_H_M, 10.0, d * 0.5, 5.0, B_CURTAIN_B)
    return mb


def build_works(variant, lod):
    mb = MB()
    rw = random.Random(stable_seed('Works', variant, 'walls'))
    rd = random.Random(stable_seed('Works', variant, 'detail'))
    w, d, h = 80.0, 60.0, 20.0
    wall_band = [B_PANELS, B_PANELS, B_GREEBLE, B_FINS][variant]
    part(mb, 0, 0, w, d, floors_of(h), wall_band, rw, lod, ledge=False, top_floors=0)
    zr = floors_of(h) * BAND_H_M
    roof_equipment(mb, 0, 0, w, d, zr, rd, lod, [3, 4, 3, 2][variant], 5.0)
    # 煙突（細い箱）
    for i in range(variant + 1 if variant < 3 else 2):
        x, y = -w / 2 + 12.0 + i * 14.0, d / 2 - 10.0
        box(mb, x, y, zr, 3.0, 3.0, 14.0 + 4.0 * i, B_PANELS) if lod < 2 else box(mb, x, y, zr, 3.0, 3.0, 14.0 + 4.0 * i, B_FINS)
    if lod < 2:                                             # 屋根の配管（梁）
        for k in range(2 if variant != 1 else 3):
            y = -d / 2 + 14.0 + k * 12.0
            bar(mb, (-w / 2 + 6.0, y, zr + 1.5), (w / 2 - 6.0, y, zr + 1.5), 0.9, 0.9, B_GREEBLE)
    return mb


# リング 1 区画（トラスの bay）: X = リングの接線（長さ L）、Z = 幅、Y = 厚さ。実物の 1/100（A: 4,000 m × 24,000 m × 2,000 m）。
RING_L, RING_W, RING_T = 40.0, 240.0, 20.0


def build_ring_bay(variant, lod):
    mb = MB()
    L, W, T = RING_L, RING_W, RING_T
    chords = 6
    zs = [-W / 2 + W * i / (chords - 1) for i in range(chords)]
    rail_w, rail_h = 3.0, 1.5
    top, bot = T / 2, -T / 2
    if lod >= 2:
        # 面のある外殻（箱）。帯 3 の縦の線ではなく、金属パネル（帯 2）で十分
        box(mb, 0, 0, bot, L, W, T, B_PANELS)
        return mb
    for z in zs:                                                    # 弦材（上面と下面）
        for y in (top, bot):
            bar(mb, (-L / 2, z, y), (L / 2, z, y), rail_w, rail_h, B_PANELS)
    for x in (-L / 2 + 0.6, L / 2 - 0.6):                           # 節（幅方向の梁。隣の区画と合わせて太さが倍になる）
        for y in (top, bot):
            bar(mb, (x, -W / 2, y), (x, W / 2, y), 1.25, 1.2, B_PANELS)
    if lod == 0:
        for zi in range(chords):                                    # 斜材（弦材の線ごとに、上下を渡る Warren 形）
            z = zs[zi]
            bar(mb, (-L / 2, z, top), (L / 2, z, bot), 1.0, 0.8, B_GREEBLE)
        for z in (-W / 2, W / 2):                                   # 側面の柱と斜材
            for x in (-L / 2 + 0.6, L / 2 - 0.6):
                bar(mb, (x, z, bot), (x, z, top), 1.0, 1.0, B_PANELS)
            bar(mb, (-L / 2, z, bot), (L / 2, z, top), 0.8, 0.8, B_GREEBLE)
        # 標識灯: 節の上、両端に 0.8 m の発光（帯 7 の灯りの線）
        a, b = TRIM7['light']
        for x in (-L / 2 + 0.6, L / 2 - 0.6):
            for z in (-W / 2 + 1.5, W / 2 - 1.5):
                box(mb, x, z, top + 0.6, 0.8, 0.8, 0.06, B_TRIM, a)
    if variant == 1:                                                # 機械の塊（中央のハブ）と補助の梁
        box(mb, 0, 0, top + 0.75, 10.0, 30.0, 4.0, B_GREEBLE)
        if lod == 0:
            for sx in (-1, 1): bar(mb, (sx * 5.0, -15.0, top + 0.75), (sx * 5.0, 15.0, top + 0.75), 0.8, 0.8, B_PANELS)
    # 上面・下面の板（回路の面。リング本体の模様の代わり）
    rng = random.Random(stable_seed('RingBay', variant, 'deck'))
    roof(mb, rect_poly(0, 0, L - 1.2, W), top - 0.6, B_CIRCUIT, rng)
    return mb


SPIRE_TIERS = [(30.0, 24.0), (60.0, 18.0), (90.0, 12.0), (110.0, 7.0)]   # (頂の高さ, 幅)。実物の 1/100（AsteriaWorld.json centralSpire）
SPIRE_CROWN_TOP, SPIRE_CROWN_BASE = 120.0, 2.0


def pyramid(mb, cx, cy, z0, w, d, h, band, rng):
    """四角錐の屋根（冠）。外向きの面を 4 つ。"""
    base = rect_poly(cx, cy, w, d)
    apex = (cx, cy, z0 + h)
    v0, v1 = band_v(band, 0.1, 0.9)
    for i, (a, b) in enumerate(poly_edges(base)):
        dx, dy = b[0] - a[0], b[1] - a[1]
        ln = math.hypot(dx, dy)
        nx, ny = dy / ln, -dx / ln
        out = (nx * h, ny * h, math.hypot(w, d) / 2)           # 斜面の外向き（おおよそ）
        u0 = snap_offset(rng) / SHEET_W_M
        mb.face([(a[0], a[1], z0), (b[0], b[1], z0), apex],
                [(u0, v0), (u0 + ln / SHEET_W_M, v0), (u0 + ln / 2 / SHEET_W_M, v1)], out)


def build_spire(variant, lod):
    """中央スパイア（実物 12,000 m の 1/100）。V0: 4 段 + 冠 + 8 本の控え壁、V1: 同じ寸法で壁とパネルを替え、控え壁 4 本。"""
    mb = MB()
    rw = random.Random(stable_seed('Spire', variant, 'walls'))
    z = 0.0
    band = B_FINS if variant == 0 else B_CURTAIN_A
    for i, (top, w) in enumerate(SPIRE_TIERS):
        fl = floors_of(top - z)
        prism(mb, rect_poly(0, 0, w, w), z, fl, band, rw, lod, roof_band=B_PANELS, roofed=(i < len(SPIRE_TIERS) - 1))
        z += fl * BAND_H_M
    pyramid(mb, 0, 0, z, SPIRE_TIERS[-1][1], SPIRE_TIERS[-1][1], SPIRE_CROWN_TOP - z, B_TRIM, rw)
    if lod < 2:
        reach, btop = 7.0, 50.0
        w0 = SPIRE_TIERS[0][1]
        for k in range(8 if variant == 0 else 4):
            ang = math.radians(45 * k * (1 if variant == 0 else 2))
            ux, uy = math.cos(ang), math.sin(ang)
            r0 = w0 / 2 * (1.0 / max(abs(ux), abs(uy)))              # 角柱の外周までの距離
            bar(mb, (ux * (r0 + reach), uy * (r0 + reach), 0.0), (ux * r0 * 0.9, uy * r0 * 0.9, btop), 2.5, 2.5, B_PANELS)
    return mb


SUBSPIRE_TIERS = [[(24.0, 14.0), (44.0, 10.0), (56.0, 6.0)], [(18.0, 12.0), (32.0, 8.0), (42.0, 5.0)]]
SUBSPIRE_CROWN = [64.0, 48.0]


def build_subspire(variant, lod):
    """副塔（AsteriaWorld.json の secondaryHeights 6,000〜3,200 m の 1/100 の範囲）。3 段 + 冠。"""
    mb = MB()
    rw = random.Random(stable_seed('SubSpire', variant, 'walls'))
    tiers = SUBSPIRE_TIERS[variant]
    z = 0.0
    for i, (top, w) in enumerate(tiers):
        fl = floors_of(top - z)
        prism(mb, rect_poly(0, 0, w, w), z, fl, B_CURTAIN_B if variant == 0 else B_FINS, rw, lod, roof_band=B_PANELS, roofed=(i < len(tiers) - 1))
        z += fl * BAND_H_M
    pyramid(mb, 0, 0, z, tiers[-1][1], tiers[-1][1], SUBSPIRE_CROWN[variant] - z, B_TRIM, rw)
    return mb


def _t(build, variants, w, d, h, description, fit=None, placement='facade'):
    return {'build': build, 'variants': variants, 'nominal': {'width': w, 'depth': d, 'height': h}, 'description': description, 'fit': fit, 'placement': placement}


FIT_BUILDING = {'horizontalScale': [0.75, 1.35], 'verticalScale': [0.6, 1.6]}
FIT_MEGA = {'horizontalScale': [50.0, 150.0], 'verticalScale': [50.0, 150.0]}     # 実物の 1/100 で作る部品（リング・スパイア）

TYPES = {
    'Tower': _t(build_tower, 4, TOWER_PODIUM[0], TOWER_PODIUM[1], TOWER_FLOORS * BAND_H_M, '基壇 5 階 + 塔。grammar の tower（基壇 + 塔身）の基礎形。'),
    'Slab': _t(build_slab, 4, SLAB_SIZE[0], SLAB_SIZE[1], SLAB_FLOORS * BAND_H_M, '細長い板状の棟。grammar の slab の基礎形。'),
    'Court': _t(build_court, 4, 96.0, 96.0, 40.0, '中庭を囲む 4 棟（南・北・西・東）。grammar の court。'),
    'StepCourt': _t(build_stepcourt, 4, 96.0, 96.0, 48.0, '高さを 1.0・0.7・0.85・0.85 倍の段違いにした court。grammar の stepcourt。'),
    'Block': _t(build_block, 4, 64.0, 64.0, 60.0, '塊（高さの 0.8）と一回り小さい冠。grammar の block。'),
    'Terrace': _t(build_terrace, 4, 96.0, 72.0, 36.0, '奥行きを 3 分割し、高さが 1・2/3・1/3 に下がる段状の棟。grammar の terrace。'),
    'Campus': _t(build_campus, 4, 96.0, 96.0, 29.0, '四隅の 4 棟（高さは 0.8〜1.2 倍で変種ごとに固定）。grammar の campus。'),
    'Civic': _t(build_civic, 4, 80.0, 80.0, 44.0, '本体（0.7 倍）と四隅の小塔。grammar の civic。'),
    'Hall': _t(build_hall, 4, 96.0, 64.0, 18.0, '低く広い 1 棟の大空間。grammar の hall。'),
    'Works': _t(build_works, 4, 80.0, 60.0, 34.0, '工場の 1 棟（屋上設備・煙突・配管）。grammar の works。'),
    'RingBay': _t(build_ring_bay, 2, RING_L, RING_W, RING_T + 3.0, '軌道リングのトラス 1 区画（bay）。実物（A: 4,000 × 24,000 × 2,000 m）の 1/100。X = 接線、Z = 幅、Y = 厚さ。', FIT_MEGA, 'instance'),
    'Spire': _t(build_spire, 2, 38.0, 38.0, 120.0, '中央スパイア（V0: 4 段 + 冠 + 8 本の控え壁、V1: 壁を替え控え壁 4 本）。実物（12,000 m）の 1/100。', FIT_MEGA, 'instance'),
    'SubSpire': _t(build_subspire, 2, 14.0, 14.0, 64.0, '副塔（3 段 + 冠、高さ 64 m / 48 m）。実物（6,400〜4,800 m）の 1/100。', FIT_MEGA, 'instance'),
}
# 建物（placement = facade）の外装の様式。実際の都市の建物は公称の 0.5〜9 倍（特に高さは中央値で約 4 倍）で、メッシュの拡縮では窓が潰れる。
# そこで Unity は grammar の箱の展開に、このトリムシートの規則（壁は 1 階 1 枚の帯、屋根は 4 m ごとの帯）で実寸に外装を敷く。
# wall = 壁の帯、top = 最上部（機械階など）の帯、topFloors = その階数、plinth = 地上階の帯、roof = 屋根の帯（帯の番号は BANDS）。変種の見た目の違いは帯の選び方で表す。
FACADE_STYLES = {
    'Tower': [dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=2), dict(wall=B_CURTAIN_B, top=B_PANELS, topFloors=1), dict(wall=B_FINS, top=B_PANELS, topFloors=0), dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1)],
    'Slab': [dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_B, top=B_PANELS, topFloors=0), dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=0), dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1)],
    'Court': [dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_B, top=B_PANELS, topFloors=0), dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_FINS, top=B_PANELS, topFloors=0)],
    'StepCourt': [dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_B, top=B_PANELS, topFloors=1), dict(wall=B_FINS, top=B_PANELS, topFloors=0), dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1)],
    'Block': [dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_B, top=B_PANELS, topFloors=1), dict(wall=B_FINS, top=B_PANELS, topFloors=1), dict(wall=B_PANELS, top=B_PANELS, topFloors=0)],
    'Terrace': [dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_B, top=B_PANELS, topFloors=1), dict(wall=B_FINS, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1)],
    'Campus': [dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_B, top=B_PANELS, topFloors=1), dict(wall=B_FINS, top=B_PANELS, topFloors=1), dict(wall=B_PANELS, top=B_PANELS, topFloors=0)],
    'Civic': [dict(wall=B_PANELS, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_FINS, top=B_PANELS, topFloors=1), dict(wall=B_PANELS, top=B_PANELS, topFloors=1)],
    'Hall': [dict(wall=B_CURTAIN_A, top=B_PANELS, topFloors=1), dict(wall=B_PANELS, top=B_PANELS, topFloors=0), dict(wall=B_FINS, top=B_PANELS, topFloors=1), dict(wall=B_CURTAIN_B, top=B_PANELS, topFloors=1)],
    'Works': [dict(wall=B_PANELS, top=B_PANELS, topFloors=0), dict(wall=B_PANELS, top=B_PANELS, topFloors=0), dict(wall=B_GREEBLE, top=B_PANELS, topFloors=0), dict(wall=B_FINS, top=B_PANELS, topFloors=0)],
}
for _style_list in FACADE_STYLES.values():
    for _style in _style_list:
        _style['plinth'] = B_PLINTH
        _style['roof'] = B_CIRCUIT

# instance の型の「拡大の基準の寸法」（Unity の軸: x = 接線 / 東、y = 上 / 厚さ、z = 幅 / 北）。Unity は実物の寸法 ÷ この寸法 を各軸の倍率にして置く。
# リング: 実物の 区画の長さ・厚さ・幅 をそれぞれこの 40・20・240 で割る（A は 4,000・2,000・24,000 m でちょうど 100 倍）。スパイア類: 実物の高さ ÷ 高さ（一様）。
INSTANCE_REF = {
    'RingBay': lambda v: (RING_L, RING_T, RING_W),
    'Spire': lambda v: (SPIRE_TIERS[0][1], SPIRE_CROWN_TOP, SPIRE_TIERS[0][1]),
    'SubSpire': lambda v: (SUBSPIRE_TIERS[v][0][1], SUBSPIRE_CROWN[v], SUBSPIRE_TIERS[v][0][1]),
}

LOD_NAMES = ['LOD0', 'LOD1', 'LOD2']
LOD_SCREEN_HEIGHT = [0.30, 0.10, 0.02]   # Unity の LODGroup の切替の目安（画面に占める高さの割合）


# ----------------------------------------------------------------------------------------------
# Blender へ
# ----------------------------------------------------------------------------------------------
_MESH_CACHE = {}


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _MESH_CACHE.clear()


def kit_material(textures_dir=None):
    mat = bpy.data.materials.new('AsteriaKitTrim')
    mat.use_nodes = True
    nt = mat.node_tree
    # 名前ではなく種類で探す（GUI の「新規データを翻訳」が有効だと既定のノード名が日本語になる）
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    if textures_dir:
        def img(name, noncolor):
            im = bpy.data.images.load(os.path.join(textures_dir, 'T_AsteriaTrim_%s.png' % name), check_existing=True)
            im.colorspace_settings.name = 'Non-Color' if noncolor else 'sRGB'
            n = nt.nodes.new('ShaderNodeTexImage'); n.image = im; n.interpolation = 'Linear'; n.extension = 'REPEAT'
            return n
        base, nrm, orm, emi = img('BaseColor', False), img('Normal', True), img('ORM', True), img('Emission', False)
        nm = nt.nodes.new('ShaderNodeNormalMap'); nt.links.new(nrm.outputs['Color'], nm.inputs['Color']); nt.links.new(nm.outputs['Normal'], bsdf.inputs['Normal'])
        sep = nt.nodes.new('ShaderNodeSeparateColor'); nt.links.new(orm.outputs['Color'], sep.inputs['Color'])
        # AO（ORM の R）は Principled に入口が無いので、Unity（AsteriaStructure: 直射に 0.54、空の光に 0.9 の重みで掛ける）に近い 0.7 の重みで色へ掛ける
        ao = nt.nodes.new('ShaderNodeMix'); ao.data_type = 'RGBA'; ao.blend_type = 'MULTIPLY'; ao.inputs['Factor'].default_value = 0.7
        sock = lambda socks, ident: next(s for s in socks if s.identifier == ident)   # Mix は型ごとに同名の入口を持つので識別子で選ぶ
        nt.links.new(base.outputs['Color'], sock(ao.inputs, 'A_Color')); nt.links.new(sep.outputs['Red'], sock(ao.inputs, 'B_Color'))
        nt.links.new(sock(ao.outputs, 'Result_Color'), bsdf.inputs['Base Color'])
        nt.links.new(sep.outputs['Green'], bsdf.inputs['Roughness']); nt.links.new(sep.outputs['Blue'], bsdf.inputs['Metallic'])
        nt.links.new(emi.outputs['Color'], bsdf.inputs['Emission Color']); bsdf.inputs['Emission Strength'].default_value = 2.0
    return mat


def to_blender_mesh(name, mb, mat):
    verts, faces, uvs = [], [], []
    for pts, uv in mb.faces:
        base = len(verts)
        verts.extend(pts); uvs.extend(uv)
        faces.append(tuple(range(base, base + len(pts))))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    layer = me.uv_layers.new(name='UVMap')
    flat = np.array(uvs, np.float32).ravel()
    layer.data.foreach_set('uv', flat)
    me.materials.append(mat)
    for p in me.polygons: p.use_smooth = False
    me.update()
    return me


def bounds_of(mb):
    xs = [p[0] for pts, _ in mb.faces for p in pts]; ys = [p[1] for pts, _ in mb.faces for p in pts]; zs = [p[2] for pts, _ in mb.faces for p in pts]
    return [min(xs), min(ys), min(zs), max(xs), max(ys), max(zs)]


def patch_fbx_time():
    """FBX ヘッダの CreationTimeStamp を固定する（既定は現在時刻でバイト一致しない）。"""
    from io_scene_fbx import export_fbx_bin, fbx_utils
    original = export_fbx_bin.fbx_header_elements
    fixed = datetime.datetime(2026, 1, 1, 0, 0, 0)
    export_fbx_bin.fbx_header_elements = lambda root, scene_data, time=None: original(root, scene_data, time=fixed)

    # オブジェクトの UUID は str の hash()（プロセスごとに変わる）から作られるので、プロセスに依らない 63 bit の値へ差し替える。
    def stable_hash(key):
        return int.from_bytes(hashlib.sha256(repr(key).encode('utf-8')).digest()[:8], 'big') >> 1
    fbx_utils.hash = stable_hash
    export_fbx_bin.hash = stable_hash


def export_variant(out_dir, type_name, variant, meshes_by_lod, mat):
    reset_scene()
    mat = kit_material()
    root = bpy.data.objects.new('%s_V%d' % (type_name, variant), None)
    bpy.context.scene.collection.objects.link(root)
    for lod, mb in enumerate(meshes_by_lod):
        me = to_blender_mesh('%s_V%d_%s' % (type_name, variant, LOD_NAMES[lod]), mb, mat)
        ob = bpy.data.objects.new(me.name, me)
        ob.parent = root
        bpy.context.scene.collection.objects.link(ob)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in [root] + list(root.children): ob.select_set(True)
    bpy.context.view_layer.objects.active = root
    path = os.path.join(out_dir, 'Models', '%s_V%d.fbx' % (type_name, variant))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={'MESH', 'EMPTY'},
                             axis_forward='-Z', axis_up='Y', global_scale=1.0, apply_unit_scale=True,
                             apply_scale_options='FBX_SCALE_NONE', bake_space_transform=True, mesh_smooth_type='FACE',
                             add_leaf_bones=False, use_mesh_modifiers=False, path_mode='STRIP', embed_textures=False,
                             bake_anim=False, use_custom_props=False)
    return path


def sha256(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''): h.update(chunk)
    return h.hexdigest()


def assert_uv_range(mb, label):
    """v は 0〜1 の中（帯の区画）、u と座標は有限であること。トリムシートは v を繰り返せないので、v がはみ出すと隣の帯が写る。"""
    for pts, uvs in mb.faces:
        for (u, v) in uvs:
            assert math.isfinite(u) and 0.0 <= v <= 1.0, '%s: UV out of range (%s, %s)' % (label, u, v)
        for p in pts:
            assert all(math.isfinite(c) for c in p), '%s: non-finite vertex' % label


def build_models(out_dir):
    patch_fbx_time()
    entries = []
    built = {}
    for type_name, spec in TYPES.items():
        for v in range(spec['variants']):
            lods = [spec['build'](v, lod) for lod in range(3)]
            for i, mb in enumerate(lods): assert_uv_range(mb, '%s_V%d_LOD%d' % (type_name, v, i))
            built[(type_name, v)] = lods
            path = export_variant(out_dir, type_name, v, lods, None)
            entries.append({
                'type': type_name, 'variant': v, 'file': 'Models/%s_V%d.fbx' % (type_name, v), 'sha256': sha256(path),
                'lods': [{'name': LOD_NAMES[i], 'triangles': lods[i].tri_count(), 'vertices': lods[i].vert_count(),
                          'bounds': [round(c, 3) for c in bounds_of(lods[i])], 'screenHeight': LOD_SCREEN_HEIGHT[i]} for i in range(3)],
            })
    return entries, built


def write_manifest(out_dir, texture_files, model_entries, res):
    types = []
    for type_name, spec in TYPES.items():
        types.append({'type': type_name, 'description': spec['description'], 'nominal': spec['nominal'],
                      'fit': spec['fit'] or FIT_BUILDING, 'placement': spec['placement'],
                      'variants': [dict(e, facade=FACADE_STYLES[type_name][e['variant']]) if type_name in FACADE_STYLES
                                   else dict(e, refSize=list(INSTANCE_REF[type_name](e['variant'])))
                                   for e in model_entries if e['type'] == type_name]})
    manifest = {
        'kitVersion': KIT_VERSION, 'seed': SEED, 'blender': bpy.app.version_string,
        'sheet': {'resolution': res, 'bandCount': 8, 'bandHeightMeters': BAND_H_M, 'widthMeters': SHEET_W_M, 'texelsPerMeter': res / SHEET_W_M,
                  'floorHeightMeters': BAND_H_M, 'bandPad': PAD, 'bandNames': BANDS, 'trimBandRegions': TRIM7,
                  'bandAlbedo': BAND_TARGET,
                  'albedoRule': 'BaseColor は見えている明るさ（拡散の反射率、sRGB）。帯ごとの平均の線形の輝度 × (1 − 0.65 × 金属度) が bandAlbedo（Unity の材質の倍率は 1）。',
                  'uvRule': 'u = (長さ m + 2 m の倍数のずれ) / 32、v = 帯の区画。壁は 1 階 1 枚、屋根は奥行き 4 m ごとの帯で、u だけを繰り返す。',
                  'textures': [{'file': 'Textures/' + os.path.basename(p), 'sha256': sha256(p)} for p in texture_files]},
        'types': types,
    }
    path = os.path.join(out_dir, 'kit.json')
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2, sort_keys=False)
        f.write('\n')
    return path


# ----------------------------------------------------------------------------------------------
# プレビュー（確認用。決定論の対象外）
# ----------------------------------------------------------------------------------------------
def setup_render(opt, w, h):
    sc = bpy.context.scene
    if opt['engine'] == 'eevee':
        sc.render.engine = 'BLENDER_EEVEE'
    else:
        sc.render.engine = 'CYCLES'
        sc.cycles.device = 'CPU'; sc.cycles.samples = opt['samples']; sc.cycles.use_denoising = True
        sc.cycles.max_bounces = 4
    if opt['threads'] > 0:
        sc.render.threads_mode = 'FIXED'; sc.render.threads = opt['threads']
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = w, h, 100
    sc.render.image_settings.file_format = 'PNG'
    sc.view_settings.view_transform = 'Filmic' if 'Filmic' in [i.identifier for i in sc.view_settings.bl_rna.properties['view_transform'].enum_items] else 'AgX'
    return sc


def add_camera(loc, target, lens):
    cam = bpy.data.cameras.new('cam'); cam.lens = lens; cam.clip_end = 100000
    ob = bpy.data.objects.new('cam', cam); bpy.context.scene.collection.objects.link(ob)
    ob.location = loc
    from mathutils import Vector
    d = Vector(target) - Vector(loc)
    ob.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    bpy.context.scene.camera = ob
    return ob


def add_world_and_lights(sky=(0.035, 0.050, 0.085), sun_strength=2.2):
    sc = bpy.context.scene
    w = bpy.data.worlds.new('w'); w.use_nodes = True
    bg = w.node_tree.nodes['Background']; bg.inputs['Color'].default_value = (*sky, 1.0); bg.inputs['Strength'].default_value = 1.0
    sc.world = w
    sun = bpy.data.lights.new('sun', 'SUN'); sun.energy = sun_strength; sun.color = (0.75, 0.82, 1.0); sun.angle = math.radians(2)
    ob = bpy.data.objects.new('sun', sun); sc.collection.objects.link(ob)
    ob.rotation_euler = (math.radians(70), 0, math.radians(35))
    rim = bpy.data.lights.new('warm', 'SUN'); rim.energy = 0.5; rim.color = (1.0, 0.45, 0.2); rim.angle = math.radians(4)
    ob2 = bpy.data.objects.new('warm', rim); sc.collection.objects.link(ob2)
    ob2.rotation_euler = (math.radians(80), 0, math.radians(-120))


def place(name, mb, mat, loc, scale=(1, 1, 1), rot_z=0.0):
    key = id(mb)
    me = _MESH_CACHE.get(key)
    if me is None:
        me = to_blender_mesh('m%d' % len(_MESH_CACHE), mb, mat); _MESH_CACHE[key] = me
    ob = bpy.data.objects.new(name, me)
    ob.location = loc; ob.scale = scale; ob.rotation_euler = (0, 0, rot_z)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def ground(mat, half, z=0.0):
    mb = MB()
    rng = random.Random(stable_seed('ground'))
    roof(mb, rect_poly(0, 0, 2 * half, 2 * half), z, B_CIRCUIT, rng)
    return mb


def bloom(path_in, path_out, threshold=0.55, strength=0.9):
    """プレビューに簡単なにじみを足す（レンダラーの合成に頼らない）。"""
    im = bpy.data.images.load(path_in)
    w, h = im.size
    px = np.array(im.pixels[:], np.float32).reshape(h, w, 4)[..., :3]
    bpy.data.images.remove(im)
    lum = px.max(axis=2, keepdims=True)
    glow = px * np.clip((lum - threshold) / (1 - threshold), 0, 1)
    S = Sheet(1024)
    acc = np.zeros_like(px)
    for k, wt in ((1, 0.5), (2, 0.35), (3, 0.25)):
        f = 4 * k
        hh, ww = h // f * f, w // f * f
        small = glow[:hh, :ww].reshape(hh // f, f, ww // f, f, 3).mean(axis=(1, 3))
        for _ in range(3): small = np.stack([S.blur(small[..., c], 3) for c in range(3)], axis=-1)
        big = np.repeat(np.repeat(small, f, 0), f, 1)
        pad = np.zeros_like(px); pad[:hh, :ww] = big
        acc += wt * pad
    out = np.clip(px + strength * acc, 0, 1)
    out = (np.clip(out, 0, 1) ** (1 / 1.0) * 255 + 0.5).astype(np.uint8)
    write_png(path_out, out[::-1])         # Blender は下から上の行順


def render_to(opt, path, w, h):
    sc = bpy.context.scene
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    tmp = path
    bloom(tmp, path)


BUILDING_TYPES = ['Tower', 'Slab', 'Court', 'StepCourt', 'Block', 'Terrace', 'Campus', 'Civic', 'Hall', 'Works']


def plain_material():
    mat = bpy.data.materials.new('PreviewGround')
    mat.use_nodes = True
    b = mat.node_tree.nodes.get('Principled BSDF')
    b.inputs['Base Color'].default_value = (0.012, 0.014, 0.018, 1.0)
    b.inputs['Roughness'].default_value = 0.55
    b.inputs['Metallic'].default_value = 0.6
    return mat


def fresh_scene(opt, w, h, ground_half, plain=False):
    """プレビューの舞台。plain=True は回路の地面を使わない暗い無地の地面（建物の形を読みやすくする）。"""
    reset_scene()
    mat = kit_material(opt['_textures'])
    setup_render(opt, w, h)
    add_world_and_lights()
    if plain:
        quad = MB()
        quad.face([(-ground_half, -ground_half, -0.05), (ground_half, -ground_half, -0.05), (ground_half, ground_half, -0.05), (-ground_half, ground_half, -0.05)],
                  [(0, 0), (1, 0), (1, 1), (0, 1)], (0, 0, 1))
        place('ground', quad, plain_material(), (0, 0, 0))
    else:
        place('ground', ground(mat, ground_half), mat, (0, 0, -0.05))
    return mat


def preview(opt, out_dir, built, textures_dir):
    pdir = os.path.abspath(opt['preview'])
    os.makedirs(pdir, exist_ok=True)
    opt['_textures'] = textures_dir

    # 1. 区画の俯瞰（10 種の混在。配置は grammar の仕事なので、ここは見た目の確認用の格子）
    mat = fresh_scene(opt, 1920, 1080, 900)
    rng = random.Random(stable_seed('preview-city'))
    weights = [('Tower', 0.18), ('Slab', 0.14), ('Court', 0.12), ('StepCourt', 0.08), ('Block', 0.10), ('Terrace', 0.08), ('Campus', 0.08), ('Civic', 0.04), ('Hall', 0.08), ('Works', 0.10)]
    lot, n = 150.0, 7
    for i in range(n):
        for j in range(n):
            x, y = (i - (n - 1) / 2) * lot, (j - (n - 1) / 2) * lot
            u, acc, t = rng.random(), 0.0, weights[-1][0]
            for name, wt in weights:
                acc += wt
                if u < acc:
                    t = name
                    break
            v = rng.randrange(4)
            dist = math.hypot(x + 420, y + 520)
            lod = 0 if dist < 500 else (1 if dist < 800 else 2)
            sh = 0.8 + 0.6 * rng.random()
            sw = 0.8 + 0.35 * rng.random()
            place('b%d_%d' % (i, j), built[(t, v)][lod], mat, (x, y, 0), (sw, sw, sh), rot_z=math.radians(90 * rng.randrange(4)))
    add_camera((-420, -520, 230), (0, 0, 40), 30)
    render_to(opt, os.path.join(pdir, 'preview_city.png'), 1920, 1080)

    # 2. 種ごとの全変種（LOD0）。5 種ずつ 2 枚（行 = 型、列 = 変種）
    for half, names in enumerate((BUILDING_TYPES[:5], BUILDING_TYPES[5:])):
        mat = fresh_scene(opt, 1920, 1300, 900, plain=True)
        for row, t in enumerate(names):
            for v in range(4):
                place('v', built[(t, v)][0], mat, ((v - 1.5) * 150.0, (row - 2) * 135.0, 0))
        if half == 0:
            add_camera((0, -900, 520), (0, -40, 0), 30)
        else:                                                # 低層は近く・低く（壁面が読める高さ）
            add_camera((0, -700, 190), (0, -30, 8), 36)
        render_to(opt, os.path.join(pdir, 'preview_types_%d.png' % (half + 1)), 1920, 1300)

    # 3. 塔と板の LOD の比較
    mat = fresh_scene(opt, 1920, 700, 700, plain=True)
    for i in range(3):
        place('t', built[('Tower', 0)][i], mat, (-420 + i * 150, 0, 0))
        place('s', built[('Slab', 0)][i], mat, (80 + i * 140, 0, 0))
    add_camera((0, -900, 90), (0, 0, 80), 26)
    render_to(opt, os.path.join(pdir, 'preview_lod.png'), 1920, 700)

    # 4. 近景（塔 V2 の足元から）
    mat = fresh_scene(opt, 1920, 1080, 500)
    place('t', built[('Tower', 2)][0], mat, (0, 0, 0))
    place('s', built[('Slab', 2)][0], mat, (130, 40, 0), rot_z=math.radians(90))
    add_camera((-95, -120, 14), (0, 0, 45), 26)
    render_to(opt, os.path.join(pdir, 'preview_street.png'), 1920, 1080)

    # 5. リングの区画とスパイア（実物の 1/100 の大きさのまま並べる）
    mat = fresh_scene(opt, 1920, 1080, 900, plain=True)
    for k in range(5):
        place('ring', built[('RingBay', k % 2)][0], mat, (-300 + k * RING_L, 0, 60))
    place('spire', built[('Spire', 0)][0], mat, (-120, 260, 0))
    place('spire', built[('Spire', 1)][0], mat, (-40, 280, 0))
    for k in range(2):
        place('sub', built[('SubSpire', k)][0], mat, (60 + k * 40, 270, 0))
    add_camera((-330, -260, 50), (-90, 110, 40), 32)
    render_to(opt, os.path.join(pdir, 'preview_mega.png'), 1920, 1080)

    # 6. リングの区画の接写（LOD0・LOD1・LOD2 を並べる）
    mat = fresh_scene(opt, 1920, 700, 900, plain=True)
    for lod in range(3):
        place('ring', built[('RingBay', 1)][lod], mat, (-60 + lod * 60, 0, 12))
    add_camera((-170, -330, 70), (-10, 0, 14), 34)
    render_to(opt, os.path.join(pdir, 'preview_ring.png'), 1920, 700)

    # 7. トリムシート（アルベドと発光を縮小して縦に並べる）
    sheet = []
    for name in ('BaseColor', 'Emission'):
        im = bpy.data.images.load(os.path.join(textures_dir, 'T_AsteriaTrim_%s.png' % name), check_existing=True)
        w, h = im.size
        a = np.array(im.pixels[:], np.float32).reshape(h, w, 4)[..., :3]
        f = max(1, w // 1024)
        a = a[:h // f * f, :w // f * f].reshape(h // f, f, w // f, f, 3).mean(axis=(1, 3))
        sheet.append((np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8))
    write_png(os.path.join(pdir, 'preview_trimsheet.png'), np.concatenate([s[::-1] for s in sheet], axis=0))


# ----------------------------------------------------------------------------------------------
def main():
    opt = parse_args()
    out = os.path.abspath(opt['out'])
    os.makedirs(out, exist_ok=True)
    texture_files = []
    if opt['only'] in (None, 'textures'):
        texture_files = build_textures(out, opt['res'])
    else:
        texture_files = [os.path.join(out, 'Textures', 'T_AsteriaTrim_%s.png' % n) for n in ('BaseColor', 'Normal', 'ORM', 'Emission')]
    built = {}
    if opt['only'] in (None, 'models'):
        entries, built = build_models(out)
        write_manifest(out, texture_files, entries, opt['res'])
        total = sum(l['triangles'] for e in entries for l in e['lods'][:1])
        print('KIT models=%d lod0_triangles=%d' % (len(entries), total))
    if opt['preview']:
        preview(opt, out, built, os.path.join(out, 'Textures'))
    print('KIT done out=%s' % out)


# lookdev.py が import して部品だけを使うため、直接実行したときだけ main を呼ぶ（blender --python は __main__ で実行する）。
if __name__ == '__main__':
    main()
