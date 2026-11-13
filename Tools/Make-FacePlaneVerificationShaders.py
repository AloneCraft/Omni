# 検証用(段階 1)の新方式シェーダーを作り直します: 奥行き・照明の位置・模様を「面と視線の交点」から作る。
# 設計: Docs/refactoring-designs/20261113-1500-radial-face-plane-depth.md
# 元: Assets/Radial の生成済み HLSL と Radial 用 Lit(生成物が変わったら、このスクリプトを流し直す)。
# 使い方: python -B Tools/Make-FacePlaneVerificationShaders.py
import os
root=os.path.abspath(os.path.join(os.path.dirname(__file__),'..')).replace('\\','/')+'/'
gen=root+'Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/'
out=root+'Assets/Omni/Core/Verification/Shaders/FacePlaneBrg/'
os.makedirs(out,exist_ok=True)
header='''// 検証用(段階 1)の写し: Assets/Radial の生成済み HLSL を元に、奥行き・照明の位置・模様を「面と視線の交点」から作る形へ書き換えたもの。
// 生成器の出力ではありません。元の生成物が変わったら Tools/Make-FacePlaneVerificationShaders.py で作り直します。
// FacePlaneLit.shader(Radial 用 Lit の検証用の写し)と、BRG の生成器がそこから作る BRG 用の版だけが読み込みます。
'''
FACE='#include "Assets/Omni/Core/Verification/Shaders/RadialFacePlane.hlsl"\n'
READ='''OmniFacePlaneHit OmniFacePlaneReadHit(float4 facePosition0, float4 facePosition1, float4 facePosition2,
    float4 faceRelative0, float4 faceRelative1, float4 faceRelative2, float4 positionCS)
{
    OmniFacePlaneVertex v0, v1, v2;
    v0.positionOS = facePosition0; v1.positionOS = facePosition1; v2.positionOS = facePosition2;
    v0.relative = faceRelative0; v1.relative = faceRelative1; v2.relative = faceRelative2;
    return OmniFacePlaneIntersect(v0, v1, v2, positionCS);
}
#define OMNI_FACE_PLANE_READ_HIT(input) OmniFacePlaneReadHit( \\
    GetAttributeAtVertex(input.omniFacePosition, 0), GetAttributeAtVertex(input.omniFacePosition, 1), GetAttributeAtVertex(input.omniFacePosition, 2), \\
    GetAttributeAtVertex(input.omniFaceRelative, 0), GetAttributeAtVertex(input.omniFaceRelative, 1), GetAttributeAtVertex(input.omniFaceRelative, 2), \\
    input.positionCS)
#define OMNI_FACE_PLANE_LERP(input, member, b) (b.x * GetAttributeAtVertex(input.member, 0) + b.y * GetAttributeAtVertex(input.member, 1) + b.z * GetAttributeAtVertex(input.member, 2))
'''
def edit(name,fn):
    s=open(gen+name,encoding='utf-8').read()
    s=fn(s)
    open(out+name,'w',encoding='utf-8',newline='\n').write(header+s)

def rep(s,a,b,c=1):
    assert s.count(a)==c,(a[:80],s.count(a)); return s.replace(a,b)

def forward(s):
    s=rep(s,'#include "Assets/Omni/Core/Runtime/Sharders/RadialShadowSpace.hlsl"\n','#include "Assets/Omni/Core/Runtime/Sharders/RadialShadowSpace.hlsl"\n'+FACE+READ+'static bool omniFaceValid = false;\nstatic OmniFacePlaneHit omniFaceHit;\n')
    s=rep(s,'    float4 omniDepthPositionOS : TEXCOORD13;\n','''    float4 omniDepthPositionOS : TEXCOORD13;
    nointerpolation float4 omniFacePosition : TEXCOORD14;
    nointerpolation float4 omniFaceRelative : TEXCOORD15;
    nointerpolation float4 omniFaceUv       : TEXCOORD16;
    nointerpolation float4 omniFaceNormal   : TEXCOORD17;
    nointerpolation float4 omniFaceTangent  : TEXCOORD18;
''')
    s=rep(s,'''    float3 omniFragmentPositionWSTrue =
        OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);''','''    float3 omniFragmentPositionWSTrue = omniFaceValid
        ? OmniFacePlanePhysicalPosition(omniFaceHit)
        : OmniRadialReconstructPhysicalWorldPosition(input.omniDepthPositionOS);''')
    s=rep(s,'''    half3 viewDirWS = (half3)OmniRadialReconstructLogicalViewDirection(
        input.omniDepthPositionOS);
#if defined(_NORMALMAP) || defined(_DETAIL)
    float sgn''','''    half3 viewDirWS = omniFaceValid
        ? (half3)OmniFacePlaneViewDirection(omniFaceHit)
        : (half3)OmniRadialReconstructLogicalViewDirection(input.omniDepthPositionOS);
#if defined(_NORMALMAP) || defined(_DETAIL)
    float sgn''')
    s=rep(s,'''    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);
    return output;''','''    {
        OmniFacePlaneVertex face = OmniFacePlaneVertexValues(input.positionOS.xyz);
        output.omniFacePosition = face.positionOS;
        output.omniFaceRelative = face.relative;
        output.omniFaceUv = float4(TRANSFORM_TEX(input.texcoord, _BaseMap), 0.0f, 0.0f);
        output.omniFaceNormal = float4(output.normalWS, 0.0f);
#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR)
        output.omniFaceTangent = output.tangentWS;
#endif
    }
    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);
    output.positionCS = OmniFacePlaneRasterClip(output.positionCS);
    return output;''')
    s=rep(s,'''    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);''','''    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);
    // 検証用: 面と視線の交点から、奥行き・照明の位置・模様・法線を作る(補間した値を使わない)。
    if (OmniFacePlaneActive())
    {
        omniFaceHit = OMNI_FACE_PLANE_READ_HIT(input);
        if (!omniFaceHit.valid) clip(-1.0f);
        omniFaceValid = true;
        outputDepth = OmniFacePlaneDepth(omniFaceHit);
        float3 omniB = omniFaceHit.barycentric;
        input.uv = OMNI_FACE_PLANE_LERP(input, omniFaceUv, omniB).xy;
        input.normalWS = OMNI_FACE_PLANE_LERP(input, omniFaceNormal, omniB).xyz;
#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR)
        input.tangentWS = OMNI_FACE_PLANE_LERP(input, omniFaceTangent, omniB);
#endif
    }''')
    return s

def depthonly(s):
    s=rep(s,'#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"\n','#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"\n'+FACE+READ)
    s=rep(s,'    float4 omniDepthPositionOS : TEXCOORD13;\n','''    float4 omniDepthPositionOS : TEXCOORD13;
    nointerpolation float4 omniFacePosition : TEXCOORD14;
    nointerpolation float4 omniFaceRelative : TEXCOORD15;
''')
    s=rep(s,'''    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);
    return output;''','''    {
        OmniFacePlaneVertex face = OmniFacePlaneVertexValues(input.position.xyz);
        output.omniFacePosition = face.positionOS;
        output.omniFaceRelative = face.relative;
    }
    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);
    output.positionCS = OmniFacePlaneRasterClip(output.positionCS);
    return output;''')
    s=rep(s,'''    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);
#if defined(_ALPHATEST_ON)
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);
#endif''','''    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);
#if defined(_ALPHATEST_ON)
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);
#endif
    if (OmniFacePlaneActive())
    {
        OmniFacePlaneHit omniHit = OMNI_FACE_PLANE_READ_HIT(input);
        if (!omniHit.valid) clip(-1.0f);
        outputDepth = OmniFacePlaneDepth(omniHit);
    }''')
    return s

def depthnormals(s):
    s=rep(s,'#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"\n','#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"\n'+FACE+READ)
    s=rep(s,'    float4 omniDepthPositionOS : TEXCOORD13;\n','''    float4 omniDepthPositionOS : TEXCOORD13;
    nointerpolation float4 omniFacePosition : TEXCOORD14;
    nointerpolation float4 omniFaceRelative : TEXCOORD15;
    nointerpolation float4 omniFaceNormal   : TEXCOORD16;
''')
    s=rep(s,'''    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);
    return output;''','''    {
        OmniFacePlaneVertex face = OmniFacePlaneVertexValues(input.positionOS.xyz);
        output.omniFacePosition = face.positionOS;
        output.omniFaceRelative = face.relative;
        output.omniFaceNormal = float4(output.normalWS, 0.0f);
    }
    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);
    output.positionCS = OmniFacePlaneRasterClip(output.positionCS);
    return output;''')
    s=rep(s,'''    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);
#if defined(REQUIRES_UV_INTERPOLATOR)
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);
#endif''','''    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);
#if defined(REQUIRES_UV_INTERPOLATOR)
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);
#endif
    if (OmniFacePlaneActive())
    {
        OmniFacePlaneHit omniHit = OMNI_FACE_PLANE_READ_HIT(input);
        if (!omniHit.valid) clip(-1.0f);
        outputDepth = OmniFacePlaneDepth(omniHit);
        input.normalWS = OMNI_FACE_PLANE_LERP(input, omniFaceNormal, omniHit.barycentric).xyz;
    }''')
    return s

edit('LitForwardPass.hlsl',forward)
edit('DepthOnlyPass.hlsl',depthonly)
edit('LitDepthNormalsPass.hlsl',depthnormals)

# Radial 用 Lit(BRG の生成器の元)を写す。BRG 用の版は、材質が BRG で描かれるときに BRG の生成器が
# Assets/Radial/BRG/Shaders/<この Shader の GUID>_BRG.shader へ作る。
src=root+'Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader'
s=open(src,encoding='utf-8').read()
s=rep(s,'Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit"','''// 検証用(段階 1): Radial 用の URP Lit(Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit)の写しで、色・DepthOnly・DepthNormals の
// 3 つのパスだけ、FacePlaneBrg の書き換えた HLSL を読みます(奥行き・照明の位置・模様を面と視線の交点から作る)。DXC を使うので DX12 専用です。
// BRG で描くときは、BRG の生成器がこの Shader から BRG 用の版を作ります。作り直し: Tools/Make-FacePlaneVerificationShaders.py
Shader "Hidden/OmniVerification/FacePlaneLit"''')
P='Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/'
V='Assets/Omni/Core/Verification/Shaders/FacePlaneBrg/'
for name in ['LitForwardPass.hlsl','DepthOnlyPass.hlsl','LitDepthNormalsPass.hlsl']:
    n=s.count('#include "'+P+name+'"')
    assert n==1,(name,n)
    s=s.replace('#include "'+P+name+'"','#pragma use_dxc\n            #pragma require barycentrics\n            #include "'+V+name+'"')
open(root+V+'FacePlaneLit.shader','w',encoding='utf-8',newline='\n').write(s)
print('ok')
