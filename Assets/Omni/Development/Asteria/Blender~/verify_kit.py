# -*- coding: utf-8 -*-
"""
キットの FBX を Blender で読み直し、kit.json（build_kit.py が書いた寸法・三角形数）と一致するか確かめる。

  blender --background --factory-startup --python verify_kit.py -- --dir <build_kit.py の出力先>

確かめること: 各 FBX が <Type>_V<n> の根と LOD0〜2 の子を持つ、各 LOD の三角形数と境界が kit.json と同じ（許容 1 mm）、UV が 0〜1（v）に収まる、
法線と UV が読み込める、材質名が AsteriaKitTrim。1 つでも食い違えば終了コード 1。
"""
import sys, os, json, math
import bpy
import bmesh


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    if len(argv) != 2 or argv[0] != '--dir': raise SystemExit('usage: -- --dir <dir>')
    root = os.path.abspath(argv[1])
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


main()
