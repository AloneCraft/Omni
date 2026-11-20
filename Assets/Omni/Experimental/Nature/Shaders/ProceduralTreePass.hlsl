// 手続きの木(ProceduralTree.shader)の頂点・フラグメントの共通部。
// 使う側は Core.hlsl →(ForwardLit だけ Lighting.hlsl)→ RadialInject.hlsl → このファイルの順に読み、
// PROCEDURAL_TREE_PASS_FORWARD / _DEPTH_ONLY / _DEPTH_NORMALS / _SHADOW のどれかを define します。
// 頂点関数は 1 引数、構造体は UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます(BRG の sidecar 生成の条件)。全パスで UnityPerMaterial を同じにします。
// 頂点の値(ProceduralTreeMeshData): UV0 = 絵の座標、UV2 = 揺れの支点(xyz)と枝の長さ(w、幹は 0)、
// UV3 = (枝に沿った位置 0〜1、枝の位相 0〜1、小枝の震えの重み、樹冠の奥の深さ 0〜1)。
// 揺れの式は C# の ProceduralTreeWind.Offset と同じ(ボーンの風と見た目を揃える)。変えるときは両方を変える。
#ifndef PROCEDURAL_TREE_PASS_INCLUDED
#define PROCEDURAL_TREE_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _BaseColor;
    // 切り抜きの境(0 で切り抜かない)
    float  _Cutoff;
    // 葉の透け(裏から来る光の強さ)
    float  _Translucency;
    float  _NormalStrength;
    // 木の高さ(m)、幹・枝の揺れ(大きさ、速さ Hz)、小枝の震え(m、Hz)
    float  _TreeHeight;
    float  _TrunkSway;
    float  _TrunkFrequency;
    float  _BranchSway;
    float  _BranchFrequency;
    float  _SprayFlutter;
    float  _FlutterFrequency;
    // 0: 幹・枝・小枝をシェーダーで揺らす、1: 小枝の震えだけ(幹と枝はボーンが揺らす。ベイクした資産)
    float  _WindBones;
CBUFFER_END

TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

// 風(global)。xyz: ワールドの風の向き、w: 強さ(0 = 無風、1 = 普通の風)。未設定(0)なら、+X 向きの強さ 1。
float4 _ProceduralTreeWind;
// 揺れの時刻(秒、global)。0 より大きければ _Time.y の代わりに使う(Editor の見本は時刻が進まないため、見本が自分で渡す)。
float _ProceduralTreeTime;
// 遠くで消す距離(global)。x: 消し始める距離(m)、y: 消し終わる距離(m)。y が x 以下なら消さない。
// 間は画面のディザで画素を間引く(InterleavedGradientNoise < 残す割合 の画素だけ描く)。代わりに出す木の絵は残りの画素を描く(EarthTreeImpostorPass.hlsl)。
// 消し終わった所では、大きさ 0 にして描かない。
float4 _ProceduralTreeFade;
// 光の差し込み口(global。使う場面が物理の値を渡す。例: 地球の大気)。w = 1 のとき、太陽の光の色(主の光の color の代わり)と
// 周りの光(SH の代わり)に使う。w = 0 なら URP の主の光と SH を使う。
float4 _ProceduralTreeSunColor;
float4 _ProceduralTreeAmbientColor;

struct ProceduralTreeAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 tangentOS  : TANGENT;
    float2 uv         : TEXCOORD0;
    float4 windAnchor : TEXCOORD2;
    float4 windParams : TEXCOORD3;
};

struct ProceduralTreeVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float2 uv         : TEXCOORD1;
    float3 normalWS   : TEXCOORD2;
    float4 tangentWS  : TEXCOORD3;
    // x: 残す割合(0〜1。_ProceduralTreeFade)、y: 樹冠の奥の深さ(0 = 外側、1 = 幹の軸。UV3.w)
    float2 visible    : TEXCOORD4;
};

// 樹冠の奥の深さ(0〜1)による、太陽の光と空の光の残る割合(葉の陰の近似。ProceduralTreeGenerator.ComputeCrownDepth)。
// 木の絵(EarthTreeImpostorPass.hlsl)も同じ式を使う。変えるときは両方を変える。
// 暗くするのは奥(深さ 0.4〜0.85 でなめらかに)だけ。枝の途中の小枝まで暗くすると、外から見える小枝の多くが暗くなり、森全体が 3〜4 割暗くなった。
float2 ProceduralTreeCrownShade(float depth)
{
    float inner = smoothstep(0.4, 0.85, depth);
    return float2(1.0 - 0.85 * inner, 1.0 - 0.6 * inner);
}

// 残す割合(1 = 全部描く、0 = 描かない)。物体の原点(根元)の、目からの距離で決める。
float ProceduralTreeVisible()
{
    if (_ProceduralTreeFade.y <= _ProceduralTreeFade.x)
    {
        return 1.0;
    }
    float distance = length(OmniRadialObjectToLogicalCameraRelative(float3(0, 0, 0)));
    return smoothstep(_ProceduralTreeFade.y, _ProceduralTreeFade.x, distance);
}

// 揺れの横ずれ(物体空間)。windOS: 物体空間の風の向き(長さ 1)、strength: 風の強さ、time: 秒、treePhase: 木ごとの位相(0〜1)。
float3 ProceduralTreeWindOffset(float3 positionOS, float3 normalOS, float4 anchor, float4 params, float3 windOS, float strength, float time, float treePhase)
{
    const float tau = 6.2831853;
    float3 offset = 0;
    if (_WindBones < 0.5)
    {
        // 幹: 高さの 2 乗で曲がる。枝はその付け根の高さで幹と一緒に動く。
        float trunkHeight = (anchor.w > 0.0 ? anchor.y : positionOS.y) / max(_TreeHeight, 1e-3);
        float trunkWave = 0.6 + 0.4 * sin(tau * (_TrunkFrequency * time + treePhase));
        offset += windOS * (strength * _TrunkSway * _TreeHeight * trunkHeight * trunkHeight * trunkWave);
        // 枝: 付け根からの位置の 2 乗で上下に揺れ、風下へ少し流れる。
        if (anchor.w > 0.0)
        {
            float s = params.x;
            float bob = sin(tau * (_BranchFrequency * time + params.y + treePhase));
            float amplitude = strength * _BranchSway * anchor.w * s * s;
            offset += float3(0, 1, 0) * (amplitude * bob) + windOS * (amplitude * 0.5 * (0.5 + 0.5 * bob));
        }
    }
    // 小枝の震え(面の向きへ。位置で位相をずらす)
    float flutter = sin(tau * (_FlutterFrequency * time + params.y * 7.0) + dot(positionOS, float3(3.1, 1.7, 2.3)));
    offset += normalOS * (strength * _SprayFlutter * params.z * flutter);
    return offset;
}

float3 ProceduralTreeDisplace(ProceduralTreeAttributes input)
{
    float4 wind = _ProceduralTreeWind;
    float3 windWS = dot(wind.xyz, wind.xyz) > 1e-6 ? normalize(wind.xyz) : float3(1, 0, 0);
    float strength = dot(wind.xyz, wind.xyz) > 1e-6 ? wind.w : 1.0;
    float3 windOS = normalize(mul((float3x3)UNITY_MATRIX_I_M, windWS));
    windOS = normalize(windOS - float3(0, windOS.y, 0) + 1e-5);
    // 木ごとの位相: 物体の原点の位置から
    float3 originWS = UNITY_MATRIX_M._m03_m13_m23;
    float treePhase = frac(dot(originWS, float3(0.1317, 0.0731, 0.1093)));
    float time = _ProceduralTreeTime > 0.0 ? _ProceduralTreeTime : _Time.y;
    float3 positionOS = input.positionOS.xyz + ProceduralTreeWindOffset(input.positionOS.xyz, input.normalOS, input.windAnchor, input.windParams, windOS, strength, time, treePhase);
    // 消し終わった木は大きさ 0 にして、画素を作らない
    return ProceduralTreeVisible() > 0.0 ? positionOS : float3(0, 0, 0);
}

ProceduralTreeVaryings ProceduralTreeVertex(ProceduralTreeAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    ProceduralTreeVaryings output = (ProceduralTreeVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    precise float3 positionOS = ProceduralTreeDisplace(input);
    // 長さ 0 の接線(幹の先端などの縮退した頂点)は、方向の変換(内部で正規化する)で NaN になり、ブルームが周りへ広げて点滅して見える。
    // 法線に垂直な向きで代える(生成側は ProceduralTreeGenerator.AddTrunk で直した。ベイクした古い資産の保険)。
    float3 tangentOS = input.tangentOS.xyz;
    if (dot(tangentOS, tangentOS) < 1.0e-8)
    {
        tangentOS = abs(input.normalOS.y) < 0.99 ? cross(input.normalOS, float3(0, 1, 0)) : float3(1, 0, 0);
    }
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
        output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
        output.tangentWS = float4(OmniRadialObjectToLogicalDirection(tangentOS), input.tangentOS.w);
    }
    else
    {
        output.positionCS = OmniRadialInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(input.normalOS);
        output.tangentWS = float4(TransformObjectToWorldDir(tangentOS), input.tangentOS.w);
    }
#if defined(PROCEDURAL_TREE_PASS_SHADOW)
    // 影の地図(Radial を使わない Scene・見本の画面だけ)。URP の影の bias を掛ける。
    float3 positionWS = TransformObjectToWorld(positionOS);
    output.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, output.normalWS, _MainLightPosition.xyz));
    #if UNITY_REVERSED_Z
        output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
    #else
        output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
    #endif
#endif
    output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
    // 物理 clip-W の補間へ戻すため、面の上で変化する値に同次 w を掛けて渡します(fragment で割る)。
    float weight = output.positionOS.w;
    output.uv = TRANSFORM_TEX(input.uv, _BaseMap) * weight;
    output.normalWS *= weight;
    output.tangentWS.xyz *= weight;
    output.visible = float2(ProceduralTreeVisible(), input.windParams.w);
    return output;
}

#if defined(PROCEDURAL_TREE_PASS_SHADOW)
half4 ProceduralTreeFragment(ProceduralTreeVaryings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    float inverseWeight = rcp(max(input.positionOS.w, 1.0e-30f));
    float alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv * inverseWeight).a;
    clip(_Cutoff > 0.0 ? alpha - _Cutoff : 1.0);
    return 0;
}
#else
void ProceduralTreeFragment(ProceduralTreeVaryings input, bool frontFace : SV_IsFrontFace, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    UNITY_SETUP_INSTANCE_ID(input);
    float inverseWeight = rcp(max(input.positionOS.w, 1.0e-30f));
    float2 uv = input.uv * inverseWeight;
    float4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
    clip(_Cutoff > 0.0 ? albedo.a - _Cutoff : 1.0);
    // 消す途中: 画面のディザで画素を間引く(残りの画素は木の絵が描く)
    clip(input.visible.x - InterleavedGradientNoise(input.positionCS.xy, 0) - 1.0e-4);
    outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
    float3 normalWS = normalize(input.normalWS * inverseWeight);
    float4 tangentWS = float4(input.tangentWS.xyz * inverseWeight, input.tangentWS.w);
    float3 tangent = normalize(tangentWS.xyz - normalWS * dot(tangentWS.xyz, normalWS) + 1e-6);
    float3 bitangent = cross(normalWS, tangent) * tangentWS.w;
    float3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv), _NormalStrength);
    float3 shadingNormal = normalize(tangent * normalTS.x + bitangent * normalTS.y + normalWS * normalTS.z);
    // 両面の小枝: 裏から見た面は法線を裏返す(幹と枝は表だけ描くので、常に表)
    shadingNormal = frontFace ? shadingNormal : -shadingNormal;
#if defined(PROCEDURAL_TREE_PASS_FORWARD)
    float3 objectPosition = input.positionOS.xyz * inverseWeight;
    float3 positionWS = OmniRadialShadowPhysicalPosition(objectPosition);
    float3 viewWS = OmniRadialObjectToLogicalViewDirection(objectPosition);
    Light light = GetMainLight();
    float nl = dot(shadingNormal, light.direction);
    // 包み込む拡散(葉の塊は、光の当たらない側も少し明るい)と、裏から来る光の透け
    float wrap = saturate((nl + 0.35) / 1.35);
    float back = saturate(dot(-shadingNormal, light.direction)) * saturate(dot(viewWS, -light.direction) * 0.5 + 0.5);
    // 主の光は平行光なので、距離の減衰(distanceAttenuation)は使わない。この値は物体ごとの値(unity_LightData)から来て、
    // BRG でまとめて描くと 0 になり、木が真っ黒になった。
    float3 lightColor = _ProceduralTreeSunColor.w > 0.5 ? _ProceduralTreeSunColor.rgb : light.color;
    // 周りの光(SH)も BRG では物体ごとの値が 0 になりうるので、空の色(_GlossyEnvironmentColor)を下限にする。
    // 差し込み口の値(水平な面が空から受ける光)があれば、上向きほど明るく、下向きは半分ほどにする(岩と同じ 0.5 + 0.5 × 上向き)。
    // 上向き = 木の物体空間の +Y(地球のように場所で上が変わる世界でも、木の立つ向き)
    float3 upWS = normalize(OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalDirection(float3(0, 1, 0)) : TransformObjectToWorldDir(float3(0, 1, 0)));
    float upness = dot(shadingNormal, upWS);
    float3 ambient = _ProceduralTreeAmbientColor.w > 0.5
        ? _ProceduralTreeAmbientColor.rgb * (0.5 + 0.5 * upness)
        : max(SampleSH(shadingNormal), _GlossyEnvironmentColor.rgb * (0.6 + 0.4 * upness));
    // 樹冠の奥(幹と内側の枝)は外側の葉に遮られて暗い
    float2 shade = ProceduralTreeCrownShade(input.visible.y);
    float3 color = albedo.rgb * (lightColor * (wrap + _Translucency * back) * shade.x + ambient * shade.y);
    outputColor = half4(color, 1);
#elif defined(PROCEDURAL_TREE_PASS_DEPTH_NORMALS)
    outputColor = half4(NormalizeNormalPerPixel(shadingNormal), 0);
#else
    outputColor = input.positionCS.z;
#endif
}
#endif

#endif
