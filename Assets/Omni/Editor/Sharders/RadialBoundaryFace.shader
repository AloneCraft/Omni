// 安全域面の元位置を補間復元し、シーンと同じ対数距離をSV_Depthへ出力します。
// POSITIONはCPUで写像済み、TEXCOORD0は元位置です。描画用far拡張と深度比較を分離します。
Shader "Hidden/Omni/RadialBoundaryFace"
{
    Properties
    {
        _Color("Color", Color) = (1, 1, 1, 1)
        _WarpCamPos("Warp Camera Position", Vector) = (0, 0, 0, 0)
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
                float4 _BoundaryCurve;
                float _BoundaryRadial;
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
                float3 rawPosition : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                // 実際にラスタライズする、カメラ基準の写像済み座標です。
                float4 rawRelative : TEXCOORD0;
            };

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
                // 見た目の位置はC#側で境界線と同じ8隅の写像結果に確定済みです。
                // CPU/GPUで同じ数式を別評価するとRadial時だけ面と線が分岐するため、
                // 頂点段では二重にワープしません。
                float3 mappedRelative = input.positionOS.xyz - _WarpCamPos.xyz;


                // TransformWorldToHClip(=unity_MatrixVP)ではなく_ClipVPを使います。理由は
                // CBUFFER宣言部のコメント参照（far平面を広げた行列でないと角がクリップで欠けます）。
                output.positionCS = ProjectBoundaryCameraRelative(mappedRelative, _ClipVP);
                float3 rawRelative = input.rawPosition - _WarpCamPos.xyz;
                float originalW = ProjectBoundaryCameraRelative(rawRelative, _ClipVP).w;
                float weight = originalW > 1.0e-20f ? output.positionCS.w / originalW : 1.0f;
                output.rawRelative = float4(rawRelative * weight, weight);
                return output;
            }

            void RadialBoundaryFaceFragment(
                Varyings input,
                out half4 color : SV_Target,
                out float depth : SV_Depth)
            {
                float3 raw = input.rawRelative.xyz / max(input.rawRelative.w, 1.0e-30f);
                float3 mapped = _BoundaryRadial > 0.5f
                    ? RadialMapRelativeExponent(raw, 0.0f,
                        _BoundaryCurve.x, _BoundaryCurve.y, _BoundaryCurve.z, _BoundaryCurve.w)
                    : raw;
                float4 projected = ProjectBoundaryCameraRelative(mapped, _DepthVP);
                depth = projected.z / projected.w;
#if !defined(UNITY_REVERSED_Z)
                depth = (depth - UNITY_NEAR_CLIP_VALUE) / (1.0f - UNITY_NEAR_CLIP_VALUE);
#endif
                depth = saturate(depth);
                color = _Color;
            }
            ENDHLSL
        }
    }
}
