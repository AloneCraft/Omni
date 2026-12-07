// Earth2 の地表(DevelopmentDocs/Plans/0.2.0/Earth2Design.md)。Earth2Surface が、選んだ区画を 1 つの格子のインスタンス描画 1 回で描く(DrawMeshInstancedProcedural)。
// 頂点の位置は格子の番号だけで、球の上の位置は区画の一覧 _Earth2Tiles から Earth2Height.hlsl が作る。物体空間は「目が原点・天体の局所の軸」。
// Radial の値は描画ごとに MaterialPropertyBlock で受け取る(目の位置に天体の基底で置いた姿勢)。奥行きは今の Omni のシェーダーと同じ関数で書く。
// 段は Earth2Surface が名前で選んで描くだけで、URP が自分で描く Renderer には使わない(LightMode も URP が拾わない名前にしてある)。
Shader "Omni/Earth2/Terrain"
{
    Properties
    {
        [MainTexture] _BaseMap("Day Albedo", 2D) = "white" {}
        [NoScaleOffset] _NightMap("Night Lights", 2D) = "black" {}
        [NoScaleOffset] _LandMask("Land Mask", 2D) = "black" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _NightIntensity("Night Intensity", Float) = 1.5
        _OceanRoughness("Ocean Roughness (GGX alpha)", Range(0.02, 1)) = 0.28
        // 描画ごとに Earth2Surface が書く値(宣言が無いと MaterialPropertyBlock の上書きが無視される)。
        [HideInInspector] _Earth2Planet("_Earth2Planet", Vector) = (6371000, 0, 0, 0)
        [HideInInspector] _Earth2Debug("_Earth2Debug", Float) = 0
        [HideInInspector] _Earth2GebcoSize("_Earth2GebcoSize", Vector) = (2880, 1440, 0, 0)
        // Radial ワープ用プロパティ(MaterialPropertyBlock で上書きされる)。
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

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"

    CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        float4 _BaseColor;
        float _NightIntensity;
        float _OceanRoughness;
    CBUFFER_END
    float _Earth2Debug;

    #include "Assets/Omni/Demos/Earth2/Shaders/Earth2Height.hlsl"

    struct Earth2Attributes
    {
        float4 positionOS : POSITION;  // xy = 格子の番号、z = 1 ならすそ
        uint instance : SV_InstanceID;
    };

    struct Earth2Varyings
    {
        float4 positionCS : SV_POSITION;
        float4 depthPosition : TEXCOORD0; // 奥行きと、物理の補間へ戻すための同次の位置(Omni の決まり)
        float3 upWeighted : TEXCOORD1;    // 外向きの方向 × 同次の w
        float3 up : TEXCOORD2;            // 外向きの方向(w を掛けない。外挿された画素の代わり)
        float3 positionOS : TEXCOORD3;    // 目からの位置(w を掛けない。外挿された画素の代わり)
        nointerpolation float2 tile : TEXCOORD4; // 段と、区画ごとの 0〜1 の値(診断の色)
        float2 height : TEXCOORD5;        // x: 地面の海面からの高さ × w、y: 同じ高さ(w を掛けない)
        float4 slope : TEXCOORD6;         // xyz: 頂点で使った細部の波の傾き、w: 頂点で使った波の細かさ(m)
        float3 character : TEXCOORD7;     // 地域の癖(尾根の強さ・振れ幅・粗さ。頂点で 1 回求めた値を補間する)
    };

    Earth2Varyings Earth2Vert(Earth2Attributes input)
    {
        Earth2Vertex vertex = Earth2TileVertex(input.instance, input.positionOS.xyz);
        Earth2Varyings output;
        output.positionCS = OmniRadialInvariantLogicalClip(vertex.positionOS);
        output.depthPosition = OmniRadialInvariantDepthPosition(vertex.positionOS);
        output.upWeighted = vertex.up * output.depthPosition.w;
        output.up = vertex.up;
        output.positionOS = vertex.positionOS;
        output.height = float2(vertex.height * output.depthPosition.w, vertex.height);
        output.slope = float4(vertex.slope, vertex.detailSpacing);
        output.character = vertex.character;
        float4 c = _Earth2Tiles[input.instance * 3 + 2];
        float4 b = _Earth2Tiles[input.instance * 3 + 1];
        output.tile = float2(c.z, frac(sin(dot(b.xyz, float3(12.9898, 78.233, 37.719))) * 43758.5453));
        return output;
    }

    // 補間の後に w で割って、面の上の値へ戻す。三角形の縁の外へ外挿された画素(w ≤ 0)では、w を掛けない補間の値を使う(EarthTerrain.shader と同じ理由)。
    void Earth2Resolve(Earth2Varyings input, out float3 up, out float3 positionOS, out float height)
    {
        float w = input.depthPosition.w;
        float largest = max(abs(input.depthPosition.x), max(abs(input.depthPosition.y), abs(input.depthPosition.z)));
        bool onSurface = w > max(largest * 1.0e-12, 1.0e-30);
        up = normalize(onSurface ? input.upWeighted / w : input.up);
        positionOS = onSurface ? input.depthPosition.xyz / w : input.positionOS;
        height = onSurface ? input.height.x / w : input.height.y;
    }
    ENDHLSL

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "OmniRadial" = "True"
        }

        Pass
        {
            Name "Earth2Color"
            Tags { "LightMode" = "Earth2Color" }
            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Earth2Vert
            #pragma fragment Earth2ColorFragment
            #pragma target 4.5
            #include "Assets/Omni/Demos/Earth2/Shaders/Earth2Surface.hlsl"

            void Earth2ColorFragment(Earth2Varyings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
            {
                outputDepth = OmniRadialResolveFragmentDepth(input.depthPosition, input.positionCS.z);
                if (_Earth2Debug > 1.5)
                {
                    outputColor = half4(1, 1, 1, 1);
                    return;
                }
                if (_Earth2Debug > 0.5)
                {
                    outputColor = half4(Earth2DebugTileColor(input.tile.x, input.tile.y), 1);
                    return;
                }
                if (!EarthAtmosphereReady())
                {
                    outputColor = half4(0, 0, 0, 1);
                    return;
                }
                float3 up, positionOS;
                float height;
                Earth2Resolve(input, up, positionOS, height);
                // 海面の高さの点の目からの位置(細部のノイズの座標。頂点と同じ点で引く)
                float3 seaFromEye = positionOS - up * max(height, 0.0);
                float footprint = max(length(fwidth(positionOS)), 1.0e-3);
                outputColor = half4(Earth2SurfaceColor(up, seaFromEye, positionOS, height, footprint, input.slope.xyz, input.slope.w, input.character), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Earth2Depth"
            Tags { "LightMode" = "Earth2Depth" }
            Cull Back
            ZTest LEqual
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Earth2Vert
            #pragma fragment Earth2DepthFragment
            #pragma target 4.5

            void Earth2DepthFragment(Earth2Varyings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
            {
                outputColor = input.positionCS.z;
                outputDepth = OmniRadialResolveFragmentDepth(input.depthPosition, input.positionCS.z);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Earth2DepthNormals"
            Tags { "LightMode" = "Earth2DepthNormals" }
            Cull Back
            ZTest LEqual
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Earth2Vert
            #pragma fragment Earth2DepthNormalsFragment
            #pragma target 4.5

            // 法線は描画空間の向き(URP の画面の陰が、奥行きと同じ空間で使う)。地表は目の位置で天体の基底に置いているので、Radial の写像で向きを写す。
            void Earth2DepthNormalsFragment(Earth2Varyings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
            {
                float3 up, positionOS;
                float height;
                Earth2Resolve(input, up, positionOS, height);
                // 画面の陰(SSAO)用の法線は、標高の傾きまで(細部のノイズの傾きは色の段だけ。奥行きの段を軽く保つ)。
                float3 normal = _Earth2Planet.w > 0.5 && height > 0.0 ? normalize(up - Earth2GebcoSlope(up)) : up;
                RadialMapSample sample = OmniRadialObjectSample(positionOS);
                float3 normalWS = OmniRadialObjectToMappedNormal(positionOS, normal, sample);
                outputColor = half4(OmniRadialSafeNormalize(normalWS, float3(0, 1, 0)) * 0.5 + 0.5, 0);
                outputDepth = OmniRadialResolveFragmentDepth(input.depthPosition, input.positionCS.z);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
