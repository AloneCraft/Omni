// AsteriaSurface（惑星と衛星の地表、VG の地形）の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → AsteriaDepthInvariance.hlsl → AsteriaCommon.hlsl →
// （ForwardLit だけ AsteriaLayout.hlsl → AsteriaPatterns.hlsl → AsteriaSurfaceShading.hlsl → AsteriaMoonShading.hlsl）→ このファイルの順に読みます。
// パスは ASTERIA_PASS_FORWARD / ASTERIA_PASS_DEPTH_ONLY / ASTERIA_PASS_DEPTH_NORMALS のどれかを define します。
// 深度を書く 3 つのパスは、同じ precise の式で位置とクリップ座標と SV_Depth を求めます（Depth Priming の穴を防ぐ）。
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
};

struct AsteriaSurfaceVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
};

AsteriaSurfaceVaryings AsteriaSurfaceVertex(AsteriaSurfaceAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    AsteriaSurfaceVaryings output = (AsteriaSurfaceVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 positionOS = input.positionOS.xyz;
    float3 normalOS = normalize(input.normalOS);
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
#if defined(ASTERIA_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(normalOS);
#endif
    }
    else
    {
        output.positionCS = OmniRadialInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(normalOS);
    }
    output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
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
    // 近接の細部の画素の大きさ。float の惑星座標（0.5 m 刻み）ではなくカメラ相対の位置から求める（微分は分岐の外で取る）。
    float nearFootprint = max(length(ddx(relative)), length(ddy(relative)));
    // 画素より大きく離れて見るときは、照明の法線を球の法線にします。台地の起伏は緩やかで遠景の陰影に効かず、
    // Cell ごとの法線の差と縁のスカートだけが升目のように浮くためです（画素が 100 m より細かくなるとメッシュの法線へ移る）。
    float meshWeight = saturate(2.0 - footprint / 100.0);
    float3 meshNormal = normalize(input.normalWS);
    float3 viewWS = OmniRadialUsesLogicalTransform()
        ? OmniRadialReconstructLogicalViewDirection(input.positionOS)
        : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(objectPosition));
    AsteriaSurfaceColor appearance;
    float3 detailSlope = 0.0;
    [branch] if (body == 0)
    {
        float3 layoutUp = AsteriaBodyToLayout(up);
        AsteriaSurfaceInfo info = AsteriaClassify(layoutUp, footprint);
        info.altitude = AsteriaPlanetAltitude(relative);
        info.view = AsteriaBodyToLayout(viewWS);
        info.meshNormal = AsteriaBodyToLayout(meshNormal);
        info.terrace = _AsteriaBody.y;
        appearance = AsteriaSurfaceAppearance(info, layoutUp, footprint);
        // 近接の細部: 自然の陸（陸・結晶地帯）は色むらと法線の凹凸、造成された舗装（環状都市帯・子午線・極の中枢・中央都市区・広場）は
        // 弱い色むらと小さな凹凸（舗装の粒と汚れ。建物の足元の地面）。
        bool naturalZone = info.zone == ASTERIA_ZONE_LAND || info.zone == ASTERIA_ZONE_CRYSTAL;
        bool pavedZone = info.zone == ASTERIA_ZONE_BELT || info.zone == ASTERIA_ZONE_MERIDIAN || info.zone == ASTERIA_ZONE_HUB
            || info.zone == ASTERIA_ZONE_CENTRAL || info.zone == ASTERIA_ZONE_PLAZA;
        [branch] if (naturalZone || pavedZone)
        {
            float albedoScale;
            float3 slope;
            AsteriaNearDetail(relative, nearFootprint, naturalZone ? info.landness : 0.6, albedoScale, slope);
            appearance.albedo *= albedoScale;
            detailSlope = naturalZone ? slope : slope * 0.3;
        }
    }
    else
    {
        appearance = AsteriaMoonAppearance(body, up, footprint);
    }
    float3 normal = normalize(lerp(up, meshNormal, meshWeight));
    // 近接の細部の勾配は接平面の成分だけを使い、法線を傾ける（勾配 0 なら変わらない）
    normal = normalize(normal - (detailSlope - dot(detailSlope, normal) * normal));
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
    outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
