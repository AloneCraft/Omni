// 地球の地表を、汎用の VG(VirtualGeometryGeometryRenderer + PlanetMeshGeometrySource)で描くシェーダー(Omni/Earth/EarthTerrain)。
// 向きは VG と同じ(+Y 北極、+X 経度 0、+Z 東経 90 度)。UV(地球の画像)は、Cell の原点の方向と物体空間の位置から画素ごとに求めます。
// 物体空間は Cell の原点からの差で、頂点の法線は起伏のある地面の法線。
// .vgshader(EarthTerrain.vgshader)が、ForwardLit・DepthOnly・DepthNormals・ShadowCaster を VG 用の pass へ複製します。
Shader "Omni/Earth/EarthTerrain"
{
    Properties
    {
        [MainTexture] _BaseMap("Day Albedo", 2D) = "white" {}
        [NoScaleOffset] _NightMap("Night Lights", 2D) = "black" {}
        [NoScaleOffset] _LandMask("Land Mask", 2D) = "black" {}
        [NoScaleOffset] _CloudMap("Cloud Coverage", 2D) = "black" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _NightIntensity("Night Intensity", Float) = 1.5
        _OceanRoughness("Ocean Roughness (GGX alpha)", Range(0.02, 1)) = 0.28
        _CloudOpacity("Cloud Opacity", Range(0, 1)) = 0.85
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        _Metallic("Metallic", Range(0.0, 1.0)) = 0
        _Smoothness("Smoothness", Range(0.0, 1.0)) = 0.5
        [HideInInspector] _Surface("__surface", Float) = 0.0
        [HideInInspector] _Cull("__cull", Float) = 2.0
        [HideInInspector] _ZWrite("__zw", Float) = 1.0
        [HideInInspector] _ReceiveShadows("Receive Shadows", Float) = 1.0
        [HideInInspector] _QueueOffset("Queue Offset", Float) = 0.0

        // Radial ワープ用プロパティ(MaterialPropertyBlock で上書きされる)。宣言が無いと MPB の上書きが無視されます。
        [HideInInspector] _RadialGlobal_RadialScale("_RadialGlobal_RadialScale", Float) = 1
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 2
        [HideInInspector] _RadialGlobal_LinearRadius("_RadialGlobal_LinearRadius", Float) = 10
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0, 0, -1, 0)
        [HideInInspector] _RadialGlobal_UseRadialTransform("_RadialGlobal_UseRadialTransform", Float) = 0
        [HideInInspector] _RadialGlobal_RadialTransformRelative("_RadialGlobal_RadialTransformRelative", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformExponents("_RadialGlobal_RadialTransformExponents", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("_RadialGlobal_RadialTransformBasisRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("_RadialGlobal_RadialTransformBasisRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("_RadialGlobal_RadialTransformBasisRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("_RadialGlobal_RadialTransformNormalRow0", Vector) = (1, 0, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("_RadialGlobal_RadialTransformNormalRow1", Vector) = (0, 1, 0, 0)
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("_RadialGlobal_RadialTransformNormalRow2", Vector) = (0, 0, 1, 0)
        [HideInInspector] _RadialGlobal_UseRigidAnchor("_RadialGlobal_UseRigidAnchor", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "UniversalMaterialType" = "Lit"
            "OmniRadial" = "True"
        }

        // ── Forward Lit Pass ──
        Pass
        {
            Name "ForwardLit"
            // GBuffer に物理照明位置を保存しないため、Forward 照明だけを使います。
            Tags { "LightMode" = "UniversalForwardOnly" }

            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex LitPassVertex
            #pragma fragment LitPassFragment
            #pragma target 4.5

            // 照明は URP のライトを使いません。太陽の向きと強さ、大気の透過率、空からの光は、大気の値(EarthSkyRenderer が global に置く)から求めます。
            // 環境の映り込み(Reflection Probe・Skybox から作る全方位の画像)も使いません。宇宙の背景は星空で、地球の空の色ではないためです。
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialVertexHooks.hlsl"

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NightMap);  SAMPLER(sampler_NightMap);
            TEXTURE2D(_LandMask);  SAMPLER(sampler_LandMask);
            TEXTURE2D(_CloudMap);  SAMPLER(sampler_CloudMap);

            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthMaterial.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthFrame.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthAtmosphere.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthClouds.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthGround.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthRegion.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthErosion.hlsl"

            // VG が Cell ごとに MaterialPropertyBlock で書く値。xyz = Cell の原点の外向きの単位方向(地球の局所)、w = 地球の中心からの距離。
            float4 _PlanetCellUp;
            // 汎用の VG は、複数の Cell を共通の原点でまとめて描く。そのとき VG(PlanetMeshGeometrySource.TrySharedPlacement)が、
            // 物体空間の位置を「この Cell の原点からの差」へ直す値を書く(xyz = 足す値の上位、w = 1 で有効。Low は下位)。
            // 名前は VG の本体が書く名前に合わせる(月のシェーダーと同じ決まり)。まとめて描かない経路では w = 0。
            float4 _MoonMeshToMaterial;
            float4 _MoonMeshToMaterialLow;
            // 近くの木を縮めて消す距離(global。EarthGroundScatter が置く。x: 始め、y: 終わり(m)。0 なら近くの木が無い)。
            // 近くの木の影(EarthTreeShadow)も同じ距離で消えるので、その先の森の床は一様に暗くして影の代わりにする。
            float4 _EarthTreeFade;

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD1;
                float3 trueWS     : TEXCOORD2;
                float3 logicalViewDirectionWS : TEXCOORD3;
                float4 positionOS : TEXCOORD4;
                float3 shadowWS   : TEXCOORD5;
                float3 cellOS     : TEXCOORD6;
            };

            Varyings LitPassVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionOS = input.positionOS.xyz;
                output.trueWS = TransformObjectToWorld(positionOS);
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
                    // 照明へは Jacobian 変形後ではなく、元の Logical/World 基底を渡します。
                    output.normalWS = OmniRadialObjectToLogicalNormal(input.normalOS);
                    output.logicalViewDirectionWS = OmniGetLogicalViewDirection(positionOS);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(positionOS);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                    output.logicalViewDirectionWS = GetWorldSpaceNormalizeViewDir(output.trueWS);
                }
                output.shadowWS = OmniRadialObjectToLogicalCameraRelative(positionOS);
                output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
                // 物理 clip-W の補間へ戻すため、面の上で変化する値に同次 w を掛けて渡します(fragment で割る)。
                output.normalWS *= output.positionOS.w;
                output.cellOS = positionOS;
                return output;
            }

            void LitPassFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                // 頂点で w を掛けた位置を、補間のあと w で割って面の上の位置へ戻す。
                // 三角形の縁の画素では、画面の微分(ddx・ddy・fwidth、テクスチャの mip)が、2x2 の組のうち三角形の外にある画素の値も使う。
                // ほぼ真横から見た面の輪郭では、外の画素の w が面の外へ外挿されて 0 以下になる。それを小さな正の数に置き換えて割ると、位置が 1e30 倍に飛び、
                // 鉛直の向き(up)の正規化があふれて NaN になった。外の画素の NaN は、微分を通して面の上の画素へ入る(波の高さの微分 → 波の法線 → 色)。
                // その 1 画素をブルームが広げ、山の輪郭の上の白い丸い光点になった(2026-11-21 に確かめた)。
                // 外挿された画素では、w を掛けずに補間した位置(頂点の cellOS)をそのまま使う。面の続きとしてなめらかで、微分が有限のまま保たれる。
                // 面の上の画素(w > 0)の値は変わらない。物体空間の位置は惑星の大きさ(約 1e7 m)を超えないので、1e12 m を超えて戻る値は外挿とみなす。
                float surfaceWeight = input.positionOS.w;
                float largestWeighted = max(abs(input.positionOS.x), max(abs(input.positionOS.y), abs(input.positionOS.z)));
                bool onSurface = surfaceWeight > max(largestWeighted * 1.0e-12, 1.0e-30);
                input.cellOS = onSurface ? input.positionOS.xyz / (onSurface ? surfaceWeight : 1.0) : input.cellOS;
                input.trueWS = OmniRadialReconstructPhysicalWorldPosition(input.positionOS);
                // 目からの位置 shadowWS は、頂点で求めた値の補間をそのまま使う。ここで cellOS(惑星規模の座標を w で割った値)から画素ごとに
                // 求め直すと、桁落ちで位置に画素単位の雑音が乗り、細部の凹凸の微分(法線)がでたらめになって、動くたびにざらつきが入れ替わった。
                // (位置は物体から目への移動・回転・拡大だけの変換なので、頂点の値の補間は正確。)
                input.logicalViewDirectionWS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialReconstructLogicalViewDirection(input.positionOS)
                    : GetWorldSpaceNormalizeViewDir(input.trueWS);
                // 法線も頂点で w を掛けてある。外挿された画素では向きだけを使う(w が負なら向きが反転しているので戻す)。
                input.normalWS /= onSurface ? surfaceWeight : (surfaceWeight < 0.0 ? -1.0 : 1.0);
                precise float3 cellPosition = input.cellOS;
                if (_MoonMeshToMaterial.w > 0.5)
                {
                    precise float3 high = input.cellOS + _MoonMeshToMaterial.xyz;
                    cellPosition = high + _MoonMeshToMaterialLow.xyz;
                }
                float3 cellDirection = normalize(_PlanetCellUp.xyz * _PlanetCellUp.w + cellPosition);
                float2 uv = EarthUvFromDirection(cellDirection);
                half3 day = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb * _BaseColor.rgb;
                half land = SAMPLE_TEXTURE2D(_LandMask, sampler_LandMask, uv).r;
                // 大気の値が無ければ描きません(太陽の向きと強さが分からないまま、根拠のない照明を出さない)。
                if (!EarthAtmosphereReady())
                {
                    outputColor = half4(0, 0, 0, 1);
                    outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
                    return;
                }
                // 計算は天体座標で行います。位置は地球の中心からの km。
                float3 positionKm = (_PlanetCellUp.xyz * _PlanetCellUp.w + cellPosition) * 0.001;
                float3 up = normalize(positionKm);
                // 透過率 LUT は地表より上で定義されるので、海面より下へは入れません。
                float3 litKm = up * max(length(positionKm), _EarthAtmPlanet.x + 0.001);
                // 外挿された画素では法線の長さが 0 や巨大になりうるので、そのときは鉛直を使う(その画素の値は、隣の画素の微分にだけ使われる)。
                float3 normal = OmniRadialSafeNormalize(EarthWorldToBody(input.normalWS), up);
                float3 view = normalize(EarthWorldToBody(input.logicalViewDirectionWS));
                float3 sun = normalize(_EarthAtmSun.xyz);
                float water = saturate(1.0 - land);
                // 近景の細部(EarthGround.hlsl)。座標は目からの差で作り、1 画素の広さより細かい形は足しません(遠くでは何も変わらない)。
                float3 localM = EarthGroundLocal(input.shadowWS);
                float footprintM = length(fwidth(localM));
                // 地面の材質(森・草地・砂利・岩肌・雪)。近くだけ。海は昼の画像のまま。
                // 傾きは大きな斜面で決める: 地域の実在の標高がある所はその格子(約 90 m)の法線。メッシュの法線は数 m の起伏まで含み、
                // 目の近くで小さな凸凹ごとに雪や岩が切り替わって斑点と縞になった。地域の外はメッシュの法線。
                float altitudeM = (length(positionKm) - _EarthAtmPlanet.x) * 1000.0;
                float regionWeight;
                float3 macroNormal = EarthRegionNormal(up, regionWeight);
                float3 materialNormal = normalize(lerp(normal, macroNormal, regionWeight));
                // 降りる場所の周りは、侵食した高さ(4 m の格子)の斜面で決める。約 90 m の格子では、急な所の岩が雪の上のぼやけた黒い染みになった(R1)。
                // 斜面は 8 m より細かくは測らない(溝 1 本ごとの向きは拾い、数 m の凸凹ごとに雪と岩が切り替わる斑点は出さない)。
                float erosionWeight;
                float3 erosionNormal = EarthErosionNormal(up, max(footprintM, 8.0), erosionWeight);
                materialNormal = normalize(lerp(materialNormal, erosionNormal, erosionWeight));
                float basisAltitudeM = lerp(EarthGroundBasisMeters(up, 0.0), altitudeM, regionWeight);
                // 広い高原では雪線と森林限界が高い(山塊の効果)。緯度からの規則だけでは、コロラド(北緯 39.5 度)の森林限界が約 2,600 m(実際 約 3,500 m)で
                // 高原の全体が岩になり、チベット(北緯 31 度)の雪線が約 4,500 m(実際 約 5,800 m)で丘が一面の雪になった。
                // 約 50 km の平均の標高が 1,000 m を超える分の 35% を足す。値は推測を含む初期値。
                // 地域(アルプス)は木の置き場所(C# の EarthGroundScatterModel)と同じ規則のままにするため、上げない。
                float massLiftM = (1.0 - regionWeight) * 0.35 * max(0.0, EarthGroundBasisMeters(up, 2.0) - 1000.0);
                // 侵食の結果(崩れた石の厚さ m と水の集まり 0〜1)。範囲の外は 0。
                float2 erosionMaps = EarthErosionMapsAt(up, footprintM);
                float forest, rockFace, scree;
                day = lerp(EarthGroundMaterial(day, altitudeM, basisAltitudeM, massLiftM, materialNormal, up, localM, footprintM, regionWeight,
                    erosionMaps.x, forest, rockFace, scree), day, water);
                rockFace *= 1.0 - water;
                scree *= 1.0 - water;
                // 地域の湖と川(水の地図)。水面は海と同じ描き方で、色は湖の暗い青緑(推測を含む値)。
                if (regionWeight > 0.0)
                {
                    float2 ll = EarthLatitudeLongitude(up);
                    float lake = EarthRegionWaterAt(ll.x, ll.y) * regionWeight;
                    day = lerp(day, float3(0.015, 0.040, 0.045), lake);
                    water = max(water, lake);
                }
                float oceanAlpha = max(_OceanRoughness, 0.02);
                if (EarthGroundEnabled())
                {
                    // 森の床(EarthGround.hlsl): 近くの木がある距離では、森の地面を落ち葉・針葉・土・苔で描き、上から見た樹冠の模様は描かない。
                    float floorDistance = EarthForestFloorDistanceWeight(length(input.shadowWS));
                    float floorWeight = forest * (1.0 - water) * floorDistance;
                    if (floorWeight > 0.0)
                    {
                        float treelineM = max(0.0, EarthSnowlineMeters(degrees(asin(clamp(up.y, -1.0, 1.0)))) + massLiftM - 1100.0);
                        day = lerp(day, EarthForestFloor(localM, footprintM, altitudeM, treelineM, smoothstep(0.3, 0.8, erosionMaps.y)), floorWeight);
                    }
                    float detailHeight, albedo;
                    EarthGroundDetail(localM, footprintM, day, 1.0 - saturate(dot(normal, up)), detailHeight, albedo);
                    // 大きさの手がかり(EarthGround.hlsl): 森の樹冠と影、斜面の沢筋、地面の岩の点。水の上は除く。
                    float3 sunTangent = sun - up * dot(sun, up);
                    sunTangent = dot(sunTangent, sunTangent) > 1e-8 ? normalize(sunTangent) : float3(1, 0, 0);
                    float canopyHeight, canopyShade;
                    EarthForestCanopy(localM, footprintM, forest * (1.0 - water) * (1.0 - floorDistance), sunTangent, canopyHeight, canopyShade);
                    detailHeight += canopyHeight;
                    albedo *= canopyShade;
                    // 森の床の暗さ。近くの木がある所は、樹冠が空を遮る分だけ(0.8 倍、推測を含む値)にし、太陽の陰は木ごとの影(EarthTreeShadow)に任せる。
                    // 近くの木と影が消える距離から先は、影の代わりに一様に 0.55 倍(木が影を落とさなかった間の近似の値)。
                    // (近くでも 0.55 倍のままでは、木の影と重なって暗すぎる。先でも 0.8 倍では、影が消える距離で森の床が急に明るくなる)
                    float beyondShadows = _EarthTreeFade.y > _EarthTreeFade.x ? smoothstep(_EarthTreeFade.x, _EarthTreeFade.y, length(input.shadowWS)) : 1.0;
                    albedo *= lerp(1.0, lerp(0.8, 0.55, beyondShadows), floorWeight);
                    float3 downhill = materialNormal - up * dot(materialNormal, up);
                    float horizontal = length(downhill);
                    float macroSlope = degrees(asin(saturate(horizontal)));
                    // 沢筋は 2 つの大きさ(約 16 m おきと約 64 m おき)。遠くでも、その距離で 1〜2 画素になる大きさの溝が残る。
                    if (horizontal > 1e-4)
                    {
                        float steepness = smoothstep(12.0, 25.0, macroSlope) * (1.0 - smoothstep(50.0, 60.0, macroSlope)) * (1.0 - water);
                        float gullyHeight, gullyShade;
                        EarthGullies(localM, footprintM, downhill / horizontal, steepness, 128.0, gullyHeight, gullyShade);
                        detailHeight += gullyHeight;
                        albedo *= gullyShade;
                        EarthGullies(localM, footprintM, downhill / horizontal, steepness, 512.0, gullyHeight, gullyShade);
                        detailHeight += gullyHeight;
                        albedo *= gullyShade;
                    }
                    // 岩壁(R3): 割れ目で角張った塊に分け、割れ目を暗く、鉄分の染みを下る向きに流す。
                    float rockHeight, rockShade, ironStain;
                    EarthRockFace(localM, footprintM, horizontal > 1e-4 ? downhill / horizontal : float3(0, 0, 0), rockFace, erosionMaps.y, rockHeight, rockShade, ironStain);
                    detailHeight += rockHeight;
                    albedo *= rockShade;
                    day = lerp(day, day * float3(1.12, 0.86, 0.66), 0.35 * ironStain);
                    // 水の集まる溝は湿って暗い(侵食の結果。水の集まりの上位の所だけ)
                    albedo *= lerp(1.0, 0.75, smoothstep(0.55, 0.9, erosionMaps.y) * (1.0 - water));
                    // 岩の点: 草地では少なく、森林限界より上(砂利・岩肌)ほど多い。崩れた石のたまりでは一面に。森の中は除く。
                    float alpineRocks = smoothstep(EarthSnowlineMeters(degrees(asin(clamp(up.y, -1.0, 1.0)))) - 1400.0, EarthSnowlineMeters(degrees(asin(clamp(up.y, -1.0, 1.0)))) - 600.0, altitudeM);
                    albedo *= EarthBoulderShade(localM, footprintM, sunTangent, saturate(max(0.35 + 0.65 * alpineRocks, 1.6 * scree)) * (1.0 - forest) * (1.0 - water));
                    float3 groundNormal = EarthGroundBumpNormalFiltered(localM, normal, detailHeight * (1.0 - water));
                    day *= lerp(albedo, 1.0, water);
                    if (water > 0.001)
                    {
                        // 波: 描いた波の傾きの分だけ、粗さ(描かない細かい波の傾きの広がり)を差し引きます。遠くでは描く波が無いので、粗さは元のまま。
                        float resolved;
                        float waveHeight = EarthOceanHeight(localM, up, footprintM, _Time.y, resolved);
                        float3 waveNormal = EarthGroundBumpNormal(localM, up, waveHeight);
                        oceanAlpha = sqrt(max(oceanAlpha * oceanAlpha - 2.0 * resolved, 0.05 * 0.05));
                        normal = normalize(lerp(groundNormal, waveNormal, water));
                    }
                    else
                    {
                        normal = groundNormal;
                    }
                }
                float irradiance = _EarthAtmSun.w;
                float nl = saturate(dot(normal, sun));
                float nv = saturate(dot(normal, view));
                // 太陽から直接届く光: 大気の外の放射照度 × 画素の位置から太陽までの透過率。夕方の赤みと、夜側の暗さがここで決まります。
                float3 direct = irradiance * EarthSunTransmittance(litKm, sun);
                // 雲の影。見えている雲と同じ関数で、太陽方向の雲の厚さから求めます(空からの光は弱めません)。
                direct *= EarthCloudShadow(litKm, length(fwidth(positionKm)));
                // 周りの地面が受ける太陽の光(照り返しの元)。山の影を掛ける前の値: 影の中の斜面にも、向かいの日なたの斜面からの照り返しが届く。
                float3 surroundingDirect = direct;
                // 山の影(地域の実在の標高をたどる)。
                direct *= EarthRegionSunShadowFast(positionKm, sun);
                // 空からの光(天空照度): 水平な面が空から受ける放射照度。
                float3 skyIrradiance = irradiance * EarthSampleSkyIrradiance(up, sun);
                // 空からの光は、面の向きで見える空の割合(上半分の空のうち、面の前にある分)を掛ける。岩(EarthRockPass.hlsl)と同じ式。
                float skyView = 0.5 + 0.5 * dot(normal, up);
                // 地面からの照り返し: 周りの地面が受けた太陽と空の光を、周りの地面の反射率で返す。面から見える地面の割合(1 − 空の割合)を掛ける。
                // 周りの反射率は、この画素の材質の反射率で代える(雪の斜面の周りは雪、岩の周りは岩とみなす)。
                // 無いと、影の中の雪の斜面が空の光(太陽の約 1/16)だけになり、ほぼ黒く見えた。岩は反射率 0.15 の固定(草地の中に置く物のため)。
                float surroundingAlbedo = clamp(dot(day, float3(0.2126, 0.7152, 0.0722)), 0.04, 0.9);
                float3 bounce = surroundingAlbedo * (surroundingDirect * saturate(dot(up, sun)) + skyIrradiance) * (1.0 - skyView);
                // 拡散面: 反射率 ÷ π × 放射照度。
                float3 color = day * (direct * nl + skyIrradiance * skyView + bounce) / PI;

                // 海: 波で荒れた水面の鏡面反射(GGX。粗さは、描いていない細かい波の傾きの広がり)と、空の映り込み(空の平均の明るさ × フレネル)。
                if (water > 0.001)
                {
                    float alpha = oceanAlpha;
                    float alpha2 = alpha * alpha;
                    float3 halfVector = normalize(sun + view);
                    float nh = saturate(dot(normal, halfVector));
                    float vh = saturate(dot(view, halfVector));
                    float denominator = nh * nh * (alpha2 - 1.0) + 1.0;
                    float distribution = alpha2 / (PI * denominator * denominator);
                    float visibility = 0.5 / max(nl * sqrt(nv * nv * (1.0 - alpha2) + alpha2) + nv * sqrt(nl * nl * (1.0 - alpha2) + alpha2), 1.0e-4);
                    float fresnel = 0.02 + 0.98 * pow(1.0 - vh, 5.0);
                    color += water * direct * nl * distribution * visibility * fresnel;
                    float skyFresnel = 0.02 + 0.98 * pow(1.0 - nv, 5.0);
                    color += water * skyFresnel * skyIrradiance / PI;
                }

                // 夜の街明かりは、太陽が地平線より下の所でだけ光らせます。
                float night = smoothstep(0.08, -0.12, dot(up, sun));
                color += SAMPLE_TEXTURE2D(_NightMap, sampler_NightMap, uv).rgb * _NightIntensity * night;

                outputColor = half4(color, 1);
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Shadow Caster Pass ──(Radial 投影せず物理空間のまま)
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowCasterVertex
            #pragma fragment ShadowCasterFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthMaterial.hlsl"

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
            };

            Varyings ShadowCasterVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 positionWS = OmniRadialObjectToLogicalCameraRelative(input.positionOS.xyz);
                float3 normalWS = OmniRadialUsesLogicalTransform()
                    ? OmniRadialObjectToLogicalNormal(input.normalOS)
                    : TransformObjectToWorldNormal(input.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                output.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                output.positionCS = ApplyShadowClamping(output.positionCS);
                return output;
            }

            half4 ShadowCasterFragment(Varyings input) : SV_TARGET
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return 0;
            }
            ENDHLSL
        }

        // ── Depth Only Pass ──
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"

            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthMaterial.hlsl"

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float4 positionOS : TEXCOORD0;
            };

            Varyings DepthOnlyVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = OmniRadialInvariantLogicalClip(input.positionOS.xyz);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(input.positionOS.xyz);
                }
                output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
                return output;
            }

            void DepthOnlyFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                outputColor = input.positionCS.z;
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Depth Normals Pass ──(深度と同じラスタ空間の法線)
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }

            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"

            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthMaterial.hlsl"

            struct Attributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
            };

            struct Varyings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                float4 positionOS : TEXCOORD1;
            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                if (OmniRadialUsesLogicalTransform())
                {
                    RadialMapSample sample = OmniRadialObjectSample(input.positionOS.xyz);
                    output.positionCS = OmniRadialInvariantLogicalClip(input.positionOS.xyz);
                    output.normalWS = OmniRadialObjectToMappedNormal(input.positionOS.xyz, input.normalOS, sample);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(input.positionOS.xyz);
                    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                }
                output.positionOS = OmniRadialInvariantDepthPosition(input.positionOS.xyz);
                output.normalWS *= output.positionOS.w;
                return output;
            }

            void DepthNormalsFragment(
                Varyings input,
                out half4 outputColor : SV_Target,
                out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                input.normalWS /= max(input.positionOS.w, 1.0e-30f);
                outputColor = half4(normalize(input.normalWS) * 0.5 + 0.5, 0);
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
            }
            ENDHLSL
        }

        // ── Scene View 選択(Picking / SceneSelectionPass) ── 製品の RadialPickingPass.hlsl(可視描画と同じ camera-relative Radial 投影)。
        Pass
        {
            Name "ScenePickingPass"
            Tags { "LightMode" = "Picking" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "SceneSelectionPass"
            Tags { "LightMode" = "SceneSelectionPass" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex OmniPickingVert
            #pragma fragment OmniPickingSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
