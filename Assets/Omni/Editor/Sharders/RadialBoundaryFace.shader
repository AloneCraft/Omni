// ±10000m安全域を示す境界キューブの「面」を、シーンと正しい前後関係で合成するための
// エディタ専用シェーダーです。
//
// ── なぜ必要か ──────────────────────────────────────────────────────
// 対数(Radial)モードでは、Radialマテリアルの頂点シェーダーがワープ後座標から positionCS を
// 作るため、深度バッファには「ワープ後（圧縮後）距離」が書き込まれます。一方、境界キューブは
// 8隅だけをワープすると辺が曲がる（風車状に見える）ため、意図的にワープを通さない素の実距離で
// 扱われています。この2つは別単位なので、そのまま深度比較すると前後関係が破綻します:
//   ・カメラが立方体の外 → 面(実距離15000m)より球(ワープ後18)が手前と誤判定され、面が消える
//   ・カメラが立方体の内 → 面が球より手前と誤判定され、球が面の色で着色される
//
// CPU側のスクリーン空間オクルージョン（矩形＋単一深度）では「球の部分だけ面を描かない」という
// per-pixel の処理ができないため、この問題は原理的に解けません。
//
// ── どう解くか ──────────────────────────────────────────────────────
// 頂点段では<b>ワープしません</b>。よって画面上の形は今までどおり、辺がまっすぐな立方体のまま
// です。代わりにフラグメント段で、そのピクセルのワールド座標へ RadialWarp を適用し、
// ワープ後座標をクリップ空間へ落とした深度を SV_Depth として出力します。これで深度だけが
// シーン側（Radialマテリアル）と同じ単位に揃い、GPUの深度テストが per-pixel で正しく効きます。
//
// clip.z / clip.w はプラットフォームのNDC深度規約（reversed-Z を含む）そのままなので、
// 手動での反転は不要です。SV_Depth を書くと early-Z は無効になり、深度テストはシェーダーが
// 出力した深度で行われます。それがまさにここで欲しい挙動です。
//
// 標準（非対数）モードも同じ経路を通します。RadialWarp は mode < -0.5 を恒等センチネルとして
// 素通しするため、_WarpMode に -1 を渡せばワープ無し＝素の実距離の深度になります。
//
// ── なぜ "RenderPipeline"="UniversalPipeline" タグを付けないか ─────────
// ── なぜ _RadialGlobal_* グローバルを使わないか ─────────────────────
// どちらも RadialWireDebug.shader と同じ理由です。Graphics.DrawMeshNow + material.SetPass(0)
// のレガシー immediate-mode 経路で使うため、RenderPipelineタグは付けず、per-material に
// その場で設定できる独立した _Warp* uniform を持たせています。
Shader "Hidden/Omni/RadialBoundaryFace"
{
    Properties
    {
        _Color("Color", Color) = (1, 1, 1, 1)
        _WarpCamPos("Warp Camera Position", Vector) = (0, 0, 0, 0)
        _WarpS("Warp Radial Scale (S)", Float) = 1
        _WarpMode("Warp Mode", Float) = -1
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

        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma vertex RadialBoundaryFaceVertex
            #pragma fragment RadialBoundaryFaceFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Runtime/Sharders/RadialWarp.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _WarpCamPos;
                float _WarpS;
                float _WarpMode;
                float _WarpLinearR;
                float _WarpLog2ViewScale;
                // 深度専用のview-projection。頂点段が使う UNITY_MATRIX_VP とは別物です。
                // 立方体の隅はカメラから最大 √3×10000m ≈ 17.3km 離れるため、標準Scene Viewの
                // far clip（10000m）のままだと角から順に奥行きクリップで欠けます。CPU側は
                // far平面だけを広げた投影行列をGL.LoadProjectionMatrixで積んで頂点段のクリップを
                // 外しますが、深度は既に描かれたシーンと同じ符号化でなければ比較が成立しません。
                // そこで深度計算だけは「広げる前」の行列をここへ渡して使います。
                // 画面上の位置(x/w, y/w)はfar平面を動かしても変わらないので、形は変わりません。
                float4x4 _DepthVP;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings RadialBoundaryFaceVertex(Attributes input)
            {
                Varyings output;
                // ここではワープしません。画面上の形を「辺がまっすぐな立方体」のまま保つためです。
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                return output;
            }

            void RadialBoundaryFaceFragment(
                Varyings input,
                out half4 color : SV_Target,
                out float depth : SV_Depth)
            {
                // 境界キューブは Origin 近傍の固定参照物で、camPos は描画中の Scene View カメラ
                // 自身です。hi/lo 分割の対象外なので camPosLo は 0 固定で構いません
                // （RadialWarp.hlsl 124-131行のコメント参照）。
                float3 warpedWS = RadialWarp(
                    input.positionWS, _WarpCamPos.xyz, float3(0, 0, 0), _WarpS, _WarpMode,
                    _WarpLinearR, _WarpLog2ViewScale);

                // TransformWorldToHClip（＝UNITY_MATRIX_VP）ではなく_DepthVPを使います。
                // 頂点段の行列はfar平面を広げてあるため、そちらで深度を作るとシーンの
                // 深度バッファと符号化が食い違って前後関係が壊れます。
                float4 warpedCS = mul(_DepthVP, float4(warpedWS, 1.0));
                depth = warpedCS.z / warpedCS.w;
                color = _Color;
            }
            ENDHLSL
        }
    }
}
