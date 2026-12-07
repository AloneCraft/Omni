# -*- coding: utf-8 -*-
"""
Asteria 夜の通りのキット（設備・構造・配管・床・動くもの・作業用アンドロイド・工業用の歩行機）を Blender で決定論的に作る。契約: DevelopmentDocs/Plans/AsteriaStreetKit.md

  blender --background --factory-startup --python build_street_kit.py -- --out <dir> [--preview <dir>] [--samples 48] [--only PartA,PartB] [--report]

出力（<dir>）:
  Models/<Part>_<Variant>.fbx   部品 x 変種。根の空のオブジェクト <Part>_<Variant> と子のメッシュ <Part>_<Variant>_<Piece>_<Lod>（材質は AsteriaStreetKit の 1 つ）
  street_kit.json               寸法・LOD・finish の表・発光の帯と線光源・動く部分の軸・歩行の箱・各 FBX の SHA-256（時刻を含まない）
決定論: 乱数を使わず（幾何は閉じた式だけ）、FBX は build_kit.patch_fbx_time で日時と UUID を固定する。同じ Blender で 2 回作ると全ファイルがバイト一致する。
build_kit.py の stable_seed・sha256・patch_fbx_time・reset_scene・bounds_of・write_png・bloom を使い、生成の論理を複製しない。
座標は契約座標 = Blender の (x, y, z)（z が上）。Unity の局所へは (x, z, y)。FBX は build_kit.export_variant と同じ軸の設定で書く（mesh_smooth_type は OFF）。
プレビュー（--preview）は決定論の対象外で、別のフォルダへ画像を書く。
"""
import json
import math
import os
import sys
import time

import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import build_kit as K
import street_kit_geo as G
import street_kit_parts as SP
import street_kit_movers as SM

KIT_VERSION = 1
STREET_SEED = 20261024
PREVIEW_EXPOSURE = 1.5          # プレビューの発光 = Unity の放射輝度 x この定数（部品ごとに変えない）
MOVER_VERTEX_LIMIT = 65000      # 動くものは結合しない（16 bit の索引に収まれば足りる）

# 契約の caps を超える部品の理由（黙って caps を書き換えない）。(部品, LOD) -> (新しい caps, 理由)
CAP_OVERRIDES = {
    ('ExpansionJoint', 'T3'): (128, 'リング 4 本 x 2 段 = 8 本を八角（側面だけ）で作ると 16 三角形 x 8 = 128。六角にすると蛇腹（八角）より角が引っ込む'),
    ('StructuralColumn', 'T2'): (82, '前面のリブ 22 m は辺 6 m 以下の規則で 4 分割（外側の面と前の面の 8 四角形 x 2 枚 = 32）。契約の 72 は分割しない見積り'),
    ('PipeBridge', 'T2'): (140, '光の輪 7 本を十角（側面だけ）で作ると 20 x 7 = 140。主管（24 角）の外へ出る最小の角数は 10（九角以下だと輪の辺が主管に埋まる）'),
    ('RailBeam', 'T2'): (40, '梁の上面を T2 に含める（上から見たときに穴にしない）。下面と両側面だけだと 30'),
    ('RailBeam', 'T3'): (48, 'レール 2 本を上面と両側面（24 m は辺 6 m 以下で 4 分割）で作ると 24 x 2'),
    ('WallGutter', 'T2'): (26, '床の高さの部品は辺 2 m 以下の規則で 24 m を 13 分割（上面だけの 13 四角形）。契約の 20 は 2.4 m 刻みの見積り'),
    ('DrainTrench', 'T2'): (24, '床の高さの部品は辺 2 m 以下の規則で 22 m を 12 分割（上面だけの 12 四角形）'),
}

PART_ORDER = ['DuctRun', 'PipeUnit', 'ExpansionJoint', 'StructuralColumn', 'ArchRib', 'PipeBridge', 'PowerCabinet', 'VentTower', 'CargoGate', 'CargoLift',
              'ChargingDock', 'CatwalkSegment', 'RailBeam', 'RailBracket', 'WallGutter', 'DrainTrench', 'FloorHatch', 'HangingArmTrack',
              'DiscBot', 'CargoBot', 'ContainerCar', 'Drone', 'HangingArm', 'WallCrawler', 'WorkAndroid', 'IndustrialWalker', 'AxisProbe']

ASSEMBLIES = [
    {'name': 'DockBank', 'description': 'ドックの列（4 基。幅 1.5 + 隙間 0.3 = ピッチ 1.8）。円盤は (k + 区画の番号) mod 4 != 3 のときだけ止まる',
     'frame': 'wall', 'startInBay': {'west': 12.4, 'east': 4.4},
     'children': [{'part': 'ChargingDock', 'variant': 'V0', 'offset': [0.0, 0.9 + 1.8 * k, 0.0]} for k in range(4)]},
    {'name': 'CargoBay', 'description': 'ゲート ＋ リフト（枠の始点から +2.5 と +6.2）', 'frame': 'wall', 'startInBay': {'west': 4.4, 'east': 12.4},
     'children': [{'part': 'CargoGate', 'variant': 'V0', 'offset': [0.0, 2.5, 0.0]}, {'part': 'CargoLift', 'variant': 'V0', 'offset': [0.0, 6.2, 0.0]}]},
    {'name': 'ContainerTrain', 'description': 'コンテナ車 5 両の編成（ピッチ 9.5 m）', 'frame': 'mover', 'startInBay': {'west': 0.0, 'east': 0.0},
     'children': [{'part': 'ContainerCar', 'variant': 'V0', 'offset': [0.0, 9.5 * k, 0.0]} for k in range(5)]},
]


def parse_args():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    opt = {'out': None, 'preview': None, 'samples': 48, 'threads': 0, 'only': None, 'report': False}
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == '--out': opt['out'] = argv[i + 1]; i += 2
        elif a == '--preview': opt['preview'] = argv[i + 1]; i += 2
        elif a == '--samples': opt['samples'] = int(argv[i + 1]); i += 2
        elif a == '--threads': opt['threads'] = int(argv[i + 1]); i += 2
        elif a == '--only': opt['only'] = argv[i + 1].split(','); i += 2
        elif a == '--report': opt['report'] = True; i += 1
        else: raise SystemExit('unknown argument: ' + a)
    if not opt['out']:
        raise SystemExit('--out is required')
    return opt


# ---------------------------------------------------------------- 部品の収集と検査
def collect_parts(only=None):
    parts = {}
    for fn in SP.STATIC_BUILDERS + SM.MOVER_BUILDERS:
        p = fn()
        parts[p.name] = p
    order = [n for n in PART_ORDER if n in parts]
    assert set(order) == set(parts), 'PART_ORDER と部品の一覧が合わない: %s' % (set(parts) ^ set(order))
    if only:
        order = [n for n in order if n in only]
    return [parts[n] for n in order]


def piece_stats(part):
    """変種 x ピース の統計を作り、検査の問題の一覧を返す。"""
    problems, stats = [], {}
    for v in part.variants:
        for pc in v.pieces:
            g = pc['geo']
            s = g.stats()
            name = '%s_%s_%s_%s' % (part.name, v.name, pc['piece'], pc['lod'])
            stats[name] = s
            if s['triangles'] == 0:
                problems.append('%s: 空のメッシュ' % name)
            limit = G.FLOOR_EDGE_LIMIT if s['bounds'][5] < G.FLOOR_Z and part.frame != 'mover' else G.EDGE_LIMIT
            if s['maxEdge'] > limit * G.EDGE_TOLERANCE + 1e-6:
                problems.append('%s: 最長辺 %.3f > %.2f' % (name, s['maxEdge'], limit))
            vlimit = MOVER_VERTEX_LIMIT if part.frame == 'mover' else G.VERTEX_LIMIT
            if s['vertices'] > vlimit:
                problems.append('%s: 頂点 %d > %d' % (name, s['vertices'], vlimit))
            for fidx in s['finishes']:
                if fidx not in G.FINISH_BY_INDEX:
                    problems.append('%s: finish %d が表に無い' % (name, fidx))
            for fidx in set(g.finish):
                f = G.FINISH_BY_INDEX[fidx]
                if f['type'] == 'paint' and f['extra'][3] < 1.0:
                    problems.append('%s: paint の UV2.a < 1' % name)
            for (pts, uvs) in g.faces:
                for p in pts:
                    if not all(math.isfinite(c) for c in p):
                        problems.append('%s: 非有限の頂点' % name)
                        break
            lay = pc['layer']
            if lay not in G.TIER_LAYERS:
                problems.append('%s: 層 %s が表に無い' % (name, lay))
        for b in v.bands:
            if G.vlen(G.vsub(tuple(b['b']), tuple(b['a']))) <= 0.01:
                problems.append('%s %s: 帯が短い' % (part.name, b['id']))
            if b['light'] and b['kind'] == 'Unspecified':
                problems.append('%s %s: light なのに kind が Unspecified' % (part.name, b['id']))
            if b['flat'] and b['normal'] != [0.0, 0.0, 1.0]:
                problems.append('%s %s: 平らな帯の法線が (0,0,1) でない' % (part.name, b['id']))
    return problems, stats


def lod_caps(part, stats):
    """caps の検査。静止物は LOD ごとの 1 メッシュ、動くものは変種ごとの LOD の和。(問題, 使った caps, 注記) を返す。"""
    problems, used, notes = [], dict(part.caps), []
    for v in part.variants:
        sums = {}
        for pc in v.pieces:
            n = '%s_%s_%s_%s' % (part.name, v.name, pc['piece'], pc['lod'])
            sums[pc['lod']] = sums.get(pc['lod'], 0) + stats[n]['triangles']
        for lod, tris in sums.items():
            contract = part.caps.get(lod)
            if contract is None:
                problems.append('%s %s: LOD %s の caps が無い' % (part.name, v.name, lod))
                continue
            if tris > contract:
                ov = CAP_OVERRIDES.get((part.name, lod))
                if ov and tris <= ov[0]:
                    used[lod] = max(used.get(lod, 0), ov[0])
                    notes.append({'lod': lod, 'contract': contract, 'cap': ov[0], 'actual': tris, 'reason': ov[1]})
                else:
                    problems.append('%s %s %s: 三角形 %d > caps %d' % (part.name, v.name, lod, tris, contract))
    return problems, used, notes


def band_tris_of(v, tier):
    return sum(G.band_triangles(tuple(b['a']), tuple(b['b']), b['flat']) for b in v.bands if b['tier'] == tier)


def budget(parts, stats_by_part):
    """契約「2.2」の予算（区画 24 m あたりの合計）。静止物の T1/T2/T3 と帯、止まる円盤（DiscBot の Far）を数える。"""
    rows = {1: 0.0, 2: 0.0, 3: 0.0}
    detail = {}
    for p in parts:
        if p.per_bay <= 0:
            continue
        v = p.variants[0]
        for tier in (1, 2, 3):
            tris = sum(stats_by_part[p.name]['%s_%s_%s_%s' % (p.name, v.name, pc['piece'], pc['lod'])]['triangles'] for pc in v.pieces if pc['tier'] == tier)
            tris += band_tris_of(v, tier)
            rows[tier] += tris * p.per_bay
            detail[(p.name, tier)] = tris * p.per_bay
    disc = next((p for p in parts if p.name == 'DiscBot'), None)
    parked = 0
    if disc is not None:
        far = disc.variants[0]
        parked = 6 * stats_by_part['DiscBot']['DiscBot_V0_Body_Far']['triangles']
        rows[3] += parked
    return rows, detail, parked


# ---------------------------------------------------------------- Blender のメッシュ
def flat(seq):
    return np.array(list(seq), np.float32).ravel()


def to_export_mesh(name, geo, mat):
    verts, tris, nrm, uv0, fins = geo.arrays()
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], tris)
    loops_v = [i for t in tris for i in t]
    assert len(me.polygons) == len(tris) and len(me.loops) == len(loops_v), '%s: 三角形が落ちた' % name
    me.uv_layers.new(name='UVMap').data.foreach_set('uv', flat(c for i in loops_v for c in uv0[i]))
    me.uv_layers.new(name='Finish').data.foreach_set('uv', flat(c for i in loops_v for c in (float(fins[i]), G.FINISH_BY_INDEX[fins[i]]['tag'])))
    me.normals_split_custom_set([nrm[i] for i in loops_v])
    me.materials.append(mat)
    me.update()
    return me


def export_variant(out_dir, part, v):
    K.reset_scene()
    mat = bpy.data.materials.new('AsteriaStreetKit')
    mat.use_nodes = True
    root = bpy.data.objects.new('%s_%s' % (part.name, v.name), None)
    bpy.context.scene.collection.objects.link(root)
    for pc in v.pieces:
        name = '%s_%s_%s_%s' % (part.name, v.name, pc['piece'], pc['lod'])
        me = to_export_mesh(name, pc['geo'], mat)
        ob = bpy.data.objects.new(name, me)
        ob.parent = root
        bpy.context.scene.collection.objects.link(ob)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in [root] + list(root.children):
        ob.select_set(True)
    bpy.context.view_layer.objects.active = root
    path = os.path.join(out_dir, 'Models', '%s_%s.fbx' % (part.name, v.name))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={'MESH', 'EMPTY'},
                             axis_forward='-Z', axis_up='Y', global_scale=1.0, apply_unit_scale=True,
                             apply_scale_options='FBX_SCALE_NONE', bake_space_transform=True, mesh_smooth_type='OFF',
                             add_leaf_bones=False, use_mesh_modifiers=False, path_mode='STRIP', embed_textures=False,
                             bake_anim=False, use_custom_props=False)
    return path


# ---------------------------------------------------------------- 書き出し
def r6(x):
    return round(float(x), 6)


def manifest_part(part, stats, used_caps, notes, file_info):
    variants = []
    for v in part.variants:
        meshes = []
        for pc in v.pieces:
            name = '%s_%s_%s_%s' % (part.name, v.name, pc['piece'], pc['lod'])
            s = stats[name]
            meshes.append({'name': name, 'piece': pc['piece'], 'lod': pc['lod'], 'tier': pc['tier'], 'layer': pc['layer'],
                           'triangles': s['triangles'], 'vertices': s['vertices'], 'bounds': s['bounds'], 'maxEdge': s['maxEdge'],
                           'finishes': s['finishes']})
        variants.append({'variant': v.name, 'file': file_info[v.name]['file'], 'sha256': file_info[v.name]['sha256'], 'meshes': meshes,
                         'bands': v.bands, 'moving': v.moving, 'rootMotion': v.root_motion})
    ent = {'part': part.name, 'category': part.category, 'frame': part.frame, 'description': part.description,
           'stretch': {'min': part.stretch[0], 'max': part.stretch[1]},
           'caps': [{'lod': k, 'triangles': used_caps[k]} for k in sorted(used_caps)],
           'capNotes': notes,
           'walkBoxes': [{'min': a, 'max': b} for a, b in part.walk_boxes],
           'anchors': part.anchors, 'variants': variants}
    return ent


def write_manifest(out_dir, entries, rows):
    colors = [{'name': n, 'rgb': list(G.COLORS[n])} for n in ('cyan', 'orange', 'red', 'white', 'eye')]
    per_bay = [{'part': p.name, 'count': r6(p.per_bay)} for p in ALL_PARTS if p.per_bay > 0]
    manifest = {
        'kitVersion': KIT_VERSION, 'kind': 'street', 'seed': STREET_SEED, 'blender': bpy.app.version_string, 'units': 'm',
        'axes': {'contract': 'blender z-up (x, y, z)', 'unityLocal': '(x, z, y)', 'importedToContractHypothesis': '(-X, -Z, Y)'},
        'radianceScale': G.RADIANCE_SCALE, 'colors': colors, 'finishes': G.FINISH_TABLE,
        'budget': {'bayLengthMeters': 24.0,
                   'tiers': [{'tier': 1, 'trianglesPer100m': 30000}, {'tier': 2, 'trianglesPer100m': 10000}],
                   'windowBays': 5, 'windowTriangles': 30000, 'pieceVertexLimit': G.VERTEX_LIMIT, 'perBay': per_bay,
                   'measuredPerBay': [{'tier': t, 'triangles': r6(rows[t])} for t in (1, 2, 3)]},
        'parts': entries, 'assemblies': ASSEMBLIES,
    }
    path = os.path.join(out_dir, 'street_kit.json')
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2, sort_keys=False)
        f.write('\n')
    return path


# ---------------------------------------------------------------- プレビュー（決定論の対象外）
def band_geo(b):
    """帯を見える発光の形にする（Unity の EmitLine と同じ向き: 角柱は断面 2r x 2r、平らな帯は面の上の幅 2r）。"""
    g = G.Geo(limit=1000.0)
    a, c = tuple(b['a']), tuple(b['b'])
    r = b['radius']
    if b['flat']:
        g.beam(a, c, 2 * r, 0.004, b['finish'], up=(0.0, 0.0, 1.0))
    else:
        up = tuple(b['normal'])
        g.beam(a, c, 2 * r, 2 * r, b['finish'], up=up if abs(G.vdot(G.vnorm(G.vsub(c, a)), up)) < 0.99 else (0.0, 0.0, 1.0))
    return g


def finish_materials():
    mats = {}
    for f in G.FINISH_TABLE:
        m = bpy.data.materials.new('F_' + f['name'])
        m.use_nodes = True
        b = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
        if f['type'] == 'emit':
            col, mult = G.EMIT_COLOR[f['name']]
            b.inputs['Base Color'].default_value = (0.02, 0.02, 0.02, 1)
            b.inputs['Emission Color'].default_value = (*col, 1)
            b.inputs['Emission Strength'].default_value = PREVIEW_EXPOSURE * G.RADIANCE_SCALE * mult
        else:
            bc = f['blender']
            b.inputs['Base Color'].default_value = (*bc['baseColor'], 1)
            b.inputs['Metallic'].default_value = bc['metallic']
            b.inputs['Roughness'].default_value = bc['roughness']
        mats[f['index']] = m
    return mats


def preview_object(name, geo, mats, loc=(0, 0, 0), rot_z=0.0, mirror=False):
    verts, tris, nrm, uv0, fins = geo.arrays()
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], tris)
    used = sorted(set(fins))
    slot = {fi: i for i, fi in enumerate(used)}
    for fi in used:
        me.materials.append(mats[fi])
    for pi, t in enumerate(tris):
        me.polygons[pi].material_index = slot[fins[t[0]]]
    loops_v = [i for t in tris for i in t]
    me.normals_split_custom_set([nrm[i] for i in loops_v])
    me.update()
    ob = bpy.data.objects.new(name, me)
    ob.location = loc
    ob.rotation_euler = (0, 0, rot_z)
    if mirror:
        ob.scale = (-1, 1, 1)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def setup_cycles(samples, w, h, threads):
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    prefs = bpy.context.preferences.addons.get('cycles')
    device = 'CPU'
    if prefs:
        cp = prefs.preferences
        for kind in ('OPTIX', 'CUDA'):
            try:
                cp.compute_device_type = kind
                cp.get_devices()
                if any(d.type == kind for d in cp.devices):
                    for d in cp.devices:
                        d.use = d.type == kind
                    device = 'GPU'
                    break
            except Exception:
                pass
    sc.cycles.device = device
    sc.cycles.samples = samples
    sc.cycles.use_adaptive_sampling = True
    sc.cycles.use_denoising = True
    sc.cycles.max_bounces = 5
    if threads > 0:
        sc.render.threads_mode = 'FIXED'
        sc.render.threads = threads
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = w, h, 100
    sc.render.image_settings.file_format = 'PNG'
    sc.view_settings.view_transform = 'AgX'
    looks = [i.identifier for i in sc.view_settings.bl_rna.properties['look'].enum_items]
    sc.view_settings.look = next((l for l in looks if 'Punchy' in l), 'None')
    sc.view_settings.exposure = 0.0
    return device


def plain_box(name, lo, hi, color, rough=0.5, metal=0.4):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    b = next(n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    b.inputs['Base Color'].default_value = (*color, 1)
    b.inputs['Roughness'].default_value = rough
    b.inputs['Metallic'].default_value = metal
    g = G.Geo(limit=1000.0)
    g.bbox(lo, hi, 0)
    verts, tris, nrm, uv0, fins = g.arrays()
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], tris)
    me.normals_split_custom_set([nrm[i] for t in tris for i in t])
    me.materials.append(mat)
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


# 部品ごとの見え方（既定は外接の球に収める）。center / radius / az（度。0 = +x 側から）/ el（度）
PREVIEW_VIEWS = {
    'StructuralColumn': {'center': (0.8, 0.0, 6.0), 'radius': 9.0, 'az': 38, 'el': 14},
    'PipeUnit': {'center': (0.5, 0.0, 6.5), 'radius': 8.0, 'az': 38, 'el': 16},
    'ArchRib': {'center': (0.0, 0.0, 25.0), 'radius': 17.0, 'az': -90, 'el': 8},
    'PipeBridge': {'center': (0.0, 0.0, 22.0), 'radius': 17.0, 'az': -90, 'el': 8},
    'DuctRun': {'center': (0.7, 12.0, 10.0), 'radius': 17.0, 'az': 28, 'el': 12},
    'ExpansionJoint': {'center': (0.15, 0.0, 6.7), 'radius': 3.4, 'az': 40, 'el': 12},
    'VentTower': {'center': (0.8, 0.0, 29.0), 'radius': 6.0, 'az': 32, 'el': -12},
    'CargoLift': {'center': (1.0, 0.0, 5.5), 'radius': 8.5, 'az': 38, 'el': 14},
    'ChargingDock': {'center': (0.6, 0.0, 2.4), 'radius': 4.0, 'az': 35, 'el': 14},
    'CatwalkSegment': {'center': (1.0, 12.0, 6.5), 'radius': 15.0, 'az': 30, 'el': 10},
    'RailBeam': {'center': (-6.5, 12.0, 16.0), 'radius': 16.0, 'az': 28, 'el': -16},
    'RailBracket': {'center': (2.0, 0.0, 16.0), 'radius': 4.5, 'az': 35, 'el': -14},
    'WallGutter': {'center': (0.35, 12.0, 0.0), 'radius': 15.0, 'az': 30, 'el': 25},
    'DrainTrench': {'center': (0.0, 0.0, 0.0), 'radius': 12.5, 'az': -75, 'el': 30},
    'FloorHatch': {'center': (0.0, 0.0, 0.0), 'radius': 1.4, 'az': 35, 'el': 38},
    'HangingArmTrack': {'center': (0.8, 0.0, 13.9), 'radius': 3.4, 'az': 35, 'el': -18},
    'AxisProbe': {'center': (0.5, 1.0, 1.5), 'radius': 3.4, 'az': 30, 'el': 22},
}


def preview_part(part, v, out_dir, samples, threads):
    K.reset_scene()
    sc = bpy.context.scene
    mats = finish_materials()
    geo = G.Geo(limit=1000.0)
    for pc in v.pieces:
        if part.frame == 'mover' or pc['lod'] in ('T1', 'T2', 'T3'):
            if pc['lod'] in ('Far', 'Glow'):
                continue
            geo.append(pc['geo'])
    for b in v.bands:
        geo.append(band_geo(b))
    preview_object('%s_%s' % (part.name, v.name), geo, mats)
    # 舞台: 暗い床、壁の部品は西の壁の面（x = 0 の外装）
    floor = plain_box('floor', (-30, -40, -0.2), (30, 60, 0.0), (0.05, 0.055, 0.062), 0.6, 0.1)
    if part.frame in ('wall', 'run') and part.name != 'RailBeam':
        plain_box('facade', (-3.0, -40, -0.2), (0.0, 60, 45), (0.085, 0.095, 0.115), 0.6, 0.2)
    if part.name in ('ArchRib', 'PipeBridge'):
        plain_box('facade_w', (-16.0, -40, -0.2), (-12.5, 60, 45), (0.085, 0.095, 0.115), 0.6, 0.2)
        plain_box('facade_e', (12.5, -40, -0.2), (16.0, 60, 45), (0.085, 0.095, 0.115), 0.6, 0.2)
    if part.name in ('RailBeam', 'RailBracket'):
        plain_box('facade_w2', (-16.0, -40, -0.2), (-12.5, 60, 45), (0.085, 0.095, 0.115), 0.6, 0.2)
    w = bpy.data.worlds.new('w')
    w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == 'BACKGROUND')
    bg.inputs['Color'].default_value = (0.012, 0.015, 0.03, 1)
    bg.inputs['Strength'].default_value = 1.0
    sc.world = w
    # 見え方
    cfg = PREVIEW_VIEWS.get(part.name)
    st = geo.stats()
    b = st['bounds']
    if cfg is None:
        c = ((b[0] + b[3]) / 2, (b[1] + b[4]) / 2, (b[2] + b[5]) / 2)
        rad = 0.5 * math.sqrt((b[3] - b[0]) ** 2 + (b[4] - b[1]) ** 2 + (b[5] - b[2]) ** 2) * 1.05
        cfg = {'center': c, 'radius': max(rad, 0.5), 'az': 38 if part.name not in ('WorkAndroid', 'IndustrialWalker') else 32, 'el': 12}
    from mathutils import Vector
    c = Vector(cfg['center'])
    cam = bpy.data.cameras.new('cam')
    cam.lens = 35
    cam.clip_end = 5000
    dist = cfg['radius'] / math.sin(math.atan(18.0 / 35.0)) * 1.0
    az, el = math.radians(cfg['az']), math.radians(cfg['el'])
    d = Vector((math.cos(az) * math.cos(el), math.sin(az) * math.cos(el), math.sin(el)))
    co = bpy.data.objects.new('cam', cam)
    sc.collection.objects.link(co)
    co.location = c + d * dist
    co.rotation_euler = (c - co.location).to_track_quat('-Z', 'Y').to_euler()
    sc.camera = co
    # 照明: 夜の青白の主光と橙の補助、背後からの輪郭の光（暗い金属の形を読める明るさ。決定論の対象外）
    for nm, loc, col, pw in (('key', c + Vector((8, -5, 10)) * (cfg['radius'] / 6.0), (0.7, 0.8, 1.0), 2600.0),
                             ('fill', c + Vector((6, 8, 4)) * (cfg['radius'] / 6.0), (1.0, 0.55, 0.3), 1300.0),
                             ('rim', c + Vector((-7, 3, 8)) * (cfg['radius'] / 6.0), (0.55, 0.75, 1.0), 1500.0)):
        li = bpy.data.lights.new(nm, 'AREA')
        li.energy = pw * (cfg['radius'] / 6.0) ** 2
        li.color = col
        li.size = 3.0 * (cfg['radius'] / 6.0)
        lo = bpy.data.objects.new(nm, li)
        sc.collection.objects.link(lo)
        lo.location = loc
        lo.rotation_euler = (c - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    setup_cycles(samples, 960, 720, threads)
    os.makedirs(out_dir, exist_ok=True)
    raw = os.path.join(out_dir, '_raw_%s_%s.png' % (part.name, v.name))
    sc.render.filepath = raw
    bpy.ops.render.render(write_still=True)
    final = os.path.join(out_dir, '%s_%s.png' % (part.name, v.name))
    K.bloom(raw, final, threshold=0.6, strength=0.8)
    os.remove(raw)
    return final


# ---------------------------------------------------------------- main
ALL_PARTS = []


def main():
    opt = parse_args()
    out = os.path.abspath(opt['out'])
    os.makedirs(out, exist_ok=True)
    t0 = time.time()
    parts = collect_parts(opt['only'])
    ALL_PARTS[:] = parts
    problems, stats_by_part, used_caps, caps_notes = [], {}, {}, {}
    for p in parts:
        pr, st = piece_stats(p)
        cp, used, notes = lod_caps(p, st)
        problems += pr + cp
        stats_by_part[p.name], used_caps[p.name], caps_notes[p.name] = st, used, notes
    rows, detail, parked = budget(parts, stats_by_part)
    for p in parts:
        for v in p.variants:
            sums = {}
            for pc in v.pieces:
                n = '%s_%s_%s_%s' % (p.name, v.name, pc['piece'], pc['lod'])
                sums.setdefault(pc['lod'], []).append(stats_by_part[p.name][n])
            print('KIT part=%s variant=%s %s' % (p.name, v.name, ' '.join(
                '%s=%d/%dv' % (lod, sum(s['triangles'] for s in ss), sum(s['vertices'] for s in ss)) for lod, ss in sorted(sums.items()))
                + ' bands=%d' % len(v.bands)))
    if not opt['only']:
        per100 = {t: rows[t] * 100.0 / 24.0 for t in rows}
        print('KIT budget per_bay tier1=%.1f tier2=%.1f tier3=%.1f (parkedDiscs=%d)' % (rows[1], rows[2], rows[3], parked))
        print('KIT budget per_100m tier1=%.0f tier2=%.0f ; window5 tier3=%.0f' % (per100[1], per100[2], rows[3] * 5))
        if per100[2] > 10000.0:
            problems.append('段 2 の追加分 %.0f > 10000 /100m' % per100[2])
        if rows[3] * 5 > 30000.0:
            problems.append('段 3 の窓 %.0f > 30000' % (rows[3] * 5))
        if per100[1] > 30000.0:
            problems.append('段 1 の追加分（キットの分）%.0f > 30000 /100m' % per100[1])
    for pr in problems:
        print('KIT problem: ' + pr)
    if problems:
        raise SystemExit('KIT failed: %d problems' % len(problems))
    if opt['report']:
        print('KIT done report out=%s' % out)
        return
    K.patch_fbx_time()
    entries = []
    for p in parts:
        info = {}
        for v in p.variants:
            path = export_variant(out, p, v)
            info[v.name] = {'file': 'Models/%s_%s.fbx' % (p.name, v.name), 'sha256': K.sha256(path)}
        entries.append(manifest_part(p, stats_by_part[p.name], used_caps[p.name], caps_notes[p.name], info))
    mpath = write_manifest(out, entries, rows)
    total = sum(m['triangles'] for e in entries for var in e['variants'] for m in var['meshes'])
    print('KIT parts=%d variants=%d meshes=%d triangles=%d' % (len(entries), sum(len(e['variants']) for e in entries),
                                                              sum(len(var['meshes']) for e in entries for var in e['variants']), total))
    print('KIT manifest=%s elapsed=%.1fs' % (mpath, time.time() - t0))
    if opt['preview']:
        pdir = os.path.abspath(opt['preview'])
        for p in parts:
            for v in p.variants:
                print('KIT preview ' + preview_part(p, v, pdir, opt['samples'], opt['threads']))
    print('KIT done out=%s' % out)


if __name__ == '__main__':
    main()
