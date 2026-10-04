// CosmicHierarchy の軌道線（CosmicOrbitLine）と光点（CosmicPointGlow）。どちらも加算合成で、深度は書かず SV_Depth で不透明の対数深度と ZTest を合わせます。
// 頂点関数は1引数、構造体は最初から UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます（BRG の sidecar 生成の条件）。
#ifndef COSMIC_HIERARCHY_SHADING_INCLUDED
#define COSMIC_HIERARCHY_SHADING_INCLUDED

struct CosmicMeshAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float2 uv         : TEXCOORD0;
};

// ── 軌道線 ──

struct CosmicOrbitVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
};

CosmicOrbitVaryings CosmicOrbitVertex(CosmicMeshAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    CosmicOrbitVaryings output = (CosmicOrbitVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 positionOS = input.positionOS.xyz;
    output.positionCS = OmniRadialUsesLogicalTransform() ? CosmicInvariantLogicalClip(positionOS) : CosmicInvariantObjectClip(positionOS);
    output.positionOS = CosmicInvariantDepthPosition(positionOS);
    return output;
}

void CosmicOrbitFragment(CosmicOrbitVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    float fade = CosmicFade();
    if (fade <= 0.001) discard;
    // 物理的な面の上の点（三角形の透視補間を Radial の写像の前へ戻した値）。長半径 = 1。
    float3 p = input.positionOS.xyz / input.positionOS.w;
    float ratio = max(_CosmicP1.x, 1e-3);
    float2 q = float2(p.x, p.z / ratio);
    float f = length(q) - 1.0;
    float fw = max(fwidth(f), 1e-7);
    float stroke = 1.0 - smoothstep(0.6, 1.6, abs(f) / fw);
    // 軌道が画面で小さく（半径 30 画素未満）なったら消します（遠くで1点に重なって明るい塊にならないため）。
    float pixelsPerUnit = 1.0 / max(fwidth(length(p.xz)), 1e-9);
    float size = smoothstep(8.0, 30.0, pixelsPerUnit);
    // 天体の今の位置（離心近点角）の後ろほど明るく。
    float body = _CosmicState[CosmicBodyIndex()].z;
    float angle = atan2(q.y, q.x);
    float behind = frac((body - angle) / (2.0 * PI));
    float trail = 0.3 + 0.7 * exp(-behind * 5.0);
    if (stroke * size <= 0.001) discard;
    outputColor = half4(_CosmicP0.rgb * (_CosmicP0.w * stroke * size * trail * fade), 0);
    outputDepth = CosmicInvariantFragmentDepth(input.positionOS, input.positionCS.z);
}

// ── 光点 ──
// _CosmicP1.w > 0.5 なら通過する恒星（CosmicFlyby）: 明るさ・表面温度（K）・光の半径（画素）を global の _CosmicState[番号].x・y・z から読みます
// （再生ごとに変わるので材質には書けない。材質を実行時に書き換えると BRG の sidecar へ伝わらない）。

// 表面温度（K）の色（明るさで割った黒体の色、CosmicHierarchyCatalogData.Blackbody と同じ近似）。
float3 CosmicFlybyStarColor(float kelvin)
{
    float t = clamp(kelvin, 1000.0, 40000.0) / 100.0;
    float r = t <= 66.0 ? 1.0 : saturate(1.29293618 * pow(t - 60.0, -0.1332047592));
    float g = t <= 66.0 ? saturate(0.39008157 * log(t) - 0.63184144) : saturate(1.12989086 * pow(t - 60.0, -0.0755148492));
    float b = t >= 66.0 ? 1.0 : (t <= 19.0 ? 0.0 : saturate(0.54320679 * log(t - 10.0) - 1.19625409));
    float3 c = float3(r, g, b);
    c *= c;
    return c / max(max(c.r, c.g), max(c.b, 1e-4));
}

struct CosmicGlowVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float2 corner : TEXCOORD0;
    nointerpolation float4 depthOS : TEXCOORD1;
    nointerpolation float visibility : TEXCOORD2;
};

// 物体空間のカメラ位置（CosmicShellPass.hlsl の CosmicEyeObjectSpace と同じ。そのファイルは殻の描画関数を要求するので読みません）。
float3 CosmicGlowEyeObjectSpace()
{
    if (OmniRadialUsesLogicalTransform() && !OmniRadialUsesSharedUnityTransform())
    {
        float3 mantissa;
        float exponent;
        OmniRadialLogicalEyePosition(float3(0, 0, 0), mantissa, exponent);
        float4 exponents = OmniRadialTransformExponentsValue();
        return OmniRadialInverseDirection(OmniRadialBasis(), -mantissa) * exp2(clamp(exponent - exponents.y, -126.0, 126.0));
    }
    return TransformWorldToObject(GetCameraPositionWS());
}

CosmicGlowVaryings CosmicGlowVertex(CosmicMeshAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    CosmicGlowVaryings output = (CosmicGlowVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 center = float3(0, 0, 0);
    float4 clip = OmniRadialUsesLogicalTransform() ? CosmicInvariantLogicalClip(center) : CosmicInvariantObjectClip(center);
    // 天体の円板の見かけの半径（画素）。物体空間は単位直径の球なので、半径 0.5 と視点までの距離から求めます。
    float distanceOS = length(CosmicGlowEyeObjectSpace());
    float angularRadius = asin(saturate(0.5 / max(distanceOS, 0.5)));
    float pixelAngle = 2.0 / (abs(UNITY_MATRIX_P[1][1]) * _ScaledScreenParams.y);
    float radiusPixels = angularRadius / max(pixelAngle, 1e-12);
    output.visibility = 1.0 - smoothstep(_CosmicP1.y, max(_CosmicP1.z, _CosmicP1.y + 1e-3), radiusPixels);
    // 頂点を中心から画素単位でずらします（uv は -1..1 の角）。
    float2 corner = input.uv;
    float glowPixels = _CosmicP1.w > 0.5 ? _CosmicState[CosmicBodyIndex()].z : _CosmicP1.x;
    clip.xy += corner * (2.0 * glowPixels) / _ScaledScreenParams.xy * clip.w;
    output.positionCS = clip;
    output.corner = corner;
    output.depthOS = CosmicInvariantDepthPosition(center);
    return output;
}

void CosmicGlowFragment(CosmicGlowVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    float4 state = _CosmicState[CosmicBodyIndex()];
    bool flyby = _CosmicP1.w > 0.5;
    float fade = flyby ? state.x : state.w * input.visibility;
    float r2 = dot(input.corner, input.corner);
    if (fade <= 0.001 || r2 >= 1.0) discard;
    float core = exp(-r2 * 22.0);
    float halo = exp(-r2 * 5.0) * 0.18 * (1.0 - r2);
    float3 color = flyby ? CosmicFlybyStarColor(state.y) : _CosmicP0.rgb;
    outputColor = half4(color * (_CosmicP0.w * (core + halo) * fade), 0);
    outputDepth = CosmicInvariantFragmentDepth(input.depthOS, input.positionCS.z);
}

#endif
