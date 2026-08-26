// Standard/Radial 比較表示（LogicalLinearReferenceMeshRenderer）専用の、Radial側Wireframeを
// GPU側でワープするためのデバッグシェーダーです。
//
// ── なぜ必要か ──────────────────────────────────────────────────────
// 以前はRadial側のWireframeを、CPUで頂点ごとに倍精度の RadialWarp 相当（RadialSettings.
// TryMap）を計算し、その結果でプロキシメッシュを作って描いていました。これは対象数が数千規模の
// シーンで、通常のGPUワープ描画（オブジェクトごとに軽量な MaterialPropertyBlock 書き込みだけで
// 済む）と比べて桁違いに重く、Scene View操作中のフレームレート低下の直接の原因でした。
//
// このシェーダーは、元のメッシュ・元のTransformをそのまま Graphics.DrawMeshNow に渡し、
// ワープ自体を頂点シェーダーでGPU側に肩代わりさせます。CPU側は6個のパラメータを
// Material.SetVector/SetFloat するだけで、頂点ループは一切発生しません。
//
// ── なぜ "RenderPipeline"="UniversalPipeline" タグを付けないか ─────────
// Graphics.DrawMeshNow + material.SetPass(0) はレガシーのimmediate-mode描画経路です。
// このプロジェクトでも、Unity本体のコアRPパッケージ（UnlitGizmo.shader等）でも、この呼び出し方で
// 使われるシェーダーは例外なくRenderPipelineタグの無いレガシー形式です。URPタグ付きシェーダーを
// SetPass経由で呼んだ前例がこのプロジェクトに無いため、安全側に倣ってタグを付けていません。
// Core.hlsl のインクルードや TransformObjectToWorld 等の関数自体はタグに依存しないため、
// この形でも問題なく動作します。
//
// ── なぜ _RadialGlobal_* グローバルを使わないか ─────────────────────
// RadialGlobalRenderSystem が配布する _RadialGlobal_* は Shader.SetGlobalXxx 経由でのみ実際の
// GPU値に反映される設計で、Material.SetFloat 等の per-instance 上書きは効きません
// （RadialInject.hlsl のコメント参照）。このシェーダーは1オブジェクトずつ即座に描画する
// immediate-mode専用で、per-material の値をそのフレームその場で設定したいため、
// 独立したuniform名（_Warp*）をCBUFFER内に持たせています。
Shader "Hidden/Omni/RadialWireDebug"
{
    Properties
    {
        _Color("Color", Color) = (1, 1, 1, 1)
        _WarpCamPos("Warp Camera Position", Vector) = (0, 0, 0, 0)
        _WarpS("Warp Radial Scale (S)", Float) = 1
        _WarpMode("Warp Mode", Float) = 2
        _WarpLinearR("Warp Linear Radius (R)", Float) = 10
        _WarpLog2ViewScale("Warp Log2 View Scale (log2 M)", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        Cull Off
        ZWrite On

        Pass
        {
            HLSLPROGRAM
            #pragma vertex RadialWireVertex
            #pragma fragment RadialWireFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _WarpCamPos;
                float _WarpS;
                float _WarpMode;
                float _WarpLinearR;
                float _WarpLog2ViewScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings RadialWireVertex(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                // immediate-mode の既存float入力は exponent=0 の相対mantissaとして使います。
                // mappedRelative を絶対world座標へ復元せず、既存VPを点（中心）とベクトル
                // （写像後の相対値）に分けて適用します。
                float3 relative = positionWS - _WarpCamPos.xyz;
                float3 mappedRelative = RadialMapRelativeExponent(
                    relative, 0.0f, _WarpS, _WarpMode, _WarpLinearR, _WarpLog2ViewScale);
                output.positionCS =
                    mul(UNITY_MATRIX_VP, float4(_WarpCamPos.xyz, 1.0f)) +
                    mul(UNITY_MATRIX_VP, float4(mappedRelative, 0.0f));
                return output;
            }

            half4 RadialWireFragment(Varyings input) : SV_TARGET
            {
                return _Color;
            }
            ENDHLSL
        }
    }
}
