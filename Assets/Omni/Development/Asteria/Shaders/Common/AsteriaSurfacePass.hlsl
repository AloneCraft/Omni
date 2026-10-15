// AsteriaSurface（惑星と衛星の地表、PlanetSurfaceLod のパッチ）の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → SurfaceMorph.hlsl → AsteriaDepthInvariance.hlsl → AsteriaCommon.hlsl →
// （ForwardLit だけ AsteriaLayout.hlsl → AsteriaPatterns.hlsl → AsteriaSurfaceShading.hlsl → AsteriaMoonShading.hlsl）→ このファイルの順に読みます。
// パスは ASTERIA_PASS_FORWARD / ASTERIA_PASS_DEPTH_ONLY / ASTERIA_PASS_DEPTH_NORMALS のどれかを define します。
// 深度を書く 3 つのパスは、分割・統合の補間も含めて同じ precise の式で位置とクリップ座標と SV_Depth を求めます（Depth Priming の穴を防ぐ）。
// 頂点関数は 1 引数、構造体は UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます（BRG の sidecar 生成の条件）。
#ifndef ASTERIA_SURFACE_PASS_INCLUDED
#define ASTERIA_SURFACE_PASS_INCLUDED

CBUFFER_START(UnityPerMaterial)
    // x = 天体（0 アステリア、1 イシュア、2 ノクティス）、y = 1 なら峡谷の近景の段のメッシュ（AsteriaCanyon）、zw = 未使用
    float4 _AsteriaBody;
CBUFFER_END

struct AsteriaSurfaceAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 tangentOS  : TANGENT;
    float4 morphPosition : TEXCOORD3;
    float4 morphNormal   : TEXCOORD4;
};

struct AsteriaSurfaceVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
};

// 分割・統合の補間後の位置（全パスで同じ式。precise で演算の並べ替えを禁じる）。
float3 AsteriaMorphedPosition(float3 position, float4 delta, float signedDuration)
{
    precise float3 result = SurfaceMorphPosition(position, delta, signedDuration, _Time.y);
    return result;
}

AsteriaSurfaceVaryings AsteriaSurfaceVertex(AsteriaSurfaceAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    AsteriaSurfaceVaryings output = (AsteriaSurfaceVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 positionOS = AsteriaMorphedPosition(input.positionOS.xyz, input.morphPosition, input.morphNormal.w);
    float3 normalOS = normalize(input.normalOS + input.morphNormal.xyz * SurfaceParentWeight(_Time.y, input.morphPosition.w, input.morphNormal.w));
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = AsteriaInvariantLogicalClip(positionOS);
#if defined(ASTERIA_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(normalOS);
#endif
    }
    else
    {
        output.positionCS = AsteriaInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(normalOS);
    }
    output.positionOS = AsteriaInvariantDepthPosition(positionOS);
    return output;
}

void AsteriaSurfaceFragment(AsteriaSurfaceVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
#if defined(ASTERIA_PASS_FORWARD)
    float3 objectPosition = input.positionOS.xyz / input.positionOS.w;
    // 天体の番号（材質の値: 0 = 惑星、1.. = 衛星）。衛星は惑星の区域の判定をせず、衛星の見た目だけを求めます。
    int body = (int)round(_AsteriaBody.x);
    float3 relative = OmniRadialObjectToLogicalCameraRelative(objectPosition);
    float3 planet = _AsteriaCameraBodies[body].xyz + relative;
    float3 up = normalize(planet);
    float footprint = max(length(ddx(planet)), length(ddy(planet)));
    // 画素より大きく離れて見るときは、照明の法線を球の法線にします。台地の起伏は緩やかで遠景の陰影に効かず、
    // LOD のパッチごとの法線の差と縁のスカートだけが升目のように浮くためです（画素が 100 m より細かくなるとメッシュの法線へ移る）。
    float meshWeight = saturate(2.0 - footprint / 100.0);
    float3 meshNormal = normalize(input.normalWS);
    float3 viewWS = OmniRadialUsesLogicalTransform()
        ? OmniRadialReconstructLogicalViewDirection(input.positionOS)
        : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(objectPosition));
    AsteriaSurfaceColor appearance;
    [branch] if (body == 0)
    {
        float3 layoutUp = AsteriaBodyToLayout(up);
        AsteriaSurfaceInfo info = AsteriaClassify(layoutUp, footprint);
        info.altitude = AsteriaPlanetAltitude(relative);
        info.view = AsteriaBodyToLayout(viewWS);
        info.meshNormal = AsteriaBodyToLayout(meshNormal);
        info.terrace = _AsteriaBody.y;
        appearance = AsteriaSurfaceAppearance(info, layoutUp, footprint);
    }
    else
    {
        appearance = AsteriaMoonAppearance(body, up, footprint);
    }
    float3 normal = normalize(lerp(up, meshNormal, meshWeight));
    // 規則から求めた法線（峡谷の段）。配置の座標と天体座標は X と Y の入れ替えなので、同じ関数で戻します。
    normal = normalize(lerp(normal, AsteriaBodyToLayout(appearance.normal.xyz), appearance.normal.w));
    // 直射の大気の透過率と天空照度は、惑星の中心からの位置で引きます（衛星では惑星の影の判定になる）
    float3 planetCentered = _AsteriaCameraPlanet.xyz + relative;
    float3 color = AsteriaShadeSurface(appearance, normal, viewWS, up, body == 0 ? 1.0 : 0.0, planetCentered);
    outputColor = half4(color, 1);
#elif defined(ASTERIA_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    outputDepth = AsteriaInvariantFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
