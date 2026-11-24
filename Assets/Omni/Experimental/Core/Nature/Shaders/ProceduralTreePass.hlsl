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

#if defined(PROCEDURAL_TREE_INSTANCED)
// まとめ描き(Omni/ProceduralTree/TreeInstanced。地球の EarthForestBatch が区画ごとに描く)。物体空間は区画の局所で、木ごとの値を一覧から引く。
// 1 本 = float4 2 つ: (区画の局所の位置 xyz, 大きさ)、(向き yaw の cos, sin, 揺れの位相 0〜1, 0)。向きは区画の +Y のまわり(Unity の AngleAxis と同じ向き)。
StructuredBuffer<float4> _TreeInstances;
// この描画の 1 本目の番号(区画の一覧の中の、同じ形・材質の並びの始まり)
int _TreeInstanceOffset;
// 区画の局所での風の向き(xyz、長さ 1。1 本ずつ描くときの UNITY_MATRIX_I_M × 世界の風の向きと同じ値を CPU が求める)
float4 _TreeTileWind;

struct ProceduralTreeInstance
{
    float3 offset;
    float scale;
    float2 yaw;
    float phase;
};

ProceduralTreeInstance ProceduralTreeLoadInstance(uint instanceID)
{
    uint index = (uint)_TreeInstanceOffset + instanceID;
    float4 a = _TreeInstances[index * 2];
    float4 b = _TreeInstances[index * 2 + 1];
    ProceduralTreeInstance instance;
    instance.offset = a.xyz;
    instance.scale = a.w;
    instance.yaw = b.xy;
    instance.phase = b.z;
    return instance;
}

// 木の物体空間の向き → 区画の局所(+Y のまわりに yaw だけ回す)
float3 ProceduralTreeRotateToTile(float3 v, float2 yaw)
{
    return float3(yaw.x * v.x + yaw.y * v.z, v.y, -yaw.y * v.x + yaw.x * v.z);
}

// 区画の局所の向き → 木の物体空間(逆回し)
float3 ProceduralTreeRotateToTree(float3 v, float2 yaw)
{
    return float3(yaw.x * v.x - yaw.y * v.z, v.y, yaw.y * v.x + yaw.x * v.z);
}

// 木の物体空間の点 → 区画の局所の点
float3 ProceduralTreeToTile(float3 p, ProceduralTreeInstance instance)
{
    return instance.offset + ProceduralTreeRotateToTile(p * instance.scale, instance.yaw);
}
#endif

struct ProceduralTreeAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 tangentOS  : TANGENT;
    float2 uv         : TEXCOORD0;
    float4 windAnchor : TEXCOORD2;
    float4 windParams : TEXCOORD3;
#if defined(PROCEDURAL_TREE_INSTANCED)
    uint treeInstance : SV_InstanceID;
#endif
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
#if defined(PROCEDURAL_TREE_INSTANCED)
    // 木の物体空間の位置(同次 w を掛けて渡す。樹皮・小枝の色のむらと樹冠の陰に使う)と、木の向き(yaw の cos, sin)
    float4 treePositionOS : TEXCOORD5;
    float2 treeYaw    : TEXCOORD6;
#endif
};

// 樹冠の奥の深さ(0〜1)による、太陽の光と空の光の残る割合(葉の陰の近似。ProceduralTreeGenerator.ComputeCrownDepth)。
// 木の絵(EarthTreeImpostorPass.hlsl)も同じ式を使う。変えるときは両方を変える。
// 暗くするのは奥(深さ 0.4〜0.85 でなめらかに)だけ。枝の途中の小枝まで暗くすると、外から見える小枝の多くが暗くなり、森全体が 3〜4 割暗くなった。
float2 ProceduralTreeCrownShade(float depth)
{
    float inner = smoothstep(0.4, 0.85, depth);
    return float2(1.0 - 0.85 * inner, 1.0 - 0.6 * inner);
}

// 0〜1 の乱数(格子の点ごと)。
float ProceduralTreeHash(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

// 0〜1 のなめらかなノイズ(格子の点の乱数を 3 次でつなぐ。格子の間隔は座標の 1)。絵の無い大きなむらに使う。
float ProceduralTreeValueNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float x00 = lerp(ProceduralTreeHash(i + float3(0, 0, 0)), ProceduralTreeHash(i + float3(1, 0, 0)), f.x);
    float x10 = lerp(ProceduralTreeHash(i + float3(0, 1, 0)), ProceduralTreeHash(i + float3(1, 1, 0)), f.x);
    float x01 = lerp(ProceduralTreeHash(i + float3(0, 0, 1)), ProceduralTreeHash(i + float3(1, 0, 1)), f.x);
    float x11 = lerp(ProceduralTreeHash(i + float3(0, 1, 1)), ProceduralTreeHash(i + float3(1, 1, 1)), f.x);
    return lerp(lerp(x00, x10, f.y), lerp(x01, x11, f.y), f.z);
}

// 樹皮の色の手直し(画面に描くパスだけ。木の絵を撮るパスは元の絵の色のまま。下の大きなむらは平均がほぼ 1 なので、遠くの木の絵と色の平均は揃う)。
// objectPosition: 物体の空間の位置(m。原点は根元、+Y が上)。
// 1) 絵は高さ方向に幹の周の長さ(1.3〜1.9 m)ごとに繰り返すので、同じ割れ目が等間隔に並んで横の縞に見えた(2026-11-22、地上 1.7 m の画面)。
//    絵を別の縮尺(縦 0.618 倍、ずらす)でもう一度読み、約 1〜2 m の大きなむらで混ぜ、明るさも ±12% 振る。
// 2) 根元: 地面から 0.4 m までを土と湿りで暗く、0.3〜1.8 m までの片側(物体の向きの決まった側。木ごとに向きが違うので、森では向きがばらける)に苔を付ける。
//    円柱の幹が、地面の上にそのまま置いた物に見えた。
// むらは物体の空間の位置だけで決める(同じ種類・種の木は同じ模様。向きは木ごとに違う)。物体の行列の位置から木ごとの種を作ると、
// 行列が目からの相対で送られる経路では、カメラが動くたびに色が変わりうる。
float3 ProceduralTreeBarkColor(float3 albedo, float2 uv, float3 objectPosition)
{
    const float seed = 11.3;
    float3 second = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv * float2(1.0, 0.618) + float2(0.5, 0.31)).rgb * _BaseColor.rgb;
    float blend = smoothstep(0.35, 0.65, ProceduralTreeValueNoise(objectPosition * float3(0.8, 0.45, 0.8) + seed));
    float3 color = lerp(albedo, second, blend);
    color *= 0.88 + 0.24 * ProceduralTreeValueNoise(objectPosition * 0.7 + 3.1 + seed);
    float height = objectPosition.y;
    float2 side = objectPosition.xz;
    float facing = dot(side, float2(0.6, 0.8)) / max(length(side), 1.0e-4);
    float mossNoise = ProceduralTreeValueNoise(objectPosition * float3(6.0, 3.0, 6.0) + seed * 1.7);
    float moss = (1.0 - smoothstep(0.3, 1.0 + 0.8 * mossNoise, height)) * smoothstep(-0.3, 0.5, facing + 0.6 * (mossNoise - 0.5));
    color = lerp(color, float3(0.045, 0.075, 0.018) * (0.8 + 0.4 * mossNoise), 0.85 * moss);
    return color * lerp(0.55, 1.0, smoothstep(0.0, 0.4, height));
}

// 樹冠の太陽と反対の側の、太陽の光の残る割合(樹冠そのものの陰の近似)。outward: 幹の軸から外への向き(長さは問わない)、up: 木の上の向き、sun: 太陽への向き。
// 外への水平の向きが太陽の水平の向きと反対なほど暗くし(最大 6 割減)、太陽が真上に近いほど弱める。
// 小枝の板を、木のどの側でも同じ明るさで照らすと、樹冠に日なたと日陰の側が無く、森が平たい書き割りに見えた(2026-11-22、地上 1.7 m の画面)。
// 遠くの木の絵(EarthTreeImpostorPass.hlsl の EarthTreeImpostorSideShade)も同じ式を使う。変えるときは両方を変える。
float ProceduralTreeCrownSideShade(float3 outward, float3 up, float3 sun)
{
    float3 sunHorizontal = sun - up * dot(sun, up);
    float3 outwardHorizontal = outward - up * dot(outward, up);
    float sunSide = length(sunHorizontal);
    if (sunSide < 1.0e-4 || dot(outwardHorizontal, outwardHorizontal) < 1.0e-8)
    {
        return 1.0;
    }
    float away = saturate(-dot(normalize(outwardHorizontal), sunHorizontal / sunSide));
    return 1.0 - 0.6 * smoothstep(0.0, 0.8, away) * saturate(sunSide * 1.5);
}

// 小枝の色のむら(約 1 m の塊ごとに、明るさ ±15% と、黄緑〜青緑の色み)。平均はほぼ元の色なので、遠くの木の絵と色の平均は揃う。
// 同じ絵の小枝が全部同じ色で並ぶと、樹冠が 1 枚の板のように見えた。
float3 ProceduralTreeSprayTint(float3 albedo, float3 objectPosition)
{
    float n = ProceduralTreeValueNoise(objectPosition * 0.9 + 5.7);
    float hue = ProceduralTreeValueNoise(objectPosition * 0.45 + 19.3);
    float3 tint = lerp(float3(0.92, 1.0, 1.08), float3(1.08, 1.0, 0.86), hue);
    return albedo * tint * (0.85 + 0.3 * n);
}

// 残す割合(1 = 全部描く、0 = 描かない)。物体の原点(根元)の、目からの距離で決める。
float ProceduralTreeVisible(float3 originOS)
{
    if (_ProceduralTreeFade.y <= _ProceduralTreeFade.x)
    {
        return 1.0;
    }
    float distance = length(OmniRadialObjectToLogicalCameraRelative(originOS));
    return smoothstep(_ProceduralTreeFade.y, _ProceduralTreeFade.x, distance);
}

// 下草(EarthForestUndergrowth)の印: UV3.w(樹冠の奥の深さ)が負。下草は区画ごとに 1 つのメッシュで、物体の原点は区画の中心(数十 m 先のこともある)。
// そこで、消す距離は株の根元(UV2.xyz)で測り、幹の揺れは使わず(根元の高さを 0 とみなす)、樹冠の陰(奥の深さ・日陰の側)は付けない。
bool ProceduralTreeIsCover(float4 windParams)
{
    return windParams.w < -0.5;
}

// 下草の株の残す割合(株の根元の、目からの距離で決める。木と同じ距離)
float ProceduralTreeVisibleAt(float3 footOS)
{
    if (_ProceduralTreeFade.y <= _ProceduralTreeFade.x)
    {
        return 1.0;
    }
    float distance = length(OmniRadialObjectToLogicalCameraRelative(footOS));
    return smoothstep(_ProceduralTreeFade.y, _ProceduralTreeFade.x, distance);
}

float ProceduralTreeVisibleFor(ProceduralTreeAttributes input)
{
#if defined(PROCEDURAL_TREE_INSTANCED)
    // まとめ描きでは物体空間が区画の局所なので、木の原点(と株の根元)を区画の局所へ移して測る
    ProceduralTreeInstance instance = ProceduralTreeLoadInstance(input.treeInstance);
    return ProceduralTreeIsCover(input.windParams) ? ProceduralTreeVisibleAt(ProceduralTreeToTile(input.windAnchor.xyz, instance)) : ProceduralTreeVisible(instance.offset);
#else
    return ProceduralTreeIsCover(input.windParams) ? ProceduralTreeVisibleAt(input.windAnchor.xyz) : ProceduralTreeVisible(float3(0, 0, 0));
#endif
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
#if defined(PROCEDURAL_TREE_INSTANCED)
    // まとめ描き: 風の向きは区画の局所で受け取り、木の向きだけ戻して木の物体空間にする。位相は CPU が木ごとに求めた値
    // (1 本ずつ描くときと同じ式。木を置いたときの Unity の世界の位置から)。
    ProceduralTreeInstance instance = ProceduralTreeLoadInstance(input.treeInstance);
    float3 windOS = normalize(ProceduralTreeRotateToTree(_TreeTileWind.xyz, instance.yaw));
    float treePhase = instance.phase;
#else
    float3 windOS = normalize(mul((float3x3)UNITY_MATRIX_I_M, windWS));
    // 木ごとの位相: 物体の原点の位置から
    float3 originWS = UNITY_MATRIX_M._m03_m13_m23;
    float treePhase = frac(dot(originWS, float3(0.1317, 0.0731, 0.1093)));
#endif
    windOS = normalize(windOS - float3(0, windOS.y, 0) + 1e-5);
    float time = _ProceduralTreeTime > 0.0 ? _ProceduralTreeTime : _Time.y;
    // 下草は幹の揺れを使わない(支点の高さを 0 にする。枝の揺れと小枝の震えはそのまま)
    float4 anchor = ProceduralTreeIsCover(input.windParams) ? float4(input.windAnchor.x, 0.0, input.windAnchor.z, input.windAnchor.w) : input.windAnchor;
    float3 positionOS = input.positionOS.xyz + ProceduralTreeWindOffset(input.positionOS.xyz, input.normalOS, anchor, input.windParams, windOS, strength, time, treePhase);
    // 消し終わった木(下草は株)は大きさ 0 にして、画素を作らない
    return ProceduralTreeVisibleFor(input) > 0.0 ? positionOS : float3(0, 0, 0);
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
    float3 normalOS = input.normalOS;
#if defined(PROCEDURAL_TREE_INSTANCED)
    // まとめ描き: 揺れた後の木の物体空間の点・向きを、区画の局所(この描画の物体空間)へ移してから Radial の関数へ渡す
    ProceduralTreeInstance instance = ProceduralTreeLoadInstance(input.treeInstance);
    float3 treePositionOS = positionOS;
    positionOS = ProceduralTreeToTile(positionOS, instance);
    normalOS = ProceduralTreeRotateToTile(normalOS, instance.yaw);
    tangentOS = ProceduralTreeRotateToTile(tangentOS, instance.yaw);
#endif
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
        output.normalWS = OmniRadialObjectToLogicalNormal(normalOS);
        output.tangentWS = float4(OmniRadialObjectToLogicalDirection(tangentOS), input.tangentOS.w);
    }
    else
    {
        output.positionCS = OmniRadialInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(normalOS);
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
    output.visible = float2(ProceduralTreeVisibleFor(input), input.windParams.w);
#if defined(PROCEDURAL_TREE_INSTANCED)
    output.treePositionOS = float4(treePositionOS * weight, weight);
    output.treeYaw = instance.yaw;
#endif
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
#if defined(PROCEDURAL_TREE_INSTANCED)
    // 色のむらと樹冠の陰は、木の物体空間の位置で決める(1 本ずつ描くときと同じ模様。上の 2 つは区画の局所の位置で、描く位置そのもの)
    objectPosition = input.treePositionOS.xyz / max(input.treePositionOS.w, 1.0e-30f);
#endif
    Light light = GetMainLight();
    // 下草: 下を向いた法線(垂れた葉を裏から見た面)は、水平な面で上の側へ折り返す。そのままでは空の光も太陽の光も受けず、
    // 株の根元に黒い板が並んで見えた(2026-11-22、ground-look-3)。本物の葉の裏も、空と地面からの光で暗い緑に見える。
    if (input.visible.y < -0.5)
    {
        float3 coverUp = normalize(OmniRadialUsesLogicalTransform() ? OmniRadialObjectToLogicalDirection(float3(0, 1, 0)) : TransformObjectToWorldDir(float3(0, 1, 0)));
        shadingNormal = normalize(shadingNormal - 2.0 * min(0.0, dot(shadingNormal, coverUp)) * coverUp);
    }
    float nl = dot(shadingNormal, light.direction);
    // 小枝の板は切り抜きを使う(_Cutoff > 0)。樹皮は切り抜かない。
    bool spray = _Cutoff > 0.0;
    if (!spray)
    {
        albedo.rgb = ProceduralTreeBarkColor(albedo.rgb, uv, objectPosition);
    }
    // 包み込む拡散(葉の塊は、光の当たらない側も少し明るい)と、裏から来る光の透け。
    // 樹皮は固い円柱なので、ほとんど回り込ませない(葉と同じ 0.35 では、幹の日陰の側まで明るく、平たい板に見えた)。
    float wrapAmount = spray ? 0.35 : 0.05;
    float wrap = saturate((nl + wrapAmount) / (1.0 + wrapAmount));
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
    // 樹冠の太陽と反対の側は、樹冠そのものの陰に入る(幹の軸から外への水平の向きで決める。幹は軸の上なので暗くしない)
    float3 outwardOS = float3(objectPosition.x, 0, objectPosition.z);
#if defined(PROCEDURAL_TREE_INSTANCED)
    outwardOS = ProceduralTreeRotateToTile(outwardOS, input.treeYaw);
#endif
    float3 outwardWS = OmniRadialUsesLogicalTransform()
        ? OmniRadialObjectToLogicalDirection(outwardOS)
        : TransformObjectToWorldDir(outwardOS);
    // (下草の物体の原点は区画の中心なので、日陰の側は付けない)
    float sideWeight = input.visible.y < -0.5 ? 0.0 : smoothstep(0.3, 1.0, length(objectPosition.xz));
    float sideShade = lerp(1.0, ProceduralTreeCrownSideShade(outwardWS, upWS, light.direction), sideWeight);
    if (spray)
    {
        albedo.rgb = ProceduralTreeSprayTint(albedo.rgb, objectPosition);
    }
    float3 color = albedo.rgb * (lightColor * (wrap + _Translucency * back) * shade.x * sideShade + ambient * shade.y);
    outputColor = half4(color, 1);
#elif defined(PROCEDURAL_TREE_PASS_DEPTH_NORMALS)
    outputColor = half4(NormalizeNormalPerPixel(shadingNormal), 0);
#else
    outputColor = input.positionCS.z;
#endif
}
#endif

#endif
