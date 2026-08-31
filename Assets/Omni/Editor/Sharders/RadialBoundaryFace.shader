// ±10000m安全域を示す境界キューブの「面」を、シーンと正しい前後関係・正しい見かけの
// 位置/大きさで合成するためのエディタ専用シェーダーです。
//
// ── 深度: なぜ別扱いが必要か ────────────────────────────────────────
// 対数(Radial)モードでは、Radialマテリアルの頂点シェーダーがワープ後座標から positionCS を
// 作るため、深度バッファには「ワープ後（圧縮後）距離」が書き込まれます。境界キューブの深度も
// 同じ単位に揃えないと、そのまま比較したときに前後関係が破綻します:
//   ・カメラが立方体の外 → 奥の対象より境界面が手前なら、その画素へ半透明色を合成する
//   ・カメラが立方体の内 → 外側対象との間に境界面があれば、同じ規則で半透明色を合成する
// カメラの内外で規則は切り替えません。対象が境界面よりカメラ側ならZTestで面を捨て、
// 対象が境界面より奥なら通常のSrcAlpha/OneMinusSrcAlphaで合成します。
//
// CPU側のスクリーン空間オクルージョン（矩形＋単一深度）では「球の部分だけ面を描かない」という
// per-pixel の処理ができないため、この問題は原理的に解けません。フラグメント段で、そのピクセルの
// （補間前の）境界中心相対座標を仮数/指数へ符号化してRadial写像し、camera-relativeのまま
// クリップ空間へ落とした深度を
// SV_Depth として出力します。これで深度だけがシーン側（Radialマテリアル）と同じ単位に揃い、
// GPUの深度テストが per-pixel で正しく効きます。この部分は頂点段のワープ有無に関わらず不変です。
//
// clip.z / clip.w はプラットフォームのNDC深度規約（reversed-Z を含む）そのままなので、
// 手動での反転は不要です。SV_Depth を書くと early-Z は無効になり、深度テストはシェーダーが
// 出力した深度で行われます。それがまさにここで欲しい挙動です。
//
// ── 見た目: 頂点段でもワープする ────────────────────────────────────
// 頂点段でも同じRadial相対写像を適用し、8隅をワープした位置で positionCS を作ります。これにより
// 境界キューブは実際にワープされる他のオブジェクトと同じ見かけの位置・大きさで描かれます
// （カメラが安全域から遠く離れるほど、実距離のままの立方体は視角的に縮んで見えなくなるため）。
// 8隅だけをワープし辺はGPUが線形補間するため、面は本来の（各点で個別にワープした）曲面に対する
// 近似になりますが、これは対数ワープされる他の全メッシュ（頂点単位でワープしGPUが補間する）と
// 同じ精度レベルであり、境界キューブだけが特別に不正確になるわけではありません。深度計算
// （フラグメント段）は補間前の実距離positionWSから毎ピクセル正確に再計算するため、この近似の
// 影響を受けません。
//
// 標準（非対数）モードも同じ経路を通します。RadialMapRelativeExponent は mode < -0.5 を恒等センチネルとして
// 素通しするため、_WarpMode に -1 を渡せば頂点・深度とも無変換（素の実距離）のままになります。
//
// ── 頂点段のクリップ空間変換に _ClipVP を使う理由 ─────────────────────
// 立方体の隅はカメラから最大 √3×10000m ≈ 17.3km 離れるため、標準Scene Viewの
// far clip（10000m）のままでは頂点段のクリップで角から欠けます。C#側は far平面だけを
// 広げた投影行列から作った view-projection を _ClipVP としてこのマテリアルへ渡し、
// 頂点シェーダーはそれで positionCS を作ります。URPの TransformWorldToHClip は
// unity_MatrixVP というSRPがカメラごとに設定するグローバル変数を参照しますが、これは
// GL.LoadProjectionMatrix（glstate_matrix_projectionしか書き換えない）では上書きできない
// ため、明示的な _ClipVP を使う必要があります。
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
        // RGBは通常のStraight Alpha合成、Alphaはover演算にします。
        // RGBと同じ係数をAlphaへ使うとsrc.aが二乗され、Scene ViewのRenderTextureを
        // UIへ合成する段階で背景色が再混入して、表示画素が通常Alpha Blend式から外れます。
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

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
                // 頂点段のクリップ空間変換専用のview-projection。far平面を立方体の最遠隅より
                // 外へ伸ばしてあります。UNITY_MATRIX_VP(unity_MatrixVP)はSRPがカメラごとに
                // 設定するグローバル変数で、GL.LoadProjectionMatrixでは上書きできないため、
                // C#から明示的にこの行列を渡しています（_DepthVPと対になる仕組み）。
                float4x4 _ClipVP;
            CBUFFER_END

            struct Attributes
            {
                // POSITIONはC#側で境界線と同じRadialSettings.TryMap結果へ更新済みです。
                float4 positionOS : POSITION;
                // TEXCOORD0はfragment深度を再構成する未写像の同一境界頂点です。
                float3 logicalPositionOS : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                // 境界中心からの未写像相対座標。絶対worldへ戻してはいけません。
                float3 positionRelativeToCenter : TEXCOORD0;
            };

            // Immediate-modeの境界メッシュは有限float座標なので、ここだけで仮数/指数を組みます。
            // 本体RendererのLogical raw値をfloat絶対座標へ復元する経路ではありません。
            void EncodeBoundaryRelative(
                float3 relative,
                out float3 mantissa,
                out float exponent)
            {
                float maximum = max(abs(relative.x), max(abs(relative.y), abs(relative.z)));
                if (maximum <= 0.0f)
                {
                    mantissa = float3(0.0f, 0.0f, 0.0f);
                    exponent = 0.0f;
                    return;
                }

                exponent = clamp(floor(log2(maximum)), -126.0f, 126.0f);
                mantissa = relative * exp2(-exponent);
            }

            float3 MapBoundaryCameraRelative(float3 relative)
            {
                float3 mantissa;
                float exponent;
                EncodeBoundaryRelative(relative, mantissa, exponent);
                return RadialMapRelativeExponent(
                    mantissa,
                    exponent,
                    _WarpS,
                    _WarpMode,
                    _WarpLinearR,
                    _WarpLog2ViewScale);
            }

            // _ClipVP/_DepthVP はcamera位置を含む既存Immediate-mode行列です。絶対の
            // camPos + mappedを作らず、camera原点の同次項と相対ベクトルの線形項を別々に
            // 加算して、現在のcamera-relative Radial契約を保ったまま既存の遠方clip設定を使います。
            float4 ProjectBoundaryCameraRelative(
                float3 cameraRelative,
                float4x4 viewProjection)
            {
                float4 cameraOriginClip = mul(
                    viewProjection,
                    float4(_WarpCamPos.xyz, 1.0f));
                float4 relativeClip = mul(
                    viewProjection,
                    float4(cameraRelative, 0.0f));
                return cameraOriginClip + relativeClip;
            }

            Varyings RadialBoundaryFaceVertex(Attributes input)
            {
                Varyings output;
                // 未写像の境界頂点はfragment段のper-pixel Radial深度用です。
                float3 positionRelativeToCenter = input.logicalPositionOS - _WarpCamPos.xyz;
                // フラグメント段の深度計算は補間前のこの相対座標から毎ピクセル
                // 再計算するため、ここは未写像のまま渡します（ファイル冒頭コメント参照）。
                output.positionRelativeToCenter = positionRelativeToCenter;

                // 見た目の位置はC#側で境界線と同じ8隅の写像結果に確定済みです。
                // CPU/GPUで同じ数式を別評価するとRadial時だけ面と線が分岐するため、
                // 頂点段では二重にワープしません。
                float3 mappedRelative = input.positionOS.xyz - _WarpCamPos.xyz;

                // TransformWorldToHClip(=unity_MatrixVP)ではなく_ClipVPを使います。理由は
                // CBUFFER宣言部のコメント参照（far平面を広げた行列でないと角がクリップで欠けます）。
                output.positionCS = ProjectBoundaryCameraRelative(mappedRelative, _ClipVP);
                return output;
            }

            void RadialBoundaryFaceFragment(
                Varyings input,
                out half4 color : SV_Target,
                out float depth : SV_Depth)
            {
                // 境界キューブはLogical origin近傍の固定参照物です。補間前の相対座標を
                // 毎ピクセルで同じRadial相対写像へ通すことで、シーン側と深度単位を揃えます。
                float3 mappedRelative = MapBoundaryCameraRelative(input.positionRelativeToCenter);

                // TransformWorldToHClip（＝UNITY_MATRIX_VP）ではなく_DepthVPを使います。
                // 頂点段の行列はfar平面を広げてあるため、そちらで深度を作るとシーンの
                // 深度バッファと符号化が食い違って前後関係が壊れます。
                float4 warpedCS = ProjectBoundaryCameraRelative(mappedRelative, _DepthVP);

                // _DepthVPは意図的に元のfar clip(シーンの深度符号化と同じ)のままなので、
                // 境界キューブの隅(最大実距離約17320m)がその外側にある場合、depthが有効範囲
                // [0,1]を超えることがあります。2面が接する辺をほぼ真正面(グレージング角度)から
                // 見ると、この辺付近で奥行きの変化が急峻になり超過が最も起きやすく、範囲外の値が
                // 背景(空)の深度既定値に対してZTest LEqualへ偶発的に失敗し、その部分だけ面が
                // 描かれない隙間になっていました(実機で確認済み)。saturateで有効範囲へ丸め、
                // 「有効範囲内で最も奥」として扱わせることでこれを防ぎます。
                depth = saturate(warpedCS.z / warpedCS.w);
                color = _Color;
            }
            ENDHLSL
        }
    }
}
