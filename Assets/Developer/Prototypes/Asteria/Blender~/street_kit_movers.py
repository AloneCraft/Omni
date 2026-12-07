# -*- coding: utf-8 -*-
"""
Asteria 夜の通りのキットの動くもの・作業用アンドロイド・工業用の歩行機（すべて自作。Fab・人間・看板・自動車は使わない）。
mover の枠: x = 右、y = 前、z = 上、原点 = 接地の中心（飛ぶものは胴の中心、吊るものはつり元、壁のものは壁との接点で z = 壁の法線）。
スキンは使わない。動く部分は別メッシュ（piece）で、軸は Variant.moving に書く。LOD は Shape（目の窓の中）・Far（窓の外の段 3）・Glow（段 2。発光の部分だけ）。
"""
import math

from street_kit_geo import (Geo, Part, vadd, vsub, vmul, vnorm, rot_x, rot_y, rot_z, mat_apply)


def _motion(**kw):
    base = {'type': '', 'count': 0, 'speedMin': 0.0, 'speedMax': 0.0, 'amplitudeMeters': 0.0, 'amplitudeDegrees': 0.0,
            'periodSeconds': 0.0, 'stopSeconds': 0.0, 'heightMin': 0.0, 'heightMax': 0.0, 'radius': 0.0}
    base.update(kw)
    return base


def disc_bot():
    p = Part('DiscBot', 'mover', 'mover', '円盤の清掃・点検ロボット（直径 0.9 m）', caps={'Shape': 600, 'Far': 80, 'Glow': 200})
    v = p.variant()
    v.root_motion = _motion(type='loop', count=12, speedMin=0.5, speedMax=0.5)
    g = v.geo('Body', 'Shape', 'Movers')
    g.tube((0, 0, 0.04), (0, 0, 0.20), 0.45, 24, 'body', caps=(False, True))
    g.tube((0, 0, 0.0775), (0, 0, 0.1025), 0.455, 24, 'emit_cyan', caps=(False, False))
    g.tube((0, 0, 0.20), (0, 0, 0.24), 0.30, 20, 'dark', caps=(False, True))
    g.tube((0, 0.15, 0.22), (0, 0.15, 0.32), 0.08, 8, 'emit_eye', caps=(False, True))
    for sx in (-1, 1):
        g.tube((0.30 * sx, 0.33, 0.03), (0.30 * sx, 0.33, 0.05), 0.10, 10, 'emit_orange', caps=(False, True))
    g = v.geo('Body', 'Far', 'Movers')
    g.tube((0, 0, 0.04), (0, 0, 0.24), 0.45, 12, 'body', caps=(False, True))
    g.tube((0, 0, 0.0775), (0, 0, 0.1025), 0.455, 12, 'emit_cyan', caps=(False, False))
    g = v.geo('Body', 'Glow', 'Movers')
    g.tube((0, 0, 0.0775), (0, 0, 0.1025), 0.455, 24, 'emit_cyan', caps=(False, False))
    g.tube((0, 0.15, 0.22), (0, 0.15, 0.32), 0.08, 8, 'emit_eye', caps=(False, True))
    for sx in (-1, 1):
        g.tube((0.30 * sx, 0.33, 0.03), (0.30 * sx, 0.33, 0.05), 0.10, 10, 'emit_orange', caps=(False, True))
    return p


def cargo_bot():
    p = Part('CargoBot', 'mover', 'mover', '搬送ロボット（V0〜V2 = 荷の高さ 0.9・1.15・1.4）', caps={'Shape': 1200, 'Far': 120, 'Glow': 200})
    for name, h, fin in (('V0', 0.9, 'crate'), ('V1', 1.15, 'metal'), ('V2', 1.4, 'crate')):
        v = p.variant(name)
        v.root_motion = _motion(type='followGuide', count=5, speedMin=1.5, speedMax=1.5)
        g = v.geo('Body', 'Shape', 'Movers')
        g.bbox((-0.75, -1.2, 0.06), (0.75, 1.2, 0.38), 'vehicle', omit='z')
        g.bbox((-0.78, -1.23, 0.04), (0.78, 1.23, 0.10), 'dark', omit='z')
        g.bbox((-0.6, -1.0, 0.02), (0.6, 1.0, 0.04), 'emit_cyan_055', omit='xXyYZ')
        g.bbox((-0.65, -1.05, 0.38), (0.65, 1.05, 0.38 + h), fin, omit='z')
        for yc in (-0.5, 0.5):                                              # 荷の帯
            g.bbox((-0.67, yc - 0.03, 0.38), (0.67, yc + 0.03, 0.38 + h + 0.01), 'dark', omit='z')
        for sx in (-1, 1):                                                  # 四隅の車輪覆い
            for sy in (-1, 1):
                g.bbox((sx * 0.75 - 0.05 if sx > 0 else -0.8, sy * 0.95 - 0.2 if sy > 0 else -1.15, 0.06),
                       (0.8 if sx > 0 else sx * 0.75 + 0.05, 1.15 if sy > 0 else sy * 0.95 + 0.2, 0.30), 'dark', omit='z')
        g = v.geo('Body', 'Far', 'Movers')
        g.bbox((-0.75, -1.2, 0.04), (0.75, 1.2, 0.38), 'vehicle', omit='z')
        g.bbox((-0.65, -1.05, 0.38), (0.65, 1.05, 0.38 + h), fin, omit='z')
        g = v.geo('Body', 'Glow', 'Movers')
        g.bbox((-0.6, -1.0, 0.02), (0.6, 1.0, 0.04), 'emit_cyan_055', omit='xXyYZ')
        for sx in (-1, 1):
            v.band('strip%s' % ('r' if sx > 0 else 'l'), (0.76 * sx, -1.1, 0.26), (0.76 * sx, 1.1, 0.26), 'emit_cyan', 0.02, 'Movers',
                   normal=(float(sx), 0.0, 0.0), piece='Body', flow={'axis': 'y', 'periodMeters': 9.0})
        v.band('lamp', (-0.64, 1.22, 0.28), (0.64, 1.22, 0.28), 'emit_white', 0.03, 'Movers', kind='Mover', light=True, normal=(0.0, 1.0, 0.0), piece='Body')
        v.band('tag', (0.66, -0.8, 0.38 + 0.8 * h), (0.66, -0.4, 0.38 + 0.8 * h), 'emit_orange', 0.03, 'Movers', piece='Body')
    return p


def container_car():
    p = Part('ContainerCar', 'mover', 'mover', '軌道のコンテナ車（1 両。原点は梁の上面の中心）', caps={'Shape': 800, 'Far': 80})
    v = p.variant()
    v.root_motion = _motion(type='shuttle', count=5, speedMin=10.0, speedMax=10.0, stopSeconds=10.0)
    g = v.geo('Body', 'Shape', 'Movers')
    for sy in (-3.0, 3.0):                                                   # 台車
        g.bbox((-1.0, sy - 0.6, 0.0), (1.0, sy + 0.6, 0.1), 'vehicle', omit='z')
    g.bbox((-1.3, -4.5, 0.1), (1.3, 4.5, 2.7), 'vehicle')
    for sx in (-1, 1):                                                       # 側面の縦のリブと扉の凹み
        inner = 'x' if sx > 0 else 'X'
        x0, x1 = (1.3, 1.35) if sx > 0 else (-1.35, -1.3)
        for k in range(7):
            yc = -3.6 + 1.2 * k
            g.bbox((x0, yc - 0.05, 0.4), (x1, yc + 0.05, 2.5), 'dark', omit=inner)
        x0, x1 = (1.3, 1.33) if sx > 0 else (-1.33, -1.3)
        g.bbox((x0, -1.0, 0.5), (x1, 1.0, 2.1), 'metal', omit=inner)
    g.bbox((-0.8, 4.5, 0.9), (0.8, 4.9, 1.5), 'dark', omit='y')               # 連結器
    g.bbox((-0.8, -4.9, 0.9), (0.8, -4.5, 1.5), 'dark', omit='Y')
    g.bbox((-0.5, -2.0, 2.7), (0.5, 2.0, 2.85), 'metal', omit='z')            # 屋根の機器
    g = v.geo('Body', 'Far', 'Movers')
    g.bbox((-1.3, -4.5, 0.1), (1.3, 4.5, 2.7), 'vehicle')
    for sy in (-3.0, 3.0):
        g.bbox((-1.0, sy - 0.6, 0.0), (1.0, sy + 0.6, 0.1), 'vehicle', omit='z')
    v.band('side_e', (1.31, -4.3, 0.3), (1.31, 4.3, 0.3), 'emit_orange', 0.025, 'Movers', kind='Mover', light=True, normal=(1.0, 0.0, 0.0), piece='Body')
    v.band('side_w', (-1.31, -4.3, 0.3), (-1.31, 4.3, 0.3), 'emit_orange', 0.025, 'Movers', normal=(-1.0, 0.0, 0.0), piece='Body')
    return p


def drone():
    p = Part('Drone', 'mover', 'mover', 'ドローン（原点は胴の中心。一様の拡大 1.0〜1.6）', caps={'Shape': 1500, 'Far': 150, 'Glow': 200}, stretch=(1.0, 1.6))
    v = p.variant()
    v.root_motion = _motion(type='ellipse', count=6, speedMin=3.0, speedMax=6.0, heightMin=34.0, heightMax=62.0, radius=60.0)
    g = v.geo('Body', 'Shape', 'Movers')
    g.bbox((-1.5, -2.5, -0.5), (1.5, 2.5, 0.5), 'vehicle')
    for sx in (-1, 1):
        for sy in (-1, 1):
            g.beam((sx * 1.3, sy * 1.8, 0.1), (sx * 2.0, sy * 2.2, 0.3), 0.2, 0.15, 'dark', omit='xX')
            c = (2.0 * sx, 2.2 * sy, 0.3)
            g.tube((c[0], c[1], 0.24), (c[0], c[1], 0.36), 0.9, 16, 'dark')
            for k in range(3):                                               # 羽根の形
                a = math.radians(60 * k + (20 if sx * sy > 0 else 0))
                g.box((c[0], c[1], 0.38), (1.7, 0.15, 0.04), 'metal', omit='z', rot=rot_z(a))
            g.tube((c[0], c[1], 0.365), (c[0], c[1], 0.395), 0.95, 16, 'emit_cyan', caps=(False, False))
    g.bbox((-0.15, 2.25, 0.225), (0.15, 2.55, 0.375), 'emit_red')
    g.bbox((-0.8, -1.5, -0.535), (0.8, 1.5, -0.505), 'emit_white', omit='xXyYZ')
    g = v.geo('Body', 'Far', 'Movers')
    g.bbox((-1.5, -2.5, -0.5), (1.5, 2.5, 0.5), 'vehicle')
    for sx in (-1, 1):
        for sy in (-1, 1):
            g.tube((2.0 * sx, 2.2 * sy, 0.24), (2.0 * sx, 2.2 * sy, 0.36), 0.9, 8, 'dark')
    g = v.geo('Body', 'Glow', 'Movers')
    for sx in (-1, 1):
        for sy in (-1, 1):
            g.tube((2.0 * sx, 2.2 * sy, 0.365), (2.0 * sx, 2.2 * sy, 0.395), 0.95, 16, 'emit_cyan', caps=(False, False))
    g.bbox((-0.15, 2.25, 0.225), (0.15, 2.55, 0.375), 'emit_red')
    g.bbox((-0.8, -1.5, -0.535), (0.8, 1.5, -0.505), 'emit_white', omit='xXyYZ')
    return p


def hanging_arm():
    p = Part('HangingArm', 'mover', 'mover', '吊りアーム（原点は台車の上面の中心＝つり元 z = 13.75）。Swing が振れる', caps={'Shape': 1500, 'Far': 150, 'Glow': 200})
    v = p.variant()
    v.root_motion = _motion(type='hangingArm', count=3)
    v.moving.append({'piece': 'Swing', 'parent': 'Base', 'pivot': [0.0, 0.0, -0.5], 'axis': [0.0, 0.0, 1.0],
                     'motion': _motion(type='oscillateRotate', amplitudeDegrees=35.0, periodSeconds=7.0)})
    g = v.geo('Base', 'Shape', 'Movers')
    g.bbox((-0.5, -0.7, -0.5), (0.5, 0.7, 0.0), 'metal', omit='Z')
    for sy in (-0.4, 0.4):                                                   # 台車の車輪台
        g.bbox((-0.55, sy - 0.15, -0.2), (0.55, sy + 0.15, -0.05), 'dark', omit='xX')
    g = v.geo('Swing', 'Shape', 'Movers')
    g.tube((0, 0, -1.0), (0, 0, -0.5), 0.35, 20, 'crate', caps=(True, False))
    g.bbox((-0.16, 0.24, -3.4), (0.16, 0.56, -1.0), 'crate', omit='Z')
    g.tube((-0.225, 0.4, -3.4), (0.225, 0.4, -3.4), 0.24, 12, 'dark')
    g.bbox((-0.12, 0.4, -3.52), (0.12, 2.56, -3.28), 'crate', omit='yY')
    g.tube((0, 2.56, -3.8), (0, 2.56, -3.4), 0.14, 10, 'dark')
    g.bbox((-0.03, 2.53, -3.88), (0.03, 2.59, -3.82), 'emit_white')
    g = v.geo('Base', 'Far', 'Movers')
    g.bbox((-0.5, -0.7, -0.5), (0.5, 0.7, 0.0), 'metal', omit='Z')
    g = v.geo('Swing', 'Far', 'Movers')
    g.bbox((-0.16, 0.24, -3.4), (0.16, 0.56, -1.0), 'crate', omit='Z')
    g.bbox((-0.12, 0.4, -3.52), (0.12, 2.56, -3.28), 'crate', omit='yY')
    g = v.geo('Swing', 'Glow', 'Movers')
    g.bbox((-0.03, 2.53, -3.88), (0.03, 2.59, -3.82), 'emit_white')
    return p


def wall_crawler():
    p = Part('WallCrawler', 'mover', 'mover', '壁を這う多脚の点検機（原点は壁との接点、z は壁の法線）', caps={'Shape': 1200, 'Far': 120, 'Glow': 200})
    v = p.variant()
    v.root_motion = _motion(type='slideOscillate', count=5, speedMin=0.15, speedMax=0.15, amplitudeMeters=3.0, stopSeconds=4.0)
    g = v.geo('Body', 'Shape', 'Movers')
    g.tube((0, 0, 0.20), (0, 0, 0.50), 0.55, 24, 'vehicle')
    g.tube((0, -0.1, 0.46), (0, -0.1, 0.64), 0.35, 20, 'dark', caps=(False, True))
    for k in range(4):
        g.bbox((-0.145 + 0.08 * k, 0.535, 0.40), (-0.095 + 0.08 * k, 0.565, 0.44), 'emit_red', omit='yz')
    gl = v.geo('Body', 'Glow', 'Movers')
    gf = v.geo('Body', 'Far', 'Movers')
    for k in range(4):
        gl.bbox((-0.145 + 0.08 * k, 0.535, 0.40), (-0.095 + 0.08 * k, 0.565, 0.44), 'emit_red', omit='yz')
    for k in range(8):
        a = math.radians(22.5 + 45 * k)
        dx, dy = math.cos(a), math.sin(a)
        hip = (dx * 0.5, dy * 0.5, 0.38)
        knee = (dx * 0.85, dy * 0.85, 0.55)
        foot = (dx * 1.05, dy * 1.05, 0.08)
        g.tube(hip, knee, 0.025, 5, 'pipe', caps=(False, False))
        g.tube(knee, foot, 0.025, 5, 'pipe', caps=(False, False))
        g.sphere(knee, 0.035, 3, 6, 'joint')
        for gg in (g, gl):
            gg.bbox((dx * 1.05 - 0.03, dy * 1.05 - 0.03, 0.02), (dx * 1.05 + 0.03, dy * 1.05 + 0.03, 0.08), 'emit_cyan', omit='z')
    gf.tube((0, 0, 0.20), (0, 0, 0.50), 0.55, 10, 'vehicle')
    gf.tube((0, -0.1, 0.46), (0, -0.1, 0.64), 0.35, 8, 'dark', caps=(False, True))
    return p


# ---------------------------------------------------------------- 作業用アンドロイド
def _android_upper(g, pose):
    """上半身（腰 z = 0.99 から上）。神経質な人の意匠（顔・衣服）は付けない作業機械。"""
    g.bbox((-0.21, -0.13, 0.99), (0.21, 0.13, 1.45), 'body')                                          # 胴
    g.bbox((-0.15, 0.12, 1.21), (0.15, 0.16, 1.39), 'dark', omit='y')                                  # 胸板
    g.bbox((-0.05, 0.155, 1.28), (0.05, 0.175, 1.32), 'emit_cyan', omit='y')                           # 胸の核
    g.tube((0, 0, 1.42), (0, 0, 1.52), 0.05, 8, 'joint', caps=(False, False))                          # 首
    g.tube((0, 0, 1.47), (0, 0, 1.69), 0.12, 12, 'body')                                                # 頭
    g.bbox((-0.09, 0.105, 1.5775), (0.09, 0.135, 1.6225), 'emit_eye', omit='y')                        # 目の帯
    g.tube((0.07, -0.03, 1.68), (0.07, -0.03, 1.86), 0.008, 4, 'pipe', caps=(False, False))             # アンテナ
    g.bbox((0.0575, -0.0425, 1.8475), (0.0825, -0.0175, 1.8725), 'emit_red')
    g.bbox((-0.15, -0.26, 1.09), (0.15, -0.12, 1.43), 'dark', omit='Y')                                # 背の箱
    g.bbox((0.15, -0.20, 1.13), (0.17, -0.18, 1.39), 'emit_cyan', omit='x')                            # 背の縦の帯
    for sx in (-1, 1):
        g.sphere((0.25 * sx, 0, 1.42), 0.08, 3, 8, 'joint')                                              # 肩
        g.bbox((0.215 * sx - 0.06, -0.11, 1.35), (0.215 * sx + 0.06, 0.11, 1.455), 'body')              # 肩当て（肩の外側を覆う。胴の上面より上へ出ない）


def _limb(g, pts, r, fin, seg=8, joint=True, hand=True):
    for a, b in zip(pts[:-1], pts[1:]):
        g.tube(a, b, r, seg, fin, caps=(False, False))
    if joint:
        for q in pts[1:-1]:
            g.sphere(q, r * 1.15, 3, 8, fin)
    if hand:
        e = pts[-1]
        g.bbox((e[0] - 0.03, e[1] - 0.03, e[2] - 0.07), (e[0] + 0.03, e[1] + 0.05, e[2] + 0.01), 'dark')


def _android(pose):
    g = Geo()
    # 下半身
    for sx in (-1, 1):
        x = 0.10 * sx
        g.bbox((x - 0.05, -0.07, 0.0), (x + 0.05, 0.15, 0.06), 'dark', omit='z')                      # 足
        g.tube((x, 0.0, 0.06), (x, 0.0, 0.45), 0.05, 8, 'body', caps=(False, False))                   # すね
        g.sphere((x, 0.0, 0.45), 0.065, 3, 8, 'joint')                                                  # 膝
        g.tube((x, 0.0, 0.45), (x, 0.0, 0.87), 0.06, 8, 'body', caps=(False, False))                   # もも（すねと同じ仕上げ。膝だけ暗い）
    g.bbox((-0.17, -0.11, 0.84), (0.17, 0.11, 1.00), 'body')                                            # 腰
    up = Geo()
    _android_upper(up, pose)
    arm_r = 0.045
    if pose == 'Stand':
        for sx in (-1, 1):
            _limb(up, [(0.27 * sx, 0.0, 1.40), (0.27 * sx, 0.03, 1.15), (0.27 * sx, 0.09, 0.93)], arm_r, 'joint')
    elif pose == 'Carry':
        for sx in (-1, 1):
            _limb(up, [(0.27 * sx, 0.0, 1.40), (0.28 * sx, 0.13, 1.16), (0.20 * sx, 0.31, 1.05)], arm_r, 'joint', hand=False)
        up.bbox((-0.23, 0.19, 0.90), (0.23, 0.53, 1.20), 'crate')
    else:   # Inspect: 左腕は下ろし、右腕を前へ伸ばす
        _limb(up, [(-0.27, 0.0, 1.40), (-0.27, 0.03, 1.15), (-0.27, 0.09, 0.93)], arm_r, 'joint')
        _limb(up, [(0.27, 0.0, 1.40), (0.31, 0.22, 1.30), (0.30, 0.52, 1.25)], arm_r, 'joint')
    if pose == 'Inspect':
        R = rot_x(math.radians(-25))
        P = (0.0, 0.0, 0.99)
        g.append(up, rot=R, t=vsub(P, mat_apply(R, P)))
    else:
        g.append(up)
    return g, up


def _android_far():
    g = Geo()
    g.bbox((-0.21, -0.13, 0.84), (0.21, 0.13, 1.45), 'body', omit='z')
    g.tube((0, 0, 1.47), (0, 0, 1.69), 0.12, 8, 'body')
    for sx in (-1, 1):
        g.tube((0.10 * sx, 0.0, 0.0), (0.10 * sx, 0.0, 0.87), 0.06, 5, 'body', caps=(False, False))
        g.tube((0.27 * sx, 0.0, 1.40), (0.27 * sx, 0.06, 0.93), 0.045, 4, 'joint', caps=(False, False))
    return g


def work_android():
    p = Part('WorkAndroid', 'android', 'mover', '作業用アンドロイド（自作。Stand・Carry・Inspect。知能の低い作業機械）', caps={'Shape': 3000, 'Far': 300, 'Glow': 200})
    for pose in ('Stand', 'Carry', 'Inspect'):
        v = p.variant(pose)
        v.root_motion = _motion(type='yawSway', count=6, amplitudeDegrees=10.0, periodSeconds=8.0)
        shape, up = _android(pose)
        g = v.geo('Body', 'Shape', 'Movers')
        g.append(shape)
        g = v.geo('Body', 'Far', 'Movers')
        g.append(_android_far())
        # 発光の部分だけ（Glow）
        gl = v.geo('Body', 'Glow', 'Movers')
        glow = Geo()
        glow.bbox((-0.05, 0.155, 1.28), (0.05, 0.175, 1.32), 'emit_cyan', omit='y')
        glow.bbox((-0.09, 0.105, 1.5775), (0.09, 0.135, 1.6225), 'emit_eye', omit='y')
        glow.bbox((0.0575, -0.0425, 1.8475), (0.0825, -0.0175, 1.8725), 'emit_red')
        glow.bbox((0.15, -0.20, 1.13), (0.17, -0.18, 1.39), 'emit_cyan', omit='x')
        if pose == 'Inspect':
            R = rot_x(math.radians(-25)); P = (0.0, 0.0, 0.99)
            gl.append(glow, rot=R, t=vsub(P, mat_apply(R, P)))
        else:
            gl.append(glow)
        if pose == 'Carry':
            v.band('cargo', (-0.15, 0.535, 1.10), (0.15, 0.535, 1.10), 'emit_orange', 0.015, 'Movers', normal=(0.0, 1.0, 0.0), piece='Body')
    return p


# ---------------------------------------------------------------- 工業用の歩行機
def industrial_walker():
    p = Part('IndustrialWalker', 'walker', 'mover', '工業用の歩行機（自作。高さ 3.7、外形 2.4 × 2.8）。Legs は静止、Torso が軸 (0,0,1.9) で振れる', caps={'Shape': 12000, 'Far': 1200, 'Glow': 200})
    v = p.variant()
    v.root_motion = _motion(type='industrialWalker', count=2)
    v.moving.append({'piece': 'Torso', 'parent': 'Legs', 'pivot': [0.0, 0.0, 1.9], 'axis': [0.0, 0.0, 1.0],
                     'motion': _motion(type='oscillateRotate', amplitudeDegrees=15.0, periodSeconds=14.0)})
    g = v.geo('Legs', 'Shape', 'Movers')
    gf = v.geo('Legs', 'Far', 'Movers')
    for sx in (-1, 1):
        H = (sx * 0.7, 0.0, 1.9)
        K = (sx * 0.78, 0.55, 1.15)
        A = (sx * 0.78, -0.2, 0.35)
        g.tube((sx * 0.7 - 0.25, 0.0, 1.9), (sx * 0.7 + 0.25, 0.0, 1.9), 0.30, 12, 'metal')           # 股関節
        g.beam(H, K, 0.32, 0.40, 'industrial', omit='')                                                  # 太もも
        g.tube((sx * 0.78 - 0.25, 0.55, 1.15), (sx * 0.78 + 0.25, 0.55, 1.15), 0.25, 12, 'dark')        # 膝
        g.beam(K, A, 0.28, 0.34, 'industrial', omit='')                                                  # すね
        g.tube((sx * 0.55, 0.25, 1.75), (sx * 0.58, 0.18, 0.95), 0.06, 8, 'pipe', caps=(False, False))   # ピストン
        g.tube((sx * 0.78 - 0.22, -0.2, 0.35), (sx * 0.78 + 0.22, -0.2, 0.35), 0.20, 10, 'dark')        # 足首
        g.bbox((sx * 0.8 - 0.4, -0.4, 0.0), (sx * 0.8 + 0.4, 0.7, 0.18), 'metal', omit='z')              # 足の板
        g.bbox((sx * 0.8 - 0.3, 0.7, 0.0), (sx * 0.8 + 0.3, 0.95, 0.12), 'dark', omit='z')               # つま先
        g.bbox((sx * 0.8 - 0.25, -0.15, 0.18), (sx * 0.8 + 0.25, 0.1, 0.35), 'dark', omit='z')           # 足首の台
        gf.beam(H, K, 0.32, 0.40, 'industrial', omit='')
        gf.beam(K, A, 0.28, 0.34, 'industrial', omit='')
        gf.bbox((sx * 0.8 - 0.4, -0.4, 0.0), (sx * 0.8 + 0.4, 0.95, 0.18), 'metal', omit='z')
    g = v.geo('Torso', 'Shape', 'Movers')
    gf = v.geo('Torso', 'Far', 'Movers')
    gl = v.geo('Torso', 'Glow', 'Movers')
    g.bbox((-0.8, -0.7, 1.9), (0.8, 0.7, 2.35), 'metal', omit='z')                                       # 下の船体
    g.bbox((-0.9, -0.8, 2.35), (0.9, 0.8, 3.2), 'industrial')                                            # 操縦室
    g.bbox((-0.7, 0.8, 2.74), (0.7, 0.84, 2.86), 'emit_cyan', omit='yY')                                  # 前の目の帯
    g.bbox((-0.8, 0.8, 2.35), (0.8, 0.86, 2.7), 'dark', omit='y')                                         # 前の下の装甲板
    g.tube((0.5, 0.2, 3.2), (0.5, 0.2, 3.65), 0.06, 8, 'pipe', caps=(False, True))                       # センサーの柱
    g.bbox((0.475, 0.175, 3.65), (0.525, 0.225, 3.7), 'emit_red')
    g.bbox((-0.4, -0.3, 3.2), (0.4, 0.3, 3.28), 'metal', omit='z')                                       # 屋根の点検口
    # 左腕（挟む爪）
    g.bbox((-1.5, -0.35, 2.55), (-0.9, 0.35, 3.05), 'industrial')                                        # 肩当て
    g.beam((-1.2, 0.0, 2.6), (-1.3, 0.5, 2.2), 0.28, 0.28, 'metal')                                      # 上腕
    g.sphere((-1.3, 0.5, 2.2), 0.2, 4, 10, 'dark')
    g.beam((-1.3, 0.5, 2.2), (-1.25, 1.1, 2.1), 0.26, 0.26, 'industrial')                                # 前腕
    g.bbox((-1.4, 1.1, 1.95), (-1.1, 1.3, 2.25), 'dark')                                                 # 手首
    g.beam((-1.3, 1.3, 2.05), (-1.4, 1.75, 2.2), 0.1, 0.16, 'metal')                                     # 爪
    g.beam((-1.2, 1.3, 2.05), (-1.1, 1.75, 2.2), 0.1, 0.16, 'metal')
    # 右腕（工具と白い先端）
    g.bbox((0.9, -0.35, 2.55), (1.5, 0.35, 3.05), 'industrial')
    g.beam((1.2, 0.0, 2.6), (1.3, 0.5, 2.25), 0.28, 0.28, 'metal')
    g.sphere((1.3, 0.5, 2.25), 0.2, 4, 10, 'dark')
    g.beam((1.3, 0.5, 2.25), (1.25, 1.1, 2.1), 0.3, 0.3, 'industrial')
    g.tube((1.25, 1.1, 2.1), (1.25, 1.7, 2.0), 0.1, 8, 'dark')                                           # 工具
    g.bbox((1.21, 1.7, 1.96), (1.29, 1.78, 2.04), 'emit_white')
    # 背の動力の箱
    g.bbox((-0.6, -1.35, 2.0), (0.6, -0.65, 3.0), 'metal', omit='Y')
    g.bbox((-0.45, -1.39, 2.1), (0.45, -1.35, 2.7), 'emit_orange', omit='xXYzZ')
    for sx in (-1, 1):
        g.tube((0.4 * sx, -1.0, 3.0), (0.4 * sx, -1.0, 3.5), 0.1, 8, 'pipe', caps=(False, False))
        g.tube((0.4 * sx, -1.0, 3.5), (0.4 * sx, -1.0, 3.54), 0.105, 8, 'emit_orange', caps=(False, True))
    # Far: 大きな箱だけ
    gf.bbox((-0.9, -0.8, 1.9), (0.9, 0.8, 3.2), 'industrial', omit='z')
    gf.bbox((-1.5, -0.35, 2.55), (-0.9, 0.35, 3.05), 'industrial')
    gf.bbox((0.9, -0.35, 2.55), (1.5, 0.35, 3.05), 'industrial')
    gf.bbox((-0.6, -1.35, 2.0), (0.6, -0.65, 3.0), 'metal', omit='Y')
    # Glow: 発光の部分だけ
    gl.bbox((-0.7, 0.8, 2.74), (0.7, 0.84, 2.86), 'emit_cyan', omit='yY')
    gl.bbox((0.475, 0.175, 3.65), (0.525, 0.225, 3.7), 'emit_red')
    gl.bbox((1.21, 1.7, 1.96), (1.29, 1.78, 2.04), 'emit_white')
    gl.bbox((-0.45, -1.39, 2.1), (0.45, -1.35, 2.7), 'emit_orange', omit='xXYzZ')
    return p


MOVER_BUILDERS = [disc_bot, cargo_bot, container_car, drone, hanging_arm, wall_crawler, work_android, industrial_walker]
