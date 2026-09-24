// EarthToMoon2の大気LUT生成(P6)。EarthToMoon2Atmosphereがカメラ描画の前にDrawProcedural(3頂点)で描きます。
// Pass 0: 透過率LUT(256x64、起動時に1回)。Pass 1: SkyView LUT(192x108、カメラごとに毎フレーム)。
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
    }
}
