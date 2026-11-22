// 地球の大気 LUT の生成。EarthSkyRenderer がカメラ描画の前に DrawProcedural(3 頂点)で描きます。
// Pass 0: 透過率 LUT(256x64、起動時に 1 回)。Pass 1: SkyView LUT(192x108、カメラごとに毎フレーム)。
// Pass 2: 多重散乱 LUT(32x32、透過率 LUT の後に 1 回)。Pass 3: 天空照度 LUT(64x2、多重散乱 LUT の後に 1 回)。
// Pass 4: 山の影の地図(1024x1024、太陽の向きが変わったときと、Game のカメラが地図の端に近づいたとき。Common/EarthRegion.hlsl)。
// compute を使わないのは、ブラウザ版(WebGPU)でも同じ経路で生成するためです。式は Common/EarthAtmosphere.hlsl にあります。
Shader "Hidden/Omni/Earth/AtmosphereLut"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthAtmosphere.hlsl"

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
                EarthTransmittanceRMu(input.uv, r, mu);
                float3 origin = float3(0, r, 0);
                float3 direction = float3(sqrt(max(1 - mu * mu, 0)), mu, 0);
                float2 top = EarthRaySphere(origin, direction, _EarthAtmPlanet.y);
                float length_ = max(top.y, 0);
                const int steps = 40;
                float dt = length_ / steps;
                float3 depth = 0;
                for (int i = 0; i < steps; i++)
                {
                    float3 p = origin + direction * (dt * (i + 0.5));
                    depth += EarthExtinction(length(p) - _EarthAtmPlanet.x) * dt;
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
                float3 camera = _EarthAtmCamera.xyz;
                float r = max(length(camera), _EarthAtmPlanet.x + 0.001);
                camera = normalize(camera) * r;
                float3 up, forward, right;
                EarthSkyFrame(camera, normalize(_EarthAtmSun.xyz), up, forward, right);
                float3 direction = EarthSkyViewDirection(input.uv, r, up, forward, right);
                float2 top = EarthRaySphere(camera, direction, _EarthAtmPlanet.y);
                if (top.y <= 0)
                {
                    return 0;
                }
                float start = max(top.x, 0);
                float end = top.y;
                float2 ground = EarthRaySphere(camera, direction, _EarthAtmPlanet.x);
                if (ground.x > 0)
                {
                    end = min(end, ground.x);
                }
                float3 light, transmittance;
                EarthIntegrateScattering(camera, direction, start, end, 30, light, transmittance);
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
            // 地面(反射率 _EarthAtmPlanet.z のLambert)に当たる向きは、地面で反射した太陽光も L2 に足します。
            float4 MultiScatteringFrag(LutVaryings input) : SV_Target
            {
                float r, muS;
                EarthMultiScatteringRMu(input.uv, r, muS);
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
                        float end = max(EarthRaySphere(origin, direction, _EarthAtmPlanet.y).y, 0);
                        float2 ground = EarthRaySphere(origin, direction, _EarthAtmPlanet.x);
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
                            EarthDensity(length(p) - _EarthAtmPlanet.x, rd, md, od);
                            float3 extinction = EarthRayleighScattering * rd + (EarthMieScattering + EarthMieAbsorption) * md + EarthOzoneAbsorption * od;
                            float3 scattering = EarthRayleighScattering * rd + EarthMieScattering * md;
                            float3 stepT = exp(-extinction * dt);
                            float3 integral = transmittance * (1 - stepT) / max(extinction, 1e-6);
                            secondOrder += integral * scattering * EarthSunTransmittance(p, sun) / (4 * PI);
                            transfer += integral * scattering;
                            transmittance *= stepT;
                        }
                        if (hitGround)
                        {
                            float3 p = origin + direction * end;
                            float3 normal = normalize(p);
                            p = normal * (_EarthAtmPlanet.x + 0.01);
                            secondOrder += transmittance * EarthSunTransmittance(p, sun) * saturate(dot(normal, sun)) * _EarthAtmPlanet.z / PI;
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

            // 地表(高さ 10 m)の水平な面が空から受ける放射照度。上半球の 64 方向(8x8 の等面積格子)へ 16 段ずつレイマーチし、余弦を掛けて積分します。
            // 太陽から直接届く光は含みません(地表のシェーダーが透過率を掛けて足します)。
            float4 SkyIrradianceFrag(LutVaryings input) : SV_Target
            {
                float size = EARTH_IRRADIANCE_WIDTH;
                float muS = saturate((input.uv.x - 0.5 / size) / (1 - 1 / size)) * 2 - 1;
                float r = _EarthAtmPlanet.x + 0.01;
                float3 origin = float3(0, r, 0);
                float3 sun = float3(0, muS, sqrt(max(1 - muS * muS, 0)));
                float3 irradiance = 0;
                [loop]
                for (int i = 0; i < 8; i++)
                {
                    float cosTheta = (i + 0.5) / 8;
                    float sinTheta = sqrt(max(1 - cosTheta * cosTheta, 0));
                    [loop]
                    for (int j = 0; j < 8; j++)
                    {
                        float phi = 2 * PI * (j + 0.5) / 8;
                        float3 direction = float3(sinTheta * cos(phi), cosTheta, sinTheta * sin(phi));
                        float end = max(EarthRaySphere(origin, direction, _EarthAtmPlanet.y).y, 0);
                        float mu = dot(direction, sun);
                        float phaseR = EarthRayleighPhase(mu);
                        float phaseM = EarthHenyeyGreenstein(mu, EarthMieG);
                        const int steps = 16;
                        float dt = end / steps;
                        float3 transmittance = 1;
                        float3 light = 0;
                        [loop]
                        for (int k = 0; k < steps; k++)
                        {
                            float3 p = origin + direction * (dt * (k + 0.5));
                            float rd, md, od;
                            EarthDensity(length(p) - _EarthAtmPlanet.x, rd, md, od);
                            float3 extinction = EarthRayleighScattering * rd + (EarthMieScattering + EarthMieAbsorption) * md + EarthOzoneAbsorption * od;
                            float3 single = (EarthRayleighScattering * rd * phaseR + EarthMieScattering * md * phaseM) * EarthSunTransmittance(p, sun);
                            float3 multiple = (EarthRayleighScattering * rd + EarthMieScattering * md) * EarthSampleMultiScattering(p, sun);
                            float3 stepT = exp(-extinction * dt);
                            light += transmittance * (single + multiple) * (1 - stepT) / max(extinction, 1e-6);
                            transmittance *= stepT;
                        }
                        irradiance += light * cosTheta;
                    }
                }
                // 上半球(立体角 2π)を 64 方向で等分しています。
                return float4(irradiance * (2 * PI / 64), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "RegionShadow"
            HLSLPROGRAM
            #pragma vertex LutVert
            #pragma fragment RegionShadowFrag
            #pragma target 4.5
            #include "Assets/Omni/Demos/Shared/Earth/Shaders/Common/EarthRegion.hlsl"

            // 山の影の地図(1024x1024、R8G8)。点ごとに、格子の地面の高さと、その EARTH_REGION_SHADOW_LIFT_KM 上での山の影を、
            // 地表と同じ EarthRegionSunShadow で求める。範囲(_EarthRegionShadowWindow)と太陽(_EarthRegionShadowSun.xyz)は EarthSkyRenderer が置く。
            float4 RegionShadowFrag(LutVaryings input) : SV_Target
            {
                float2 ll = EarthRegionShadowMapLatitudeLongitude(input.uv);
                if (EarthRegionWeight(ll.x, ll.y) <= 0.0)
                {
                    return float4(1, 1, 0, 1);
                }
                float latitude = radians(ll.x), longitude = radians(ll.y);
                float3 up = float3(cos(latitude) * cos(longitude), sin(latitude), cos(latitude) * sin(longitude));
                float3 sun = _EarthRegionShadowSun.xyz;
                float3 ground = up * (_EarthAtmPlanet.x + EarthRegionHeightAt(ll.x, ll.y) * 0.001);
                return float4(EarthRegionSunShadow(ground, sun), EarthRegionSunShadow(ground + up * EARTH_REGION_SHADOW_LIFT_KM, sun), 0, 1);
            }
            ENDHLSL
        }
    }
}
