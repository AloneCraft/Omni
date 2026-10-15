// CosmicHierarchy の淡い光の小さな地図を描く（Runtime/Hierarchy/CosmicHierarchySkyAtlas.cs が CommandBuffer.DrawProcedural で呼びます）。
// 出力は立方体の 6 面 × N² を横に並べた RenderTexture（N = _CosmicHierarchySkyBakeOrigin.w）。画素 (x, y) が面 floor(x / N) の
// 面の座標 ((x mod N) + 0.5, y + 0.5) / N の向きを表し、その向きの淡い光の面密度（画素の大きさ・順応を掛ける前の色）を書く。
// 向きと面の座標は CosmicHierarchyCubeDirection（星の地図・C# の CosmicMilkyWayLight.CubeDirection と同じ）。
// _CosmicHierarchySkyBakeOrigin.xyz = 視点の位置（天の川の座標系、kpc）。物体を描かないので Radial の契約は持ちません。keyword は使いません。
Shader "Hidden/Omni/CosmicScale/CosmicHierarchySkyBake"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            Name "CosmicHierarchySkyBake"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend Off

            HLSLPROGRAM
            #pragma vertex SkyBakeVertex
            #pragma fragment SkyBakeFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicNoise.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicHierarchySkyShading.hlsl"

            float4 _CosmicHierarchySkyBakeOrigin;

            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings SkyBakeVertex(uint vertexID : SV_VertexID)
            {
                Varyings output;
                output.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                return output;
            }

            half4 SkyBakeFragment(Varyings input) : SV_Target
            {
                float cells = _CosmicHierarchySkyBakeOrigin.w;
                float2 pixel = floor(input.positionCS.xy);
                float face = floor(pixel.x / cells);
                float2 uv = float2(pixel.x - face * cells + 0.5, pixel.y + 0.5) / cells;
                float3 direction = CosmicHierarchyCubeDirection((int)face, uv);
                // 地図の 1 セルの角度（面の中央で 約 1.57 / N ラジアン）で塵の塊のノイズを間引く。
                float3 color = CosmicMilkyWaySurface(_CosmicHierarchySkyBakeOrigin.xyz, direction, 1.5708 / cells);
                return half4(min(color, 60000.0), 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
