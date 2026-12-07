# -*- coding: utf-8 -*-
"""
Asteria 夜の通りのキットの静止物（設備・構造・配管・床）。寸法は DevelopmentDocs/Plans/AsteriaStreetKit.md「1.2」。
壁の部品は frame 'wall'（x = 壁の外装の面から通りへの距離 d、y = 部品の基準点からの北への距離 s、z = 床からの高さ）で西の壁の向きに作る
（東の壁は Unity が x を鏡に写す）。段ごとの部分（T1 粗・T2 中・T3 細部）は上の段が下の段を置き換えない（同じ平面に重ねない）。
隠れる面（壁側・床側・他の部材に埋まる面）は作らない。円柱は隠れる端を開く。
"""
import math

from street_kit_geo import (Geo, Part, FIN, vadd, vsub, vmul, vlen, vnorm, rot_x, rot_y, rot_z, FLOOR_EDGE_LIMIT)

WALL_X = 12.5
Z_DUCT_LO, Z_DUCT_HI, Z_CATWALK = 4.6, 8.8, 6.4
Z_SPRING, ARCH_RISE, COLUMN_D = 24.0, 6.0, 0.75
BAY = 24.0


def column():
    p = Part('StructuralColumn', 'structure', 'wall', '構造柱（壁の足元から z=24 まで）', caps={'T1': 60, 'T2': 72, 'T3': 150}, per_bay=2)
    p.walk_boxes = [([0.0, -0.75, 0.0], [1.75, 0.75, 2.3])]
    v = p.variant()
    g = v.geo('Static', 'T1', 'Structure')
    g.bbox((0.15, -0.45, 0.0), (1.35, 0.45, 24.0), 'steel', omit='xzZ')          # 胴
    g.bbox((0.05, -0.75, 0.0), (1.75, 0.75, 0.3), 'dark', omit='xz')             # ベースプレート
    g.bbox((0.05, -0.6, 23.7), (1.45, 0.6, 24.3), 'dark', omit='x')              # 柱頭
    g = v.geo('Static', 'T2', 'Fittings')
    for z in (3.0, 8.0, 13.0, 18.0, 22.0):                                         # 帯 5 本
        g.bbox((0.08, -0.55, z - 0.06), (1.48, 0.55, z + 0.06), 'dark', omit='x')
    for k in (-1, 1):                                                              # 前面のリブ 2 枚（外側の面と前の面）
        s0, s1 = (0.30, 0.38) if k > 0 else (-0.38, -0.30)
        g.bbox((1.325, s0, 0.5), (1.675, s1, 22.5), 'steel', omit='xzZ' + ('y' if k > 0 else 'Y'))
    g = v.geo('Static', 'T3', 'Detail')
    for sy in (-0.62, -0.2, 0.2, 0.62):                                            # 基礎ボルト 4 本（六角）
        g.tube((1.55, sy, 0.3), (1.55, sy, 0.38), 0.05, 6, 'joint', caps=(False, True))
    for z in (1.0, 10.0, 17.0):                                                    # 点検板（縦の線の脇）
        g.bbox((1.36, 0.08, z), (1.40, 0.28, z + 0.6), 'dark', omit='x')
    v.band('line', (1.37, 0.0, 0.5), (1.37, 0.0, 22.5), 'emit_cyan', 0.03, 'Structure', kind='Structure', light=True,
           flow={'axis': 'z', 'periodMeters': 4.0})
    return p


def arch():
    p = Part('ArchRib', 'structure', 'span', '通りを渡るアーチ状のリブ付き梁（1 本。基準点は区画の始点 s = 0、x = 0）', caps={'T1': 560, 'T2': 140, 'T3': 200}, per_bay=1)
    v = p.variant()
    xe = WALL_X - COLUMN_D
    n = 14

    def zf(x): return Z_SPRING + ARCH_RISE * (1 - (x / xe) ** 2)
    xs = [-xe + 2 * xe * i / n for i in range(n + 1)]
    g1 = v.geo('Static', 'T1', 'Structure')
    g2 = v.geo('Static', 'T2', 'Fittings')
    g3 = v.geo('Static', 'T3', 'Detail')
    for i in range(n):
        x0, x1 = xs[i], xs[i + 1]
        z0, z1 = zf(x0), zf(x1)
        ln = math.hypot(x1 - x0, z1 - z0)
        phi = math.atan2(z1 - z0, x1 - x0)
        R = rot_y(-phi)
        mx, mz = (x0 + x1) / 2, (z0 + z1) / 2
        nx, nz = -math.sin(phi), math.cos(phi)
        g1.box((mx, 0.0, mz), (ln + 0.02, 0.30, 0.50), 'steel', omit='xXzZ', rot=R)                                    # 腹板（側面だけ）
        for sg in (1, -1):
            g1.box((mx + nx * 0.29 * sg, 0.0, mz + nz * 0.29 * sg), (ln + 0.02, 1.0, 0.08), 'steel', omit='x', rot=R)  # 上下のフランジ
        g2.box((mx, 0.0, mz), (0.09, 0.88, 0.50), 'dark', omit='zZ', rot=R)                                             # リブ板
        d = (math.cos(phi), 0.0, math.sin(phi))
        c = (mx - nx * 0.36, 0.0, mz - nz * 0.36)
        v.band('arch%d' % i, vsub(c, vmul(d, ln / 2)), vadd(c, vmul(d, ln / 2)), 'emit_cyan', 0.03, 'Structure',
               normal=(-nx, 0.0, -nz))
    for sx in (-1, 1):
        g1.bbox((sx * xe - 0.7, -0.7, Z_SPRING - 0.3), (sx * xe + 0.7, 0.7, Z_SPRING + 0.3), 'dark', omit='z')        # 柱頭の節（柱頭の箱の上）
    for i in range(1, n):                                                                                              # 継ぎ目の添え板（上のフランジの上）
        x = xs[i]
        phi = math.atan2(zf(xs[i + 1]) - zf(xs[i - 1]), xs[i + 1] - xs[i - 1])
        nx, nz = -math.sin(phi), math.cos(phi)
        off = 0.33 + 0.011
        g3.box((x + nx * off, 0.0, zf(x) + nz * off), (0.30, 0.9, 0.02), 'joint', omit='z', rot=rot_y(-phi))
    return p


def bridge():
    p = Part('PipeBridge', 'structure', 'span', '配管橋（基準点は橋の中心 s、x = 0）', caps={'T1': 820, 'T2': 120, 'T3': 80}, per_bay=4 / 27)
    v = p.variant()
    g = v.geo('Static', 'T1', 'Bridges')
    g.tube((-15.5, 0.0, 22.0), (15.5, 0.0, 22.0), 0.9, 24, 'pipe', caps=(False, False))
    g.tube((-15.5, 2.2, 22.6), (15.5, 2.2, 22.6), 0.5, 16, 'metal', caps=(False, False))
    g = v.geo('Static', 'T2', 'Fittings')
    for k in range(7):                                                                                                 # 光の輪 7 本
        x = -12.0 + 4.0 * k
        g.tube((x - 0.06, 0.0, 22.0), (x + 0.06, 0.0, 22.0), 0.95, 10, 'emit_orange', caps=(False, False))
    g = v.geo('Static', 'T3', 'Detail')
    for x in (-9.0, -3.0, 3.0, 9.0):                                                                                  # 主管の受け台
        g.bbox((x - 0.4, -0.3, 20.9), (x + 0.4, 0.3, 21.3), 'dark', omit='Z')
    v.band('line', (-15.5, -0.92, 22.0), (15.5, -0.92, 22.0), 'emit_cyan', 0.03, 'Bridges', kind='Structure', light=True,
           normal=(0.0, 0.0, -1.0), flow={'axis': 'x', 'periodMeters': 7.0})
    return p


def duct_run():
    p = Part('DuctRun', 'pipe', 'run', '壁の導管 2 段とダクトの束（24 m）', caps={'T1': 450, 'T3': 240}, stretch=(0.5, 2.0), per_bay=2)
    v = p.variant()
    g = v.geo('Static', 'T1', 'Pipes')
    for z in (Z_DUCT_LO, Z_DUCT_HI):
        g.tube((0.15, 0.0, z), (0.15, BAY, z), 0.22, 10, 'pipe', caps=(False, False))
    for z in (12.5, 16.0, 19.5):
        g.tube((0.7, 0.0, z), (0.7, BAY, z), 0.5, 12, 'metal', caps=(False, False))
    g = v.geo('Static', 'T3', 'Detail')
    for z in (Z_DUCT_LO, Z_DUCT_HI):
        for s in (3.0, 9.0, 15.0, 21.0):                                                                               # 導管の締め具
            g.tube((0.15, s - 0.05, z), (0.15, s + 0.05, z), 0.25, 10, 'joint', caps=(False, False))
    for z in (12.5, 16.0, 19.5):
        g.tube((0.7, BAY / 2 - 0.06, z), (0.7, BAY / 2 + 0.06, z), 0.54, 12, 'dark', caps=(False, False))              # ダクトの継ぎ目の帯
    v.band('lo', (0.38, 0.0, Z_DUCT_LO), (0.38, BAY, Z_DUCT_LO), 'emit_cyan', 0.025, 'Pipes', kind='WallPipe', light=True,
           flow={'axis': 'y', 'periodMeters': 9.0})
    v.band('hi', (0.38, 0.0, Z_DUCT_HI), (0.38, BAY, Z_DUCT_HI), 'emit_orange', 0.025, 'Pipes', kind='WallPipe', light=True,
           flow={'axis': 'y', 'periodMeters': 14.0})
    return p


def pipe_unit():
    p = Part('PipeUnit', 'pipe', 'wall', '配管の分岐ユニット（縦管・T 継ぎ手・仕切り弁）', caps={'T1': 96, 'T2': 60, 'T3': 160}, per_bay=6)
    v = p.variant()
    g = v.geo('Static', 'T1', 'Pipes')
    g.tube((0.15, 0.0, 0.0), (0.15, 0.0, 26.0), 0.14, 8, 'pipe', caps=(False, True))
    v.band('riser', (0.30, 0.0, 0.0), (0.30, 0.0, 26.0), 'emit_cyan', 0.015, 'Pipes', flow={'axis': 'z', 'periodMeters': 4.0})
    g2 = v.geo('Static', 'T2', 'Fittings')
    g3 = v.geo('Static', 'T3', 'Detail')
    for tag, zd, dy, lamp in (('lo', Z_DUCT_LO, 1.5, 'emit_orange'), ('hi', Z_DUCT_HI, -1.5, 'emit_cyan')):
        g2.bbox((-0.16, -0.31, zd - 0.31), (0.46, 0.31, zd + 0.31), 'steel', omit='xZ')                                  # T 継ぎ手
        g2.tube((0.15, dy - 0.275, zd), (0.15, dy + 0.275, zd), 0.30, 8, 'steel', caps=(False, False))                   # 弁の胴
        for k in (-1, 1):
            g3.tube((0.15, k * 0.42 - 0.04, zd), (0.15, k * 0.42 + 0.04, zd), 0.34, 6, 'dark')                          # フランジ
        g3.tube((0.15, dy, zd + 0.15), (0.15, dy, zd + 0.85), 0.09, 6, 'pipe', caps=(False, True))                       # 弁の軸
        g3.tube((0.15, dy, zd + 0.88), (0.15, dy, zd + 0.92), 0.28, 6, 'dark', caps=(False, True))                       # ハンドル
        g3.bbox((0.37, dy - 0.03, zd + 0.42), (0.43, dy + 0.03, zd + 0.48), lamp, omit='xzZyY')                           # 状態灯
    return p


def expansion_joint():
    p = Part('ExpansionJoint', 'pipe', 'wall', '伸縮継ぎ手（蛇腹）', caps={'T2': 32, 'T3': 120}, per_bay=4)
    v = p.variant()
    g2 = v.geo('Static', 'T2', 'Machines')
    g3 = v.geo('Static', 'T3', 'Detail')
    for zd in (Z_DUCT_LO, Z_DUCT_HI):
        g2.tube((0.15, -0.35, zd), (0.15, 0.35, zd), 0.27, 8, 'dark', caps=(False, False))
        for k in range(4):
            s = -0.27 + 0.18 * k
            g3.tube((0.15, s - 0.025, zd), (0.15, s + 0.025, zd), 0.31, 8, 'steel', caps=(False, False))
    return p


def power_cabinet():
    p = Part('PowerCabinet', 'equipment', 'wall', '動力の箱', caps={'T2': 40, 'T3': 120}, per_bay=4)
    p.walk_boxes = [([0.0, -0.95, 0.0], [1.8, 0.95, 2.3])]
    v = p.variant()
    g = v.geo('Static', 'T2', 'Machines')
    g.bbox((0.6, -0.9, 0.0), (1.8, 0.9, 2.2), 'metal', omit='xzZ')                                                       # 箱
    g.bbox((0.55, -0.95, 2.2), (1.85, 0.95, 2.28), 'dark', omit='x')                                                     # 蓋
    g.tube((1.80, 0.0, 1.32), (1.86, 0.0, 1.32), 0.32, 8, 'dark', caps=(False, True))                                    # 扇風口（x 向き）
    g = v.geo('Static', 'T3', 'Detail')
    for sy, f in ((-0.7, 'emit_cyan'), (-0.58, 'emit_cyan'), (-0.46, 'emit_orange')):                                     # 状態灯 3 個
        g.bbox((1.80, sy - 0.03, 1.98), (1.82, sy + 0.03, 2.02), f, omit='xz')
    g.tube((1.2, 1.02, 0.0), (1.2, 1.02, 2.2), 0.09, 8, 'pipe', caps=(False, True))                                      # 横の管
    for k in range(4):                                                                                                   # 前面のスリット
        g.bbox((1.80, -0.6, 0.30 + 0.12 * k), (1.83, 0.6, 0.34 + 0.12 * k), 'dark', omit='xyY')
    v.band('pipeline', (1.2, 1.11, 0.11), (1.2, 1.11, 2.09), 'emit_cyan', 0.01, 'Detail', normal=(0.0, 1.0, 0.0))
    return p


def vent_tower():
    p = Part('VentTower', 'equipment', 'wall', '排熱・換気塔（z = 26 から）', caps={'T2': 130, 'T3': 150}, per_bay=2)
    v = p.variant()
    z0 = 26.0
    g = v.geo('Static', 'T2', 'Machines')
    g.bbox((0.0, -1.2, z0), (1.5, 1.2, z0 + 4.2), 'steel', omit='xZ')                                                    # 胴
    g.bbox((1.495, -1.0, z0 + 0.4), (1.545, 1.0, z0 + 3.8), 'emit_orange_09', omit='xzZ')                                # 中の発光の面
    for k in range(8):                                                                                                   # ルーバー（通りへ 35° 傾ける）
        zc = z0 + 0.5 + 0.45 * k
        g.box((1.66, 0.0, zc), (0.34, 2.1, 0.05), 'dark', omit='x', rot=rot_y(math.radians(35)))
    g.bbox((0.0, -1.3, z0 + 4.2), (1.7, 1.3, z0 + 4.4), 'dark', omit='x')                                                # 蓋
    g = v.geo('Static', 'T3', 'Detail')
    for k in (-1, 1):                                                                                                    # 排気筒と縁の輪
        g.tube((0.95, k * 0.65, z0 + 4.4), (0.95, k * 0.65, z0 + 6.14), 0.38, 10, 'pipe', caps=(False, False))
        g.tube((0.95, k * 0.65, z0 + 6.14), (0.95, k * 0.65, z0 + 6.2), 0.405, 12, 'emit_orange', caps=(False, True))
    return p


def cargo_gate():
    p = Part('CargoGate', 'equipment', 'wall', '貨物の積み替えゲート（床の積み替え区画の枠を含む）', caps={'T2': 80, 'T3': 200}, per_bay=2)
    p.walk_boxes = [([0.0, -0.9, 0.0], [3.3, 0.9, 2.3]), ([0.0, -2.35, 0.0], [0.7, -2.0, 2.3]), ([0.0, 2.0, 0.0], [0.7, 2.35, 2.3])]
    v = p.variant()
    gw, gh = 4.0, 3.0
    g = v.geo('Static', 'T2', 'Machines')
    g.bbox((0.005, -gw / 2, 0.0), (0.055, gw / 2, gh), 'dark', omit='xyYzZ')                                             # 奥の板
    for k in (-1, 1):
        s0, s1 = (gw / 2, gw / 2 + 0.35) if k > 0 else (-gw / 2 - 0.35, -gw / 2)
        g.bbox((0.0, s0, 0.0), (0.7, s1, gh + 0.4), 'steel', omit='xzZ')                                                 # 柱
    g.bbox((0.0, -gw / 2 - 0.35, gh), (0.7, gw / 2 + 0.35, gh + 0.4), 'steel', omit='xyY')                               # まぐさ
    for k in range(5):                                                                                                   # 巻き上げ扉の板
        zc = gh - 0.1 - 0.2 * k
        g.bbox((0.08, -(gw - 0.1) / 2, zc - 0.085), (0.16, (gw - 0.1) / 2, zc + 0.085), 'dark', omit='xyY')
    g.bbox((0.9, -0.9, 0.0), (3.3, 0.9, 0.45), 'dark', omit='z')                                                          # 受け台
    g.bbox((0.9, -0.9, 0.45), (3.3, 0.9, 0.49), 'metal', omit='z')                                                       # 天板
    g.bbox((1.5, -0.6, 0.49), (2.7, 0.6, 1.29), 'crate', omit='z')                                                       # 貨物
    g = v.geo('Static', 'T3', 'Detail')
    for k in (-1, 1):                                                                                                    # 柱の足の板
        s0, s1 = (gw / 2 - 0.1, gw / 2 + 0.6) if k > 0 else (-gw / 2 - 0.6, -gw / 2 + 0.1)
        g.bbox((0.0, s0, 0.0), (0.9, s1, 0.1), 'dark', omit='xz')
    for sy in (-1.2, 0.0, 1.2):                                                                                          # まぐさの下の取り付け金具
        g.bbox((0.05, sy - 0.1, gh - 0.1), (0.2, sy + 0.1, gh), 'joint', omit='xZ')
    for xc in (1.8, 2.4):                                                                                                # 貨物の帯
        g.bbox((xc - 0.03, -0.62, 0.485), (xc + 0.03, 0.62, 1.31), 'dark', omit='z')
    g.bbox((0.06, -0.5, 1.2), (0.16, 0.5, 1.28), 'joint', omit='xZ')                                                     # 扉の取っ手の台
    v.band('post_l', (0.715, -gw / 2, 0.0), (0.715, -gw / 2, gh), 'emit_orange', 0.02, 'Machines', normal=(1.0, 0.0, 0.0))
    v.band('post_r', (0.715, gw / 2, 0.0), (0.715, gw / 2, gh), 'emit_orange', 0.02, 'Machines', normal=(1.0, 0.0, 0.0))
    v.band('lintel', (0.715, -2.3, 3.2), (0.715, 2.3, 3.2), 'emit_cyan', 0.025, 'Machines', flow={'axis': 'y', 'periodMeters': 9.0})
    v.band('door', (0.17, -1.95, 1.95), (0.17, 1.95, 1.95), 'emit_orange', 0.02, 'Machines')
    v.band('table_l', (0.9, -0.9, 0.495), (3.3, -0.9, 0.495), 'emit_cyan', 0.015, 'Detail', flow={'axis': 'x', 'periodMeters': 7.0})
    v.band('table_r', (0.9, 0.9, 0.495), (3.3, 0.9, 0.495), 'emit_cyan', 0.015, 'Detail', flow={'axis': 'x', 'periodMeters': 7.0})
    v.band('cargo', (1.49, -0.3, 1.15), (1.49, 0.3, 1.15), 'emit_orange', 0.025, 'Detail')
    d0, d1, zw = 0.9, 4.7, 4.6
    v.band('zone_f', (d1, -zw / 2, 0.0), (d1, zw / 2, 0.0), 'emit_orange', 0.05, 'FloorMarks', flat=True, normal=(0.0, 0.0, 1.0))
    v.band('zone_l', (d0, -zw / 2, 0.0), (d1, -zw / 2, 0.0), 'emit_orange', 0.05, 'FloorMarks', flat=True, normal=(0.0, 0.0, 1.0))
    v.band('zone_r', (d0, zw / 2, 0.0), (d1, zw / 2, 0.0), 'emit_orange', 0.05, 'FloorMarks', flat=True, normal=(0.0, 0.0, 1.0))
    return p


def cargo_lift():
    p = Part('CargoLift', 'equipment', 'wall', '昇降リフト', caps={'T2': 60, 'T3': 150}, per_bay=2)
    p.walk_boxes = [([0.0, -1.0, 0.0], [2.2, 1.0, 2.3])]
    v = p.variant()
    rh = 11.0
    g = v.geo('Static', 'T2', 'Machines')
    for k in (-1, 1):
        g.bbox((0.5, k * 0.9 - 0.12, 0.0), (0.74, k * 0.9 + 0.12, rh), 'steel', omit='zZ')                               # レール
    g.bbox((0.25, -1.15, rh), (0.95, 1.15, rh + 0.5), 'dark', omit='x')                                                   # 駆動部
    g.bbox((0.7, -1.0, 2.33), (2.2, 1.0, 2.47), 'grate', omit='')                                                         # 台
    g = v.geo('Static', 'T3', 'Detail')
    for k in (-1, 1):
        g.tube((1.45, k * 0.7, 2.5), (1.45, k * 0.7, rh), 0.03, 4, 'dark', caps=(False, False))                          # ケーブル
        for z in (2.0, 5.0, 8.0, 10.5):                                                                                   # 壁からレールへの腕
            g.bbox((0.0, k * 0.9 - 0.1, z), (0.5, k * 0.9 + 0.1, z + 0.2), 'joint', omit='xX')
    g.bbox((0.9, -0.6, 2.47), (1.9, 0.6, 3.27), 'crate', omit='z')                                                        # 貨物
    v.band('rail_l', (0.75, -0.9, 0.0), (0.75, -0.9, rh), 'emit_cyan', 0.02, 'Machines', flow={'axis': 'z', 'periodMeters': 4.0})
    v.band('rail_r', (0.75, 0.9, 0.0), (0.75, 0.9, rh), 'emit_cyan', 0.02, 'Machines', flow={'axis': 'z', 'periodMeters': 4.0})
    v.band('head', (0.96, -1.05, rh + 0.25), (0.96, 1.05, rh + 0.25), 'emit_cyan', 0.025, 'Machines')
    v.band('deck', (2.215, -0.95, 2.4), (2.215, 0.95, 2.4), 'emit_orange', 0.02, 'Machines')
    return p


def charging_dock():
    p = Part('ChargingDock', 'equipment', 'wall', '充電・待機ドック（1 基。幅 1.5・奥行 1.15・高さ 0.9）', caps={'T2': 36, 'T3': 40}, per_bay=8)
    p.walk_boxes = [([0.0, -0.75, 0.0], [1.162, 0.75, 0.935])]
    v = p.variant()
    W, D, H, t = 1.5, 1.15, 0.9, 0.07
    g = v.geo('Static', 'T2', 'Machines')
    g.bbox((0.0, -W / 2, 0.0), (0.04, W / 2, H), 'dark', omit='xyYzZ')                                                    # 奥の板
    g.bbox((0.0, -W / 2, 0.865), (D, W / 2, 0.935), 'steel', omit='xyY')                                                  # 天板
    for k in (-1, 1):
        s0, s1 = (W / 2 - t, W / 2) if k > 0 else (-W / 2, -W / 2 + t)
        g.bbox((0.0, s0, 0.0), (D, s1, H), 'steel', omit='xzZ')                                                           # 側板
    g.tube((0.30, 0.0, 0.97), (0.30, 0.0, 4.67), 0.05, 6, 'pipe', caps=(False, True))                                      # 給電の管
    g = v.geo('Static', 'T3', 'Detail')
    g.tube((0.62, 0.0, 0.001), (0.62, 0.0, 0.021), 0.5, 12, 'emit_cyan_055', caps=(False, True))                           # 床の円
    g.bbox((0.125, -0.625, 0.84), (1.125, 0.625, 0.86), 'emit_cyan_02', omit='xXyYZ')                                      # 天井の面の光（下の面だけ）
    fl = 0.0175
    v.band('edge_l', (1.162, -0.70, 0.03), (1.162, -0.70, 0.87), 'emit_cyan', fl, 'Detail', tier=3)
    v.band('edge_r', (1.162, 0.70, 0.03), (1.162, 0.70, 0.87), 'emit_cyan', fl, 'Detail', tier=3)
    v.band('edge_top', (1.162, -0.70, 0.84), (1.162, 0.70, 0.84), 'emit_cyan', fl, 'Detail')
    v.band('edge_floor', (1.162, -0.70, 0.0), (1.162, 0.70, 0.0), 'emit_cyan', fl, 'Detail', flat=True, normal=(0.0, 0.0, 1.0))
    v.band('feed', (0.05, -0.25, 0.45), (0.05, 0.25, 0.45), 'emit_orange', 0.025, 'Detail')
    v.band('conduit', (0.355, 0.0, 0.97), (0.355, 0.0, 4.67), 'emit_cyan', 0.015, 'Detail', flow={'axis': 'z', 'periodMeters': 4.0})
    p.anchors.append({'name': 'dockedDisc', 'position': [0.62, 0.0, 0.03], 'forward': [1.0, 0.0, 0.0]})
    return p


def catwalk():
    p = Part('CatwalkSegment', 'structure', 'run', 'キャットウォークの区間（24 m）', caps={'T2': 30, 'T3': 200}, stretch=(0.5, 2.0), per_bay=2)
    v = p.variant()
    g = v.geo('Static', 'T2', 'Catwalk')
    g.bbox((0.25, 0.0, 6.34), (1.85, BAY, 6.46), 'grate', omit='xyY')                                                      # 床板
    g = v.geo('Static', 'T3', 'Detail')
    g.bbox((1.81, 0.0, 7.38), (1.85, BAY, 7.42), 'pipe', omit='yY')                                                        # 手すり
    g.bbox((1.81, 0.0, 6.88), (1.85, BAY, 6.92), 'pipe', omit='yY')                                                        # 中桟
    for k in range(10):                                                                                                    # 支柱
        s = 1.2 + 2.4 * k
        g.bbox((1.81, s - 0.02, 6.46), (1.85, s + 0.02, 7.38), 'pipe', omit='zZ')
    g.bbox((1.84, 0.0, 6.46), (1.86, BAY, 6.56), 'dark', omit='xyYz')                                                      # 幅木
    v.band('edge', (1.83, 0.0, 6.38), (1.83, BAY, 6.38), 'emit_orange', 0.025, 'Catwalk', kind='CatwalkEdge', light=True)
    return p


def rail_beam():
    p = Part('RailBeam', 'structure', 'run', '高架の軌道の梁（24 m。x 中心 −6.5）', caps={'T2': 30, 'T3': 40}, stretch=(0.5, 2.0), per_bay=1)
    v = p.variant()
    g = v.geo('Static', 'T2', 'Rail')
    g.bbox((-7.6, 0.0, 15.4), (-5.4, BAY, 16.6), 'metal', omit='yY')
    g = v.geo('Static', 'T3', 'Detail')
    for xr in (-7.1, -5.9):
        g.bbox((xr - 0.075, 0.0, 16.6), (xr + 0.075, BAY, 16.72), 'steel', omit='zyY')
    v.band('line', (-5.38, 0.0, 15.6), (-5.38, BAY, 15.6), 'emit_cyan', 0.03, 'Rail', kind='WallPipe', light=True, flow={'axis': 'y', 'periodMeters': 9.0})
    return p


def rail_bracket():
    p = Part('RailBracket', 'structure', 'wall', '軌道の腕木（西の壁から。基準点は腕木の中心 s）', caps={'T2': 12, 'T3': 30}, per_bay=1)
    v = p.variant()
    g = v.geo('Static', 'T2', 'Rail')
    g.bbox((0.0, -0.4, 16.55), (4.9, 0.4, 17.45), 'metal', omit='xX')
    g = v.geo('Static', 'T3', 'Detail')
    g.beam((0.3, 0.0, 14.8), (4.6, 0.0, 16.5), 0.25, 0.25, 'joint', omit='xX')
    return p


def wall_gutter():
    p = Part('WallGutter', 'floor', 'run', '壁際の縦の排水溝（24 m）', caps={'T2': 20}, stretch=(0.5, 2.0), per_bay=2)
    v = p.variant()
    g = v.geo('Static', 'T2', 'FloorMarks', limit=FLOOR_EDGE_LIMIT)
    g.bbox((0.175, 0.0, 0.0), (0.525, BAY, 0.012), 'dark', omit='xXyYz')
    return p


def drain_trench():
    p = Part('DrainTrench', 'floor', 'span', '横断排水溝（基準点は区画の始点 s = 0、x = 0）', caps={'T2': 12, 'T3': 80}, per_bay=1)
    v = p.variant()
    g = v.geo('Static', 'T2', 'FloorMarks', limit=FLOOR_EDGE_LIMIT)
    g.bbox((-11.0, -0.25, 0.0), (11.0, 0.25, 0.012), 'dark', omit='xXyYz')
    g = v.geo('Static', 'T3', 'Detail', limit=FLOOR_EDGE_LIMIT)
    for k in range(27):
        x = -10.6 + 0.8 * k
        g.bbox((x - 0.05, -0.23, 0.0), (x + 0.05, 0.23, 0.02), 'grate', omit='xXyYz')
    return p


def floor_hatch():
    p = Part('FloorHatch', 'floor', 'span', '床の点検ハッチ（基準点はハッチの中心）', caps={'T2': 12, 'T3': 40}, per_bay=2)
    v = p.variant()
    g = v.geo('Static', 'T2', 'FloorMarks', limit=FLOOR_EDGE_LIMIT)
    g.bbox((-0.65, -0.65, 0.0), (0.65, 0.65, 0.024), 'metal', omit='z')
    g = v.geo('Static', 'T3', 'Detail', limit=FLOOR_EDGE_LIMIT)
    g.bbox((-0.75, -0.75, 0.0), (0.75, 0.75, 0.014), 'grate', omit='z')
    g.bbox((-0.25, -0.05, 0.0), (0.25, 0.05, 0.03), 'dark', omit='z')
    g.bbox((-0.6, -0.695, 0.011), (0.6, -0.665, 0.021), 'emit_cyan', omit='zyY')
    return p


def arm_track():
    p = Part('HangingArmTrack', 'equipment', 'wall', '吊りアームのレールと腕木（区画 3・6・9 の +20）', caps={'T2': 24, 'T3': 40}, per_bay=3 / 27)
    v = p.variant()
    g = v.geo('Static', 'T2', 'Machines')
    g.bbox((1.35, -2.0, 13.75), (1.65, 2.0, 14.05), 'metal', omit='yY')
    for k in (-1, 1):
        s0, s1 = (1.5, 1.7) if k > 0 else (-1.7, -1.5)
        g.bbox((0.0, s0, 13.75), (1.5, s1, 14.05), 'metal', omit='xX')
    g = v.geo('Static', 'T3', 'Detail')
    g.add([(1.35, -2.0, 13.75), (1.35, -2.0, 14.05), (1.65, -2.0, 14.05), (1.65, -2.0, 13.75)], (0.0, -1.0, 0.0), 'dark')     # レールの端の蓋
    g.add([(1.35, 2.0, 13.75), (1.35, 2.0, 14.05), (1.65, 2.0, 14.05), (1.65, 2.0, 13.75)], (0.0, 1.0, 0.0), 'dark')
    for k in (-1, 1):
        for dx in (0.4, 1.1):
            g.bbox((dx - 0.05, k * 1.6 - 0.05, 13.70), (dx + 0.05, k * 1.6 + 0.05, 13.75), 'joint', omit='xXZ')
    p.anchors.append({'name': 'armHang', 'position': [1.5, 0.0, 13.75], 'forward': [1.0, 0.0, 0.0]})
    return p


def axis_probe():
    p = Part('AxisProbe', 'verification', 'span', '軸の検査用（配置しない）。x に 1 m（赤）・y に 2 m（青）・z に 3 m（橙）の角柱', caps={'T1': 36}, per_bay=0)
    v = p.variant()
    g = v.geo('Static', 'T1', 'Structure')
    g.bbox((0.0, -0.05, -0.05), (1.0, 0.05, 0.05), 'emit_red')
    g.bbox((-0.05, 0.0, -0.05), (0.05, 2.0, 0.05), 'emit_cyan')
    g.bbox((-0.05, -0.05, 0.0), (0.05, 0.05, 3.0), 'emit_orange')
    return p


STATIC_BUILDERS = [duct_run, pipe_unit, expansion_joint, column, arch, bridge, power_cabinet, vent_tower, cargo_gate, cargo_lift,
                   charging_dock, catwalk, rail_beam, rail_bracket, wall_gutter, drain_trench, floor_hatch, arm_track, axis_probe]
