// 近くの木の影(EarthGroundScatter の木の区画の 2 つ目の submesh)。地面の色に掛け合わせて暗くする(Blend DstColor Zero)。
// 地球は太陽の Light に影を付けない(惑星の大きさでは影の地図が奥行きの扱いと合わない)ので、木ごとに影の形を地面の上に置く。
// 形: 木の足元から、太陽と反対の向きへ、樹冠の先の影まで伸びる先細りの四角形。地面の傾きは地域の実在の標高の法線(約 90 m)で決める。
// 掛ける値: 日陰の明るさ ÷ 日なたの明るさ(空の光 ÷(太陽の光 × 向き + 空の光))。地形の影や雲の影で既に日陰なら 1 に近づく。
// 限界: 細かい凹凸(数 m)のある斜面では、影が地面に潜って途切れる所がある。木の幹と樹冠の透け具合は一様(密度 0.85)。
// 頂点の値(EarthGroundScatterModel.AddTreeShadow): 位置 = 足元の点、UV0 = 足元の点と高さの半分、UV1.x = 樹冠の半径(m)、法線 = (伸びる向きの割合 0/1, 横 −1/+1, 0)。
Shader "Omni/Earth/EarthTreeShadow"
{
    Properties
    {
        [NoScaleOffset] _BaseMap("Day Albedo (unused)", 2D) = "white" {}
        _EarthRockDark("Unused", Vector) = (0, 0, 0, 1)
        _EarthRockLight("Unused", Vector) = (0, 0, 0, 1)
        _EarthRockTint("Unused", Range(0, 1)) = 0
        // 1: 近くの木と同じ距離で縮めて消す
        _EarthScatterChannel("Scatter Channel", Float) = 1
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
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "OmniRadial" = "True"
        }

        Pass
        {
            Name "ForwardShadow"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Blend DstColor Zero
            Cull Off
            ZTest LEqual
            ZWrite Off
            // 影が重なる所は 1 回だけ暗くする(ステンシルの最上位の 1 桁を「もう影にした」印に使う)。掛け合わせのまま重ねると、
            // 日陰の明るさ(約 0.08)が 2 回掛かって森の地面が真っ黒になった(2026-11-22、森の形の木に影を付けた撮影 ground-look-2)。
            // 本物の影も、2 つ重なっても「空の光だけ」の明るさで、それ以上は暗くならない。縁は画面のディザで切るので、先に描いた影の縁が後の影の内側を薄くすることもない。
            Stencil
            {
                Ref 128
                ReadMask 128
                WriteMask 128
                Comp NotEqual
                Pass Replace
            }

            HLSLPROGRAM
            #pragma vertex EarthTreeShadowVertex
            #pragma fragment EarthTreeShadowFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthFrame.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthAtmosphere.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthClouds.hlsl"
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthRegion.hlsl"
            // UnityPerMaterial・縮め方(EarthRockScale)・頂点の構造体を木と同じにする
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthRockPass.hlsl"

            // 地面から浮かせる高さ(m。地面と同じ奥行きで、ちらつかないように)
            #define EARTH_TREE_SHADOW_LIFT 0.1
            // 目の方へ寄せる長さの上限(m。距離の 5% まで)
            #define EARTH_TREE_SHADOW_PULL 4.0
            // 樹冠の透け具合を除いた、影の濃さ
            #define EARTH_TREE_SHADOW_DENSITY 0.85

            struct EarthTreeShadowVaryings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float4 positionOS : TEXCOORD0;
                // x: 横(−1〜1)、y: 伸びる向きの割合(0〜1)。同次 w を掛けて渡す
                float2 shape      : TEXCOORD1;
            };

            // 天体座標の向きを、区画の物体空間の向きへ(区画の回転は直交で拡大なし)。
            float3 EarthBodyToObject(float3 direction)
            {
                float3 bx = EarthWorldToBody(OmniRadialObjectToLogicalDirection(float3(1, 0, 0)));
                float3 by = EarthWorldToBody(OmniRadialObjectToLogicalDirection(float3(0, 1, 0)));
                float3 bz = EarthWorldToBody(OmniRadialObjectToLogicalDirection(float3(0, 0, 1)));
                return float3(dot(direction, bx), dot(direction, by), dot(direction, bz));
            }

            EarthTreeShadowVaryings EarthTreeShadowVertex(EarthRockAttributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                EarthTreeShadowVaryings output = (EarthTreeShadowVaryings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 footOS = input.rock.xyz;
                float height = input.rock.w * 2.0;
                float crown = input.tone.x;
                float along = input.normalOS.x;
                float side = input.normalOS.y;
                float scale = EarthRockScale(footOS);

                float3 positionOS = footOS;
                if (EarthAtmosphereReady() && dot(_EarthAtmCamera.xyz, _EarthAtmCamera.xyz) >= 1.0)
                {
                    float3 footKm = _EarthAtmCamera.xyz + EarthWorldToBody(OmniRadialObjectToLogicalCameraRelative(footOS)) * 0.001;
                    float3 up = normalize(footKm);
                    float weight;
                    float3 macro = EarthRegionNormal(up, weight);
                    float3 groundBody = normalize(lerp(up, macro, weight));
                    float3 sunOS = normalize(EarthBodyToObject(normalize(_EarthAtmSun.xyz)));
                    float3 upOS = normalize(EarthBodyToObject(up));
                    float3 groundOS = normalize(EarthBodyToObject(groundBody));
                    // 太陽が地面の面より低い(または沈んだ)ら、影を足元へ縮めて消す
                    float sunOnGround = dot(sunOS, groundOS);
                    if (sunOnGround > 0.05 && dot(sunOS, upOS) > 0.0)
                    {
                        // 木の先(足元 + 上 × 高さ)から太陽と反対へ進み、地面の面に当たる点
                        float3 top = upOS * height;
                        float t = min(dot(top, groundOS) / sunOnGround, height * 4.0);
                        float3 tip = top - sunOS * t;
                        float3 away = tip - groundOS * dot(tip, groundOS);
                        float awayLength = length(away);
                        float3 across = awayLength > 1e-3 ? normalize(cross(groundOS, away / awayLength)) : float3(1, 0, 0);
                        // 岩の影(UV1.y = 3)は根元から始まり、先を半分ほどまでしか細くしない。木の影は先を細くし、樹冠の下端(高さの 0.16 倍)から始める。
                        bool rockShadow = input.tone.y > 2.5;
                        float width = crown * lerp(0.9, rockShadow ? 0.5 : 0.12, along);
                        float3 offset = lerp(away * (rockShadow ? 0.0 : 0.16), away, along) + across * side * width;
                        // 岩の影は 3 cm 沈める。影の面は約 90 m の格子の斜面に沿うので、足元の実際の地面(数 m の起伏)とずれ、
                        // 浮かせると小さな岩の上に影が浮いて、岩を横切る暗い帯になった(2026-11-20、岩の影を止める実験で確認)。
                        positionOS = footOS + (offset + groundOS * (rockShadow ? -0.03 : EARTH_TREE_SHADOW_LIFT)) * scale;
                        // 視線に沿って目の方へ寄せる(画面の上の位置は変わらず、奥行きだけ手前になる)。地面の細かい凹凸(数 m)に潜らないように。
                        float3 relative = OmniRadialObjectToLogicalCameraRelative(positionOS);
                        float distance = length(relative);
                        if (distance > 1e-3)
                        {
                            float3 towardWorld = -relative / distance;
                            float3 towardOS = float3(dot(towardWorld, OmniRadialObjectToLogicalDirection(float3(1, 0, 0))),
                                                     dot(towardWorld, OmniRadialObjectToLogicalDirection(float3(0, 1, 0))),
                                                     dot(towardWorld, OmniRadialObjectToLogicalDirection(float3(0, 0, 1))));
                            // 岩の影は寄せない(岩の根元から始まるので、寄せると影が岩の面の手前に重なって、岩を横切る暗い帯になった)
                            positionOS += towardOS * min(EARTH_TREE_SHADOW_PULL, distance * 0.05) * (rockShadow ? 0.0 : 1.0);
                        }
                    }
                }
                if (OmniRadialUsesLogicalTransform())
                {
                    output.positionCS = OmniRadialInvariantLogicalClip(positionOS);
                }
                else
                {
                    output.positionCS = OmniRadialInvariantObjectClip(positionOS);
                }
                output.positionOS = OmniRadialInvariantDepthPosition(positionOS);
                output.shape = float2(side, along) * output.positionOS.w;
                return output;
            }

            void EarthTreeShadowFragment(EarthTreeShadowVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float inverseWeight = rcp(max(input.positionOS.w, 1.0e-30f));
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
                // 大気の値が無ければ暗くしない(根拠のない影を出さない)
                if (!EarthAtmosphereReady() || dot(_EarthAtmCamera.xyz, _EarthAtmCamera.xyz) < 1.0)
                {
                    outputColor = half4(1, 1, 1, 1);
                    return;
                }
                float2 shape = input.shape * inverseWeight;
                float3 objectPosition = input.positionOS.xyz * inverseWeight;
                float3 positionKm = _EarthAtmCamera.xyz + EarthWorldToBody(OmniRadialObjectToLogicalCameraRelative(objectPosition)) * 0.001;
                float3 up = normalize(positionKm);
                float3 litKm = up * max(length(positionKm), _EarthAtmPlanet.x + 0.001);
                float3 sun = normalize(_EarthAtmSun.xyz);
                float weight;
                float3 ground = normalize(lerp(up, EarthRegionNormal(up, weight), weight));
                float irradiance = _EarthAtmSun.w;
                float3 direct = irradiance * EarthSunTransmittance(litKm, sun) * EarthCloudShadow(litKm, length(fwidth(positionKm))) * EarthRegionSunShadow(positionKm, sun)
                              * saturate(dot(ground, sun));
                float3 sky = irradiance * EarthSampleSkyIrradiance(up, sun);
                float3 shaded = sky / max(direct + sky, 1e-4);
                // 縁をぼかす(横の端と、先の端)。ぼかしは画面のディザで画素を間引いて表す(半透明で重ねると、重なりでステンシルの印が先に付いて縁の薄さが残る)
                float edge = (1.0 - smoothstep(0.55, 1.0, abs(shape.x))) * (1.0 - smoothstep(0.75, 1.0, shape.y));
                clip(edge - InterleavedGradientNoise(input.positionCS.xy, 0) - 1.0e-4);
                outputColor = half4(lerp(float3(1, 1, 1), shaded, EARTH_TREE_SHADOW_DENSITY), 1);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
