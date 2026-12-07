# -*- coding: utf-8 -*-
"""
Asteria の都市キットの look-dev（材質と法線を目で詰めるための比較用の舞台）。決定論の対象外。

  CLI: blender --background --factory-startup --python lookdev.py -- --out <dir> [--res 4096] [--textures <dir>] [--render]
  GUI: import runpy; L = runpy.run_path(r'<this file>', run_name='lookdev'); L['build'](r'<out>', res=4096)
       （GUI では factory 設定へ戻さず、データだけを消して組み直す。アドオン（MCP など）を落とさないため）

Unity の AsteriaStructure が表現できるものだけを使う: BaseColor・ORM（R = AO、G = 粗さ、B = 金属度）・法線（接空間、OpenGL の +Y）・発光。
手続きのノード、ベベル・AO のノード、変位は使わない。色の管理は Standard（Unity の比較ではトーンマップを揃えないため）。
生成のロジックは build_kit.py の関数をそのまま呼ぶ（ここで複製しない）。
"""
import sys, os, math, random, importlib

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import build_kit as K
importlib.reload(K)       # GUI で build_kit.py を直したら、組み直すたびに読み直す

LOOKDEV_SCENE = 'AsteriaLookdev'
SWATCH_X = 900.0          # 帯の見本の壁を置く x（建物の群から離す）


def clear_data():
    """GUI でも使える後片付け（read_factory_settings はアドオンを落とすので使わない）。"""
    for coll in (bpy.data.objects, bpy.data.meshes, bpy.data.materials, bpy.data.lights, bpy.data.cameras, bpy.data.worlds, bpy.data.images):
        if len(coll): bpy.data.batch_remove(list(coll))
    K._MESH_CACHE.clear()


def setup_view(sc, w, h):
    engines = [i.identifier for i in sc.render.bl_rna.properties['engine'].enum_items]
    sc.render.engine = 'BLENDER_EEVEE' if 'BLENDER_EEVEE' in engines else 'BLENDER_EEVEE_NEXT'
    sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = w, h, 100
    sc.render.image_settings.file_format = 'PNG'
    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.look = 'None'
    sc.view_settings.exposure = 0.0
    sc.view_settings.gamma = 1.0


def set_sun(elevation_deg=24.0, azimuth_deg=215.0, strength=4.0, color=(1.0, 0.96, 0.90)):
    """主星 1 灯（Unity の主光源に合わせる）。方位は +Y（北）から時計回り、高度は水平から。"""
    sun = bpy.data.objects.get('sun')
    if sun is None:
        light = bpy.data.lights.new('sun', 'SUN')
        sun = bpy.data.objects.new('sun', light); bpy.context.scene.collection.objects.link(sun)
    sun.data.energy = strength; sun.data.color = color; sun.data.angle = math.radians(0.27)
    # 光の向き（光源へ向かう向きの逆）を回転にする: Z 軸を光源の向きへ向ける
    from mathutils import Vector
    el, az = math.radians(elevation_deg), math.radians(azimuth_deg)
    to_light = Vector((math.sin(az) * math.cos(el), math.cos(az) * math.cos(el), math.sin(el)))
    sun.rotation_euler = to_light.to_track_quat('Z', 'Y').to_euler()
    return sun


def set_world(color=(0.030, 0.042, 0.070), strength=1.0):
    w = bpy.data.worlds.get('lookdev') or bpy.data.worlds.new('lookdev')
    w.use_nodes = True
    bg = next(n for n in w.node_tree.nodes if n.type == 'BACKGROUND')
    bg.inputs['Color'].default_value = (*color, 1.0); bg.inputs['Strength'].default_value = strength
    bpy.context.scene.world = w


def set_mode(mode):
    """昼（day）と夜（night）。Unity は灯り（発光）を昼に 0.03 倍まで弱めるので、昼の発光は小さくする。"""
    day = mode == 'day'
    set_sun(24.0 if day else 8.0, 215.0, 4.0 if day else 0.25, (1.0, 0.96, 0.90) if day else (0.75, 0.82, 1.0))
    set_world((0.33, 0.42, 0.58) if day else (0.020, 0.028, 0.050), 0.45 if day else 1.0)
    for mat in bpy.data.materials:
        bsdf = next((n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None) if mat.node_tree else None
        if bsdf is not None: bsdf.inputs['Emission Strength'].default_value = 0.12 if day else 2.0
    bpy.context.scene['lookdev_mode'] = mode


def camera(name, loc, target, lens):
    from mathutils import Vector
    cam = bpy.data.cameras.new(name); cam.lens = lens; cam.clip_start = 0.1; cam.clip_end = 100000
    ob = bpy.data.objects.new(name, cam); bpy.context.scene.collection.objects.link(ob)
    ob.location = loc
    ob.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    return ob


def swatch_board(mat):
    """帯 0〜7 を 1 階ずつ縦に積んだ見本の壁（幅 32 m = シート 1 周、-Y を向く）と、屋根の見本（帯 5）。"""
    rng = random.Random(K.stable_seed('lookdev-swatch'))
    mb = K.MB()
    for band in range(8):
        # 帯の間に 0.5 m の隙間を置き、帯の境目を見分けやすくする
        z0 = band * (K.BAND_H_M + 0.5)
        v0, v1 = K.band_v(band)
        a, b = (SWATCH_X - 16.0, 0.0), (SWATCH_X + 16.0, 0.0)
        mb.face([(a[0], a[1], z0), (b[0], b[1], z0), (b[0], b[1], z0 + K.BAND_H_M), (a[0], a[1], z0 + K.BAND_H_M)],
                [(0.0, v0), (1.0, v0), (1.0, v1), (0.0, v1)], (0, -1, 0))
    K.roof(mb, K.rect_poly(SWATCH_X, -14.0, 32.0, 24.0), 0.0, K.B_CIRCUIT, rng)
    return K.place('swatch', mb, mat, (0, 0, 0))


def build(out_dir, res=4096, textures_dir=None, render=False, w=1920, h=1080):
    out_dir = os.path.abspath(out_dir)
    os.makedirs(out_dir, exist_ok=True)
    clear_data()
    sc = bpy.context.scene
    sc.name = LOOKDEV_SCENE
    if not textures_dir:
        K.build_textures(out_dir, res)
        textures_dir = os.path.join(out_dir, 'Textures')
    mat = K.kit_material(textures_dir)
    setup_view(sc, w, h)

    # 建物の群（近景の通り）。LOD0。型は外装の帯がひと通り見える組み合わせ。
    built = {}
    def get(t, v):
        if (t, v) not in built: built[(t, v)] = K.TYPES[t]['build'](v, 0)
        return built[(t, v)]
    K.place('ground', K.ground(mat, 400), mat, (0, 0, -0.05))
    K.place('tower_v2', get('Tower', 2), mat, (0, 0, 0))
    K.place('slab_v0', get('Slab', 0), mat, (130, 40, 0), rot_z=math.radians(90))
    K.place('works_v2', get('Works', 2), mat, (-120, 90, 0))
    K.place('court_v1', get('Court', 1), mat, (40, 170, 0))
    K.place('tower_v1', get('Tower', 1), mat, (-150, -60, 0))
    swatch_board(mat)

    camera('cam_street', (-95, -120, 14), (0, 0, 45), 26)
    camera('cam_facade', (-30, -70, 18), (-10, -40, 24), 35)            # 基壇と塔身の外装の接写
    camera('cam_swatch', (SWATCH_X, -55, 18), (SWATCH_X, 0, 17.5), 32)   # 帯の見本の正面
    camera('cam_grazing', (SWATCH_X - 34, -9, 10), (SWATCH_X + 6, 0, 14), 30)   # 斜めから（法線の起伏が読める角度）
    sc.camera = bpy.data.objects['cam_street']
    set_mode('day')

    path = os.path.join(out_dir, 'AsteriaKit_Lookdev.blend')
    bpy.ops.wm.save_as_mainfile(filepath=path)
    if render:
        render_all(out_dir)
    print('LOOKDEV saved=%s' % path)
    return path


def reload_textures():
    """build_kit.py の描き方を直して Textures を書き直した後、開いたままの .blend に読み直させる。"""
    for im in bpy.data.images:
        if im.filepath: im.reload()


def render_all(out_dir, cameras=('cam_street', 'cam_facade', 'cam_swatch', 'cam_grazing'), modes=('day', 'night')):
    sc = bpy.context.scene
    os.makedirs(os.path.abspath(out_dir), exist_ok=True)
    for mode in modes:
        set_mode(mode)
        for name in cameras:
            sc.camera = bpy.data.objects[name]
            sc.render.filepath = os.path.join(os.path.abspath(out_dir), 'render_%s_%s.png' % (mode, name))
            bpy.ops.render.render(write_still=True)
    set_mode(modes[0])


def parse_args():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    opt = {'out': None, 'res': 4096, 'textures': None, 'render': False}
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == '--out': opt['out'] = argv[i + 1]; i += 2
        elif a == '--res': opt['res'] = int(argv[i + 1]); i += 2
        elif a == '--textures': opt['textures'] = argv[i + 1]; i += 2
        elif a == '--render': opt['render'] = True; i += 1
        else: raise SystemExit('unknown argument: ' + a)
    if not opt['out']: raise SystemExit('--out is required')
    return opt


if __name__ == '__main__':
    o = parse_args()
    build(o['out'], o['res'], o['textures'], o['render'])
