# -*- coding: utf-8 -*-
"""
Asteria の夜の地上の通り（機械化惑星の街路）の目標の画（Docs/Plans/AsteriaNightStreet.md）。決定論の対象外。

  CLI: blender --background --factory-startup --python street_lookdev.py -- --out <dir> [--samples 256] [--render]
  GUI: import runpy; S = runpy.run_path(r'<this file>', run_name='street'); S['build'](r'<out>'); S['render'](r'<out>')

人間はいない。作業用アンドロイドと機械と乗り物だけ。看板・広告は無く、光は導線（配管・配線・誘導路）の発光と流れを示す光の線、乗り物の灯り。
乱雑さ（乱数の配置）は設けない。遠い未来の整った街として、必要な部品・設備を決まった間隔・向きで繰り返す（regular_equipment。BAY m の区画の繰り返し:
構造柱とアーチ状のリブ付き梁、貨物ゲート+昇降リフト、充電ドック、配管の分岐ユニット、排熱塔、床の点検ハッチと排水溝）。
これは Unity へ移す前の「目標の画」なので、Cycles の GI・体積の霞・手続きの濡れた路面を使う（Unity で同じ方式は使えない。移すときは別の近似を選ぶ）。
建物は build_kit.py の型（LOD0）とトリムシートをそのまま使う（都市キットと同じ外装）。
"""
import sys, os, math, random, importlib

import bpy
from mathutils import Vector, Euler

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import build_kit as K
importlib.reload(K)

STREET_LEN = 260.0     # 通りの長さ（+Y）
ROAD_HALF = 8.0        # 中央から両側の誘導線（橙）までの距離
WALK = 4.0             # 誘導線から壁際までの幅（歩道ではない。床は一枚）
EDGE = ROAD_HALF + WALK

C_CYAN = (0.20, 0.80, 1.00)
C_ORANGE = (1.00, 0.42, 0.08)
C_WHITE = (0.85, 0.92, 1.00)
C_RED = (1.00, 0.08, 0.04)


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


def emissive(name, color, strength, pulse_axis=None, period=6.0):
    """発光。pulse_axis（'X'・'Y'・'Z'）を与えると、その向きに周期 period m の光の流れ（明暗の縞）になる。"""
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    nt, b = nodes_of(mat)
    b.inputs['Base Color'].default_value = (0.02, 0.02, 0.02, 1)
    b.inputs['Emission Color'].default_value = (*color, 1)
    b.inputs['Emission Strength'].default_value = strength
    if pulse_axis:
        tc = nt.nodes.new('ShaderNodeTexCoord')
        sep = nt.nodes.new('ShaderNodeSeparateXYZ'); nt.links.new(tc.outputs['Object'], sep.inputs['Vector'])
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


# ---------------------------------------------------------------- 形
_coll = None


def link(ob):
    _coll.objects.link(ob)
    return ob


_SHARED = {}      # 同じ形・材質のメッシュは共有する（規則的な設備は同じ部品を何度も置く）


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


def cyl(name, r, length, loc, mat, axis='Y', seg=16):
    key = ('cyl', round(r, 4), round(length, 4), axis, seg, mat.name)
    me = _SHARED.get(key)
    if me is None:
        v, f = [], []
        for i in range(seg):
            a = 2 * math.pi * i / seg
            c, s = r * math.cos(a), r * math.sin(a)
            for t in (-length / 2, length / 2):
                v.append({'X': (t, c, s), 'Y': (c, t, s), 'Z': (c, s, t)}[axis])
        for i in range(seg):
            j = (i + 1) % seg
            f.append((2 * i, 2 * j, 2 * j + 1, 2 * i + 1))
        f.append(tuple(2 * i for i in range(seg))[::-1]); f.append(tuple(2 * i + 1 for i in range(seg)))
        me = bpy.data.meshes.new(name); me.from_pydata(v, [], f); me.materials.append(mat)
        for p in me.polygons: p.use_smooth = True
        me.update()
        _SHARED[key] = me
    ob = bpy.data.objects.new(name, me); ob.location = loc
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


# ---------------------------------------------------------------- Fab の資産（リポジトリの外。標準ライセンス。元のデータはリポジトリに入れない）
ROBOT3_DIR = r'G:\Fab\Robot3\unity\Assets\Robot3'
_ROBOT3 = {}


def robot3_material():
    """Robot 3 の本体の材質（BaseColor・Normal（OpenGL）・Metallic・Roughness・AO・Emissive）。"""
    mat = bpy.data.materials.get('M_Robot3Body') or bpy.data.materials.new('M_Robot3Body')
    nt, b = nodes_of(mat)
    tex = os.path.join(ROBOT3_DIR, 'Texture')
    def img(name, noncolor):
        im = bpy.data.images.load(os.path.join(tex, 'T_Robot3_Body_%s.png' % name), check_existing=True)
        im.colorspace_settings.name = 'Non-Color' if noncolor else 'sRGB'
        n = nt.nodes.new('ShaderNodeTexImage'); n.image = im
        return n
    sock = lambda socks, ident: next(s for s in socks if s.identifier == ident)
    base, ao = img('Base_color', False), img('Mixed_AO', True)
    mix = nt.nodes.new('ShaderNodeMix'); mix.data_type = 'RGBA'; mix.blend_type = 'MULTIPLY'; mix.inputs['Factor'].default_value = 0.8
    nt.links.new(base.outputs['Color'], sock(mix.inputs, 'A_Color')); nt.links.new(ao.outputs['Color'], sock(mix.inputs, 'B_Color'))
    nt.links.new(sock(mix.outputs, 'Result_Color'), b.inputs['Base Color'])
    nt.links.new(img('Metallic', True).outputs['Color'], b.inputs['Metallic'])
    nt.links.new(img('Roughness', True).outputs['Color'], b.inputs['Roughness'])
    nm = nt.nodes.new('ShaderNodeNormalMap'); nt.links.new(img('Normal_Unity', True).outputs['Color'], nm.inputs['Color'])
    nt.links.new(nm.outputs['Normal'], b.inputs['Normal'])
    em = img('Emissive', False)
    tint = nt.nodes.new('ShaderNodeMix'); tint.data_type = 'RGBA'; tint.blend_type = 'MULTIPLY'; tint.inputs['Factor'].default_value = 1.0
    sock(tint.inputs, 'B_Color').default_value = (*C_CYAN, 1)                 # 発光は導線の青に揃える
    nt.links.new(em.outputs['Color'], sock(tint.inputs, 'A_Color'))
    nt.links.new(sock(tint.outputs, 'Result_Color'), b.inputs['Emission Color'])
    b.inputs['Emission Strength'].default_value = 12.0
    return mat


def robot3_variants(hidden):
    """Robot 3 を読み、姿勢（stand・walk・carry）ごとに骨格を適用した 1 つのメッシュにする（BRG はスキンを描かないので、Unity でも静止メッシュで使う）。"""
    if _ROBOT3: return _ROBOT3
    fbx = os.path.join(ROBOT3_DIR, 'Base Mesh', 'SKM_Robot3_Full.fbx')
    if not os.path.exists(fbx): return _ROBOT3                      # 無ければ箱の仮の形のまま
    from mathutils import Matrix
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=fbx)
    new = [o for o in bpy.data.objects if o not in before]
    arm = next(o for o in new if o.type == 'ARMATURE')
    parts = [o for o in new if o.type == 'MESH']
    mat = robot3_material()
    for o in parts:
        o.data.materials.clear(); o.data.materials.append(mat)
        for c in o.users_collection: c.objects.unlink(o)
        hidden.objects.link(o)
    for o in new:
        if o.type != 'MESH':
            for c in o.users_collection: c.objects.unlink(o)
            hidden.objects.link(o)
    bpy.context.view_layer.update()
    inv = arm.matrix_world.inverted().to_3x3()
    pose_bones = arm.pose.bones
    head = lambda n: arm.matrix_world @ pose_bones[n].head

    def aim(bone, child, world_dir):
        pb = pose_bones[bone]
        cur = (pose_bones[child].head - pb.head).normalized()
        want = (inv @ Vector(world_dir)).normalized()
        q = cur.rotation_difference(want)
        loc = pb.matrix.translation.copy()
        pb.matrix = Matrix.Translation(loc) @ q.to_matrix().to_4x4() @ Matrix.Translation(-loc) @ pb.matrix
        bpy.context.view_layer.update()

    fwd = head('ball_l') - head('foot_l'); fwd.z = 0; fwd.normalize()     # つま先の向き = 前
    side = Vector((1, 0, 0)) if abs(fwd.x) < 0.5 else Vector((0, 1, 0))
    if side.dot(head('upperarm_l') - head('upperarm_r')) < 0: side = -side
    F, S, U = fwd, side, Vector((0, 0, 1))
    poses = {
        'stand': {'upperarm_l': S * 0.12 - U, 'upperarm_r': -S * 0.12 - U, 'lowerarm_l': F * 0.25 - U, 'lowerarm_r': F * 0.25 - U},
        'walk': {'upperarm_l': F * 0.45 + S * 0.1 - U, 'upperarm_r': -F * 0.4 - S * 0.1 - U, 'lowerarm_l': F * 0.6 - U, 'lowerarm_r': F * 0.1 - U,
                 'thigh_l': -F * 0.35 - U, 'thigh_r': F * 0.4 - U, 'calf_l': -F * 0.7 - U, 'calf_r': F * 0.1 - U},
        'carry': {'upperarm_l': F * 0.55 + S * 0.15 - U, 'upperarm_r': F * 0.55 - S * 0.15 - U, 'lowerarm_l': F - U * 0.05, 'lowerarm_r': F - U * 0.05},
    }
    child_of = {'upperarm_l': 'lowerarm_l', 'upperarm_r': 'lowerarm_r', 'lowerarm_l': 'hand_l', 'lowerarm_r': 'hand_r',
                'thigh_l': 'calf_l', 'thigh_r': 'calf_r', 'calf_l': 'foot_l', 'calf_r': 'foot_r'}
    for pname, targets in poses.items():
        for pb in pose_bones: pb.matrix_basis.identity()
        bpy.context.view_layer.update()
        for bone in ('thigh_l', 'thigh_r', 'calf_l', 'calf_r', 'upperarm_l', 'upperarm_r', 'lowerarm_l', 'lowerarm_r'):
            if bone in targets: aim(bone, child_of[bone], targets[bone])
        dg = bpy.context.evaluated_depsgraph_get()
        import bmesh
        bm = bmesh.new()
        for o in parts:
            ev = o.evaluated_get(dg)
            me = bpy.data.meshes.new_from_object(ev)
            me.transform(o.matrix_world)
            bm.from_mesh(me); bpy.data.meshes.remove(me)
        me = bpy.data.meshes.new('Robot3_%s' % pname); bm.to_mesh(me); bm.free()
        # 前を -Y、足元を原点へ（置くときの向きを箱の仮の形と揃える）
        yaw = math.atan2(F.x, -F.y)
        me.transform(Matrix.Rotation(-yaw, 4, 'Z'))
        zmin = min(v.co.z for v in me.vertices); me.transform(Matrix.Translation((0, 0, -zmin)))
        me.materials.clear(); me.materials.append(mat)
        for p in me.polygons: p.use_smooth = True
        _ROBOT3[pname] = me
    return _ROBOT3


MECH_DIR = r'G:\Fab\SciFiMech\MPMECH'     # Sci-fi Mech（Dspazio、標準ライセンス）。UE から ue_export_fab.py で書き出したもの
_MECH = {}


def mech_material(tag, tint, dark):
    """Sci-fi Mech の材質。BC は灰色で、UE では材質の値で色を付けるので、マスク（TX_MASKS の R）で工業の色と暗い金属に塗り分ける。
    法線は UE（DirectX、Y−）なので緑を反転して Blender（OpenGL、Y+）に合わせる。ORM は R = AO、G = 粗さ、B = 金属度。"""
    mat = bpy.data.materials.get('M_Mech' + tag) or bpy.data.materials.new('M_Mech' + tag)
    nt, b = nodes_of(mat)
    tex = os.path.join(MECH_DIR, 'TEXTURES')
    def img(name, noncolor):
        im = bpy.data.images.load(os.path.join(tex, name), check_existing=True)
        im.colorspace_settings.name = 'Non-Color' if noncolor else 'sRGB'
        n = nt.nodes.new('ShaderNodeTexImage'); n.image = im
        return n
    sock = lambda socks, ident: next(s for s in socks if s.identifier == ident)
    bc, orm, nrm, mask = img('TX_MAT%s_BC.png' % tag, False), img('TX_MAT%s_ORM.png' % tag, True), img('TX_MAT%s_NMR.png' % tag, True), img('TX_MASKS.png', True)
    sep_m = nt.nodes.new('ShaderNodeSeparateColor'); nt.links.new(mask.outputs['Color'], sep_m.inputs['Color'])
    paint = nt.nodes.new('ShaderNodeMix'); paint.data_type = 'RGBA'
    sock(paint.inputs, 'A_Color').default_value = (*dark, 1); sock(paint.inputs, 'B_Color').default_value = (*tint, 1)
    nt.links.new(sep_m.outputs['Red'], paint.inputs['Factor'])
    mul = nt.nodes.new('ShaderNodeMix'); mul.data_type = 'RGBA'; mul.blend_type = 'MULTIPLY'; mul.inputs['Factor'].default_value = 1.0
    nt.links.new(bc.outputs['Color'], sock(mul.inputs, 'A_Color')); nt.links.new(sock(paint.outputs, 'Result_Color'), sock(mul.inputs, 'B_Color'))
    sep = nt.nodes.new('ShaderNodeSeparateColor'); nt.links.new(orm.outputs['Color'], sep.inputs['Color'])
    ao = nt.nodes.new('ShaderNodeMix'); ao.data_type = 'RGBA'; ao.blend_type = 'MULTIPLY'; ao.inputs['Factor'].default_value = 0.8
    nt.links.new(sock(mul.outputs, 'Result_Color'), sock(ao.inputs, 'A_Color')); nt.links.new(sep.outputs['Red'], sock(ao.inputs, 'B_Color'))
    nt.links.new(sock(ao.outputs, 'Result_Color'), b.inputs['Base Color'])
    nt.links.new(sep.outputs['Green'], b.inputs['Roughness']); nt.links.new(sep.outputs['Blue'], b.inputs['Metallic'])
    sn = nt.nodes.new('ShaderNodeSeparateColor'); nt.links.new(nrm.outputs['Color'], sn.inputs['Color'])
    inv = nt.nodes.new('ShaderNodeMath'); inv.operation = 'SUBTRACT'; inv.inputs[0].default_value = 1.0; nt.links.new(sn.outputs['Green'], inv.inputs[1])
    cn = nt.nodes.new('ShaderNodeCombineColor')
    nt.links.new(sn.outputs['Red'], cn.inputs['Red']); nt.links.new(inv.outputs[0], cn.inputs['Green']); nt.links.new(sn.outputs['Blue'], cn.inputs['Blue'])
    nm = nt.nodes.new('ShaderNodeNormalMap'); nt.links.new(cn.outputs['Color'], nm.inputs['Color']); nt.links.new(nm.outputs['Normal'], b.inputs['Normal'])
    em_path = os.path.join(tex, 'TX_MAT%s_EM.png' % tag)
    if os.path.exists(em_path):
        em = img('TX_MAT%s_EM.png' % tag, False)
        tint_e = nt.nodes.new('ShaderNodeMix'); tint_e.data_type = 'RGBA'; tint_e.blend_type = 'MULTIPLY'; tint_e.inputs['Factor'].default_value = 1.0
        sock(tint_e.inputs, 'B_Color').default_value = (*C_CYAN, 1)
        nt.links.new(em.outputs['Color'], sock(tint_e.inputs, 'A_Color')); nt.links.new(sock(tint_e.outputs, 'Result_Color'), b.inputs['Emission Color'])
        b.inputs['Emission Strength'].default_value = 15.0
    return mat


def mech_source(hidden):
    """Sci-fi Mech を読み、骨格の休止の姿勢のまま 1 つの静止メッシュにする（Robot 3 と同じく、置くときはメッシュを共有する）。"""
    if _MECH: return _MECH
    fbx = os.path.join(MECH_DIR, 'MESHES', 'SK_MPMECH_LOD0.fbx')
    if not os.path.exists(fbx): return _MECH
    from mathutils import Matrix
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=fbx)
    new = [o for o in bpy.data.objects if o not in before]
    for o in new:
        for c in o.users_collection: c.objects.unlink(o)
        hidden.objects.link(o)
    body = next(o for o in new if o.type == 'MESH')
    bpy.context.view_layer.update()
    mats = {'MAT_MPMECH_01_MASTER': mech_material('1', (0.85, 0.52, 0.08), (0.06, 0.065, 0.07)),
            'MAT_MPMECH_02_MASTER': mech_material('2', (0.30, 0.31, 0.33), (0.05, 0.05, 0.055))}
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(body.evaluated_get(dg))
    me.transform(body.matrix_world)
    me.name = 'Mech_rest'
    for i, slot in enumerate(body.material_slots):
        if slot.material and slot.material.name in mats: me.materials[i] = mats[slot.material.name]
    zmin = min(v.co.z for v in me.vertices); me.transform(Matrix.Translation((0, 0, -zmin)))
    for p in me.polygons: p.use_smooth = True
    _MECH['rest'] = me
    return _MECH


def mech(name, loc, yaw):
    if not _MECH: return None
    ob = link(bpy.data.objects.new(name, _MECH['rest'])); ob.location = loc; ob.rotation_euler = (0, 0, yaw)
    return ob


# ---------------------------------------------------------------- 部品
def android(name, loc, yaw, M, carrying=False, pose=0.0):
    if _ROBOT3:
        key = 'carry' if carrying else ('walk' if abs(pose) > 0.1 else 'stand')
        ob = link(bpy.data.objects.new(name, _ROBOT3[key])); ob.location = loc; ob.rotation_euler = (0, 0, yaw)
        if carrying:
            crate = box(name + '_crate', (0.50, 0.36, 0.32), (0, -0.42, 1.02), M['crate']); crate.parent = ob
            lamp = box(name + '_crate_l', (0.32, 0.02, 0.03), (0, -0.605, 1.08), M['e_orange']); lamp.parent = ob
        return ob
    return android_blocks(name, loc, yaw, M, carrying, pose)


def disc_bot(name, loc, yaw, M):
    """円盤の清掃・点検ロボット（直径 0.9 m）。縁の光の輪、上のセンサーの半球、前の回転ブラシ。"""
    root = link(bpy.data.objects.new(name, None)); root.location = loc; root.rotation_euler = (0, 0, yaw)
    def P(ob): ob.parent = root; return ob
    P(cyl(name + '_body', 0.45, 0.16, (0, 0, 0.12), M['body'], 'Z', 32))
    P(cyl(name + '_ring', 0.455, 0.025, (0, 0, 0.09), M['e_cyan'], 'Z', 32))
    P(cyl(name + '_top', 0.30, 0.04, (0, 0, 0.22), M['dark'], 'Z', 32))
    P(cyl(name + '_sensor', 0.08, 0.10, (0, -0.15, 0.27), M['e_eye'], 'Z', 16))
    for s in (-1, 1):
        P(cyl(name + '_brush%d' % s, 0.10, 0.02, (0.30 * s, -0.33, 0.04), M['e_orange'], 'Z', 12))
    return root


def rail_arm(name, loc, yaw, M, reach=2.6):
    """天井のレールから吊るした工業用アーム（関節 3 つ・先端の工具と溶接の光）。"""
    root = link(bpy.data.objects.new(name, None)); root.location = loc; root.rotation_euler = (0, 0, yaw)
    def P(ob): ob.parent = root; return ob
    P(box(name + '_carriage', (1.0, 1.4, 0.5), (0, 0, 0), M['metal']))
    P(cyl(name + '_turret', 0.35, 0.5, (0, 0, -0.5), M['crate'], 'Z', 20))
    P(box(name + '_upper', (0.32, 0.32, reach), (0, -0.4, -0.75 - reach / 2), M['crate']))
    P(cyl(name + '_elbow', 0.24, 0.45, (0, -0.4, -0.75 - reach), M['dark'], 'X', 20))
    P(box(name + '_fore', (0.24, reach * 0.9, 0.24), (0, -0.4 - reach * 0.45, -0.75 - reach), M['crate']))
    P(cyl(name + '_wrist', 0.14, 0.4, (0, -0.4 - reach * 0.9, -0.95 - reach), M['dark'], 'Z', 16))
    P(box(name + '_spark', (0.06, 0.06, 0.06), (0, -0.4 - reach * 0.9, -1.2 - reach), M['e_white']))
    sp = point_light(name + '_spark_l', (0, -0.4 - reach * 0.9, -1.25 - reach), (0.7, 0.85, 1.0), 400, 0.05); sp.parent = root
    return root


def wall_crawler(name, loc, face_dir, M, rng):
    """壁を這う多脚の点検機。胴（扁平な楕円の箱）と 8 本の細い脚、前の赤い目の列。face_dir は壁から外への向き（+1 = +X）。"""
    root = link(bpy.data.objects.new(name, None)); root.location = loc
    root.rotation_euler = (0, math.radians(-90 * face_dir), rng.random() * 6.28)
    def P(ob): ob.parent = root; return ob
    P(cyl(name + '_body', 0.55, 0.30, (0, 0, 0.35), M['vehicle'], 'Z', 24))
    P(cyl(name + '_back', 0.35, 0.18, (0, 0.1, 0.55), M['dark'], 'Z', 20))
    for k in range(4):
        P(box(name + '_eye%d' % k, (0.05, 0.03, 0.04), (-0.12 + k * 0.08, -0.52, 0.42), M['e_red']))
    for k in range(8):
        a = math.radians(25 + (k % 4) * 43) * (1 if k < 4 else -1) + (0 if k < 4 else math.pi)
        dx, dy = math.cos(a), math.sin(a)
        P(cyl(name + '_leg%d' % k, 0.025, 0.9, (dx * 0.75, dy * 0.75, 0.45), M['pipe'], 'Z', 6)).rotation_euler = (dy * 0.9, -dx * 0.9, 0)
        P(box(name + '_foot%d' % k, (0.06, 0.06, 0.06), (dx * 1.05, dy * 1.05, 0.05), M['e_cyan']))
    return root


def android_blocks(name, loc, yaw, M, carrying=False, pose=0.0):
    """作業用アンドロイド（身長約 1.65 m）。胴・頭（発光の目の帯）・腕・脚を箱と円柱で組む。"""
    root = bpy.data.objects.new(name, None); root.location = loc; root.rotation_euler = (0, 0, yaw); link(root)
    parts = []
    def P(ob): ob.parent = root; parts.append(ob); return ob
    P(box(name + '_pelvis', (0.34, 0.22, 0.16), (0, 0, 0.92), M['body']))
    P(box(name + '_torso', (0.42, 0.26, 0.46), (0, 0, 1.22), M['body']))
    P(box(name + '_chest', (0.30, 0.04, 0.18), (0, -0.14, 1.30), M['dark']))
    P(box(name + '_core', (0.10, 0.02, 0.04), (0, -0.165, 1.30), M['e_cyan']))
    P(cyl(name + '_head', 0.12, 0.22, (0, 0, 1.58), M['body'], 'Z', 16))
    P(box(name + '_visor', (0.18, 0.03, 0.045), (0, -0.115, 1.60), M['e_eye']))
    P(cyl(name + '_neck', 0.05, 0.10, (0, 0, 1.47), M['joint'], 'Z', 10))
    P(cyl(name + '_antenna', 0.008, 0.18, (0.07, 0.03, 1.77), M['pipe'], 'Z', 6))
    P(box(name + '_antenna_l', (0.025, 0.025, 0.025), (0.07, 0.03, 1.86), M['e_red']))
    P(box(name + '_pack', (0.30, 0.14, 0.34), (0, 0.19, 1.26), M['dark']))
    P(box(name + '_pack_l', (0.02, 0.02, 0.26), (0.16, 0.19, 1.26), M['e_cyan_flow_z']))
    for s in (-1, 1):
        P(cyl(name + '_shoulder%d' % s, 0.08, 0.10, (0.25 * s, 0, 1.42), M['joint'], 'X', 12))
        P(box(name + '_pad%d' % s, (0.14, 0.24, 0.05), (0.27 * s, 0, 1.49), M['body']))
    for s in (-1, 1):
        sw = pose * s
        P(cyl(name + '_thigh%d' % s, 0.06, 0.42, (0.10 * s, 0.05 * sw, 0.66), M['joint'], 'Z', 10))
        P(cyl(name + '_shin%d' % s, 0.05, 0.42, (0.10 * s, -0.04 * sw, 0.24), M['body'], 'Z', 10))
        P(box(name + '_foot%d' % s, (0.10, 0.22, 0.06), (0.10 * s, -0.04 - 0.04 * sw, 0.03), M['dark']))
        arm_y = -0.22 if carrying else 0.05 * sw
        P(cyl(name + '_arm%d' % s, 0.045, 0.52, (0.27 * s, arm_y * 0.5, 1.18), M['joint'], 'Z', 10))
    if carrying:
        P(box(name + '_crate', (0.46, 0.34, 0.30), (0, -0.36, 1.05), M['crate']))
        P(box(name + '_crate_l', (0.30, 0.02, 0.03), (0, -0.535, 1.10), M['e_orange']))
    return root


def cargo_bot(name, loc, yaw, M, rng):
    """貨物運搬ロボット（倉庫の自動搬送台車のような低い平台にコンテナを載せる）。前の灯り、側面の光の帯、下面の光。"""
    root = link(bpy.data.objects.new(name, None)); root.location = loc; root.rotation_euler = (0, 0, yaw)
    def P(ob): ob.parent = root; return ob
    P(box(name + '_base', (1.5, 2.4, 0.32), (0, 0, 0.22), M['vehicle']))
    P(box(name + '_skirt', (1.56, 2.46, 0.06), (0, 0, 0.07), M['dark']))
    for s in (-1, 1):
        P(box(name + '_strip%d' % s, (0.02, 2.2, 0.04), (0.76 * s, 0, 0.26), M['e_cyan_flow_y']))
        P(box(name + '_lamp%d' % s, (0.28, 0.02, 0.06), (0.5 * s, -1.21, 0.28), M['e_white']))
    P(box(name + '_glow', (1.2, 2.0, 0.02), (0, 0, 0.03), M['e_hover']))
    h = 0.9 + 0.5 * rng.random()
    P(box(name + '_container', (1.3, 2.1, h), (0, 0, 0.38 + h / 2), M['crate'] if rng.random() < 0.5 else M['metal']))
    P(box(name + '_tag', (0.02, 0.4, 0.06), (0.66, 0.6, 0.38 + h * 0.8), M['e_orange']))
    sp = spot(name + '_spot', (0, -1.3, 0.3), (0, -12, 0.0), C_WHITE, 250, 60); sp.parent = root
    return root


def drone(name, loc, yaw, M, scale=1.0):
    root = bpy.data.objects.new(name, None); root.location = loc; root.rotation_euler = (0, 0, yaw); root.scale = (scale,) * 3; link(root)
    def P(ob): ob.parent = root; return ob
    P(box(name + '_hull', (3.0, 5.0, 1.0), (0, 0, 0), M['vehicle']))
    for sx in (-1, 1):
        for sy in (-1, 1):
            P(cyl(name + '_rotor%d%d' % (sx, sy), 0.9, 0.12, (2.0 * sx, 2.2 * sy, 0.3), M['dark'], 'Z', 16))
            P(cyl(name + '_ring%d%d' % (sx, sy), 0.95, 0.03, (2.0 * sx, 2.2 * sy, 0.38), M['e_cyan'], 'Z', 24))
    P(box(name + '_beacon', (0.3, 0.3, 0.15), (0, -2.4, 0.3), M['e_red']))
    P(box(name + '_belly', (1.6, 3.0, 0.03), (0, 0, -0.52), M['e_white']))
    return root


def machine_unit(name, loc, yaw, M, rng, dims=None):
    """壁際の設備（変電・ポンプ）: 箱、配管、扇風口、状態灯。dims=(幅, 奥行, 高さ) を与えると乱数を使わず固定の寸法にする。"""
    root = bpy.data.objects.new(name, None); root.location = loc; root.rotation_euler = (0, 0, yaw); link(root)
    def P(ob): ob.parent = root; return ob
    w, d, h = dims if dims else (1.4 + rng.random(), 1.0 + 0.6 * rng.random(), 1.6 + 1.2 * rng.random())
    P(box(name + '_box', (w, d, h), (0, 0, h / 2), M['metal']))
    P(box(name + '_lid', (w + 0.1, d + 0.1, 0.08), (0, 0, h + 0.04), M['dark']))
    P(cyl(name + '_fan', 0.32, 0.06, (0, -d / 2 - 0.02, h * 0.6), M['dark'], 'Y', 20))
    for k in range(3):
        P(box(name + '_led%d' % k, (0.06, 0.02, 0.04), (-w / 2 + 0.2 + k * 0.12, -d / 2 - 0.01, h - 0.2), M['e_orange' if k == 2 else 'e_cyan']))
    P(cyl(name + '_pipe', 0.09, h, (w / 2 + 0.12, 0, h / 2), M['pipe'], 'Z', 12))
    P(box(name + '_pipe_l', (0.02, 0.02, h * 0.9), (w / 2 + 0.21, 0, h / 2), M['e_cyan_flow_z']))
    return root


# ---------------------------------------------------------------- 規則的な設備（乱数を使わない。通りに沿った一定の間隔 BAY m の「区画」の繰り返し）
# 区画（y_b = BAY_Y0 + BAY * m）の中の位置（y_b からの距離。両側の壁で同じ）:
#   +0   構造柱（壁の足元から z=24 まで）と、通りを渡るアーチ状のリブ付き梁、床の横断排水溝
#   +2, +22  動力の箱（同じ寸法）
#   +4, +12, +20  配管の分岐ユニット（縦管と 2 本の横の導管の継ぎ手・弁）。+8, +16 は伸縮継ぎ手
#   +4.4〜+11.6 と +12.4〜+19.6  壁面の 2 つの枠。左の壁は [貨物ゲート+リフト, 充電ドック 4 基] の順、右の壁は逆
#   +12  排熱・換気塔（z=26〜）、床の点検ハッチ（x=±5.6）
# 壁際には全長の縦の排水溝、2 本の導管、キャットウォークが通る。
BAY = 24.0
BAY_Y0 = -24.0
BAY_COUNT = 22
Y_END = BAY_Y0 + BAY * BAY_COUNT
WALL_X = EDGE + 0.5            # 建物の通りに面した壁の面（|x|）
Z_DUCT_LO, Z_DUCT_HI, Z_CATWALK = 4.6, 8.8, 6.4
Z_SPRING, ARCH_RISE, COLUMN_D = 24.0, 6.0, 0.75    # アーチの起点の高さ、せり上がり、柱の中心の壁からの深さ
DOCK_BANK = (12.4, 4.4)        # 充電ドック 4 基の枠の始点（左の壁, 右の壁）
GATE_SLOT = (4.4, 12.4)        # 貨物ゲート+リフトの枠の始点（左の壁, 右の壁）


def wx(s, d):
    """壁（s=−1 が左、+1 が右）の面から通りの側へ d m の x。"""
    return s * (WALL_X - d)


def wbox(name, s, size, d, y, z, mat, rot=None):
    return box(name, size, (wx(s, d), y, z), mat, rot=rot)


def wcyl(name, s, r, length, d, y, z, mat, axis='Y', seg=16):
    return cyl(name, r, length, (wx(s, d), y, z), mat, axis, seg)


def bay_y(m):
    return BAY_Y0 + BAY * m


def charging_dock(name, s, y, M, occupied=True):
    """充電・待機ドック: 壁の凹み（幅 1.5・奥行 1.15・高さ 0.9。上と両側の板で囲み、前は開く）に円盤ロボットが収まる。
    凹みの前の縁（上・両側・床）に導線の光、凹みの上から導管へ立ち上がる給電の導線。"""
    W, D, H, t = 1.5, 1.15, 0.9, 0.07
    wbox(name + '_back', s, (0.04, W, H), 0.02, y, H / 2, M['dark'])
    wbox(name + '_top', s, (D, W, t), D / 2, y, H, M['steel'])
    for k in (-1, 1):
        wbox(name + '_side%d' % k, s, (D, t, H), D / 2, y + k * (W / 2 - t / 2), H / 2, M['steel'])
        wbox(name + '_edge%d' % k, s, (0.03, 0.035, H - 0.06), D + 0.012, y + k * (W / 2 - 0.05), H / 2, M['e_cyan'])
    wbox(name + '_edge_top', s, (0.03, W - 0.1, 0.035), D + 0.012, y, H - 0.06, M['e_cyan'])
    wbox(name + '_edge_floor', s, (0.03, W - 0.1, 0.012), D + 0.012, y, 0.008, M['e_cyan'])
    wcyl(name + '_pad', s, 0.5, 0.02, 0.62, y, 0.011, M['e_hover'], 'Z', 24)
    wbox(name + '_ceil', s, (D - 0.15, W - 0.25, 0.02), D / 2 + 0.05, y, H - 0.05, M['e_dock'])     # 凹みの天井の面の光（中の円盤を照らす）
    wbox(name + '_feed', s, (0.05, 0.5, 0.05), 0.05, y, 0.45, M['e_orange'])
    wcyl(name + '_conduit', s, 0.05, 3.7, 0.30, y, H + 0.07 + 1.85, M['pipe'], 'Z', 8)
    wbox(name + '_conduit_l', s, (0.03, 0.03, 3.7), 0.355, y, H + 0.07 + 1.85, M['e_cyan_flow_z'])
    if occupied:
        disc_bot(name + '_bot', (wx(s, 0.62), y, 0.03), -s * math.pi / 2, M)


def charging_dock_bank(s, m, M):
    y0 = bay_y(m) + DOCK_BANK[0 if s < 0 else 1]
    for k in range(4):
        y = y0 + 0.9 + 1.8 * k            # 幅 1.5 + 隙間 0.3 = ピッチ 1.8
        charging_dock('dock_%d_%d_%d' % (s, m, k), s, y, M, occupied=((k + m) % 4 != 3))   # 4 基に 1 基は空き（円盤は出払っている）


def cargo_gate(name, s, y, M):
    """貨物の積み替えゲート: 柱と梁の枠（幅 4.0・高さ 3.0）、半分下りた巻き上げ扉、開口の縁の導線、床の積み替え区画（橙の枠）と、
    区画の上の受け台（縁に光の流れ）に貨物。"""
    gw, gh, pw = 4.0, 3.0, 0.35
    wbox(name + '_back', s, (0.05, gw, gh), 0.03, y, gh / 2, M['dark'])
    for k in (-1, 1):
        wbox(name + '_post%d' % k, s, (0.7, pw, gh + 0.4), 0.35, y + k * (gw / 2 + pw / 2), (gh + 0.4) / 2, M['steel'])
        wbox(name + '_edge%d' % k, s, (0.03, 0.04, gh), 0.715, y + k * (gw / 2), gh / 2, M['e_orange'])
    wbox(name + '_lintel', s, (0.7, gw + 2 * pw, 0.4), 0.35, y, gh + 0.2, M['steel'])
    wbox(name + '_lintel_l', s, (0.03, gw + 2 * pw - 0.1, 0.05), 0.715, y, gh + 0.2, M['e_cyan_flow_y'])
    for k in range(5):                                # 巻き上げ扉の板（上から 1 m 下りている）
        wbox(name + '_slat%d' % k, s, (0.08, gw - 0.1, 0.17), 0.12, y, gh - 0.1 - k * 0.2, M['dark'])
    wbox(name + '_slat_l', s, (0.04, gw - 0.1, 0.04), 0.17, y, gh - 1.05, M['e_orange'])
    d0, d1, zw, lw = 0.9, 4.7, gw + 0.6, 0.1          # 積み替え区画: 壁から 0.9〜4.7 m
    wbox(name + '_zone_f', s, (lw, zw, 0.02), d1, y, 0.011, M['e_orange'])
    for k in (-1, 1):
        wbox(name + '_zone_s%d' % k, s, (d1 - d0, lw, 0.02), (d0 + d1) / 2, y + k * (zw / 2), 0.011, M['e_orange'])
    wbox(name + '_table', s, (2.4, 1.8, 0.45), 2.1, y, 0.225, M['dark'])
    wbox(name + '_table_top', s, (2.4, 1.8, 0.04), 2.1, y, 0.47, M['metal'])
    for k in (-1, 1):
        wbox(name + '_table_l%d' % k, s, (2.4, 0.03, 0.03), 2.1, y + k * 0.9, 0.495, M['e_cyan_flow_x'])
    wbox(name + '_cargo', s, (1.2, 1.2, 0.8), 2.1, y, 0.89, M['crate'])
    wbox(name + '_cargo_l', s, (0.02, 0.6, 0.05), 1.49, y, 1.15, M['e_orange'])


def cargo_lift(name, s, y, M):
    """昇降リフト: 2 本のレール（z=0〜11）、上の駆動部、床から 2.4 m で待機する台（縁に光、貨物）、駆動部から吊る 2 本のケーブル。"""
    rh = 11.0
    for k in (-1, 1):
        wbox(name + '_rail%d' % k, s, (0.24, 0.24, rh), 0.62, y + k * 0.9, rh / 2, M['steel'])
        wbox(name + '_rail_l%d' % k, s, (0.03, 0.04, rh), 0.75, y + k * 0.9, rh / 2, M['e_cyan_flow_z'])
        wcyl(name + '_cable%d' % k, s, 0.03, rh - 2.5, 1.45, y + k * 0.7, 2.5 + (rh - 2.5) / 2, M['dark'], 'Z', 6)
    wbox(name + '_head', s, (0.7, 2.3, 0.5), 0.6, y, rh + 0.25, M['dark'])
    wbox(name + '_head_l', s, (0.03, 2.1, 0.05), 0.96, y, rh + 0.25, M['e_cyan'])
    wbox(name + '_deck', s, (1.5, 2.0, 0.14), 1.45, y, 2.4, M['grate'])
    wbox(name + '_deck_l', s, (0.03, 1.9, 0.04), 2.215, y, 2.4, M['e_orange'])
    wbox(name + '_cargo', s, (1.0, 1.2, 0.8), 1.4, y, 2.87, M['crate'])


def structural_column(name, s, y, M):
    """構造柱: 壁の足元から z=24 まで。ベースプレート、一定間隔（z=3,8,13,18,22）の帯、前面の 2 枚のリブ、縦の導線。"""
    h = 24.0
    wbox(name + '_body', s, (1.2, 0.9, h), COLUMN_D, y, h / 2, M['steel'])
    wbox(name + '_base', s, (1.7, 1.5, 0.3), 0.9, y, 0.15, M['dark'])
    for z in (3.0, 8.0, 13.0, 18.0, 22.0):
        wbox(name + '_band%d' % int(z), s, (1.4, 1.1, 0.12), COLUMN_D + 0.03, y, z, M['dark'])
    for k in (-1, 1):
        wbox(name + '_fin%d' % k, s, (0.35, 0.08, 22.0), 1.5, y + k * 0.34, 11.5, M['steel'])
    wbox(name + '_line', s, (0.03, 0.06, 22.0), 1.37, y, 11.5, M['e_cyan_flow_z'])
    wbox(name + '_cap', s, (1.4, 1.2, 0.6), COLUMN_D, y, h, M['dark'])


def street_arch(name, y, M, n=14):
    """通りを渡るアーチ状のリブ付き梁: 両側の柱の頭（z=24）から中央（z=30）まで放物線。I 形の断面（腹板と上下の縁）、
    区間ごとのリブ板（補剛）、下面に導線の光。"""
    xe = WALL_X - COLUMN_D
    zf = lambda x: Z_SPRING + ARCH_RISE * (1 - (x / xe) ** 2)
    xs = [-xe + 2 * xe * i / n for i in range(n + 1)]
    for i in range(n):
        x0, x1 = xs[i], xs[i + 1]
        z0, z1 = zf(x0), zf(x1)
        ln = math.hypot(x1 - x0, z1 - z0)
        phi = math.atan2(z1 - z0, x1 - x0)
        rot = (0, -phi, 0)
        mx, mz = (x0 + x1) / 2, (z0 + z1) / 2
        nx, nz = -math.sin(phi), math.cos(phi)       # 梁の上向きの法線
        box('%s_web%d' % (name, i), (ln + 0.02, 0.30, 0.50), (mx, y, mz), M['steel'], rot=rot)
        for sg, tag in ((1, 'top'), (-1, 'bot')):
            box('%s_%s%d' % (name, tag, i), (ln + 0.02, 1.0, 0.08), (mx + nx * 0.29 * sg, y, mz + nz * 0.29 * sg), M['steel'], rot=rot)
        box('%s_rib%d' % (name, i), (0.09, 0.88, 0.50), (mx, y, mz), M['dark'], rot=rot)
        box('%s_line%d' % (name, i), (ln, 0.06, 0.05), (mx - nx * 0.36, y, mz - nz * 0.36), M['e_cyan'], rot=rot)
    for s in (-1, 1):
        box('%s_node%d' % (name, s), (1.4, 1.4, 0.6), (s * xe, y, Z_SPRING), M['dark'])


def pipe_unit(name, s, y, M):
    """配管の分岐ユニット: 縦管（z=0〜26）が 2 本の横の導管（z=4.6 と 8.8）と交わる T 継ぎ手（箱とフランジ）、
    下の導管の +1.5 m に仕切り弁、上の導管の −1.5 m に仕切り弁（胴・軸・ハンドル・状態灯）。"""
    wcyl(name + '_riser', s, 0.14, 26.0, 0.15, y, 13.0, M['pipe'], 'Z', 12)
    wbox(name + '_riser_l', s, (0.03, 0.03, 26.0), 0.30, y, 13.0, M['e_cyan_flow_z'])
    for tag, zd, dy, lamp in (('lo', Z_DUCT_LO, 1.5, 'e_orange'), ('hi', Z_DUCT_HI, -1.5, 'e_cyan')):
        wbox('%s_t_%s' % (name, tag), s, (0.62, 0.62, 0.62), 0.15, y, zd, M['steel'])
        for k in (-1, 1):
            wcyl('%s_fl_%s%d' % (name, tag, k), s, 0.34, 0.08, 0.15, y + k * 0.42, zd, M['dark'], 'Y', 16)
        yv = y + dy
        wcyl('%s_vb_%s' % (name, tag), s, 0.30, 0.55, 0.15, yv, zd, M['steel'], 'Y', 16)
        wcyl('%s_vs_%s' % (name, tag), s, 0.09, 0.7, 0.15, yv, zd + 0.5, M['pipe'], 'Z', 10)
        wcyl('%s_vw_%s' % (name, tag), s, 0.28, 0.04, 0.15, yv, zd + 0.9, M['dark'], 'Z', 16)
        wbox('%s_vl_%s' % (name, tag), s, (0.06, 0.06, 0.06), 0.40, yv, zd + 0.45, M[lamp])


def expansion_joint(name, s, y, M):
    """伸縮継ぎ手（蛇腹）: 両方の導管に、胴と 4 本のリング。"""
    for tag, zd in (('lo', Z_DUCT_LO), ('hi', Z_DUCT_HI)):
        wcyl('%s_b_%s' % (name, tag), s, 0.27, 0.7, 0.15, y, zd, M['dark'], 'Y', 16)
        for k in range(4):
            wcyl('%s_r%d_%s' % (name, k, tag), s, 0.31, 0.05, 0.15, y - 0.27 + k * 0.18, zd, M['steel'], 'Y', 16)


def power_cabinet(name, s, y, M):
    """動力の箱（幅 1.8・奥行 1.2・高さ 2.2、同じ寸法。前面を通りに向ける）。"""
    machine_unit(name, (wx(s, 0.6 + 0.6), y, 0.0), -s * math.pi / 2, M, None, dims=(1.8, 1.2, 2.2))


def vent_tower(name, s, y, M):
    """排熱・換気塔（壁の上部、z=26〜30.2）: 箱、中の橙の発光（排熱）、前の傾いたルーバー 8 枚、上の 2 本の排気筒と縁の光。"""
    z0, w = 26.0, 2.4
    wbox(name + '_body', s, (1.5, w, 4.2), 0.75, y, z0 + 2.1, M['steel'])
    wbox(name + '_glow', s, (0.05, w - 0.4, 3.4), 1.52, y, z0 + 2.1, M['e_vent'])
    for k in range(8):
        wbox('%s_louver%d' % (name, k), s, (0.34, w - 0.3, 0.05), 1.66, y, z0 + 0.5 + k * 0.45, M['dark'], rot=(0, -s * math.radians(35), 0))
    wbox(name + '_cap', s, (1.7, w + 0.2, 0.2), 0.85, y, z0 + 4.3, M['dark'])
    for k in (-1, 1):
        wcyl('%s_stack%d' % (name, k), s, 0.38, 1.8, 0.95, y + k * 0.65, z0 + 5.3, M['pipe'], 'Z', 14)
        wcyl('%s_ring%d' % (name, k), s, 0.405, 0.06, 0.95, y + k * 0.65, z0 + 6.17, M['e_orange'], 'Z', 14)


def floor_hatch(name, x, y, M):
    """床の点検ハッチ: 縁の枠（1.5 m 角）、板（1.3 m 角）、取っ手の凹み、縁の 1 辺に状態の光。"""
    box(name + '_frame', (1.5, 1.5, 0.014), (x, y, 0.007), M['grate'])
    box(name + '_plate', (1.3, 1.3, 0.024), (x, y, 0.012), M['metal'])
    box(name + '_grip', (0.5, 0.1, 0.03), (x, y, 0.014), M['dark'])
    box(name + '_led', (1.2, 0.03, 0.01), (x, y - 0.68, 0.016), M['e_cyan'])


def drain_trench(name, y, M):
    """横断排水溝: 通りの幅いっぱい（壁際の縦の溝の間）に暗い溝と、0.8 m ごとの格子。光の線の下になる。"""
    ln = 2 * (EDGE - 1.0)
    box(name + '_slot', (ln, 0.5, 0.012), (0, y, 0.006), M['dark'])
    for k in range(int(ln // 0.8)):
        box('%s_bar%d' % (name, k), (0.1, 0.46, 0.02), (-ln / 2 + 0.4 + k * 0.8, y, 0.01), M['grate'])


def regular_equipment(M):
    """区画の繰り返しとして、規則的な設備をすべて置く。"""
    y_a, y_b = BAY_Y0, Y_END
    mid, length = (y_a + y_b) / 2, y_b - y_a
    for s in (-1, 1):
        # 全長の導管（下は青の流れ、上は橙の流れ）と、その上の太いダクト（固定の半径と高さ）、壁際の縦の排水溝
        for tag, zd, mat in (('lo', Z_DUCT_LO, M['e_cyan_flow_y']), ('hi', Z_DUCT_HI, M['e_orange_flow_y'])):
            wcyl('duct_%s_%d' % (tag, s), s, 0.22, length, 0.15, mid, zd, M['pipe'], 'Y', 14)
            wbox('duct_l_%s_%d' % (tag, s), s, (0.04, length, 0.05), 0.38, mid, zd, mat)
        for z in (12.5, 16.0, 19.5):
            wcyl('duct_hi_%d_%d' % (int(z * 10), s), s, 0.5, length, 0.7, mid, z, M['metal'], 'Y', 16)
        box('gutter_%d' % s, (0.35, length, 0.012), (s * (EDGE - 0.85), mid, 0.006), M['dark'])
        # キャットウォーク（全長、床から 6.4 m。縁の光、手すり、2.5 m ごとの支柱）
        wbox('catwalk_%d' % s, s, (1.6, length, 0.12), 1.05, mid, Z_CATWALK, M['grate'])
        wbox('catwalk_l_%d' % s, s, (0.05, length, 0.05), 1.83, mid, Z_CATWALK - 0.02, M['e_orange'])
        wbox('rail_%d' % s, s, (0.04, length, 0.04), 1.83, mid, Z_CATWALK + 1.0, M['pipe'])
        for k in range(int(length // 2.5)):
            wbox('post_%d_%d' % (s, k), s, (0.04, 0.04, 1.0), 1.83, y_a + 1.25 + k * 2.5, Z_CATWALK + 0.5, M['pipe'])
    for m in range(BAY_COUNT):
        yb = bay_y(m)
        street_arch('arch_%d' % m, yb, M)
        drain_trench('trench_%d' % m, yb, M)
        for x in (-5.6, 5.6):
            floor_hatch('hatch_%d_%d' % (m, int(x)), x, yb + 12.0, M)
        for s in (-1, 1):
            tag = '%d_%d' % (s, m)
            structural_column('col_' + tag, s, yb, M)
            power_cabinet('cab_a_' + tag, s, yb + 2.0, M)
            power_cabinet('cab_b_' + tag, s, yb + 22.0, M)
            for off in (4.0, 12.0, 20.0):
                pipe_unit('pu_%s_%d' % (tag, int(off)), s, yb + off, M)
            for off in (8.0, 16.0):
                expansion_joint('ej_%s_%d' % (tag, int(off)), s, yb + off, M)
            vent_tower('vent_' + tag, s, yb + 12.0, M)
            g0 = yb + GATE_SLOT[0 if s < 0 else 1]
            cargo_gate('gate_' + tag, s, g0 + 2.5, M)
            cargo_lift('lift_' + tag, s, g0 + 6.2, M)
            charging_dock_bank(s, m, M)


# ---------------------------------------------------------------- 舞台
def clear_data():
    for coll in (bpy.data.objects, bpy.data.meshes, bpy.data.materials, bpy.data.lights, bpy.data.cameras, bpy.data.worlds, bpy.data.images):
        if len(coll): bpy.data.batch_remove(list(coll))
    for c in list(bpy.data.collections): bpy.data.collections.remove(c)
    for a in list(bpy.data.armatures): bpy.data.armatures.remove(a)
    K._MESH_CACHE.clear()
    _ROBOT3.clear()
    _MECH.clear()
    _SHARED.clear()


def build(out_dir, textures_dir=None, seed=7):
    global _coll
    out_dir = os.path.abspath(out_dir); os.makedirs(out_dir, exist_ok=True)
    clear_data()
    sc = bpy.context.scene; sc.name = 'AsteriaStreet'
    _coll = bpy.data.collections.new('Street'); sc.collection.children.link(_coll)
    rng = random.Random(seed)
    textures_dir = textures_dir or os.path.join(HERE, 'out', 'lookdev', 'Textures')

    M = {
        'floor': wet_floor(),
        'metal': metal('M_Metal', (0.06, 0.065, 0.075), 0.38, 0.75),
        'dark': metal('M_Dark', (0.015, 0.016, 0.02), 0.5, 0.5),
        'pipe': metal('M_Pipe', (0.20, 0.21, 0.23), 0.28, 0.9),
        'body': metal('M_AndroidBody', (0.55, 0.56, 0.58), 0.32, 0.8),
        'joint': metal('M_AndroidJoint', (0.05, 0.05, 0.06), 0.4, 0.7),
        'crate': metal('M_Crate', (0.35, 0.22, 0.06), 0.5, 0.3),
        'vehicle': metal('M_Vehicle', (0.12, 0.13, 0.15), 0.25, 0.85),
        'grate': metal('M_Grate', (0.04, 0.04, 0.045), 0.45, 0.8),
        'steel': metal('M_Steel', (0.17, 0.18, 0.20), 0.42, 0.8),      # 構造柱・梁・設備の枠（夜でも輪郭が読める明るさ）
        'e_cyan': emissive('E_Cyan', C_CYAN, 18), 'e_orange': emissive('E_Orange', C_ORANGE, 18),
        'e_white': emissive('E_White', C_WHITE, 40), 'e_red': emissive('E_Red', C_RED, 25),
        'e_eye': emissive('E_Eye', (0.4, 0.9, 1.0), 25),
        'e_hover': emissive('E_Hover', C_CYAN, 10),
        'e_vent': emissive('E_Vent', C_ORANGE, 16),
        'e_dock': emissive('E_Dock', C_CYAN, 3.5),
        'e_cyan_flow_y': emissive('E_CyanFlowY', C_CYAN, 22, 'Y', 9.0),
        'e_orange_flow_y': emissive('E_OrangeFlowY', C_ORANGE, 22, 'Y', 14.0),
        'e_cyan_flow_z': emissive('E_CyanFlowZ', C_CYAN, 22, 'Z', 4.0),
        'e_cyan_flow_x': emissive('E_CyanFlowX', C_CYAN, 22, 'X', 7.0),
    }
    # 取り込んだ資産の元（描かない）。Robot 3 は姿勢ごとの静止メッシュにして、置くときは同じメッシュを共有する
    hidden = bpy.data.collections.new('Sources'); sc.collection.children.link(hidden)
    robot3_variants(hidden)
    mech_source(hidden)
    # 姿勢の評価（骨格の適用）が済んでから隠す（ビューポートで隠したコレクションは依存グラフで評価されない）
    hidden.hide_render = True; hidden.hide_viewport = True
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

    regular_equipment(M)

    # 通りを渡る配管橋（光の輪）。区画の中間（y_b+12）に置く
    for yc, z in ((60.0, 22.0), (132.0, 20.0), (228.0, 22.0), (324.0, 20.0)):
        cyl('bridge_%d' % int(yc), 0.9, 2 * EDGE + 10, (0, yc, z), M['pipe'], 'X', 20)
        cyl('bridge2_%d' % int(yc), 0.5, 2 * EDGE + 10, (0, yc + 2.2, z + 0.6), M['metal'], 'X', 16)
        box('bridge_l_%d' % int(yc), (2 * EDGE + 10, 0.06, 0.06), (0, yc - 0.92, z), M['e_cyan_flow_x'])
        for k in range(7):
            cyl('bridge_ring_%d_%d' % (int(yc), k), 0.95, 0.12, (-EDGE + k * (2 * EDGE / 6), yc, z), M['e_orange'], 'X', 20)

    # 壁際の設備、アンドロイド、貨物運搬ロボット、飛ぶ機体（自動車のような乗り物は無い。人間のいない世界では要らない）
    places = [(-10.5, 14, 0.2, True), (-9.6, 22, 3.0, False), (9.6, 18, -2.9, True), (9.4, 33.5, 3.3, True), (-10.8, 46, 0.0, True),
              (-9.4, 58, 3.1, False), (9.4, 69, 0.05, True), (9.9, 81, 3.0, False), (-10.1, 92, 0.1, False), (9.9, 106, 0.0, True),
              (-9.3, 130.5, 3.1, True), (10.0, 150, 0.0, False)]
    for k, (x, y, yaw, carry) in enumerate(places):
        android('andr_%d' % k, (x, y, 0.0), yaw, M, carry, pose=(k % 3 - 1) * 0.6)
    # 不思議な形の機械: 誘導線に沿って列で進む円盤、壁のダクトを整備する吊りアーム、壁を這う多脚の点検機
    for k, m in enumerate((3, 6, 9)):               # 壁のダクトを整備する吊りアーム: 区画の +20
        rail_arm('arm_%d' % k, (EDGE - 1.0, bay_y(m) + 20.0, 13.5), math.radians(180 if k % 2 else 0), M, 2.4)
    for k, (s, m) in enumerate(((-1, 3), (1, 4), (-1, 6), (1, 8), (-1, 10))):   # 壁を這う点検機: 区画の +16、高さ 20 m
        wall_crawler('crawler_%d' % k, (s * (EDGE + 0.45), bay_y(m) + 16.0, 20.0), s, M, rng)
    # 工業用のメック（Sci-fi Mech。高さ約 3.7 m）: 壁際の設備を整備する 1 体と、通りの奥を歩く 1 体
    mech('mech_0', (9.2, 44.0, 0.0), math.radians(-70))
    mech('mech_1', (-6.5, 150.0, 0.0), math.radians(160))
    for k, (x, y, yaw) in enumerate(((-3.8, 30, math.pi), (-3.8, 33.5, math.pi), (3.8, 120, 0.0), (3.8, 123.2, 0.0), (-3.8, 190, math.pi))):
        cargo_bot('cargo_%d' % k, (x, y, 0.0), yaw, M, rng)    # 誘導線に沿って隊列で進む（前の灯りが濡れた床に映る）
    for k, (x, y, z, yaw, sc_) in enumerate(((6, 75, 34, 0.4, 1.0), (-14, 160, 48, -0.3, 1.3), (20, 240, 62, 0.9, 1.6), (-4, 300, 40, 0.1, 1.2))):
        drone('drone_%d' % k, (x, y, z), yaw, M, sc_)

    # 通りの先の名所の塔（縦の光の線）
    tower = box('hero_tower', (120, 90, 1400), (0, STREET_LEN + 520, 700), M['metal'])
    for k in range(9):
        box('tower_line_%d' % k, (0.8, 0.8, 1380), (-56 + k * 14, STREET_LEN + 474.5, 700), M['e_cyan_flow_z'])
    box('tower_crown', (130, 100, 6), (0, STREET_LEN + 520, 1402), M['e_orange'])

    # 照明の補助（導線の光の回り込み。Cycles の発光メッシュだけではノイズが多いので、同じ色の弱い面光源を足す）
    for s in (-1, 1):
        for k in range(7):
            area('fill_%d_%d' % (s, k), (s * (EDGE - 0.6), 10 + k * 40, 5.0), (0.6, 30), C_CYAN if k % 2 else C_ORANGE, 220,
                 rot=(0, math.radians(90 * s), 0))
    # 通りの上の軌道（高架の梁と、貨物のコンテナ。人の乗る車両は無い）
    box('rail_beam', (2.2, L1 - L0, 1.2), (-4.5, (L0 + L1) / 2, 16.0), M['metal'])
    box('rail_beam_l', (0.06, L1 - L0, 0.06), (-3.38, (L0 + L1) / 2, 15.6), M['e_cyan_flow_y'])
    for k in range(BAY_COUNT):   # 左の建物の壁から張り出す腕木で吊る（車道に柱を立てない）。区画の +6
        box('rail_arm_%d' % k, (EDGE - 4.5 + 1.0, 0.8, 0.9), (-(EDGE + 4.5) / 2 - 0.5, bay_y(k) + 6.0, 17.0), M['metal'])
    for k in range(5):
        y = 70 + k * 9.5
        box('tram_%d' % k, (2.6, 9.0, 2.6), (-4.5, y, 18.0), M['vehicle'])
        for s2 in (-1, 1):
            box('tram_l_%d_%d' % (k, s2), (0.04, 8.6, 0.05), (-4.5 + s2 * 1.31, y, 17.0), M['e_orange'])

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
    co2.location = (6.2, 25.5, 1.3)      # 荷を運ぶアンドロイド（andr_4 の近く）と、すれ違う運搬機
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
    opt = {'out': None, 'samples': 192, 'render': False}
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == '--out': opt['out'] = argv[i + 1]; i += 2
        elif a == '--samples': opt['samples'] = int(argv[i + 1]); i += 2
        elif a == '--render': opt['render'] = True; i += 1
        else: raise SystemExit('unknown argument: ' + a)
    if not opt['out']: raise SystemExit('--out is required')
    return opt


if __name__ == '__main__':
    o = parse_args()
    build(o['out'])
    bpy.context.scene.cycles.samples = o['samples']
    if o['render']: render(o['out'])
