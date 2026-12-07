// アステリアの構造物（軌道リング、軌道都市、巨大構造の遠景）。Radial（対数圧縮）に対応した不透明シェーダーで、keyword は使いません。
// 模様（トラスの節と弦材、軌道都市の床と窓）は Common/AsteriaPatterns.hlsl の箱フィルターで描き、頂点と深度は Common/AsteriaStructurePass.hlsl。
// 全パスで UnityPerMaterial を同一にし、頂点関数は 1 引数（BRG の sidecar 生成の条件）。主星の向きなどは AsteriaShading（C#）が global で書きます。
Shader "Omni/Asteria/AsteriaStructure"
{
    Properties
    {
        // Kind4 Actor: y=PBR maps有り、z=map無し粗さ、w=emission倍率。UV1/UV2は使いません。
        _AsteriaStructure("Kind, Bay (m), Width (m), Lights", Vector) = (0, 4000, 24000, 1)
        _AsteriaStructureColor("Base Albedo (linear)", Vector) = (0.42, 0.43, 0.46, 1)
        // 移民船（Kind = 3）のテクスチャ。BaseColor（sRGB）、ORM（R = AO、G = 粗さ、B = 金属度）、発光、法線（接空間、OpenGL の +Y）。Kind 3 と Kind 4 Actor が使う。ActorはUV0無倍率。
        [NoScaleOffset] _ShipBaseMap("Ship Base Color", 2D) = "white" {}
        [NoScaleOffset] _ShipOrmMap("Ship ORM", 2D) = "white" {}
        [NoScaleOffset] _ShipEmissionMap("Ship Emission", 2D) = "black" {}
        [NoScaleOffset][Normal] _ShipNormalMap("Ship Normal", 2D) = "bump" {}
        // ForwardLit の Stencil（材質ごとに書く bit と値を決める。WriteMask が 0 の既定では何も書かない）。夜の通りの床の画素の印が使う（AsteriaStreet.FloorStencilBit）。
        [HideInInspector] _AsteriaStencilRef("Stencil Ref", Float) = 0
        [HideInInspector] _AsteriaStencilWriteMask("Stencil Write Mask", Float) = 0
        // Radial ワープ用プロパティ(MaterialPropertyBlock で上書きされる)。宣言が無いと上書きが静かに無視されます。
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

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Back
            ZTest LEqual
            ZWrite On
            Stencil
            {
                Ref [_AsteriaStencilRef]
                WriteMask [_AsteriaStencilWriteMask]
                Comp Always
                Pass Replace
            }

            HLSLPROGRAM
            #pragma vertex AsteriaStructureVertex
            #pragma fragment AsteriaStructureFragment
            #pragma target 4.5
            #define ASTERIA_PASS_FORWARD

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaDepthInvariance.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaCommon.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaPatterns.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaStructurePass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex AsteriaStructureVertex
            #pragma fragment AsteriaStructureFragment
            #pragma target 4.5
            #define ASTERIA_PASS_DEPTH_ONLY

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaDepthInvariance.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaCommon.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaStructurePass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex AsteriaStructureVertex
            #pragma fragment AsteriaStructureFragment
            #pragma target 4.5
            #define ASTERIA_PASS_DEPTH_NORMALS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaDepthInvariance.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaCommon.hlsl"
            #include "Assets/Developer/Prototypes/Asteria/Shaders/Common/AsteriaStructurePass.hlsl"
            ENDHLSL
        }

        // Scene View の選択（Picking / SceneSelectionPass）。Omni 共通の Radial の選択処理を使います。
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
