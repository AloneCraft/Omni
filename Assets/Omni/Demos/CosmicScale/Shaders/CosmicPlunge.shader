// CosmicHierarchy の最後の場面: いて座A* へ自由落下するカメラから見た景色（全画面）。CosmicLensPass が突入の区間だけ、透明物体の後に画面全体を描き替えます。
// 突入の最初は、通常の画面（レンズのブラックホール）へ不透明度 _CosmicPlungeVelocity.w で重ねて切り替えます（点群の星が一度に消えないように）。
// 物体を描かないので Radial の契約は持ちません。keyword は使いません。式は Common/CosmicPlungeShading.hlsl を参照してください。
Shader "Hidden/Omni/CosmicScale/CosmicPlunge"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            Name "CosmicPlunge"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex CosmicPlungeVertex
            #pragma fragment CosmicPlungeFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicCommon.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicPlungeShading.hlsl"
            ENDHLSL
        }
    }
    FallBack Off
}
