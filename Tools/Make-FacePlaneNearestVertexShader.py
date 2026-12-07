# D06(新方式の精度の限界)の左の列で使う、検証用の Lit(固定する写し)を作ります。
# 設計: DevelopmentDocs/refactoring-designs/20261113-2000-face-plane-mesh-space-precision.md(段階 C)
#
# 製品の Lit は、CPU が「描画の中心を物体座標で表した値」を渡した物を、物体座標で面までの距離を測って描きます。
# この写しは新方式の SubShader に OMNI_FACE_PLANE_NEAREST_VERTEX を定義し、物体座標の経路を使わず、
# 段階 B の前の製品と同じく「視点に最も近い頂点の Logical の相対位置」から面までの距離を測ります。
# パスの本体(Assets/Radial/Hlsl/FacePlane/...)と共通の計算(RadialFacePlane.hlsl)は製品のものを読むので、
# 物体座標の経路の有無だけが製品と違います。
#
# 一度作ったら固定します。作り直すときだけ --force を付けます。
# 使い方: python -B Tools/Make-FacePlaneNearestVertexShader.py [--force]
import os, re, sys
root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..')).replace('\\', '/') + '/'
out_dir = root + 'Assets/Developer/Verification/Core/Shaders/FacePlaneNearestVertex/'
out = out_dir + 'Lit.shader'
if os.path.exists(out) and '--force' not in sys.argv:
    print('skip (固定済み。作り直すには --force)')
    sys.exit(0)

lit = open(root + 'Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader', encoding='utf-8').read()
name = 'Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit"'
assert lit.count(name) == 1
start = lit.find('    // Omni face plane:')
assert start >= 0, '新方式の SubShader が見つからない'
heads = [m.start() for m in re.finditer(r'^    SubShader[ \t]*$', lit, re.M) if m.start() > start]
assert len(heads) >= 2, 'SubShader の区切りが見つからない'
face, rest = lit[start:heads[1]], lit[heads[1]:]
count = face.count('#pragma use_dxc\n')
assert count >= 3, count
face = face.replace('#pragma use_dxc\n',
                    '#pragma use_dxc\n            #define OMNI_FACE_PLANE_NEAREST_VERTEX 1\n')
header = ('// 検証用(D06 の左の列): 新方式の面までの距離を、視点に最も近い頂点の Logical の相対位置から測る(段階 B の前の製品)。\n'
          '// 製品の Lit の写しに OMNI_FACE_PLANE_NEAREST_VERTEX を定義しただけで、パスの本体と共通の計算は製品のものを読む。\n'
          '// 作り直し: Tools/Make-FacePlaneNearestVertexShader.py --force\n')
s = (lit[:start] + face + rest).replace(name, header + 'Shader "Hidden/OmniVerification/FacePlaneNearestVertexLit"')
os.makedirs(out_dir, exist_ok=True)
open(out, 'w', encoding='utf-8', newline='\n').write(s)
print('wrote', out, 'defines:', count)
