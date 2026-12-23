// SolarSystem の小天体（全衛星・準惑星・小惑星・TNO）を、画面に向いた小さな円で描きます（1 天体 = 1 インスタンス、6 頂点）。
// 大きさは見かけの半径（画素）と最小の大きさの大きい方、明るさは見かけの等級（衛星はアルベドと大きさ）から。加算で重ね、深度は書きません。
// 位置と Radial の写像は Common/SolarMinorBodies.hlsl。選択した手続き小天体は、近景 mesh submit が成立した camera だけ円板を抑止します。
Shader "Hidden/Omni/SolarSystem/SolarMinorBodyPoints"
{
    Properties { [HideInInspector] _SolarSelectedMinorRow("Submitted selected row",Float)=-1 }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+10" }
        Pass
        {
            Name "SolarMinorBodyPoints"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend One One

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma target 4.5
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarMinorBodies.hlsl"

            // x = 近くの天体を球で描く距離（メートル、これより近い点は消す）
            float4 _SolarMinorNear;
            float _SolarSelectedMinorRow;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 corner : TEXCOORD0;
                float3 color : TEXCOORD1;
                float2 depthPair : TEXCOORD2;
            };

            Varyings Vertex(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                Varyings output = (Varyings)0;
                SolarMinorBodyGpu body = _SolarMinorBodies[instanceID];
                float anomaly = SolarMinorEccentricAnomaly(_SolarMinorMeanAnomaly[instanceID], body.eccentricity);
                float3 world = SolarMinorWorldAt(body, anomaly);
                float distanceMeters;
                float3 cameraRelative = SolarMinorCameraRelative(world, distanceMeters, output.depthPair);
                float4 clip = SolarMinorClip(cameraRelative);

                // 見かけの半径（画素）と明るさ。
                float pixelsPerRadian = _SolarMinorView.y / (2.0f * _SolarMinorView.x);
                float radiusPixels = body.radius / max(distanceMeters, 1.0f) * pixelsPerRadian;
                float sizePixels = max(radiusPixels, _SolarMinorView.z);
                // 明るさは見かけの等級 m = H + 5 log10(太陽からの距離 au × 観測者からの距離 au)（位相角は無視）。
                // 衛星は絶対等級が無いので、直径とアルベドから H = 5 log10(1329 / (D km √p)) とします。
                // 10 等より明るいと最大の明るさ。暗い天体も下限の明るさで残します（帯の形が見えるように）。
                const float au = 149597870700.0f;
                float h = body.look.y < 90.0f ? body.look.y : 5.0f * log10(1329.0f / max(2.0f * body.radius * 0.001f * sqrt(max(body.look.z, 0.01f)), 1e-3f));
                float sunDistance = max(length(world), 1.0f) / au;
                float magnitude = h + 5.0f * log10(max(sunDistance * distanceMeters / au, 1e-12f));
                float brightness = clamp(pow(10.0f, -0.4f * (magnitude - 10.0f)), 0.06f, 1.0f) * _SolarMinorView.w;
                // 見かけの大きさが最小の点より大きければ（円板が見える）最大の明るさ。
                if (radiusPixels > _SolarMinorView.z) brightness = _SolarMinorView.w;
                uint kind = (uint)body.look.x;
                output.color = _SolarMinorKindColor[kind].rgb * brightness;
                // 詳しく描く天体（冥王星、カロン、ケレス）と重なる行は描かない。
                if (distanceMeters < _SolarMinorNear.x || body.look.w > 0.5f || (_SolarSelectedMinorRow >= 0.0 && instanceID == (uint)_SolarSelectedMinorRow))
                {
                    output.color = 0;
                    clip = float4(0, 0, -1, 1);
                }

                static const float2 corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
                float2 corner = corners[vertexID % 6];
                output.corner = corner;
                float2 pixelToClip = 2.0f / _ScaledScreenParams.xy;
                clip.xy += corner * sizePixels * pixelToClip * clip.w;
                output.positionCS = clip;
                return output;
            }

            half4 Fragment(Varyings input, out float depth : SV_Depth) : SV_Target
            {
                depth = SolarMinorAttachmentDepth(input.depthPair, input.positionCS.z);
                float r = length(input.corner);
                float disk = saturate((1.0f - r) * 3.0f);
                return half4(input.color * disk, 0);
            }
            ENDHLSL
        }
    }
}
