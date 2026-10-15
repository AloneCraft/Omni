// 安全域面の元位置を補間復元し、シーンと同じ対数距離をSV_Depthへ出力します。
// POSITIONはCPUで写像済み、TEXCOORD0.xyzは元位置、TEXCOORD0.wは深度補間weightです。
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
            #include "../../Runtime/Sharders/RadialWarp.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _WarpCamPos;
                float4 _BoundaryCurve;
                float _BoundaryRadial;
                // シーン描画で実際に使われた投影条件へ、境界固有の観察Viewを組み合わせた
                // view-projectionです。SV_Depthはこれだけで計算し、シーンの深度と同じ符号化にします。
                float4x4 _BoundaryVP;
                // _BoundaryVPと同じ投影ですが、far平面だけを立方体の最遠隅より外へ伸ばしてあります。
                // 頂点段のクリップだけに使い、隅がシーンのfarで欠けるのを防ぎます。深度は使いません。
                float4x4 _BoundaryClipVP;
            CBUFFER_END

            struct Attributes
            {
                // POSITIONはC#側で境界線と同じRadialSettings.TryMap結果へ更新済みです。
                float4 positionOS : POSITION;
                // xyzは写像前の位置、wはC#のBoundaryFrameが求めた深度補間weightです。
                float4 rawPositionAndWeight : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                // 実際にラスタライズする、カメラ基準の写像済み座標です。
                float4 rawRelative : TEXCOORD0;
            };

            // _BoundaryVP / _BoundaryClipVP はcamera位置を含む既存Immediate-mode行列です。絶対の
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


                // TransformWorldToHClip(=unity_MatrixVP)ではなく、同じ描画の確定投影を使います。
                output.positionCS = ProjectBoundaryCameraRelative(mappedRelative, _BoundaryClipVP);
                float3 rawRelative = input.rawPositionAndWeight.xyz - _WarpCamPos.xyz;
                // weightはシーンのLit経路（OmniRadialDepthPosition）と同じ規約でC#が決めます。
                // 自己中心は接線倍率F(d)/d、それ以外は1です。写像前後のwの比から求めると、
                // 視点より後ろの頂点で符号が崩れるため使いません。
                float weight = input.rawPositionAndWeight.w;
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
                float4 projected = ProjectBoundaryCameraRelative(mapped, _BoundaryVP);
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
