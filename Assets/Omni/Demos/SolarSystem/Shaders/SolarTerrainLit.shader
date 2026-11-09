// SolarSystem の天体の地表を、VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)で描くシェーダー。
// 色は Cell ごとの色のタイル(_SolarTerrainTiles)、照明は SolarBodyLit の拡散と同じ式で、天体固定座標の _SolarSun・食・屈折光(SolarShading.hlsl)。
// 物体空間は Cell の原点からの差(float の桁が落ちない)。.vgshader(SolarTerrainLit.vgshader)が ForwardLit・DepthOnly・DepthNormals を VG 用の pass へ複製する。keyword は使わない。
Shader "Omni/SolarSystem/SolarTerrainLit"
{
    Properties
    {
        [HideInInspector] _SolarGlobalMap("Global colour", 2D) = "white" {}
        [HideInInspector] _SolarSourceResolution("Source metres per pixel / radius / variation", Vector) = (0,0,0,0)
        [HideInInspector] _SolarGlobalMapFallback("Existing sphere map fallback", Float) = 0
        [HideInInspector] _NightMap("Night Lights (Earth)", 2D) = "black" {}
        [HideInInspector] _LandMask("Land Mask (Earth)", 2D) = "black" {}
        [HideInInspector] _CloudMap("Clouds (Earth)", 2D) = "black" {}
        [HideInInspector] _SolarEarth("Earth (haze, cloud, night, glint)", Vector) = (1, 0.85, 1.5, 1)
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        [HideInInspector] _SolarBody("Body (index, kind, refracted)", Vector) = (0, 0, 0, 0)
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

            HLSLPROGRAM
            #pragma vertex SolarTerrainVertex
            #pragma fragment SolarTerrainFragment
            #pragma target 4.5
            #define SOLAR_TERRAIN_PASS_FORWARD

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarShading.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarTerrainPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex SolarTerrainVertex
            #pragma fragment SolarTerrainFragment
            #pragma target 4.5
            #define SOLAR_TERRAIN_PASS_DEPTH_ONLY

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarShading.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarTerrainPass.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex SolarTerrainVertex
            #pragma fragment SolarTerrainFragment
            #pragma target 4.5
            #define SOLAR_TERRAIN_PASS_DEPTH_NORMALS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarDepthInvariance.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarShading.hlsl"
            #include "Assets/Omni/Demos/SolarSystem/Shaders/Common/SolarTerrainPass.hlsl"
            ENDHLSL
        }

        // ── Scene View 選択(Picking / SceneSelectionPass) ── 製品の RadialPickingPass.hlsl(可視描画と同じ camera-relative Radial 投影)。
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
