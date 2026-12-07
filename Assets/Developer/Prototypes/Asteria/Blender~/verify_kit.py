# -*- coding: utf-8 -*-
"""
キットの FBX を Blender で読み直し、書き出し側の記録（都市キットは kit.json、通りのキットは street_kit.json）と一致するか確かめる。

  blender --background --factory-startup --python verify_kit.py -- --dir <build_kit.py / build_street_kit.py の出力先> [--kit city|street]

都市キット（既定）: 各 FBX が <Type>_V<n> の根と LOD0〜2 の子を持つ、各 LOD の三角形数と境界が kit.json と同じ（許容 1 mm）、UV が 0〜1（v）に収まる、
法線と UV が読み込める、材質名が AsteriaKitTrim。
通りのキット（--kit street。契約 DevelopmentDocs/Plans/AsteriaStreetKit.md「9.1」）: SHA-256、根と子（光源・カメラ・骨格なし、子は単位の変換）、三角形・頂点・境界・最長辺、
UV 層（UVMap と Finish）と finish の表、材質 AsteriaStreetKit の 1 つ、退化した三角形なし・法線は単位長で外向き、caps と区画あたりの予算、帯、動く部分の軸、
歩行の箱、組み立て、AxisProbe の 3 本の角柱。1 つでも食い違えば終了コード 1。
"""
import sys, os, json, math, hashlib
import bpy
import bmesh
import numpy as np


def parse():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    opt = {'dir': None, 'kit': 'city'}
    i = 0
    while i < len(argv):
        if argv[i] == '--dir': opt['dir'] = argv[i + 1]; i += 2
        elif argv[i] == '--kit': opt['kit'] = argv[i + 1]; i += 2
        else: raise SystemExit('usage: -- --dir <dir> [--kit city|street]')
    if not opt['dir']: raise SystemExit('usage: -- --dir <dir> [--kit city|street]')
    return opt


def verify_city(root):
    manifest = json.load(open(os.path.join(root, 'kit.json'), encoding='utf-8'))
    problems, checked = [], 0
    for t in manifest['types']:
        for v in t['variants']:
            bpy.ops.wm.read_factory_settings(use_empty=True)
            path = os.path.join(root, v['file'])
            bpy.ops.import_scene.fbx(filepath=path, axis_forward='-Z', axis_up='Y')
            name = '%s_V%d' % (v['type'], v['variant'])
            objs = {o.name: o for o in bpy.data.objects}
            if name not in objs: problems.append('%s: root object missing (found %s)' % (v['file'], sorted(objs))); continue
            for lod, expected in enumerate(v['lods']):
                key = '%s_LOD%d' % (name, lod)
                ob = objs.get(key)
                if ob is None or ob.type != 'MESH': problems.append('%s: %s missing' % (v['file'], key)); continue
                if ob.parent is None or ob.parent.name != name: problems.append('%s: %s is not a child of %s' % (v['file'], key, name))
                me = ob.data
                bm = bmesh.new(); bm.from_mesh(me)
                bmesh.ops.triangulate(bm, faces=bm.faces[:])
                tris = len(bm.faces)
                uv = bm.loops.layers.uv.active
                if uv is None: problems.append('%s: %s has no UV' % (v['file'], key))
                else:
                    bad = [l[uv].uv[1] for f in bm.faces for l in f.loops if l[uv].uv[1] < -1e-6 or l[uv].uv[1] > 1 + 1e-6]
                    if bad: problems.append('%s: %s UV v outside 0..1 (%d loops, e.g. %s)' % (v['file'], key, len(bad), bad[0]))
                xs = [(ob.matrix_world @ vert.co) for vert in bm.verts]
                bmin = [min(p[i] for p in xs) for i in range(3)]
                bmax = [max(p[i] for p in xs) for i in range(3)]
                bm.free()
                if tris != expected['triangles']: problems.append('%s: %s triangles %d != %d' % (v['file'], key, tris, expected['triangles']))
                exp = expected['bounds']
                got = bmin + bmax
                for i in range(6):
                    if abs(got[i] - exp[i]) > 0.001: problems.append('%s: %s bounds[%d] %.4f != %.4f' % (v['file'], key, i, got[i], exp[i]))
                if not me.materials or me.materials[0] is None or not me.materials[0].name.startswith('AsteriaKitTrim'):
                    problems.append('%s: %s material is %s' % (v['file'], key, [m.name if m else None for m in me.materials]))
                checked += 1
    print('VERIFY checked_lod_meshes=%d problems=%d' % (checked, len(problems)))
    for p in problems: print('VERIFY problem: ' + p)
    if problems: sys.exit(1)


# ---------------------------------------------------------------- 通りのキット
EDGE_TOL = 1.005 + 1e-4


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''): h.update(chunk)
    return h.hexdigest()


def band_tris(a, b, flat):
    n = max(1, math.ceil(math.dist(a, b) / 8.0 - 1e-9))
    return 2 * n if flat else (4 * n + 2) * 2


def read_mesh(ob):
    """(世界座標の頂点 [N,3] m, 三角形 [T,3], 角ごとの面の番号の対応, ループの頂点 [L])"""
    me = ob.data
    n = len(me.vertices)
    co = np.empty(n * 3, np.float64); me.vertices.foreach_get('co', co); co = co.reshape(n, 3)
    M = np.array(ob.matrix_world, np.float64)
    wco = co @ M[:3, :3].T + M[:3, 3]
    return me, wco


def verify_street(root):
    manifest = json.load(open(os.path.join(root, 'street_kit.json'), encoding='utf-8'))
    problems, meshes_checked = [], 0
    finishes = {f['index']: f for f in manifest['finishes']}
    scale = manifest['radianceScale']
    parts_by_name = {p['part']: p for p in manifest['parts']}
    tier_tris = {1: 0.0, 2: 0.0, 3: 0.0}
    probe_info = None

    def P(msg): problems.append(msg)

    for part in manifest['parts']:
        # caps は LOD ごと（静止物は 1 メッシュ、動くものは変種ごとの和）
        caps = {c['lod']: c['triangles'] for c in part['caps']}
        for var in part['variants']:
            path = os.path.join(root, var['file'])
            if not os.path.exists(path): P('%s: file missing' % var['file']); continue
            if sha256_file(path) != var['sha256']: P('%s: sha256 mismatch' % var['file'])
            bpy.ops.wm.read_factory_settings(use_empty=True)
            bpy.ops.import_scene.fbx(filepath=path, axis_forward='-Z', axis_up='Y')
            rootname = '%s_%s' % (part['part'], var['variant'])
            objs = {o.name: o for o in bpy.data.objects}
            expected = [m['name'] for m in var['meshes']]
            if sorted(objs) != sorted([rootname] + expected):
                P('%s: objects %s != %s' % (var['file'], sorted(objs), sorted([rootname] + expected))); continue
            if any(o.type not in ('MESH', 'EMPTY') for o in objs.values()): P('%s: 光源・カメラ・骨格などが入っている' % var['file'])
            r = objs[rootname]
            if r.type != 'EMPTY' or r.parent is not None or np.linalg.norm(np.array(r.location)) > 1e-6:
                P('%s: root が空のオブジェクトではない・原点に無い' % var['file'])
            lod_sums, lod_names, var_min, var_max = {}, {}, np.full(3, 1e9), np.full(3, -1e9)
            for m in var['meshes']:
                ob = objs[m['name']]
                meshes_checked += 1
                if ob.type != 'MESH' or ob.parent is not r: P('%s: %s が root の子のメッシュでない' % (var['file'], m['name'])); continue
                if np.abs(np.array(ob.matrix_basis) - np.eye(4)).max() > 1e-6: P('%s: %s の変換が単位でない' % (var['file'], m['name']))
                me, wco = read_mesh(ob)
                tris = len(me.polygons)
                if any(len(p.vertices) != 3 for p in me.polygons): P('%s: %s に三角形でない面がある' % (var['file'], m['name']))
                if tris != m['triangles']: P('%s: %s triangles %d != %d' % (var['file'], m['name'], tris, m['triangles']))
                if len(me.vertices) != m['vertices']: P('%s: %s vertices %d != %d' % (var['file'], m['name'], len(me.vertices), m['vertices']))
                lo, hi = wco.min(axis=0), wco.max(axis=0)
                got = list(lo) + list(hi)
                for i in range(6):
                    if abs(got[i] - m['bounds'][i]) > 0.0011: P('%s: %s bounds[%d] %.4f != %.4f' % (var['file'], m['name'], i, got[i], m['bounds'][i]))
                var_min = np.minimum(var_min, lo); var_max = np.maximum(var_max, hi)
                # 辺
                loops = np.empty(len(me.loops), np.int64); me.loops.foreach_get('vertex_index', loops)
                tri_idx = loops.reshape(-1, 3)
                e = np.concatenate([np.linalg.norm(wco[tri_idx[:, i]] - wco[tri_idx[:, (i + 1) % 3]], axis=1) for i in range(3)])
                max_edge = float(e.max())
                if abs(max_edge - m['maxEdge']) > 0.0011: P('%s: %s maxEdge %.3f != %.3f' % (var['file'], m['name'], max_edge, m['maxEdge']))
                floor_level = hi[2] < 0.05 and part['frame'] != 'mover'
                lim = (2.0 if floor_level else 6.0) * EDGE_TOL
                if max_edge > lim: P('%s: %s の最長辺 %.3f > %.2f' % (var['file'], m['name'], max_edge, lim))
                vlim = 65000 if part['frame'] == 'mover' else 2500
                if len(me.vertices) > vlim: P('%s: %s の頂点 %d > %d' % (var['file'], m['name'], len(me.vertices), vlim))
                # 退化・法線
                a, b, c = wco[tri_idx[:, 0]], wco[tri_idx[:, 1]], wco[tri_idx[:, 2]]
                area2 = np.linalg.norm(np.cross(b - a, c - a), axis=1)
                if float(area2.min()) * 0.5 <= 1e-8: P('%s: %s に退化した三角形がある（最小面積 %.2e）' % (var['file'], m['name'], float(area2.min()) * 0.5))
                # UV
                names = [u.name for u in me.uv_layers]
                if names != ['UVMap', 'Finish']: P('%s: %s の UV 層 %s' % (var['file'], m['name'], names)); continue
                nl = len(me.loops)
                uv0 = np.empty(nl * 2); me.uv_layers['UVMap'].data.foreach_get('uv', uv0)
                if not np.isfinite(uv0).all(): P('%s: %s の UV0 が有限でない' % (var['file'], m['name']))
                uv1 = np.empty(nl * 2); me.uv_layers['Finish'].data.foreach_get('uv', uv1); uv1 = uv1.reshape(-1, 2)
                fidx = np.rint(uv1[:, 0]).astype(int)
                if np.abs(uv1[:, 0] - fidx).max() > 1e-4: P('%s: %s の Finish.u が整数でない' % (var['file'], m['name']))
                used = sorted(set(int(i) for i in fidx))
                for fi in used:
                    if fi not in finishes: P('%s: %s の finish %d が表に無い' % (var['file'], m['name'], fi))
                    else:
                        tag = finishes[fi]['tag']
                        if np.abs(uv1[fidx == fi, 1] - tag).max() > 1e-4: P('%s: %s の finish %d の Tag が表と違う' % (var['file'], m['name'], fi))
                        if finishes[fi]['type'] == 'paint' and finishes[fi]['extra'][3] < 1.0: P('finish %d: paint の UV2.a < 1' % fi)
                        if min(finishes[fi]['extra']) < 0: P('finish %d: UV2 に負がある' % fi)
                        if finishes[fi]['tag'] == -2.0: P('finish %d: Tag -2 は使わない' % fi)
                per_face = fidx.reshape(-1, 3)
                if (per_face != per_face[:, :1]).any(): P('%s: %s に finish が混ざった面がある' % (var['file'], m['name']))
                if used != m['finishes']: P('%s: %s の finishes %s != %s' % (var['file'], m['name'], used, m['finishes']))
                if len(me.materials) != 1 or me.materials[0] is None or me.materials[0].name != 'AsteriaStreetKit':
                    P('%s: %s の材質 %s' % (var['file'], m['name'], [x.name if x else None for x in me.materials]))
                # 法線（外向き・単位長）
                cn = np.array([c.vector for c in me.corner_normals], np.float64)
                if cn.shape[0] == nl:
                    ln = np.linalg.norm(cn, axis=1)
                    if np.abs(ln - 1.0).max() > 1e-3: P('%s: %s の法線が単位長でない' % (var['file'], m['name']))
                    # 世界の向きへ直す（根の回転・拡大。一様なので向きだけ使う）
                    R = np.array(ob.matrix_world.to_3x3(), np.float64)
                    cnw = cn @ R.T
                    cnw /= np.maximum(np.linalg.norm(cnw, axis=1, keepdims=True), 1e-12)
                    fn = np.cross(b - a, c - a); fn /= np.maximum(np.linalg.norm(fn, axis=1, keepdims=True), 1e-12)
                    dots = np.einsum('ij,ij->i', cnw, np.repeat(fn, 3, axis=0))     # 三角形 t の角は loop 3t〜3t+2
                    if dots.min() <= 0.0: P('%s: %s の法線が面の外向きでない（最小の内積 %.3f）' % (var['file'], m['name'], float(dots.min())))
                else:
                    P('%s: %s の角の法線が読めない' % (var['file'], m['name']))
                lod_sums[m['lod']] = lod_sums.get(m['lod'], 0) + m['triangles']
                lod_names.setdefault(m['lod'], set()).add(m['piece'])
                if part['part'] == 'AxisProbe' and m['name'] == 'AxisProbe_V0_Static_T1':
                    probe_info = (me, wco, fidx, tri_idx)
            for lod, tris in lod_sums.items():
                if lod not in caps: P('%s %s: LOD %s の caps が無い' % (part['part'], var['variant'], lod))
                elif tris > caps[lod]: P('%s %s: LOD %s の三角形 %d > caps %d' % (part['part'], var['variant'], lod, tris, caps[lod]))
            # 帯
            ids = set()
            bmin, bmax = var_min - 0.0, var_max + 0.0
            for b in var['bands']:
                if b['id'] in ids: P('%s: 帯の id %s が重複' % (part['part'], b['id']))
                ids.add(b['id'])
                f = next((x for x in finishes.values() if x['name'] == b['finish']), None)
                if f is None or f['type'] != 'emit': P('%s %s: finish %s が emit でない' % (part['part'], b['id'], b['finish'])); continue
                if not b['radius'] > 0: P('%s %s: radius <= 0' % (part['part'], b['id']))
                if math.dist(b['a'], b['b']) <= 0.01: P('%s %s: 端点の距離 <= 0.01' % (part['part'], b['id']))
                for i in range(3):
                    want = f['extra'][i] * b['gain']
                    if abs(b['radiance'][i] - want) > 1e-5 * max(1.0, abs(want)): P('%s %s: radiance[%d] %.6f != %.6f' % (part['part'], b['id'], i, b['radiance'][i], want))
                if b['light'] and b['kind'] == 'Unspecified': P('%s %s: light なのに kind が Unspecified' % (part['part'], b['id']))
                if b['flat'] and [round(x, 4) for x in b['normal']] != [0.0, 0.0, 1.0]: P('%s %s: 平らな帯の法線' % (part['part'], b['id']))
                if abs(math.dist(b['normal'], (0, 0, 0)) - 1.0) > 1e-4: P('%s %s: 法線が単位でない' % (part['part'], b['id']))
                if b['layer'] != 'FloorMarks':
                    m_ = b['radius'] + 0.05
                    for q in (b['a'], b['b']):
                        if any(q[i] < bmin[i] - m_ or q[i] > bmax[i] + m_ for i in range(3)): P('%s %s: 帯が部品の境界の外（%s）' % (part['part'], b['id'], q))
                tier_tris.setdefault(b['tier'], 0.0)
            # 動く部分
            for mv in var['moving']:
                if mv['piece'] not in {m['piece'] for m in var['meshes']}: P('%s: moving の piece %s が無い' % (part['part'], mv['piece']))
                if any(mv['pivot'][i] < bmin[i] - 0.5 or mv['pivot'][i] > bmax[i] + 0.5 for i in range(3)): P('%s: pivot が境界の外' % part['part'])
                if abs(math.dist(mv['axis'], (0, 0, 0)) - 1.0) > 1e-4: P('%s: axis が単位でない' % part['part'])
                mo = mv['motion']
                if not (0.0 < mo['amplitudeDegrees'] <= 180.0 and mo['periodSeconds'] > 0.0): P('%s: motion の引数が範囲外' % part['part'])
            if part['frame'] == 'mover':
                full = lod_names.get('Shape', set())
                for lod, names in lod_names.items():
                    if lod != 'Glow' and names != full: P('%s %s: LOD %s の piece %s が Shape の %s と違う' % (part['part'], var['variant'], lod, sorted(names), sorted(full)))
                    if lod == 'Glow' and not names <= full: P('%s: Glow の piece が Shape に無い' % part['part'])
        # 歩行の箱
        allb = [m['bounds'] for v in part['variants'] for m in v['meshes']]
        if allb and part['walkBoxes']:
            lo = [min(b[i] for b in allb) for i in range(3)]; hi = [max(b[i + 3] for b in allb) for i in range(3)]
            for wb in part['walkBoxes']:
                for i in range(3):
                    floor_i = min(lo[i], 0.0) if i in (0, 2) else lo[i] - 0.1
                    if wb['min'][i] < floor_i - 1e-3 or wb['max'][i] > hi[i] + 0.1: P('%s: walkBox が境界の外 %s' % (part['part'], wb))
        # 予算（静止物）
    # 組み立て
    for asm in manifest['assemblies']:
        for ch in asm['children']:
            p = parts_by_name.get(ch['part'])
            if p is None or ch['variant'] not in [v['variant'] for v in p['variants']]: P('assembly %s: %s/%s が無い' % (asm['name'], ch['part'], ch['variant']))
    # 区画あたりの予算（契約「2.2」）
    rows = {1: 0.0, 2: 0.0, 3: 0.0}
    per_bay = {x['part']: x['count'] for x in manifest['budget']['perBay']}
    for name, cnt in per_bay.items():
        v = parts_by_name[name]['variants'][0]
        for tier in (1, 2, 3):
            t = sum(m['triangles'] for m in v['meshes'] if m['tier'] == tier) + sum(band_tris(b['a'], b['b'], b['flat']) for b in v['bands'] if b['tier'] == tier)
            rows[tier] += t * cnt
    if 'DiscBot' in parts_by_name:
        far = next(m for m in parts_by_name['DiscBot']['variants'][0]['meshes'] if m['lod'] == 'Far')
        rows[3] += 6 * far['triangles']
    t1, t2 = rows[1] * 100.0 / 24.0, rows[2] * 100.0 / 24.0
    if t2 > 10000.0: P('段 2 の追加分 %.0f > 10000 /100m' % t2)
    if t1 > 30000.0: P('段 1 の追加分（キットの分）%.0f > 30000 /100m' % t1)
    if rows[3] * 5 > 30000.0: P('段 3 の窓 %.0f > 30000' % (rows[3] * 5))
    # AxisProbe（x に 1 m・y に 2 m・z に 3 m。finish ごとの境界）
    if probe_info is not None:
        me, wco, fidx, tri_idx = probe_info
        by_fin = {}
        for t in range(tri_idx.shape[0]):
            by_fin.setdefault(int(fidx.reshape(-1, 3)[t, 0]), []).append(wco[tri_idx[t]])
        expect = {21: (0, 1.0), 16: (1, 2.0), 19: (2, 3.0)}      # emit_red, emit_cyan, emit_orange
        for fi, (axis, length) in expect.items():
            pts = np.concatenate(by_fin.get(fi, [np.zeros((1, 3))]))
            ext = pts.max(axis=0) - pts.min(axis=0)
            want = [0.1, 0.1, 0.1]; want[axis] = length
            if np.abs(ext - np.array(want)).max() > 0.002 or abs(pts.max(axis=0)[axis] - length) > 0.002:
                P('AxisProbe: finish %d の範囲 %s（期待 %s）' % (fi, [round(x, 3) for x in ext], want))
    print('VERIFY checked_meshes=%d parts=%d budget_per_100m tier1=%.0f tier2=%.0f window_tier3=%.0f problems=%d' % (
        meshes_checked, len(manifest['parts']), t1, t2, rows[3] * 5, len(problems)))
    for p in problems: print('VERIFY problem: ' + p)
    if problems: sys.exit(1)


def main():
    opt = parse()
    root = os.path.abspath(opt['dir'])
    if opt['kit'] == 'street':
        verify_street(root)
    else:
        verify_city(root)


main()
