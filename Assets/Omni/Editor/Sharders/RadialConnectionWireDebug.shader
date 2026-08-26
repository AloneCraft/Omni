// Standard/Radial 比較表示（LogicalLinearReferenceMeshRenderer）専用の、Connection Wire
// （対応する Standard/Radial の頂点同士を結ぶ線）をGPU側で計算するためのデバッグシェーダーです。
//
// ── なぜ必要か ──────────────────────────────────────────────────────
// 以前は接続線の両端をCPUで頂点ごとに倍精度の RadialWarp 相当（RadialSettings.
// TryMap）を計算し、Handles.DrawAAPolyLine で1本ずつ描いていました。これは対象数×頂点数に
// 比例したCPUコストで、意図的に「選択中オブジェクトだけ」に限定する原因になっていました。
// 利用者はこの制約に気づかず「選択していないと接続線が出ない」を不具合と誤解しました。
//
// このシェーダーは、RadialWireDebug.shader のRadial側Wireframeと同じ発想で、ワープ計算を
// 頂点シェーダーにGPU側で肩代わりさせます。頂点バッファを複製した2倍のバッファにはせず、
// SV_VertexID の偶奇だけで「元の位置のまま（Standard端点）」か「RadialWarp適用（Radial端点）」
// かを切り替えます。
//
// ── なぜ Attributes を使わず SV_VertexID だけを入力に取るか ─────────
// Graphics.DrawProceduralNow は頂点バッファ・インデックスバッファを一切バインドしません。
// 代わりに StructuredBuffer<float3> _Positions を自前で束縛し、SV_VertexID で
// srcIndex = vertexID >> 1 として手動インデックスします。
//
// ── なぜ _ObjectToWorld を自前uniformで渡すか ────────────────────────
// Graphics.DrawProceduralNow はオブジェクト行列を暗黙に設定しないため、
// TransformObjectToWorld（unity_ObjectToWorld に依存するCore.hlslのマクロ）は使えません。
// 呼び出し側が material.SetMatrix で都度渡し、頂点シェーダー内で手動 mul します。
//
// ── なぜ "RenderPipeline"="UniversalPipeline" タグを付けないか ─────────
// RadialWireDebug.shader と同じ理由です。Graphics.DrawProceduralNow + material.SetPass(0)
// はレガシーのimmediate-mode描画経路で、Core.hlsl のインクルードや TransformWorldToHClip
// 等の関数自体はタグに依存しないため、この形でも問題なく動作します。
Shader "Hidden/Omni/RadialConnectionWireDebug"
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
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
        }

        // 接続線は既存のCPU版（Handles.DrawAAPolyLine、シーン深度に隠される半透明線）と
        // 見え方を揃えるため、深度は読むが書かない半透明として描きます。ZWrite On にすると
        // 同一フレーム内で後から描く別オブジェクトの接続線・Wireframeを誤って隠してしまいます。
        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            // StructuredBuffer を頂点シェーダー段で読むため、モバイル既定より高いターゲットを
            // 明示します（このシェーダーは Scene View エディタ専用で、プレイヤーには含まれません）。
            #pragma target 4.5
            #pragma vertex ConnectionWireVertex
            #pragma fragment ConnectionWireFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _WarpCamPos;
                float _WarpS;
                float _WarpMode;
                float _WarpLinearR;
                float _WarpLog2ViewScale;
                float4x4 _ObjectToWorld;
            CBUFFER_END

            // 1メッシュにつき1エントリのオブジェクト空間頂点座標です（複製しません）。
            // C#側でメッシュ単位にキャッシュ・使い回すため、同じメッシュを使う複数インスタンス
            // 間でこのバッファ自体は共有されます（_ObjectToWorld/_Warp* だけが描画のたびに
            // 差し替わります）。
            StructuredBuffer<float3> _Positions;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings ConnectionWireVertex(uint vertexID : SV_VertexID)
            {
                Varyings output;

                // 偶数=Standard端点（元の位置のまま）、奇数=Radial端点（RadialWarp適用）。
                // MeshTopology.Lines は2頂点で1本の線を作るため、この2頂点が
                // 「同じ元頂点のStandard位置とRadial位置を結ぶ1本の接続線」になります。
                uint srcIndex = vertexID >> 1;
                bool isRadial = (vertexID & 1u) != 0u;

                float3 positionOS = _Positions[srcIndex];
                float3 positionWS = mul(_ObjectToWorld, float4(positionOS, 1.0)).xyz;

                if (isRadial)
                {
                    // immediate-mode の既存float入力は exponent=0 の相対mantissaとして使います。
                    // Radial端点だけは、写像後の相対値を絶対worldへ戻さず、既存VPを
                    // 中心点と相対ベクトルへ分解してクリップ空間へ送ります。
                    float3 relative = positionWS - _WarpCamPos.xyz;
                    float3 mappedRelative = RadialMapRelativeExponent(
                        relative, 0.0f, _WarpS, _WarpMode, _WarpLinearR, _WarpLog2ViewScale);
                    output.positionCS =
                        mul(UNITY_MATRIX_VP, float4(_WarpCamPos.xyz, 1.0f)) +
                        mul(UNITY_MATRIX_VP, float4(mappedRelative, 0.0f));
                }
                else
                {
                    output.positionCS = TransformWorldToHClip(positionWS);
                }
                return output;
            }

            half4 ConnectionWireFragment(Varyings input) : SV_TARGET
            {
                return _Color;
            }
            ENDHLSL
        }
    }
}
