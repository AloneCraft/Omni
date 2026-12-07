# -*- coding: utf-8 -*-
"""
Asteria の夜の地上の通り（機械化惑星の街路）の目標の画（DevelopmentDocs/Plans/AsteriaNightStreet.md）。決定論の対象外。

  CLI: blender --background --factory-startup --python street_lookdev.py -- --out <dir> [--samples 256] [--render]
  GUI: import runpy; S = runpy.run_path(r'<this file>', run_name='street'); S['build'](r'<out>'); S['render'](r'<out>')

人間はいない。作業用アンドロイドと機械と乗り物だけ。看板・広告は無く、光は導線（配管・配線・誘導路）の発光と流れを示す光の線、乗り物の灯り。
乱雑さ（乱数の配置）は設けない。遠い未来の整った街として、必要な部品・設備を決まった間隔・向きで繰り返す。
設備・構造・動くもの・アンドロイド・歩行機の形・寸法・finish の正本は **キット**（build_street_kit.py ＝ street_kit_parts.py / street_kit_movers.py。
契約 DevelopmentDocs/Plans/AsteriaStreetKit.md）で、この画はキットの部品（静止物は T1〜T3 の和、動くものは Shape、帯は発光のメタデータ）を import して並べるだけ
（部品の形をここへ書かない）。置き方は契約「3.2」の frame（wall・run・span・mover）のとおりで、東の壁は x の鏡。
区画の始点は −24 m（22 区画）で、本番（−12 m、27 区画）とは異なる（final5 と同じ視点で比べるため）。
キットが持たないもの（床・誘導線・壁際の線・中央の破線・両側の建物・名所の塔・空と霞・照明の補助）だけをここで作る。
これは Unity へ移す前の「目標の画」なので、Cycles の GI・体積の霞・手続きの濡れた路面を使う（Unity で同じ方式は使えない。移すときは別の近似を選ぶ）。
建物は build_kit.py の型（LOD0）とトリムシートをそのまま使う（都市キットと同じ外装）。
"""
import sys, os, math, importlib

import bpy
from mathutils import Vector, Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import build_kit as K
importlib.reload(K)
import street_kit_geo as G
import build_street_kit as BK       # 部品の収集・帯の形・finish の材質（プレビューと同じ）

STREET_LEN = 260.0     # 通りの長さ（+Y）
ROAD_HALF = 8.0        # 中央から両側の誘導線（橙）までの距離
WALK = 4.0             # 誘導線から壁際までの幅（歩道ではない。床は一枚）
EDGE = ROAD_HALF + WALK

# 色の正本はキット（本番の AsteriaStreetLayout と同じ値）
C_CYAN = G.COLORS['cyan']
C_ORANGE = G.COLORS['orange']
C_WHITE = G.COLORS['white']
C_RED = G.COLORS['red']

FLOW_BOOST = 22.0 / 18.0      # 光の流れ（明暗の縞）の山の強さ = 静止の発光 x この倍率（final5 は 22 と 18）


# ---------------------------------------------------------------- 材質
def nodes_of(mat):
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    return nt, bsdf


def metal(name, color, rough=0.4, metallic=0.7):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    nt, b = nodes_of(mat)
    b.inputs['Base Color'].default_value = (*color, 1)
    b.inputs['Roughness'].default_value = rough
    b.inputs['Metallic'].default_value = metallic
    return mat


def emissive(name, color, strength, pulse_axis=None, period=6.0, space='object'):
    """発光。pulse_axis（'X'・'Y'・'Z'）を与えると、その向きに周期 period m の光の流れ（明暗の縞）になる。
    space が 'world' のときはワールド座標（区画ごとに別の物体でも位相が連続する）、'object' は物体の座標。"""
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    nt, b = nodes_of(mat)
    b.inputs['Base Color'].default_value = (0.02, 0.02, 0.02, 1)
    b.inputs['Emission Color'].default_value = (*color, 1)
    b.inputs['Emission Strength'].default_value = strength
    if pulse_axis:
        if space == 'world':
            src = nt.nodes.new('ShaderNodeNewGeometry').outputs['Position']
        else:
            src = nt.nodes.new('ShaderNodeTexCoord').outputs['Object']
        sep = nt.nodes.new('ShaderNodeSeparateXYZ'); nt.links.new(src, sep.inputs['Vector'])
        m = nt.nodes.new('ShaderNodeMath'); m.operation = 'MULTIPLY'; m.inputs[1].default_value = 1.0 / period
        nt.links.new(sep.outputs[pulse_axis], m.inputs[0])
        fr = nt.nodes.new('ShaderNodeMath'); fr.operation = 'FRACT'; nt.links.new(m.outputs[0], fr.inputs[0])
        pw = nt.nodes.new('ShaderNodeMath'); pw.operation = 'POWER'; pw.inputs[1].default_value = 6.0   # 鋭い先頭と長い尾
        nt.links.new(fr.outputs[0], pw.inputs[0])
        mx = nt.nodes.new('ShaderNodeMapRange'); mx.inputs['To Min'].default_value = 0.15 * strength; mx.inputs['To Max'].default_value = 1.6 * strength
        nt.links.new(pw.outputs[0], mx.inputs['Value'])
        nt.links.new(mx.outputs['Result'], b.inputs['Emission Strength'])
    return mat


def wet_floor():
    """通りの床（歩道と車道の区別は無い。人間がいないので段差も横断も無い）: 2 m 角の金属板の目地、
    雑音で水たまり（粗さ 0.03・暗い）と乾いた板（0.38）、細かな凹凸。"""
    mat = bpy.data.materials.get('M_FloorWet') or bpy.data.materials.new('M_FloorWet')
    nt, b = nodes_of(mat)
    sock = lambda socks, ident: next(s for s in socks if s.identifier == ident)
    tc = nt.nodes.new('ShaderNodeTexCoord')
    brick = nt.nodes.new('ShaderNodeTexBrick'); brick.offset = 0.0; brick.inputs['Scale'].default_value = 0.5
    brick.inputs['Mortar Size'].default_value = 0.008; brick.inputs['Brick Width'].default_value = 1.0; brick.inputs['Row Height'].default_value = 1.0
    brick.inputs['Color1'].default_value = (0.030, 0.031, 0.035, 1); brick.inputs['Color2'].default_value = (0.045, 0.046, 0.050, 1)
    brick.inputs['Mortar'].default_value = (0.008, 0.008, 0.010, 1)
    nt.links.new(tc.outputs['Object'], brick.inputs['Vector'])
    noise = nt.nodes.new('ShaderNodeTexNoise'); noise.inputs['Scale'].default_value = 0.08; noise.inputs['Detail'].default_value = 6
    nt.links.new(tc.outputs['Object'], noise.inputs['Vector'])
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.color_ramp.elements[0].position = 0.46; ramp.color_ramp.elements[0].color = (0, 0, 0, 1)
    ramp.color_ramp.elements[1].position = 0.54; ramp.color_ramp.elements[1].color = (1, 1, 1, 1)
    nt.links.new(noise.outputs['Fac'], ramp.inputs['Fac'])                     # 0 = 水たまり、1 = 乾いた板
    rough = nt.nodes.new('ShaderNodeMapRange'); rough.inputs['To Min'].default_value = 0.03; rough.inputs['To Max'].default_value = 0.38
    nt.links.new(ramp.outputs['Color'], rough.inputs['Value']); nt.links.new(rough.outputs['Result'], b.inputs['Roughness'])
    col = nt.nodes.new('ShaderNodeMix'); col.data_type = 'RGBA'; col.blend_type = 'MULTIPLY'
    sock(col.inputs, 'B_Color').default_value = (0.35, 0.35, 0.37, 1)
    nt.links.new(brick.outputs['Color'], sock(col.inputs, 'A_Color'))
    inv = nt.nodes.new('ShaderNodeMath'); inv.operation = 'SUBTRACT'; inv.inputs[0].default_value = 1.0
    nt.links.new(ramp.outputs['Color'], inv.inputs[1]); nt.links.new(inv.outputs[0], col.inputs['Factor'])   # 水たまりほど暗い
    nt.links.new(sock(col.outputs, 'Result_Color'), b.inputs['Base Color'])
    b.inputs['Metallic'].default_value = 0.5
    bump = nt.nodes.new('ShaderNodeBump'); bump.inputs['Strength'].default_value = 0.25; bump.invert = True
    nt.links.new(brick.outputs['Fac'], bump.inputs['Height']); nt.links.new(bump.outputs['Normal'], b.inputs['Normal'])
    return mat


# ---------------------------------------------------------------- 形（キットが持たないものだけ）
_coll = None


def link(ob):
    _coll.objects.link(ob)
    return ob


_SHARED = {}      # 同じ形・材質のメッシュは共有する


def box(name, size, loc, mat, rot_z=0.0, rot=None):
    key = ('box', tuple(round(x, 4) for x in size), mat.name)
    me = _SHARED.get(key)
    if me is None:
        sx, sy, sz = (x / 2 for x in size)
        v = [(-sx, -sy, -sz), (sx, -sy, -sz), (sx, sy, -sz), (-sx, sy, -sz), (-sx, -sy, sz), (sx, -sy, sz), (sx, sy, sz), (-sx, sy, sz)]
        f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
        me = bpy.data.meshes.new(name); me.from_pydata(v, [], f); me.materials.append(mat); me.update()
        _SHARED[key] = me
    ob = bpy.data.objects.new(name, me); ob.location = loc; ob.rotation_euler = rot if rot is not None else (0, 0, rot_z)
    return link(ob)


def point_light(name, loc, color, power, radius=0.3):
    li = bpy.data.lights.new(name, 'POINT'); li.energy = power; li.color = color; li.shadow_soft_size = radius
    ob = bpy.data.objects.new(name, li); ob.location = loc
    return link(ob)


def spot(name, loc, target, color, power, angle=40):
    li = bpy.data.lights.new(name, 'SPOT'); li.energy = power; li.color = color; li.spot_size = math.radians(angle); li.spot_blend = 0.4
    li.shadow_soft_size = 0.15
    ob = bpy.data.objects.new(name, li); ob.location = loc
    ob.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    return link(ob)


def area(name, loc, size, color, power, rot=(0, 0, 0)):
    li = bpy.data.lights.new(name, 'AREA'); li.energy = power; li.color = color; li.shape = 'RECTANGLE'; li.size, li.size_y = size
    ob = bpy.data.objects.new(name, li); ob.location = loc; ob.rotation_euler = rot
    return link(ob)


# ---------------------------------------------------------------- キットの部品を並べる
BAY = 24.0
BAY_Y0 = -24.0
BAY_COUNT = 22
Y_END = BAY_Y0 + BAY * BAY_COUNT
WALL_X = EDGE + 0.5            # 建物の通りに面した壁の面（|x|。キットの WALL_X と同じ 12.5）
DOCK_BANK = (12.4, 4.4)        # 充電ドック 4 基の枠の始点（西, 東）
GATE_SLOT = (4.4, 12.4)        # 貨物ゲート+リフトの枠の始点（西, 東）
RAIL_X = -6.5                  # 高架の軌道の梁の中心 x（本番。契約「1.3」の 2）
RAIL_TOP = 16.6                # 梁の上面の高さ（ContainerCar の原点）
ARM_HANG_Z = 13.75             # 吊りアームのつり元（HangingArmTrack の anchor）

_KIT = {}          # 部品名 -> Part
_FIN_MATS = {}     # finish の番号 -> 材質
_MESHES = {}       # (部品, 変種) -> [メッシュ]（静止の形 ＋ 帯の組）
_FLOWS = {}        # (finish, 軸, 周期, 空間, gain) -> 流れの材質


def kit_parts():
    if not _KIT:
        for p in BK.collect_parts():
            _KIT[p.name] = p
    return _KIT


def geo_mesh(name, geo):
    verts, tris, nrm, uv0, fins = geo.arrays()
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], tris)
    used = sorted(set(fins))
    slot = {fi: i for i, fi in enumerate(used)}
    for fi in used:
        me.materials.append(_FIN_MATS[fi])
    for pi, t in enumerate(tris):
        me.polygons[pi].material_index = slot[fins[t[0]]]
    me.normals_split_custom_set([nrm[i] for t in tris for i in t])
    me.update()
    return me


def flow_material(fin, axis, period, space, gain):
    key = (fin, axis, period, space, gain)
    mat = _FLOWS.get(key)
    if mat is None:
        col, mult = G.EMIT_COLOR[fin]
        strength = BK.PREVIEW_EXPOSURE * G.RADIANCE_SCALE * mult * gain * FLOW_BOOST
        mat = emissive('KF_%s_%s_%g_%s_%g' % (fin, axis, period, space, gain), col, strength, axis.upper(), period, space)
        _FLOWS[key] = mat
    return mat


def kit_meshes(part, variant):
    """部品の変種 1 つ分のメッシュ。静止物は T1〜T3 の和、動くものは Shape（休止の姿勢）。帯は発光のメタデータから同じ形にする
    （流れを持つ帯は光の流れの材質、持たない帯は一様の発光）。"""
    key = (part.name, variant)
    got = _MESHES.get(key)
    if got is not None:
        return got
    v = next(x for x in part.variants if x.name == variant)
    mover = part.frame == 'mover'
    body = G.Geo(limit=1000.0)
    for pc in v.pieces:
        if pc['lod'] in ('Far', 'Glow'):
            continue
        body.append(pc['geo'])
    meshes = []
    if body.faces:
        meshes.append(geo_mesh('%s_%s' % key, body))
    groups = {}
    for b in v.bands:
        fl = b.get('flow')
        space = 'object' if mover else 'world'
        gk = (b['finish'], fl['axis'] if fl else None, fl['periodMeters'] if fl else 0.0, space, b['gain'])
        groups.setdefault(gk, G.Geo(limit=1000.0)).append(BK.band_geo(b))
    for gk, geo in groups.items():
        fin, axis, period, space, gain = gk
        verts, tris, nrm, uv0, fins = geo.arrays()
        me = bpy.data.meshes.new('%s_%s_band_%s' % (key + (fin,)))
        me.from_pydata(verts, [], tris)
        me.materials.append(flow_material(fin, axis, period, space, gain) if axis else _band_plain(fin, gain))
        me.normals_split_custom_set([nrm[i] for t in tris for i in t])
        me.update()
        meshes.append(me)
    _MESHES[key] = meshes
    return meshes


def _band_plain(fin, gain):
    col, mult = G.EMIT_COLOR[fin]
    return emissive('KB_%s_%g' % (fin, gain), col, BK.PREVIEW_EXPOSURE * G.RADIANCE_SCALE * mult * gain)


def put(name, part, variant, loc, yaw=0.0, mirror=False, scale=1.0, rot=None):
    """キットの部品 1 つを置く。loc = 部品の原点、yaw = z 軸まわりの向き（rot = 3x3 を与えるとそれを優先）、
    mirror は東の壁（x の鏡。Blender は負の拡大の面の向きを直す）。"""
    out = []
    for i, me in enumerate(kit_meshes(kit_parts()[part], variant)):
        ob = bpy.data.objects.new('%s_%d' % (name, i), me)
        ob.location = loc
        if rot is not None:
            ob.rotation_euler = Matrix(rot).to_euler()
        else:
            ob.rotation_euler = (0, 0, yaw)
        ob.scale = (-scale if mirror else scale, scale, scale)
        link(ob)
        out.append(ob)
    return out


def bay_y(m):
    return BAY_Y0 + BAY * m


def wall_put(name, part, s, y, variant='V0'):
    """壁（s = −1 が西、+1 が東）の部品。frame 'wall' / 'run': 西は X = −WALL_X + x、東は X = WALL_X − x（鏡）。"""
    return put(name, part, variant, (s * WALL_X, y, 0.0), mirror=(s > 0))


def front_yaw(s):
    """壁の部品の前（通りの側 = 西は +x、東は −x）へ mover の前（+y）を向ける z 回り。"""
    return s * math.pi / 2


def wall_rot(s, spin=0.0):
    """壁を這う mover の向き（z = 壁の法線 = 通りの側、y = 壁に沿って +y、spin = z まわりの回転）。"""
    z = (-s, 0.0, 0.0)
    y = (0.0, 1.0, 0.0)
    x = (y[1] * z[2] - y[2] * z[1], y[2] * z[0] - y[0] * z[2], y[0] * z[1] - y[1] * z[0])
    base = Matrix(((x[0], y[0], z[0]), (x[1], y[1], z[1]), (x[2], y[2], z[2])))
    return base @ Matrix.Rotation(spin, 3, 'Z')


def charging_dock_bank(s, m):
    y0 = bay_y(m) + DOCK_BANK[0 if s < 0 else 1]
    for k in range(4):
        y = y0 + 0.9 + 1.8 * k            # 幅 1.5 + 隙間 0.3 = ピッチ 1.8
        wall_put('dock_%d_%d_%d' % (s, m, k), 'ChargingDock', s, y)
        if (k + m) % 4 != 3:              # 4 基に 1 基は空き（円盤は出払っている）。anchor dockedDisc = (0.62, 0, 0.03)、前は通りの側
            put('dock_bot_%d_%d_%d' % (s, m, k), 'DiscBot', 'V0', (s * (WALL_X - 0.62), y, 0.03), yaw=front_yaw(s))


def cargo_bay(s, m):
    y0 = bay_y(m) + GATE_SLOT[0 if s < 0 else 1]
    wall_put('gate_%d_%d' % (s, m), 'CargoGate', s, y0 + 2.5)
    wall_put('lift_%d_%d' % (s, m), 'CargoLift', s, y0 + 6.2)


def regular_equipment():
    """区画の繰り返しとして、規則的な設備をすべて置く（形・寸法はキット）。
    区画（y_b = BAY_Y0 + BAY * m）の中の位置（y_b からの距離。両側の壁で同じ）:
      +0   構造柱とアーチ状のリブ付き梁、床の横断排水溝
      +2, +22  動力の箱。+4, +12, +20  配管の分岐ユニット。+8, +16  伸縮継ぎ手
      +4.4〜+11.6 と +12.4〜+19.6  壁面の 2 つの枠（西は [貨物ゲート+リフト, 充電ドック 4 基]、東は逆）
      +12  排熱・換気塔、床の点検ハッチ（x = ±5.6）。+6  軌道の腕木（西）。+20  吊りアームのレール（区画 3・6・9）
    壁際には全長の導管 2 本とダクト、縦の排水溝、キャットウォークが通り、高架の軌道の梁が通る（区画ごとの run）。"""
    for m in range(BAY_COUNT):
        yb = bay_y(m)
        put('arch_%d' % m, 'ArchRib', 'V0', (0.0, yb, 0.0))
        put('trench_%d' % m, 'DrainTrench', 'V0', (0.0, yb, 0.0))
        put('rail_%d' % m, 'RailBeam', 'V0', (0.0, yb, 0.0))
        put('rail_arm_%d' % m, 'RailBracket', 'V0', (-WALL_X, yb + 6.0, 0.0))
        for x in (-5.6, 5.6):
            put('hatch_%d_%d' % (m, int(x)), 'FloorHatch', 'V0', (x, yb + 12.0, 0.0))
        for s in (-1, 1):
            tag = '%d_%d' % (s, m)
            wall_put('duct_' + tag, 'DuctRun', s, yb)
            wall_put('catwalk_' + tag, 'CatwalkSegment', s, yb)
            wall_put('gutter_' + tag, 'WallGutter', s, yb)
            wall_put('col_' + tag, 'StructuralColumn', s, yb)
            wall_put('cab_a_' + tag, 'PowerCabinet', s, yb + 2.0)
            wall_put('cab_b_' + tag, 'PowerCabinet', s, yb + 22.0)
            for off in (4.0, 12.0, 20.0):
                wall_put('pu_%s_%d' % (tag, int(off)), 'PipeUnit', s, yb + off)
            for off in (8.0, 16.0):
                wall_put('ej_%s_%d' % (tag, int(off)), 'ExpansionJoint', s, yb + off)
            wall_put('vent_' + tag, 'VentTower', s, yb + 12.0)
            cargo_bay(s, m)
            charging_dock_bank(s, m)


# ---------------------------------------------------------------- 舞台
def clear_data():
    for coll in (bpy.data.objects, bpy.data.meshes, bpy.data.materials, bpy.data.lights, bpy.data.cameras, bpy.data.worlds, bpy.data.images):
        if len(coll): bpy.data.batch_remove(list(coll))
    for c in list(bpy.data.collections): bpy.data.collections.remove(c)
    K._MESH_CACHE.clear()
    _SHARED.clear()
    _MESHES.clear()
    _FIN_MATS.clear()
    _FLOWS.clear()


def build(out_dir, textures_dir=None, seed=7):
    global _coll
    out_dir = os.path.abspath(out_dir); os.makedirs(out_dir, exist_ok=True)
    clear_data()
    sc = bpy.context.scene; sc.name = 'AsteriaStreet'
    _coll = bpy.data.collections.new('Street'); sc.collection.children.link(_coll)
    textures_dir = textures_dir or os.path.join(HERE, 'out', 'lookdev', 'Textures')

    M = {
        'floor': wet_floor(),
        'metal': metal('M_Metal', (0.06, 0.065, 0.075), 0.38, 0.75),
        'e_cyan': emissive('E_Cyan', C_CYAN, 18), 'e_orange': emissive('E_Orange', C_ORANGE, 18),
        'e_red': emissive('E_Red', C_RED, 18),
        'e_cyan_flow_y': emissive('E_CyanFlowY', C_CYAN, 22, 'Y', 9.0),
        'e_orange_flow_y': emissive('E_OrangeFlowY', C_ORANGE, 22, 'Y', 14.0),
        'e_cyan_flow_z': emissive('E_CyanFlowZ', C_CYAN, 22, 'Z', 4.0),
    }
    _FIN_MATS.update(BK.finish_materials())      # キットの finish の材質（プレビューと同じ。発光 = 放射輝度 x 1.5）

    kit = K.kit_material(textures_dir)
    kb = next(n for n in kit.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    kb.inputs['Emission Strength'].default_value = 8.0
    # 夜の外装: トリムシートの色（昼の見えている明るさ）をそのまま照らすと昼に見えるので、夜の汚れた金属として 0.35 倍に沈める
    base_link = next(l for l in kit.node_tree.links if l.to_socket == kb.inputs['Base Color'])
    dim = kit.node_tree.nodes.new('ShaderNodeMix'); dim.data_type = 'RGBA'; dim.blend_type = 'MULTIPLY'; dim.inputs['Factor'].default_value = 1.0
    sock = lambda socks, ident: next(x for x in socks if x.identifier == ident)
    sock(dim.inputs, 'B_Color').default_value = (0.35, 0.35, 0.38, 1)
    kit.node_tree.links.new(base_link.from_socket, sock(dim.inputs, 'A_Color'))
    kit.node_tree.links.new(sock(dim.outputs, 'Result_Color'), kb.inputs['Base Color'])

    # 床: 壁から壁まで一枚の濡れた金属板（歩道と車道の区別・縁石・横断は無い）。光の線は機械の誘導線
    L0, L1 = -60.0, STREET_LEN + 400.0
    box('floor', (2 * EDGE + 1.0, L1 - L0, 0.1), (0, (L0 + L1) / 2, -0.05), M['floor'])
    for s in (-1, 1):
        box('guide%d' % s, (0.12, L1 - L0, 0.02), (s * (ROAD_HALF - 0.4), (L0 + L1) / 2, 0.011), M['e_orange_flow_y'])
        box('wallline%d' % s, (0.05, L1 - L0, 0.02), (s * (EDGE - 0.3), (L0 + L1) / 2, 0.011), M['e_cyan'])
    y = L0
    while y < L1:
        box('dash_%d' % int(y), (0.18, 3.0, 0.02), (0, y, 0.011), M['e_cyan_flow_y']); y += 7.0

    # 両側の建物（都市キットの型とトリムシート）。通りに面して隙間なく並べる
    seq = [('Works', 2), ('Tower', 2), ('Slab', 1), ('Block', 2), ('Works', 0), ('Tower', 0), ('Block', 0), ('Slab', 0), ('Civic', 2), ('Works', 3)]
    for s in (-1, 1):
        yb = -40.0
        i = 0 if s < 0 else 3
        while yb < STREET_LEN + 380:
            t, v = seq[i % len(seq)]; i += 1
            mb = K.TYPES[t]['build'](v, 0)
            x0, y0, z0, x1, y1, z1 = K.bounds_of(mb)
            rot = math.radians(90) if (x1 - x0) > (y1 - y0) * 1.3 else 0.0
            ext_x, ext_y = ((y1 - y0), (x1 - x0)) if rot else ((x1 - x0), (y1 - y0))
            cx = s * (EDGE + 0.5 + ext_x / 2)
            K.place('bld_%d_%d' % (s, i), mb, kit, (cx, yb + ext_y / 2, 0), rot_z=rot)
            box('beacon_%d_%d' % (s, i), (0.4, 0.4, 0.3), (s * (EDGE + 0.05), yb + ext_y / 2, z1 - 0.5 if z1 < 60 else 58), M['e_red'])
            yb += ext_y

    regular_equipment()

    # 通りを渡る配管橋（光の輪）。区画の中間（y_b+12）に置く
    for yc in (60.0, 132.0, 228.0, 324.0):
        put('bridge_%d' % int(yc), 'PipeBridge', 'V0', (0.0, yc, 0.0))

    # 作業用アンドロイド（荷を運ぶ分は Carry、ほかは Stand と Inspect を交互に）。mover の前は +y（キットの契約）なので、final5 の向き（前が −y）に π を足す
    places = [(-10.5, 14, 0.2, True), (-9.6, 22, 3.0, False), (9.6, 18, -2.9, True), (9.4, 33.5, 3.3, True), (-10.8, 46, 0.0, True),
              (-9.4, 58, 3.1, False), (9.4, 69, 0.05, True), (9.9, 81, 3.0, False), (-10.1, 92, 0.1, False), (9.9, 106, 0.0, True),
              (-9.3, 130.5, 3.1, True), (10.0, 150, 0.0, False)]
    idle = 0
    for k, (x, y, yaw, carry) in enumerate(places):
        if carry:
            pose = 'Carry'
        else:
            pose = 'Stand' if idle % 2 == 0 else 'Inspect'
            idle += 1
        put('andr_%d' % k, 'WorkAndroid', pose, (x, y, 0.0), yaw=yaw + math.pi)
    # 壁のダクトを整備する吊りアーム（区画 3・6・9 の +20。つり元は東の壁のレール HangingArmTrack の anchor）
    for k, m in enumerate((3, 6, 9)):
        y = bay_y(m) + 20.0
        put('armtrack_%d' % k, 'HangingArmTrack', 'V0', (WALL_X, y, 0.0), mirror=True)
        put('arm_%d' % k, 'HangingArm', 'V0', (WALL_X - 1.5, y, ARM_HANG_Z), yaw=math.radians(180 if k % 2 else 0) + math.pi)
        point_light('arm_%d_spark_l' % k, (WALL_X - 1.5, y, ARM_HANG_Z - 3.85), (0.7, 0.85, 1.0), 400, 0.05)
    # 壁を這う多脚の点検機: 区画の +16、高さ 22 m（ダクトの束の上端 z 20 と重ねない。契約「1.3」の 14）。原点は壁との接点
    for k, (s, m) in enumerate(((-1, 3), (1, 4), (-1, 6), (1, 8), (-1, 10))):
        put('crawler_%d' % k, 'WallCrawler', 'V0', (s * WALL_X, bay_y(m) + 16.0, 22.0), rot=wall_rot(s, 0.6 * k))
    # 工業用の歩行機（高さ 3.7 m）: 壁際の設備を整備する 1 体と、通りの奥を歩く 1 体
    put('walker_0', 'IndustrialWalker', 'V0', (9.2, 44.0, 0.0), yaw=math.pi - 0.5)
    put('walker_1', 'IndustrialWalker', 'V0', (-6.5, 150.0, 0.0), yaw=math.pi + 0.6)
    # 誘導線に沿って隊列で進む搬送ロボット（前の灯りが濡れた床に映る）。荷の高さの変種 V0〜V2
    for k, (x, y, yaw) in enumerate(((-3.8, 30, math.pi), (-3.8, 33.5, math.pi), (3.8, 120, 0.0), (3.8, 123.2, 0.0), (-3.8, 190, math.pi))):
        put('cargo_%d' % k, 'CargoBot', 'V%d' % (k % 3), (x, y, 0.0), yaw=yaw + math.pi)
        fx, fy = -math.sin(yaw + math.pi), math.cos(yaw + math.pi)           # 前（+y を yaw + π 回した向き）
        spot('cargo_%d_spot' % k, (x + 1.3 * fx, y + 1.3 * fy, 0.3), (x + 12.0 * fx, y + 12.0 * fy, 0.0), C_WHITE, 250, 60)
    # 飛ぶ機体（自動車のような乗り物は無い。人間のいない世界では要らない）
    for k, (x, y, z, yaw, sc_) in enumerate(((6, 75, 34, 0.4, 1.0), (-14, 160, 48, -0.3, 1.3), (20, 240, 62, 0.9, 1.6), (-4, 300, 40, 0.1, 1.2))):
        put('drone_%d' % k, 'Drone', 'V0', (x, y, z), yaw=yaw + math.pi, scale=sc_)

    # 通りの先の名所の塔（縦の光の線）
    box('hero_tower', (120, 90, 1400), (0, STREET_LEN + 520, 700), M['metal'])
    for k in range(9):
        box('tower_line_%d' % k, (0.8, 0.8, 1380), (-56 + k * 14, STREET_LEN + 474.5, 700), M['e_cyan_flow_z'])
    box('tower_crown', (130, 100, 6), (0, STREET_LEN + 520, 1402), M['e_orange'])

    # 照明の補助（導線の光の回り込み。Cycles の発光メッシュだけではノイズが多いので、同じ色の弱い面光源を足す）
    for s in (-1, 1):
        for k in range(7):
            area('fill_%d_%d' % (s, k), (s * (EDGE - 0.6), 10 + k * 40, 5.0), (0.6, 30), C_CYAN if k % 2 else C_ORANGE, 220,
                 rot=(0, math.radians(90 * s), 0))
    # 通りの上の軌道のコンテナ（人の乗る車両は無い）。梁（RailBeam）の上に 5 両、ピッチ 9.5 m
    for k in range(5):
        put('tram_%d' % k, 'ContainerCar', 'V0', (RAIL_X, 70 + k * 9.5, RAIL_TOP))

    # 空と霞（体積の散乱。光の周りに光の筋とにじみが出る）
    w = bpy.data.worlds.new('NightSky'); w.use_nodes = True; sc.world = w
    nt = w.node_tree
    bg = next(n for n in nt.nodes if n.type == 'BACKGROUND')
    bg.inputs['Color'].default_value = (0.010, 0.012, 0.024, 1); bg.inputs['Strength'].default_value = 1.0
    vol = nt.nodes.new('ShaderNodeVolumePrincipled')
    vol.inputs['Density'].default_value = 0.006; vol.inputs['Anisotropy'].default_value = 0.65
    vol.inputs['Color'].default_value = (0.45, 0.55, 0.75, 1)
    out = next(n for n in nt.nodes if n.type == 'OUTPUT_WORLD')
    nt.links.new(vol.outputs['Volume'], out.inputs['Volume'])

    # カメラ: 歩道の目の高さから通りの奥（塔）を見る
    cam = bpy.data.cameras.new('cam_street'); cam.lens = 22; cam.clip_end = 5000
    co = bpy.data.objects.new('cam_street', cam); link(co)
    co.location = (6.5, -22.0, 1.7)
    co.rotation_euler = (Vector((-1.5, 120.0, 9.0)) - co.location).to_track_quat('-Z', 'Y').to_euler()
    sc.camera = co
    cam2 = bpy.data.cameras.new('cam_android'); cam2.lens = 35; cam2.clip_end = 5000
    co2 = bpy.data.objects.new('cam_android', cam2); link(co2)
    co2.location = (6.2, 25.5, 1.3)      # 荷を運ぶアンドロイド（andr_3 の近く）と、すれ違う運搬機
    co2.rotation_euler = (Vector((9.4, 35.5, 1.3)) - co2.location).to_track_quat('-Z', 'Y').to_euler()

    cam3 = bpy.data.cameras.new('cam_machines'); cam3.lens = 28; cam3.clip_end = 5000
    co3 = bpy.data.objects.new('cam_machines', cam3); link(co3)
    co3.location = (-6.0, 33.0, 0.8)     # 運搬機（x −5.1〜−2.5）の左から、左の壁の貨物ゲート・リフト・充電ドックの並びを斜めに見る
    co3.rotation_euler = (Vector((-11.8, 40.5, 0.9)) - co3.location).to_track_quat('-Z', 'Y').to_euler()
    cam4 = bpy.data.cameras.new('cam_equip'); cam4.lens = 35; cam4.clip_end = 5000
    co4 = bpy.data.objects.new('cam_equip', cam4); link(co4)
    co4.location = (-3.4, 27.0, 2.0)     # 左の壁の設備の寄り（貨物ゲート y=30.9、リフト 34.6、充電ドック 37.3〜42.7）
    co4.rotation_euler = (Vector((-11.5, 37.0, 1.8)) - co4.location).to_track_quat('-Z', 'Y').to_euler()

    setup_render(sc)
    path = os.path.join(out_dir, 'AsteriaStreet_Lookdev.blend')
    bpy.ops.wm.save_as_mainfile(filepath=path)
    print('STREET saved=%s objects=%d' % (path, len(bpy.data.objects)))
    return path


def setup_render(sc, samples=192, w=1920, h=1080):
    sc.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons.get('cycles')
    device = 'CPU'
    if prefs:
        cp = prefs.preferences
        for kind in ('OPTIX', 'CUDA'):
            try:
                cp.compute_device_type = kind; cp.get_devices()
                if any(d.type == kind for d in cp.devices):
                    for d in cp.devices: d.use = d.type == kind
                    device = 'GPU'; break
            except Exception:
                pass
    sc.cycles.device = device
    sc.cycles.samples = samples; sc.cycles.use_adaptive_sampling = True; sc.cycles.use_denoising = True
    sc.cycles.max_bounces = 6; sc.cycles.volume_bounces = 1; sc.cycles.volume_step_rate = 4.0
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = w, h, 100
    sc.render.image_settings.file_format = 'PNG'
    sc.view_settings.view_transform = 'AgX'
    looks = [i.identifier for i in sc.view_settings.bl_rna.properties['look'].enum_items]
    sc.view_settings.look = next((l for l in looks if 'Punchy' in l), 'None')
    sc.view_settings.exposure = -0.4
    return device


def render(out_dir, cameras=('cam_street', 'cam_machines', 'cam_equip', 'cam_android'), percent=100):
    sc = bpy.context.scene
    sc.render.resolution_percentage = percent
    files = []
    for name in cameras:
        sc.camera = bpy.data.objects[name]
        raw = os.path.join(os.path.abspath(out_dir), 'street_%s_raw.png' % name)
        sc.render.filepath = raw
        bpy.ops.render.render(write_still=True)
        final = os.path.join(os.path.abspath(out_dir), 'street_%s.png' % name)
        K.bloom(raw, final, threshold=0.6, strength=0.8)
        files.append(final)
    return files


def parse_args():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    opt = {'out': None, 'samples': 192, 'render': False, 'cameras': None}
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == '--out': opt['out'] = argv[i + 1]; i += 2
        elif a == '--samples': opt['samples'] = int(argv[i + 1]); i += 2
        elif a == '--render': opt['render'] = True; i += 1
        elif a == '--cameras': opt['cameras'] = tuple(argv[i + 1].split(',')); i += 2
        else: raise SystemExit('unknown argument: ' + a)
    if not opt['out']: raise SystemExit('--out is required')
    return opt


if __name__ == '__main__':
    o = parse_args()
    build(o['out'])
    bpy.context.scene.cycles.samples = o['samples']
    if o['render']:
        render(o['out'], **({'cameras': o['cameras']} if o['cameras'] else {}))
