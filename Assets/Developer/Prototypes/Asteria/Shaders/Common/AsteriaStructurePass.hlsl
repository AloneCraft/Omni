// AsteriaStructure（軌道リング、軌道都市、名所などの構造物）の頂点・フラグメントの共通部。
// 使う側は Core.hlsl → RadialInject.hlsl → AsteriaDepthInvariance.hlsl → AsteriaCommon.hlsl →
// （ForwardLit だけ AsteriaPatterns.hlsl）→ このファイルの順に読みます。
// パスは ASTERIA_PASS_FORWARD / ASTERIA_PASS_DEPTH_ONLY / ASTERIA_PASS_DEPTH_NORMALS のどれかを define します。
// 深度を書く 3 つのパスは同じ precise の式で位置とクリップ座標と SV_Depth を求めます（Depth Priming の穴を防ぐ）。
// 頂点関数は 1 引数、構造体は UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます（BRG の sidecar 生成の条件）。
// UV0 は構造物の面の上の長さ（m）: x = 長さ方向（リングでは区間の中心からの弧長）、y = 幅方向（中心から）。
// UV1.x は名所の部位（AsteriaPart: 0 壁面、1 暗い金属、2 金、3 明るい床、4 垂れ幕、5 公園の緑、6 運河の水、7 地面の岩、8 地面の遺跡）。リングでは使いません。
// UV1.y は付加の値（Tag）。都市の建物の壁面では、絶対値が世代の素材の明るさ（0 は名所＝1 倍）、負なら灯りの消えた地区（窓が灯らない）。
// UV2 は都市の建物の壁（足元からの高さ m、路地の狭さ、建物の種、灯りの色温度の寄せ）と名所の照らし上げ（足元からの高さ、−1、名所の高さ、0）。
// ほかの形は 0（暗くせず、ばらつきなし）。AsteriaMeshKit が書きます。
#ifndef ASTERIA_STRUCTURE_PASS_INCLUDED
#define ASTERIA_STRUCTURE_PASS_INCLUDED

// キットの外装の反射率の上限（都市の壁の albedo 0.52〜0.55 と同じ尺度。AsteriaKitCatalogBuilder.AlbedoGain の倍率で明るくなる縁の飽和を抑える）。
static const float AsteriaKitFacadeAlbedoCap = 0.9;
// 夜の通りのトリムシートの外装（Kind 3・y = 6、頂点の Tag = −1）: 反射率を夜の汚れた金属として沈める。目標画（Blender~/street_lookdev.py の夜の外装）は 0.35 倍だが、
// そちらは金属の外装で拡散が弱い。拡散と誘電体の鏡面だけのこの Shader で 0.35 倍にすると、線光源に照らされた外装が目標画より明るい灰白になった（目視で比べて 0.15 倍）。
// 窓などの発光はキットの材質（AsteriaKitTrim、灯りの強さ w = 4）と同じ明るさにする（通りの材質の w は 1）。
static const float AsteriaStreetTrimTone = 0.15;
static const float AsteriaStreetTrimGlow = 4.0;
// 段 0 の箱（Tag = −2）の色。頂点の UV2.xy が壁の帯・屋根の帯（建物の外装の様式。AsteriaStreetSurface.TrimAverageOf）なら、その帯のシート 1 周ぶんの平均に下の倍率を掛ける
// （壁は壁の帯、通りの上向きの面は屋根の帯。段 1 の外装の壁・屋根が遠景で平均する帯と同じ）。倍率は、高さ 2,290〜150 m・通りの真上から斜めまでの 16 視点の float の画像
// （大気 off・post off・夜）で、通りの画素の平均の輝度の比（段 1 / 段 0）が 1.0 ± 0.25 に収まるよう較正した値（壁は 1.0 のまま、屋根は 1.6。屋根の倍率が 1 でないのは、
// 屋根の見える遠景で段 1 の方が明るく写るため。原因は未特定で、段 1 の追加の層〔アーチ・配管・橋〕が屋根の間の通りの画素へ足す分を含む。DevelopmentDocs/Plans/AsteriaNightStreet.md「段の明るさの跳び」）。
static const float AsteriaStreetBoxWallGain = 1.0;
static const float AsteriaStreetBoxRoofGain = 1.6;
// 様式が分からない箱（頂点の UV2.xy が負）の代わり: シート全体の平均への倍率（旧方式。1 視点で較正した値）。
static const float AsteriaStreetTrimAverageGain = 0.2;

CBUFFER_START(UnityPerMaterial)
    // x = 種類（0 トラスのリング、1 軌道都市、2 名所、3 移民船、4 輸入Actor）、y = トラスの区切りの間隔(m)（移民船では 1 ならパレットの色見本、0 なら 8 m 周期のタイル）、z = 幅(m)、w = 灯りの強さ
    // Kind4: y=ORM/Normal有り(1)/無し(0)、z=map無し粗さ、w=emission倍率。UV0は無倍率。
    float4 _AsteriaStructure;
    // rgb = 下地の反射率（リニア）、a = 未使用
    float4 _AsteriaStructureColor;
CBUFFER_END

// 移民船（Kind = 3）のテクスチャ。UnityPerMaterial の外（テクスチャは cbuffer に入れない）。
TEXTURE2D(_ShipBaseMap);      SAMPLER(sampler_ShipBaseMap);
TEXTURE2D(_ShipOrmMap);       SAMPLER(sampler_ShipOrmMap);
TEXTURE2D(_ShipEmissionMap);  SAMPLER(sampler_ShipEmissionMap);
TEXTURE2D(_ShipNormalMap);    SAMPLER(sampler_ShipNormalMap);

struct AsteriaStructureAttributes
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float2 uv         : TEXCOORD0;
    float2 part       : TEXCOORD1;
    float4 extra      : TEXCOORD2;
    float4 tangent    : TANGENT;
};

struct AsteriaStructureVaryings
{
    UNITY_VERTEX_INPUT_INSTANCE_ID
    float4 positionCS : SV_POSITION;
    float4 positionOS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float2 uv         : TEXCOORD2;
    float2 part       : TEXCOORD3;
    float4 extra      : TEXCOORD4;
    // 接線（xyz）と符号（w）。機械の細部（UV0.y の Tag が 1）の法線の揺らし方に使う。
    float4 tangentWS  : TEXCOORD5;
};

AsteriaStructureVaryings AsteriaStructureVertex(AsteriaStructureAttributes input)
{
    UNITY_SETUP_INSTANCE_ID(input);
    AsteriaStructureVaryings output = (AsteriaStructureVaryings)0;
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    float3 positionOS = input.positionOS.xyz;
    if (OmniRadialUsesLogicalTransform())
    {
        output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
#if defined(ASTERIA_PASS_DEPTH_NORMALS)
        RadialMapSample mapSample = OmniRadialObjectSample(positionOS);
        output.normalWS = OmniRadialObjectToMappedNormal(positionOS, input.normalOS, mapSample);
#else
        output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
#endif
    }
    else
    {
        output.positionCS = OmniRadialInvariantObjectClip(positionOS);
        output.normalWS = TransformObjectToWorldNormal(input.normalOS);
    }
    // 接線: 長さが 0 のメッシュ（接線を持たない頂点）は 0 のまま。法線と同じ空間へ、向きとして変換する。
    float3 tangentOS = input.tangent.xyz;
    if (dot(tangentOS, tangentOS) > 0.25)
    {
        output.tangentWS.xyz = OmniRadialUsesLogicalTransform()
            ? OmniRadialObjectToLogicalDirection(tangentOS)
            : TransformObjectToWorldDir(tangentOS);
        output.tangentWS.w = input.tangent.w;
    }
    output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
    // 深度と同じ同次重みで、面の模様と陰影も物理の透視補間へ揃える。
    float weight = output.positionOS.w;
    output.normalWS *= weight;
    output.tangentWS *= weight;
    output.uv = input.uv * weight;
    // Kind4の輸入ActorはUV1/UV2をAsteriaのTagに使いません。GPU skin入力はrootBone packetのままです。
    bool actor = _AsteriaStructure.x > 3.5 && _AsteriaStructure.x < 4.5;
    output.part = actor ? 0.0 : input.part * weight;
    output.extra = actor ? 0.0 : input.extra * weight;
    return output;
}

#if defined(ASTERIA_PASS_FORWARD)
#include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaLighting.hlsl"
#include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaCityPlan.hlsl"
#include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaMechanicalDetail.hlsl"
#include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaLineLights.hlsl"
#include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaStreetTrimBand.hlsl"
#include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaStreetDepthGate.hlsl"

uint AsteriaStructurePcg(uint v)
{
    v = v * 747796405u + 2891336453u;
    uint w = ((v >> ((v >> 28u) + 4u)) ^ v) * 277803737u;
    return (w >> 22u) ^ w;
}

// 惑星の影（円柱の影、主星の視直径 0.27°（角半径 0.00236 rad）の半影の幅）。planet は惑星の中心からの位置（m）、l は主星の向き。
// ブラックホールの光の影は、広がった光源（角半径 0.25 rad）の隠れる割合で求めます（AsteriaBlackHoleLight）。
float AsteriaPlanetShadow(float3 planet, float3 l)
{
    float s = dot(planet, l);
    if (s >= 0.0) { return 1.0; }
    float d = length(planet - s * l);
    float penumbra = max(-s * 0.00236, 1000.0);
    return smoothstep(_AsteriaPlanetRadius - penumbra, _AsteriaPlanetRadius + penumbra, d);
}
#endif

// プラズマシールド（移民船 Kind 3・y = 4）は、BRG が半透明を描けないので、画素の市松（スクリーンドア）で半分を捨てる不透明な殻にする。
// 深度・法線のパスでも同じ画素を捨てる（深度の穴を避けるため、同じ式をすべてのパスの先頭で使う）。
bool AsteriaPlasmaDiscard(float4 positionCS)
{
    // 格子に見えないよう、画素ごとの不規則な値（interleaved gradient noise）で捨てる。パターンはフレームごとに替わり（動くと目で平均されて半透明に見える）、
    // 同じフレームの全パスで同じ値になる（時刻が同じ）。残すのは 6 割。
    float2 p = floor(positionCS.xy) + 5.588238 * floor(_TimeParameters.x * 60.0);
    float noise = frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
    return noise < 0.4;
}

// 長さがほぼ 0 のベクトルの正規化は NaN になる。ここでは、法線マップの接線（補間した接線を法線に直交させたもの）が 0 になる画素で起きた:
// 接線が法線と平行な画素で normalize(0) が NaN を出し、その NaN が後処理のブルームの縮小・拡大で周りへ広がって、画面の大きな白い球に見えた（フレームごとに出る画素が替わるので点滅する）。
// 0 に近いときは fallback を返す。
float3 AsteriaSafeNormalize(float3 v, float3 fallback)
{
    float d = dot(v, v);
    return d > 1e-12 ? v * rsqrt(d) : fallback;
}

#if defined(ASTERIA_PASS_FORWARD)
// AsteriaShadingのCameraPlanetはLogical world軸のeye-centerです（惑星/LogicalWorldはidentity回転）。
// 既存Common helperはNativeでabsolute worldを足すため、Actorだけnative eyeを一度引いてから合成します。
float3 AsteriaActorPlanetPosition(float3 positionOS)
{
    if (OmniRadialUsesLogicalTransform())
        return AsteriaPlanetPosition(positionOS);
    return _AsteriaCameraPlanet.xyz + (TransformObjectToWorld(positionOS) - GetCameraPositionWS());
}
#endif

void AsteriaStructureFragment(AsteriaStructureVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
{
    bool actor = _AsteriaStructure.x > 3.5 && _AsteriaStructure.x < 4.5;
    // CameraPlanetを解決できないActorの照明/深度を成功表示しません。
    if (actor && _AsteriaCameraPlanet.w < 0.5) discard;
    if (!actor && _AsteriaStructure.x > 2.5 && _AsteriaStructure.y > 3.5 && _AsteriaStructure.y < 4.5 && AsteriaPlasmaDiscard(input.positionCS))
    {
        discard;
    }
    UNITY_SETUP_INSTANCE_ID(input);
    float inverseWeight = rcp(max(input.positionOS.w, 1.0e-30f));
    input.normalWS *= inverseWeight;
    input.tangentWS *= inverseWeight;
    input.uv *= inverseWeight;
    input.part *= inverseWeight;
    input.extra *= inverseWeight;
#if defined(ASTERIA_PASS_FORWARD)
    float3 objectPosition = input.positionOS.xyz / input.positionOS.w;
    float3 planet = actor ? AsteriaActorPlanetPosition(objectPosition) : AsteriaPlanetPosition(objectPosition);
    float2 uv = input.uv;
    float footprint = max(length(ddx(uv)), length(ddy(uv)));
    float bay = _AsteriaStructure.y;
    float halfWidth = 0.5 * _AsteriaStructure.z;
    float3 albedo = _AsteriaStructureColor.rgb;
    float lights = 0.0;
    float3 lightColor = float3(1.0, 0.8, 0.55);
    float specular = 0.0;
    float roughness = 0.5;
    // キットの地表の構造物（Kind 3、y = 1、頂点の |Tag| > 0.4）: 都市の外装（Tag = ±世代の素材の明るさ 0.55 以上）と副塔（AsteriaKitInstance.SurfaceTag）。
    // リング（AsteriaKitInstance.OrbitTag = 0.25）は含めず、軌道の照明（惑星の影）のまま。
    bool kitFacade = !actor && _AsteriaStructure.x > 2.5 && _AsteriaStructure.y > 0.5 && _AsteriaStructure.y < 1.5 && abs(input.part.y) > 0.4;
    bool street = !actor && _AsteriaStructure.x > 2.5 && _AsteriaStructure.y > 5.5 && _AsteriaStructure.y < 6.5;
    bool streetFloor = false;
    float3 l = normalize(_AsteriaSunDirection.xyz);
    float3 n = normalize(input.normalWS);
    // 機械の細部（UV0.y の Tag が 1 の部材）: 接線の向きに、鋲と目地の法線を揺らす（画像を使わない）。接線を持たないメッシュは揺らさない。
    bool mechanical = _AsteriaStructure.x < 0.5 && input.part.y > 0.5;
    float mechanicalTone = 1.0;
    float mechanicalGroove = 0.0;
    if (mechanical && dot(input.tangentWS.xyz, input.tangentWS.xyz) > 0.25)
    {
        float3 tangentDir = AsteriaSafeNormalize(input.tangentWS.xyz - n * dot(n, input.tangentWS.xyz), cross(n, float3(0.0, 1.0, 0.0)));
        float3 bitangentDir = cross(n, tangentDir) * input.tangentWS.w;
        AsteriaMechanicalSample detail = AsteriaMechanicalSurface(uv, footprint);
        n = AsteriaSafeNormalize(n - detail.slope.x * tangentDir - detail.slope.y * bitangentDir, n);
        mechanicalTone = detail.tone;
        mechanicalGroove = detail.groove;
    }
    // 移民船のタイル（y = 0、UV 1 = 8 m）とキットのトリムシート（y = 1）: 法線マップ（接空間、OpenGL の +Y）。接線を持たない頂点（長さ 0）は揺らさない。
    // 移民船の Palette（y = 1）は法線マップを持たず、既定の bump（平ら）なので変わらない。深度・法線のパス（DepthNormals）は頂点の法線のまま。
    // 夜の通りのトリムシートの外装（street、Tag = −1）も同じトリムシートの法線マップを使う（UV はシート上）。
    if (((actor && _AsteriaStructure.y > 0.5) || (!actor && _AsteriaStructure.x > 2.5 && _AsteriaStructure.y < 1.5) || (street && input.part.y < -0.5 && input.part.y > -1.5)) && dot(input.tangentWS.xyz, input.tangentWS.xyz) > 0.25)
    {
        float2 normalUv = (actor || _AsteriaStructure.y > 0.5) ? uv : uv * 0.125;
        float3 tangentNormal = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_ShipNormalMap, sampler_ShipNormalMap, normalUv, ddx(normalUv), ddy(normalUv)));
        float3 tangentDir = AsteriaSafeNormalize(input.tangentWS.xyz - n * dot(n, input.tangentWS.xyz), cross(n, float3(0.0, 1.0, 0.0)));
        float3 bitangentDir = cross(n, tangentDir) * input.tangentWS.w;
        n = AsteriaSafeNormalize(tangentNormal.x * tangentDir + tangentNormal.y * bitangentDir + tangentNormal.z * n, n);
    }
    float facing = saturate(dot(n, l));
    float4 extra = input.extra;
    // 地面近くの暗さ（1 で暗くしない）、鏡のように映す面の割合（mirror）と正面の反射率（mirrorF0）と映った光の色（ガラス・金・水）、名所の照らし上げ
    float occlusion = 1.0;
    float mirror = 0.0;
    float mirrorF0 = 0.0;
    float3 reflectTint = 1.0;
    float metal = 0.0;
    float flood = 0.0;
    float exhaustPlume = 0.0;
    float3 groundLights = 0.0;
    if (actor)
    {
        // Kind4: UV0の輸入PBR入力。y=1はORM/Normal有り、y=0は既存Mechのscalar fallback。
        // UV1/UV2、建物のawake、世代のalbedo補正、噴射炎へは接続しません。
        float4 actorBase = SAMPLE_TEXTURE2D_GRAD(_ShipBaseMap, sampler_ShipBaseMap, uv, ddx(uv), ddy(uv));
        float3 actorOrm = float3(1.0, _AsteriaStructure.z, 0.0);
        if (_AsteriaStructure.y > 0.5)
            actorOrm = SAMPLE_TEXTURE2D_GRAD(_ShipOrmMap, sampler_ShipOrmMap, uv, ddx(uv), ddy(uv)).rgb;
        metal = saturate(actorOrm.b);
        albedo = actorBase.rgb * _AsteriaStructureColor.rgb * lerp(1.0, 0.35, metal);
        occlusion = saturate(actorOrm.r);
        roughness = max(saturate(actorOrm.g), 0.08);
        specular = lerp(0.25, 1.0, metal);
        lightColor = SAMPLE_TEXTURE2D_GRAD(_ShipEmissionMap, sampler_ShipEmissionMap, uv, ddx(uv), ddy(uv)).rgb;
        lights = 1.0;
    }
    else if (_AsteriaStructure.x < 0.5 && mechanical)
    {
        // 機械の部材（Tag 1）: 鋼の色むら（パネルごと）と目地の陰。基材の弦材の塗りは使わない（部材の位置が本物の弦材になるため）。
        albedo = _AsteriaStructureColor.rgb * mechanicalTone * (1.0 - 0.45 * mechanicalGroove);
        specular = 0.45;
        roughness = 0.42;
        facing = 0.4 + 0.6 * abs(dot(n, l));
    }
    else if (_AsteriaStructure.x < 0.5)
    {
        // トラス: 6 本の弦材（明るい）の間は抜けていて暗く見え、区切りの節は太い。
        float chords = AsteriaLineCoverage(uv.y + halfWidth, _AsteriaStructure.z / 5.0, 300.0, footprint);
        float joints = AsteriaLineCoverage(uv.x, bay, 250.0, footprint);
        float frame = 1.0 - (1.0 - chords) * (1.0 - joints);
        albedo *= lerp(0.6, 1.1, frame);
        // 標識灯: 区切りの節の両端（幅 80 m の点）。遠くでは平均の明るさになる。
        float along = AsteriaLineCoverage(uv.x, bay, 80.0, footprint);
        float edge = AsteriaSingleLine(abs(uv.y) - (halfWidth - 150.0), 80.0, footprint);
        lights = along * edge * 40.0;
        // トラスは向きのいろいろな部材の格子なので、面の向きによらず部材の側面が光を返します（両面、0.4 + 0.6 |n·l| の近似）。
        // 平面の Lambert だと、主星が輪の面の近くにあるとき（赤道のリングではいつも）真っ黒になります。
        facing = 0.4 + 0.6 * abs(dot(n, l));
    }
    else if (_AsteriaStructure.x < 1.5)
    {
        // 軌道都市: 床の区画（1 km）の格子と、窓の灯りの帯。
        float decks = AsteriaLineCoverage(uv.y, 1000.0, 120.0, footprint);
        float blocks = AsteriaLineCoverage(uv.x, 1000.0, 120.0, footprint);
        albedo *= lerp(1.0, 0.6, 1.0 - (1.0 - decks) * (1.0 - blocks));
        lights = 0.35 + 0.65 * AsteriaLineCoverage(uv.y, 400.0, 120.0, footprint);
    }
    else if (street)
    {
        // 夜の地上の通り（Kind 3・y = 6。DevelopmentDocs/Plans/AsteriaNightStreet.md）。_AsteriaStructure.z = 粗さ、w = 発光の強さ。レーザー（y = 5、下の y > 4.5 の分岐）に取られないよう、この分岐は先に置く。
        // 頂点（AsteriaStreetSurface）: Tag（UV1.y）= 1 は発光の線（色は UV2 の rgb）、−1 はキットのトリムシートの外装（UV0 がシート上）、−2 はシートの平均（段 0 の箱）、0 は面
        // （UV2.a ≥ 1 なら塗り: UV2.rgb = 反射率、UV2.a − 1 = 粗さ。UV2.a = 0 なら材質の色と粗さ）。物体の局所座標は通りの局所座標（床の上面が y = 0）。
        // 面の照明は下の isSurface（地表の構造物と同じ）と、線光源（AsteriaLineLights）。
        roughness = _AsteriaStructure.z;
        specular = 0.0;
        // 床（法線が通りの上向きで、床の上面の高さにある塗りでない面）: 粗さのむら（水たまり。street:wet:on）を使えるようにする。
        // 床の鏡面を画面空間の反射（AsteriaStreetSsr）が受け持つときは、下で線光源の鏡面を足さない（SSR は床の材質の画素の印で床を決めるので、床の上に置いた設備の上面・屋根は床にしない）。
        streetFloor = dot(n, _AsteriaStreetCol1.xyz) > 0.95 && objectPosition.y < 0.005 && abs(input.part.y) < 0.5 && extra.a < 0.5;
        if (streetFloor)
        {
            roughness = AsteriaStreetFloorRoughness(objectPosition.xz, roughness);
        }
        if (input.part.y > 0.5)
        {
            albedo = 0.0;
            lightColor = extra.rgb;
            lights = 1.0;
        }
        else if (input.part.y < -0.5)
        {
            // トリムシートの外装（都市の外装と同じテクスチャ。材質 AsteriaStreetWall に AsteriaKitTrim と同じテクスチャを入れる）。
            // Tag = −2 は段 0 の建物の箱: シート全体の平均（最も粗い mip）の色と発光（遠景で外装の平均の明るさに揃え、段 1 へ替わるときの明るさの跳びを抑える）。
            float4 trimBase, trimOrm;
            float3 trimEmission;
            if (input.part.y < -1.5)
            {
                // 壁は extra.x、屋根（通りの上向きの面）は extra.y の帯の、シート 1 周ぶんの平均（AsteriaTrimBandAverage。mip の段は画像の実寸から求める）。
                // 帯が負（様式が分からない）ならシート全体の平均。
                bool roofFace = dot(n, _AsteriaStreetCol1.xyz) > 0.5;
                float band = roofFace ? extra.y : extra.x;
                float boxGain = AsteriaStreetTrimAverageGain;
                if (band > -0.5)
                {
                    trimBase = AsteriaTrimBandAverage(TEXTURE2D_ARGS(_ShipBaseMap, sampler_ShipBaseMap), band, AsteriaKitFacadeAlbedoCap);
                    trimOrm = AsteriaTrimBandAverage(TEXTURE2D_ARGS(_ShipOrmMap, sampler_ShipOrmMap), band, AsteriaTrimBandNoCap);
                    trimEmission = AsteriaTrimBandAverage(TEXTURE2D_ARGS(_ShipEmissionMap, sampler_ShipEmissionMap), band, AsteriaTrimBandNoCap).rgb;
                    boxGain = roofFace ? AsteriaStreetBoxRoofGain : AsteriaStreetBoxWallGain;
                }
                else
                {
                    trimBase = SAMPLE_TEXTURE2D_LOD(_ShipBaseMap, sampler_ShipBaseMap, float2(0.5, 0.5), 16.0);
                    trimOrm = SAMPLE_TEXTURE2D_LOD(_ShipOrmMap, sampler_ShipOrmMap, float2(0.5, 0.5), 16.0);
                    trimEmission = SAMPLE_TEXTURE2D_LOD(_ShipEmissionMap, sampler_ShipEmissionMap, float2(0.5, 0.5), 16.0).rgb;
                }
                trimBase.rgb *= boxGain;
                trimEmission *= boxGain;
            }
            else
            {
                trimBase = SAMPLE_TEXTURE2D_GRAD(_ShipBaseMap, sampler_ShipBaseMap, uv, ddx(uv), ddy(uv));
                trimOrm = SAMPLE_TEXTURE2D_GRAD(_ShipOrmMap, sampler_ShipOrmMap, uv, ddx(uv), ddy(uv));
                trimEmission = SAMPLE_TEXTURE2D_GRAD(_ShipEmissionMap, sampler_ShipEmissionMap, uv, ddx(uv), ddy(uv)).rgb;
            }
            albedo = min(trimBase.rgb, AsteriaKitFacadeAlbedoCap) * AsteriaStreetTrimTone * lerp(1.0, 0.35, trimOrm.b);
            occlusion = lerp(1.0, trimOrm.r, 0.9);
            roughness = max(trimOrm.g, 0.08);
            lightColor = trimEmission * AsteriaStreetTrimGlow;
            lights = max(trimEmission.r, max(trimEmission.g, trimEmission.b)) > 0.001 ? 1.0 : 0.0;
        }
        else if (extra.a > 0.5)
        {
            albedo = extra.rgb;
            roughness = saturate(extra.a - 1.0);
        }
    }
    else if (_AsteriaStructure.x > 2.5 && _AsteriaStructure.y > 4.5)
    {
        // 移民船の前方レーザー（船の前 70 m の細い箱。発光だけ）: 船の局所の Z（103.6〜173.6 m）に沿って、先ほど暗く、根元から先へ流れる明るい帯が走る（Play 中だけ動く）。
        float z = input.positionOS.z / input.positionOS.w;
        float along = saturate((z - 103.6) / 70.0);
        float flow = 0.65 + 0.35 * sin((z - 103.6) * 0.45 - _TimeParameters.x * 14.0);
        // 発射の周期（12 秒）: 溜め（0〜3 秒。暗い青から、ちらつきながら強くなる）→ 発射の閃光（3〜4 秒）→ 持続（4〜9.6 秒）→ 減衰（9.6〜12 秒）。
        // 不透明な殻なので完全には消さない（消すと黒い棒に見える）。下限は薄い青の光の線。
        float cycle = frac(_TimeParameters.x / 12.0);
        float flicker = 0.75 + 0.25 * sin(_TimeParameters.x * 47.0 + z * 0.3);
        float power;
        if (cycle < 0.25) { power = lerp(0.12, 0.6, (cycle / 0.25) * (cycle / 0.25)) * flicker; }
        else if (cycle < 0.3333) { power = 1.6; }
        else if (cycle < 0.8) { power = 1.0; }
        else { power = lerp(1.0, 0.12, (cycle - 0.8) / 0.2); }
        albedo = 0.0;
        specular = 0.0;
        lightColor = lerp(float3(0.85, 0.95, 1.0), float3(0.35, 0.65, 1.0), along);
        lights = flow * power * lerp(1.6, 0.7, along);
        exhaustPlume = 1.0;
    }
    else if (_AsteriaStructure.x > 2.5 && _AsteriaStructure.y > 3.5)
    {
        // 移民船のプラズマシールド（半透明のガラスの近似。市松で半分を捨てた残りに、発光だけを出す）: 縁（視線に斜めの面）ほど明るい青白、正面は深い紫。拡散・反射は無し。
        float3 viewDirection = OmniRadialUsesLogicalTransform()
            ? OmniRadialReconstructLogicalViewDirection(input.positionOS)
            : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(objectPosition));
        float rim = pow(1.0 - saturate(abs(dot(n, viewDirection))), 2.0);
        albedo = 0.0;
        specular = 0.0;
        // 脈動: 皿の面（船の局所の位置）を流れる波と、全体のゆっくりした明滅（Play 中だけ動く）
        float t = _TimeParameters.x;
        float wave = sin(t * 2.4 + dot(input.positionOS.xyz / input.positionOS.w, float3(0.35, 0.35, 0.18)));
        lightColor = lerp(float3(0.28, 0.10, 0.75), float3(0.55, 0.85, 1.0), saturate(rim + 0.18 * wave));
        lights = 1.0 + 0.3 * wave + 0.15 * sin(t * 0.9);
        exhaustPlume = 1.0;
    }
    else if (_AsteriaStructure.x > 2.5 && _AsteriaStructure.y > 2.5)
    {
        // スウォームの集光板（y = 3）。UV0 は板の XZ の位置（m）、UV1.x は部位（9 = 上面、10 = 下面と側面）、UV1.y は割れた板なら 1。
        // 上面は暗い青紫の光電素子で、セル（2 km）の目地と、10 セルごとの太い骨組み。下面と側面は灰色の裏打ち。割れた板は傷んで暗い。
        int collectorPart = (int)round(input.part.x);
        float damage = saturate(input.part.y);
        // 主星の向きは板の位置ごとに違う（惑星から見た向き l とは違う）。上面は主星を向くので全面が照らされ、下面と側面は裏で暗い。
        facing = collectorPart == 9 ? 1.0 : 0.12;
        if (collectorPart == 9)
        {
            float cells = 1.0 - (1.0 - AsteriaLineCoverage(uv.x, 2000.0, 60.0, footprint)) * (1.0 - AsteriaLineCoverage(uv.y, 2000.0, 60.0, footprint));
            float frame = 1.0 - (1.0 - AsteriaLineCoverage(uv.x, 20000.0, 400.0, footprint)) * (1.0 - AsteriaLineCoverage(uv.y, 20000.0, 400.0, footprint));
            float3 panel = float3(0.05, 0.07, 0.16);
            float3 grid = float3(0.30, 0.31, 0.36);
            // 主星から 0.3 AU の集光板は、惑星（1.48 AU）の 24 倍の光を受ける。惑星の光の単位に合わせて、反射率を 5 倍にして近似する。
            albedo = lerp(lerp(panel, grid, cells * 0.7), grid * 1.2, frame) * lerp(1.0, 0.55, damage) * 5.0;
            specular = 0.5;
            roughness = 0.25;
        }
        else if (collectorPart == 16)
        {
            // 送電ビーム（細い光の線。発光だけ。見えるよう、遠いほど太く作ってある）。昼でも弱めない。
            albedo = 0.0;
            specular = 0.0;
            lightColor = float3(0.55, 0.82, 1.0) * 2.0;
            lights = 1.0;
            exhaustPlume = 1.0;
        }
        else
        {
            albedo = float3(0.22, 0.22, 0.24) * lerp(1.0, 0.6, damage) * 5.0;
            roughness = 0.6;
        }
    }
    else if (_AsteriaStructure.x > 2.5)
    {
        // 移民船（軌道上。ユーザーのモデルの PBR テクスチャ）。タイルは UV 1 = 8 m、パレットは UV が色見本の座標。
        float2 shipUv = _AsteriaStructure.y > 0.5 ? uv : uv * 0.125;
        float4 baseColor = SAMPLE_TEXTURE2D_GRAD(_ShipBaseMap, sampler_ShipBaseMap, shipUv, ddx(shipUv), ddy(shipUv));
        float4 orm = SAMPLE_TEXTURE2D_GRAD(_ShipOrmMap, sampler_ShipOrmMap, shipUv, ddx(shipUv), ddy(shipUv));
        float3 emission = SAMPLE_TEXTURE2D_GRAD(_ShipEmissionMap, sampler_ShipEmissionMap, shipUv, ddx(shipUv), ddy(shipUv)).rgb;
        metal = orm.b;
        // 金属は拡散が弱く、反射が強い（環境の映り込みは軌道では星空しかないので、直射の照り返しだけで近似する）
        albedo = baseColor.rgb * _AsteriaStructureColor.rgb * lerp(1.0, 0.35, metal);
        occlusion = lerp(1.0, orm.r, 0.9);
        roughness = max(orm.g, 0.08);
        specular = lerp(0.25, 1.0, metal);
        lightColor = emission;
        lights = max(emission.r, max(emission.g, emission.b)) > 0.001 ? 1.0 : 0.0;
        // キットの外装（y = 1。UV はトリムシート上）: 灯りの消えた地区（頂点の Tag < 0）の窓の灯りは、基本の壁と同じ「起きている人の割合」（AsteriaAwakeActivity）に比例させる。
        // 移民船の Tag は 0 なので影響しない。
        if (_AsteriaStructure.y > 0.5 && _AsteriaStructure.y < 1.5 && input.part.y < 0.0)
        {
            float awake = AsteriaAwakeActivity(0.0);
            lightColor *= awake;
            lights *= awake;
        }
        // キットの地表の構造物（外装と副塔）は都市の壁と同じ明るさに揃える: 世代の素材の明るさ（|Tag| / 0.7）を掛け、反射率の上限を設ける（トリムシートの縁などは基本の壁より明るくしない）。
        // 照明は下の isSurface（地表の構造物と同じ）で求める。
        if (kitFacade)
        {
            albedo = min(albedo, AsteriaKitFacadeAlbedoCap) * (abs(input.part.y) / 0.7);
        }
        // 噴射炎（y = 2）: 発光のグラデーション（V 方向。RGBA の A が強さ）だけを出す。拡散・反射は無し。昼側でも弱めない。
        if (_AsteriaStructure.y > 1.5)
        {
            float plumeV = saturate(uv.y);
            float4 plume = SAMPLE_TEXTURE2D_GRAD(_ShipEmissionMap, sampler_ShipEmissionMap, float2(0.5, plumeV), 0.0, 0.0);
            // 噴射の動き（Play 中だけ）: 根元から先へ流れる脈動、根元寄りの衝撃ダイヤ（明暗の節）、根元の白い芯。どれも上限が 1.4 倍ほどで、飽和（ブルームの白い球）にはならない。
            float plumePulse = 0.82 + 0.18 * sin(plumeV * 46.0 - _TimeParameters.x * 31.0 + uv.x * 3.0);
            float plumeDiamonds = 1.0 + 0.4 * pow(saturate(0.5 + 0.5 * sin(plumeV * 34.0 + 1.3)), 4.0) * (1.0 - plumeV);
            float3 plumeCore = float3(0.82, 0.92, 1.0) * exp(-plumeV * 7.0) * 0.6;
            albedo = 0.0;
            specular = 0.0;
            lightColor = plume.rgb * plume.a * plumePulse * plumeDiamonds + plumeCore * plume.a;
            lights = 1.0;
            exhaustPlume = 1.0;
        }
    }
    else
    {
        // 名所: 部位ごとの材質。壁面は階（24 m）と縦の方立（12 m）の目地と、夜の窓の灯り（2 割ほどが灯る。遠くでは平均）。
        int part = (int)round(input.part.x);
        if (part == 0 && input.part.y != 0.0)
        {
            // 都市の建物: Tag の絶対値が世代の素材の明るさ、負なら灯りの消えた地区。窓の区画（柱間 6 m × 階 4.5 m、腰壁 1.5 m）。
            // 点く窓の割合は建物ごと（0.4〜1.6 倍）・階ごと（15% の階は消え、残りは 1/0.85 倍）に変え、窓ごとに色温度（地区の寄せ ± 0.15）と
            // 明るさ（0.5〜1.5 倍）を揺らします。どれも平均は変えないので、遠くの平均（AsteriaCityWindowAverage、遠景のラスタと同じ）と一致します。
            float tone = abs(input.part.y) / 0.7;
            float lit = input.part.y < 0.0 ? AsteriaAwakeActivity(0.0) : 1.0;
            float2 cellSize = AsteriaCityWindowCell;
            float floors = AsteriaLineCoverage(uv.y, cellSize.y, AsteriaCityWindowSpandrel, footprint);
            float mullions = AsteriaLineCoverage(uv.x, cellSize.x, 1.0, footprint);
            float glass = (1.0 - floors) * (1.0 - mullions);
            albedo = float3(0.52, 0.53, 0.55) * tone * lerp(1.0, 0.55, 1.0 - glass);
            uint seed = (uint)(extra.z * 16777216.0);
            int2 cell = (int2)floor(uv / cellSize);
            float building = 0.4 + 1.2 * extra.z;
            uint floorHash = AsteriaStructurePcg((uint)cell.y ^ AsteriaStructurePcg(seed ^ 0xF100u));
            float floorFactor = (float)(floorHash >> 8) * (1.0 / 16777216.0) < 0.15 ? 0.0 : 1.0 / 0.85;
            uint h = AsteriaStructurePcg((uint)cell.x ^ AsteriaStructurePcg((uint)cell.y ^ seed));
            float on = (float)(h >> 8) * (1.0 / 16777216.0) < AsteriaCityWindowLit * building * floorFactor ? 1.0 : 0.0;
            float warmthJitter = (float)(AsteriaStructurePcg(h) >> 8) * (1.0 / 16777216.0) - 0.5;
            float brightness = 0.5 + (float)(AsteriaStructurePcg(h ^ 0xB7u) >> 8) * (1.0 / 16777216.0);
            float resolved = AsteriaResolved(min(cellSize.x, cellSize.y), footprint);
            lightColor = lerp(AsteriaWindowColor(extra.w), AsteriaWindowColor(extra.w + 0.3 * warmthJitter), resolved);
            lights = lerp(AsteriaCityWindowLit, on * brightness, resolved) * (1.0 - floors) * AsteriaCityWindowGain * _AsteriaLandmarkGlow.y * lit;
            specular = 0.15;
            roughness = 0.4;
            // 地面近くの暗さ: 壁の下ほど（足元から約 14 m で弱まる）、路地が狭いほど暗い（UV2.y、街路に面して約 0.6、細い隙間で 1）
            occlusion = 1.0 - 0.65 * saturate(extra.y) * exp(-max(extra.x, 0.0) / 14.0);
            // ガラス（窓の帯の面積）は空を映す（斜めから見るほど強い。Schlick、F0 = 0.04）
            mirror = glass;
            mirrorF0 = 0.04;
        }
        else if (part == 0)
        {
            // 名所（スパイア・名所の塔）と峡谷・レイヤードシティの壁面: 階（24 m）と縦の方立（12 m）の目地と、夜の窓の灯り（2 割ほどが灯る。遠くでは平均）
            float floors = AsteriaLineCoverage(uv.y, 24.0, 2.0, footprint);
            float mullions = AsteriaLineCoverage(uv.x, 12.0, 1.0, footprint);
            float glass = (1.0 - floors) * (1.0 - mullions);
            albedo = float3(0.52, 0.53, 0.55) * lerp(1.0, 0.55, 1.0 - glass);
            int2 cell = (int2)floor(uv / float2(12.0, 24.0));
            uint h = AsteriaStructurePcg((uint)cell.x ^ AsteriaStructurePcg((uint)cell.y ^ 0x5157u));
            float on = (float)(h >> 8) * (1.0 / 16777216.0) < 0.22 ? 1.0 : 0.0;
            float resolved = AsteriaResolved(12.0, footprint);
            lights = lerp(0.22, on, resolved) * (1.0 - floors) * 1.2 * _AsteriaLandmarkGlow.y;
            specular = 0.15;
            roughness = 0.4;
            mirror = glass;
            mirrorF0 = 0.04;
        }
        else if (part == 1)
        {
            albedo = float3(0.09, 0.09, 0.10);
            specular = 0.2;
            roughness = 0.35;
        }
        else if (part == 2)
        {
            albedo = float3(0.80, 0.62, 0.30);
            specular = 0.7;
            roughness = 0.25;
            lights = 0.8 * _AsteriaLandmarkGlow.x;
            lightColor = float3(1.0, 0.78, 0.45);
            // 金は金色に空を映す（粗い金属なので映り込みは鈍く、半分）
            mirror = 0.5;
            mirrorF0 = 1.0;
            reflectTint = float3(1.0, 0.78, 0.45);
            metal = 1.0;
        }
        else if (part == 3)
        {
            float seams = 1.0 - (1.0 - AsteriaLineCoverage(uv.x, 50.0, 0.5, footprint)) * (1.0 - AsteriaLineCoverage(uv.y, 50.0, 0.5, footprint));
            albedo = float3(0.62, 0.62, 0.60) * (1.0 - 0.35 * seams);
        }
        else if (part == 5)
        {
            // 公園（保守アンドロイドが維持する人工の生態系。彩度を抑えた銀緑。植え込みの列が 20 m ごと）
            float rows = AsteriaLineCoverage(uv.x, 20.0, 4.0, footprint);
            albedo = float3(0.20, 0.27, 0.23) * lerp(1.0, 0.75, rows);
            roughness = 0.8;
        }
        else if (part == 6)
        {
            // 運河（深い青の水面。空を映す。Schlick、F0 = 0.02）
            albedo = float3(0.025, 0.05, 0.09);
            specular = 0.9;
            roughness = 0.08;
            mirror = 1.0;
            mirrorF0 = 0.02;
        }
        else if (part == 7)
        {
            // 地面の岩: Tag が石の色調（暗い玄武岩 .. 明るい砂岩）。粗く、照り返しなし。
            float tone = saturate(input.part.y);
            albedo = lerp(float3(0.20, 0.19, 0.19), float3(0.46, 0.41, 0.35), tone);
            roughness = 0.95;
        }
        else if (part == 8)
        {
            // 地面の遺跡: 砂色の石材（0.6 m の石積みの目地）。Tag が風化の度合い（高いほど暗く荒れる）。
            float seams = 1.0 - (1.0 - AsteriaLineCoverage(uv.x, 0.6, 0.03, footprint)) * (1.0 - AsteriaLineCoverage(uv.y, 0.45, 0.03, footprint));
            float weathering = saturate(input.part.y);
            albedo = lerp(float3(0.60, 0.55, 0.47), float3(0.34, 0.30, 0.26), weathering) * (1.0 - 0.35 * seams);
            roughness = 0.9;
        }
        else if (part == 11)
        {
            // 着陸艇の船体: 白いセラミックのパネル（1.5 m × 1 m の目地）
            float seams = 1.0 - (1.0 - AsteriaLineCoverage(uv.x, 1.5, 0.03, footprint)) * (1.0 - AsteriaLineCoverage(uv.y, 1.0, 0.03, footprint));
            albedo = float3(0.74, 0.74, 0.72) * (1.0 - 0.3 * seams);
            specular = 0.25;
            roughness = 0.45;
        }
        else if (part == 12)
        {
            // 着陸艇の窓（暗いガラス。空を映す）
            albedo = float3(0.015, 0.02, 0.03);
            specular = 0.9;
            roughness = 0.06;
            mirror = 1.0;
            mirrorF0 = 0.05;
        }
        else if (part == 13)
        {
            // 着陸艇の脚・ノズル・姿勢制御の装置（暗い金属）
            albedo = float3(0.07, 0.07, 0.075);
            specular = 0.3;
            roughness = 0.4;
        }
        else if (part == 14)
        {
            // 着陸艇の機首の耐熱材（暗いセラミック。大気突入で赤く光る: _AsteriaLanderGlow.x。昼の明るさに埋もれないよう、昼でも弱めない）
            albedo = float3(0.05, 0.05, 0.055);
            roughness = 0.8;
            lightColor = float3(1.0, 0.32, 0.07);
            lights = _AsteriaLanderGlow.x * 6.0;
            exhaustPlume = 1.0;
        }
        else if (part == 15)
        {
            // 着陸艇の噴射（発光だけ。根元ほど明るく、先で消える。強さは尾の噴射が _AsteriaLanderGlow.y、下向きの逆噴射が .z）
            albedo = 0.0;
            specular = 0.0;
            lightColor = float3(0.55, 0.75, 1.0) * exp(-max(uv.y, 0.0) / 2.5);
            lights = max(_AsteriaLanderGlow.y, _AsteriaLanderGlow.z) * 8.0;
            exhaustPlume = 1.0;
        }
        else
        {
            albedo = float3(0.05, 0.09, 0.20);
        }
        // 都市の地面のメッシュ（公園・広場・回廊・運河。UV2.y = −2 の印）は、遠景のラスタと同じ線の灯り（駅前広場・運河の岸・回廊の縁）で光る
        if (extra.y < -1.5)
        {
            float3 d = normalize(planet);
            float2 p, planUv;
            float weight;
            if (AsteriaCityPlanCoordinates(float3(d.y, d.x, d.z), p, planUv, weight))
            {
                groundLights = AsteriaCityGroundLights(SAMPLE_TEXTURE2D_GRAD(_AsteriaCityLights, sampler_AsteriaCityLights, planUv, ddx(planUv), ddy(planUv))) * weight;
            }
        }
        // 名所の照らし上げ（UV2.y = −1 の印。足元が明るく、名所の高さの 1/3 ほどで弱まり、縦の光の筋が 30 m ごと）。夜の主役にします。
        if (extra.y < 0.0 && extra.y > -1.5)
        {
            float rise = saturate(extra.x / max(extra.z, 1.0));
            flood = (0.12 + 0.88 * exp(-rise / 0.33)) * (0.55 + 0.45 * AsteriaLineCoverage(uv.x, 30.0, 10.0, footprint));
        }
    }
    // 地表の構造物（名所・都市・峡谷）は地表と同じ照明（AsteriaLighting.hlsl: 大気を通った主星とブラックホールの直射、空の光、地面の照り返し）。
    // 軌道のリングと都市は、惑星の影（主星の視直径の半影、ブラックホールは広がった光源の隠れる割合）と星明かりの環境光だけ。
    // 惑星の影の中のリングは、ブラックホールに赤橙に照らされる（反対側の季節の夜。境目は白と赤橙の色の境目になる）。
    float3 sun;
    float3 ambient;
    float lightsOn;
    AsteriaBlackHoleLighting bh = AsteriaBlackHoleLight(planet);
    float3 blackHole;
    bool isSurface = (_AsteriaStructure.x > 1.5 && _AsteriaStructure.x < 2.5) || kitFacade || street || actor;
    if (isSurface)
    {
        float3 up = normalize(planet);
        sun = AsteriaSunIrradiance(planet, l);
        ambient = AsteriaAmbientIrradiance(n, up, l, planet, sun, 1.0, bh);
        lightsOn = AsteriaLightsOn(up, l);
        blackHole = AsteriaBlackHoleDiffuse(n, bh);
    }
    else
    {
        float shadow = AsteriaPlanetShadow(planet, l);
        sun = _AsteriaSunColor.rgb * _AsteriaSunDirection.w * shadow;
        ambient = _AsteriaParams.zzz;
        lightsOn = 1.0 - shadow;
        // トラスは主星と同じく両面の部材の近似（0.4 + 0.6 |n·l|）、軌道都市は広がった光源の Lambert
        blackHole = _AsteriaStructure.x < 0.5 ? bh.irradiance * (0.4 + 0.6 * abs(dot(n, bh.direction))) : AsteriaBlackHoleDiffuse(n, bh);
    }
    // 地面近くの暗さは、空の光と照り返しには全部、直射には 6 割だけ掛けます（路地の奥は日が当たりにくい。影は作らない近似）
    float3 color = albedo * (sun * facing + blackHole) * lerp(1.0, occlusion, 0.6) + albedo * ambient * occlusion;
    float3 viewWS = OmniRadialUsesLogicalTransform()
        ? OmniRadialReconstructLogicalViewDirection(input.positionOS)
        : GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(objectPosition));
    // Radial の変換が無い経路では光源（天体座標のカメラ相対）と画素の位置の基準が合わないので、光を足さない（Fail Closed）。
    if ((actor || (street && input.part.y < 0.5)) && OmniRadialUsesAnyTransform())
    {
        // 線光源の拡散と鏡面（誘電体。F0 = 0.04 に Schlick）。光源が無ければ何も足さない（もっともらしい光を推測で足さない）。
        float3 relativePosition = OmniRadialObjectToLogicalCameraRelative(objectPosition);
        // 深度の門（AsteriaStreetDepthGate.hlsl）: 前段の深度より厳密に奥の fragment（ZTest Equal で必ず捨てられる）は線光源のループを回さない。
        // 深度は SV_Depth と同じ precise の式。見える fragment の値は変わらない。
        AsteriaLineLightResult lineLight = (AsteriaLineLightResult)0;
        if (!AsteriaStreetGateSkipsLineLights(input.positionCS, OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z)))
        {
            lineLight = AsteriaLineLights(relativePosition, n, viewWS, roughness);
        }
        float fresnel = 0.04 + 0.96 * pow(1.0 - saturate(dot(n, viewWS)), 5.0);
        // 人工の灯りは、発光と同じく目の順応の補償（AsteriaLightsExposure）を掛ける（夜に露出が上がっても、灯りが飽和しない）。
        float3 lineDiffuse = albedo * lineLight.diffuse;
        // 画面空間の反射が床の鏡面を受け持つとき（_AsteriaStreetSsr.x）は、AsteriaStreetSsr のパスが同じ式（と、反射の当たりの色）で足す。
        float3 lineSpecular = (streetFloor && _AsteriaStreetSsr.x > 0.5) ? 0.0 : lineLight.specular * fresnel;
        // 診断（street:debug:N）: 1 = 拡散だけ、2 = 鏡面だけ、3 = 面の色を出さない（発光の帯だけ）。0 = 通常。
        float debugMode = _AsteriaLineLightsParams.y;
        if (debugMode > 0.5)
        {
            color = debugMode < 1.5 ? 0.0 : color * 0.0;
            lineDiffuse = debugMode < 1.5 ? lineDiffuse : 0.0;
            lineSpecular = (debugMode > 1.5 && debugMode < 2.5) ? lineSpecular : 0.0;
        }
        color += (lineDiffuse + lineSpecular) * AsteriaLightsExposure();
    }
    if (specular > 0.0)
    {
        float3 h = AsteriaSafeNormalize(l + viewWS, n);
        float power = 2.0 / max(roughness * roughness, 1e-3);
        color += sun * specular * pow(saturate(dot(n, h)), power) * (power + 2.0) / 8.0 * saturate(dot(n, l));
        color += AsteriaBlackHoleSpecular(n, viewWS, bh, roughness) * specular;
    }
    // 空の映り込み（環境の近似。地表の構造物だけ）: 反射の向きの空（カメラが大気の中なら SkyView LUT、外なら天空照度の平均）。Schlick の Fresnel。
    if (mirror > 0.0 && isSurface)
    {
        float3 up = normalize(planet);
        float fresnel = mirrorF0 + (1.0 - mirrorF0) * pow(1.0 - saturate(dot(n, viewWS)), 5.0);
        // 金は金属なので向きによらず正面の反射率、ガラスと水は Fresnel。どれも鏡のように映す面の割合を掛けます
        float weight = mirror * lerp(fresnel, mirrorF0, metal);
        color += reflectTint * weight * AsteriaSkyReflection(reflect(-viewWS, n), up, l, planet, bh) * occlusion;
    }
    // 灯りは夜に点く（昼の明るさに埋もれる分は弱める）。名所の窓と金の縁は、昼はほぼ消す（窓の白い四角に見えるため）。
    // 人工の灯りは、どれも目の順応の補償（AsteriaLightsExposure）を掛けます。
    // Actorの入力emissionは昼も維持し、共通の目の順応補償だけを掛けます（unitsの実画面受入は別Gate）。
    float daylightLights = (actor || exhaustPlume > 0.5) ? 1.0 : (isSurface ? 0.03 : 0.15);
    float lightsExposure = AsteriaLightsExposure();
    color += lightColor * _AsteriaStructure.w * lights * lerp(daylightLights, 1.0, lightsOn) * lightsExposure;
    // 名所の照らし上げ（夜だけ。暖かい白の投光）
    color += albedo * AsteriaFloodlightColor * AsteriaFloodlight * flood * lightsOn * lightsExposure;
    // 都市の地面のメッシュの線と広場の灯り（地表の灯りと同じく _AsteriaParams.y 倍）
    color += groundLights * _AsteriaParams.y * lightsOn * lightsExposure;
    outputColor = half4(color * _AsteriaSunColor.a, 1);
    // 線光源の評価数（street:debug:9）: r = 届く距離の内側で評価する項目の数、g = 区画の一覧の本数、b = 深度の門（AsteriaStreetGateDiagnostic）。照明は出さない。
    if (street && _AsteriaLineLightsParams.y > 8.5 && _AsteriaLineLightsParams.y < 9.5 && OmniRadialUsesAnyTransform())
    {
        float2 lineCounts = AsteriaLineLightsCount(OmniRadialObjectToLogicalCameraRelative(objectPosition));
        outputColor = half4(lineCounts.x, lineCounts.y, AsteriaStreetGateDiagnostic(input.positionCS, OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z)), 1.0);
    }
    // 精度の検査（street:debug:4〜8）。照明を出さず、検査値を rgb に書く（符号化は AsteriaStreetDebugOutput）。
    else if (street && _AsteriaLineLightsParams.y > 3.5 && _AsteriaLineLightsParams.y < 8.5 && OmniRadialUsesAnyTransform())
    {
        outputColor = (half4)AsteriaStreetDebugOutput((int)(_AsteriaLineLightsParams.y + 0.5), OmniRadialObjectToLogicalCameraRelative(objectPosition), objectPosition, input.positionCS);
    }
#elif defined(ASTERIA_PASS_DEPTH_NORMALS)
    outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
#else
    outputColor = input.positionCS.z;
#endif
    outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
}

#endif
