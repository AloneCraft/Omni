// EarthToMoon2の大気LUT生成(P6)。EarthToMoon2Atmosphereがカメラ描画の前にDrawProcedural(3頂点)で描きます。
// Pass 0: 透過率LUT(256x64、起動時に1回)。Pass 1: SkyView LUT(192x108、カメラごとに毎フレーム)。
// Pass 2: 多重散乱LUT(32x32、透過率LUTの後に1回)。
// computeを使わないのは、WebGPUの縮退プロファイルでも同じ経路で生成するためです。式はCommon/E2AtmosphereCommon.hlslにあります。
Shader "Hidden/Omni/EarthToMoon2/AtmosphereLut"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Omni/Demo/EarthToMoon2/Shaders/Common/E2AtmosphereCommon.hlsl"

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
                E2TransmittanceRMu(input.uv, r, mu);
                float3 origin = float3(0, r, 0);
                float3 direction = float3(sqrt(max(1 - mu * mu, 0)), mu, 0);
                float2 top = E2RaySphere(origin, direction, _E2AtmPlanet.y);
                float length_ = max(top.y, 0);
                const int steps = 40;
                float dt = length_ / steps;
                float3 depth = 0;
                for (int i = 0; i < steps; i++)
                {
                    float3 p = origin + direction * (dt * (i + 0.5));
                    depth += E2Extinction(length(p) - _E2AtmPlanet.x) * dt;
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
                float3 camera = _E2AtmCamera.xyz;
                float r = max(length(camera), _E2AtmPlanet.x + 0.001);
                camera = normalize(camera) * r;
                float3 up, forward, right;
                E2SkyFrame(camera, normalize(_E2AtmSun.xyz), up, forward, right);
                float3 direction = E2SkyViewDirection(input.uv, r, up, forward, right);
                float2 top = E2RaySphere(camera, direction, _E2AtmPlanet.y);
                if (top.y <= 0)
                {
                    return 0;
                }
                float start = max(top.x, 0);
                float end = top.y;
                float2 ground = E2RaySphere(camera, direction, _E2AtmPlanet.x);
                if (ground.x > 0)
                {
                    end = min(end, ground.x);
                }
                float3 light, transmittance;
                E2IntegrateScattering(camera, direction, start, end, 30, light, transmittance);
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
            // 地面(反射率 _E2AtmPlanet.z のLambert)に当たる向きは、地面で反射した太陽光も L2 に足します。
            float4 MultiScatteringFrag(LutVaryings input) : SV_Target
            {
                float r, muS;
                E2MultiScatteringRMu(input.uv, r, muS);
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
                        float end = max(E2RaySphere(origin, direction, _E2AtmPlanet.y).y, 0);
                        float2 ground = E2RaySphere(origin, direction, _E2AtmPlanet.x);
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
                            E2Density(length(p) - _E2AtmPlanet.x, rd, md, od);
                            float3 extinction = E2RayleighScattering * rd + (E2MieScattering + E2MieAbsorption) * md + E2OzoneAbsorption * od;
                            float3 scattering = E2RayleighScattering * rd + E2MieScattering * md;
                            float3 stepT = exp(-extinction * dt);
                            float3 integral = transmittance * (1 - stepT) / max(extinction, 1e-6);
                            secondOrder += integral * scattering * E2SunTransmittance(p, sun) / (4 * PI);
                            transfer += integral * scattering;
                            transmittance *= stepT;
                        }
                        if (hitGround)
                        {
                            float3 p = origin + direction * end;
                            float3 normal = normalize(p);
                            p = normal * (_E2AtmPlanet.x + 0.01);
                            secondOrder += transmittance * E2SunTransmittance(p, sun) * saturate(dot(normal, sun)) * _E2AtmPlanet.z / PI;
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
    }
}
