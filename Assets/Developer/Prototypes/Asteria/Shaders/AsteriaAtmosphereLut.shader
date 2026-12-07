// アステリアの大気 LUT 生成。AsteriaAtmosphere（C#）がカメラ描画の前に DrawProcedural（3 頂点）で描きます。
// Pass 0: 透過率 LUT（256x64、起動時に 1 回）。Pass 1: SkyView LUT（192x108、カメラごとに毎フレーム）。
// Pass 2: 多重散乱 LUT（32x32、透過率 LUT の後に 1 回）。Pass 3: 天空照度 LUT（64x16、多重散乱 LUT の後に 1 回）。
// Pass 4: ブラックホールの向きの SkyView LUT（96x54、ブラックホールの光が点いているときだけ、カメラごとに毎フレーム）。
// EarthToMoon の AtmosphereLut.shader の複製です（デモどうしはコードを共有しない）。式は Common/AsteriaAtmosphere.hlsl。
// compute を使わないのは、WebGPU でも同じ経路で生成するためです。
Shader "Hidden/Omni/Asteria/AtmosphereLut"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaAtmosphere.hlsl"

        struct LutVaryings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
        };

        LutVaryings LutVert(uint vertexID : SV_VertexID)
        {
            LutVaryings o;
            float2 uv = float2((vertexID << 1) & 2, vertexID & 2);
            o.positionCS = float4(uv * 2.0 - 1.0, 0.0, 1.0);
            #if UNITY_UV_STARTS_AT_TOP
            uv.y = 1.0 - uv.y;
            #endif
            o.uv = uv;
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "Transmittance"
            HLSLPROGRAM
            #pragma vertex LutVert
            #pragma fragment TransmittanceFrag
            #pragma target 4.5

            // 40段の中点則で大気上端までの光学的厚さを積分します(C#参照実装と同じ段数)。
            float4 TransmittanceFrag(LutVaryings input) : SV_Target
            {
                float r, mu;
                AsteriaAtmTransmittanceRMu(input.uv, r, mu);
                float3 origin = float3(0, r, 0);
                float3 direction = float3(sqrt(max(1 - mu * mu, 0)), mu, 0);
                float2 top = AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.y);
                float length_ = max(top.y, 0);
                const int steps = 40;
                float dt = length_ / steps;
                float3 depth = 0;
                for (int i = 0; i < steps; i++)
                {
                    float3 p = origin + direction * (dt * (i + 0.5));
                    depth += AsteriaAtmExtinction(length(p) - _AsteriaAtmPlanet.x) * dt;
                }
                return float4(exp(-depth), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "SkyView"
            HLSLPROGRAM
            #pragma vertex LutVert
            #pragma fragment SkyViewFrag
            #pragma target 4.5

            float4 SkyViewFrag(LutVaryings input) : SV_Target
            {
                float3 camera = _AsteriaAtmCamera.xyz;
                float r = max(length(camera), _AsteriaAtmPlanet.x + 0.001);
                camera = normalize(camera) * r;
                float3 up, forward, right;
                AsteriaAtmSkyFrame(camera, normalize(_AsteriaAtmSun.xyz), up, forward, right);
                float3 direction = AsteriaAtmSkyViewDirection(input.uv, r, up, forward, right);
                float2 top = AsteriaAtmRaySphere(camera, direction, _AsteriaAtmPlanet.y);
                if (top.y <= 0)
                {
                    return 0;
                }
                float start = max(top.x, 0);
                float end = top.y;
                float2 ground = AsteriaAtmRaySphere(camera, direction, _AsteriaAtmPlanet.x);
                if (ground.x > 0)
                {
                    end = min(end, ground.x);
                }
                float3 light, transmittance;
                AsteriaAtmIntegrateScatteringSun(camera, direction, normalize(_AsteriaAtmSun.xyz), start, end, 30, light, transmittance);
                return float4(light, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "MultiScattering"
            HLSLPROGRAM
            #pragma vertex LutVert
            #pragma fragment MultiScatteringFrag
            #pragma target 4.5

            // Hillaire(2020)の多重散乱LUT。高度rと太陽の天頂角の余弦muSごとに、球面上の64方向(8x8の等面積格子)へ20段ずつレイマーチし、
            // 等方な位相関数で2次散乱 L2 と、散乱が次の次数へ移る割合 f_ms を平均します。Ψ_ms = L2 / (1 - f_ms)。
            // 地面(反射率 _AsteriaAtmPlanet.z のLambert)に当たる向きは、地面で反射した太陽光も L2 に足します。
            float4 MultiScatteringFrag(LutVaryings input) : SV_Target
            {
                float r, muS;
                AsteriaAtmMultiScatteringRMu(input.uv, r, muS);
                float3 origin = float3(0, r, 0);
                float3 sun = float3(0, muS, sqrt(max(1 - muS * muS, 0)));
                float3 secondOrder = 0;
                float3 transfer = 0;
                const int steps = 20;
                [loop]
                for (int i = 0; i < 8; i++)
                {
                    float cosTheta = 1 - 2 * (i + 0.5) / 8;
                    float sinTheta = sqrt(max(1 - cosTheta * cosTheta, 0));
                    [loop]
                    for (int j = 0; j < 8; j++)
                    {
                        float phi = 2 * PI * (j + 0.5) / 8;
                        float3 direction = float3(sinTheta * cos(phi), cosTheta, sinTheta * sin(phi));
                        float end = max(AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.y).y, 0);
                        float2 ground = AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.x);
                        bool hitGround = ground.x > 0;
                        if (hitGround)
                        {
                            end = ground.x;
                        }
                        float dt = end / steps;
                        float3 transmittance = 1;
                        [loop]
                        for (int k = 0; k < steps; k++)
                        {
                            float3 p = origin + direction * (dt * (k + 0.5));
                            float rd, md, od;
                            AsteriaAtmDensity(length(p) - _AsteriaAtmPlanet.x, rd, md, od);
                            float3 extinction = AsteriaAtmRayleighScattering * rd + (AsteriaAtmMieScattering + AsteriaAtmMieAbsorption) * md + AsteriaAtmOzoneAbsorption * od;
                            float3 scattering = AsteriaAtmRayleighScattering * rd + AsteriaAtmMieScattering * md;
                            float3 stepT = exp(-extinction * dt);
                            float3 integral = transmittance * (1 - stepT) / max(extinction, 1e-6);
                            secondOrder += integral * scattering * AsteriaAtmSunTransmittance(p, sun) / (4 * PI);
                            transfer += integral * scattering;
                            transmittance *= stepT;
                        }
                        if (hitGround)
                        {
                            float3 p = origin + direction * end;
                            float3 normal = normalize(p);
                            p = normal * (_AsteriaAtmPlanet.x + 0.01);
                            secondOrder += transmittance * AsteriaAtmSunTransmittance(p, sun) * saturate(dot(normal, sun)) * _AsteriaAtmPlanet.z / PI;
                        }
                    }
                }
                // 64方向の平均は、等方な位相関数(1/4π)で球面を積分した値です。
                secondOrder /= 64;
                transfer /= 64;
                return float4(secondOrder / max(1 - transfer, 1e-3), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "SkyIrradiance"
            HLSLPROGRAM
            #pragma vertex LutVert
            #pragma fragment SkyIrradianceFrag
            #pragma target 4.5

            // 水平な面が上の半球の空から受ける放射照度 ∫ L cosθ dω（太陽倍率前）。高度 r と太陽の天頂角の余弦 muS ごとに、
            // 天頂角 8 × 方位 16 の方向へ 24 段ずつレイマーチします（単一散乱 + 多重散乱 LUT。SkyView LUT と同じ式）。
            // 空は太陽を含む面で左右対称なので、方位は半周を積分して 2 倍します。
            float4 SkyIrradianceFrag(LutVaryings input) : SV_Target
            {
                float r, muS;
                AsteriaAtmIrradianceRMu(input.uv, r, muS);
                float3 origin = float3(0, r, 0);
                float3 sun = float3(sqrt(max(1 - muS * muS, 0)), muS, 0);
                const int thetaSteps = 8;
                const int phiSteps = 16;
                float dTheta = 0.5 * PI / thetaSteps;
                float dPhi = PI / phiSteps;
                float3 irradiance = 0;
                [loop]
                for (int i = 0; i < thetaSteps; i++)
                {
                    float theta = (i + 0.5) * dTheta;
                    float cosTheta = cos(theta), sinTheta = sin(theta);
                    [loop]
                    for (int j = 0; j < phiSteps; j++)
                    {
                        float phi = (j + 0.5) * dPhi;
                        float3 direction = float3(sinTheta * cos(phi), cosTheta, sinTheta * sin(phi));
                        float end = max(AsteriaAtmRaySphere(origin, direction, _AsteriaAtmPlanet.y).y, 0);
                        float3 light, transmittance;
                        AsteriaAtmIntegrateScatteringSun(origin, direction, sun, 0, end, 24, light, transmittance);
                        irradiance += light * cosTheta * sinTheta * dTheta * dPhi;
                    }
                }
                return float4(irradiance * 2, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "SkyViewBlackHole"
            HLSLPROGRAM
            #pragma vertex LutVert
            #pragma fragment SkyViewBlackHoleFrag
            #pragma target 4.5

            // ブラックホールの向き（円盤の像の中心の点光源）の SkyView LUT。主星の SkyView と同じ写像で、光源の方位を基準にし、解像度と段数を減らします（夜の空は滑らか）。
            float4 SkyViewBlackHoleFrag(LutVaryings input) : SV_Target
            {
                float3 camera = _AsteriaAtmCamera.xyz;
                float r = max(length(camera), _AsteriaAtmPlanet.x + 0.001);
                camera = normalize(camera) * r;
                float3 hole = normalize(_AsteriaBlackHoleLight.xyz);
                float3 up, forward, right;
                AsteriaAtmSkyFrame(camera, hole, up, forward, right);
                float3 direction = AsteriaAtmSkyViewDirectionSized(input.uv, r, up, forward, right, float2(ASTERIA_ATM_SKYVIEW_BH_WIDTH, ASTERIA_ATM_SKYVIEW_BH_HEIGHT));
                float2 top = AsteriaAtmRaySphere(camera, direction, _AsteriaAtmPlanet.y);
                if (top.y <= 0)
                {
                    return 0;
                }
                float start = max(top.x, 0);
                float end = top.y;
                float2 ground = AsteriaAtmRaySphere(camera, direction, _AsteriaAtmPlanet.x);
                if (ground.x > 0)
                {
                    end = min(end, ground.x);
                }
                float3 light, transmittance;
                AsteriaAtmIntegrateScatteringSun(camera, direction, hole, start, end, 20, light, transmittance);
                return float4(light, 1);
            }
            ENDHLSL
        }
    }
}
