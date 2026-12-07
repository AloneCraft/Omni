# 奥行きの改善の歴史を見せる、奥行き線形補間と奥行き対数補間の検証用シェーダー(手書き扱いで固定する写し)を作ります。
# 設計: DevelopmentDocs/refactoring-designs/20261113-1500-radial-face-plane-depth.md(奥行き線形補間・奥行き対数補間の見本)
#
# 製品の変換器が作る Radial 用の Lit は、交点方式(面と視線の交点)を先頭の SubShader に持ちます。
# 奥行き線形補間と奥行き対数補間の見本は変換器を通さず、不具合が出るまま残します(利用者の指示: 対数変換と、それに伴う不具合の改善の歴史を見られるように)。
#   Raster(奥行き線形補間):       頂点を写像した後の Z をラスタが補間した値をそのまま奥行きにする(SV_Depth を書かない。最初の方式)。
#                 三角形の中は写像前の直線の上に乗らないので、交わる面・長い面の前後が崩れる。
#   Interpolated(奥行き対数補間): 頂点の物体座標を補間し、画素で写像し直して SV_Depth に書く(段階 2 の前の製品の方式)。
#                 三角形がとても長いと補間の桁が足りず、奥行きが崩れる。
#
# 一度作ったら固定します(変換器の出力が変わっても追従させない)。作り直すときだけ --force を付けます。
# 使い方: python -B Tools/Make-DepthHistoryVerificationShaders.py [--force]
import os, re, sys
root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..')).replace('\\', '/') + '/'
gen = root + 'Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/'
P = 'Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/'
base = 'Assets/Developer/Verification/Core/Shaders/DepthHistoryBrg/'
force = '--force' in sys.argv
NAMES = ['LitForwardPass.hlsl', 'DepthOnlyPass.hlsl', 'LitDepthNormalsPass.hlsl']


def rep(s, a, b, c=1):
    assert s.count(a) == c, (a[:80], s.count(a))
    return s.replace(a, b)


def old_subshader_only(shader):
    """生成した Lit から、交点方式の SubShader(タグ OmniRadialDepth = FacePlane)を取り除く。"""
    start = shader.find('    // Omni face plane:')
    if start < 0:
        return shader
    heads = [m.start() for m in re.finditer(r'^    SubShader[ \t]*$', shader, re.M) if m.start() > start]
    assert len(heads) >= 2, 'SubShader の区切りが見つからない'
    out = shader[:start] + shader[heads[1]:]
    assert 'OmniRadialDepth' not in out and 'Hlsl/FacePlane' not in out
    return out


def raster(name, s):
    # 頂点: 論理の近接面のために Z を 0.5w に固定する処理を外す(写像後の Z をそのままラスタへ渡す)。
    s = rep(s, '    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);\n', '')
    # 画素: SV_Depth を書かず、ラスタの Z(写像後の頂点の Z を補間した値)をそのまま使う。
    resolve = '    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);\n'
    raster_line = '    // 奥行き線形補間(最初の方式): 奥行きはラスタの Z のまま。SV_Depth を書かない。\n    float outputDepth = input.positionCS.z;\n'
    if name == 'DepthOnlyPass.hlsl':
        s = rep(s, 'half DepthOnlyFragment(Varyings input, out float outputDepth : SV_Depth) : SV_TARGET',
                'half DepthOnlyFragment(Varyings input) : SV_TARGET')
    else:
        s = rep(s, '    Varyings input, out float outputDepth : SV_Depth\n', '    Varyings input\n')
    s = rep(s, resolve, raster_line)
    assert ': SV_Depth' not in s
    return s


VARIANTS = {
    'Interpolated': ('Hidden/OmniVerification/DepthHistoryInterpolatedLit',
                     '頂点の物体座標を補間し、画素で写像し直して SV_Depth に書く(段階 2 の前の製品の方式)。三角形がとても長いと奥行きが崩れる。',
                     lambda name, s: s),
    'Raster': ('Hidden/OmniVerification/DepthHistoryRasterLit',
               '写像後の頂点の Z をラスタが補間した値をそのまま奥行きにする(SV_Depth を書かない。最初の方式)。交わる面・長い面の前後が崩れる。',
               raster),
}

lit = old_subshader_only(open(root + 'Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader', encoding='utf-8').read())
for variant, (shader_name, description, fn) in VARIANTS.items():
    out = root + base + variant + '/'
    if os.path.exists(out + 'Lit.shader') and not force:
        print('skip (固定済み。作り直すには --force): ' + variant)
        continue
    os.makedirs(out, exist_ok=True)
    header = ('// 奥行きの改善の歴史の見本(' + {'Raster': '奥行き線形補間', 'Interpolated': '奥行き対数補間'}[variant] + '、' + variant + '): ' + description + '\n'
              '// 製品の変換器の出力ではなく、固定した手書き扱いの写しです(変換器が変わっても追従しない)。\n'
              '// 作り直し: Tools/Make-DepthHistoryVerificationShaders.py --force\n')
    for name in NAMES:
        s = open(gen + name, encoding='utf-8').read()
        open(out + name, 'w', encoding='utf-8', newline='\n').write(header + fn(name, s))
    s = rep(lit, 'Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit"', header + 'Shader "' + shader_name + '"')
    for name in NAMES:
        s = rep(s, '#include "' + P + name + '"', '#include "' + base + variant + '/' + name + '"')
    open(out + 'Lit.shader', 'w', encoding='utf-8', newline='\n').write(s)
    print('ok: ' + variant)
