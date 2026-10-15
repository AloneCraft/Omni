// CosmicScale のブラックホール。境界の球の中で、シュバルツシルト時空の光線を数値積分し、影・光子リング・降着円盤の表と裏の像・
// ドップラー増光・重力赤方偏移・背景の星空の歪みを描きます。曲げるのは CosmicSky の関数の星空だけです（空の画素は深度テクスチャで判定）。keyword は使いません。
Shader "Omni/CosmicScale/CosmicBlackHole"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        // x = 梯子の段の番号（global 配列の添字）、y = 種類・形、z = シード。
        _CosmicBody("Body (index, kind, seed, -)", Vector) = (0, 0, 0, 0)
        _CosmicP0("Parameters 0", Vector) = (0, 0, 0, 0)
        _CosmicP1("Parameters 1", Vector) = (0, 0, 0, 0)
        _CosmicP2("Parameters 2", Vector) = (0, 0, 0, 0)
        _CosmicP3("Parameters 3", Vector) = (0, 0, 0, 0)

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
            "RenderType" = "Transparent"
            "Queue" = "Transparent+10"
            "UniversalMaterialType" = "Unlit"
            "OmniRadial" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Blend One OneMinusSrcAlpha
            // カメラが境界の球の内側に入る区間があるので、裏面で描きます（光線の始点はカメラ）。
            Cull Front
            ZTest LEqual
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex CosmicShellVertex
            #pragma fragment CosmicShellFragment
            #pragma target 4.5
            #define COSMIC_SHELL_CENTER_DEPTH
            #define COSMIC_SHELL_SHRINK_WIDE_LENS_IN_OBSERVER
            #define COSMIC_SHELL_SHADE_APPLIES_FADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicDepthInvariance.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicCommon.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicShellPass.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicBlackHoleShading.hlsl"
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
            #pragma vertex CosmicBlackHolePickingVert
            #pragma fragment OmniPickingPickFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicDepthInvariance.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicCommon.hlsl"
            // 広げたレンズ（mode 0 で _CosmicP3.x = 1）は、選択の当たりを従来の大きさ（_CosmicP3.z 倍、75 Rs）にします
            // （150 Rs の球は隣の M87 などを包み、隣をクリックしてもこのブラックホールが選ばれたため）。
            OmniPickingVaryings CosmicBlackHolePickingVert(OmniPickingAttributes input)
            {
                if (_CosmicP3.x > 0.5 && _CosmicP0.w < 0.5) input.positionOS.xyz *= _CosmicP3.z;
                return OmniPickingVert(input);
            }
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
            #pragma vertex CosmicBlackHolePickingVert
            #pragma fragment OmniPickingSelectionFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialPickingPass.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicDepthInvariance.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicCommon.hlsl"
            // 広げたレンズ（mode 0 で _CosmicP3.x = 1）は、選択の当たりを従来の大きさ（_CosmicP3.z 倍、75 Rs）にします
            // （150 Rs の球は隣の M87 などを包み、隣をクリックしてもこのブラックホールが選ばれたため）。
            OmniPickingVaryings CosmicBlackHolePickingVert(OmniPickingAttributes input)
            {
                if (_CosmicP3.x > 0.5 && _CosmicP0.w < 0.5) input.positionOS.xyz *= _CosmicP3.z;
                return OmniPickingVert(input);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
