// 宇宙イベント図鑑の時空の格子（重力波の強調表現）。円盤のメッシュ（物体の XZ 面、半径 = 1）を、連星の重力波の形（四重極の渦巻き）で上下に揺らし、
// 方眼の線を画素の大きさから決まる一定の幅で描きます。加算合成、keyword は使いません。重力波は実際には見えないので、変位は強調した表現です（HUD の注記）。
// 時間は global の _CosmicTime.x（イベントの秒。進め役が書く）。波は光速で外へ広がり、半径 r の点は r / 光速 だけ前に出た波で揺れます（遅延時間）。
// 連星の重力波の周波数は f = F × τ^(−3/8)（τ = 合体までの時間）、位相はその積分、振幅は f^(2/3) に比例。合体の後は f_peak の減衰振動（リングダウン）。
// _CosmicP0: rgb = 線の色、w = 明るさ。
// _CosmicP1: x = 揺れの振幅（物体の単位）、y = 方眼の細かさ（半径あたりのます目）、z = 波の出る内側の半径（物体の単位）、w = 重力の井戸の深さ（物体の単位）。
// _CosmicP2: x = 合体の時刻（イベントの秒）、y = F（Hz·s^(3/8)）、z = f_peak（Hz）、w = リングダウンの減衰の時間（秒）。
// _CosmicP3: x = 光速（物体の単位 / イベントの秒）。
Shader "Omni/CosmicScale/CosmicSpacetimeGrid"
{
    Properties
    {
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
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
            "Queue" = "Transparent+4"
            "UniversalMaterialType" = "Unlit"
            "OmniRadial" = "True"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Blend One One
            Cull Off
            ZTest LEqual
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex CosmicGridVertex
            #pragma fragment CosmicGridFragment
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicDepthInvariance.hlsl"
            #include "Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicCommon.hlsl"

            // 頂点関数は 1 引数、構造体は最初から UNITY_VERTEX_INPUT_INSTANCE_ID を持ちます（BRG の sidecar 生成の条件）。
            struct CosmicGridAttributes
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct CosmicGridVaryings
            {
                UNITY_VERTEX_INPUT_INSTANCE_ID
                float4 positionCS : SV_POSITION;
                float4 positionOS : TEXCOORD0;
                // 歪みの強さを深度と同じ同次重みで運ぶ。面のxz座標はpositionOSから復元できる。
                float strain : TEXCOORD1;
            };

            // 重力波の位相（rad）と振幅（合体の瞬間に 1）。tRet = その点に今届いている波が出た時刻（イベントの秒）。
            void CosmicGravitationalWave(float tRet, out float phase, out float amplitude)
            {
                float merge = _CosmicP2.x, F = max(_CosmicP2.y, 1e-3), peak = max(_CosmicP2.z, 1.0), damping = max(_CosmicP2.w, 1e-4);
                // 周波数が f_peak になる、合体までの時間 τ_min（この時刻を合体とします）。
                float tauMin = pow(F / peak, 8.0 / 3.0);
                if (tRet < merge)
                {
                    float tau = merge - tRet + tauMin;
                    float f = F * pow(tau, -0.375);
                    phase = -(16.0 * PI / 5.0) * F * (pow(tau, 0.625) - pow(tauMin, 0.625));
                    amplitude = pow(f / peak, 2.0 / 3.0);
                }
                else
                {
                    float dt = tRet - merge;
                    phase = 2.0 * PI * peak * dt;
                    amplitude = exp(-dt / damping);
                }
            }

            CosmicGridVaryings CosmicGridVertex(CosmicGridAttributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                CosmicGridVaryings output = (CosmicGridVaryings)0;
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                float3 p = input.positionOS.xyz;
                float r = length(p.xz);
                float inner = max(_CosmicP1.z, 1e-4);
                float speed = max(_CosmicP3.x, 1e-6);
                float tRet = CosmicSeconds() - max(r - inner, 0.0) / speed;
                float phase, amplitude;
                CosmicGravitationalWave(tRet, phase, amplitude);
                float angle = atan2(p.z, p.x);
                // 四重極の渦巻き（cos 2φ − 位相）。振幅は外へ行くほど弱く（見やすさのため 1/r より緩く）。
                float h = amplitude * cos(2.0 * angle - phase) * pow(inner / max(r, inner), 0.6);
                float well = _CosmicP1.w * inner / (r + inner);
                p.y += _CosmicP1.x * h - well;
                output.positionCS = OmniRadialUsesLogicalTransform() ? OmniRadialInvariantLogicalClip(p) : OmniRadialInvariantObjectClip(p);
                output.positionOS = OmniRadialInvariantDepthPosition(p);
                output.strain = h * output.positionOS.w;
                return output;
            }

            void CosmicGridFragment(CosmicGridVaryings input, out half4 outputColor : SV_Target, out float outputDepth : SV_Depth)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                float fade = CosmicFade();
                if (fade <= 0.001) discard;
                float inverseWeight = rcp(max(input.positionOS.w, 1.0e-30f));
                float2 plane = input.positionOS.xz * inverseWeight;
                float2 q = plane * max(_CosmicP1.y, 1.0);
                float2 d = abs(frac(q + 0.5) - 0.5);
                float2 w = max(fwidth(q), 1e-6);
                float2 line2 = 1.0 - smoothstep(0.5, 1.5, d / w);
                float stroke = max(line2.x, line2.y);
                // ます目が画面で細かくなりすぎたら消します（遠くで面が一様に光らないように）。
                float density = smoothstep(0.35, 0.12, max(w.x, w.y));
                float r = length(plane);
                float edge = 1.0 - smoothstep(0.75, 1.0, r);
                float strain = saturate(abs(input.strain * inverseWeight) * 1.5);
                float glow = stroke * density * edge * (0.3 + 0.7 * strain);
                if (glow <= 0.001) discard;
                outputColor = half4(_CosmicP0.rgb * (_CosmicP0.w * glow * fade), 0);
                outputDepth = OmniRadialResolveFragmentDepth(input.positionOS, input.positionCS.z);
            }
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
