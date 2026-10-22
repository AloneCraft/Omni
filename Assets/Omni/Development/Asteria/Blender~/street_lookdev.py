# -*- coding: utf-8 -*-
"""
Asteria の夜の地上の通り（機械化惑星の街路）の目標の画（Docs/Plans/AsteriaNightStreet.md）。決定論の対象外。

  CLI: blender --background --factory-startup --python street_lookdev.py -- --out <dir> [--samples 256] [--render]
  GUI: import runpy; S = runpy.run_path(r'<this file>', run_name='street'); S['build'](r'<out>'); S['render'](r'<out>')

人間はいない。作業用アンドロイドと機械と乗り物だけ。看板・広告は無く、光は導線（配管・配線・誘導路）の発光と流れを示す光の線、乗り物の灯り。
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


def box(name, size, loc, mat, rot_z=0.0):
    sx, sy, sz = (s / 2 for s in size)
    v = [(-sx, -sy, -sz), (sx, -sy, -sz), (sx, sy, -sz), (-sx, sy, -sz), (-sx, -sy, sz), (sx, -sy, sz), (sx, sy, sz), (-sx, sy, sz)]
    f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    me = bpy.data.meshes.new(name); me.from_pydata(v, [], f); me.materials.append(mat); me.update()
    ob = bpy.data.objects.new(name, me); ob.location = loc; ob.rotation_euler = (0, 0, rot_z)
    return link(ob)


def cyl(name, r, length, loc, mat, axis='Y', seg=16):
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


def machine_unit(name, loc, yaw, M, rng):
    """歩道の設備（変電・ポンプ）: 箱、配管、扇風口、状態灯。"""
    root = bpy.data.objects.new(name, None); root.location = loc; root.rotation_euler = (0, 0, yaw); link(root)
    def P(ob): ob.parent = root; return ob
    w, d, h = 1.4 + rng.random(), 1.0 + 0.6 * rng.random(), 1.6 + 1.2 * rng.random()
    P(box(name + '_box', (w, d, h), (0, 0, h / 2), M['metal']))
    P(box(name + '_lid', (w + 0.1, d + 0.1, 0.08), (0, 0, h + 0.04), M['dark']))
    P(cyl(name + '_fan', 0.32, 0.06, (0, -d / 2 - 0.02, h * 0.6), M['dark'], 'Y', 20))
    for k in range(3):
        P(box(name + '_led%d' % k, (0.06, 0.02, 0.04), (-w / 2 + 0.2 + k * 0.12, -d / 2 - 0.01, h - 0.2), M['e_orange' if k == 2 else 'e_cyan']))
    P(cyl(name + '_pipe', 0.09, h, (w / 2 + 0.12, 0, h / 2), M['pipe'], 'Z', 12))
    P(box(name + '_pipe_l', (0.02, 0.02, h * 0.9), (w / 2 + 0.21, 0, h / 2), M['e_cyan_flow_z']))
    return root


# ---------------------------------------------------------------- 舞台
def clear_data():
    for coll in (bpy.data.objects, bpy.data.meshes, bpy.data.materials, bpy.data.lights, bpy.data.cameras, bpy.data.worlds, bpy.data.images):
        if len(coll): bpy.data.batch_remove(list(coll))
    for c in list(bpy.data.collections): bpy.data.collections.remove(c)
    for a in list(bpy.data.armatures): bpy.data.armatures.remove(a)
    K._MESH_CACHE.clear()
    _ROBOT3.clear()
    _MECH.clear()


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
        'e_cyan': emissive('E_Cyan', C_CYAN, 18), 'e_orange': emissive('E_Orange', C_ORANGE, 18),
        'e_white': emissive('E_White', C_WHITE, 40), 'e_red': emissive('E_Red', C_RED, 25),
        'e_eye': emissive('E_Eye', (0.4, 0.9, 1.0), 25),
        'e_hover': emissive('E_Hover', C_CYAN, 10),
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
    for yc in (95.0, 205.0):                       # 誘導線の分岐（機械が壁の設備へ曲がる所）
        for k in range(6):
            box('branch_%d_%d' % (int(yc), k), (1.4, 0.08, 0.02), (-(ROAD_HALF - 0.4) - 0.7 - k * 1.4, yc + k * 0.9, 0.011), M['e_cyan'])

    # 両側の建物（都市キットの型とトリムシート）。通りに面して隙間なく並べる
    seq = [('Works', 2), ('Tower', 2), ('Slab', 1), ('Block', 2), ('Works', 0), ('Tower', 0), ('Hall', 1), ('Slab', 0), ('Civic', 2), ('Works', 3)]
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
            # 建物の足元の導線: 壁に沿う配管 2 段（発光の芯）と、縦の配管
            face = s * (EDGE + 0.35)
            for z, mat in ((3.2, M['e_cyan_flow_y']), (7.8, M['e_orange_flow_y'])):
                cyl('duct_%d_%d_%d' % (s, i, int(z)), 0.22, ext_y - 2, (face, yb + ext_y / 2, z), M['pipe'], 'Y', 14)
                box('duct_l_%d_%d_%d' % (s, i, int(z)), (0.04, ext_y - 2, 0.05), (face - s * 0.23, yb + ext_y / 2, z), mat)
            for k in range(int(ext_y // 12)):
                yy = yb + 4 + k * 12
                cyl('riser_%d_%d_%d' % (s, i, k), 0.14, 26, (face, yy, 13), M['pipe'], 'Z', 12)
                box('riser_l_%d_%d_%d' % (s, i, k), (0.03, 0.03, 26), (face - s * 0.15, yy, 13), M['e_cyan_flow_z'])
            # 上の段: 太いダクトの束（高さ 12〜20 m）と、壁から張り出すキャットウォーク（縁の光と手すり）
            for z in (12.5, 15.0, 19.5):
                r = 0.35 + 0.25 * rng.random()
                cyl('duct_hi_%d_%d_%d' % (s, i, int(z * 10)), r, ext_y - 4, (face - s * (0.2 + r), yb + ext_y / 2, z), M['metal'], 'Y', 16)
            cw_z = 6.0 + 3.0 * (i % 2)
            box('catwalk_%d_%d' % (s, i), (1.6, ext_y - 6, 0.12), (face - s * 0.9, yb + ext_y / 2, cw_z), M['grate'])
            box('catwalk_l_%d_%d' % (s, i), (0.05, ext_y - 6, 0.05), (face - s * 1.68, yb + ext_y / 2, cw_z - 0.02), M['e_orange'])
            box('rail_%d_%d' % (s, i), (0.04, ext_y - 6, 0.04), (face - s * 1.68, yb + ext_y / 2, cw_z + 1.0), M['pipe'])
            for k in range(int((ext_y - 6) // 2.5)):
                box('post_%d_%d_%d' % (s, i, k), (0.04, 0.04, 1.0), (face - s * 1.68, yb + 3 + k * 2.5, cw_z + 0.5), M['pipe'])
            # 換気・動力の箱（壁面の機械）と警告灯
            for k in range(int(ext_y // 9)):
                if rng.random() < 0.6:
                    zz = 4.5 + rng.random() * 9
                    bw, bh = 1.5 + rng.random() * 2.5, 1.0 + rng.random() * 2.0
                    box('wallbox_%d_%d_%d' % (s, i, k), (1.0, bw, bh), (face - s * 0.6, yb + 3 + k * 9, zz), M['metal'])
                    box('wallbox_l_%d_%d_%d' % (s, i, k), (0.02, bw * 0.8, 0.04), (face - s * 1.11, yb + 3 + k * 9, zz + bh / 2 - 0.15),
                        M['e_cyan' if rng.random() < 0.7 else 'e_orange'])
            box('beacon_%d_%d' % (s, i), (0.4, 0.4, 0.3), (face - s * 0.3, yb + ext_y / 2, z1 - 0.5 if z1 < 60 else 58), M['e_red'])
            yb += ext_y + rng.choice((0.0, 0.0, 6.0))

    # 通りを渡る配管橋（光の輪）とケーブル
    for yc, z in ((60.0, 22.0), (140.0, 30.0), (230.0, 18.0), (330.0, 26.0)):
        cyl('bridge_%d' % int(yc), 0.9, 2 * EDGE + 10, (0, yc, z), M['pipe'], 'X', 20)
        cyl('bridge2_%d' % int(yc), 0.5, 2 * EDGE + 10, (0, yc + 2.2, z + 0.6), M['metal'], 'X', 16)
        box('bridge_l_%d' % int(yc), (2 * EDGE + 10, 0.06, 0.06), (0, yc - 0.92, z), M['e_cyan_flow_x'])
        for k in range(7):
            cyl('bridge_ring_%d_%d' % (int(yc), k), 0.95, 0.12, (-EDGE + k * (2 * EDGE / 6), yc, z), M['e_orange'], 'X', 20)
    for k in range(6):
        z = 14 + 3 * k
        cyl('cable_%d' % k, 0.05, 2 * EDGE + 4, (0, 30 + k * 37, z), M['dark'], 'X', 8)

    # 壁際の設備、アンドロイド、貨物運搬ロボット、飛ぶ機体（自動車のような乗り物は無い。人間のいない世界では要らない）
    for k in range(14):
        s = -1 if k % 2 else 1
        machine_unit('mach_%d' % k, (s * (EDGE - 1.4), 8 + k * 17 + rng.random() * 6, 0.0), math.radians(90 * s), M, rng)
    places = [(-10.5, 14, 0.2, True), (-9.6, 22, 3.0, False), (10.2, 18, -2.9, True), (9.4, 33.5, 3.3, True), (-10.8, 46, 0.0, True),
              (-9.4, 58, 3.1, False), (10.6, 63, 0.05, True), (9.9, 81, 3.0, False), (-10.1, 92, 0.1, False), (10.3, 110, 0.0, True),
              (-9.8, 128, 3.1, True), (10.0, 150, 0.0, False)]
    for k, (x, y, yaw, carry) in enumerate(places):
        android('andr_%d' % k, (x, y, 0.0), yaw, M, carry, pose=(k % 3 - 1) * 0.6)
    # 不思議な形の機械: 誘導線に沿って列で進む円盤、壁のダクトを整備する吊りアーム、壁を這う多脚の点検機
    for k in range(7):
        disc_bot('disc_L%d' % k, (-(EDGE - 0.9), 36 + k * 2.6, 0.0), 0.0, M)
    for k in range(5):
        disc_bot('disc_R%d' % k, (ROAD_HALF - 2.2, 140 + k * 2.4, 0.0), math.pi, M)
    for k, y in enumerate((55.0, 115.0, 178.0)):
        rail_arm('arm_%d' % k, (EDGE - 1.0, y, 13.5), math.radians(180 if k % 2 else 0), M, 2.4)
    for k, (s, y, z) in enumerate(((-1, 70, 24), (1, 92, 28), (-1, 135, 21), (1, 160, 33), (-1, 205, 26))):
        wall_crawler('crawler_%d' % k, (s * (EDGE + 0.45), y, z), s, M, rng)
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
    for k in range(int((L1 - L0) // 30)):   # 左の建物の壁から張り出す腕木で吊る（車道に柱を立てない）
        box('rail_arm_%d' % k, (EDGE - 4.5 + 1.0, 0.8, 0.9), (-(EDGE + 4.5) / 2 - 0.5, L0 + 15 + k * 30, 17.0), M['metal'])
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
    co.location = (6.5, -14.0, 1.7)
    co.rotation_euler = (Vector((-1.5, 120.0, 9.0)) - co.location).to_track_quat('-Z', 'Y').to_euler()
    sc.camera = co
    cam2 = bpy.data.cameras.new('cam_android'); cam2.lens = 35; cam2.clip_end = 5000
    co2 = bpy.data.objects.new('cam_android', cam2); link(co2)
    co2.location = (6.2, 25.5, 1.3)      # 荷を運ぶアンドロイド（andr_4 の近く）と、すれ違う運搬機
    co2.rotation_euler = (Vector((9.4, 35.5, 1.3)) - co2.location).to_track_quat('-Z', 'Y').to_euler()

    cam3 = bpy.data.cameras.new('cam_machines'); cam3.lens = 28; cam3.clip_end = 5000
    co3 = bpy.data.objects.new('cam_machines', cam3); link(co3)
    co3.location = (-6.6, 30.5, 0.55)    # 運搬機（x −5.1〜−2.5）の左の低い視点から、歩道を進む円盤の列と壁の点検機を見上げる
    co3.rotation_euler = (Vector((-11.0, 46.0, 3.2)) - co3.location).to_track_quat('-Z', 'Y').to_euler()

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


def render(out_dir, cameras=('cam_street', 'cam_android', 'cam_machines'), percent=100):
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
